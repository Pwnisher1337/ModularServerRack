using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Networking;
using Assets.Scripts.Networks;
using Assets.Scripts.Objects;
using Assets.Scripts.Serialization;
using HarmonyLib;
using ModularServerRack.UI;
using UnityEngine;

namespace ModularServerRack.Simulation
{
    /// <summary>
    /// Live Hypervisor, Contract Scheduler, WAN Download/Upload Pipeline, LAN+SAN Live Migration Engine,
    /// Hybrid Min-Max Scaling Change-Order Generator, and Save/Join Persistence Manager.
    ///
    /// Ticks cleanly every 0.5 s on the Unity main thread while GameManager.GameState == Running,
    /// driving real physical VM host placement, N+1 intra-group failover, and live MsrRack12U.Thermal.LoadFactor
    /// so active workloads pull real Watts and dump real heat into Stationeers' room atmosphere!
    /// </summary>
    public static class MsrHypervisorEngine
    {
        public const float SlaCycleSeconds = 60f;
        public const float OfferRefreshIntervalSec = 300f;
        private const float TickIntervalSeconds = 0.5f;
        private const int MaxHistoryEntries = 14;

        private static readonly System.Random Rng = new System.Random();

        public static long AccountCredits { get; private set; }
        public static readonly MsrPathReputation[] Reputations = CreateDefaultReputations();
        public static readonly List<MsrContractOffer> AvailableOffers = new List<MsrContractOffer>();
        public static readonly List<MsrActiveContract> ActiveContracts = new List<MsrActiveContract>();
        public static readonly List<MsrCompletedLogEntry> RecentHistory = new List<MsrCompletedLogEntry>();

        public const int DefaultOvercommitRatio = 4;

        // Per-Group vCPU:pCPU Overcommit policy (1, 2, 4, or 6; default 4:1 Enterprise)
        private static readonly Dictionary<string, int> GroupOvercommitCap = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        // Live per-unit & per-host telemetry for Console inspection & Rack LoadFactor calculation
        private static readonly Dictionary<long, float> UnitLoadByRefId = new Dictionary<long, float>();
        private static readonly Dictionary<long, float> HostLiveCpuMhzByRefId = new Dictionary<long, float>();
        private static readonly Dictionary<long, int> HostAllocatedVcpuByRefId = new Dictionary<long, int>();
        private static readonly Dictionary<long, List<MsrVmInstance>> VmsByHostRefId = new Dictionary<long, List<MsrVmInstance>>();
        private static double _simClockSeconds;

        // Live ephemeral R&D Worker VMs spawned across participating Compute Servers during active Research
        // Kept stateful across ticks so workers smoothly clone from SAN template & gracefully spin down!
        internal sealed class MsrRdVmEntry
        {
            public MsrVmInstance Vm;
            public long ScopeId;
            public string GroupName;
            public string ProjectTitle;
            public MsrResearchNodeId NodeId;
            public bool IsTransferWorker;
            public long HostRackRefId;
            public float EffectiveLoad;
            public float HostRpPerSec;
            public bool DesiredThisTick;
        }
        private static readonly Dictionary<long, MsrRdVmEntry> RdWorkerByHostRefId = new Dictionary<long, MsrRdVmEntry>();
        private static readonly List<MsrRdVmEntry> RdDrainingEntries = new List<MsrRdVmEntry>();
        private static readonly List<MsrRdVmEntry> ActiveRdVms = new List<MsrRdVmEntry>();
        private static readonly Dictionary<string, List<MsrRdVmEntry>> RdVmsByGroup = new Dictionary<string, List<MsrRdVmEntry>>(StringComparer.OrdinalIgnoreCase);

        // Live per-server status LED flags (updated every 0.5 s sim tick, zero allocations)
        public const byte LedFlagBusy = 1;
        public const byte LedFlagWarn = 2;
        private static Dictionary<long, byte> UnitLedFlagsByRefId = new Dictionary<long, byte>();
        private static Dictionary<long, byte> PrevUnitLedFlagsByRefId = new Dictionary<long, byte>();

        private static int _nextOfferId = 100;
        private static int _nextContractId = 1;
        private static int _nextVmId = 1;
        private static int _nextOrderId = 1;
        private static int _lastOfferRefreshSeed;
        private static readonly HashSet<int> ProcessedPayoutTxIds = new HashSet<int>();
        private static float _tickAccumulator;
        private static float _offerRefreshTimer;
        private const float NetworkSyncIntervalSeconds = 1.0f;
        private static float _networkSyncAccumulator;
        private static bool _networkSyncImmediateRequested;
        private static bool _wasRunning;
        private static int _stateRevision;

        public static int StateRevision => _stateRevision;
        internal static bool HasImportedWorldSimThisLoad { get; private set; }

        internal static void BeginWorldLoad()
        {
            HasImportedWorldSimThisLoad = false;
            MsrRackAudioSystem.OnWorldReset();
        }
        internal static void MarkWorldSimImported() => HasImportedWorldSimThisLoad = true;
        public static void RequestImmediateNetworkSync() => _networkSyncImmediateRequested = true;

        private static MsrPathReputation[] CreateDefaultReputations()
        {
            var arr = new MsrPathReputation[8];
            for (int i = 0; i < 8; i++)
                arr[i] = new MsrPathReputation { Path = (MsrHostingPathKind)i, Xp = 0, CompletedContracts = 0 };
            return arr;
        }

        public static void ResetAll()
        {
            ResetStateInternal(preservePrevLedsAndBeacon: false);
            MsrResearchEngine.ResetAll();
            _stateRevision++;
        }

        private static void ResetStateInternal(bool preservePrevLedsAndBeacon)
        {
            AccountCredits = 0;
            for (int i = 0; i < Reputations.Length; i++)
            {
                Reputations[i].Xp = 0;
                Reputations[i].CompletedContracts = 0;
            }
            AvailableOffers.Clear();
            ActiveContracts.Clear();
            RecentHistory.Clear();
            GroupOvercommitCap.Clear();
            UnitLoadByRefId.Clear();
            UnitLedFlagsByRefId.Clear();
            if (!preservePrevLedsAndBeacon)
            {
                PrevUnitLedFlagsByRefId.Clear();
                MsrLocateBeacon.Stop();
            }
            HostLiveCpuMhzByRefId.Clear();
            HostAllocatedVcpuByRefId.Clear();
            VmsByHostRefId.Clear();
            RdWorkerByHostRefId.Clear();
            RdDrainingEntries.Clear();
            ActiveRdVms.Clear();
            RdVmsByGroup.Clear();
            _simClockSeconds = 0.0;
            _nextOfferId = 100;
            _nextContractId = 1;
            _nextVmId = 1;
            _nextOrderId = 1;
            _lastOfferRefreshSeed = 0;
            ProcessedPayoutTxIds.Clear();
            _tickAccumulator = 0f;
            _offerRefreshTimer = 0f;
            _networkSyncAccumulator = 0f;
            _networkSyncImmediateRequested = false;
        }

        private static HashSet<string> BuildExcludedOfferTitles(bool includeAvailableOffers)
        {
            var excluded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < ActiveContracts.Count; i++)
            {
                if (!string.IsNullOrWhiteSpace(ActiveContracts[i].Title))
                    excluded.Add(ActiveContracts[i].Title);
            }
            if (includeAvailableOffers)
            {
                for (int i = 0; i < AvailableOffers.Count; i++)
                {
                    if (!string.IsNullOrWhiteSpace(AvailableOffers[i].Title))
                        excluded.Add(AvailableOffers[i].Title);
                }
            }
            return excluded;
        }

        public static void EnsureOffersPopulated()
        {
            if (AvailableOffers.Count == 0)
            {
                AvailableOffers.AddRange(MsrContractGenerator.GenerateOfferBoard(
                    Reputations, ref _nextOfferId, Rng, BuildExcludedOfferTitles(includeAvailableOffers: false)));
                _offerRefreshTimer = OfferRefreshIntervalSec;
                _stateRevision++;
            }
        }

        public static void RefreshOffersNow()
        {
            AvailableOffers.Clear();
            AvailableOffers.AddRange(MsrContractGenerator.GenerateOfferBoard(
                Reputations, ref _nextOfferId, Rng, BuildExcludedOfferTitles(includeAvailableOffers: false)));
            _offerRefreshTimer = OfferRefreshIntervalSec;
            _stateRevision++;
        }

        public static void RefreshOffersWithSeed(int seed)
        {
            if (seed != 0 && seed == _lastOfferRefreshSeed) return;
            _lastOfferRefreshSeed = seed;
            var seededRng = new System.Random(seed != 0 ? seed : Environment.TickCount);
            AvailableOffers.Clear();
            AvailableOffers.AddRange(MsrContractGenerator.GenerateOfferBoard(
                Reputations, ref _nextOfferId, seededRng, BuildExcludedOfferTitles(includeAvailableOffers: false)));
            _offerRefreshTimer = OfferRefreshIntervalSec;
            _stateRevision++;
        }

        internal static long GetNetworkScopeId(CableNetwork dataNet, MsrRack12U fallbackRack = null)
        {
            if (dataNet != null)
            {
                long minId = long.MaxValue;
                foreach (MsrRack12U r in MsrRack12U.ActiveRacks)
                {
                    if (r != null && !r.IsBeingDestroyed && !r.IsCursor && r.DataCableNetwork == dataNet && r.ReferenceId > 0L)
                    {
                        if (r.ReferenceId < minId) minId = r.ReferenceId;
                    }
                }
                if (minId == long.MaxValue && dataNet.DataDeviceList != null)
                {
                    var list = dataNet.DataDeviceList;
                    for (int i = 0; i < list.Count; i++)
                    {
                        if (list[i] is MsrRack12U r && r != null && !r.IsBeingDestroyed && !r.IsCursor && r.ReferenceId > 0L && r.ReferenceId < minId)
                            minId = r.ReferenceId;
                    }
                }
                if (minId != long.MaxValue)
                    return minId;
            }
            if (fallbackRack != null && !fallbackRack.IsBeingDestroyed && !fallbackRack.IsCursor && fallbackRack.ReferenceId > 0L)
                return fallbackRack.ReferenceId;
            return 0L;
        }

        internal static long GetNetworkScopeId(MsrRack12U anchorRack)
        {
            if (anchorRack == null || anchorRack.IsBeingDestroyed || anchorRack.IsCursor) return 0L;
            return GetNetworkScopeId(anchorRack.DataCableNetwork, anchorRack);
        }

        internal static long GetNetworkScopeId(MsrNetworkSnapshot snap)
        {
            if (snap == null || snap.Racks.Count == 0) return 0L;
            long minId = long.MaxValue;
            for (int i = 0; i < snap.Racks.Count; i++)
            {
                MsrRack12U r = snap.Racks[i].RackRef;
                if (r != null && r.DataCableNetwork != null)
                    return GetNetworkScopeId(r.DataCableNetwork, r);
                long rid = snap.Racks[i].ReferenceId;
                if (rid > 0L && rid < minId) minId = rid;
            }
            return minId != long.MaxValue ? minId : 0L;
        }

        internal static string MakeScopedGroupKey(long scopeId, string groupName)
        {
            string clean = MsrServerGroups.SanitizeGroupName(groupName);
            if (string.IsNullOrEmpty(clean)) return string.Empty;
            return scopeId > 0L ? $"#{scopeId.ToString(CultureInfo.InvariantCulture)}:{clean}" : clean;
        }

        internal static bool TryParseScopedGroupKey(string rawKey, out long scopeId, out string cleanGroupName)
        {
            scopeId = 0L;
            cleanGroupName = string.Empty;
            if (string.IsNullOrWhiteSpace(rawKey)) return false;
            string trimmed = rawKey.Trim();
            if (trimmed.Length > 2 && trimmed[0] == '#')
            {
                int colon = trimmed.IndexOf(':');
                if (colon > 1 && long.TryParse(trimmed.Substring(1, colon - 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out long parsed) && parsed > 0L)
                {
                    cleanGroupName = MsrServerGroups.SanitizeGroupName(trimmed.Substring(colon + 1));
                    if (string.IsNullOrEmpty(cleanGroupName)) return false;
                    scopeId = parsed;
                    return true;
                }
            }
            cleanGroupName = MsrServerGroups.SanitizeGroupName(trimmed);
            return !string.IsNullOrEmpty(cleanGroupName);
        }

        internal static List<long> CollectActiveNetworkScopeIdsWithGroup(long excludeScopeId, string cleanGroupName)
        {
            var result = new List<long>();
            if (string.IsNullOrEmpty(cleanGroupName)) return result;
            var seen = new HashSet<long>();
            foreach (MsrRack12U rack in MsrRack12U.ActiveRacks)
            {
                if (rack == null || rack.IsBeingDestroyed || rack.IsCursor) continue;
                long scopeId = GetNetworkScopeId(rack.DataCableNetwork, rack);
                if (scopeId <= 0L || scopeId == excludeScopeId) continue;
                var structs = rack.RailBoard?.Structures;
                if (structs == null) continue;
                for (int i = 0; i < structs.Count; i++)
                {
                    if (structs[i] is MsrRackUnit unit && !unit.IsBeingDestroyed &&
                        MsrServerGroups.CanBelongToGroup(unit) &&
                        string.Equals(MsrServerGroups.SanitizeGroupName(unit.GroupName), cleanGroupName, StringComparison.OrdinalIgnoreCase))
                    {
                        if (seen.Add(scopeId)) result.Add(scopeId);
                        break;
                    }
                }
            }
            return result;
        }

        private static bool DoesActiveRackExist(long refId)
        {
            if (refId == 0L) return false;
            foreach (MsrRack12U r in MsrRack12U.ActiveRacks)
            {
                if (r != null && !r.IsBeingDestroyed && !r.IsCursor && r.ReferenceId == refId)
                    return true;
            }
            return false;
        }

        internal static void OnRackDestroying(MsrRack12U dyingRack)
        {
            if (dyingRack == null || dyingRack.IsCursor || dyingRack.ReferenceId <= 0L) return;

            long nextScopeId = 0L;
            if (dyingRack.DataCableNetwork != null)
            {
                long minId = long.MaxValue;
                foreach (MsrRack12U other in MsrRack12U.ActiveRacks)
                {
                    if (other != null && other != dyingRack && !other.IsBeingDestroyed && !other.IsCursor &&
                        other.DataCableNetwork == dyingRack.DataCableNetwork && other.ReferenceId > 0L && other.ReferenceId < minId)
                    {
                        minId = other.ReferenceId;
                    }
                }
                if (minId != long.MaxValue)
                    nextScopeId = minId;
            }
            if (nextScopeId <= 0L) return;

            bool changed = false;
            for (int i = 0; i < ActiveContracts.Count; i++)
            {
                if (ActiveContracts[i].AnchorRackRefId == dyingRack.ReferenceId)
                {
                    ActiveContracts[i].AnchorRackRefId = nextScopeId;
                    changed = true;
                }
            }

            var ovcToMove = new List<(string oldKey, string newKey, int ratio)>();
            foreach (var kv in GroupOvercommitCap)
            {
                if (TryParseScopedGroupKey(kv.Key, out long ks, out string grp) && ks == dyingRack.ReferenceId)
                {
                    string newKey = MakeScopedGroupKey(nextScopeId, grp);
                    if (!string.IsNullOrEmpty(newKey) && !string.Equals(kv.Key, newKey, StringComparison.OrdinalIgnoreCase))
                        ovcToMove.Add((kv.Key, newKey, kv.Value));
                }
            }
            for (int i = 0; i < ovcToMove.Count; i++)
            {
                GroupOvercommitCap.Remove(ovcToMove[i].oldKey);
                if (!GroupOvercommitCap.ContainsKey(ovcToMove[i].newKey))
                    GroupOvercommitCap[ovcToMove[i].newKey] = ovcToMove[i].ratio;
                changed = true;
            }

            var rdToMove = new List<(string oldKey, string newKey)>();
            foreach (string raw in MsrResearchEngine.RdEnabledGroups)
            {
                if (TryParseScopedGroupKey(raw, out long ks, out string grp) && ks == dyingRack.ReferenceId)
                {
                    string newKey = MakeScopedGroupKey(nextScopeId, grp);
                    if (!string.IsNullOrEmpty(newKey) && !string.Equals(raw, newKey, StringComparison.OrdinalIgnoreCase))
                        rdToMove.Add((raw, newKey));
                }
            }
            for (int i = 0; i < rdToMove.Count; i++)
            {
                MsrResearchEngine.RdEnabledGroups.Remove(rdToMove[i].oldKey);
                MsrResearchEngine.RdEnabledGroups.Add(rdToMove[i].newKey);
                changed = true;
            }

            if (changed) _stateRevision++;
        }

        public static void OnGroupRenamed(string oldName, string newName) => OnGroupRenamed(0L, null, oldName, newName);

        public static void OnGroupRenamed(long scopeId, HashSet<long> networkRackIds, string oldName, string newName)
        {
            string cleanOld = MsrServerGroups.SanitizeGroupName(oldName);
            string cleanNew = MsrServerGroups.SanitizeGroupName(newName);
            if (string.IsNullOrEmpty(cleanOld) || string.IsNullOrEmpty(cleanNew)) return;
            bool changed = false;
            for (int i = 0; i < ActiveContracts.Count; i++)
            {
                MsrActiveContract c = ActiveContracts[i];
                if (networkRackIds != null && c.AnchorRackRefId != 0L && !networkRackIds.Contains(c.AnchorRackRefId))
                    continue;
                if (string.Equals(c.GroupName, cleanOld, StringComparison.OrdinalIgnoreCase))
                {
                    c.GroupName = cleanNew;
                    changed = true;
                }
                if (!string.IsNullOrEmpty(c.MigratingToGroup) &&
                    string.Equals(c.MigratingToGroup, cleanOld, StringComparison.OrdinalIgnoreCase))
                {
                    c.MigratingToGroup = cleanNew;
                    changed = true;
                }
            }

            string oldScoped = MakeScopedGroupKey(scopeId, cleanOld);
            string newScoped = MakeScopedGroupKey(scopeId, cleanNew);
            if (GroupOvercommitCap.TryGetValue(oldScoped, out int ovc))
            {
                GroupOvercommitCap.Remove(oldScoped);
                GroupOvercommitCap[newScoped] = ovc;
                changed = true;
            }
            string legacyOld = MakeScopedGroupKey(0L, cleanOld);
            if (scopeId > 0L && GroupOvercommitCap.TryGetValue(legacyOld, out int legacyOvc))
            {
                GroupOvercommitCap.Remove(legacyOld);
                GroupOvercommitCap[newScoped] = legacyOvc;
                var otherScopes = CollectActiveNetworkScopeIdsWithGroup(scopeId, cleanOld);
                for (int i = 0; i < otherScopes.Count; i++)
                {
                    string ok = MakeScopedGroupKey(otherScopes[i], cleanOld);
                    if (!GroupOvercommitCap.ContainsKey(ok))
                        GroupOvercommitCap[ok] = legacyOvc;
                }
                changed = true;
            }

            MsrResearchEngine.OnGroupRenamed(scopeId, cleanOld, cleanNew);
            if (changed) _stateRevision++;
        }

        public static int NormalizeOvercommitRatio(int raw)
        {
            if (raw <= 1) return 1;
            if (raw <= 2) return 2;
            if (raw <= 4) return 4;
            return 6;
        }

        public static int GetGroupOvercommitRatio(string groupName) => GetGroupOvercommitRatio(0L, groupName);

        public static int GetGroupOvercommitRatio(long scopeId, string groupName)
        {
            string scoped = MakeScopedGroupKey(scopeId, groupName);
            if (!string.IsNullOrEmpty(scoped) && GroupOvercommitCap.TryGetValue(scoped, out int r))
                return NormalizeOvercommitRatio(r);
            if (scopeId > 0L)
            {
                string legacy = MakeScopedGroupKey(0L, groupName);
                if (!string.IsNullOrEmpty(legacy) && GroupOvercommitCap.TryGetValue(legacy, out r))
                    return NormalizeOvercommitRatio(r);
            }
            return DefaultOvercommitRatio;
        }

        public static void SetGroupOvercommitRatio(string groupName, int ratio) => SetGroupOvercommitRatio(0L, groupName, ratio);

        public static void SetGroupOvercommitRatio(long scopeId, string groupName, int ratio)
        {
            string key = MakeScopedGroupKey(scopeId, groupName);
            if (string.IsNullOrEmpty(key)) return;
            GroupOvercommitCap[key] = NormalizeOvercommitRatio(ratio);
            _stateRevision++;
        }

        public static void OnGroupDeleted(string groupName) => OnGroupDeleted(0L, groupName);

        public static void OnGroupDeleted(long scopeId, string groupName)
        {
            string clean = MsrServerGroups.SanitizeGroupName(groupName);
            if (string.IsNullOrEmpty(clean)) return;
            bool changed = GroupOvercommitCap.Remove(MakeScopedGroupKey(scopeId, clean));
            string legacy = MakeScopedGroupKey(0L, clean);
            if (scopeId > 0L && GroupOvercommitCap.TryGetValue(legacy, out int legacyOvc))
            {
                GroupOvercommitCap.Remove(legacy);
                var otherScopes = CollectActiveNetworkScopeIdsWithGroup(scopeId, clean);
                for (int i = 0; i < otherScopes.Count; i++)
                {
                    string ok = MakeScopedGroupKey(otherScopes[i], clean);
                    if (!GroupOvercommitCap.ContainsKey(ok))
                        GroupOvercommitCap[ok] = legacyOvc;
                }
                changed = true;
            }
            if (changed) _stateRevision++;
        }

        public static float GetUnitLoad(long unitRefId)
        {
            return UnitLoadByRefId.TryGetValue(unitRefId, out float v) ? v : 0f;
        }

        public static byte GetUnitLedFlags(long unitRefId)
        {
            return UnitLedFlagsByRefId.TryGetValue(unitRefId, out byte f) ? f : (byte)0;
        }

        public static float GetHostLiveCpuMhz(long computeUnitRefId)
        {
            return HostLiveCpuMhzByRefId.TryGetValue(computeUnitRefId, out float v) ? v : 0f;
        }

        public static int GetHostAllocatedVcpu(long computeUnitRefId)
        {
            return HostAllocatedVcpuByRefId.TryGetValue(computeUnitRefId, out int v) ? v : 0;
        }

        public static List<MsrVmInstance> GetHostedVms(long computeUnitRefId)
        {
            if (VmsByHostRefId.TryGetValue(computeUnitRefId, out var list))
                return list;
            return null;
        }

        internal static List<MsrRdVmEntry> GetRdVmsForSnapshot(MsrNetworkSnapshot snap)
        {
            var result = new List<MsrRdVmEntry>();
            if (snap == null || ActiveRdVms.Count == 0) return result;
            var rackIds = new HashSet<long>();
            for (int i = 0; i < snap.Racks.Count; i++)
                rackIds.Add(snap.Racks[i].ReferenceId);
            for (int i = 0; i < ActiveRdVms.Count; i++)
                if (rackIds.Contains(ActiveRdVms[i].HostRackRefId))
                    result.Add(ActiveRdVms[i]);
            return result;
        }

        public static int GetReputationRank(MsrHostingPathKind path)
        {
            int idx = (int)path;
            return (idx >= 0 && idx < Reputations.Length) ? Reputations[idx].Rank : 1;
        }

        public static int GetHighestRank()
        {
            int best = 1;
            for (int i = 0; i < Reputations.Length; i++)
                if (Reputations[i].Rank > best) best = Reputations[i].Rank;
            return best;
        }

        /// <summary>
        /// Returns all Active Contracts visible on the given Datacenter Console snapshot
        /// (strictly scoped to Server Groups &amp; Racks connected to this Data Cable network).
        /// </summary>
        internal static List<MsrActiveContract> GetContractsForSnapshot(MsrNetworkSnapshot snap)
        {
            var result = new List<MsrActiveContract>();
            if (snap == null) return result;

            var groupNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < snap.Groups.Count; i++)
                groupNames.Add(snap.Groups[i].GroupName);

            var rackIds = new HashSet<long>();
            for (int i = 0; i < snap.Racks.Count; i++)
                rackIds.Add(snap.Racks[i].ReferenceId);

            for (int i = 0; i < ActiveContracts.Count; i++)
            {
                MsrActiveContract c = ActiveContracts[i];
                bool match;
                if (c.AnchorRackRefId != 0L && DoesActiveRackExist(c.AnchorRackRefId))
                {
                    match = rackIds.Contains(c.AnchorRackRefId);
                }
                else
                {
                    match =
                        (!string.IsNullOrEmpty(c.GroupName) && groupNames.Contains(c.GroupName)) ||
                        (!string.IsNullOrEmpty(c.MigratingToGroup) && groupNames.Contains(c.MigratingToGroup));
                }
                if (match)
                    result.Add(c);
            }
            return result;
        }

        /// <summary>
        /// Sums all resource allocations committed to a Server Group (including incoming Live Migrations reserving headroom).
        /// </summary>
        internal static MsrGroupAllocation ComputeGroupAllocation(
            MsrNetworkSnapshot snap, string groupName, int excludeContractId = 0)
        {
            var alloc = new MsrGroupAllocation();
            if (snap == null || string.IsNullOrEmpty(groupName)) return alloc;

            long scopeId = GetNetworkScopeId(snap);
            alloc.OvercommitCapRatio = GetGroupOvercommitRatio(scopeId, groupName);

            List<MsrActiveContract> netContracts = GetContractsForSnapshot(snap);
            for (int i = 0; i < netContracts.Count; i++)
            {
                MsrActiveContract c = netContracts[i];
                if (c.ContractId == excludeContractId) continue;

                bool hostedHere = string.Equals(c.GroupName, groupName, StringComparison.OrdinalIgnoreCase);
                bool migratingIn = c.Phase == MsrContractPhase.Migrating &&
                                   string.Equals(c.MigratingToGroup, groupName, StringComparison.OrdinalIgnoreCase);

                if (!hostedHere && !migratingIn) continue;

                if (hostedHere) alloc.ActiveContractCount++;
                if (migratingIn) alloc.IncomingMigrationCount++;
                if (hostedHere && c.PendingOrder != null) alloc.PendingOrderCount++;

                alloc.TotalVmCount += c.Vms.Count;
                alloc.RunningVmCount += c.RunningVmCount;
                alloc.CommittedCpuCores += c.TotalCpuCores;
                if (hostedHere)
                {
                    alloc.ContractDemandCpuMhz += c.TotalDemandCpuMhz;
                    alloc.ContractLiveCpuMhz += c.TotalLiveCpuMhz;
                }
                alloc.CommittedRamGb += c.TotalRamGb;
                alloc.CommittedGpuTflops += c.TotalGpuTflops;
                alloc.CommittedGpuVramGb += c.TotalGpuVramGb;
                alloc.CommittedStorageTb += c.TotalStorageTb;
                alloc.CommittedStorageIoGbps += c.TotalStorageIoGbps;
                alloc.CommittedWanGbps += c.TotalWanGbps;
            }

            // Check live physical MHz contention against this Group's online CPU MHz pool
            for (int g = 0; g < snap.Groups.Count; g++)
            {
                if (string.Equals(snap.Groups[g].GroupName, groupName, StringComparison.OrdinalIgnoreCase))
                {
                    float poolMhz = snap.Groups[g].OnlineCpuMhz;
                    if (poolMhz > 1f && alloc.ContractDemandCpuMhz > poolMhz * 1.01f)
                        alloc.HasCpuContention = true;
                    break;
                }
            }

            float rdTb = MsrResearchEngine.GetGroupRdStorageUsedTb(scopeId, groupName);
            if (rdTb > 0.01f)
            {
                alloc.RdStorageTb = rdTb;
                alloc.CommittedStorageTb += rdTb;
            }

            List<MsrRdVmEntry> rdList = null;
            string rdScopeKey = MakeScopedGroupKey(scopeId, groupName);
            if ((string.IsNullOrEmpty(rdScopeKey) || !RdVmsByGroup.TryGetValue(rdScopeKey, out rdList)) &&
                scopeId > 0L)
            {
                RdVmsByGroup.TryGetValue(MakeScopedGroupKey(0L, groupName), out rdList);
            }
            if (rdList != null)
            {
                var rackIds = new HashSet<long>();
                for (int r = 0; r < snap.Racks.Count; r++)
                    rackIds.Add(snap.Racks[r].ReferenceId);

                for (int i = 0; i < rdList.Count; i++)
                {
                    if (!rackIds.Contains(rdList[i].HostRackRefId)) continue;
                    MsrVmInstance vm = rdList[i].Vm;
                    alloc.RdVmCount++;
                    if (vm.IsHoldingPoolResources)
                    {
                        alloc.RdCpuCores += vm.CpuCores;
                        alloc.RdLiveCpuMhz += vm.LiveCpuMhz;
                        alloc.RdRamGb += vm.RamGb;
                        alloc.RdGpuTflops += vm.GpuTflops;
                        alloc.RdGpuVramGb += vm.GpuVramGb;
                    }
                }
            }
            return alloc;
        }

        internal static float ComputeNetworkCommittedWanGbps(MsrNetworkSnapshot snap, int excludeContractId = 0)
        {
            if (snap == null) return 0f;
            float sum = 0f;
            List<MsrActiveContract> list = GetContractsForSnapshot(snap);
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i].ContractId == excludeContractId) continue;
                sum += list[i].TotalWanGbps;
            }
            return sum;
        }

        /// <summary>
        /// Validates whether a Server Group + its parent Data Cable network can fit an Offer,
        /// an incoming Live Migration, or a Scale-Up Change Order.
        /// </summary>
        internal static bool CanGroupFit(
            MsrNetworkSnapshot snap,
            string groupName,
            int addCpu,
            int addRam,
            float addGpuTf,
            int addGpuVram,
            float addStorageTb,
            float addStorageIoGbps,
            float addWanGbps,
            int minWanTier,
            bool reqPinFirewall,
            bool reqBlackBoxL2,
            bool requireWanForDownload,
            int excludeContractId,
            out string reason)
        {
            reason = string.Empty;
            if (snap == null)
            {
                reason = "No network snapshot";
                return false;
            }

            MsrGroupSnapshot grp = null;
            for (int i = 0; i < snap.Groups.Count; i++)
            {
                if (string.Equals(snap.Groups[i].GroupName, groupName, StringComparison.OrdinalIgnoreCase))
                {
                    grp = snap.Groups[i];
                    break;
                }
            }

            if (grp == null)
            {
                reason = $"Group '{groupName}' not found";
                return false;
            }

            if (grp.OnlineComputeCount <= 0 && (addCpu > 0 || addRam > 0 || addGpuTf > 0f))
            {
                reason = "No online Compute Server in group";
                return false;
            }

            if (grp.OnlineStorageCount <= 0 && addStorageTb > 0f)
            {
                reason = "No online Storage Server in group";
                return false;
            }

            // Shared Network Fabric checks
            if (snap.TotalLanMaxServers <= 0 || snap.LanCapacityShortfall)
            {
                reason = snap.TotalLanMaxServers <= 0
                    ? "Install a LAN Switch Module on this network"
                    : $"LAN over-subscribed ({snap.ManagedServers}/{snap.TotalLanMaxServers} servers)";
                return false;
            }

            if (requireWanForDownload && snap.TotalWanBandwidthGbps <= 0.01f)
            {
                reason = "Install a WAN Uplink Module to download contracts";
                return false;
            }

            if (minWanTier > 0 && snap.BestWanTier < minWanTier)
            {
                reason = $"Requires T{minWanTier}+ WAN Uplink (<= {MsrHardwareSpecs.GetWan(minWanTier).LatencyMs}ms)";
                return false;
            }

            if (reqBlackBoxL2 && snap.SecurityLevel != MsrSecurityLevel.HardenedBlackBox)
            {
                if (!snap.HasFirewall || !snap.PrimaryFirewallRackOnline)
                    reason = "Install & power a Firewall Module, then set PIN ON + Wireless OFF (Security tab)";
                else if (!snap.HasPin && snap.WirelessEnabled)
                    reason = "Security tab: enable PIN + turn Wireless OFF on Firewall";
                else if (!snap.HasPin)
                    reason = "Security tab: enable PIN on Firewall";
                else
                    reason = "Security tab: turn Wireless OFF on Firewall";
                return false;
            }

            if (reqPinFirewall && !(snap.HasFirewall && snap.HasPin && snap.PrimaryFirewallRackOnline))
            {
                reason = (!snap.HasFirewall || !snap.PrimaryFirewallRackOnline)
                    ? "Install & power a Firewall Module, then enable PIN (Security tab)"
                    : "Security tab: enable PIN on Firewall";
                return false;
            }

            MsrGroupAllocation used = ComputeGroupAllocation(snap, grp.GroupName, excludeContractId);

            long scopeId = GetNetworkScopeId(snap);
            int overcommitCap = GetGroupOvercommitRatio(scopeId, grp.GroupName);
            int maxVcpuPool = grp.OnlineCpuCores * overcommitCap;
            if (used.CommittedCpuCores + addCpu > maxVcpuPool)
            {
                int needVcpu = (used.CommittedCpuCores + addCpu) - maxVcpuPool;
                reason = overcommitCap < 6
                    ? $"Need +{needVcpu} vCPU (or raise {overcommitCap}:1 cap)"
                    : $"Need +{needVcpu} vCPU (at max {overcommitCap}:1 cap)";
                return false;
            }
            if (used.CommittedRamGb + addRam > grp.OnlineRamGb)
            {
                reason = $"Need +{MsrHardwareSpecs.FormatCapacityGb((used.CommittedRamGb + addRam) - grp.OnlineRamGb)} RAM";
                return false;
            }
            if (used.CommittedGpuTflops + addGpuTf > grp.OnlineGpuTflops + 0.05f)
            {
                reason = $"Need +{(used.CommittedGpuTflops + addGpuTf) - grp.OnlineGpuTflops:F0} TF GPU";
                return false;
            }
            if (used.CommittedGpuVramGb + addGpuVram > grp.OnlineGpuVramGb)
            {
                reason = $"Need +{(used.CommittedGpuVramGb + addGpuVram) - grp.OnlineGpuVramGb} GB VRAM";
                return false;
            }
            if (used.CommittedStorageTb + addStorageTb > grp.OnlineStorageTb + 0.05f)
            {
                reason = $"Need +{(used.CommittedStorageTb + addStorageTb) - grp.OnlineStorageTb:F1} TB SSD";
                return false;
            }
            if (used.CommittedStorageIoGbps + addStorageIoGbps > grp.OnlineStorageThroughputGbps + 0.05f)
            {
                reason = $"Need +{(used.CommittedStorageIoGbps + addStorageIoGbps) - grp.OnlineStorageThroughputGbps:F1} GB/s SAN I/O";
                return false;
            }

            if (addWanGbps > 0.01f)
            {
                float netWanUsed = ComputeNetworkCommittedWanGbps(snap, excludeContractId);
                if (netWanUsed + addWanGbps > snap.TotalWanBandwidthGbps + 0.05f)
                {
                    reason = $"Need +{(netWanUsed + addWanGbps) - snap.TotalWanBandwidthGbps:F1} Gbps WAN";
                    return false;
                }
            }

            return true;
        }

        internal static bool CanAcceptOffer(MsrNetworkSnapshot snap, MsrContractOffer offer, string groupName, out string reason)
        {
            if (offer == null)
            {
                reason = "Offer unavailable";
                return false;
            }
            return CanGroupFit(
                snap, groupName,
                offer.StartCpuCores, offer.StartRamGb, offer.StartGpuTflops, offer.StartGpuVramGb,
                offer.StartTotalStorageTb, offer.StartStorageIoGbps, offer.StartWanGbps,
                offer.MinWanTier, offer.RequiresPinFirewall, offer.RequiresBlackBoxL2,
                requireWanForDownload: true, excludeContractId: 0, out reason);
        }

        internal static bool CanMigrateContractTo(MsrNetworkSnapshot snap, MsrActiveContract contract, string destGroup, out string reason)
        {
            if (contract == null)
            {
                reason = "Contract not found";
                return false;
            }
            if (contract.Phase != MsrContractPhase.Running)
            {
                reason = $"Cannot migrate while {contract.Phase}";
                return false;
            }
            if (string.Equals(contract.GroupName, destGroup, StringComparison.OrdinalIgnoreCase))
            {
                reason = "Already in this Group";
                return false;
            }
            return CanGroupFit(
                snap, destGroup,
                contract.TotalCpuCores, contract.TotalRamGb, contract.TotalGpuTflops, contract.TotalGpuVramGb,
                contract.TotalStorageTb, contract.TotalStorageIoGbps, 0f, // WAN stays on same Data Cable network
                contract.MinWanTier, contract.RequiresPinFirewall, contract.RequiresBlackBoxL2,
                requireWanForDownload: false, excludeContractId: contract.ContractId, out reason);
        }

        internal static bool CanApproveChangeOrder(MsrNetworkSnapshot snap, MsrActiveContract contract, out string reason)
        {
            if (contract == null || contract.PendingOrder == null)
            {
                reason = "No pending Change Order";
                return false;
            }
            MsrChangeOrder ord = contract.PendingOrder;
            if (ord.IsScaleDown)
            {
                reason = string.Empty;
                return true;
            }

            int addVms = Math.Max(0, ord.DeltaVms);
            MsrVmAggregateSpec delta = MsrContractGenerator.ComputeScaleUpAggregate(contract, addVms);
            float addTb = delta.StorageTb + Math.Max(0f, ord.DeltaExtraStorageTb);
            return CanGroupFit(
                snap, contract.GroupName,
                delta.CpuCores,
                delta.RamGb,
                delta.GpuTflops,
                delta.GpuVramGb,
                addTb,
                delta.StorageIoGbps,
                delta.WanGbps,
                contract.MinWanTier, contract.RequiresPinFirewall, contract.RequiresBlackBoxL2,
                requireWanForDownload: addVms > 0 || ord.DeltaExtraStorageTb > 0.1f,
                excludeContractId: 0, out reason);
        }

        // =====================================================================
        // PLAYER / RPC COMMAND HANDLERS (Idempotent & Authoritative)
        // =====================================================================
        internal static bool AcceptOffer(MsrNetworkSnapshot snap, int offerId, string groupName, out string feedback)
        {
            EnsureOffersPopulated();
            MsrContractOffer offer = null;
            int offerIdx = -1;
            for (int i = 0; i < AvailableOffers.Count; i++)
            {
                if (AvailableOffers[i].OfferId == offerId)
                {
                    offer = AvailableOffers[i];
                    offerIdx = i;
                    break;
                }
            }
            if (offer == null)
            {
                feedback = "Contract offer already accepted or expired.";
                return false;
            }

            string cleanGroup = MsrServerGroups.SanitizeGroupName(groupName);
            if (!CanAcceptOffer(snap, offer, cleanGroup, out string reason))
            {
                feedback = reason;
                return false;
            }

            long anchorRackId = FindGroupAnchorRackId(snap, cleanGroup);
            int contractId = _nextContractId++;
            var usedPrefixes = CollectActiveDeploymentPrefixes();
            string deployPrefix = MsrContractGenerator.BuildDeploymentPrefix(offer.ClientName, offer.Title, contractId, usedPrefixes);
            var active = new MsrActiveContract
            {
                ContractId = contractId,
                ClientName = offer.ClientName,
                Title = offer.Title,
                VmPrefix = deployPrefix,
                Path = offer.Path,
                Mode = offer.Mode,
                Tier = offer.Tier,
                GroupName = cleanGroup,
                AnchorRackRefId = anchorRackId,
                AutoApproveScaling = false,
                MinVms = offer.MinVms,
                MaxVms = offer.MaxVms,
                MinExtraStorageTb = offer.MinExtraStorageTb,
                MaxExtraStorageTb = offer.MaxExtraStorageTb,
                CurrentExtraStorageTb = offer.StartExtraStorageTb,
                VmCpuCores = offer.VmCpuCores,
                VmRamGb = offer.VmRamGb,
                VmGpuTflops = offer.VmGpuTflops,
                VmGpuVramGb = offer.VmGpuVramGb,
                VmStorageTb = offer.VmStorageTb,
                VmStorageIoGbps = offer.VmStorageIoGbps,
                VmWanGbps = offer.VmWanGbps,
                MinWanTier = offer.MinWanTier,
                RequiresPinFirewall = offer.RequiresPinFirewall,
                RequiresBlackBoxL2 = offer.RequiresBlackBoxL2,
                StrictZeroThrottle = offer.StrictZeroThrottle,
                ExpansionVmDownloadGb = offer.ExpansionVmDownloadGb,
                UploadResultGb = offer.UploadResultGb,
                Phase = MsrContractPhase.Downloading,
                SlaHealth = 100f,
                TransferTotalGb = Math.Max(1f, offer.InitialDownloadGb),
                TransferDoneGb = 0f,
                BatchTotalUnits = offer.BatchComputeWorkUnits,
                BatchProgressUnits = 0f,
                BatchDeadlineRemainingSec = offer.BatchDeadlineSeconds,
                BasePayoutPerCycle = offer.PayoutPerCycle,
                CurrentPayoutPerCycle = offer.PayoutPerCycle,
                ReputationReward = offer.ReputationReward,
                NextScalingTimerSec = 95f + Rng.Next(65),
                HealthNote = "Downloading initial VM images over WAN..."
            };

            for (int v = 0; v < offer.StartVms; v++)
            {
                active.Vms.Add(CreateVmFromTemplate(active, MsrVmStatus.Downloading, downloadGb: 0f));
            }

            ActiveContracts.Add(active);
            AvailableOffers.RemoveAt(offerIdx);

            // Immediately replenish one fresh non-duplicate offer of the same path so board stays rich & varied
            int rank = GetReputationRank(offer.Path);
            int nextTier = MsrContractGenerator.PickTierForRank(rank, offer.Path, Rng, preferEntry: false);
            AvailableOffers.Add(MsrContractGenerator.CreateOffer(
                offer.Path, nextTier, _nextOfferId++, Rng, BuildExcludedOfferTitles(includeAvailableOffers: true)));

            _stateRevision++;
            feedback = $"Accepted '{active.Title}' onto '{cleanGroup}' — downloading {active.TransferTotalGb:F1} GB...";
            return true;
        }

        internal static bool StartContractMigration(MsrNetworkSnapshot snap, int contractId, string destGroup, out string feedback)
        {
            MsrActiveContract c = FindActiveContract(contractId);
            if (c == null)
            {
                feedback = "Contract not found.";
                return false;
            }
            string cleanDest = MsrServerGroups.SanitizeGroupName(destGroup);
            if (!CanMigrateContractTo(snap, c, cleanDest, out string reason))
            {
                feedback = reason;
                return false;
            }

            c.Phase = MsrContractPhase.Migrating;
            c.MigratingToGroup = cleanDest;
            c.MigrationTotalGb = c.ComputeMigrationPayloadGb();
            c.MigrationDoneGb = 0f;
            c.LastMigrationRateGBps = 0f;
            c.MigrationBottleneck = "Initializing...";
            c.HealthNote = $"Live migrating to '{cleanDest}'";
            for (int i = 0; i < c.Vms.Count; i++)
                if (c.Vms[i].Status == MsrVmStatus.Running)
                    c.Vms[i].Status = MsrVmStatus.Migrating;

            _stateRevision++;
            feedback = $"Live migrating '{c.Title}' ({c.MigrationTotalGb:F0} GB) -> '{cleanDest}'.";
            return true;
        }

        internal static int EvacuateGroup(MsrNetworkSnapshot snap, string srcGroup, string destGroup, out string feedback)
        {
            string cleanSrc = MsrServerGroups.SanitizeGroupName(srcGroup);
            string cleanDst = MsrServerGroups.SanitizeGroupName(destGroup);
            if (string.IsNullOrEmpty(cleanSrc) || string.IsNullOrEmpty(cleanDst) ||
                string.Equals(cleanSrc, cleanDst, StringComparison.OrdinalIgnoreCase))
            {
                feedback = "Choose a different destination Group.";
                return 0;
            }

            int started = 0;
            string lastErr = string.Empty;
            List<MsrActiveContract> list = GetContractsForSnapshot(snap);
            for (int i = 0; i < list.Count; i++)
            {
                MsrActiveContract c = list[i];
                if (!string.Equals(c.GroupName, cleanSrc, StringComparison.OrdinalIgnoreCase)) continue;
                if (c.Phase != MsrContractPhase.Running) continue;
                if (StartContractMigration(snap, c.ContractId, cleanDst, out string err))
                    started++;
                else
                    lastErr = err;
            }

            feedback = started > 0
                ? $"Started live migration of {started} contract(s) from '{cleanSrc}' -> '{cleanDst}'."
                : (string.IsNullOrEmpty(lastErr) ? $"No running contracts in '{cleanSrc}' to evacuate." : $"Evacuation blocked: {lastErr}");
            return started;
        }

        internal static bool ResolveChangeOrder(MsrNetworkSnapshot snap, int contractId, int expectedOrderId, bool approve, out string feedback)
        {
            MsrActiveContract c = FindActiveContract(contractId);
            if (c == null || c.PendingOrder == null)
            {
                feedback = "No pending Change Order on this contract.";
                return false;
            }
            if (expectedOrderId > 0 && c.PendingOrder.OrderId != expectedOrderId)
            {
                feedback = "Change Order already processed.";
                return false;
            }

            MsrChangeOrder ord = c.PendingOrder;
            if (!approve)
            {
                if (ord.IsScaleDown)
                {
                    // Customer always reclaims scale-down capacity when declined or expired
                    ApplyScaleDown(c, ord);
                    feedback = $"Released {Math.Abs(ord.DeltaVms)} VM(s) / {Math.Abs(ord.DeltaExtraStorageTb):F0} TB per customer scale-down.";
                }
                else
                {
                    c.PendingOrder = null;
                    c.NextScalingTimerSec = 110f + Rng.Next(70);
                    feedback = $"Declined expansion for '{c.Title}'.";
                }
                _stateRevision++;
                return true;
            }

            if (ord.IsScaleDown)
            {
                ApplyScaleDown(c, ord);
                _stateRevision++;
                feedback = $"Approved scale-down on '{c.Title}'.";
                return true;
            }

            if (!CanApproveChangeOrder(snap, c, out string reason))
            {
                feedback = reason;
                return false;
            }

            ApplyScaleUp(c, ord);
            _stateRevision++;
            feedback = $"Approved expansion on '{c.Title}' — downloading new capacity over WAN.";
            return true;
        }

        internal static void SetAutoApprove(int contractId, bool enabled)
        {
            MsrActiveContract c = FindActiveContract(contractId);
            if (c == null) return;
            c.AutoApproveScaling = enabled;
            _stateRevision++;
        }

        internal static bool CancelContract(int contractId, out string feedback, bool forceImmediate = false)
        {
            for (int i = 0; i < ActiveContracts.Count; i++)
            {
                if (ActiveContracts[i].ContractId == contractId)
                {
                    MsrActiveContract c = ActiveContracts[i];

                    // Long-term SLA hosting contracts enter a graceful Termination Notice & Offboarding window
                    // (customer migrates VMs & SAN volumes off-world over WAN before decommissioning!)
                    bool needsOffboard = !forceImmediate &&
                                         c.Mode == MsrWorkloadMode.SlaContinuous &&
                                         (c.Phase == MsrContractPhase.Running || c.Phase == MsrContractPhase.Migrating);
                    if (needsOffboard)
                    {
                        float offboardGb = c.ComputeOffboardPayloadGb();
                        c.Phase = MsrContractPhase.Terminating;
                        c.PendingOrder = null;
                        c.MigratingToGroup = string.Empty;
                        c.MigrationTotalGb = 0f;
                        c.MigrationDoneGb = 0f;
                        c.TransferTotalGb = offboardGb;
                        c.TransferDoneGb = 0f;
                        c.LastTransferRateGBps = 0f;
                        c.TransferBottleneck = "Preparing offboard...";
                        c.BatchDeadlineRemainingSec = Mathf.Clamp(offboardGb * 12f + 90f, 150f, 420f);
                        c.NextScalingTimerSec = Math.Max(1, c.Vms.Count); // stores initial VM count for staggered shutdown!
                        c.HealthNote = $"Termination notice sent — offboarding {offboardGb:F1} GB over WAN...";
                        _stateRevision++;
                        feedback = $"Sent termination notice for '{c.Title}' — customer migrating VMs & SAN off-world ({offboardGb:F1} GB).";
                        return true;
                    }

                    // Force-cut during active offboarding incurs a Reputation penalty
                    bool forcedMidOffboard = c.Phase == MsrContractPhase.Terminating;
                    ActiveContracts.RemoveAt(i);
                    int repDelta = 0;
                    if (forcedMidOffboard)
                    {
                        int repLoss = Math.Max(4, c.ReputationReward / 4);
                        int pIdx = (int)c.Path;
                        if (pIdx >= 0 && pIdx < Reputations.Length)
                            Reputations[pIdx].Xp = Math.Max(0, Reputations[pIdx].Xp - repLoss);
                        repDelta = -repLoss;
                    }
                    RecordHistory(c, succeeded: false, repDelta: repDelta,
                        forcedMidOffboard ? "Force-cut before customer offboard completed" : "Terminated by operator");
                    _stateRevision++;
                    feedback = forcedMidOffboard
                        ? $"Force-terminated '{c.Title}' immediately ({repDelta} Rep)."
                        : $"Terminated contract '{c.Title}' and freed all VMs.";
                    return true;
                }
            }
            feedback = "Contract not found.";
            return false;
        }

        /// <summary>
        /// Idempotently withdraws up to requestedAmount from AccountCredits onto one or more
        /// vanilla Stationeers CreditCards (capped at CreditCard.MAX_CURRENCY = 100,000 Cr per card).
        /// Deduplicated by txId so echoed MotherboardCommand RPCs in multiplayer never double-pay!
        /// </summary>
        internal static bool ExecuteCardPayout(
            int txId, long requestedAmount, long[] cardRefIds, out long totalPaid, out int cardsCredited, out string feedback)
        {
            totalPaid = 0L;
            cardsCredited = 0;
            feedback = string.Empty;

            if (txId != 0 && !ProcessedPayoutTxIds.Add(txId))
                return false; // Already applied (e.g. multiplayer RPC echo)

            if (AccountCredits <= 0L)
            {
                feedback = "No Datacenter Account Credits available to withdraw.";
                return false;
            }
            if (requestedAmount <= 0L || cardRefIds == null || cardRefIds.Length == 0)
            {
                feedback = "No target Credit Card selected.";
                return false;
            }

            long remaining = Math.Min(requestedAmount, AccountCredits);
            var usedCardIds = new HashSet<long>();

            for (int i = 0; i < cardRefIds.Length && remaining > 0L && AccountCredits > 0L; i++)
            {
                long id = cardRefIds[i];
                if (id == 0L || !usedCardIds.Add(id)) continue;
                if (!Thing.TryFind(id, out Thing thing) || !(thing is CreditCard card) || card.IsBeingDestroyed)
                    continue;

                int room = Mathf.Max(0, CreditCard.MAX_CURRENCY - Mathf.CeilToInt(card.Currency - 0.001f));
                if (room <= 0) continue;

                long transfer = Math.Min(remaining, Math.Min(AccountCredits, (long)room));
                if (transfer <= 0L) continue;

                AccountCredits -= transfer;
                card.Currency = Mathf.Min(CreditCard.MAX_CURRENCY, card.Currency + transfer);
                remaining -= transfer;
                totalPaid += transfer;
                cardsCredited++;
            }

            if (totalPaid > 0L)
            {
                _stateRevision++;
                feedback = cardsCredited == 1
                    ? $"Paid out {totalPaid:N0} Cr to Credit Card."
                    : $"Paid out {totalPaid:N0} Cr across {cardsCredited} Credit Cards.";
                return true;
            }

            feedback = "Selected Credit Card(s) are already at the 100,000 Cr cap.";
            return false;
        }

        private static void ApplyScaleUp(MsrActiveContract c, MsrChangeOrder ord)
        {
            int addVms = Math.Max(0, ord.DeltaVms);
            float dlPerVm = Math.Max(1f, c.ExpansionVmDownloadGb);
            for (int i = 0; i < addVms; i++)
                c.Vms.Add(CreateVmFromTemplate(c, MsrVmStatus.Downloading, downloadGb: dlPerVm));

            if (ord.DeltaExtraStorageTb > 0.01f)
            {
                c.CurrentExtraStorageTb = Mathf.Min(c.MaxExtraStorageTb, c.CurrentExtraStorageTb + ord.DeltaExtraStorageTb);
                // If storage-only expansion (no new VMs), attach a compressed ingest stream to VM[0]
                if (addVms == 0 && c.Vms.Count > 0)
                {
                    c.Vms[0].DownloadTotalGb = Mathf.Clamp(ord.DeltaExtraStorageTb * 0.18f, 1.5f, 320f);
                    c.Vms[0].DownloadDoneGb = 0f;
                    c.Vms[0].Status = MsrVmStatus.Downloading;
                }
            }

            c.CurrentPayoutPerCycle = Math.Max(5, c.CurrentPayoutPerCycle + ord.DeltaPayoutPerCycle);
            c.PendingOrder = null;
            c.NextScalingTimerSec = 100f + Rng.Next(80);
        }

        private static void ApplyScaleDown(MsrActiveContract c, MsrChangeOrder ord)
        {
            int removeVms = Math.Max(0, -ord.DeltaVms);
            int activeLeft = c.ActiveVmCount;
            int marked = 0;

            MsrContractGenerator.GetTopologyRoles(c.Path, c.Title, out _, out string[] scaleRoles);
            var scaleRoleSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (scaleRoles != null)
            {
                for (int r = 0; r < scaleRoles.Length; r++)
                    scaleRoleSet.Add(scaleRoles[r]);
            }

            // Pass 0: drain scale-role worker replicas first (preserves core lb/auth/db/ctrl nodes!)
            // Pass 1: drain any non-Control nodes next; Pass 2: fallback to any remaining node above MinVms.
            for (int pass = 0; pass < 3 && marked < removeVms && activeLeft > c.MinVms; pass++)
            {
                for (int i = c.Vms.Count - 1; i >= 0 && marked < removeVms && activeLeft > c.MinVms; i--)
                {
                    MsrVmInstance vm = c.Vms[i];
                    if (vm.Status == MsrVmStatus.ShuttingDown) continue;

                    string role = MsrContractGenerator.ExtractRoleFromVmName(vm.Name);
                    MsrVmClass cls = MsrContractGenerator.GetEffectiveVmClass(vm.Name, vm.GpuTflops);
                    if (pass == 0 && !scaleRoleSet.Contains(role)) continue;
                    if (pass == 1 && cls == MsrVmClass.Control) continue;

                    vm.Status = MsrVmStatus.ShuttingDown;
                    vm.LifecycleProgress = 0f;
                    vm.LifecycleDurationSec = 3.5f + marked * 1.2f;
                    vm.StatusNote = "Draining sessions 0%";
                    marked++;
                    activeLeft--;
                }
            }

            if (ord.DeltaExtraStorageTb < -0.01f)
                c.CurrentExtraStorageTb = Mathf.Max(c.MinExtraStorageTb, c.CurrentExtraStorageTb + ord.DeltaExtraStorageTb);

            c.CurrentPayoutPerCycle = Math.Max(5, c.CurrentPayoutPerCycle + ord.DeltaPayoutPerCycle);
            c.PendingOrder = null;
            c.NextScalingTimerSec = 100f + Rng.Next(80);
        }

        private static float ComputeContractCloneSeconds(MsrActiveContract c)
        {
            return 2.8f + Mathf.Clamp(c != null ? c.Tier : 1, 1, 4) * 0.7f;
        }

        private static float ComputeRdCloneSeconds(MsrResearchNode node)
        {
            return 3.0f + Mathf.Clamp(node != null ? node.TargetTier : 2, 1, 4) * 0.6f;
        }

        private static HashSet<string> CollectActiveDeploymentPrefixes()
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < ActiveContracts.Count; i++)
            {
                if (!string.IsNullOrEmpty(ActiveContracts[i].VmPrefix))
                    set.Add(ActiveContracts[i].VmPrefix);
            }
            return set;
        }

        private static void UpgradeLegacyVmNames()
        {
            var usedPrefixes = CollectActiveDeploymentPrefixes();
            for (int i = 0; i < ActiveContracts.Count; i++)
            {
                MsrActiveContract c = ActiveContracts[i];
                if (!MsrContractGenerator.IsLegacyGenericPrefix(c.VmPrefix)) continue;

                string newPrefix = MsrContractGenerator.BuildDeploymentPrefix(c.ClientName, c.Title, c.ContractId, usedPrefixes);
                usedPrefixes.Add(newPrefix);
                c.VmPrefix = newPrefix;

                // Clear old names first so per-role numbering starts cleanly from -01
                for (int v = 0; v < c.Vms.Count; v++)
                    c.Vms[v].Name = string.Empty;
                for (int v = 0; v < c.Vms.Count; v++)
                    c.Vms[v].Name = MsrContractGenerator.NextTopologyVmName(c, forcedSlotIndex: v);

                c.NextVmSequence = Math.Max(c.NextVmSequence, c.Vms.Count + 1);
            }
        }

        private static MsrVmInstance CreateVmFromTemplate(MsrActiveContract c, MsrVmStatus initialStatus, float downloadGb)
        {
            int slotIndex = Math.Max(0, c.NextVmSequence - 1);
            string vmName = MsrContractGenerator.NextTopologyVmName(c);
            string role = MsrContractGenerator.ExtractRoleFromVmName(vmName);
            MsrVmSpec spec = MsrContractGenerator.ComputeVmSpecForActiveSlot(c, slotIndex, role);
            return new MsrVmInstance
            {
                VmId = _nextVmId++,
                Name = vmName,
                CpuCores = spec.CpuCores,
                RamGb = spec.RamGb,
                GpuTflops = spec.GpuTflops,
                GpuVramGb = spec.GpuVramGb,
                StorageTb = spec.StorageTb,
                StorageIoGbps = spec.StorageIoGbps,
                WanGbps = spec.WanGbps,
                Status = initialStatus,
                StatusNote = initialStatus == MsrVmStatus.Downloading ? "Downloading image" : string.Empty,
                DownloadTotalGb = downloadGb,
                DownloadDoneGb = 0f
            };
        }

        private static MsrActiveContract FindActiveContract(int contractId)
        {
            for (int i = 0; i < ActiveContracts.Count; i++)
                if (ActiveContracts[i].ContractId == contractId) return ActiveContracts[i];
            return null;
        }

        private static long FindGroupAnchorRackId(MsrNetworkSnapshot snap, string groupName)
        {
            if (snap == null) return 0L;
            long scopeId = GetNetworkScopeId(snap);
            if (scopeId > 0L) return scopeId;
            for (int i = 0; i < snap.Groups.Count; i++)
            {
                if (string.Equals(snap.Groups[i].GroupName, groupName, StringComparison.OrdinalIgnoreCase) &&
                    snap.Groups[i].Members.Count > 0)
                    return snap.Groups[i].Members[0].Rack.ReferenceId;
            }
            return snap.Racks.Count > 0 ? snap.Racks[0].ReferenceId : 0L;
        }

        // =====================================================================
        // LIVE 0.5-SECOND HYPERVISOR TICK (Main Thread, World-Wide per Network)
        // =====================================================================
        internal static void UpdateFrame(float unscaledDt)
        {
            bool running = GameManager.GameState == GameState.Running;
            if (!running)
            {
                if (_wasRunning)
                {
                    _wasRunning = false;
                    HasImportedWorldSimThisLoad = false;
                    ResetAll();
                }
                return;
            }

            if (!_wasRunning)
            {
                _wasRunning = true;
                EnsureOffersPopulated();
            }

            // Only advance simulation state on host/singleplayer (clients still read synced state)
            if (!GameManager.RunSimulation) return;

            float clampedDt = Mathf.Clamp(unscaledDt, 0f, 0.25f);
            _tickAccumulator += clampedDt;
            _networkSyncAccumulator += clampedDt;

            if (_tickAccumulator >= TickIntervalSeconds)
            {
                float dt = Mathf.Min(_tickAccumulator, 2.0f);
                _tickAccumulator = 0f;
                StepSimulation(dt);
            }

            if (NetworkManager.IsServer && NetworkBase.Clients.Count > 0 &&
                (_networkSyncImmediateRequested || _networkSyncAccumulator >= NetworkSyncIntervalSeconds))
            {
                _networkSyncImmediateRequested = false;
                _networkSyncAccumulator = 0f;
                DispatchNetworkSimSync();
            }
        }

        private static void DispatchNetworkSimSync()
        {
            MsrRack12U primaryRack = FindPrimaryPersistenceRack();
            if (primaryRack != null)
            {
                primaryRack.QueueNetworkSimSync();
                return;
            }
            FindPrimaryFallbackMotherboard()?.QueueNetworkSimSync();
        }

        private sealed class ComputeHostSlot
        {
            public MsrComputeServer Server;
            public MsrRack12U Rack;
            public MsrUnitCapacity Cap;
            public int MaxVcpu;        // Physical cores * Group Overcommit Cap
            public int FreeCpu;        // Remaining allocatable vCPU slots
            public float TotalCpuMhz;  // Thermal-adjusted physical MHz pool
            public float UsedCpuMhz;   // Live customer demanded MHz on this host
            public int FreeRam;        // Strict 1:1 ECC RAM
            public float FreeGpuTf;    // Strict 1:1 GPU TFLOPS
            public int FreeGpuVram;    // Strict 1:1 GPU VRAM

            public float FreeCpuMhz => Math.Max(0f, TotalCpuMhz - UsedCpuMhz);
        }

        private sealed class NetworkBucket
        {
            public long ScopeId;
            public readonly List<MsrRack12U> Racks = new List<MsrRack12U>();
            public readonly HashSet<long> RackIds = new HashSet<long>();
            public readonly Dictionary<string, List<ComputeHostSlot>> ComputeByGroup = new Dictionary<string, List<ComputeHostSlot>>(StringComparer.OrdinalIgnoreCase);
            public readonly Dictionary<string, List<MsrStorageServer>> StorageByGroup = new Dictionary<string, List<MsrStorageServer>>(StringComparer.OrdinalIgnoreCase);
            public readonly Dictionary<string, float> StorageTbByGroup = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
            public readonly Dictionary<string, float> StorageIoByGroup = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
            public readonly Dictionary<string, float> StorageUsedTbByGroup = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
            public readonly Dictionary<string, float> StorageActiveIoByGroup = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
            public readonly HashSet<string> AllGroupNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            public readonly HashSet<string> RdActiveGroups = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            public readonly HashSet<string> RdTransferGroups = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            public int ManagedServers;
            public int TotalLanMaxServers;
            public float TotalLanFabricGbps;
            public float TotalWanBandwidthGbps;
            public int BestWanTier;
            public MsrFirewallModuleItem PrimaryFirewall;
            public bool PrimaryFirewallOnline;
            public MsrSecurityLevel SecurityLevel;

            public float ActiveWanTrafficGBps;
            public float ActiveLanTrafficGBps;
            public bool LanShortfall => ManagedServers > 0 && ManagedServers > TotalLanMaxServers;
        }

        private static void StepSimulation(float dt)
        {
            EnsureOffersPopulated();
            _offerRefreshTimer -= dt;
            if (_offerRefreshTimer <= 0f)
                RefreshOffersNow();

            _simClockSeconds += dt;
            var swapLed = PrevUnitLedFlagsByRefId;
            PrevUnitLedFlagsByRefId = UnitLedFlagsByRefId;
            UnitLedFlagsByRefId = swapLed;
            UnitLedFlagsByRefId.Clear();
            UnitLoadByRefId.Clear();
            HostLiveCpuMhzByRefId.Clear();
            HostAllocatedVcpuByRefId.Clear();
            VmsByHostRefId.Clear();
            ActiveRdVms.Clear();
            RdVmsByGroup.Clear();
            foreach (var kv in RdWorkerByHostRefId)
                kv.Value.DesiredThisTick = false;
            MsrResearchEngine.BeginTickTelemetry();

            // 1. Partition all active MsrRack12U instances into isolated Data Cable Network buckets
            var buckets = BuildNetworkBuckets();

            // 2. Match every Active Contract to its Data Cable Network bucket
            var contractsByBucket = new Dictionary<NetworkBucket, List<MsrActiveContract>>();
            var orphanedContracts = new List<MsrActiveContract>();

            for (int i = 0; i < ActiveContracts.Count; i++)
            {
                MsrActiveContract c = ActiveContracts[i];
                NetworkBucket match = FindBucketForContract(buckets, c);
                if (match != null)
                {
                    if (!contractsByBucket.TryGetValue(match, out var list))
                    {
                        list = new List<MsrActiveContract>();
                        contractsByBucket[match] = list;
                    }
                    list.Add(c);
                }
                else
                {
                    orphanedContracts.Add(c);
                }
            }

            // 3. Tick each isolated Data Cable Network independently
            var toRemove = new List<MsrActiveContract>();
            for (int b = 0; b < buckets.Count; b++)
            {
                NetworkBucket net = buckets[b];
                if (contractsByBucket.TryGetValue(net, out var netContracts) && netContracts.Count > 0)
                {
                    TickNetworkWanTransfers(net, netContracts, dt, toRemove);
                    TickNetworkLiveMigrations(net, netContracts, dt);
                    TickNetworkVmPlacementAndSla(net, netContracts, dt, toRemove);
                }

                // Server R&D clones & runs workers across remaining uncommitted Compute/GPU/SAN headroom
                TickNetworkResearchContribution(net, dt);
            }

            // Smoothly drain & shut down any undesired / preempted R&D workers and rebuild sorted VM indices
            FinalizeRdWorkerShutdownsAndIndices(buckets, dt);

            // Push live lifecycle-scaled Compute, Storage, and Network loads to every Rack (real Watts & heat!)
            for (int b = 0; b < buckets.Count; b++)
                ApplyRackLoads(buckets[b]);

            // Advance world-wide active Research project from all contributing Datacenter rooms
            MsrResearchEngine.AdvanceActiveResearch(dt);

            // 4. Orphaned contracts (all racks destroyed / unwired / removed) degrade SLA cleanly
            for (int i = 0; i < orphanedContracts.Count; i++)
            {
                MsrActiveContract c = orphanedContracts[i];
                c.HealthNote = $"Group '{c.GroupName}' offline (no reachable racks)";
                for (int v = 0; v < c.Vms.Count; v++)
                {
                    c.Vms[v].Status = MsrVmStatus.Offline;
                    c.Vms[v].HostComputeRefId = 0L;
                    c.Vms[v].HostComputeName = string.Empty;
                    c.Vms[v].HostRackName = string.Empty;
                    c.Vms[v].StatusNote = "Group unreachable";
                }
                DegradeContractSlaOrDeadline(c, dt, severe: true, toRemove);
            }

            for (int i = 0; i < toRemove.Count; i++)
                ActiveContracts.Remove(toRemove[i]);

            _stateRevision++;
        }

        private static List<NetworkBucket> BuildNetworkBuckets()
        {
            var byCable = new Dictionary<CableNetwork, NetworkBucket>();
            var all = new List<NetworkBucket>();

            // Pass 1: Partition racks by Data Cable Network and compute deterministic minimum ReferenceId ScopeId
            foreach (MsrRack12U rack in MsrRack12U.ActiveRacks)
            {
                if (rack == null || rack.IsBeingDestroyed || rack.IsCursor) continue;

                NetworkBucket bucket;
                if (rack.DataCableNetwork != null)
                {
                    if (!byCable.TryGetValue(rack.DataCableNetwork, out bucket))
                    {
                        bucket = new NetworkBucket();
                        byCable[rack.DataCableNetwork] = bucket;
                        all.Add(bucket);
                    }
                }
                else
                {
                    bucket = new NetworkBucket();
                    all.Add(bucket);
                }

                bucket.Racks.Add(rack);
                bucket.RackIds.Add(rack.ReferenceId);
                if (rack.ReferenceId > 0L && (bucket.ScopeId == 0L || rack.ReferenceId < bucket.ScopeId))
                    bucket.ScopeId = rack.ReferenceId;
            }

            // Pass 2: Populate hardware & group pools using each bucket's resolved ScopeId
            for (int bi = 0; bi < all.Count; bi++)
            {
                NetworkBucket bucket = all[bi];
                for (int ri = 0; ri < bucket.Racks.Count; ri++)
                {
                    MsrRack12U rack = bucket.Racks[ri];
                    bool rackActive = rack.IsStructureCompleted && rack.OnOff && rack.Powered && !rack.Thermal.IsHalted;
                    var structs = rack.RailBoard?.Structures;
                    if (structs == null) continue;

                    for (int i = 0; i < structs.Count; i++)
                    {
                        if (!(structs[i] is MsrRackUnit unit) || unit.IsBeingDestroyed) continue;
                        MsrUnitCapacity cap = MsrHardwareSpecs.ComputeUnitCapacity(unit);

                        if (unit is MsrComputeServer comp)
                        {
                            bucket.ManagedServers++;
                            string g = MsrServerGroups.SanitizeGroupName(comp.GroupName);
                            if (!string.IsNullOrEmpty(g))
                            {
                                bucket.AllGroupNames.Add(g);
                                if (rackActive)
                                {
                                    if (!bucket.ComputeByGroup.TryGetValue(g, out var list))
                                    {
                                        list = new List<ComputeHostSlot>();
                                        bucket.ComputeByGroup[g] = list;
                                    }
                                    int ovcCap = GetGroupOvercommitRatio(bucket.ScopeId, g);
                                    float hostTotalMhz = cap.CpuMhz * Mathf.Clamp(rack.Thermal.PerformanceScale, 0.25f, 1f);
                                    list.Add(new ComputeHostSlot
                                    {
                                        Server = comp,
                                        Rack = rack,
                                        Cap = cap,
                                        MaxVcpu = cap.CpuCores * ovcCap,
                                        FreeCpu = cap.CpuCores * ovcCap,
                                        TotalCpuMhz = hostTotalMhz,
                                        UsedCpuMhz = 0f,
                                        FreeRam = cap.RamGb,
                                        FreeGpuTf = cap.GpuTflops,
                                        FreeGpuVram = cap.GpuVramGb
                                    });
                                }
                            }
                        }
                        else if (unit is MsrStorageServer stor)
                        {
                            bucket.ManagedServers++;
                            string g = MsrServerGroups.SanitizeGroupName(stor.GroupName);
                            if (!string.IsNullOrEmpty(g))
                            {
                                bucket.AllGroupNames.Add(g);
                                if (rackActive)
                                {
                                    if (!bucket.StorageByGroup.TryGetValue(g, out var slist))
                                    {
                                        slist = new List<MsrStorageServer>();
                                        bucket.StorageByGroup[g] = slist;
                                    }
                                    slist.Add(stor);
                                    bucket.StorageTbByGroup[g] = (bucket.StorageTbByGroup.TryGetValue(g, out float tb) ? tb : 0f) + cap.StorageTb;
                                    bucket.StorageIoByGroup[g] = (bucket.StorageIoByGroup.TryGetValue(g, out float io) ? io : 0f) + cap.StorageThroughputGbps;
                                }
                            }
                        }
                        else if (unit is MsrNetworkChassis netChassis)
                        {
                            if (rackActive)
                            {
                                bucket.TotalLanMaxServers += cap.LanMaxServers;
                                bucket.TotalLanFabricGbps += cap.LanFabricGbps;
                                bucket.TotalWanBandwidthGbps += cap.WanBandwidthGbps;
                                if (cap.BestWanTier > bucket.BestWanTier) bucket.BestWanTier = cap.BestWanTier;
                            }

                            if (netChassis.Slots != null)
                            {
                                for (int s = 0; s < netChassis.Slots.Count; s++)
                                {
                                    if (netChassis.Slots[s]?.Get() is MsrFirewallModuleItem fw && !fw.IsBeingDestroyed)
                                    {
                                        bool fwOnline = rackActive;
                                        if (bucket.PrimaryFirewall == null ||
                                            (fwOnline && !bucket.PrimaryFirewallOnline) ||
                                            (fwOnline == bucket.PrimaryFirewallOnline && fw.ReferenceId < bucket.PrimaryFirewall.ReferenceId))
                                        {
                                            bucket.PrimaryFirewall = fw;
                                            bucket.PrimaryFirewallOnline = fwOnline;
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
            }

            for (int i = 0; i < all.Count; i++)
                all[i].SecurityLevel = MsrHardwareSpecs.EvaluateSecurityLevel(all[i].PrimaryFirewall, all[i].PrimaryFirewallOnline);

            return all;
        }

        private static NetworkBucket FindBucketForContract(List<NetworkBucket> buckets, MsrActiveContract c)
        {
            if (c.AnchorRackRefId != 0L)
            {
                for (int i = 0; i < buckets.Count; i++)
                    if (buckets[i].RackIds.Contains(c.AnchorRackRefId))
                        return buckets[i];

                if (DoesActiveRackExist(c.AnchorRackRefId))
                    return null;
            }
            if (!string.IsNullOrEmpty(c.GroupName))
            {
                for (int i = 0; i < buckets.Count; i++)
                {
                    if (buckets[i].AllGroupNames.Contains(c.GroupName))
                    {
                        c.AnchorRackRefId = buckets[i].ScopeId != 0L
                            ? buckets[i].ScopeId
                            : (buckets[i].Racks.Count > 0 ? buckets[i].Racks[0].ReferenceId : 0L);
                        return buckets[i];
                    }
                }
            }
            return null;
        }

        // =====================================================================
        // STEP A: WAN DOWNLOADS & BATCH RESULT UPLOADS (WAN <-> GROUP SAN)
        // =====================================================================
        private static void TickNetworkWanTransfers(
            NetworkBucket net, List<MsrActiveContract> contracts, float dt, List<MsrActiveContract> toRemove)
        {
            var activeTransfers = new List<(MsrActiveContract contract, MsrVmInstance expVm)>();
            float liveSlaWanGbps = 0f;

            for (int i = 0; i < contracts.Count; i++)
            {
                MsrActiveContract c = contracts[i];
                if (c.Phase == MsrContractPhase.Downloading || c.Phase == MsrContractPhase.Uploading)
                {
                    activeTransfers.Add((c, null));
                }
                else if (c.Phase == MsrContractPhase.Terminating)
                {
                    // Tick notice window countdown even if WAN/SAN are offline
                    c.BatchDeadlineRemainingSec -= dt;
                    if (c.BatchDeadlineRemainingSec <= 0f)
                    {
                        FailContract(c, "Offboarding notice window expired (WAN/SAN offline)", toRemove);
                        continue;
                    }
                    if (c.TransferDoneGb < c.TransferTotalGb - 0.001f)
                        activeTransfers.Add((c, null));
                }
                else if (c.Phase == MsrContractPhase.Running || c.Phase == MsrContractPhase.Migrating)
                {
                    liveSlaWanGbps += c.TotalWanGbps;
                    for (int v = 0; v < c.Vms.Count; v++)
                        if (c.Vms[v].IsDownloadingExpansion)
                            activeTransfers.Add((c, c.Vms[v]));
                }
            }

            if (activeTransfers.Count == 0) return;

            float totalWanGBps = net.TotalWanBandwidthGbps / 8f;
            // Reserve at least 40% of WAN for active transfers so running SLA contracts don't deadlock downloads
            float freeWanGBps = Math.Max(totalWanGBps * 0.40f, (net.TotalWanBandwidthGbps - liveSlaWanGbps) / 8f);
            float perTransferWanGBps = totalWanGBps > 0.001f ? (freeWanGBps / activeTransfers.Count) : 0f;

            for (int i = 0; i < activeTransfers.Count; i++)
            {
                var (c, expVm) = activeTransfers[i];
                float groupSanGBps = net.StorageIoByGroup.TryGetValue(c.GroupName, out float san) ? san : 0f;

                if (totalWanGBps <= 0.001f)
                {
                    c.LastTransferRateGBps = 0f;
                    c.TransferBottleneck = "No online WAN Uplink";
                    if (expVm != null) expVm.StatusNote = "Waiting for WAN Uplink";
                    else c.HealthNote = "Paused — install/power WAN Uplink Module";
                    continue;
                }

                if (groupSanGBps <= 0.001f)
                {
                    c.LastTransferRateGBps = 0f;
                    c.TransferBottleneck = "Group SAN Offline";
                    if (expVm != null) expVm.StatusNote = "Waiting for Group Storage";
                    else c.HealthNote = $"Paused — no online Storage Server in '{c.GroupName}'";
                    continue;
                }

                float rateGBps = Math.Min(perTransferWanGBps, groupSanGBps);
                string bottle = perTransferWanGBps <= groupSanGBps
                    ? $"WAN ({rateGBps:F2} GB/s)"
                    : $"SAN I/O ({rateGBps:F2} GB/s)";

                net.ActiveWanTrafficGBps += rateGBps;
                net.StorageActiveIoByGroup[c.GroupName] = (net.StorageActiveIoByGroup.TryGetValue(c.GroupName, out float curIo) ? curIo : 0f) + rateGBps;

                if (expVm != null)
                {
                    expVm.DownloadDoneGb = Math.Min(expVm.DownloadTotalGb, expVm.DownloadDoneGb + rateGBps * dt);
                    expVm.StatusNote = $"Downloading {expVm.DownloadFraction * 100f:F0}% ({rateGBps:F2} GB/s)";
                    if (expVm.DownloadDoneGb >= expVm.DownloadTotalGb - 0.001f)
                    {
                        expVm.DownloadDoneGb = expVm.DownloadTotalGb;
                        expVm.DownloadTotalGb = 0f;
                        expVm.Status = MsrVmStatus.Provisioning;
                        expVm.LifecycleProgress = 0f;
                        expVm.LifecycleDurationSec = ComputeContractCloneSeconds(c);
                        expVm.StatusNote = "Queued (cloning template)";
                    }
                }
                else if (c.Phase == MsrContractPhase.Downloading)
                {
                    c.LastTransferRateGBps = rateGBps;
                    c.TransferBottleneck = bottle;
                    c.TransferDoneGb = Math.Min(c.TransferTotalGb, c.TransferDoneGb + rateGBps * dt);
                    c.HealthNote = $"Downloading {c.TransferFraction * 100f:F0}% via {bottle}";

                    for (int v = 0; v < c.Vms.Count; v++)
                    {
                        c.Vms[v].Status = MsrVmStatus.Downloading;
                        c.Vms[v].StatusNote = $"Ingesting {c.TransferFraction * 100f:F0}%";
                    }

                    if (c.TransferDoneGb >= c.TransferTotalGb - 0.001f)
                    {
                        c.TransferDoneGb = c.TransferTotalGb;
                        c.Phase = MsrContractPhase.Running;
                        c.HealthNote = "Template downloaded — cloning VMs from SAN...";
                        float cloneSec = ComputeContractCloneSeconds(c);
                        for (int v = 0; v < c.Vms.Count; v++)
                        {
                            c.Vms[v].Status = MsrVmStatus.Provisioning;
                            c.Vms[v].LifecycleProgress = 0f;
                            c.Vms[v].LifecycleDurationSec = cloneSec;
                            c.Vms[v].StatusNote = "Queued (cloning template)";
                        }
                    }
                }
                else if (c.Phase == MsrContractPhase.Uploading)
                {
                    c.LastTransferRateGBps = rateGBps;
                    c.TransferBottleneck = bottle;
                    c.TransferDoneGb = Math.Min(c.TransferTotalGb, c.TransferDoneGb + rateGBps * dt);
                    c.HealthNote = $"Uploading results {c.TransferFraction * 100f:F0}% via {bottle}";

                    if (c.TransferDoneGb >= c.TransferTotalGb - 0.001f)
                    {
                        CompleteBatchContract(c, toRemove);
                    }
                }
                else if (c.Phase == MsrContractPhase.Terminating)
                {
                    c.LastTransferRateGBps = rateGBps;
                    c.TransferBottleneck = bottle;
                    c.TransferDoneGb = Math.Min(c.TransferTotalGb, c.TransferDoneGb + rateGBps * dt);
                    float frac = c.TransferFraction;
                    c.HealthNote = $"Offboarding VMs & SAN ({frac * 100f:F0}% via {bottle})";

                    // Progressively drain & shut down VMs one by one as the customer migrates off-world!
                    int initialVms = Math.Max(1, Mathf.RoundToInt(c.NextScalingTimerSec));
                    int desiredStillActive = frac >= 0.999f ? 0 : Math.Max(0, Mathf.CeilToInt(initialVms * (1f - frac)));
                    int activeNow = c.ActiveVmCount;
                    for (int v = c.Vms.Count - 1; v >= 0 && activeNow > desiredStillActive; v--)
                    {
                        MsrVmInstance vm = c.Vms[v];
                        if (vm.Status == MsrVmStatus.ShuttingDown) continue;
                        vm.Status = MsrVmStatus.ShuttingDown;
                        vm.LifecycleProgress = 0f;
                        vm.LifecycleDurationSec = 3.5f;
                        vm.StatusNote = "Offboarding off-world 0%";
                        activeNow--;
                    }

                    if (c.TransferDoneGb >= c.TransferTotalGb - 0.001f)
                    {
                        c.TransferDoneGb = c.TransferTotalGb;
                        c.HealthNote = "SAN exported — shutting down final VMs...";
                    }
                }
            }
        }

        // =====================================================================
        // STEP B: CONTRACT-LEVEL LIVE MIGRATIONS (LAN FABRIC + SRC/DST SAN)
        // =====================================================================
        private static void TickNetworkLiveMigrations(NetworkBucket net, List<MsrActiveContract> contracts, float dt)
        {
            var migrating = new List<MsrActiveContract>();
            for (int i = 0; i < contracts.Count; i++)
                if (contracts[i].Phase == MsrContractPhase.Migrating)
                    migrating.Add(contracts[i]);

            if (migrating.Count == 0) return;

            float lanTotalGBps = net.TotalLanFabricGbps / 8f;
            float perMigLanGBps = lanTotalGBps > 0.001f ? (lanTotalGBps / migrating.Count) : 0f;

            for (int i = 0; i < migrating.Count; i++)
            {
                MsrActiveContract c = migrating[i];
                string src = c.GroupName;
                string dst = c.MigratingToGroup;

                float srcSanGBps = net.StorageIoByGroup.TryGetValue(src, out float sIo) ? sIo : 0f;
                float dstSanGBps = net.StorageIoByGroup.TryGetValue(dst, out float dIo) ? dIo : 0f;

                if (lanTotalGBps <= 0.001f)
                {
                    c.LastMigrationRateGBps = 0f;
                    c.MigrationBottleneck = "LAN Offline";
                    continue;
                }
                if (srcSanGBps <= 0.001f)
                {
                    c.LastMigrationRateGBps = 0f;
                    c.MigrationBottleneck = "Source SAN Offline";
                    continue;
                }
                if (dstSanGBps <= 0.001f || !net.ComputeByGroup.ContainsKey(dst))
                {
                    c.LastMigrationRateGBps = 0f;
                    c.MigrationBottleneck = $"Dest '{dst}' Offline";
                    continue;
                }

                float rate = Math.Min(perMigLanGBps, Math.Min(srcSanGBps, dstSanGBps));
                if (perMigLanGBps <= srcSanGBps && perMigLanGBps <= dstSanGBps)
                    c.MigrationBottleneck = $"LAN {rate:F2} GB/s";
                else if (srcSanGBps <= dstSanGBps)
                    c.MigrationBottleneck = $"Src SAN {rate:F2} GB/s";
                else
                    c.MigrationBottleneck = $"Dst SAN {rate:F2} GB/s";

                c.LastMigrationRateGBps = rate;
                c.MigrationDoneGb = Math.Min(c.MigrationTotalGb, c.MigrationDoneGb + rate * dt);

                net.ActiveLanTrafficGBps += rate;
                net.StorageActiveIoByGroup[src] = (net.StorageActiveIoByGroup.TryGetValue(src, out float curS) ? curS : 0f) + rate;
                net.StorageActiveIoByGroup[dst] = (net.StorageActiveIoByGroup.TryGetValue(dst, out float curD) ? curD : 0f) + rate;

                if (c.MigrationDoneGb >= c.MigrationTotalGb - 0.001f)
                {
                    // Atomic zero-downtime cutover to destination Group!
                    c.GroupName = dst;
                    c.MigratingToGroup = string.Empty;
                    c.MigrationDoneGb = 0f;
                    c.MigrationTotalGb = 0f;
                    c.LastMigrationRateGBps = 0f;
                    c.MigrationBottleneck = string.Empty;
                    c.Phase = MsrContractPhase.Running;
                    c.HealthNote = $"Migrated seamlessly to '{dst}'";
                    for (int v = 0; v < c.Vms.Count; v++)
                    {
                        c.Vms[v].HostComputeRefId = 0L; // re-bin-pack on destination Group immediately below!
                        if (c.Vms[v].Status == MsrVmStatus.Migrating)
                            c.Vms[v].Status = MsrVmStatus.Running;
                    }
                }
            }
        }

        // =====================================================================
        // STEP C: VM PLACEMENT, N+1 FAILOVER, SLA / BATCH PROGRESS & SCALING
        // =====================================================================
        private static void TickNetworkVmPlacementAndSla(
            NetworkBucket net, List<MsrActiveContract> contracts, float dt, List<MsrActiveContract> toRemove)
        {
            // Track remaining pooled Group Compute & Storage across all active contracts in each Group
            var poolFreeCpu = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var poolFreeRam = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var poolFreeGpuTf = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
            var poolFreeGpuVram = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var poolFreeStorTb = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
            var groupTotalCpuMhz = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
            var groupDemandCpuMhz = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);

            foreach (var kv in net.ComputeByGroup)
            {
                int vcpuPool = 0, ram = 0, vram = 0;
                float tf = 0f, totalMhz = 0f;
                for (int i = 0; i < kv.Value.Count; i++)
                {
                    vcpuPool += kv.Value[i].FreeCpu; // Already scaled by Group Overcommit Cap!
                    totalMhz += kv.Value[i].TotalCpuMhz;
                    ram += kv.Value[i].Cap.RamGb;
                    tf += kv.Value[i].Cap.GpuTflops;
                    vram += kv.Value[i].Cap.GpuVramGb;
                }
                poolFreeCpu[kv.Key] = vcpuPool;
                poolFreeRam[kv.Key] = ram;
                poolFreeGpuTf[kv.Key] = tf;
                poolFreeGpuVram[kv.Key] = vram;
                groupTotalCpuMhz[kv.Key] = totalMhz;
                groupDemandCpuMhz[kv.Key] = 0f;
            }
            foreach (var kv in net.StorageTbByGroup)
                poolFreeStorTb[kv.Key] = kv.Value;

            float remainingWanGbps = net.TotalWanBandwidthGbps;

            // Pass 1: Place every Contract VM onto physical hosts & evaluate its organic role-driven MHz demand
            var placedContracts = new List<PlacedContractEval>(contracts.Count);

            for (int ci = 0; ci < contracts.Count; ci++)
            {
                MsrActiveContract c = contracts[ci];
                c.AgeSeconds += dt;

                if (c.Phase == MsrContractPhase.Downloading || c.Phase == MsrContractPhase.Uploading)
                {
                    for (int vi = 0; vi < c.Vms.Count; vi++)
                    {
                        c.Vms[vi].DemandCpuMhz = 0f;
                        c.Vms[vi].LiveCpuMhz = 0f;
                        c.Vms[vi].LiveCpuDuty = 0f;
                        c.Vms[vi].ContentionPct = 0f;
                    }
                    // Still reserve SAN space during download/upload
                    if (poolFreeStorTb.TryGetValue(c.GroupName, out float stb))
                        poolFreeStorTb[c.GroupName] = Math.Max(0f, stb - c.TotalStorageTb);
                    net.StorageUsedTbByGroup[c.GroupName] = (net.StorageUsedTbByGroup.TryGetValue(c.GroupName, out float u) ? u : 0f) + c.TotalStorageTb;

                    if (c.Mode == MsrWorkloadMode.BatchJob)
                    {
                        c.BatchDeadlineRemainingSec -= dt;
                        if (c.BatchDeadlineRemainingSec <= 0f)
                            FailContract(c, "Batch deadline missed during transfer", toRemove);
                    }
                    continue;
                }

                // Network-wide gates for Running / Migrating contracts
                bool lanOk = !net.LanShortfall && net.TotalLanMaxServers > 0;
                bool wanTierOk = c.MinWanTier <= 0 || net.BestWanTier >= c.MinWanTier;
                bool pinOk = !c.RequiresPinFirewall || (net.PrimaryFirewall != null && net.PrimaryFirewall.HasPin && net.PrimaryFirewallOnline);
                bool blackBoxOk = !c.RequiresBlackBoxL2 || net.SecurityLevel == MsrSecurityLevel.HardenedBlackBox;
                bool wanBwOk = c.TotalWanGbps <= 0.01f || remainingWanGbps >= c.TotalWanGbps - 0.05f;
                if (c.TotalWanGbps > 0.01f)
                    remainingWanGbps = Math.Max(0f, remainingWanGbps - c.TotalWanGbps);

                // Check Group SAN capacity
                float availStorTb = poolFreeStorTb.TryGetValue(c.GroupName, out float grpTb) ? grpTb : 0f;
                bool storageOk = c.TotalStorageTb <= 0.01f || availStorTb >= c.TotalStorageTb - 0.05f;
                if (poolFreeStorTb.ContainsKey(c.GroupName))
                    poolFreeStorTb[c.GroupName] = Math.Max(0f, availStorTb - c.TotalStorageTb);
                net.StorageUsedTbByGroup[c.GroupName] = (net.StorageUsedTbByGroup.TryGetValue(c.GroupName, out float usedTb) ? usedTb : 0f) + c.TotalStorageTb;
                net.StorageActiveIoByGroup[c.GroupName] = (net.StorageActiveIoByGroup.TryGetValue(c.GroupName, out float usedIo) ? usedIo : 0f) + c.TotalStorageIoGbps;

                net.ComputeByGroup.TryGetValue(c.GroupName, out var hosts);
                float grpSanIo = net.StorageIoByGroup.TryGetValue(c.GroupName, out float sIoCap) ? sIoCap : 0f;
                int grpStorCount = net.StorageByGroup.TryGetValue(c.GroupName, out var sList) ? sList.Count : 0;
                float lanGBps = net.TotalLanFabricGbps / 8f;
                float cloneSpeedMult = Mathf.Clamp(Math.Min(Math.Max(1.5f, grpSanIo), Math.Max(1.5f, lanGBps)) / 4.0f, 0.55f, 2.2f);
                int maxContractClones = Mathf.Clamp(2 + grpStorCount / 3, 2, 4);

                int activeContractClones = 0;
                for (int vi = 0; vi < c.Vms.Count; vi++)
                {
                    if (c.Vms[vi].Status == MsrVmStatus.Provisioning && c.Vms[vi].LifecycleProgress > 0.001f)
                        activeContractClones++;
                }

                var eval = new PlacedContractEval
                {
                    Contract = c,
                    LanOk = lanOk,
                    WanTierOk = wanTierOk,
                    WanBwOk = wanBwOk,
                    BestHostClockGhz = 0f,
                    WorstThermalPerf = 1f
                };
                List<MsrVmInstance> finishedShutdowns = null;

                for (int vi = 0; vi < c.Vms.Count; vi++)
                {
                    MsrVmInstance vm = c.Vms[vi];
                    if (vm.IsDownloadingExpansion)
                    {
                        vm.DemandCpuMhz = 0f;
                        vm.LiveCpuMhz = 0f;
                        vm.LiveCpuDuty = 0f;
                        vm.ContentionPct = 0f;
                        continue; // handled by WAN pipeline
                    }

                    // Graceful Scale-Down VM draining & shutdown
                    if (vm.Status == MsrVmStatus.ShuttingDown)
                    {
                        float dur = vm.LifecycleDurationSec > 0.5f ? vm.LifecycleDurationSec : 3.5f;
                        vm.LifecycleProgress = Mathf.Clamp01(vm.LifecycleProgress + dt / dur);
                        if (vm.LifecycleProgress >= 0.999f)
                        {
                            if (finishedShutdowns == null) finishedShutdowns = new List<MsrVmInstance>();
                            finishedShutdowns.Add(vm);
                            continue;
                        }

                        eval.StoppingVms++;
                        string drainVerb = c.Phase == MsrContractPhase.Terminating ? "Offboarding off-world" : "Draining sessions";
                        vm.StatusNote = vm.LifecycleProgress < 0.65f
                            ? $"{drainVerb} {vm.LifecycleProgress / 0.65f * 100f:F0}%"
                            : $"Shutting down {(vm.LifecycleProgress - 0.65f) / 0.35f * 100f:F0}%";
                        vm.DemandCpuMhz = MsrContractGenerator.EvaluateVmDemandMhz(c, vm, _simClockSeconds, out float dDuty);
                        vm.LiveCpuDuty = dDuty;
                        vm.LiveCpuMhz = vm.DemandCpuMhz;
                        vm.ContentionPct = 0f;

                        if (hosts != null && vm.HostComputeRefId != 0L)
                        {
                            for (int hi = 0; hi < hosts.Count; hi++)
                            {
                                if (hosts[hi].Server.ReferenceId == vm.HostComputeRefId)
                                {
                                    if (vm.IsHoldingPoolResources)
                                    {
                                        hosts[hi].FreeCpu = Math.Max(0, hosts[hi].FreeCpu - vm.CpuCores);
                                        hosts[hi].FreeRam = Math.Max(0, hosts[hi].FreeRam - vm.RamGb);
                                        hosts[hi].FreeGpuTf = Math.Max(0f, hosts[hi].FreeGpuTf - vm.GpuTflops);
                                        hosts[hi].FreeGpuVram = Math.Max(0, hosts[hi].FreeGpuVram - vm.GpuVramGb);
                                        hosts[hi].UsedCpuMhz += vm.DemandCpuMhz;
                                        if (groupDemandCpuMhz.ContainsKey(c.GroupName))
                                            groupDemandCpuMhz[c.GroupName] += vm.DemandCpuMhz;
                                    }
                                    if (!VmsByHostRefId.TryGetValue(vm.HostComputeRefId, out var drainHostList))
                                    {
                                        drainHostList = new List<MsrVmInstance>();
                                        VmsByHostRefId[vm.HostComputeRefId] = drainHostList;
                                    }
                                    drainHostList.Add(vm);
                                    break;
                                }
                            }
                        }
                        continue;
                    }

                    bool wasProvisioning = vm.Status == MsrVmStatus.Provisioning;

                    if (!pinOk || !blackBoxOk || !storageOk || hosts == null || hosts.Count == 0)
                    {
                        vm.Status = MsrVmStatus.Offline;
                        vm.HostComputeRefId = 0L;
                        vm.HostComputeName = string.Empty;
                        vm.HostRackName = string.Empty;
                        vm.DemandCpuMhz = 0f;
                        vm.LiveCpuMhz = 0f;
                        vm.LiveCpuDuty = 0f;
                        vm.ContentionPct = 0f;
                        vm.StatusNote = !blackBoxOk ? "Firewall: set PIN ON + Wireless OFF"
                                      : !pinOk ? "Firewall: enable PIN"
                                      : !storageOk ? "Group SAN shortfall"
                                      : "No online Compute host";
                        eval.OfflineVms++;
                        continue;
                    }

                    // Try single-host bin-pack first (keep existing host if still valid to prevent VM thrashing!)
                    ComputeHostSlot chosen = FindBestHostForVm(hosts, vm);
                    bool placedClustered = false;

                    if (chosen != null)
                    {
                        chosen.FreeCpu -= vm.CpuCores;
                        chosen.FreeRam -= vm.RamGb;
                        chosen.FreeGpuTf -= vm.GpuTflops;
                        chosen.FreeGpuVram -= vm.GpuVramGb;
                        if (poolFreeCpu.ContainsKey(c.GroupName)) poolFreeCpu[c.GroupName] -= vm.CpuCores;
                        if (poolFreeRam.ContainsKey(c.GroupName)) poolFreeRam[c.GroupName] -= vm.RamGb;
                        if (poolFreeGpuTf.ContainsKey(c.GroupName)) poolFreeGpuTf[c.GroupName] -= vm.GpuTflops;
                        if (poolFreeGpuVram.ContainsKey(c.GroupName)) poolFreeGpuVram[c.GroupName] -= vm.GpuVramGb;
                    }
                    else if (CanFitInGroupPool(c.GroupName, vm, poolFreeCpu, poolFreeRam, poolFreeGpuTf, poolFreeGpuVram))
                    {
                        // Pooled Cluster placement across multiple smaller Compute blades in the same Group!
                        placedClustered = true;
                        chosen = PickMostAvailableHost(hosts);
                        poolFreeCpu[c.GroupName] -= vm.CpuCores;
                        poolFreeRam[c.GroupName] -= vm.RamGb;
                        poolFreeGpuTf[c.GroupName] -= vm.GpuTflops;
                        poolFreeGpuVram[c.GroupName] -= vm.GpuVramGb;
                        DeductPooledLoad(hosts, vm);
                    }

                    if (chosen == null)
                    {
                        vm.Status = MsrVmStatus.Offline;
                        vm.HostComputeRefId = 0L;
                        vm.HostComputeName = string.Empty;
                        vm.HostRackName = string.Empty;
                        vm.DemandCpuMhz = 0f;
                        vm.LiveCpuMhz = 0f;
                        vm.LiveCpuDuty = 0f;
                        vm.ContentionPct = 0f;
                        vm.StatusNote = "Insufficient Compute pool";
                        eval.OfflineVms++;
                        continue;
                    }

                    // Record physical host mapping for Console UI
                    vm.HostComputeRefId = chosen.Server.ReferenceId;
                    vm.HostComputeName = string.IsNullOrWhiteSpace(chosen.Server.DisplayName) ? "2U Compute Server" : chosen.Server.DisplayName;
                    vm.HostRackName = string.IsNullOrWhiteSpace(chosen.Rack.DisplayName) ? "12U Rack" : chosen.Rack.DisplayName;
                    if (!VmsByHostRefId.TryGetValue(vm.HostComputeRefId, out var hostVmList))
                    {
                        hostVmList = new List<MsrVmInstance>();
                        VmsByHostRefId[vm.HostComputeRefId] = hostVmList;
                    }
                    hostVmList.Add(vm);

                    // Staggered SAN template cloning & OS boot before entering active Running state!
                    if (wasProvisioning)
                    {
                        bool canAdvance = vm.LifecycleProgress > 0.001f;
                        if (!canAdvance && activeContractClones < maxContractClones)
                        {
                            canAdvance = true;
                            activeContractClones++;
                        }

                        if (canAdvance)
                        {
                            float dur = vm.LifecycleDurationSec > 0.5f ? vm.LifecycleDurationSec : ComputeContractCloneSeconds(c);
                            vm.LifecycleProgress = Mathf.Clamp01(vm.LifecycleProgress + (dt * cloneSpeedMult) / dur);
                            net.ActiveLanTrafficGBps += 0.65f;
                            net.StorageActiveIoByGroup[c.GroupName] = (net.StorageActiveIoByGroup.TryGetValue(c.GroupName, out float curCloneIo) ? curCloneIo : 0f) + 0.65f;

                            if (vm.LifecycleProgress < 0.999f)
                            {
                                vm.Status = MsrVmStatus.Provisioning;
                                vm.StatusNote = vm.LifecycleProgress < 0.75f
                                    ? $"Cloning template {vm.LifecycleProgress / 0.75f * 100f:F0}%"
                                    : $"Booting OS {(vm.LifecycleProgress - 0.75f) / 0.25f * 100f:F0}%";
                                vm.DemandCpuMhz = MsrContractGenerator.EvaluateVmDemandMhz(c, vm, _simClockSeconds, out float pDuty);
                                vm.LiveCpuDuty = pDuty;
                                vm.LiveCpuMhz = vm.DemandCpuMhz;
                                vm.ContentionPct = 0f;
                                chosen.UsedCpuMhz += vm.DemandCpuMhz;
                                if (groupDemandCpuMhz.ContainsKey(c.GroupName))
                                    groupDemandCpuMhz[c.GroupName] += vm.DemandCpuMhz;
                                eval.ProvisioningVms++;
                                continue;
                            }
                            // Boot complete -> promote cleanly to operational!
                            vm.LifecycleProgress = 1f;
                            vm.Status = MsrVmStatus.Running;
                        }
                        else
                        {
                            vm.Status = MsrVmStatus.Provisioning;
                            vm.StatusNote = "Queued (cloning template)";
                            vm.DemandCpuMhz = 0f;
                            vm.LiveCpuMhz = 0f;
                            vm.LiveCpuDuty = 0f;
                            vm.ContentionPct = 0f;
                            eval.ProvisioningVms++;
                            continue;
                        }
                    }

                    // Operational VM -> evaluate smooth organic role-based CPU MHz demand!
                    if (vm.Status != MsrVmStatus.Running && vm.Status != MsrVmStatus.Migrating && vm.Status != MsrVmStatus.Degraded)
                        vm.Status = MsrVmStatus.Running;

                    float demandMhz = MsrContractGenerator.EvaluateVmDemandMhz(c, vm, _simClockSeconds, out float opDuty);
                    vm.DemandCpuMhz = demandMhz;
                    vm.LiveCpuDuty = opDuty;

                    if (placedClustered && hosts.Count > 1)
                    {
                        float perHostMhz = demandMhz / hosts.Count;
                        for (int hi = 0; hi < hosts.Count; hi++)
                            hosts[hi].UsedCpuMhz += perHostMhz;
                    }
                    else
                    {
                        chosen.UsedCpuMhz += demandMhz;
                    }
                    if (groupDemandCpuMhz.ContainsKey(c.GroupName))
                        groupDemandCpuMhz[c.GroupName] += demandMhz;

                    float hostClockGhz = chosen.Cap.AvgCpuClockGhz > 0.1f ? chosen.Cap.AvgCpuClockGhz : MsrHardwareSpecs.ReferenceCoreClockGhz;
                    if (hostClockGhz > eval.BestHostClockGhz) eval.BestHostClockGhz = hostClockGhz;

                    float hostPerf = chosen.Rack.Thermal.PerformanceScale;
                    if (hostPerf < eval.WorstThermalPerf) eval.WorstThermalPerf = hostPerf;
                    if (chosen.Rack.Thermal.Status == MsrThermalStatus.Throttling) eval.AnyThrottling = true;

                    eval.OperationalVms.Add(new PlacedVmEval
                    {
                        Vm = vm,
                        HostPerf = hostPerf,
                        HostThrottling = chosen.Rack.Thermal.Status == MsrThermalStatus.Throttling,
                        PlacedClustered = placedClustered
                    });
                }

                if (finishedShutdowns != null)
                {
                    for (int fi = 0; fi < finishedShutdowns.Count; fi++)
                        c.Vms.Remove(finishedShutdowns[fi]);
                }

                placedContracts.Add(eval);
            }

            // Pass 2: Apply real Cluster Physical MHz Fair-Share Contention + finalize VM statuses, SLA & Batch speed!
            for (int pi = 0; pi < placedContracts.Count; pi++)
            {
                PlacedContractEval eval = placedContracts[pi];
                MsrActiveContract c = eval.Contract;

                float availMhz = groupTotalCpuMhz.TryGetValue(c.GroupName, out float am) ? am : 0f;
                float demandMhz = groupDemandCpuMhz.TryGetValue(c.GroupName, out float dm) ? dm : 0f;
                float cpuContentionScale = (demandMhz > availMhz && demandMhz > 1f) ? (availMhz / demandMhz) : 1f;
                float demandPct = availMhz > 1f ? (demandMhz / availMhz) * 100f : 0f;
                bool cpuContended = c.StrictZeroThrottle ? (cpuContentionScale < 0.99f) : (cpuContentionScale < 0.96f);

                int runningVms = 0;
                int degradedVms = 0;

                for (int vi = 0; vi < eval.OperationalVms.Count; vi++)
                {
                    PlacedVmEval ve = eval.OperationalVms[vi];
                    MsrVmInstance vm = ve.Vm;

                    vm.LiveCpuMhz = vm.DemandCpuMhz * cpuContentionScale;
                    vm.ContentionPct = (1f - cpuContentionScale) * 100f;

                    bool degraded = !eval.LanOk || !eval.WanTierOk || !eval.WanBwOk ||
                                    (c.StrictZeroThrottle && ve.HostThrottling) ||
                                    ve.HostPerf < 0.99f || cpuContended;

                    if (c.Phase == MsrContractPhase.Migrating && !degraded)
                    {
                        vm.Status = MsrVmStatus.Migrating;
                        vm.StatusNote = $"Migrating -> {c.MigratingToGroup}";
                        runningVms++;
                    }
                    else if (degraded)
                    {
                        vm.Status = MsrVmStatus.Degraded;
                        vm.StatusNote = cpuContended ? $"CPU contention ({demandPct:F0}% demand)"
                                      : !eval.LanOk ? "LAN over-subscribed"
                                      : !eval.WanTierOk ? $"Needs T{c.MinWanTier}+ WAN"
                                      : !eval.WanBwOk ? "WAN saturated"
                                      : "Host thermally throttled";
                        degradedVms++;
                    }
                    else
                    {
                        vm.Status = MsrVmStatus.Running;
                        vm.StatusNote = ve.PlacedClustered
                            ? $"Cluster-pooled ({vm.LiveCpuDuty * 100f:F0}% busy)"
                            : $"{MsrHardwareSpecs.FormatCpuFreqMhz(vm.LiveCpuMhz)} ({vm.LiveCpuDuty * 100f:F0}% busy)";
                        runningVms++;
                    }
                }

                if (toRemove.Contains(c)) continue;

                // Graceful SLA Termination Offboarding: complete cleanly once WAN export is 100% AND all VMs have drained!
                if (c.Phase == MsrContractPhase.Terminating)
                {
                    if (c.TransferDoneGb >= c.TransferTotalGb - 0.001f)
                    {
                        for (int vi = 0; vi < c.Vms.Count; vi++)
                        {
                            if (c.Vms[vi].Status != MsrVmStatus.ShuttingDown)
                            {
                                c.Vms[vi].Status = MsrVmStatus.ShuttingDown;
                                c.Vms[vi].LifecycleProgress = 0f;
                                c.Vms[vi].LifecycleDurationSec = 3.0f;
                                c.Vms[vi].StatusNote = "Offboarding off-world 0%";
                            }
                        }
                        if (c.Vms.Count == 0)
                        {
                            c.Phase = MsrContractPhase.Completed;
                            RecordHistory(c, succeeded: true, repDelta: 0, "Gracefully offboarded to external provider");
                            toRemove.Add(c);
                        }
                    }
                    continue;
                }

                // Evaluate Contract Health, Payouts, Batch Completion, and Hybrid Scaling
                int activeCount = runningVms + degradedVms;
                int totalOperational = Math.Max(1, activeCount + eval.OfflineVms + eval.ProvisioningVms);
                float healthyRatio = (runningVms + degradedVms * 0.55f) / Math.Max(1, activeCount + eval.OfflineVms);

                if (eval.OfflineVms > 0)
                {
                    c.HealthNote = $"{eval.OfflineVms}/{totalOperational} VM(s) OFFLINE — check Group hardware/power!";
                    DegradeContractSlaOrDeadline(c, dt, severe: true, toRemove);
                }
                else if (degradedVms > 0)
                {
                    c.HealthNote = cpuContended ? $"CPU CONTENTION: Overcommitted cluster at {demandPct:F0}% MHz demand!"
                                 : !eval.LanOk ? "Degraded: LAN over-subscribed"
                                 : !eval.WanTierOk ? $"Degraded: needs T{c.MinWanTier}+ WAN"
                                 : !eval.WanBwOk ? "Degraded: WAN bandwidth saturated"
                                 : (c.StrictZeroThrottle && eval.AnyThrottling) ? "STRICT SLA BREACH: Rack thermally throttling!"
                                 : "Degraded: Rack thermally throttling";
                    DegradeContractSlaOrDeadline(c, dt, severe: (c.StrictZeroThrottle && (eval.AnyThrottling || cpuContended)) || cpuContentionScale < 0.80f, toRemove);
                }
                else if (eval.ProvisioningVms > 0)
                {
                    c.HealthNote = $"Deploying cluster ({runningVms}/{totalOperational} online, {eval.ProvisioningVms} cloning)...";
                }
                else
                {
                    c.SlaHealth = Math.Min(100f, c.SlaHealth + dt * 0.45f);
                    c.HealthNote = c.Phase == MsrContractPhase.Migrating
                        ? $"Live migrating -> '{c.MigratingToGroup}' ({c.MigrationFraction * 100f:F0}%)"
                        : eval.StoppingVms > 0
                            ? $"Healthy (100% SLA · {eval.StoppingVms} draining)"
                            : $"Healthy (100% SLA · {MsrHardwareSpecs.FormatCpuFreqMhz(c.TotalLiveCpuMhz)} live)";
                }

                if (toRemove.Contains(c)) continue;

                if (c.Mode == MsrWorkloadMode.SlaContinuous)
                {
                    c.CycleTimerSeconds += dt;
                    if (c.CycleTimerSeconds >= SlaCycleSeconds)
                    {
                        c.CycleTimerSeconds -= SlaCycleSeconds;
                        float slaFactor = Mathf.Clamp(c.SlaHealth / 100f, 0.25f, 1f);
                        // CurrentPayoutPerCycle is Cr/hour; accrue smoothly every 60 s with fractional carry
                        double exactTickCr = (c.CurrentPayoutPerCycle / 60.0) * slaFactor * MsrConfig.ContractPayoutMultiplier;
                        double totalWithCarry = exactTickCr + c.FractionalCreditRemainder;
                        int payout = (int)Math.Floor(totalWithCarry);
                        c.FractionalCreditRemainder = (float)(totalWithCarry - payout);
                        if (payout > 0)
                        {
                            AccountCredits += payout;
                            c.TotalEarnedCredits += payout;
                        }
                        c.CyclesPaid++;
                        // Steady Reputation growth every 3 paid healthy cycles
                        if (c.SlaHealth >= 90f && (c.CyclesPaid % 3) == 0)
                            AwardReputation(c.Path, Math.Max(4, c.ReputationReward / 4), countCompletion: false);
                    }

                    // Hybrid Min-Max Scaling Change Orders
                    TickHybridScaling(net, c, dt);
                }
                else
                {
                    // Batch Job progress & deadline — speed driven directly by real physical CPU GHz & contention!
                    c.BatchDeadlineRemainingSec -= dt;
                    if (c.BatchDeadlineRemainingSec <= 0f)
                    {
                        FailContract(c, "Batch deadline expired", toRemove);
                        continue;
                    }

                    float clockScale = eval.BestHostClockGhz > 0.1f
                        ? (eval.BestHostClockGhz / MsrHardwareSpecs.ReferenceCoreClockGhz)
                        : 1f;
                    float speed = healthyRatio * clockScale * cpuContentionScale * Mathf.Clamp(eval.WorstThermalPerf, 0.35f, 1f);
                    c.BatchProgressUnits += dt * speed;
                    if (c.BatchProgressUnits >= c.BatchTotalUnits)
                    {
                        c.BatchProgressUnits = c.BatchTotalUnits;
                        if (c.UploadResultGb > 0.1f)
                        {
                            c.Phase = MsrContractPhase.Uploading;
                            c.TransferTotalGb = c.UploadResultGb;
                            c.TransferDoneGb = 0f;
                            c.HealthNote = "Compute done — uploading results over WAN...";
                        }
                        else
                        {
                            CompleteBatchContract(c, toRemove);
                        }
                    }
                }
            }
        }

        private sealed class PlacedVmEval
        {
            public MsrVmInstance Vm;
            public float HostPerf;
            public bool HostThrottling;
            public bool PlacedClustered;
        }

        private sealed class PlacedContractEval
        {
            public MsrActiveContract Contract;
            public bool LanOk;
            public bool WanTierOk;
            public bool WanBwOk;
            public int OfflineVms;
            public int ProvisioningVms;
            public int StoppingVms;
            public float BestHostClockGhz;
            public float WorstThermalPerf;
            public bool AnyThrottling;
            public readonly List<PlacedVmEval> OperationalVms = new List<PlacedVmEval>();
        }

        private static void TickHybridScaling(NetworkBucket net, MsrActiveContract c, float dt)
        {
            if (!c.CanScale || c.Phase != MsrContractPhase.Running) return;

            if (c.PendingOrder != null)
            {
                MsrChangeOrder ord = c.PendingOrder;
                ord.ExpiresInSeconds -= dt;

                // Optional per-Contract Auto-Approve toggle!
                if (c.AutoApproveScaling)
                {
                    if (ord.IsScaleDown)
                    {
                        ApplyScaleDown(c, ord);
                        return;
                    }
                    if (CanNetBucketFitOrder(net, c, ord))
                    {
                        ApplyScaleUp(c, ord);
                        return;
                    }
                }

                if (ord.ExpiresInSeconds <= 0f)
                {
                    if (ord.IsScaleDown)
                        ApplyScaleDown(c, ord);
                    else
                    {
                        c.PendingOrder = null;
                        c.NextScalingTimerSec = 120f + Rng.Next(80);
                    }
                }
                return;
            }

            c.NextScalingTimerSec -= dt;
            if (c.NextScalingTimerSec <= 0f)
            {
                c.NextScalingTimerSec = 105f + Rng.Next(95);
                MsrChangeOrder ord = MsrContractGenerator.TryGenerateChangeOrder(c, _nextOrderId++, Rng);
                if (ord != null)
                {
                    c.PendingOrder = ord;
                    if (c.AutoApproveScaling)
                    {
                        if (ord.IsScaleDown)
                            ApplyScaleDown(c, ord);
                        else if (CanNetBucketFitOrder(net, c, ord))
                            ApplyScaleUp(c, ord);
                    }
                }
            }
        }

        private static bool CanNetBucketFitOrder(NetworkBucket net, MsrActiveContract c, MsrChangeOrder ord)
        {
            if (net.LanShortfall || net.TotalLanMaxServers <= 0 || net.TotalWanBandwidthGbps <= 0.01f)
                return false;

            int addVms = Math.Max(0, ord.DeltaVms);
            MsrVmAggregateSpec delta = MsrContractGenerator.ComputeScaleUpAggregate(c, addVms);
            int needCpu = delta.CpuCores;
            int needRam = delta.RamGb;
            float needGpuTf = delta.GpuTflops;
            int needGpuVram = delta.GpuVramGb;
            float needTb = delta.StorageTb + Math.Max(0f, ord.DeltaExtraStorageTb);

            int freeCpu = 0, freeRam = 0, freeVram = 0;
            float freeTf = 0f;
            if (net.ComputeByGroup.TryGetValue(c.GroupName, out var hosts))
            {
                for (int i = 0; i < hosts.Count; i++)
                {
                    freeCpu += Math.Max(0, hosts[i].FreeCpu);
                    freeRam += Math.Max(0, hosts[i].FreeRam);
                    freeTf += Math.Max(0f, hosts[i].FreeGpuTf);
                    freeVram += Math.Max(0, hosts[i].FreeGpuVram);
                }
            }

            float totalTb = net.StorageTbByGroup.TryGetValue(c.GroupName, out float t) ? t : 0f;
            float usedTb = net.StorageUsedTbByGroup.TryGetValue(c.GroupName, out float u) ? u : 0f;
            return freeCpu >= needCpu && freeRam >= needRam && freeTf >= needGpuTf - 0.05f &&
                   freeVram >= needGpuVram && (totalTb - usedTb) >= needTb - 0.05f;
        }

        private static ComputeHostSlot FindBestHostForVm(List<ComputeHostSlot> hosts, MsrVmInstance vm)
        {
            // 1. Keep existing physical host if it's still online in this Group and fits (prevents VM jumping!)
            if (vm.HostComputeRefId != 0L)
            {
                for (int i = 0; i < hosts.Count; i++)
                {
                    var h = hosts[i];
                    if (h.Server.ReferenceId == vm.HostComputeRefId && FitsOnHost(h, vm))
                        return h;
                }
            }

            // 2. GPU-aware placement: GPU VMs target highest free GPU headroom; CPU-only VMs (CTL/APP/MEM/STO/NET)
            //    prefer CPU-only / lower-GPU hosts first so precious GPU accelerators stay open for GPU workers!
            bool needsGpu = vm.GpuTflops > 0.01f;
            ComputeHostSlot best = null;
            float bestScore = float.NegativeInfinity;
            for (int i = 0; i < hosts.Count; i++)
            {
                var h = hosts[i];
                if (!FitsOnHost(h, vm)) continue;
                float score;
                if (needsGpu)
                {
                    score = (h.FreeCpuMhz / 1000f) * 2.0f + h.FreeRam * 0.20f + h.FreeGpuTf * 1.25f;
                }
                else
                {
                    float gpuPenalty = h.FreeGpuTf > 0.01f ? (40f + h.FreeGpuTf * 0.50f) : 0f;
                    score = (h.FreeCpuMhz / 1000f) * 2.5f + h.FreeRam * 0.25f - gpuPenalty;
                }
                if (score > bestScore)
                {
                    bestScore = score;
                    best = h;
                }
            }
            return best;
        }

        private static bool FitsOnHost(ComputeHostSlot h, MsrVmInstance vm)
        {
            return h.FreeCpu >= vm.CpuCores &&
                   h.FreeRam >= vm.RamGb &&
                   h.FreeGpuTf >= vm.GpuTflops - 0.05f &&
                   h.FreeGpuVram >= vm.GpuVramGb;
        }

        private static bool CanFitInGroupPool(
            string groupName, MsrVmInstance vm,
            Dictionary<string, int> freeCpu, Dictionary<string, int> freeRam,
            Dictionary<string, float> freeGpuTf, Dictionary<string, int> freeGpuVram)
        {
            return freeCpu.TryGetValue(groupName, out int c) && c >= vm.CpuCores &&
                   freeRam.TryGetValue(groupName, out int r) && r >= vm.RamGb &&
                   freeGpuTf.TryGetValue(groupName, out float tf) && tf >= vm.GpuTflops - 0.05f &&
                   freeGpuVram.TryGetValue(groupName, out int vr) && vr >= vm.GpuVramGb;
        }

        private static ComputeHostSlot PickMostAvailableHost(List<ComputeHostSlot> hosts)
        {
            ComputeHostSlot best = hosts[0];
            float bestScore = -9999f;
            for (int i = 0; i < hosts.Count; i++)
            {
                float s = hosts[i].FreeCpu + hosts[i].FreeRam * 0.2f + hosts[i].FreeGpuTf * 0.4f;
                if (s > bestScore) { bestScore = s; best = hosts[i]; }
            }
            return best;
        }

        private static void DeductPooledLoad(List<ComputeHostSlot> hosts, MsrVmInstance vm)
        {
            int remCpu = vm.CpuCores;
            int remRam = vm.RamGb;
            float remTf = vm.GpuTflops;
            int remVram = vm.GpuVramGb;
            for (int i = 0; i < hosts.Count; i++)
            {
                var h = hosts[i];
                if (remCpu > 0 && h.FreeCpu > 0) { int d = Math.Min(remCpu, h.FreeCpu); h.FreeCpu -= d; remCpu -= d; }
                if (remRam > 0 && h.FreeRam > 0) { int d = Math.Min(remRam, h.FreeRam); h.FreeRam -= d; remRam -= d; }
                if (remTf > 0f && h.FreeGpuTf > 0f) { float d = Math.Min(remTf, h.FreeGpuTf); h.FreeGpuTf -= d; remTf -= d; }
                if (remVram > 0 && h.FreeGpuVram > 0) { int d = Math.Min(remVram, h.FreeGpuVram); h.FreeGpuVram -= d; remVram -= d; }
            }
        }

        private static void DegradeContractSlaOrDeadline(
            MsrActiveContract c, float dt, bool severe, List<MsrActiveContract> toRemove)
        {
            if (c.Mode == MsrWorkloadMode.BatchJob)
            {
                c.BatchDeadlineRemainingSec -= dt;
                if (c.BatchDeadlineRemainingSec <= 0f)
                    FailContract(c, "Batch job deadline missed", toRemove);
                return;
            }

            float dropRate = severe ? (c.StrictZeroThrottle ? 2.6f : 1.4f) : 0.45f;
            c.SlaHealth = Math.Max(0f, c.SlaHealth - dt * dropRate);
            if (c.SlaHealth <= 0.01f)
                FailContract(c, "SLA breached (0% health)", toRemove);
        }

        private static void CompleteBatchContract(MsrActiveContract c, List<MsrActiveContract> toRemove)
        {
            c.Phase = MsrContractPhase.Completed;
            int payout = Math.Max(1, Mathf.RoundToInt(c.CurrentPayoutPerCycle * MsrConfig.ContractPayoutMultiplier));
            AccountCredits += payout;
            c.TotalEarnedCredits += payout;
            AwardReputation(c.Path, c.ReputationReward, countCompletion: true);
            RecordHistory(c, succeeded: true, repDelta: c.ReputationReward, $"Batch completed (+{payout:N0} Cr)");
            toRemove.Add(c);
        }

        private static void FailContract(MsrActiveContract c, string reason, List<MsrActiveContract> toRemove)
        {
            c.Phase = MsrContractPhase.Failed;
            int repLoss = Math.Max(5, c.ReputationReward / 3);
            int idx = (int)c.Path;
            if (idx >= 0 && idx < Reputations.Length)
                Reputations[idx].Xp = Math.Max(0, Reputations[idx].Xp - repLoss);
            RecordHistory(c, succeeded: false, repDelta: -repLoss, reason);
            toRemove.Add(c);
        }

        private static void AwardReputation(MsrHostingPathKind path, int xp, bool countCompletion)
        {
            int idx = (int)path;
            if (idx < 0 || idx >= Reputations.Length) return;
            Reputations[idx].Xp += Math.Max(0, xp);
            if (countCompletion) Reputations[idx].CompletedContracts++;
        }

        private static void RecordHistory(MsrActiveContract c, bool succeeded, int repDelta, string note)
        {
            RecentHistory.Insert(0, new MsrCompletedLogEntry
            {
                ContractId = c.ContractId,
                Title = c.Title,
                ClientName = c.ClientName,
                Path = c.Path,
                Succeeded = succeeded,
                TotalEarnedCredits = c.TotalEarnedCredits,
                RepDelta = repDelta,
                OutcomeNote = note
            });
            while (RecentHistory.Count > MaxHistoryEntries)
                RecentHistory.RemoveAt(RecentHistory.Count - 1);
        }

        // =====================================================================
        // STEP C2: FREE-HEADROOM SERVER R&D CONTRIBUTION (MULTI-DATACENTER!)
        // =====================================================================
        private static void TickNetworkResearchContribution(NetworkBucket net, float dt)
        {
            MsrResearchNode activeNode = MsrResearchEngine.GetActiveNode();
            bool hasActiveResearch = activeNode != null && !activeNode.Unlocked;

            // Count RD-enabled groups on this network (for fair Networking branch fabric sharing & WAN contribution)
            int rdGroupCountOnNet = 0;
            foreach (string g in net.AllGroupNames)
                if (MsrResearchEngine.IsGroupRdEnabled(net.ScopeId, g)) rdGroupCountOnNet++;

            if (rdGroupCountOnNet > 0 && net.TotalWanBandwidthGbps > 0.01f)
            {
                float netWanTotalGBps = net.TotalWanBandwidthGbps / 8f;
                float netWanAvailGBps = Math.Max(netWanTotalGBps * 0.40f, netWanTotalGBps - net.ActiveWanTrafficGBps);
                MsrResearchEngine.AddWorldRdWanGBps(netWanAvailGBps);
                if (hasActiveResearch && (activeNode.Phase == MsrResearchPhase.Downloading || activeNode.Phase == MsrResearchPhase.Uploading))
                    net.ActiveWanTrafficGBps += netWanAvailGBps;
            }

            float lanGBps = net.TotalLanFabricGbps / 8f;

            foreach (string g in net.AllGroupNames)
            {
                bool rdOn = MsrResearchEngine.IsGroupRdEnabled(net.ScopeId, g);

                int freeCpu = 0;
                int freeRam = 0;
                float freeGpuTf = 0f;
                float freeCpuMhzTotal = 0f;
                float weightedGpu = 0f;

                if (net.ComputeByGroup.TryGetValue(g, out var hosts))
                {
                    for (int i = 0; i < hosts.Count; i++)
                    {
                        ComputeHostSlot h = hosts[i];
                        float fMhz = h.FreeCpuMhz; // Real unused physical MHz after live customer demand!
                        int fc = Mathf.Clamp(Mathf.RoundToInt(fMhz / MsrHardwareSpecs.ReferenceCoreClockMhz), 0, h.Cap.CpuCores);
                        int fr = Math.Max(0, h.FreeRam);
                        float fg = Math.Max(0f, h.FreeGpuTf);
                        float perf = Mathf.Clamp(h.Rack.Thermal.PerformanceScale, 0f, 1f);

                        freeCpu += fc;
                        freeCpuMhzTotal += fMhz;
                        freeRam += fr;
                        freeGpuTf += fg;
                        weightedGpu += fg * perf;
                    }
                }

                float capTb = net.StorageTbByGroup.TryGetValue(g, out float ct) ? ct : 0f;
                float usedTb = net.StorageUsedTbByGroup.TryGetValue(g, out float ut) ? ut : 0f;
                float capIo = net.StorageIoByGroup.TryGetValue(g, out float ci) ? ci : 0f;
                float usedIo = net.StorageActiveIoByGroup.TryGetValue(g, out float ui) ? ui : 0f;
                float freeTb = Math.Max(0f, capTb - usedTb);
                float freeIo = Math.Max(0f, capIo - usedIo);
                int storSrvCount = net.StorageByGroup.TryGetValue(g, out var stList) ? stList.Count : 0;

                // Efficiency checks (RAM balance, SAN scratch space, and LAN fabric)
                float ramRatio = freeCpu > 0 ? Mathf.Clamp01(freeRam / (freeCpu * 2.0f)) : 0f;
                float ramEff = freeCpu > 0 ? Mathf.Lerp(0.35f, 1.00f, ramRatio) : 1.0f;
                bool hasSan = capTb >= 2f && capIo >= 1f;
                float sanEff = hasSan ? 1.0f : 0.25f;
                bool lanOk = net.TotalLanMaxServers > 0 && !net.LanShortfall;
                float lanEff = lanOk ? 1.0f : 0.50f;
                float overallEff = ramEff * sanEff * lanEff;

                // R&D compute rate derived naturally from real unused physical GHz + GPU TFLOPS!
                float potentialRp = (freeCpuMhzTotal / MsrHardwareSpecs.ReferenceCoreClockMhz + weightedGpu * 0.5f) * overallEff;
                float branchBonusRp = 0f;

                // Branch-specific hardware helper bonuses (~10-20% reward for strong SAN/Fabric without bypassing Compute)
                if (hasActiveResearch && rdOn)
                {
                    if (activeNode.Branch == MsrResearchBranch.Storage && freeIo > 0.01f)
                        branchBonusRp = freeIo * 0.50f * sanEff * lanEff;
                    else if (activeNode.Branch == MsrResearchBranch.Networking && rdGroupCountOnNet > 0 && (net.TotalLanFabricGbps > 0f || net.TotalWanBandwidthGbps > 0f))
                        branchBonusRp = ((net.TotalLanFabricGbps + net.TotalWanBandwidthGbps * 2f) * 0.08f * lanEff) / rdGroupCountOnNet;
                }

                float reportedRp = potentialRp + branchBonusRp;
                int cloningCount = 0;
                int runningCount = 0;
                int desiredCount = 0;

                // Phase-aware Stateful R&D Worker VMs (staggered SAN template cloning & smooth ramp!)
                if (hasActiveResearch && rdOn)
                {
                    if (activeNode.Phase == MsrResearchPhase.Computing && !activeNode.IsStorageStalled && (potentialRp + branchBonusRp) > 0.01f)
                    {
                        float liveComputeRp = UpdateRdComputeWorkersForGroup(
                            net, g, activeNode, hosts, overallEff, capIo, lanGBps, storSrvCount, dt,
                            out runningCount, out cloningCount, out desiredCount);

                        if (runningCount > 0 || cloningCount > 0)
                            net.RdActiveGroups.Add(g);

                        // Live RP/s smoothly ramps up as workers finish cloning & booting!
                        float bonusScale = desiredCount > 0 ? ((float)runningCount / desiredCount) : 1f;
                        reportedRp = liveComputeRp + branchBonusRp * bonusScale;
                    }
                    else if ((activeNode.Phase == MsrResearchPhase.Downloading || activeNode.Phase == MsrResearchPhase.Uploading) &&
                             freeIo > 0.01f && net.TotalWanBandwidthGbps > 0.01f)
                    {
                        net.RdTransferGroups.Add(g);
                        UpdateRdTransferWorkerForGroup(net.ScopeId, g, activeNode, hosts, dt);
                    }
                }

                string note;
                if (freeCpu <= 0 && freeGpuTf <= 0.01f)
                    note = "No free Compute headroom";
                else if (cloningCount > 0)
                    note = $"Spinning up ({runningCount}/{desiredCount} online, {cloningCount} cloning)";
                else if (!hasSan)
                    note = $"25% eff — add Storage Server to '{g}'";
                else if (!lanOk)
                    note = "50% eff — LAN Switch shortfall";
                else if (ramRatio < 0.99f)
                    note = $"{overallEff * 100f:F0}% eff — add ECC RAM (need 2 GB/vCPU)";
                else
                    note = "100% Optimal R&D efficiency";

                MsrResearchEngine.RecordGroupContribution(net.ScopeId, new MsrGroupRdTelemetry
                {
                    GroupName = g,
                    RdEnabled = rdOn,
                    RpPerSec = reportedRp,
                    Efficiency = overallEff,
                    FreeCpuCores = freeCpu,
                    FreeRamGb = freeRam,
                    FreeGpuTflops = freeGpuTf,
                    FreeStorageTb = freeTb,
                    FreeStorageIoGbps = freeIo,
                    StatusNote = note
                });
            }
        }

        private static string GetRdVmPrefix(MsrResearchNode node)
        {
            string b = node.Branch == MsrResearchBranch.Compute ? "comp"
                     : node.Branch == MsrResearchBranch.Storage ? "san"
                     : "net";
            return $"rd-t{node.TargetTier}{b}";
        }

        private static string AllocateRdWorkerName(string prefix)
        {
            for (int seq = 1; seq <= 999; seq++)
            {
                string cand = $"{prefix}-{seq:00}";
                bool used = false;
                foreach (var kv in RdWorkerByHostRefId)
                {
                    if (string.Equals(kv.Value.Vm.Name, cand, StringComparison.OrdinalIgnoreCase))
                    {
                        used = true;
                        break;
                    }
                }
                if (!used)
                {
                    for (int i = 0; i < RdDrainingEntries.Count; i++)
                    {
                        if (string.Equals(RdDrainingEntries[i].Vm.Name, cand, StringComparison.OrdinalIgnoreCase))
                        {
                            used = true;
                            break;
                        }
                    }
                }
                if (!used) return cand;
            }
            return $"{prefix}-{_nextVmId++}";
        }

        private static float UpdateRdComputeWorkersForGroup(
            NetworkBucket net, string groupName, MsrResearchNode node, List<ComputeHostSlot> hosts,
            float overallEff, float groupSanIo, float lanGBps, int storSrvCount, float dt,
            out int runningCount, out int cloningCount, out int desiredCount)
        {
            runningCount = 0;
            cloningCount = 0;
            desiredCount = 0;
            if (hosts == null || hosts.Count == 0) return 0f;

            string prefix = GetRdVmPrefix(node);
            float speedMult = MsrConfig.ResearchSpeedMultiplier;
            float cloneDuration = ComputeRdCloneSeconds(node);
            float ioSpeed = Mathf.Clamp(Math.Min(Math.Max(1.5f, groupSanIo), Math.Max(1.5f, lanGBps)) / 4.0f, 0.55f, 2.2f);
            int maxConcurrentClones = Mathf.Clamp(2 + storSrvCount / 2, 2, 6);

            var groupEntries = new List<MsrRdVmEntry>(hosts.Count);
            int activeClones = 0;

            for (int i = 0; i < hosts.Count; i++)
            {
                ComputeHostSlot h = hosts[i];
                float fMhz = h.FreeCpuMhz; // Unused physical MHz on this host!
                int fc = Mathf.Clamp(Mathf.RoundToInt(fMhz / MsrHardwareSpecs.ReferenceCoreClockMhz), 0, h.Cap.CpuCores);
                int fr = Math.Max(0, h.FreeRam);
                float fg = Math.Max(0f, h.FreeGpuTf);
                int fv = Math.Max(0, h.FreeGpuVram);
                if (fMhz < 200f && fg <= 0.01f) continue;

                desiredCount++;
                long hostId = h.Server.ReferenceId;
                string hostName = string.IsNullOrWhiteSpace(h.Server.DisplayName) ? "2U Compute Server" : h.Server.DisplayName;
                string rackName = string.IsNullOrWhiteSpace(h.Rack.DisplayName) ? "12U Rack" : h.Rack.DisplayName;

                if (RdWorkerByHostRefId.TryGetValue(hostId, out MsrRdVmEntry existing))
                {
                    if (existing.NodeId != node.Id || existing.IsTransferWorker)
                    {
                        // Different project or transfer daemon was on this host -> spin it down cleanly in background!
                        if (!(existing.Vm.Status == MsrVmStatus.Provisioning && existing.Vm.LifecycleProgress <= 0.001f))
                        {
                            existing.Vm.Status = MsrVmStatus.ShuttingDown;
                            existing.Vm.LifecycleProgress = 0f;
                            existing.Vm.LifecycleDurationSec = 2.4f;
                            existing.Vm.CpuCores = 0;
                            existing.Vm.RamGb = 0;
                            existing.Vm.GpuTflops = 0f;
                            existing.Vm.GpuVramGb = 0;
                            existing.Vm.StatusNote = "Switching workload — stopping 0%";
                            existing.EffectiveLoad = 0.2f;
                            existing.HostRpPerSec = 0f;
                            RdDrainingEntries.Add(existing);
                        }
                        RdWorkerByHostRefId.Remove(hostId);
                        existing = null;
                    }
                }

                if (existing == null)
                {
                    string vmName = AllocateRdWorkerName(prefix);
                    var vm = new MsrVmInstance
                    {
                        VmId = -(100000 + (int)node.Id * 10000 + (Math.Abs((int)(hostId & 0xFFFF)) % 9999)),
                        Name = vmName,
                        CpuCores = fc,
                        RamGb = fr,
                        GpuTflops = fg,
                        GpuVramGb = fv,
                        StorageTb = 0f,
                        Status = MsrVmStatus.Provisioning,
                        LifecycleProgress = 0f,
                        LifecycleDurationSec = cloneDuration,
                        StatusNote = "Queued (cloning template)",
                        HostComputeRefId = hostId,
                        HostComputeName = hostName,
                        HostRackName = rackName
                    };
                    existing = new MsrRdVmEntry
                    {
                        Vm = vm,
                        ScopeId = net.ScopeId,
                        GroupName = groupName,
                        ProjectTitle = node.Title,
                        NodeId = node.Id,
                        IsTransferWorker = false,
                        HostRackRefId = h.Rack.ReferenceId,
                        EffectiveLoad = 0f,
                        HostRpPerSec = 0f,
                        DesiredThisTick = true
                    };
                    RdWorkerByHostRefId[hostId] = existing;
                }
                else
                {
                    // If user resumed R&D while this worker was mid-shutdown, boot it cleanly back up!
                    if (existing.Vm.Status == MsrVmStatus.ShuttingDown)
                    {
                        existing.Vm.Status = MsrVmStatus.Provisioning;
                        existing.Vm.LifecycleProgress = Mathf.Clamp(1f - existing.Vm.LifecycleProgress, 0.35f, 0.80f);
                        existing.Vm.LifecycleDurationSec = cloneDuration;
                    }
                    existing.ScopeId = net.ScopeId;
                    existing.GroupName = groupName;
                    existing.ProjectTitle = node.Title;
                    existing.HostRackRefId = h.Rack.ReferenceId;
                    existing.DesiredThisTick = true;
                    existing.Vm.CpuCores = fc;
                    existing.Vm.RamGb = fr;
                    existing.Vm.GpuTflops = fg;
                    existing.Vm.GpuVramGb = fv;
                    existing.Vm.HostComputeName = hostName;
                    existing.Vm.HostRackName = rackName;
                }

                if (existing.Vm.Status == MsrVmStatus.Provisioning && existing.Vm.LifecycleProgress > 0.001f)
                    activeClones++;

                groupEntries.Add(existing);
            }

            float liveGroupRp = 0f;
            for (int i = 0; i < groupEntries.Count; i++)
            {
                MsrRdVmEntry ent = groupEntries[i];
                MsrVmInstance vm = ent.Vm;
                ComputeHostSlot h = FindHostSlot(hosts, vm.HostComputeRefId);
                if (h == null) continue;

                float perf = Mathf.Clamp(h.Rack.Thermal.PerformanceScale, 0f, 1f);
                float hostFreeMhz = h.FreeCpuMhz;
                float rawHostRp = (hostFreeMhz / MsrHardwareSpecs.ReferenceCoreClockMhz + vm.GpuTflops * perf * 0.5f) * overallEff;
                float displayHostRp = rawHostRp * speedMult;
                bool throttled = h.Rack.Thermal.Status == MsrThermalStatus.Throttling;

                if (vm.Status == MsrVmStatus.Provisioning)
                {
                    bool canAdvance = vm.LifecycleProgress > 0.001f;
                    if (!canAdvance && activeClones < maxConcurrentClones)
                    {
                        canAdvance = true;
                        activeClones++;
                    }

                    if (canAdvance)
                    {
                        float dur = vm.LifecycleDurationSec > 0.5f ? vm.LifecycleDurationSec : cloneDuration;
                        vm.LifecycleProgress = Mathf.Clamp01(vm.LifecycleProgress + (dt * ioSpeed) / dur);
                        net.ActiveLanTrafficGBps += 0.55f;
                        net.StorageActiveIoByGroup[groupName] = (net.StorageActiveIoByGroup.TryGetValue(groupName, out float curIo) ? curIo : 0f) + 0.55f;

                        if (vm.LifecycleProgress < 0.999f)
                        {
                            if (vm.LifecycleProgress < 0.75f)
                            {
                                vm.StatusNote = $"Cloning template {vm.LifecycleProgress / 0.75f * 100f:F0}%";
                                ent.EffectiveLoad = 0.25f;
                                vm.DemandCpuMhz = hostFreeMhz * 0.25f;
                                vm.LiveCpuMhz = vm.DemandCpuMhz;
                                vm.LiveCpuDuty = 0.25f;
                            }
                            else
                            {
                                vm.StatusNote = $"Booting worker OS {(vm.LifecycleProgress - 0.75f) / 0.25f * 100f:F0}%";
                                ent.EffectiveLoad = 0.55f;
                                vm.DemandCpuMhz = hostFreeMhz * 0.55f;
                                vm.LiveCpuMhz = vm.DemandCpuMhz;
                                vm.LiveCpuDuty = 0.55f;
                            }
                            ent.HostRpPerSec = 0f;
                            cloningCount++;
                            continue;
                        }

                        // Boot complete -> promote to Running!
                        vm.LifecycleProgress = 1f;
                        vm.Status = throttled ? MsrVmStatus.Degraded : MsrVmStatus.Running;
                    }
                    else
                    {
                        vm.StatusNote = "Queued (cloning template)";
                        vm.DemandCpuMhz = 0f;
                        vm.LiveCpuMhz = 0f;
                        vm.LiveCpuDuty = 0f;
                        ent.EffectiveLoad = 0f;
                        ent.HostRpPerSec = 0f;
                        cloningCount++;
                        continue;
                    }
                }

                vm.Status = throttled ? MsrVmStatus.Degraded : MsrVmStatus.Running;
                vm.DemandCpuMhz = hostFreeMhz;
                vm.LiveCpuMhz = hostFreeMhz;
                vm.LiveCpuDuty = hostFreeMhz > 1f ? 1.0f : 0f;
                vm.ContentionPct = 0f;
                vm.StatusNote = throttled
                    ? $"R&D Throttled ({displayHostRp:F1} RP/s)"
                    : $"R&D: {node.Title} ({displayHostRp:F1} RP/s)";
                ent.EffectiveLoad = 1.0f;
                ent.HostRpPerSec = rawHostRp;
                liveGroupRp += rawHostRp;
                runningCount++;
            }

            return liveGroupRp;
        }

        private static void UpdateRdTransferWorkerForGroup(
            long scopeId, string groupName, MsrResearchNode node, List<ComputeHostSlot> hosts, float dt)
        {
            if (hosts == null || hosts.Count == 0) return;

            bool isDl = node.Phase == MsrResearchPhase.Downloading;
            string expectedName = isDl ? $"rd-t{node.TargetTier}-ingest" : $"rd-t{node.TargetTier}-upload";

            // Reuse existing transfer worker host in this group if still online
            ComputeHostSlot chosen = null;
            MsrRdVmEntry existing = null;
            for (int i = 0; i < hosts.Count; i++)
            {
                if (RdWorkerByHostRefId.TryGetValue(hosts[i].Server.ReferenceId, out var ent) &&
                    ent.IsTransferWorker && ent.NodeId == node.Id)
                {
                    chosen = hosts[i];
                    existing = ent;
                    break;
                }
            }
            if (chosen == null) chosen = PickMostAvailableHost(hosts);

            long hostId = chosen.Server.ReferenceId;
            string hostName = string.IsNullOrWhiteSpace(chosen.Server.DisplayName) ? "2U Compute Server" : chosen.Server.DisplayName;
            string rackName = string.IsNullOrWhiteSpace(chosen.Rack.DisplayName) ? "12U Rack" : chosen.Rack.DisplayName;

            if (existing == null && RdWorkerByHostRefId.TryGetValue(hostId, out var prev))
            {
                if (!(prev.Vm.Status == MsrVmStatus.Provisioning && prev.Vm.LifecycleProgress <= 0.001f))
                {
                    prev.Vm.Status = MsrVmStatus.ShuttingDown;
                    prev.Vm.LifecycleProgress = 0f;
                    prev.Vm.LifecycleDurationSec = 2.4f;
                    prev.Vm.CpuCores = 0;
                    prev.Vm.RamGb = 0;
                    prev.Vm.GpuTflops = 0f;
                    prev.Vm.GpuVramGb = 0;
                    prev.Vm.StatusNote = "Switching phase — stopping 0%";
                    prev.EffectiveLoad = 0.2f;
                    prev.HostRpPerSec = 0f;
                    RdDrainingEntries.Add(prev);
                }
                RdWorkerByHostRefId.Remove(hostId);
            }

            if (existing == null)
            {
                var vm = new MsrVmInstance
                {
                    VmId = -(200000 + (int)node.Id * 100 + (isDl ? 1 : 2)),
                    Name = expectedName,
                    CpuCores = Math.Min(2, Math.Max(0, chosen.FreeCpu)),
                    RamGb = Math.Min(4, Math.Max(0, chosen.FreeRam)),
                    Status = MsrVmStatus.Provisioning,
                    LifecycleProgress = 0f,
                    LifecycleDurationSec = 1.8f,
                    StatusNote = "Cloning transfer VM 0%",
                    HostComputeRefId = hostId,
                    HostComputeName = hostName,
                    HostRackName = rackName
                };
                existing = new MsrRdVmEntry
                {
                    Vm = vm,
                    ScopeId = scopeId,
                    GroupName = groupName,
                    ProjectTitle = node.Title,
                    NodeId = node.Id,
                    IsTransferWorker = true,
                    HostRackRefId = chosen.Rack.ReferenceId,
                    EffectiveLoad = 0.15f,
                    HostRpPerSec = 0f,
                    DesiredThisTick = true
                };
                RdWorkerByHostRefId[hostId] = existing;
            }
            else
            {
                existing.ScopeId = scopeId;
                existing.GroupName = groupName;
                existing.ProjectTitle = node.Title;
                existing.HostRackRefId = chosen.Rack.ReferenceId;
                existing.DesiredThisTick = true;
                existing.Vm.Name = expectedName;
                existing.Vm.CpuCores = Math.Min(2, Math.Max(0, chosen.FreeCpu));
                existing.Vm.RamGb = Math.Min(4, Math.Max(0, chosen.FreeRam));
                existing.Vm.HostComputeName = hostName;
                existing.Vm.HostRackName = rackName;
            }

            MsrVmInstance tvm = existing.Vm;
            if (tvm.Status == MsrVmStatus.Provisioning)
            {
                tvm.LifecycleProgress = Mathf.Clamp01(tvm.LifecycleProgress + dt / 1.8f);
                if (tvm.LifecycleProgress < 0.999f)
                {
                    tvm.StatusNote = $"Booting transfer VM {tvm.LifecycleProgress * 100f:F0}%";
                    existing.EffectiveLoad = 0.2f;
                    return;
                }
            }

            tvm.Status = isDl ? MsrVmStatus.Downloading : MsrVmStatus.Running;
            tvm.DemandCpuMhz = Math.Min(chosen.FreeCpuMhz, 900f);
            tvm.LiveCpuMhz = tvm.DemandCpuMhz;
            tvm.LiveCpuDuty = 0.20f;
            tvm.StatusNote = isDl
                ? $"R&D Download ({node.DownloadFraction * 100f:F0}%)"
                : $"R&D Lab Upload ({node.UploadFraction * 100f:F0}%)";
            existing.EffectiveLoad = 0.25f;
        }

        private static ComputeHostSlot FindHostSlot(List<ComputeHostSlot> hosts, long hostRefId)
        {
            for (int i = 0; i < hosts.Count; i++)
                if (hosts[i].Server.ReferenceId == hostRefId) return hosts[i];
            return null;
        }

        private static void FinalizeRdWorkerShutdownsAndIndices(List<NetworkBucket> buckets, float dt)
        {
            // Map all currently online hosts so preempted / offline hosts never double-count resources
            var hostById = new Dictionary<long, ComputeHostSlot>();
            for (int b = 0; b < buckets.Count; b++)
            {
                foreach (var kv in buckets[b].ComputeByGroup)
                {
                    for (int i = 0; i < kv.Value.Count; i++)
                        hostById[kv.Value[i].Server.ReferenceId] = kv.Value[i];
                }
            }

            var toRemoveHosts = new List<long>();
            var shutdownQueueByGroup = new Dictionary<string, List<MsrRdVmEntry>>(StringComparer.OrdinalIgnoreCase);

            foreach (var kv in RdWorkerByHostRefId)
            {
                MsrRdVmEntry ent = kv.Value;
                if (ent.DesiredThisTick) continue;

                // Never even started cloning -> cancel immediately from queue
                if (ent.Vm.Status == MsrVmStatus.Provisioning && ent.Vm.LifecycleProgress <= 0.001f)
                {
                    toRemoveHosts.Add(kv.Key);
                    continue;
                }

                // Transition into graceful ShuttingDown
                if (ent.Vm.Status != MsrVmStatus.ShuttingDown)
                {
                    ent.Vm.Status = MsrVmStatus.ShuttingDown;
                    ent.Vm.LifecycleProgress = 0f;
                    ent.Vm.LifecycleDurationSec = ent.IsTransferWorker ? 2.0f : 3.2f;
                    ent.Vm.StatusNote = "Queued (shutting down)";
                    ent.HostRpPerSec = 0f;
                }

                // Clamp footprint to remaining free headroom so preempted hosts NEVER exceed 100%
                if (hostById.TryGetValue(kv.Key, out ComputeHostSlot h))
                {
                    ent.Vm.CpuCores = Math.Min(ent.Vm.CpuCores, Math.Max(0, h.Cap.CpuCores));
                    ent.Vm.LiveCpuMhz = Math.Min(ent.Vm.LiveCpuMhz, h.FreeCpuMhz) * Mathf.Lerp(0.4f, 0f, ent.Vm.LifecycleProgress);
                    ent.Vm.DemandCpuMhz = ent.Vm.LiveCpuMhz;
                    ent.Vm.RamGb = Math.Min(ent.Vm.RamGb, Math.Max(0, h.FreeRam));
                    ent.Vm.GpuTflops = Math.Min(ent.Vm.GpuTflops, Math.Max(0f, h.FreeGpuTf));
                    ent.Vm.GpuVramGb = Math.Min(ent.Vm.GpuVramGb, Math.Max(0, h.FreeGpuVram));
                }
                else
                {
                    ent.Vm.CpuCores = 0;
                    ent.Vm.LiveCpuMhz = 0f;
                    ent.Vm.DemandCpuMhz = 0f;
                    ent.Vm.RamGb = 0;
                    ent.Vm.GpuTflops = 0f;
                    ent.Vm.GpuVramGb = 0;
                }

                string gKey = ent.GroupName ?? string.Empty;
                if (!shutdownQueueByGroup.TryGetValue(gKey, out var gList))
                {
                    gList = new List<MsrRdVmEntry>();
                    shutdownQueueByGroup[gKey] = gList;
                }
                gList.Add(ent);
            }

            // Advance staggered shutdown waves per Group (up to 6 shutting down concurrently per Group!)
            const int maxConcurrentStops = 6;
            foreach (var kv in shutdownQueueByGroup)
            {
                var list = kv.Value;
                int activeStops = 0;
                for (int i = 0; i < list.Count; i++)
                    if (list[i].Vm.LifecycleProgress > 0.001f) activeStops++;

                for (int i = 0; i < list.Count; i++)
                {
                    MsrRdVmEntry ent = list[i];
                    bool canAdvance = ent.Vm.LifecycleProgress > 0.001f;
                    if (!canAdvance && activeStops < maxConcurrentStops)
                    {
                        canAdvance = true;
                        activeStops++;
                    }

                    if (canAdvance)
                    {
                        float dur = ent.Vm.LifecycleDurationSec > 0.5f ? ent.Vm.LifecycleDurationSec : 3.2f;
                        ent.Vm.LifecycleProgress = Mathf.Clamp01(ent.Vm.LifecycleProgress + dt / dur);
                        if (ent.Vm.LifecycleProgress >= 0.999f)
                        {
                            toRemoveHosts.Add(ent.Vm.HostComputeRefId);
                            continue;
                        }
                        bool preempted = ent.Vm.CpuCores == 0 && ent.Vm.GpuTflops <= 0.01f;
                        ent.EffectiveLoad = Mathf.Lerp(0.35f, 0f, ent.Vm.LifecycleProgress);
                        ent.Vm.StatusNote = preempted
                            ? $"Preempted — draining {ent.Vm.LifecycleProgress * 100f:F0}%"
                            : ent.Vm.LifecycleProgress < 0.65f
                                ? $"Checkpointing to SAN {ent.Vm.LifecycleProgress / 0.65f * 100f:F0}%"
                                : $"Shutting down {(ent.Vm.LifecycleProgress - 0.65f) / 0.35f * 100f:F0}%";
                    }
                    else
                    {
                        ent.EffectiveLoad = 0.2f;
                        ent.Vm.StatusNote = "Queued (shutting down)";
                    }
                }
            }

            for (int i = 0; i < toRemoveHosts.Count; i++)
                RdWorkerByHostRefId.Remove(toRemoveHosts[i]);

            // Advance background draining entries (from project/phase switches on the same host)
            for (int i = RdDrainingEntries.Count - 1; i >= 0; i--)
            {
                MsrRdVmEntry ent = RdDrainingEntries[i];
                float dur = ent.Vm.LifecycleDurationSec > 0.5f ? ent.Vm.LifecycleDurationSec : 2.4f;
                ent.Vm.LifecycleProgress = Mathf.Clamp01(ent.Vm.LifecycleProgress + dt / dur);
                if (ent.Vm.LifecycleProgress >= 0.999f)
                {
                    RdDrainingEntries.RemoveAt(i);
                    continue;
                }
                ent.EffectiveLoad = Mathf.Lerp(0.25f, 0f, ent.Vm.LifecycleProgress);
                ent.Vm.StatusNote = $"Draining & stopping {ent.Vm.LifecycleProgress * 100f:F0}%";
            }

            // Rebuild live UI indices in stable alphabetical VM-name order
            var allLive = new List<MsrRdVmEntry>(RdWorkerByHostRefId.Count + RdDrainingEntries.Count);
            foreach (var kv in RdWorkerByHostRefId) allLive.Add(kv.Value);
            for (int i = 0; i < RdDrainingEntries.Count; i++) allLive.Add(RdDrainingEntries[i]);
            allLive.Sort((a, b) => string.Compare(a.Vm.Name, b.Vm.Name, StringComparison.OrdinalIgnoreCase));

            for (int i = 0; i < allLive.Count; i++)
                RegisterRdVm(allLive[i]);
        }

        private static void RegisterRdVm(MsrRdVmEntry entry)
        {
            ActiveRdVms.Add(entry);

            string grpKey = MakeScopedGroupKey(entry.ScopeId, entry.GroupName);
            if (!string.IsNullOrEmpty(grpKey))
            {
                if (!RdVmsByGroup.TryGetValue(grpKey, out var gList))
                {
                    gList = new List<MsrRdVmEntry>();
                    RdVmsByGroup[grpKey] = gList;
                }
                gList.Add(entry);
            }

            if (entry.Vm.HostComputeRefId != 0L)
            {
                if (!VmsByHostRefId.TryGetValue(entry.Vm.HostComputeRefId, out var hostList))
                {
                    hostList = new List<MsrVmInstance>();
                    VmsByHostRefId[entry.Vm.HostComputeRefId] = hostList;
                }
                hostList.Add(entry.Vm);
            }
        }

        // =====================================================================
        // STEP D: PUSH LIVE UTILIZATION TO EACH RACK (REAL WATTS & ROOM HEAT!)
        // =====================================================================
        private static void ApplyRackLoads(NetworkBucket net)
        {
            // Compute per-server utilization directly from real organic MHz demand + RAM/GPU + R&D headroom!
            foreach (var kv in net.ComputeByGroup)
            {
                for (int i = 0; i < kv.Value.Count; i++)
                {
                    ComputeHostSlot h = kv.Value[i];
                    float cpuU = h.Cap.CpuMhz > 1f ? Mathf.Clamp01(h.UsedCpuMhz / h.Cap.CpuMhz) : 0f;
                    float ramU = h.Cap.RamGb > 0 ? Mathf.Clamp01((float)(h.Cap.RamGb - h.FreeRam) / h.Cap.RamGb) : 0f;
                    float gpuU = h.Cap.GpuTflops > 0.01f ? Mathf.Clamp01((h.Cap.GpuTflops - h.FreeGpuTf) / h.Cap.GpuTflops) : 0f;
                    float contractLoad = Mathf.Clamp01(Mathf.Max(cpuU, Mathf.Max(ramU * 0.45f, gpuU)));

                    float hostLiveMhz = Math.Min(h.TotalCpuMhz, h.UsedCpuMhz);
                    float load = contractLoad;
                    if (RdWorkerByHostRefId.TryGetValue(h.Server.ReferenceId, out MsrRdVmEntry rdEnt) && rdEnt.EffectiveLoad > 0.001f)
                    {
                        load = Mathf.Clamp01(load + (1f - load) * rdEnt.EffectiveLoad);
                        hostLiveMhz = Math.Min(h.TotalCpuMhz, hostLiveMhz + rdEnt.Vm.LiveCpuMhz);
                    }

                    UnitLoadByRefId[h.Server.ReferenceId] = load;
                    HostLiveCpuMhzByRefId[h.Server.ReferenceId] = hostLiveMhz;
                    HostAllocatedVcpuByRefId[h.Server.ReferenceId] = Math.Max(0, h.MaxVcpu - h.FreeCpu);

                    bool compBusy = load > 0.01f;
                    bool compWarn = h.TotalCpuMhz > 1f && h.UsedCpuMhz > h.TotalCpuMhz * 1.01f;
                    if (VmsByHostRefId.TryGetValue(h.Server.ReferenceId, out var hostVms) && hostVms.Count > 0)
                    {
                        compBusy = true;
                        for (int vi = 0; vi < hostVms.Count; vi++)
                        {
                            if (hostVms[vi].Status == MsrVmStatus.Degraded || hostVms[vi].Status == MsrVmStatus.Offline)
                            {
                                compWarn = true;
                                break;
                            }
                        }
                    }
                    UnitLedFlagsByRefId[h.Server.ReferenceId] = (byte)((compBusy ? LedFlagBusy : 0) | (compWarn ? LedFlagWarn : 0));
                }
            }

            MsrResearchNode activeRdNode = MsrResearchEngine.GetActiveNode();
            bool rdSanStalled = activeRdNode != null && activeRdNode.IsStorageStalled;

            foreach (var kv in net.StorageByGroup)
            {
                bool rdComputeBusy = net.RdActiveGroups.Contains(kv.Key);
                bool rdTransferBusy = net.RdTransferGroups.Contains(kv.Key);
                float capTb = net.StorageTbByGroup.TryGetValue(kv.Key, out float t) ? t : 0f;
                float usedTb = (net.StorageUsedTbByGroup.TryGetValue(kv.Key, out float u) ? u : 0f) + MsrResearchEngine.GetGroupRdStorageUsedTb(net.ScopeId, kv.Key);
                float capIo = net.StorageIoByGroup.TryGetValue(kv.Key, out float ci) ? ci : 0f;
                float actIo = net.StorageActiveIoByGroup.TryGetValue(kv.Key, out float ai) ? ai : 0f;

                float tbRatio = capTb > 0.01f ? Mathf.Clamp01(usedTb / capTb) : 0f;
                float ioRatio = capIo > 0.01f ? Mathf.Clamp01(actIo / capIo) : 0f;
                float storLoad = Mathf.Clamp01(tbRatio * 0.35f + ioRatio * 0.65f);
                if (rdComputeBusy) storLoad = Mathf.Max(storLoad, 0.80f);
                else if (rdTransferBusy) storLoad = Mathf.Max(storLoad, 0.70f);

                bool storBusy = storLoad > 0.01f || usedTb > 0.01f || actIo > 0.01f;
                bool storWarn = tbRatio > 0.85f || (rdSanStalled && (rdComputeBusy || rdTransferBusy));
                byte storFlags = (byte)((storBusy ? LedFlagBusy : 0) | (storWarn ? LedFlagWarn : 0));

                for (int i = 0; i < kv.Value.Count; i++)
                {
                    long sid = kv.Value[i].ReferenceId;
                    UnitLoadByRefId[sid] = storLoad;
                    UnitLedFlagsByRefId[sid] = storFlags;
                }
            }

            float wanLoad = net.TotalWanBandwidthGbps > 0.01f
                ? Mathf.Clamp01((net.ActiveWanTrafficGBps * 8f) / net.TotalWanBandwidthGbps)
                : 0f;
            float lanLoad = net.TotalLanFabricGbps > 0.01f
                ? Mathf.Clamp01((net.ActiveLanTrafficGBps * 8f) / net.TotalLanFabricGbps)
                : 0f;
            float netChassisLoad = Mathf.Clamp01(Mathf.Max(wanLoad, lanLoad));
            bool netBusy = netChassisLoad > 0.01f || net.ActiveLanTrafficGBps > 0.01f || net.ActiveWanTrafficGBps > 0.01f;
            byte netFlags = (byte)((netBusy ? LedFlagBusy : 0) | (net.LanShortfall ? LedFlagWarn : 0));

            // Push weighted load & live LED dirty flags onto every MsrRack12U in this network!
            for (int r = 0; r < net.Racks.Count; r++)
            {
                MsrRack12U rack = net.Racks[r];
                var structs = rack.RailBoard?.Structures;
                bool prevRackBusy = rack.Thermal.LoadFactor > 0.01f;
                if (structs == null || structs.Count == 0)
                {
                    rack.Thermal.LoadFactor = 0f;
                    if (prevRackBusy) rack.MarkLedsDirty();
                    continue;
                }

                float weightedLoad = 0f;
                float totalDeltaWatts = 0f;
                bool anyUnitLedChanged = false;
                for (int i = 0; i < structs.Count; i++)
                {
                    if (!(structs[i] is MsrRackUnit unit) || unit.IsBeingDestroyed) continue;
                    MsrUnitCapacity uCap = MsrHardwareSpecs.ComputeUnitCapacity(unit);
                    float deltaW = Math.Max(1f, uCap.PeakLoadWatts - uCap.IdleWatts);
                    float uLoad;
                    if (unit is MsrNetworkChassis)
                    {
                        uLoad = netChassisLoad;
                        UnitLoadByRefId[unit.ReferenceId] = netChassisLoad;
                        UnitLedFlagsByRefId[unit.ReferenceId] = netFlags;
                    }
                    else
                    {
                        uLoad = GetUnitLoad(unit.ReferenceId);
                    }

                    byte curF = GetUnitLedFlags(unit.ReferenceId);
                    byte prevF = PrevUnitLedFlagsByRefId.TryGetValue(unit.ReferenceId, out byte pf) ? pf : (byte)0;
                    if (curF != prevF) anyUnitLedChanged = true;

                    weightedLoad += uLoad * deltaW;
                    totalDeltaWatts += deltaW;
                }

                rack.Thermal.LoadFactor = totalDeltaWatts > 0.1f ? Mathf.Clamp01(weightedLoad / totalDeltaWatts) : 0f;
                bool curRackBusy = rack.Thermal.LoadFactor > 0.01f;
                if (anyUnitLedChanged || curRackBusy != prevRackBusy)
                    rack.MarkLedsDirty();
            }
        }

        // =====================================================================
        // COMPACT CULTURE-INVARIANT SERIALIZATION (world.xml & Multiplayer Join)
        // =====================================================================
        internal static MsrRack12U FindPrimaryPersistenceRack()
        {
            MsrRack12U best = null;
            foreach (MsrRack12U rack in MsrRack12U.ActiveRacks)
            {
                if (rack == null || rack.IsBeingDestroyed || rack.IsCursor || rack.ReferenceId <= 0L) continue;
                if (best == null || rack.ReferenceId < best.ReferenceId)
                    best = rack;
            }
            return best;
        }

        public static bool IsPrimaryPersistenceRack(MsrRack12U rack)
        {
            return rack != null && FindPrimaryPersistenceRack() == rack;
        }

        private static MsrRackControlMotherboard FindPrimaryFallbackMotherboard()
        {
            if (FindPrimaryPersistenceRack() != null) return null;
            MsrRackControlMotherboard best = null;
            foreach (MsrRackControlMotherboard mobo in MsrRackControlMotherboard.ActiveMotherboards)
            {
                if (mobo == null || mobo.IsBeingDestroyed || mobo.IsCursor || mobo.ReferenceId <= 0L) continue;
                if (best == null || mobo.ReferenceId < best.ReferenceId)
                    best = mobo;
            }
            return best;
        }

        internal static bool IsPrimaryFallbackSyncMotherboard(MsrRackControlMotherboard mobo)
        {
            return mobo != null && FindPrimaryFallbackMotherboard() == mobo;
        }

        public static string ExportSerializedState()
        {
            var sb = new StringBuilder(2048);
            AppendCoreSerializedLines(sb);
            return sb.ToString();
        }

        public static string ExportNetworkSyncState()
        {
            var inv = CultureInfo.InvariantCulture;
            var sb = new StringBuilder(4096);
            AppendCoreSerializedLines(sb);

            for (int i = 0; i < ActiveContracts.Count; i++)
            {
                MsrActiveContract c = ActiveContracts[i];
                sb.AppendLine(string.Format(inv, "CTEL|{0}|{1:R}|{2}|{3:R}|{4}|{5}",
                    c.ContractId, c.LastTransferRateGBps, Esc(c.TransferBottleneck),
                    c.LastMigrationRateGBps, Esc(c.MigrationBottleneck), Esc(c.HealthNote)));

                for (int v = 0; v < c.Vms.Count; v++)
                {
                    MsrVmInstance vm = c.Vms[v];
                    sb.AppendLine(string.Format(inv, "VTEL|{0}|{1}|{2}|{3}|{4:R}|{5:R}|{6:R}|{7:R}|{8}",
                        c.ContractId, v, Esc(vm.HostComputeName), Esc(vm.HostRackName),
                        vm.DemandCpuMhz, vm.LiveCpuMhz, vm.LiveCpuDuty, vm.ContentionPct, Esc(vm.StatusNote)));
                }
            }

            var utelIds = new HashSet<long>(UnitLoadByRefId.Keys);
            foreach (long k in UnitLedFlagsByRefId.Keys) utelIds.Add(k);
            foreach (long k in HostLiveCpuMhzByRefId.Keys) utelIds.Add(k);
            foreach (long k in HostAllocatedVcpuByRefId.Keys) utelIds.Add(k);
            foreach (long uid in utelIds)
            {
                float uLoad = UnitLoadByRefId.TryGetValue(uid, out float l) ? l : 0f;
                byte uFlags = UnitLedFlagsByRefId.TryGetValue(uid, out byte fl) ? fl : (byte)0;
                float uMhz = HostLiveCpuMhzByRefId.TryGetValue(uid, out float m) ? m : 0f;
                int uVcpu = HostAllocatedVcpuByRefId.TryGetValue(uid, out int vc) ? vc : 0;
                sb.AppendLine(string.Format(inv, "UTEL|{0}|{1:R}|{2}|{3:R}|{4}", uid, uLoad, (int)uFlags, uMhz, uVcpu));
            }

            for (int i = 0; i < ActiveRdVms.Count; i++)
            {
                MsrRdVmEntry e = ActiveRdVms[i];
                MsrVmInstance vm = e.Vm;
                sb.AppendLine(string.Format(inv,
                    "RDVM|{0}|{1}|{2}|{3}|{4:R}|{5}|{6}|{7}|{8}|{9}|{10}|{11}|{12}|{13}|{14}|{15}|{16:R}|{17:R}|{18:R}|{19:R}|{20:R}|{21}",
                    vm.VmId, Esc(vm.Name), vm.CpuCores, vm.RamGb, vm.GpuTflops, vm.GpuVramGb,
                    (int)vm.Status, vm.HostComputeRefId, Esc(vm.HostComputeName), Esc(vm.HostRackName),
                    e.HostRackRefId, e.ScopeId, Esc(e.GroupName), Esc(e.ProjectTitle), (int)e.NodeId,
                    e.IsTransferWorker ? 1 : 0, vm.LifecycleProgress, vm.LifecycleDurationSec,
                    vm.DemandCpuMhz, vm.LiveCpuMhz, vm.LiveCpuDuty, Esc(vm.StatusNote)));
            }

            MsrResearchEngine.AppendNetworkTelemetryLines(sb);
            return sb.ToString();
        }

        private static void AppendCoreSerializedLines(StringBuilder sb)
        {
            var inv = CultureInfo.InvariantCulture;
            sb.AppendLine($"V2|{AccountCredits}|{_nextOfferId}|{_nextContractId}|{_nextVmId}|{_nextOrderId}");

            for (int i = 0; i < Reputations.Length; i++)
                sb.AppendLine($"REP|{i}|{Reputations[i].Xp}|{Reputations[i].CompletedContracts}");

            for (int i = 0; i < AvailableOffers.Count; i++)
            {
                MsrContractOffer o = AvailableOffers[i];
                sb.AppendLine(string.Format(inv,
                    "OFF|{0}|{1}|{2}|{3}|{4}|{5}|{6}|{7}|{8}|{9}|{10:R}|{11:R}|{12:R}|{13}|{14}|{15:R}|{16}|{17:R}|{18:R}|{19:R}|{20}|{21}|{22}|{23}|{24:R}|{25:R}|{26:R}|{27:R}|{28:R}|{29}|{30}",
                    o.OfferId, Esc(o.ClientName), Esc(o.Title), Esc(o.VmPrefix), (int)o.Path, (int)o.Mode, o.Tier,
                    o.MinVms, o.StartVms, o.MaxVms,
                    o.MinExtraStorageTb, o.StartExtraStorageTb, o.MaxExtraStorageTb,
                    o.VmCpuCores, o.VmRamGb, o.VmGpuTflops, o.VmGpuVramGb,
                    o.VmStorageTb, o.VmStorageIoGbps, o.VmWanGbps,
                    o.MinWanTier, o.RequiresPinFirewall ? 1 : 0, o.RequiresBlackBoxL2 ? 1 : 0, o.StrictZeroThrottle ? 1 : 0,
                    o.InitialDownloadGb, o.ExpansionVmDownloadGb, o.UploadResultGb,
                    o.BatchComputeWorkUnits, o.BatchDeadlineSeconds,
                    o.PayoutPerCycle, o.ReputationReward));
            }

            for (int i = 0; i < ActiveContracts.Count; i++)
            {
                MsrActiveContract c = ActiveContracts[i];
                sb.AppendLine(string.Format(inv,
                    "CON|{0}|{1}|{2}|{3}|{4}|{5}|{6}|{7}|{8}|{9}|{10}|{11}|{12:R}|{13:R}|{14:R}|{15}|{16}|{17:R}|{18}|{19:R}|{20:R}|{21:R}|{22}|{23}|{24}|{25}|{26:R}|{27:R}|{28}|{29:R}|{30:R}|{31:R}|{32:R}|{33:R}|{34:R}|{35:R}|{36:R}|{37}|{38:R}|{39:R}|{40}|{41}|{42}|{43}|{44}|{45}|{46:R}",
                    c.ContractId, Esc(c.ClientName), Esc(c.Title), Esc(c.VmPrefix), (int)c.Path, (int)c.Mode, c.Tier,
                    Esc(c.GroupName), c.AnchorRackRefId, c.AutoApproveScaling ? 1 : 0,
                    c.MinVms, c.MaxVms, c.MinExtraStorageTb, c.MaxExtraStorageTb, c.CurrentExtraStorageTb,
                    c.VmCpuCores, c.VmRamGb, c.VmGpuTflops, c.VmGpuVramGb,
                    c.VmStorageTb, c.VmStorageIoGbps, c.VmWanGbps,
                    c.MinWanTier, c.RequiresPinFirewall ? 1 : 0, c.RequiresBlackBoxL2 ? 1 : 0, c.StrictZeroThrottle ? 1 : 0,
                    c.ExpansionVmDownloadGb, c.UploadResultGb,
                    (int)c.Phase, c.AgeSeconds, c.CycleTimerSeconds, c.SlaHealth,
                    c.TransferTotalGb, c.TransferDoneGb,
                    c.BatchTotalUnits, c.BatchProgressUnits, c.BatchDeadlineRemainingSec,
                    Esc(c.MigratingToGroup), c.MigrationTotalGb, c.MigrationDoneGb,
                    c.BasePayoutPerCycle, c.CurrentPayoutPerCycle, c.ReputationReward,
                    c.TotalEarnedCredits, c.CyclesPaid, c.NextVmSequence, c.NextScalingTimerSec));

                for (int v = 0; v < c.Vms.Count; v++)
                {
                    MsrVmInstance vm = c.Vms[v];
                    sb.AppendLine(string.Format(inv,
                        "VM|{0}|{1}|{2}|{3}|{4:R}|{5}|{6:R}|{7:R}|{8:R}|{9}|{10}|{11:R}|{12:R}|{13:R}|{14:R}",
                        vm.VmId, Esc(vm.Name), vm.CpuCores, vm.RamGb, vm.GpuTflops, vm.GpuVramGb,
                        vm.StorageTb, vm.StorageIoGbps, vm.WanGbps, (int)vm.Status,
                        vm.HostComputeRefId, vm.DownloadTotalGb, vm.DownloadDoneGb,
                        vm.LifecycleProgress, vm.LifecycleDurationSec));
                }

                if (c.PendingOrder != null)
                {
                    MsrChangeOrder ord = c.PendingOrder;
                    sb.AppendLine(string.Format(inv,
                        "ORD|{0}|{1}|{2:R}|{3}|{4:R}|{5:R}|{6}",
                        ord.OrderId, ord.DeltaVms, ord.DeltaExtraStorageTb, ord.DeltaPayoutPerCycle,
                        ord.ExpiresInSeconds, ord.TotalWindowSeconds, Esc(ord.Reason)));
                }
            }

            for (int i = 0; i < RecentHistory.Count; i++)
            {
                MsrCompletedLogEntry h = RecentHistory[i];
                sb.AppendLine(string.Format(inv,
                    "HIS|{0}|{1}|{2}|{3}|{4}|{5}|{6}|{7}",
                    h.ContractId, Esc(h.Title), Esc(h.ClientName), (int)h.Path,
                    h.Succeeded ? 1 : 0, h.TotalEarnedCredits, h.RepDelta, Esc(h.OutcomeNote)));
            }

            foreach (var kv in GroupOvercommitCap)
                sb.AppendLine($"GOVC|{Esc(kv.Key)}|{kv.Value}");

            MsrResearchEngine.AppendSerializedLines(sb);
        }

        public static void ImportSerializedState(string payload)
        {
            if (string.IsNullOrWhiteSpace(payload)) return;
            try
            {
                ResetAll();
                string[] lines = payload.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                ImportCoreSerializedLines(lines, allowTelemetry: false);

                UpgradeLegacyVmNames();
                MsrResearchEngine.RefreshAllElectronicsPrinters();
                EnsureOffersPopulated();
                _stateRevision++;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[ModularServerRack] Failed to import simulation state (starting clean): {ex.Message}");
                ResetAll();
                EnsureOffersPopulated();
            }
        }

        public static void ImportNetworkSyncState(string payload)
        {
            if (GameManager.RunSimulation || string.IsNullOrWhiteSpace(payload)) return;
            try
            {
                int prevUnlockedMask = MsrResearchEngine.GetUnlockedBitmask();
                string prevBanner = MsrResearchEngine.LastUnlockBanner;
                float prevBannerExp = MsrResearchEngine.LastUnlockBannerExpireTime;

                var swapLed = PrevUnitLedFlagsByRefId;
                PrevUnitLedFlagsByRefId = UnitLedFlagsByRefId;
                UnitLedFlagsByRefId = swapLed;

                ResetStateInternal(preservePrevLedsAndBeacon: true);
                MsrResearchEngine.ResetForNetworkSync();

                string[] lines = payload.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                ImportCoreSerializedLines(lines, allowTelemetry: true);

                for (int ci = 0; ci < ActiveContracts.Count; ci++)
                {
                    var vms = ActiveContracts[ci].Vms;
                    for (int vi = 0; vi < vms.Count; vi++)
                    {
                        MsrVmInstance vm = vms[vi];
                        if (vm.HostComputeRefId == 0L) continue;
                        if (!VmsByHostRefId.TryGetValue(vm.HostComputeRefId, out var hList))
                        {
                            hList = new List<MsrVmInstance>();
                            VmsByHostRefId[vm.HostComputeRefId] = hList;
                        }
                        hList.Add(vm);
                    }
                }

                UpgradeLegacyVmNames();
                int newUnlockedMask = MsrResearchEngine.GetUnlockedBitmask();
                if (newUnlockedMask != prevUnlockedMask)
                {
                    MsrResearchEngine.RefreshAllElectronicsPrinters();
                    MsrResearchEngine.ApplyClientUnlockDiff(prevUnlockedMask, newUnlockedMask);
                }
                else if (!string.IsNullOrEmpty(prevBanner) && Time.unscaledTime < prevBannerExp)
                {
                    MsrResearchEngine.RestoreBannerIfActive(prevBanner, prevBannerExp);
                }

                foreach (MsrRack12U rack in MsrRack12U.ActiveRacks)
                {
                    if (rack == null || rack.IsBeingDestroyed || rack.IsCursor) continue;
                    var structs = rack.RailBoard?.Structures;
                    if (structs == null) continue;
                    for (int i = 0; i < structs.Count; i++)
                    {
                        if (!(structs[i] is MsrRackUnit u) || u.IsBeingDestroyed) continue;
                        byte curF = GetUnitLedFlags(u.ReferenceId);
                        byte prevF = PrevUnitLedFlagsByRefId.TryGetValue(u.ReferenceId, out byte pf) ? pf : (byte)0;
                        if (curF != prevF)
                        {
                            rack.MarkLedsDirty();
                            break;
                        }
                    }
                }

                _stateRevision++;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[ModularServerRack] Failed to import network sync state: {ex.Message}");
            }
        }

        private static void ImportCoreSerializedLines(string[] lines, bool allowTelemetry)
        {
            bool legacyV1Payouts = false;
            MsrActiveContract curContract = null;
            Dictionary<int, MsrActiveContract> contractById = allowTelemetry
                ? new Dictionary<int, MsrActiveContract>()
                : null;

            for (int i = 0; i < lines.Length; i++)
            {
                string[] p = lines[i].Split('|');
                if (p.Length < 2) continue;

                switch (p[0])
                {
                    case "V1":
                        legacyV1Payouts = true;
                        goto case "V2";

                    case "V2":
                        if (p.Length >= 6)
                        {
                            AccountCredits = ParseLong(p[1]);
                            _nextOfferId = Math.Max(100, ParseInt(p[2], 100));
                            _nextContractId = Math.Max(1, ParseInt(p[3], 1));
                            _nextVmId = Math.Max(1, ParseInt(p[4], 1));
                            _nextOrderId = Math.Max(1, ParseInt(p[5], 1));
                        }
                        break;

                    case "REP":
                        if (p.Length >= 4)
                        {
                            int idx = ParseInt(p[1], -1);
                            if (idx >= 0 && idx < Reputations.Length)
                            {
                                Reputations[idx].Xp = Math.Max(0, ParseInt(p[2]));
                                Reputations[idx].CompletedContracts = Math.Max(0, ParseInt(p[3]));
                            }
                        }
                        break;

                    case "OFF":
                        if (p.Length >= 32)
                        {
                            AvailableOffers.Add(new MsrContractOffer
                            {
                                OfferId = ParseInt(p[1]),
                                ClientName = Unesc(p[2]),
                                Title = Unesc(p[3]),
                                VmPrefix = Unesc(p[4]),
                                Path = (MsrHostingPathKind)Mathf.Clamp(ParseInt(p[5]), 0, 7),
                                Mode = (MsrWorkloadMode)Mathf.Clamp(ParseInt(p[6]), 0, 1),
                                Tier = Mathf.Clamp(ParseInt(p[7], 1), 1, 4),
                                MinVms = Math.Max(1, ParseInt(p[8], 1)),
                                StartVms = Math.Max(1, ParseInt(p[9], 1)),
                                MaxVms = Math.Max(1, ParseInt(p[10], 1)),
                                MinExtraStorageTb = ParseFloat(p[11]),
                                StartExtraStorageTb = ParseFloat(p[12]),
                                MaxExtraStorageTb = ParseFloat(p[13]),
                                VmCpuCores = ParseInt(p[14], 4),
                                VmRamGb = ParseInt(p[15], 8),
                                VmGpuTflops = ParseFloat(p[16]),
                                VmGpuVramGb = ParseInt(p[17]),
                                VmStorageTb = ParseFloat(p[18], 1f),
                                VmStorageIoGbps = ParseFloat(p[19], 0.5f),
                                VmWanGbps = ParseFloat(p[20]),
                                MinWanTier = ParseInt(p[21]),
                                RequiresPinFirewall = ParseInt(p[22]) != 0,
                                RequiresBlackBoxL2 = ParseInt(p[23]) != 0,
                                StrictZeroThrottle = ParseInt(p[24]) != 0,
                                InitialDownloadGb = ParseFloat(p[25], 4f),
                                ExpansionVmDownloadGb = ParseFloat(p[26], 1.5f),
                                UploadResultGb = ParseFloat(p[27]),
                                BatchComputeWorkUnits = ParseFloat(p[28]),
                                BatchDeadlineSeconds = ParseFloat(p[29]),
                                PayoutPerCycle = ParseInt(p[30], 250),
                                ReputationReward = ParseInt(p[31], 25)
                            });
                        }
                        break;

                    case "CON":
                        if (p.Length >= 48)
                        {
                            curContract = new MsrActiveContract
                            {
                                ContractId = ParseInt(p[1]),
                                ClientName = Unesc(p[2]),
                                Title = Unesc(p[3]),
                                VmPrefix = Unesc(p[4]),
                                Path = (MsrHostingPathKind)Mathf.Clamp(ParseInt(p[5]), 0, 7),
                                Mode = (MsrWorkloadMode)Mathf.Clamp(ParseInt(p[6]), 0, 1),
                                Tier = Mathf.Clamp(ParseInt(p[7], 1), 1, 4),
                                GroupName = Unesc(p[8]),
                                AnchorRackRefId = ParseLong(p[9]),
                                AutoApproveScaling = ParseInt(p[10]) != 0,
                                MinVms = Math.Max(1, ParseInt(p[11], 1)),
                                MaxVms = Math.Max(1, ParseInt(p[12], 1)),
                                MinExtraStorageTb = ParseFloat(p[13]),
                                MaxExtraStorageTb = ParseFloat(p[14]),
                                CurrentExtraStorageTb = ParseFloat(p[15]),
                                VmCpuCores = ParseInt(p[16], 4),
                                VmRamGb = ParseInt(p[17], 8),
                                VmGpuTflops = ParseFloat(p[18]),
                                VmGpuVramGb = ParseInt(p[19]),
                                VmStorageTb = ParseFloat(p[20], 1f),
                                VmStorageIoGbps = ParseFloat(p[21], 0.5f),
                                VmWanGbps = ParseFloat(p[22]),
                                MinWanTier = ParseInt(p[23]),
                                RequiresPinFirewall = ParseInt(p[24]) != 0,
                                RequiresBlackBoxL2 = ParseInt(p[25]) != 0,
                                StrictZeroThrottle = ParseInt(p[26]) != 0,
                                ExpansionVmDownloadGb = ParseFloat(p[27], 1.5f),
                                UploadResultGb = ParseFloat(p[28]),
                                Phase = (MsrContractPhase)Mathf.Clamp(ParseInt(p[29]), 0, 6),
                                AgeSeconds = ParseFloat(p[30]),
                                CycleTimerSeconds = ParseFloat(p[31]),
                                SlaHealth = Mathf.Clamp(ParseFloat(p[32], 100f), 0f, 100f),
                                TransferTotalGb = ParseFloat(p[33]),
                                TransferDoneGb = ParseFloat(p[34]),
                                BatchTotalUnits = ParseFloat(p[35]),
                                BatchProgressUnits = ParseFloat(p[36]),
                                BatchDeadlineRemainingSec = ParseFloat(p[37]),
                                MigratingToGroup = Unesc(p[38]),
                                MigrationTotalGb = ParseFloat(p[39]),
                                MigrationDoneGb = ParseFloat(p[40]),
                                BasePayoutPerCycle = ParseInt(p[41], 250),
                                CurrentPayoutPerCycle = ParseInt(p[42], 250),
                                ReputationReward = ParseInt(p[43], 25),
                                TotalEarnedCredits = ParseLong(p[44]),
                                CyclesPaid = ParseInt(p[45]),
                                NextVmSequence = Math.Max(1, ParseInt(p[46], 1)),
                                NextScalingTimerSec = ParseFloat(p[47], 90f)
                            };
                            ActiveContracts.Add(curContract);
                            if (contractById != null)
                                contractById[curContract.ContractId] = curContract;
                        }
                        break;

                    case "VM":
                        if (curContract != null && p.Length >= 14)
                        {
                            curContract.Vms.Add(new MsrVmInstance
                            {
                                VmId = ParseInt(p[1]),
                                Name = Unesc(p[2]),
                                CpuCores = ParseInt(p[3], 4),
                                RamGb = ParseInt(p[4], 8),
                                GpuTflops = ParseFloat(p[5]),
                                GpuVramGb = ParseInt(p[6]),
                                StorageTb = ParseFloat(p[7], 1f),
                                StorageIoGbps = ParseFloat(p[8], 0.5f),
                                WanGbps = ParseFloat(p[9]),
                                Status = (MsrVmStatus)Mathf.Clamp(ParseInt(p[10]), 0, 6),
                                HostComputeRefId = ParseLong(p[11]),
                                DownloadTotalGb = ParseFloat(p[12]),
                                DownloadDoneGb = ParseFloat(p[13]),
                                LifecycleProgress = p.Length >= 15 ? ParseFloat(p[14]) : 0f,
                                LifecycleDurationSec = p.Length >= 16 ? ParseFloat(p[15], 3.5f) : 3.5f
                            });
                        }
                        break;

                    case "ORD":
                        if (curContract != null && p.Length >= 8)
                        {
                            curContract.PendingOrder = new MsrChangeOrder
                            {
                                OrderId = ParseInt(p[1]),
                                DeltaVms = ParseInt(p[2]),
                                DeltaExtraStorageTb = ParseFloat(p[3]),
                                DeltaPayoutPerCycle = ParseInt(p[4]),
                                ExpiresInSeconds = ParseFloat(p[5], 120f),
                                TotalWindowSeconds = ParseFloat(p[6], 240f),
                                Reason = Unesc(p[7])
                            };
                        }
                        break;

                    case "HIS":
                        if (p.Length >= 9)
                        {
                            RecentHistory.Add(new MsrCompletedLogEntry
                            {
                                ContractId = ParseInt(p[1]),
                                Title = Unesc(p[2]),
                                ClientName = Unesc(p[3]),
                                Path = (MsrHostingPathKind)Mathf.Clamp(ParseInt(p[4]), 0, 7),
                                Succeeded = ParseInt(p[5]) != 0,
                                TotalEarnedCredits = ParseLong(p[6]),
                                RepDelta = ParseInt(p[7]),
                                OutcomeNote = Unesc(p[8])
                            });
                        }
                        break;

                    case "GOVC":
                        if (p.Length >= 3 && TryParseScopedGroupKey(Unesc(p[1]), out long govcScope, out string govcGrp))
                            SetGroupOvercommitRatio(govcScope, govcGrp, ParseInt(p[2], DefaultOvercommitRatio));
                        break;

                    case "RACT":
                    case "RNOD":
                    case "RGRP":
                        MsrResearchEngine.ImportSerializedLine(p);
                        break;

                    case "CTEL":
                        if (allowTelemetry && p.Length >= 7 && contractById != null &&
                            contractById.TryGetValue(ParseInt(p[1]), out MsrActiveContract cTel))
                        {
                            cTel.LastTransferRateGBps = ParseFloat(p[2]);
                            cTel.TransferBottleneck = Unesc(p[3]);
                            cTel.LastMigrationRateGBps = ParseFloat(p[4]);
                            cTel.MigrationBottleneck = Unesc(p[5]);
                            cTel.HealthNote = Unesc(p[6]);
                        }
                        break;

                    case "VTEL":
                        if (allowTelemetry && p.Length >= 10 && contractById != null &&
                            contractById.TryGetValue(ParseInt(p[1]), out MsrActiveContract vc))
                        {
                            int vmIdx = ParseInt(p[2], -1);
                            if (vmIdx >= 0 && vmIdx < vc.Vms.Count)
                            {
                                MsrVmInstance vm = vc.Vms[vmIdx];
                                vm.HostComputeName = Unesc(p[3]);
                                vm.HostRackName = Unesc(p[4]);
                                vm.DemandCpuMhz = ParseFloat(p[5]);
                                vm.LiveCpuMhz = ParseFloat(p[6]);
                                vm.LiveCpuDuty = ParseFloat(p[7]);
                                vm.ContentionPct = ParseFloat(p[8]);
                                vm.StatusNote = Unesc(p[9]);
                            }
                        }
                        break;

                    case "UTEL":
                        if (allowTelemetry && p.Length >= 6)
                        {
                            long uid = ParseLong(p[1]);
                            if (uid != 0L)
                            {
                                UnitLoadByRefId[uid] = ParseFloat(p[2]);
                                UnitLedFlagsByRefId[uid] = (byte)Mathf.Clamp(ParseInt(p[3]), 0, 255);
                                HostLiveCpuMhzByRefId[uid] = ParseFloat(p[4]);
                                HostAllocatedVcpuByRefId[uid] = ParseInt(p[5]);
                            }
                        }
                        break;

                    case "RDVM":
                        if (allowTelemetry && p.Length >= 23)
                        {
                            var rdVm = new MsrVmInstance
                            {
                                VmId = ParseInt(p[1]),
                                Name = Unesc(p[2]),
                                CpuCores = ParseInt(p[3]),
                                RamGb = ParseInt(p[4]),
                                GpuTflops = ParseFloat(p[5]),
                                GpuVramGb = ParseInt(p[6]),
                                Status = (MsrVmStatus)Mathf.Clamp(ParseInt(p[7]), 0, 6),
                                HostComputeRefId = ParseLong(p[8]),
                                HostComputeName = Unesc(p[9]),
                                HostRackName = Unesc(p[10]),
                                LifecycleProgress = ParseFloat(p[17]),
                                LifecycleDurationSec = ParseFloat(p[18], 3.0f),
                                DemandCpuMhz = ParseFloat(p[19]),
                                LiveCpuMhz = ParseFloat(p[20]),
                                LiveCpuDuty = ParseFloat(p[21]),
                                StatusNote = Unesc(p[22])
                            };
                            var rdEntry = new MsrRdVmEntry
                            {
                                Vm = rdVm,
                                HostRackRefId = ParseLong(p[11]),
                                ScopeId = ParseLong(p[12]),
                                GroupName = Unesc(p[13]),
                                ProjectTitle = Unesc(p[14]),
                                NodeId = (MsrResearchNodeId)Mathf.Clamp(ParseInt(p[15]), -1, MsrResearchEngine.Nodes.Length - 1),
                                IsTransferWorker = ParseInt(p[16]) != 0
                            };
                            RegisterRdVm(rdEntry);
                        }
                        break;

                    case "RWLD":
                    case "RNTEL":
                    case "RGTEL":
                        if (allowTelemetry)
                            MsrResearchEngine.ImportNetworkTelemetryLine(p);
                        break;
                }
            }

            // One-time seamless migration for legacy V1 saves (SLA switched from Cr/min -> Cr/hr at 90x lower, Batch / 15)
            if (legacyV1Payouts && !allowTelemetry)
            {
                for (int i = 0; i < AvailableOffers.Count; i++)
                {
                    MsrContractOffer o = AvailableOffers[i];
                    o.PayoutPerCycle = o.Mode == MsrWorkloadMode.SlaContinuous
                        ? Math.Max(10, Mathf.RoundToInt(o.PayoutPerCycle * (2f / 3f)))
                        : Math.Max(5, Mathf.RoundToInt(o.PayoutPerCycle / 15f));
                }
                for (int i = 0; i < ActiveContracts.Count; i++)
                {
                    MsrActiveContract c = ActiveContracts[i];
                    if (c.Mode == MsrWorkloadMode.SlaContinuous)
                    {
                        c.BasePayoutPerCycle = Math.Max(10, Mathf.RoundToInt(c.BasePayoutPerCycle * (2f / 3f)));
                        c.CurrentPayoutPerCycle = Math.Max(10, Mathf.RoundToInt(c.CurrentPayoutPerCycle * (2f / 3f)));
                        if (c.PendingOrder != null)
                            c.PendingOrder.DeltaPayoutPerCycle = Mathf.RoundToInt(c.PendingOrder.DeltaPayoutPerCycle * (2f / 3f));
                    }
                    else
                    {
                        c.BasePayoutPerCycle = Math.Max(5, Mathf.RoundToInt(c.BasePayoutPerCycle / 15f));
                        c.CurrentPayoutPerCycle = Math.Max(5, Mathf.RoundToInt(c.CurrentPayoutPerCycle / 15f));
                    }
                }
            }
        }

        internal static string Esc(string s)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            return s.Replace("%", "%25").Replace("|", "%7C").Replace("\r", "").Replace("\n", " ");
        }

        internal static string Unesc(string s)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            return s.Replace("%7C", "|").Replace("%25", "%");
        }

        private static int ParseInt(string s, int def = 0) =>
            int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : def;

        private static long ParseLong(string s, long def = 0L) =>
            long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out long v) ? v : def;

        private static float ParseFloat(string s, float def = 0f) =>
            float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float v) ? v : def;
    }

    /// <summary>
    /// Drives MsrHypervisorEngine on Unity's main thread every frame via Stationeers' GameManager / ImGuiWindowManager tick.
    /// Runs even when the Datacenter Console is closed so Contracts, VMs, Downloads, Migrations, and Heat run live 24/7!
    /// </summary>
    [HarmonyPatch(typeof(GameManager), "Update")]
    internal static class HypervisorGameUpdatePatch
    {
        [HarmonyPostfix]
        private static void Postfix()
        {
            MsrHypervisorEngine.UpdateFrame(Time.deltaTime);
            MsrRackAudioSystem.UpdateFrame(Time.deltaTime);
        }
    }

    [HarmonyPatch(typeof(XmlSaveLoad), nameof(XmlSaveLoad.LoadWorld))]
    internal static class WorldSimLoadWorldPatch
    {
        [HarmonyPrefix]
        private static void Prefix()
        {
            MsrHypervisorEngine.BeginWorldLoad();
        }
    }

    [HarmonyPatch(typeof(XmlSaveLoad), nameof(XmlSaveLoad.GetWorldData))]
    internal static class WorldSimGetWorldDataPatch
    {
        [HarmonyPostfix]
        private static void Postfix(XmlSaveLoad.WorldData __result)
        {
            if (__result?.OrderedThings == null) return;
            __result.OrderedThings.Insert(0, new MsrWorldSimSaveData
            {
                ReferenceId = 0L,
                PrefabName = MsrWorldSimSaveData.MarkerPrefabName,
                WorldPosition = Vector3.zero,
                WorldRotation = Quaternion.identity,
                SimulationStatePayload = MsrHypervisorEngine.ExportSerializedState()
            });
        }
    }

    [HarmonyPatch]
    internal static class WorldSimThingLoadPatch
    {
        /// <summary>
        /// Explicitly picks the non-generic <c>Thing XmlSaveLoad.Load(ThingSaveData, bool)</c> overload
        /// called by <c>XmlSaveLoad.LoadWorld</c> so Harmony does not throw AmbiguousMatchException against
        /// the generic <c>T XmlSaveLoad.Load&lt;T&gt;(ThingSaveData, bool)</c> overload.
        /// </summary>
        [HarmonyTargetMethod]
        private static MethodBase TargetMethod()
        {
            MethodInfo[] methods = typeof(XmlSaveLoad).GetMethods(
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            for (int i = 0; i < methods.Length; i++)
            {
                MethodInfo m = methods[i];
                if (m.Name != nameof(XmlSaveLoad.Load) || m.IsGenericMethod || m.IsGenericMethodDefinition)
                    continue;
                ParameterInfo[] ps = m.GetParameters();
                if (ps.Length == 2 &&
                    ps[0].ParameterType == typeof(ThingSaveData) &&
                    ps[1].ParameterType == typeof(bool) &&
                    m.ReturnType == typeof(Thing))
                {
                    return m;
                }
            }
            throw new MissingMethodException(typeof(XmlSaveLoad).FullName, "Thing Load(ThingSaveData, bool)");
        }

        [HarmonyPrefix]
        private static bool Prefix(ThingSaveData thingData, ref Thing __result)
        {
            if (thingData is MsrWorldSimSaveData ws)
            {
                if (!string.IsNullOrEmpty(ws.SimulationStatePayload))
                {
                    MsrHypervisorEngine.ImportSerializedState(ws.SimulationStatePayload);
                    MsrHypervisorEngine.MarkWorldSimImported();
                }
                __result = null;
                return false;
            }
            if (thingData != null && string.Equals(thingData.PrefabName, MsrWorldSimSaveData.MarkerPrefabName, StringComparison.Ordinal))
            {
                __result = null;
                return false;
            }
            return true;
        }
    }
}
