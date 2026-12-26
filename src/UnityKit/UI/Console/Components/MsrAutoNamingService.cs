using System;
using System.Collections.Generic;
using ModularServerRack.Models;
using ModularServerRack.Simulation;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Deliberate hostname &amp; rack commissioning helper.
    /// Supports safe <c>Unnamed only</c> and deliberate <c>Overwrite all</c> re-numbering,
    /// optional custom prefixing (up to 12 chars so names like <c>CUST-NET-01</c> fit whole),
    /// GPU-aware host prefixes (<c>GPU</c>/<c>BLG</c> vs <c>SRV</c>/<c>BL</c>),
    /// optional hardware tier tags (<c>T1</c>–<c>T4</c>), multi-site collision checks across linked
    /// tunnels, single-flush batch renames, and physical-order <c>Auto-Name Racks</c>.
    /// </summary>
    internal static class MsrAutoNamingService
    {
        public const int MaxPrefixLength = 12;

        private static readonly List<MsrUnitSnapshot> TargetUnitScratch = new List<MsrUnitSnapshot>(32);
        private static readonly List<MsrRackSnapshot> TargetRackScratch = new List<MsrRackSnapshot>(16);
        private static readonly HashSet<long> ExcludedIdScratch = new HashSet<long>();

        public static bool IsNameableUnit(MsrUnitSnapshot unit)
        {
            if (unit == null) return false;
            return unit.Kind != MsrUnitKind.Blanking1U && unit.Kind != MsrUnitKind.Unknown;
        }

        public static bool HasGpuHardware(MsrUnitSnapshot unit) =>
            unit != null &&
            (unit.GpuCount > 0 ||
             unit.Specs.GpuCores > 0 ||
             (unit.Kind == MsrUnitKind.BladeCompute && unit.BladeKind == BladeModelKind.Gpu));

        public static int GetUnitDominantTier(MsrUnitSnapshot unit)
        {
            if (unit == null || unit.Slots == null || unit.Slots.Count == 0) return 0;

            int primaryTier = 0;
            int fallbackTier = 0;
            for (int i = 0; i < unit.Slots.Count; i++)
            {
                MsrSlotSnapshot s = unit.Slots[i];
                if (s == null || s.InstalledTier <= 0) continue;
                if (s.InstalledTier > fallbackTier)
                    fallbackTier = s.InstalledTier;

                if (unit.IsCompute && s.InstalledKind == MsrComponentKind.Cpu)
                {
                    if (s.InstalledTier > primaryTier) primaryTier = s.InstalledTier;
                }
                else if (unit.Kind == MsrUnitKind.Storage2U && s.InstalledKind == MsrComponentKind.Drive)
                {
                    if (s.InstalledTier > primaryTier) primaryTier = s.InstalledTier;
                }
                else if (unit.IsNetworkUnit &&
                         (s.InstalledKind == MsrComponentKind.LanModule ||
                          s.InstalledKind == MsrComponentKind.WanModule ||
                          s.InstalledKind == MsrComponentKind.FirewallModule))
                {
                    if (s.InstalledTier > primaryTier) primaryTier = s.InstalledTier;
                }
            }
            return primaryTier > 0 ? primaryTier : fallbackTier;
        }

        public static bool IsUnnamedRack(MsrRackSnapshot rack)
        {
            if (rack == null) return false;
            if (rack.RackRef != null)
                return !DiegeticLabelKit.TryGetCustomLabel(rack.RackRef, out _);

            string d = rack.DisplayName ?? string.Empty;
            if (string.IsNullOrWhiteSpace(d)) return true;
            return d.StartsWith("12U ", StringComparison.OrdinalIgnoreCase) ||
                   d.StartsWith("Server Rack", StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsUnnamed(MsrUnitSnapshot unit)
        {
            if (!IsNameableUnit(unit)) return false;
            if (unit.TargetThing != null)
                return !DiegeticLabelKit.TryGetCustomLabel(unit.TargetThing, out _);

            string d = unit.DisplayName ?? string.Empty;
            if (string.IsNullOrWhiteSpace(d)) return true;
            return d.StartsWith("1U ", StringComparison.OrdinalIgnoreCase) ||
                   d.StartsWith("2U ", StringComparison.OrdinalIgnoreCase) ||
                   d.StartsWith("4U ", StringComparison.OrdinalIgnoreCase) ||
                   d.StartsWith("Blade ", StringComparison.OrdinalIgnoreCase) ||
                   d.StartsWith("Compute ", StringComparison.OrdinalIgnoreCase) ||
                   d.StartsWith("Storage ", StringComparison.OrdinalIgnoreCase) ||
                   d.StartsWith("Network ", StringComparison.OrdinalIgnoreCase);
        }

        public static int CountUnnamedRacks(MsrNetworkSnapshot snap)
        {
            if (snap == null) return 0;
            int count = 0;
            for (int i = 0; i < snap.Racks.Count; i++)
                if (IsUnnamedRack(snap.Racks[i])) count++;
            return count;
        }

        public static int CountNameableInRack(MsrRackSnapshot rack)
        {
            if (rack == null) return 0;
            int count = 0;
            for (int i = 0; i < rack.Units.Count; i++)
            {
                MsrUnitSnapshot u = rack.Units[i];
                if (IsNameableUnit(u)) count++;
                if (u.Kind == MsrUnitKind.BladeChassis4U && u.Blades != null)
                {
                    for (int b = 0; b < u.Blades.Length; b++)
                        if (IsNameableUnit(u.Blades[b])) count++;
                }
            }
            return count;
        }

        public static int CountUnnamedInRack(MsrRackSnapshot rack)
        {
            if (rack == null) return 0;
            int count = 0;
            for (int i = 0; i < rack.Units.Count; i++)
            {
                MsrUnitSnapshot u = rack.Units[i];
                if (IsUnnamed(u)) count++;
                if (u.Kind == MsrUnitKind.BladeChassis4U && u.Blades != null)
                {
                    for (int b = 0; b < u.Blades.Length; b++)
                        if (IsUnnamed(u.Blades[b])) count++;
                }
            }
            return count;
        }

        public static int CountUnnamedInGroup(MsrGroupSnapshot grp)
        {
            if (grp == null) return 0;
            int count = 0;
            for (int i = 0; i < grp.Members.Count; i++)
                if (IsUnnamed(grp.Members[i]?.Unit)) count++;
            return count;
        }

        public static void CollectUnitsInRack(MsrRackSnapshot rack, bool includeNamed, List<MsrUnitSnapshot> dest)
        {
            if (rack == null || dest == null) return;
            for (int i = 0; i < rack.Units.Count; i++)
            {
                MsrUnitSnapshot u = rack.Units[i];
                if (includeNamed ? IsNameableUnit(u) : IsUnnamed(u))
                    dest.Add(u);
                if (u.Kind == MsrUnitKind.BladeChassis4U && u.Blades != null)
                {
                    for (int b = 0; b < u.Blades.Length; b++)
                    {
                        MsrUnitSnapshot blade = u.Blades[b];
                        if (includeNamed ? IsNameableUnit(blade) : IsUnnamed(blade))
                            dest.Add(blade);
                    }
                }
            }
        }

        public static void CollectUnitsInGroup(MsrGroupSnapshot grp, bool includeNamed, List<MsrUnitSnapshot> dest)
        {
            if (grp == null || dest == null) return;
            for (int i = 0; i < grp.Members.Count; i++)
            {
                MsrUnitSnapshot u = grp.Members[i]?.Unit;
                if (includeNamed ? IsNameableUnit(u) : IsUnnamed(u))
                    dest.Add(u);
            }
        }

        /// <summary>
        /// Collects all existing Rack and Unit display names across the active site AND any linked
        /// remote sites on the console context so auto-named hardware never collides across tunnels.
        /// </summary>
        public static HashSet<string> BuildExistingNameSet(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot activeSnap,
            HashSet<long> excludeRefIds = null)
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            AddSnapshotNames(names, activeSnap, excludeRefIds);
            if (ctx != null)
            {
                if (ctx.Snapshot != null && !ReferenceEquals(ctx.Snapshot, activeSnap))
                    AddSnapshotNames(names, ctx.Snapshot, excludeRefIds);
                for (int s = 0; s < ctx.LinkedSites.Count; s++)
                {
                    MsrLinkedSiteSnapshot ls = ctx.LinkedSites[s];
                    if (ls?.Snapshot != null && !ReferenceEquals(ls.Snapshot, activeSnap))
                        AddSnapshotNames(names, ls.Snapshot, excludeRefIds);
                }
            }
            return names;
        }

        public static HashSet<string> BuildExistingNameSet(MsrNetworkSnapshot snap, HashSet<long> excludeRefIds = null)
            => BuildExistingNameSet(null, snap, excludeRefIds);

        private static void AddSnapshotNames(HashSet<string> names, MsrNetworkSnapshot snap, HashSet<long> excludeRefIds)
        {
            if (snap == null) return;
            for (int r = 0; r < snap.Racks.Count; r++)
            {
                MsrRackSnapshot rack = snap.Racks[r];
                if ((excludeRefIds == null || !excludeRefIds.Contains(rack.ReferenceId)) &&
                    !string.IsNullOrWhiteSpace(rack.DisplayName))
                {
                    names.Add(rack.DisplayName.Trim());
                }
                for (int u = 0; u < rack.Units.Count; u++)
                {
                    MsrUnitSnapshot unit = rack.Units[u];
                    if ((excludeRefIds == null || !excludeRefIds.Contains(unit.ReferenceId)) &&
                        !string.IsNullOrWhiteSpace(unit.DisplayName))
                    {
                        names.Add(unit.DisplayName.Trim());
                    }
                    if (unit.Kind == MsrUnitKind.BladeChassis4U && unit.Blades != null)
                    {
                        for (int b = 0; b < unit.Blades.Length; b++)
                        {
                            MsrUnitSnapshot blade = unit.Blades[b];
                            if (blade != null &&
                                (excludeRefIds == null || !excludeRefIds.Contains(blade.ReferenceId)) &&
                                !string.IsNullOrWhiteSpace(blade.DisplayName))
                            {
                                names.Add(blade.DisplayName.Trim());
                            }
                        }
                    }
                }
            }
        }

        public static string GetRolePrefix(MsrUnitSnapshot unit, bool tagGpuHosts = true)
        {
            if (unit == null) return "SRV";
            switch (unit.Kind)
            {
                case MsrUnitKind.BladeCompute:
                    return (tagGpuHosts && HasGpuHardware(unit)) ? "BLG" : "BL";
                case MsrUnitKind.BladeChassis4U:
                    return "ENC";
                case MsrUnitKind.Storage2U:
                    return "SAN";
                case MsrUnitKind.Network1U:
                    return "NET";
                case MsrUnitKind.AccessSwitch1U:
                    return "ACC";
                case MsrUnitKind.CoreSwitch2U:
                    return "CORE";
                case MsrUnitKind.WanRouter1U:
                    return "WAN";
                case MsrUnitKind.FirewallAppliance1U:
                    return "FW";
                default:
                    return (tagGpuHosts && HasGpuHardware(unit)) ? "GPU" : "SRV";
            }
        }

        public static string SuggestNextName(
            HashSet<string> usedNames,
            MsrUnitSnapshot unit,
            string customPrefix = null,
            bool tagGpuHosts = true,
            bool includeTier = false)
        {
            string rolePrefix = GetRolePrefix(unit, tagGpuHosts);
            string cleanPref = SanitizePrefix(customPrefix);
            int tier = includeTier ? GetUnitDominantTier(unit) : 0;

            string roleWithTier = tier > 0 ? $"{rolePrefix}-T{tier}" : rolePrefix;
            string stem = string.IsNullOrEmpty(cleanPref)
                ? roleWithTier
                : $"{cleanPref}-{roleWithTier}";

            return AllocateSequentialName(usedNames, stem);
        }

        public static string SuggestNextRackName(HashSet<string> usedNames, string customPrefix = null)
        {
            string cleanPref = SanitizePrefix(customPrefix);
            string stem = string.IsNullOrEmpty(cleanPref) ? "RACK" : cleanPref;
            return AllocateSequentialName(usedNames, stem);
        }

        private static string AllocateSequentialName(HashSet<string> usedNames, string stem)
        {
            for (int n = 1; n <= 999; n++)
            {
                string candidate = $"{stem}-{n:00}";
                if (usedNames == null || !usedNames.Contains(candidate))
                {
                    usedNames?.Add(candidate);
                    return candidate;
                }
            }
            string fallback = $"{stem}-{DateTime.UtcNow.Ticks % 10000}";
            usedNames?.Add(fallback);
            return fallback;
        }

        public static int AutoNameUnits(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot snap,
            IReadOnlyList<MsrUnitSnapshot> units,
            string customPrefix = null,
            bool overwriteExisting = false,
            bool tagGpuHosts = true,
            bool includeTier = false)
        {
            if (ctx == null || units == null || units.Count == 0) return 0;

            TargetUnitScratch.Clear();
            ExcludedIdScratch.Clear();
            for (int i = 0; i < units.Count; i++)
            {
                MsrUnitSnapshot u = units[i];
                if (!IsNameableUnit(u)) continue;
                if (!overwriteExisting && !IsUnnamed(u)) continue;
                TargetUnitScratch.Add(u);
                ExcludedIdScratch.Add(u.ReferenceId);
            }
            if (TargetUnitScratch.Count == 0) return 0;

            HashSet<string> usedNames = BuildExistingNameSet(ctx, snap, ExcludedIdScratch);
            int renamed = 0;

            for (int i = 0; i < TargetUnitScratch.Count; i++)
            {
                MsrUnitSnapshot unit = TargetUnitScratch[i];
                string nextName = SuggestNextName(usedNames, unit, customPrefix, tagGpuHosts, includeTier);
                if (unit.TargetThing != null)
                {
                    ctx.CommitThingRename(unit.TargetThing, nextName, refreshNow: false);
                    renamed++;
                }
                else
                {
                    unit.DisplayName = nextName;
                    renamed++;
                }
            }

            if (renamed > 0)
                ctx.FlushMonitorRefresh();
            return renamed;
        }

        public static int AutoNameRacks(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot snap,
            string customPrefix = null,
            bool overwriteExisting = false,
            HashSet<long> onlyRackIds = null)
        {
            if (ctx == null || snap == null || snap.Racks.Count == 0) return 0;

            TargetRackScratch.Clear();
            ExcludedIdScratch.Clear();
            for (int i = 0; i < snap.Racks.Count; i++)
            {
                MsrRackSnapshot r = snap.Racks[i];
                if (onlyRackIds != null && !onlyRackIds.Contains(r.ReferenceId)) continue;
                if (!overwriteExisting && !IsUnnamedRack(r)) continue;
                TargetRackScratch.Add(r);
                ExcludedIdScratch.Add(r.ReferenceId);
            }
            if (TargetRackScratch.Count == 0) return 0;

            HashSet<string> usedNames = BuildExistingNameSet(ctx, snap, ExcludedIdScratch);
            int renamed = 0;

            for (int i = 0; i < TargetRackScratch.Count; i++)
            {
                MsrRackSnapshot rack = TargetRackScratch[i];
                string nextName = SuggestNextRackName(usedNames, customPrefix);
                if (rack.RackRef != null)
                {
                    ctx.CommitThingRename(rack.RackRef, nextName, refreshNow: false);
                    renamed++;
                }
                else
                {
                    rack.DisplayName = nextName;
                    renamed++;
                }
            }

            if (renamed > 0)
                ctx.FlushMonitorRefresh();
            return renamed;
        }

        public static string SanitizePrefix(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            string s = raw.Trim();
            var chars = new char[Math.Min(s.Length, MaxPrefixLength)];
            int len = 0;
            for (int i = 0; i < s.Length && len < chars.Length; i++)
            {
                char ch = s[i];
                if (char.IsLetterOrDigit(ch) || ch == '-' || ch == '_')
                    chars[len++] = char.ToUpperInvariant(ch);
            }
            return new string(chars, 0, len).Trim('-', '_');
        }
    }
}
