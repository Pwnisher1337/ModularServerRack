using System;
using System.Collections.Generic;

namespace ModularServerRack.Simulation
{
    /// <summary>
    /// Zero-allocation per-tick 5-layer Enterprise Networking &amp; Security state attached to each
    /// <see cref="MsrNetworkBucket"/>. Holds pre-allocated arrays for Access Switches, Core Switches,
    /// Firewalls, and Server port assignments, plus live traffic accumulators and finalized summaries.
    /// </summary>
    internal sealed class MsrSiteEnterpriseFabric
    {
        public MsrAccessSwitchNode[] AccessSwitches = new MsrAccessSwitchNode[16];
        public int AccessSwitchCount;

        public MsrCoreSwitchNode[] CoreSwitches = new MsrCoreSwitchNode[8];
        public int CoreSwitchCount;

        public MsrFirewallNode[] Firewalls = new MsrFirewallNode[16];
        public int FirewallCount;

        public MsrServerAccessInput[] ServerInputs = new MsrServerAccessInput[64];
        public MsrServerAccessAssignment[] ServerAssignments = new MsrServerAccessAssignment[64];
        public int ServerCount;

        public readonly Dictionary<long, int> ServerAssignmentIndexByRefId = new Dictionary<long, int>(64);
        public readonly Dictionary<long, int> AccessSwitchIndexByRefId = new Dictionary<long, int>(16);
        public readonly Dictionary<long, int> FirewallIndexByRefId = new Dictionary<long, int>(16);

        // Hardware inventory counters
        public int WanRouterCount;
        public int OnlineWanRouterCount;
        public int StarterChassisCount;
        public int OnlineStarterChassisCount;
        public int PopulatedBladeEnclosureCount;

        public bool HasEnterpriseAppliances =>
            Access.EnterpriseAccessCount > 0 ||
            Core.TotalCoreSwitches > 0 ||
            WanRouterCount > 0 ||
            FirewallCount > 0 && HasAnyEnterpriseFirewall;

        public bool HasAnyEnterpriseFirewall;
        public bool IsLegacyStarterOnlySite => !HasEnterpriseAppliances && StarterChassisCount > 0;

        // Per-layer evaluated summaries
        public MsrTieredWanResult TieredWan;
        public MsrAccessFabricSummary Access;
        public MsrCoreFabricSummary Core;
        public MsrFirewallFabricSummary Firewall;

        // Live per-tick traffic accumulators (populated in MsrWorkloadSlaEvaluator -> finalized before Power/UI)
        public float CrossSwitchLanGbps;
        public float NorthSouthSharedWanGbps;
        public float NorthSouthSharedEncryptedGbps;
        public float TransferSharedWanGbps;
        public float TransferSharedEncryptedGbps;
        public readonly Dictionary<long, float> DedicatedFwLiveWanGbps = new Dictionary<long, float>(8);
        public readonly Dictionary<long, float> DedicatedFwLiveEncGbps = new Dictionary<long, float>(8);

        // Previous-tick finalized latencies (avoid 1-tick ordering cycles: Pass 1A/1C read previous tick's steady-state
        // fabric/firewall/access-uplink latency while updating current tick's load cleanly with 0.5 s responsiveness!)
        private bool _hasFinalizedTick;
        public float PrevCoreFabricLatencyMs;
        public float PrevSharedFirewallLatencyMs;
        public float PrevSharedFirewallWanThrottle = 1.0f;
        public readonly Dictionary<long, float> PrevAccessUplinkLatencyBySwitchId = new Dictionary<long, float>(16);
        public readonly Dictionary<long, float> PrevDedicatedFwLatencyByRefId = new Dictionary<long, float>(8);
        public readonly Dictionary<long, float> PrevDedicatedFwThrottleByRefId = new Dictionary<long, float>(8);

        public void ResetForTick()
        {
            // Snapshot finalized latency outputs from the completed tick before clearing arrays
            PrevCoreFabricLatencyMs = Core.FabricLatencyMs;
            PrevSharedFirewallLatencyMs = Firewall.SharedInspectionLatencyMs;
            PrevSharedFirewallWanThrottle = (_hasFinalizedTick && (Firewall.OnlineSharedFirewalls > 0 || Firewall.SharedLiveLoadGbps > 0.001f))
                ? Firewall.SharedWanThrottleScale
                : 1.0f;

            PrevAccessUplinkLatencyBySwitchId.Clear();
            for (int s = 0; s < AccessSwitchCount; s++)
            {
                if (AccessSwitches[s].UnitRefId != 0L && AccessSwitches[s].UplinkLatencyMs > 0.001f)
                    PrevAccessUplinkLatencyBySwitchId[AccessSwitches[s].UnitRefId] = AccessSwitches[s].UplinkLatencyMs;
            }
            PrevDedicatedFwLatencyByRefId.Clear();
            PrevDedicatedFwThrottleByRefId.Clear();
            for (int f = 0; f < FirewallCount; f++)
            {
                if (Firewalls[f].IsDedicated && Firewalls[f].UnitRefId != 0L)
                {
                    PrevDedicatedFwLatencyByRefId[Firewalls[f].UnitRefId] = Firewalls[f].InspectionLatencyMs;
                    PrevDedicatedFwThrottleByRefId[Firewalls[f].UnitRefId] = _hasFinalizedTick ? Firewalls[f].WanThrottleScale : 1.0f;
                }
            }

            AccessSwitchCount = 0;
            CoreSwitchCount = 0;
            FirewallCount = 0;
            ServerCount = 0;
            ServerAssignmentIndexByRefId.Clear();
            AccessSwitchIndexByRefId.Clear();
            FirewallIndexByRefId.Clear();

            WanRouterCount = 0;
            OnlineWanRouterCount = 0;
            StarterChassisCount = 0;
            OnlineStarterChassisCount = 0;
            PopulatedBladeEnclosureCount = 0;
            HasAnyEnterpriseFirewall = false;

            TieredWan = default;
            Access = default;
            Core = default;
            Firewall = default;

            CrossSwitchLanGbps = 0f;
            NorthSouthSharedWanGbps = 0f;
            NorthSouthSharedEncryptedGbps = 0f;
            TransferSharedWanGbps = 0f;
            TransferSharedEncryptedGbps = 0f;
            DedicatedFwLiveWanGbps.Clear();
            DedicatedFwLiveEncGbps.Clear();
        }

        public void FullReset()
        {
            _hasFinalizedTick = false;
            ResetForTick();
            PrevCoreFabricLatencyMs = 0f;
            PrevSharedFirewallLatencyMs = 0f;
            PrevSharedFirewallWanThrottle = 1.0f;
            PrevAccessUplinkLatencyBySwitchId.Clear();
            PrevDedicatedFwLatencyByRefId.Clear();
            PrevDedicatedFwThrottleByRefId.Clear();
        }

        public float GetPrevAccessUplinkLatencyMs(long switchRefId)
        {
            return switchRefId != 0L && PrevAccessUplinkLatencyBySwitchId.TryGetValue(switchRefId, out float ms) ? ms : 0f;
        }

        public void GetPrevDedicatedFirewallPhysics(long fwRefId, out float latencyMs, out float wanThrottleScale)
        {
            latencyMs = fwRefId != 0L && PrevDedicatedFwLatencyByRefId.TryGetValue(fwRefId, out float ms) ? ms : 0f;
            wanThrottleScale = fwRefId != 0L && PrevDedicatedFwThrottleByRefId.TryGetValue(fwRefId, out float th) ? th : 1.0f;
        }

        public void AddAccessSwitch(in MsrAccessSwitchNode node)
        {
            if (AccessSwitchCount >= AccessSwitches.Length)
                Array.Resize(ref AccessSwitches, AccessSwitches.Length * 2);
            int idx = AccessSwitchCount++;
            AccessSwitches[idx] = node;
            if (node.UnitRefId != 0L)
                AccessSwitchIndexByRefId[node.UnitRefId] = idx;
        }

        public void AddCoreSwitch(in MsrCoreSwitchNode node)
        {
            if (CoreSwitchCount >= CoreSwitches.Length)
                Array.Resize(ref CoreSwitches, CoreSwitches.Length * 2);
            CoreSwitches[CoreSwitchCount++] = node;
        }

        public void AddFirewall(in MsrFirewallNode node)
        {
            if (FirewallCount >= Firewalls.Length)
                Array.Resize(ref Firewalls, Firewalls.Length * 2);
            int idx = FirewallCount++;
            Firewalls[idx] = node;
            if (node.UnitRefId != 0L)
                FirewallIndexByRefId[node.UnitRefId] = idx;
            if (!node.IsStarterLegacyModule)
                HasAnyEnterpriseFirewall = true;
        }

        public void AddManagedServer(in MsrServerAccessInput srv)
        {
            if (ServerCount >= ServerInputs.Length)
            {
                int nextLen = ServerInputs.Length * 2;
                Array.Resize(ref ServerInputs, nextLen);
                Array.Resize(ref ServerAssignments, nextLen);
            }
            int idx = ServerCount++;
            ServerInputs[idx] = srv;
            if (srv.UnitRefId != 0L)
                ServerAssignmentIndexByRefId[srv.UnitRefId] = idx;
        }

        public bool TryGetServerAssignment(long serverRefId, out MsrServerAccessAssignment asn)
        {
            if (serverRefId != 0L && ServerAssignmentIndexByRefId.TryGetValue(serverRefId, out int idx) && idx >= 0 && idx < ServerCount)
            {
                asn = ServerAssignments[idx];
                return true;
            }
            asn = default;
            return false;
        }

        public long GetServerPrimarySwitchId(long serverRefId)
        {
            return TryGetServerAssignment(serverRefId, out var asn) ? asn.PrimarySwitchRefId : 0L;
        }

        public bool TryGetFirewallNode(long fwRefId, out MsrFirewallNode node)
        {
            if (fwRefId != 0L && FirewallIndexByRefId.TryGetValue(fwRefId, out int idx) && idx >= 0 && idx < FirewallCount)
            {
                node = Firewalls[idx];
                return true;
            }
            node = default;
            return false;
        }

        public void RecordAccessSwitchUplinkTraffic(long switchRefId, float gbps)
        {
            if (switchRefId == 0L || gbps <= 0.0001f) return;
            if (AccessSwitchIndexByRefId.TryGetValue(switchRefId, out int idx) && idx >= 0 && idx < AccessSwitchCount)
                AccessSwitches[idx].LiveUplinkTrafficGbps += gbps;
        }

        public void RecordDedicatedFirewallTraffic(long fwRefId, float wanGbps, bool encrypted)
        {
            if (fwRefId == 0L || wanGbps <= 0.0001f) return;
            DedicatedFwLiveWanGbps[fwRefId] = (DedicatedFwLiveWanGbps.TryGetValue(fwRefId, out float w) ? w : 0f) + wanGbps;
            if (encrypted)
                DedicatedFwLiveEncGbps[fwRefId] = (DedicatedFwLiveEncGbps.TryGetValue(fwRefId, out float e) ? e : 0f) + wanGbps;
        }

        /// <summary>
        /// Runs after Pass 1C/2 when live per-tick LAN/SAN/WAN traffic has been accumulated,
        /// computing final Access Uplink latency, Core Backplane utilization &amp; latency, and
        /// Shared + Dedicated Firewall inspection loads &amp; throttle scales.
        /// </summary>
        public void FinalizeLiveTrafficPhysics(float totalSiteWanTrafficGbps, float totalSiteEncryptedWanGbps)
        {
            // 1. Access Switch uplink latency & saturation
            float worstUplinkMs = 0f;
            bool anyUplinkSat = false;
            for (int s = 0; s < AccessSwitchCount; s++)
            {
                ref MsrAccessSwitchNode sw = ref AccessSwitches[s];
                if (!sw.IsOnline || sw.UplinkGbps <= 0.01f) continue;
                sw.UplinkLatencyMs = MsrNetworkFabricMath.ComputeFabricLatencyMs(sw.LiveUplinkTrafficGbps, sw.UplinkGbps);
                sw.IsUplinkSaturated = sw.LiveUplinkTrafficGbps > sw.UplinkGbps * 1.005f;
                if (sw.UplinkLatencyMs > worstUplinkMs) worstUplinkMs = sw.UplinkLatencyMs;
                if (sw.IsUplinkSaturated) anyUplinkSat = true;
            }
            Access.WorstUplinkLatencyMs = worstUplinkMs;
            Access.AnyUplinkSaturated = anyUplinkSat;
            if (anyUplinkSat && Access.Health < MsrPipelineStageHealth.Saturated)
                Access.Health = MsrPipelineStageHealth.Saturated;
            else if (worstUplinkMs > 0.5f && Access.Health < MsrPipelineStageHealth.Degraded)
                Access.Health = MsrPipelineStageHealth.Degraded;

            // 2. Core Backplane live load = cross-switch East-West traffic + total North-South WAN traffic
            float coreTrafficGbps = CrossSwitchLanGbps + Math.Max(0f, totalSiteWanTrafficGbps);
            Core = MsrNetworkFabricMath.EvaluateCoreBackbone(
                CoreSwitches,
                CoreSwitchCount,
                Access.EnterpriseAccessCount,
                OnlineStarterChassisCount,
                PopulatedBladeEnclosureCount,
                CountOnlineEnterpriseFirewalls(),
                coreTrafficGbps);

            // 3. Dedicated Firewall per-enclave inspection loads
            for (int f = 0; f < FirewallCount; f++)
            {
                ref MsrFirewallNode fw = ref Firewalls[f];
                if (!fw.IsDedicated) continue;
                float rawWan = DedicatedFwLiveWanGbps.TryGetValue(fw.UnitRefId, out float w) ? w : 0f;
                float encWan = DedicatedFwLiveEncGbps.TryGetValue(fw.UnitRefId, out float e) ? e : 0f;
                MsrNetworkFabricMath.EvaluateFirewallInspection(
                    rawWan, encWan, fw.InspectedGbps, fw.CryptoOverheadMult,
                    out fw.LiveInspectedLoadGbps, out _, out fw.InspectionLatencyMs, out fw.WanThrottleScale);
            }

            // 4. Shared Firewalls inspection load:
            // Combine unthrottled Shared VM offered WAN demand + Shared WAN transfers/tunnels so transfers
            // never vanish when VMs run, while preserving direct totalSiteWanTrafficGbps fallback for SimBench.
            float explicitSharedWan = NorthSouthSharedWanGbps + TransferSharedWanGbps;
            float sharedWan = explicitSharedWan > 0.001f
                ? explicitSharedWan
                : Math.Max(0f, totalSiteWanTrafficGbps - SumDedicatedWan());
            float explicitSharedEnc = NorthSouthSharedEncryptedGbps + TransferSharedEncryptedGbps;
            float sharedEnc = explicitSharedEnc > 0.001f
                ? Math.Min(sharedWan, explicitSharedEnc)
                : Math.Min(sharedWan, totalSiteEncryptedWanGbps);

            Firewall = MsrNetworkFabricMath.EvaluateSharedFirewalls(
                Firewalls,
                FirewallCount,
                sharedWan,
                sharedEnc);

            _hasFinalizedTick = true;
        }

        private float SumDedicatedWan()
        {
            float sum = 0f;
            foreach (var kv in DedicatedFwLiveWanGbps)
                sum += kv.Value;
            return sum;
        }

        public int CountOnlineEnterpriseFirewalls()
        {
            int c = 0;
            for (int i = 0; i < FirewallCount; i++)
            {
                if (!Firewalls[i].IsStarterLegacyModule && Firewalls[i].IsOperational)
                    c++;
            }
            return c;
        }
    }
}
