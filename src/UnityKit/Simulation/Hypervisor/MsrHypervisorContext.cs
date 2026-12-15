using System;
using System.Collections.Generic;
using System.Globalization;
using Assets.Scripts.Networks;
using ModularServerRack.UI;
using UnityEngine;

namespace ModularServerRack.Simulation
{
    /// <summary>
    /// Shared runtime state, group policy maps, R&amp;D worker registries, ID counters,
    /// and Data Cable Network scoping helpers for the live Hypervisor subsystem.
    /// </summary>
    internal static class MsrHypervisorContext
    {
        public const float TickIntervalSeconds = 0.5f;
        public const float NetworkSyncIntervalSeconds = 1.0f;
        public const float FallbackDayLengthSeconds = 1200f;
        public const int MaxHistoryEntries = 14;

        public static readonly System.Random Rng = new System.Random();

        public static long AccountCredits;
        public static readonly MsrPathReputation[] Reputations = CreateDefaultReputations();
        public static readonly List<MsrContractOffer> AvailableOffers = new List<MsrContractOffer>();
        public static readonly List<MsrActiveContract> ActiveContracts = new List<MsrActiveContract>();
        public static readonly List<MsrCompletedLogEntry> RecentHistory = new List<MsrCompletedLogEntry>();

        // Per-Group vCPU:pCPU Overcommit policy (1, 2, 4, or 6; default 2:1 Conservative in V3+)
        public static readonly Dictionary<string, int> GroupOvercommitCap = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        // Per-Group VM Placement Policy (Balanced = spread load across hosts; Consolidated = pack fewest hosts)
        public static readonly Dictionary<string, MsrPlacementPolicy> GroupPlacementPolicy = new Dictionary<string, MsrPlacementPolicy>(StringComparer.OrdinalIgnoreCase);

        // Per-Group SAN Thin Provisioning policy (1.0f Thick, 1.5f, 2.0f, or 3.0f Thin; default 1.0f)
        public static readonly Dictionary<string, float> GroupSanThinRatio = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);

        // Runtime SAN FULL hysteresis tracker keyed by MakeScopedGroupKey(scopeId, groupName)
        public static readonly HashSet<string> GroupSanFullActive = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // Live per-unit & per-host telemetry for Console inspection & Rack LoadFactor / IC10 calculation
        public static readonly Dictionary<long, float> UnitLoadByRefId = new Dictionary<long, float>();
        public static readonly Dictionary<long, float> HostLiveCpuMhzByRefId = new Dictionary<long, float>();
        public static readonly Dictionary<long, int> HostAllocatedVcpuByRefId = new Dictionary<long, int>();
        public static readonly Dictionary<long, List<MsrVmInstance>> VmsByHostRefId = new Dictionary<long, List<MsrVmInstance>>();
        public static readonly Dictionary<long, float> RackWorstSlaByRefId = new Dictionary<long, float>();
        public static readonly HashSet<long> RackHasSlaIssueByRefId = new HashSet<long>();
        public static double SimClockSeconds;
        public static float MarketRateMultiplier = 1.0f;

        // Live ephemeral R&D Worker VMs spawned across participating Compute Servers during active Research
        public static readonly Dictionary<long, MsrHypervisorEngine.MsrRdVmEntry> RdWorkerByHostRefId = new Dictionary<long, MsrHypervisorEngine.MsrRdVmEntry>();
        public static readonly List<MsrHypervisorEngine.MsrRdVmEntry> RdDrainingEntries = new List<MsrHypervisorEngine.MsrRdVmEntry>();
        public static readonly List<MsrHypervisorEngine.MsrRdVmEntry> ActiveRdVms = new List<MsrHypervisorEngine.MsrRdVmEntry>();
        public static readonly Dictionary<string, List<MsrHypervisorEngine.MsrRdVmEntry>> RdVmsByGroup = new Dictionary<string, List<MsrHypervisorEngine.MsrRdVmEntry>>(StringComparer.OrdinalIgnoreCase);

        // Live per-server status LED flags (updated every 0.5 s sim tick, zero allocations)
        public static Dictionary<long, byte> UnitLedFlagsByRefId = new Dictionary<long, byte>();
        public static Dictionary<long, byte> PrevUnitLedFlagsByRefId = new Dictionary<long, byte>();

        public static int NextOfferId = 100;
        public static int NextContractId = 1;
        public static int NextVmId = 1;
        public static int NextOrderId = 1;
        public static int LastOfferRefreshSeed;
        public static readonly HashSet<int> ProcessedPayoutTxIds = new HashSet<int>();
        public static float TickAccumulator;
        public static float OfferRefreshTimer;
        public static float NetworkSyncAccumulator;
        public static bool NetworkSyncImmediateRequested;
        public static bool WasRunning;
        public static int StateRevision;
        public static bool HasImportedWorldSimThisLoad;

        // Armed when loading a V1/V2 world save so pre-existing rack-mounted groups without an explicit GOVC line keep 4:1
        public static bool PendingLegacyV2GroupOvercommitMigration;

        private static float _lastObservedOrbitalTod = -1f;
        private static float _orbitalTodStallSeconds;

        private static MsrPathReputation[] CreateDefaultReputations()
        {
            var arr = new MsrPathReputation[8];
            for (int i = 0; i < 8; i++)
                arr[i] = new MsrPathReputation { Path = (MsrHostingPathKind)i, Xp = 0, CompletedContracts = 0 };
            return arr;
        }

        public static void BeginWorldLoad()
        {
            HasImportedWorldSimThisLoad = false;
            MsrRackAudioSystem.OnWorldReset();
        }

        public static void MarkWorldSimImported() => HasImportedWorldSimThisLoad = true;

        public static void RequestImmediateNetworkSync() => NetworkSyncImmediateRequested = true;

        public static void SwapUnitLedBuffers()
        {
            var swapLed = PrevUnitLedFlagsByRefId;
            PrevUnitLedFlagsByRefId = UnitLedFlagsByRefId;
            UnitLedFlagsByRefId = swapLed;
        }

        public static void BeginSimTick(float dt)
        {
            SimClockSeconds += dt;
            UpdateOrbitalClockStall(dt);
            SwapUnitLedBuffers();
            UnitLedFlagsByRefId.Clear();
            UnitLoadByRefId.Clear();
            HostLiveCpuMhzByRefId.Clear();
            HostAllocatedVcpuByRefId.Clear();
            VmsByHostRefId.Clear();
            RackWorstSlaByRefId.Clear();
            RackHasSlaIssueByRefId.Clear();
            ActiveRdVms.Clear();
            RdVmsByGroup.Clear();
            foreach (var kv in RdWorkerByHostRefId)
                kv.Value.DesiredThisTick = false;
            MsrResearchEngine.BeginTickTelemetry();
        }

        private static void UpdateOrbitalClockStall(float dt)
        {
            if (OrbitalSimulation.IsValid &&
                OrbitalSimulation.GetTimeScale() > 1e-7 &&
                OrbitalSimulation.GetDayLengthSeconds() > 0)
            {
                float rawTod = OrbitalSimulation.TimeOfDay;
                if (!float.IsNaN(rawTod) && !float.IsInfinity(rawTod))
                {
                    if (_lastObservedOrbitalTod >= 0f && Mathf.Abs(rawTod - _lastObservedOrbitalTod) < 1e-6f)
                        _orbitalTodStallSeconds = Mathf.Min(60f, _orbitalTodStallSeconds + Mathf.Max(0f, dt));
                    else
                        _orbitalTodStallSeconds = 0f;

                    _lastObservedOrbitalTod = rawTod;
                    return;
                }
            }

            _orbitalTodStallSeconds = 60f;
        }

        public static float GetNormalizedTimeOfDay01()
        {
            if (OrbitalSimulation.IsValid &&
                OrbitalSimulation.GetTimeScale() > 1e-7 &&
                OrbitalSimulation.GetDayLengthSeconds() > 0 &&
                _orbitalTodStallSeconds < 10f)
            {
                float tod = OrbitalSimulation.TimeOfDay;
                if (!float.IsNaN(tod) && !float.IsInfinity(tod))
                {
                    tod %= 1f;
                    if (tod < 0f) tod += 1f;
                    return tod;
                }
            }

            double fb = (SimClockSeconds / FallbackDayLengthSeconds) % 1.0;
            if (fb < 0.0) fb += 1.0;
            return (float)fb;
        }

        public static void ResetAll()
        {
            ResetStateInternal(preservePrevLedsAndBeacon: false);
            MsrResearchEngine.ResetAll();
            StateRevision++;
        }

        public static void ResetStateInternal(bool preservePrevLedsAndBeacon)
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
            GroupPlacementPolicy.Clear();
            GroupSanThinRatio.Clear();
            GroupSanFullActive.Clear();
            PendingLegacyV2GroupOvercommitMigration = false;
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
            RackWorstSlaByRefId.Clear();
            RackHasSlaIssueByRefId.Clear();
            RdWorkerByHostRefId.Clear();
            RdDrainingEntries.Clear();
            ActiveRdVms.Clear();
            RdVmsByGroup.Clear();
            SimClockSeconds = 0.0;
            MarketRateMultiplier = 1.0f;
            NextOfferId = 100;
            NextContractId = 1;
            NextVmId = 1;
            NextOrderId = 1;
            LastOfferRefreshSeed = 0;
            ProcessedPayoutTxIds.Clear();
            TickAccumulator = 0f;
            OfferRefreshTimer = 0f;
            NetworkSyncAccumulator = 0f;
            NetworkSyncImmediateRequested = false;
            _lastObservedOrbitalTod = -1f;
            _orbitalTodStallSeconds = 0f;
        }

        public static HashSet<string> BuildExcludedOfferTitles(bool includeAvailableOffers)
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

        public static HashSet<string> CollectActiveDeploymentPrefixes()
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < ActiveContracts.Count; i++)
            {
                if (!string.IsNullOrEmpty(ActiveContracts[i].VmPrefix))
                    set.Add(ActiveContracts[i].VmPrefix);
            }
            return set;
        }

        public static float ComputeOffboardNoticeSeconds(int tier)
        {
            switch (Mathf.Clamp(tier, 1, 4))
            {
                case 1: return 300f;  // 5 min
                case 2: return 420f;  // 7 min
                case 3: return 540f;  // 9 min
                default: return 720f; // 12 min
            }
        }

        public static float ComputeContractCloneSeconds(MsrActiveContract c)
        {
            return 2.8f + Mathf.Clamp(c != null ? c.Tier : 1, 1, 4) * 0.7f;
        }

        public static MsrActiveContract FindActiveContract(int contractId)
        {
            for (int i = 0; i < ActiveContracts.Count; i++)
                if (ActiveContracts[i].ContractId == contractId) return ActiveContracts[i];
            return null;
        }

        public static float GetRackWorstSlaHealth(long rackRefId)
        {
            return rackRefId != 0L && RackWorstSlaByRefId.TryGetValue(rackRefId, out float sla) ? sla : 100f;
        }

        public static bool HasRackSlaFault(long rackRefId)
        {
            return rackRefId != 0L && RackHasSlaIssueByRefId.Contains(rackRefId);
        }

        public static void RecordRackSlaTelemetry(long rackRefId, float slaHealth, bool hasFault)
        {
            if (rackRefId == 0L) return;
            float clamped = Mathf.Clamp(slaHealth, 0f, 100f);
            if (!RackWorstSlaByRefId.TryGetValue(rackRefId, out float cur) || clamped < cur)
                RackWorstSlaByRefId[rackRefId] = clamped;
            if (hasFault)
                RackHasSlaIssueByRefId.Add(rackRefId);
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

        public static List<MsrHypervisorEngine.MsrRdVmEntry> GetRdVmsForSnapshot(MsrNetworkSnapshot snap)
        {
            var result = new List<MsrHypervisorEngine.MsrRdVmEntry>();
            if (snap == null || ActiveRdVms.Count == 0) return result;
            var rackIds = new HashSet<long>();
            for (int i = 0; i < snap.Racks.Count; i++)
                rackIds.Add(snap.Racks[i].ReferenceId);
            for (int i = 0; i < ActiveRdVms.Count; i++)
                if (rackIds.Contains(ActiveRdVms[i].HostRackRefId))
                    result.Add(ActiveRdVms[i]);
            return result;
        }

        public static void RegisterRdVm(MsrHypervisorEngine.MsrRdVmEntry entry)
        {
            ActiveRdVms.Add(entry);

            string grpKey = MakeScopedGroupKey(entry.ScopeId, entry.GroupName);
            if (!string.IsNullOrEmpty(grpKey))
            {
                if (!RdVmsByGroup.TryGetValue(grpKey, out var gList))
                {
                    gList = new List<MsrHypervisorEngine.MsrRdVmEntry>();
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

        public static List<MsrActiveContract> GetContractsForSnapshot(MsrNetworkSnapshot snap)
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

        public static long GetNetworkScopeId(CableNetwork dataNet, MsrRack12U fallbackRack = null)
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

        public static long GetNetworkScopeId(MsrRack12U anchorRack)
        {
            if (anchorRack == null || anchorRack.IsBeingDestroyed || anchorRack.IsCursor) return 0L;
            return GetNetworkScopeId(anchorRack.DataCableNetwork, anchorRack);
        }

        public static long GetNetworkScopeId(MsrNetworkSnapshot snap)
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

        public static string MakeScopedGroupKey(long scopeId, string groupName)
        {
            string clean = MsrServerGroups.SanitizeGroupName(groupName);
            if (string.IsNullOrEmpty(clean)) return string.Empty;
            return scopeId > 0L ? $"#{scopeId.ToString(CultureInfo.InvariantCulture)}:{clean}" : clean;
        }

        public static bool TryParseScopedGroupKey(string rawKey, out long scopeId, out string cleanGroupName)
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

        public static List<long> CollectActiveNetworkScopeIdsWithGroup(long excludeScopeId, string cleanGroupName)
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
                    if (!(structs[i] is MsrRackUnit unit) || unit.IsBeingDestroyed) continue;
                    if (unit is IMsrComputeHostContainer container)
                    {
                        var blades = new List<IMsrComputeHost>(8);
                        container.CollectComputeHosts(blades);
                        bool matched = false;
                        for (int b = 0; b < blades.Count; b++)
                        {
                            if (string.Equals(MsrServerGroups.SanitizeGroupName(blades[b].HostGroupName), cleanGroupName, StringComparison.OrdinalIgnoreCase))
                            {
                                matched = true;
                                break;
                            }
                        }
                        if (matched)
                        {
                            if (seen.Add(scopeId)) result.Add(scopeId);
                            break;
                        }
                    }
                    else if (MsrServerGroups.CanBelongToGroup(unit) &&
                        string.Equals(MsrServerGroups.SanitizeGroupName(unit.GroupName), cleanGroupName, StringComparison.OrdinalIgnoreCase))
                    {
                        if (seen.Add(scopeId)) result.Add(scopeId);
                        break;
                    }
                }
            }
            return result;
        }

        public static bool DoesActiveRackExist(long refId)
        {
            if (refId == 0L) return false;
            foreach (MsrRack12U r in MsrRack12U.ActiveRacks)
            {
                if (r != null && !r.IsBeingDestroyed && !r.IsCursor && r.ReferenceId == refId)
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Automatically rebinds any #&lt;memberRackRefId&gt;:&lt;GroupName&gt; policy keys onto the resolved ScopeId
        /// whenever separate Data Cable Networks are bridged or a lower-ReferenceId rack joins the fabric.
        /// </summary>
        public static void RebindBridgedNetworkPolicies(long resolvedScopeId, HashSet<long> memberRackIds)
        {
            if (resolvedScopeId <= 0L || memberRackIds == null || memberRackIds.Count <= 1)
                return;

            bool changed = false;

            var ovcToMove = new List<(string oldKey, string newKey, int ratio)>();
            foreach (var kv in GroupOvercommitCap)
            {
                if (TryParseScopedGroupKey(kv.Key, out long ks, out string grp) &&
                    ks > 0L && ks != resolvedScopeId && memberRackIds.Contains(ks))
                {
                    string newKey = MakeScopedGroupKey(resolvedScopeId, grp);
                    if (!string.IsNullOrEmpty(newKey) && !string.Equals(kv.Key, newKey, StringComparison.OrdinalIgnoreCase))
                        ovcToMove.Add((kv.Key, newKey, kv.Value));
                }
            }
            for (int i = 0; i < ovcToMove.Count; i++)
            {
                GroupOvercommitCap.Remove(ovcToMove[i].oldKey);
                if (GroupOvercommitCap.TryGetValue(ovcToMove[i].newKey, out int existing))
                    GroupOvercommitCap[ovcToMove[i].newKey] = Math.Min(existing, ovcToMove[i].ratio);
                else
                    GroupOvercommitCap[ovcToMove[i].newKey] = ovcToMove[i].ratio;
                changed = true;
            }

            var polToMove = new List<(string oldKey, string newKey, MsrPlacementPolicy pol)>();
            foreach (var kv in GroupPlacementPolicy)
            {
                if (TryParseScopedGroupKey(kv.Key, out long ks, out string grp) &&
                    ks > 0L && ks != resolvedScopeId && memberRackIds.Contains(ks))
                {
                    string newKey = MakeScopedGroupKey(resolvedScopeId, grp);
                    if (!string.IsNullOrEmpty(newKey) && !string.Equals(kv.Key, newKey, StringComparison.OrdinalIgnoreCase))
                        polToMove.Add((kv.Key, newKey, kv.Value));
                }
            }
            for (int i = 0; i < polToMove.Count; i++)
            {
                GroupPlacementPolicy.Remove(polToMove[i].oldKey);
                if (!GroupPlacementPolicy.ContainsKey(polToMove[i].newKey))
                    GroupPlacementPolicy[polToMove[i].newKey] = polToMove[i].pol;
                changed = true;
            }

            var rdToMove = new List<(string oldKey, string newKey)>();
            foreach (string raw in MsrResearchEngine.RdEnabledGroups)
            {
                if (TryParseScopedGroupKey(raw, out long ks, out string grp) &&
                    ks > 0L && ks != resolvedScopeId && memberRackIds.Contains(ks))
                {
                    string newKey = MakeScopedGroupKey(resolvedScopeId, grp);
                    if (!string.IsNullOrEmpty(newKey) && !string.Equals(raw, newKey, StringComparison.OrdinalIgnoreCase))
                        rdToMove.Add((raw, newKey));
                }
            }
            for (int i = 0; i < rdToMove.Count; i++)
            {
                MsrResearchEngine.RdEnabledGroups.Remove(rdToMove[i].oldKey);
                MsrResearchEngine.RdEnabledGroups.Add(rdToMove[i].newKey);
            }

            var thinToMove = new List<(string oldKey, string newKey, float ratio)>();
            foreach (var kv in GroupSanThinRatio)
            {
                if (TryParseScopedGroupKey(kv.Key, out long ks, out string grp) &&
                    ks > 0L && ks != resolvedScopeId && memberRackIds.Contains(ks))
                {
                    string newKey = MakeScopedGroupKey(resolvedScopeId, grp);
                    if (!string.IsNullOrEmpty(newKey) && !string.Equals(kv.Key, newKey, StringComparison.OrdinalIgnoreCase))
                        thinToMove.Add((kv.Key, newKey, kv.Value));
                }
            }
            for (int i = 0; i < thinToMove.Count; i++)
            {
                GroupSanThinRatio.Remove(thinToMove[i].oldKey);
                if (GroupSanThinRatio.TryGetValue(thinToMove[i].newKey, out float existingThin))
                    GroupSanThinRatio[thinToMove[i].newKey] = Math.Min(existingThin, thinToMove[i].ratio);
                else
                    GroupSanThinRatio[thinToMove[i].newKey] = thinToMove[i].ratio;
                changed = true;
            }

            if (changed) StateRevision++;
        }

        public static void OnRackDestroying(MsrRack12U dyingRack)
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

            var polToMove = new List<(string oldKey, string newKey, MsrPlacementPolicy pol)>();
            foreach (var kv in GroupPlacementPolicy)
            {
                if (TryParseScopedGroupKey(kv.Key, out long ks, out string grp) && ks == dyingRack.ReferenceId)
                {
                    string newKey = MakeScopedGroupKey(nextScopeId, grp);
                    if (!string.IsNullOrEmpty(newKey) && !string.Equals(kv.Key, newKey, StringComparison.OrdinalIgnoreCase))
                        polToMove.Add((kv.Key, newKey, kv.Value));
                }
            }
            for (int i = 0; i < polToMove.Count; i++)
            {
                GroupPlacementPolicy.Remove(polToMove[i].oldKey);
                if (!GroupPlacementPolicy.ContainsKey(polToMove[i].newKey))
                    GroupPlacementPolicy[polToMove[i].newKey] = polToMove[i].pol;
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

            var thinToMove = new List<(string oldKey, string newKey, float ratio)>();
            foreach (var kv in GroupSanThinRatio)
            {
                if (TryParseScopedGroupKey(kv.Key, out long ks, out string grp) && ks == dyingRack.ReferenceId)
                {
                    string newKey = MakeScopedGroupKey(nextScopeId, grp);
                    if (!string.IsNullOrEmpty(newKey) && !string.Equals(kv.Key, newKey, StringComparison.OrdinalIgnoreCase))
                        thinToMove.Add((kv.Key, newKey, kv.Value));
                }
            }
            for (int i = 0; i < thinToMove.Count; i++)
            {
                GroupSanThinRatio.Remove(thinToMove[i].oldKey);
                if (!GroupSanThinRatio.ContainsKey(thinToMove[i].newKey))
                    GroupSanThinRatio[thinToMove[i].newKey] = thinToMove[i].ratio;
                changed = true;
            }

            if (changed) StateRevision++;
        }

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
            if (GroupPlacementPolicy.TryGetValue(oldScoped, out MsrPlacementPolicy pol))
            {
                GroupPlacementPolicy.Remove(oldScoped);
                GroupPlacementPolicy[newScoped] = pol;
                changed = true;
            }
            if (scopeId > 0L && GroupPlacementPolicy.TryGetValue(legacyOld, out MsrPlacementPolicy legacyPol))
            {
                GroupPlacementPolicy.Remove(legacyOld);
                GroupPlacementPolicy[newScoped] = legacyPol;
                var otherScopes = CollectActiveNetworkScopeIdsWithGroup(scopeId, cleanOld);
                for (int i = 0; i < otherScopes.Count; i++)
                {
                    string ok = MakeScopedGroupKey(otherScopes[i], cleanOld);
                    if (!GroupPlacementPolicy.ContainsKey(ok))
                        GroupPlacementPolicy[ok] = legacyPol;
                }
                changed = true;
            }
            if (GroupSanThinRatio.TryGetValue(oldScoped, out float sanThin))
            {
                GroupSanThinRatio.Remove(oldScoped);
                GroupSanThinRatio[newScoped] = sanThin;
                changed = true;
            }
            if (scopeId > 0L && GroupSanThinRatio.TryGetValue(legacyOld, out float legacySanThin))
            {
                GroupSanThinRatio.Remove(legacyOld);
                GroupSanThinRatio[newScoped] = legacySanThin;
                var otherScopes = CollectActiveNetworkScopeIdsWithGroup(scopeId, cleanOld);
                for (int i = 0; i < otherScopes.Count; i++)
                {
                    string ok = MakeScopedGroupKey(otherScopes[i], cleanOld);
                    if (!GroupSanThinRatio.ContainsKey(ok))
                        GroupSanThinRatio[ok] = legacySanThin;
                }
                changed = true;
            }
            GroupSanFullActive.Remove(oldScoped);
            GroupSanFullActive.Remove(legacyOld);

            MsrResearchEngine.OnGroupRenamed(scopeId, cleanOld, cleanNew);
            if (changed) StateRevision++;
        }

        public static void OnGroupDeleted(long scopeId, string groupName)
        {
            string clean = MsrServerGroups.SanitizeGroupName(groupName);
            if (string.IsNullOrEmpty(clean)) return;
            string scopedKey = MakeScopedGroupKey(scopeId, clean);
            bool changed = GroupOvercommitCap.Remove(scopedKey);
            changed |= GroupPlacementPolicy.Remove(scopedKey);
            changed |= GroupSanThinRatio.Remove(scopedKey);
            GroupSanFullActive.Remove(scopedKey);
            string legacy = MakeScopedGroupKey(0L, clean);
            GroupSanFullActive.Remove(legacy);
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
            if (scopeId > 0L && GroupPlacementPolicy.TryGetValue(legacy, out MsrPlacementPolicy legacyPol))
            {
                GroupPlacementPolicy.Remove(legacy);
                var otherScopes = CollectActiveNetworkScopeIdsWithGroup(scopeId, clean);
                for (int i = 0; i < otherScopes.Count; i++)
                {
                    string ok = MakeScopedGroupKey(otherScopes[i], clean);
                    if (!GroupPlacementPolicy.ContainsKey(ok))
                        GroupPlacementPolicy[ok] = legacyPol;
                }
                changed = true;
            }
            if (scopeId > 0L && GroupSanThinRatio.TryGetValue(legacy, out float legacyThin))
            {
                GroupSanThinRatio.Remove(legacy);
                var otherScopes = CollectActiveNetworkScopeIdsWithGroup(scopeId, clean);
                for (int i = 0; i < otherScopes.Count; i++)
                {
                    string ok = MakeScopedGroupKey(otherScopes[i], clean);
                    if (!GroupSanThinRatio.ContainsKey(ok))
                        GroupSanThinRatio[ok] = legacyThin;
                }
                changed = true;
            }
            if (changed) StateRevision++;
        }

        public static bool HasExplicitGroupOvercommit(long scopeId, string groupName)
        {
            string scoped = MakeScopedGroupKey(scopeId, groupName);
            if (!string.IsNullOrEmpty(scoped) && GroupOvercommitCap.ContainsKey(scoped))
                return true;
            if (scopeId > 0L)
            {
                string legacy = MakeScopedGroupKey(0L, groupName);
                if (!string.IsNullOrEmpty(legacy) && GroupOvercommitCap.ContainsKey(legacy))
                    return true;
            }
            return false;
        }

        public static int NormalizeOvercommitRatio(int raw)
        {
            if (raw <= 1) return 1;
            if (raw <= 2) return 2;
            if (raw <= 4) return 4;
            return 6;
        }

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
            return MsrHypervisorEngine.DefaultOvercommitRatio;
        }

        public static void SetGroupOvercommitRatio(long scopeId, string groupName, int ratio)
        {
            string key = MakeScopedGroupKey(scopeId, groupName);
            if (string.IsNullOrEmpty(key)) return;
            GroupOvercommitCap[key] = NormalizeOvercommitRatio(ratio);
            StateRevision++;
        }

        public static MsrPlacementPolicy NormalizePlacementPolicy(int raw)
        {
            return raw == (int)MsrPlacementPolicy.Consolidated
                ? MsrPlacementPolicy.Consolidated
                : MsrPlacementPolicy.Balanced;
        }

        public static string FormatPlacementPolicyShort(MsrPlacementPolicy policy)
        {
            return policy == MsrPlacementPolicy.Consolidated ? "Consolidated" : "Balanced";
        }

        public static MsrPlacementPolicy GetGroupPlacementPolicy(long scopeId, string groupName)
        {
            string scoped = MakeScopedGroupKey(scopeId, groupName);
            if (!string.IsNullOrEmpty(scoped) && GroupPlacementPolicy.TryGetValue(scoped, out MsrPlacementPolicy p))
                return p;
            if (scopeId > 0L)
            {
                string legacy = MakeScopedGroupKey(0L, groupName);
                if (!string.IsNullOrEmpty(legacy) && GroupPlacementPolicy.TryGetValue(legacy, out p))
                    return p;
            }
            return MsrHypervisorEngine.DefaultPlacementPolicy;
        }

        public static void SetGroupPlacementPolicy(long scopeId, string groupName, MsrPlacementPolicy policy)
        {
            string key = MakeScopedGroupKey(scopeId, groupName);
            if (string.IsNullOrEmpty(key)) return;
            GroupPlacementPolicy[key] = policy;
            StateRevision++;
        }

        public static float NormalizeSanThinRatio(float raw)
        {
            if (raw <= 1.25f) return 1.0f;
            if (raw <= 1.75f) return 1.5f;
            if (raw <= 2.50f) return 2.0f;
            return 3.0f;
        }

        public static string FormatSanThinRatioShort(float ratio)
        {
            float r = NormalizeSanThinRatio(ratio);
            if (r <= 1.01f) return "1:1 Thick";
            if (Mathf.Abs(r - 1.5f) < 0.1f) return "1.5:1 Thin";
            return $"{r:F0}:1 Thin";
        }

        public static float GetGroupSanThinRatio(long scopeId, string groupName)
        {
            string scoped = MakeScopedGroupKey(scopeId, groupName);
            if (!string.IsNullOrEmpty(scoped) && GroupSanThinRatio.TryGetValue(scoped, out float r))
                return NormalizeSanThinRatio(r);
            if (scopeId > 0L)
            {
                string legacy = MakeScopedGroupKey(0L, groupName);
                if (!string.IsNullOrEmpty(legacy) && GroupSanThinRatio.TryGetValue(legacy, out r))
                    return NormalizeSanThinRatio(r);
            }
            return MsrHypervisorEngine.DefaultSanThinRatio;
        }

        public static void SetGroupSanThinRatio(long scopeId, string groupName, float ratio)
        {
            string key = MakeScopedGroupKey(scopeId, groupName);
            if (string.IsNullOrEmpty(key)) return;
            GroupSanThinRatio[key] = NormalizeSanThinRatio(ratio);
            StateRevision++;
        }
    }
}
