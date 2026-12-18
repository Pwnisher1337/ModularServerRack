using System;
using System.Collections.Generic;

namespace ModularServerRack.Simulation
{
    /// <summary>
    /// Contract blueprint describing an off-world hosting contract's identity, canonical Stationeers Faction,
    /// lore story brief, microservice VM roles, workload shape multipliers, and security/latency gates.
    /// Loaded from schema-versioned XML (<c>mod/Contracts/*.xml</c> + custom packs) via <see cref="MsrContractXmlLoader"/>.
    /// </summary>
    public sealed class MsrContractBlueprint
    {
        public readonly string Id;
        public readonly MsrFactionId Faction;
        public readonly string Title;
        public readonly string StoryBrief;
        public readonly MsrHostingPathKind Path;
        public readonly int Tier;
        public readonly MsrWorkloadMode Mode;
        public readonly string[] CoreRoles;
        public readonly string[] ScaleRoles;

        // Workload shape multipliers relative to Path+Tier baseline
        public readonly float VmCountMul;
        public readonly float MaxScaleMul;
        public readonly float CpuMul;
        public readonly float RamMul;
        public readonly float GpuMul;
        public readonly int AddGpuBaseCores; // Adds GPU core requirements to non-GPU paths (e.g. GPU Sci/Fin/Media)
        public readonly float StorageMul;
        public readonly float IoMul;
        public readonly float WanMul;
        public readonly float BatchDurationMul;
        public readonly float PayoutMul;

        // Optional security / latency overrides (only tighten beyond path baseline)
        public readonly int ExtraMinWanTier;
        public readonly bool RequirePin;
        public readonly bool RequireBlackBox;
        public readonly bool RequireZeroThrottle;

        public readonly bool IsCustom;
        public readonly string SourcePack;

        public MsrContractBlueprint(
            string title,
            MsrHostingPathKind path,
            int tier,
            MsrWorkloadMode mode,
            string[] coreRoles,
            string[] scaleRoles,
            float vmCountMul = 1f,
            float maxScaleMul = 1f,
            float cpuMul = 1f,
            float ramMul = 1f,
            float gpuMul = 1f,
            int addGpuBaseCores = 0,
            float storageMul = 1f,
            float ioMul = 1f,
            float wanMul = 1f,
            float batchDurationMul = 1f,
            float payoutMul = 1f,
            int extraMinWanTier = 0,
            bool requirePin = false,
            bool requireBlackBox = false,
            bool requireZeroThrottle = false,
            string id = "",
            MsrFactionId faction = MsrFactionId.None,
            string storyBrief = "",
            bool isCustom = false,
            string sourcePack = "Built-In")
        {
            Id = !string.IsNullOrWhiteSpace(id) ? id.Trim() : (title ?? string.Empty);
            Faction = faction != MsrFactionId.None
                ? faction
                : MsrFactionCatalog.ResolveFaction(MsrFactionId.None, null, path);
            Title = title ?? Id;
            StoryBrief = storyBrief ?? string.Empty;
            Path = path;
            Tier = tier;
            Mode = mode;
            CoreRoles = coreRoles != null && coreRoles.Length > 0 ? coreRoles : new[] { "ctrl", "wrk" };
            ScaleRoles = scaleRoles != null && scaleRoles.Length > 0 ? scaleRoles : new[] { "wrk" };
            VmCountMul = vmCountMul;
            MaxScaleMul = maxScaleMul;
            CpuMul = cpuMul;
            RamMul = ramMul;
            GpuMul = gpuMul;
            AddGpuBaseCores = addGpuBaseCores;
            StorageMul = storageMul;
            IoMul = ioMul;
            WanMul = wanMul;
            BatchDurationMul = batchDurationMul;
            PayoutMul = payoutMul;
            ExtraMinWanTier = extraMinWanTier;
            RequirePin = requirePin;
            RequireBlackBox = requireBlackBox;
            RequireZeroThrottle = requireZeroThrottle;
            IsCustom = isCustom;
            SourcePack = sourcePack ?? "Built-In";
        }
    }

    /// <summary>
    /// XML-backed commercial contract catalog across all 8 Hosting Paths and 12 official Stationeers Factions.
    /// Populated on first access by <see cref="MsrContractXmlLoader"/> (built-in XMLs + player custom packs).
    /// </summary>
    public static class MsrContractCatalog
    {
        private static MsrContractBlueprint[] _all = Array.Empty<MsrContractBlueprint>();
        private static readonly Dictionary<string, MsrContractBlueprint> _byTitle =
            new Dictionary<string, MsrContractBlueprint>(160, StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, MsrContractBlueprint> _byId =
            new Dictionary<string, MsrContractBlueprint>(160, StringComparer.OrdinalIgnoreCase);

        public static MsrContractBlueprint[] All
        {
            get
            {
                MsrContractXmlLoader.EnsureLoaded();
                return _all;
            }
        }

        internal static void ApplyLoadedBlueprints(List<MsrContractBlueprint> loaded)
        {
            _byTitle.Clear();
            _byId.Clear();
            if (loaded == null || loaded.Count == 0)
            {
                _all = Array.Empty<MsrContractBlueprint>();
                return;
            }

            _all = loaded.ToArray();
            for (int i = 0; i < _all.Length; i++)
            {
                MsrContractBlueprint bp = _all[i];
                if (!string.IsNullOrWhiteSpace(bp.Title))
                    _byTitle[bp.Title] = bp;
                if (!string.IsNullOrWhiteSpace(bp.Id))
                    _byId[bp.Id] = bp;
            }
        }

        public static bool TryGetBlueprint(string title, out MsrContractBlueprint bp)
        {
            MsrContractXmlLoader.EnsureLoaded();
            if (string.IsNullOrWhiteSpace(title))
            {
                bp = null;
                return false;
            }
            string clean = title.Trim();
            if (_byTitle.TryGetValue(clean, out bp)) return true;
            if (_byId.TryGetValue(clean, out bp)) return true;
            return false;
        }

        public static bool TryGetClientSlug(string clientName, out string slug)
        {
            if (string.IsNullOrWhiteSpace(clientName))
            {
                slug = null;
                return false;
            }
            if (MsrFactionCatalog.TryParse(clientName, out MsrFactionId fid))
            {
                slug = MsrFactionCatalog.Get(fid).Slug;
                return true;
            }
            slug = null;
            return false;
        }

        public static string PickClientForPath(MsrHostingPathKind path, System.Random rng)
        {
            MsrFactionId fid = MsrFactionCatalog.ResolveFaction(MsrFactionId.None, null, path);
            return MsrFactionCatalog.Get(fid).DisplayName;
        }

        /// <summary>
        /// Selects a blueprint matching (path, tier) while avoiding titles already in <paramref name="excludeTitles"/>.
        /// Uses deterministic array traversal so multiplayer RNG stays consistent.
        /// </summary>
        public static MsrContractBlueprint PickBlueprint(
            MsrHostingPathKind path,
            int tier,
            System.Random rng,
            HashSet<string> excludeTitles = null)
        {
            MsrContractXmlLoader.EnsureLoaded();
            if (_all.Length == 0)
                return new MsrContractBlueprint("Colony ERP Microservices", path, tier, MsrWorkloadMode.SlaContinuous, new[] { "api", "db" }, new[] { "wrk" });

            MsrContractBlueprint pick = PickFromPass(path, tier, exactTier: true, upToTier: false, rng, excludeTitles);
            if (pick != null) return pick;

            pick = PickFromPass(path, tier, exactTier: false, upToTier: true, rng, excludeTitles);
            if (pick != null) return pick;

            pick = PickFromPass(path, tier, exactTier: false, upToTier: false, rng, excludeTitles);
            if (pick != null) return pick;

            pick = PickFromPass(path, tier, exactTier: true, upToTier: false, rng, null);
            if (pick != null) return pick;

            return _all[0];
        }

        private static MsrContractBlueprint PickFromPass(
            MsrHostingPathKind path,
            int tier,
            bool exactTier,
            bool upToTier,
            System.Random rng,
            HashSet<string> excludeTitles)
        {
            int matchCount = 0;
            MsrContractBlueprint chosen = null;

            for (int i = 0; i < _all.Length; i++)
            {
                MsrContractBlueprint bp = _all[i];
                if (bp.Path != path) continue;

                if (exactTier && bp.Tier != tier) continue;
                if (upToTier && bp.Tier > Math.Max(tier, 2)) continue;
                if (excludeTitles != null && excludeTitles.Contains(bp.Title)) continue;

                matchCount++;
                if (rng.Next(matchCount) == 0)
                    chosen = bp;
            }

            return chosen;
        }
    }
}
