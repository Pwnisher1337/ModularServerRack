using System;

namespace ModularServerRack.Simulation
{
    public enum MsrSecurityLevel
    {
        AirGappedUnprotected = 0, // L0: No Firewall Module installed
        EncryptedPerimeter   = 1, // L1: Online Firewall Module installed
        HardenedBlackBox     = 2  // L2: Online Firewall Module + PIN enabled + Wireless OFF (Air-Gapped)
    }

    /// <summary>
    /// Health classification for each of the 5 interactive enterprise network pipeline stages
    /// (Satellite Dishes -> WAN Edge Routers -> Firewalls -> Core Switches -> Access Switches).
    /// </summary>
    public enum MsrPipelineStageHealth : byte
    {
        None      = 0, // Not required / unused (e.g., Core Switch in Starter Direct-Link Bypass)
        Healthy   = 1, // Nominal & redundant or within safe threshold
        SpofWarn  = 2, // Working, but single point of failure (1 Core / 1 Shared FW) or Legacy Starter Grace
        Degraded  = 3, // High load (>75% latency ramp), weak signal, or Dual-Homed degraded to single path
        Saturated = 4, // >100% bandwidth/inspection/port oversubscription (throttling)
        Fault     = 5  // Missing mandatory hardware (Core required, No Access/WAN/Dish, Offline Dedicated FW)
    }

    /// <summary>
    /// Per-tier (T1..T4) cumulative WAN bandwidth ceilings after matching installed WAN cards
    /// against locked outdoor Satellite Dishes. Eliminates low-tier card padding of high-tier latency.
    /// </summary>
    public struct MsrTieredWanResult
    {
        public float CardGbpsT1;
        public float CardGbpsT2;
        public float CardGbpsT3;
        public float CardGbpsT4;

        public float DishGbpsT1;
        public float DishGbpsT2;
        public float DishGbpsT3;
        public float DishGbpsT4;

        // Effective Gbps available for contracts requiring AT LEAST tier T (1..4)
        public float EffectiveAtLeastT1;
        public float EffectiveAtLeastT2;
        public float EffectiveAtLeastT3;
        public float EffectiveAtLeastT4;

        public int BestEffectiveTier;
        public float TotalCardGbps => CardGbpsT1 + CardGbpsT2 + CardGbpsT3 + CardGbpsT4;
        public float TotalDishGbps => DishGbpsT1 + DishGbpsT2 + DishGbpsT3 + DishGbpsT4;
        public float TotalEffectiveGbps => EffectiveAtLeastT1;

        public float GetEffectiveGbpsForMinTier(int minTier)
        {
            if (minTier >= 4) return EffectiveAtLeastT4;
            if (minTier == 3) return EffectiveAtLeastT3;
            if (minTier == 2) return EffectiveAtLeastT2;
            return EffectiveAtLeastT1;
        }
    }

    public struct MsrAccessSwitchNode
    {
        public long UnitRefId;
        public long RackRefId;
        public int PowerFeedIndex;
        public int TotalPorts;
        public float UplinkGbps;
        public bool IsOnline;
        public bool IsStarterChassis;

        // Computed outputs populated by EvaluateAccessSwitching
        public int AssignedPorts;
        public int AttachedServerCount;
        public int OversubscribedPorts;
        public float LiveUplinkTrafficGbps;
        public float UplinkLatencyMs;
        public bool IsUplinkSaturated;
    }

    public struct MsrServerAccessInput
    {
        public long UnitRefId;
        public long RackRefId;
        public long PinnedSwitchRefId;
        public bool DualHomedRequested;
        public bool IsOnline;
    }

    public struct MsrServerAccessAssignment
    {
        public long UnitRefId;
        public long PrimarySwitchRefId;
        public long SecondarySwitchRefId;
        public bool HasConnectivity;
        public bool IsSameRackSwitch;
        public bool IsDualHomedActive;
        public bool IsDualHomedDegraded;
        public bool IsPortOversubscribed;
    }

    public struct MsrCoreSwitchNode
    {
        public long UnitRefId;
        public long RackRefId;
        public int PowerFeedIndex;
        public int TrunkPorts;
        public float BackplaneGbps;
        public bool IsOnline;
    }

    public struct MsrFirewallNode
    {
        public long UnitRefId;
        public long RackRefId;
        public int PowerFeedIndex;
        public float InspectedGbps;
        public int MaxVlans;
        public int MaxTunnels;
        public float CryptoOverheadMult;
        public int BestTier;
        public bool IsOnline;
        public bool HasInstalledModule;
        public bool IsStarterLegacyModule;
        public bool HasPin;
        public bool WirelessEnabled;
        public bool IsDedicated;
        public int BoundContractId;

        // Live computed load outputs
        public float LiveInspectedLoadGbps;
        public float InspectionLatencyMs;
        public float WanThrottleScale; // 1.0 when <= 100% capacity, <1.0 when saturated

        public bool IsHardenedL2 => IsOnline && HasInstalledModule && HasPin && !WirelessEnabled;
        public bool IsOperational => IsOnline && HasInstalledModule && InspectedGbps > 0.01f;
    }

    public struct MsrAccessFabricSummary
    {
        public int OnlineAccessSwitchCount;
        public int EnterpriseAccessCount;
        public int StarterAccessCount;
        public int TotalServerPorts;
        public int UsedServerPorts;
        public int OversubscribedPorts;
        public int AttachedServers;
        public int UnattachedServers;
        public int SameRackAttachedServers;
        public int DualHomedActiveCount;
        public int DualHomedDegradedCount;
        public float TotalUplinkGbps;
        public float WorstUplinkLatencyMs;
        public bool AnyUplinkSaturated;
        public bool AnyPortShortfall => OversubscribedPorts > 0 || UnattachedServers > 0;
        public MsrPipelineStageHealth Health;
    }

    public struct MsrCoreFabricSummary
    {
        public int TotalCoreSwitches;
        public int OnlineCoreSwitches;
        public int DistinctCoreRacks;
        public int DistinctCorePowerFeeds;
        public bool NeedsCoreSwitch;
        public bool StarterDirectLinkBypass;
        public bool CoreRequiredMissing;
        public bool CoreSpof;
        public bool CoreHaActive;
        public bool DualSpineTrunksActive;
        public int PrimaryTrunkDemand;
        public int DesiredHaTrunkDemand;
        public int TotalTrunkPorts;
        public int UsedTrunkPorts;
        public bool TrunkShortfall;
        public float TotalBackplaneGbps;
        public float LiveBackplaneTrafficGbps;
        public float BackplaneUtilization01;
        public float FabricLatencyMs;
        public bool BackplaneSaturated;
        public MsrPipelineStageHealth Health;
    }

    public struct MsrFirewallFabricSummary
    {
        public int TotalFirewalls;
        public int OnlineSharedFirewalls;
        public int OnlineDedicatedFirewalls;
        public int IdleDedicatedFirewalls;
        public int DistinctSharedRacks;
        public int DistinctSharedPowerFeeds;
        public bool SharedFirewallHaActive;
        public bool SharedFirewallSpof;
        public float SharedInspectedGbps;
        public float SharedCryptoOverheadMult;
        public int SharedMaxVlans;
        public int SharedMaxTunnels;
        public float SharedLiveLoadGbps;
        public float SharedUtilization01;
        public float SharedInspectionLatencyMs;
        public float SharedWanThrottleScale;
        public bool SharedInspectionSaturated;
        public MsrSecurityLevel SharedSecurityLevel;
        public bool SharedBridgedAirGapBroken;
        public MsrPipelineStageHealth Health;
    }

    /// <summary>
    /// Pure-C#, zero-allocation mathematical kernel for Phase 2's 5-Layer Enterprise Networking &amp; Security fabric:
    ///   Layer 1 (Satellite Dishes) -> Layer 2 (Per-Tier WAN Edge Routers) -> Layer 3 (Shared/Dedicated Firewalls)
    ///   -> Layer 4 (Spine-Leaf Core Switches) -> Layer 5 (Access Switches w/ Same-Rack Priority, Pinning &amp; Dual-Homed HA).
    /// Compiled directly into both production UnityKit and offline SimBench.
    /// </summary>
    public static class MsrNetworkFabricMath
    {
        public const float LatencyRampStartUtil = 0.75f;
        public const float MaxFabricLatencyMs   = 120f;
        public const float MaxFirewallLatencyMs = 85f;

        /// <summary>
        /// VIP / strict contracts that require a dedicated 1:1 1U Firewall Appliance enclave on new enterprise deployments:
        /// Black-Box Defense, T3–T4 Financial Trading, and Dedicated Group private-cloud leases.
        /// </summary>
        public static bool DoesContractRequireDedicatedFirewall(
            MsrHostingPathKind path,
            int tier,
            MsrContractSize size,
            bool requiresBlackBoxL2)
        {
            return requiresBlackBoxL2 ||
                   path == MsrHostingPathKind.BlackBoxDefense ||
                   size == MsrContractSize.DedicatedGroup ||
                   (path == MsrHostingPathKind.FinancialTrading && tier >= 3);
        }

        /// <summary>
        /// Computes exact cumulative per-tier WAN capacity Cap(&gt;=T) = min(sum_{k&gt;=T} Cards_k, sum_{k&gt;=T} Dishes_k).
        /// Prevents low-tier WAN cards from padding high-tier latency while still allowing high-tier WAN cards
        /// to gracefully fall back to lower-tier dishes (e.g. T4 card on GEO dish runs at T2 20ms).
        /// </summary>
        public static MsrTieredWanResult ComputeTieredWanCapacity(
            float cardT1, float cardT2, float cardT3, float cardT4,
            float dishT1, float dishT2, float dishT3, float dishT4,
            bool enforceDishes)
        {
            var r = new MsrTieredWanResult
            {
                CardGbpsT1 = Math.Max(0f, cardT1),
                CardGbpsT2 = Math.Max(0f, cardT2),
                CardGbpsT3 = Math.Max(0f, cardT3),
                CardGbpsT4 = Math.Max(0f, cardT4),
                DishGbpsT1 = Math.Max(0f, dishT1),
                DishGbpsT2 = Math.Max(0f, dishT2),
                DishGbpsT3 = Math.Max(0f, dishT3),
                DishGbpsT4 = Math.Max(0f, dishT4)
            };

            float cumCard4 = r.CardGbpsT4;
            float cumCard3 = cumCard4 + r.CardGbpsT3;
            float cumCard2 = cumCard3 + r.CardGbpsT2;
            float cumCard1 = cumCard2 + r.CardGbpsT1;

            if (!enforceDishes)
            {
                r.EffectiveAtLeastT4 = cumCard4;
                r.EffectiveAtLeastT3 = cumCard3;
                r.EffectiveAtLeastT2 = cumCard2;
                r.EffectiveAtLeastT1 = cumCard1;
            }
            else
            {
                float cumDish4 = r.DishGbpsT4;
                float cumDish3 = cumDish4 + r.DishGbpsT3;
                float cumDish2 = cumDish3 + r.DishGbpsT2;
                float cumDish1 = cumDish2 + r.DishGbpsT1;

                r.EffectiveAtLeastT4 = Math.Min(cumCard4, cumDish4);
                r.EffectiveAtLeastT3 = Math.Min(cumCard3, cumDish3);
                r.EffectiveAtLeastT2 = Math.Min(cumCard2, cumDish2);
                r.EffectiveAtLeastT1 = Math.Min(cumCard1, cumDish1);
            }

            if (r.EffectiveAtLeastT4 > 0.01f) r.BestEffectiveTier = 4;
            else if (r.EffectiveAtLeastT3 > 0.01f) r.BestEffectiveTier = 3;
            else if (r.EffectiveAtLeastT2 > 0.01f) r.BestEffectiveTier = 2;
            else if (r.EffectiveAtLeastT1 > 0.01f) r.BestEffectiveTier = 1;
            else r.BestEffectiveTier = 0;

            return r;
        }

        /// <summary>
        /// Smooth latency penalty curve for switching fabrics (Access Uplink &amp; Core Backplane):
        /// 0 ms up to 75% utilization, smooth ramp to 18 ms at 100%, steep congestion above 100%.
        /// </summary>
        public static float ComputeFabricLatencyMs(float liveGbps, float capacityGbps)
        {
            if (liveGbps <= 0.001f || capacityGbps <= 0.001f) return 0f;
            float util = liveGbps / capacityGbps;
            if (util <= LatencyRampStartUtil) return 0f;
            if (util <= 1.0f)
            {
                float t = (util - LatencyRampStartUtil) / (1.0f - LatencyRampStartUtil);
                return 18f * t * t;
            }
            float excess = util - 1.0f;
            float ms = 18f + excess * 60f;
            return ms > MaxFabricLatencyMs ? MaxFabricLatencyMs : ms;
        }

        /// <summary>
        /// Firewall deep-packet inspection &amp; crypto throughput physics:
        /// 0 ms up to 75% inspected load, smooth ramp to 22 ms at 100%, above 100% throttles WAN &amp; spikes delay.
        /// </summary>
        public static void EvaluateFirewallInspection(
            float rawNorthSouthGbps,
            float encryptedOrTunnelGbps,
            float inspectedCapacityGbps,
            float cryptoOverheadMult,
            out float effectiveLoadGbps,
            out float utilization01,
            out float addedLatencyMs,
            out float wanThrottleScale)
        {
            float mult = cryptoOverheadMult >= 1.0f ? cryptoOverheadMult : 1.0f;
            float enc = Math.Max(0f, Math.Min(rawNorthSouthGbps, encryptedOrTunnelGbps));
            float plain = Math.Max(0f, rawNorthSouthGbps - enc);
            effectiveLoadGbps = plain + enc * mult;

            if (effectiveLoadGbps <= 0.001f)
            {
                utilization01 = 0f;
                addedLatencyMs = 0f;
                wanThrottleScale = 1f;
                return;
            }

            if (inspectedCapacityGbps <= 0.001f)
            {
                utilization01 = 1f;
                addedLatencyMs = MaxFirewallLatencyMs;
                wanThrottleScale = 0f;
                return;
            }

            float util = effectiveLoadGbps / inspectedCapacityGbps;
            utilization01 = util > 1f ? 1f : util;

            if (util <= LatencyRampStartUtil)
            {
                addedLatencyMs = 0f;
                wanThrottleScale = 1f;
            }
            else if (util <= 1.0f)
            {
                float t = (util - LatencyRampStartUtil) / (1.0f - LatencyRampStartUtil);
                addedLatencyMs = 22f * t * t;
                wanThrottleScale = 1f;
            }
            else
            {
                float ms = 22f + (util - 1.0f) * 55f;
                addedLatencyMs = ms > MaxFirewallLatencyMs ? MaxFirewallLatencyMs : ms;
                wanThrottleScale = Math.Max(0.05f, inspectedCapacityGbps / effectiveLoadGbps);
            }
        }

        /// <summary>
        /// Deterministic, zero-allocation Layer 5 Access Switch auto-plugging:
        ///   1. Explicit pin (if target switch is online)
        ///   2. Same-rack Access Switch priority (with free port, least loaded)
        ///   3. Least-loaded EoR Access Switch (with free port)
        ///   4. Least-loaded online switch (marks oversubscribed rather than hard-dropping unrelated servers)
        /// Optional Dual-Homed HA claims a 2nd port on a distinct Access Switch (preferring a different rack/power feed).
        /// </summary>
        public static MsrAccessFabricSummary EvaluateAccessSwitching(
            MsrAccessSwitchNode[] switches,
            int switchCount,
            MsrServerAccessInput[] servers,
            int serverCount,
            MsrServerAccessAssignment[] outAssignments)
        {
            var sum = new MsrAccessFabricSummary();

            for (int s = 0; s < switchCount; s++)
            {
                switches[s].AssignedPorts = 0;
                switches[s].AttachedServerCount = 0;
                switches[s].OversubscribedPorts = 0;
                switches[s].LiveUplinkTrafficGbps = 0f;
                switches[s].UplinkLatencyMs = 0f;
                switches[s].IsUplinkSaturated = false;

                if (switches[s].IsOnline && switches[s].TotalPorts > 0)
                {
                    sum.OnlineAccessSwitchCount++;
                    if (switches[s].IsStarterChassis) sum.StarterAccessCount++;
                    else sum.EnterpriseAccessCount++;
                    sum.TotalServerPorts += switches[s].TotalPorts;
                    sum.TotalUplinkGbps += switches[s].UplinkGbps;
                }
            }

            for (int i = 0; i < serverCount; i++)
            {
                MsrServerAccessInput srv = servers[i];
                var asn = new MsrServerAccessAssignment { UnitRefId = srv.UnitRefId };

                if (sum.OnlineAccessSwitchCount == 0)
                {
                    sum.UnattachedServers++;
                    if (outAssignments != null && i < outAssignments.Length) outAssignments[i] = asn;
                    continue;
                }

                // Step 1: Primary Access Switch selection
                int primIdx = SelectPrimarySwitch(switches, switchCount, in srv);
                if (primIdx < 0)
                {
                    sum.UnattachedServers++;
                    if (outAssignments != null && i < outAssignments.Length) outAssignments[i] = asn;
                    continue;
                }

                switches[primIdx].AssignedPorts++;
                switches[primIdx].AttachedServerCount++;
                bool primOver = switches[primIdx].AssignedPorts > switches[primIdx].TotalPorts;
                if (primOver)
                {
                    switches[primIdx].OversubscribedPorts++;
                    sum.OversubscribedPorts++;
                }

                asn.PrimarySwitchRefId = switches[primIdx].UnitRefId;
                asn.HasConnectivity = true;
                asn.IsSameRackSwitch = srv.RackRefId != 0L && switches[primIdx].RackRefId == srv.RackRefId;
                asn.IsPortOversubscribed = primOver;
                sum.AttachedServers++;
                sum.UsedServerPorts++;
                if (asn.IsSameRackSwitch) sum.SameRackAttachedServers++;

                // Step 2: Optional Dual-Homed HA Secondary Access Switch
                if (srv.DualHomedRequested)
                {
                    int secIdx = SelectSecondarySwitch(switches, switchCount, primIdx);
                    if (secIdx >= 0)
                    {
                        switches[secIdx].AssignedPorts++;
                        bool secOver = switches[secIdx].AssignedPorts > switches[secIdx].TotalPorts;
                        if (secOver)
                        {
                            switches[secIdx].OversubscribedPorts++;
                            sum.OversubscribedPorts++;
                            asn.IsPortOversubscribed = true;
                        }
                        asn.SecondarySwitchRefId = switches[secIdx].UnitRefId;
                        asn.IsDualHomedActive = true;
                        sum.UsedServerPorts++;
                        sum.DualHomedActiveCount++;
                    }
                    else
                    {
                        asn.IsDualHomedDegraded = true;
                        sum.DualHomedDegradedCount++;
                    }
                }

                if (outAssignments != null && i < outAssignments.Length)
                    outAssignments[i] = asn;
            }

            if (serverCount > 0 && sum.OnlineAccessSwitchCount == 0)
                sum.Health = MsrPipelineStageHealth.Fault;
            else if (sum.AnyPortShortfall)
                sum.Health = MsrPipelineStageHealth.Saturated;
            else if (sum.DualHomedDegradedCount > 0)
                sum.Health = MsrPipelineStageHealth.Degraded;
            else if (sum.OnlineAccessSwitchCount == 0)
                sum.Health = MsrPipelineStageHealth.None;
            else if (sum.EnterpriseAccessCount == 0 && sum.StarterAccessCount > 0)
                sum.Health = MsrPipelineStageHealth.SpofWarn;
            else
                sum.Health = MsrPipelineStageHealth.Healthy;

            return sum;
        }

        private static int SelectPrimarySwitch(MsrAccessSwitchNode[] switches, int count, in MsrServerAccessInput srv)
        {
            // 1. Explicit pin if online & has ports
            if (srv.PinnedSwitchRefId != 0L)
            {
                for (int s = 0; s < count; s++)
                {
                    if (switches[s].IsOnline && switches[s].TotalPorts > 0 && switches[s].UnitRefId == srv.PinnedSwitchRefId)
                        return s;
                }
            }

            // 2. Same-rack switch with free port (least utilization, tie-break lowest UnitRefId)
            int bestSameRack = -1;
            float bestSameRackUtil = float.MaxValue;
            if (srv.RackRefId != 0L)
            {
                for (int s = 0; s < count; s++)
                {
                    if (!switches[s].IsOnline || switches[s].TotalPorts <= 0) continue;
                    if (switches[s].RackRefId != srv.RackRefId) continue;
                    if (switches[s].AssignedPorts >= switches[s].TotalPorts) continue;

                    float util = (float)switches[s].AssignedPorts / switches[s].TotalPorts;
                    if (bestSameRack < 0 || util < bestSameRackUtil - 0.0001f ||
                        (Math.Abs(util - bestSameRackUtil) <= 0.0001f && switches[s].UnitRefId < switches[bestSameRack].UnitRefId))
                    {
                        bestSameRack = s;
                        bestSameRackUtil = util;
                    }
                }
                if (bestSameRack >= 0) return bestSameRack;
            }

            // 3. Least-loaded EoR switch with free port
            int bestFree = -1;
            float bestFreeUtil = float.MaxValue;
            for (int s = 0; s < count; s++)
            {
                if (!switches[s].IsOnline || switches[s].TotalPorts <= 0) continue;
                if (switches[s].AssignedPorts >= switches[s].TotalPorts) continue;

                float util = (float)switches[s].AssignedPorts / switches[s].TotalPorts;
                if (bestFree < 0 || util < bestFreeUtil - 0.0001f ||
                    (Math.Abs(util - bestFreeUtil) <= 0.0001f && switches[s].UnitRefId < switches[bestFree].UnitRefId))
                {
                    bestFree = s;
                    bestFreeUtil = util;
                }
            }
            if (bestFree >= 0) return bestFree;

            // 4. All full -> fallback to least-oversubscribed switch
            int bestOver = -1;
            float bestOverUtil = float.MaxValue;
            for (int s = 0; s < count; s++)
            {
                if (!switches[s].IsOnline || switches[s].TotalPorts <= 0) continue;
                float util = (float)switches[s].AssignedPorts / switches[s].TotalPorts;
                if (bestOver < 0 || util < bestOverUtil - 0.0001f ||
                    (Math.Abs(util - bestOverUtil) <= 0.0001f && switches[s].UnitRefId < switches[bestOver].UnitRefId))
                {
                    bestOver = s;
                    bestOverUtil = util;
                }
            }
            return bestOver;
        }

        private static int SelectSecondarySwitch(MsrAccessSwitchNode[] switches, int count, int primaryIdx)
        {
            long primId = switches[primaryIdx].UnitRefId;
            long primRack = switches[primaryIdx].RackRefId;
            int primFeed = switches[primaryIdx].PowerFeedIndex;

            int bestIdx = -1;
            int bestTierScore = -1; // Higher = better fault-domain isolation (3: diff rack+feed, 2: diff rack, 1: diff switch)
            float bestUtil = float.MaxValue;

            for (int s = 0; s < count; s++)
            {
                if (s == primaryIdx) continue;
                if (!switches[s].IsOnline || switches[s].TotalPorts <= 0) continue;
                if (switches[s].UnitRefId == primId) continue;

                bool hasFree = switches[s].AssignedPorts < switches[s].TotalPorts;
                int score = hasFree ? 10 : 0;
                if (primRack != 0L && switches[s].RackRefId != primRack)
                {
                    score += 2;
                    if (primFeed > 0 && switches[s].PowerFeedIndex > 0 && switches[s].PowerFeedIndex != primFeed)
                        score += 1;
                }

                float util = (float)switches[s].AssignedPorts / switches[s].TotalPorts;
                if (score > bestTierScore ||
                    (score == bestTierScore && util < bestUtil - 0.0001f) ||
                    (score == bestTierScore && Math.Abs(util - bestUtil) <= 0.0001f && bestIdx >= 0 && switches[s].UnitRefId < switches[bestIdx].UnitRefId))
                {
                    bestIdx = s;
                    bestTierScore = score;
                    bestUtil = util;
                }
            }
            return bestIdx;
        }

        /// <summary>
        /// Evaluates Layer 4 Spine-Leaf Core Switch requirements, Active/Active trunking, SPOF/HA,
        /// and Starter Direct-Link Bypass (0 Core Switches needed on small Starter/1-Access setups).
        /// </summary>
        public static MsrCoreFabricSummary EvaluateCoreBackbone(
            MsrCoreSwitchNode[] cores,
            int coreCount,
            int onlineEnterpriseAccessCount,
            int onlineStarterChassisCount,
            int populatedBladeEnclosureCount,
            int onlineEnterpriseFirewallCount,
            float crossSwitchAndNorthSouthGbps)
        {
            var sum = new MsrCoreFabricSummary
            {
                TotalCoreSwitches = coreCount,
                LiveBackplaneTrafficGbps = Math.Max(0f, crossSwitchAndNorthSouthGbps)
            };

            long firstRack = 0L;
            int firstFeed = 0;
            bool multiRack = false;
            bool multiFeed = false;

            for (int i = 0; i < coreCount; i++)
            {
                if (!cores[i].IsOnline || cores[i].TrunkPorts <= 0) continue;
                sum.OnlineCoreSwitches++;
                sum.TotalTrunkPorts += cores[i].TrunkPorts;
                sum.TotalBackplaneGbps += cores[i].BackplaneGbps;

                if (cores[i].RackRefId != 0L)
                {
                    if (firstRack == 0L) firstRack = cores[i].RackRefId;
                    else if (cores[i].RackRefId != firstRack) multiRack = true;
                }
                if (cores[i].PowerFeedIndex > 0)
                {
                    if (firstFeed == 0) firstFeed = cores[i].PowerFeedIndex;
                    else if (cores[i].PowerFeedIndex != firstFeed) multiFeed = true;
                }
            }

            sum.DistinctCoreRacks = sum.OnlineCoreSwitches == 0 ? 0 : (multiRack ? 2 : 1);
            sum.DistinctCorePowerFeeds = sum.OnlineCoreSwitches == 0 ? 0 : (multiFeed ? 2 : (firstFeed > 0 ? 1 : 0));

            // Pure legacy Starter-Chassis-only networks stay in Starter Direct-Link Bypass (0 broken saves!)
            bool pureStarterOnly = onlineEnterpriseAccessCount == 0 &&
                                   onlineEnterpriseFirewallCount == 0 &&
                                   coreCount == 0 &&
                                   onlineStarterChassisCount > 0;

            bool scaleOutNeedsCore = !pureStarterOnly &&
                                     (onlineEnterpriseAccessCount >= 2 ||
                                      onlineEnterpriseFirewallCount >= 2 ||
                                      (populatedBladeEnclosureCount > 0 && onlineEnterpriseAccessCount >= 1) ||
                                      populatedBladeEnclosureCount >= 2);

            sum.NeedsCoreSwitch = scaleOutNeedsCore;
            sum.StarterDirectLinkBypass = !scaleOutNeedsCore && sum.OnlineCoreSwitches == 0;
            sum.CoreRequiredMissing = scaleOutNeedsCore && sum.OnlineCoreSwitches == 0;

            // Every enterprise Access Switch, populated 4U Blade Enclosure, and enterprise Firewall consumes 1 primary trunk
            sum.PrimaryTrunkDemand = onlineEnterpriseAccessCount + populatedBladeEnclosureCount + onlineEnterpriseFirewallCount;
            sum.DesiredHaTrunkDemand = sum.OnlineCoreSwitches >= 2 ? sum.PrimaryTrunkDemand * 2 : sum.PrimaryTrunkDemand;

            if (sum.OnlineCoreSwitches > 0)
            {
                sum.TrunkShortfall = sum.PrimaryTrunkDemand > sum.TotalTrunkPorts;
                if (sum.OnlineCoreSwitches >= 2 && sum.TotalTrunkPorts >= sum.DesiredHaTrunkDemand)
                {
                    sum.UsedTrunkPorts = sum.DesiredHaTrunkDemand;
                    sum.DualSpineTrunksActive = true;
                }
                else
                {
                    sum.UsedTrunkPorts = sum.PrimaryTrunkDemand;
                    sum.DualSpineTrunksActive = false;
                }

                sum.CoreSpof = sum.NeedsCoreSwitch && sum.OnlineCoreSwitches == 1;
                sum.CoreHaActive = sum.OnlineCoreSwitches >= 2 && sum.DualSpineTrunksActive && multiRack;

                if (sum.TotalBackplaneGbps > 0.01f)
                {
                    float rawUtil = sum.LiveBackplaneTrafficGbps / sum.TotalBackplaneGbps;
                    sum.BackplaneUtilization01 = rawUtil > 1f ? 1f : rawUtil;
                    sum.BackplaneSaturated = rawUtil > 1.005f;
                    sum.FabricLatencyMs = ComputeFabricLatencyMs(sum.LiveBackplaneTrafficGbps, sum.TotalBackplaneGbps);
                }
            }

            if (sum.CoreRequiredMissing || sum.TrunkShortfall)
                sum.Health = MsrPipelineStageHealth.Fault;
            else if (sum.BackplaneSaturated)
                sum.Health = MsrPipelineStageHealth.Saturated;
            else if (sum.FabricLatencyMs > 0.5f)
                sum.Health = MsrPipelineStageHealth.Degraded;
            else if (sum.StarterDirectLinkBypass)
                sum.Health = MsrPipelineStageHealth.None;
            else if (sum.CoreSpof || (sum.OnlineCoreSwitches >= 2 && !sum.CoreHaActive))
                sum.Health = MsrPipelineStageHealth.SpofWarn;
            else
                sum.Health = MsrPipelineStageHealth.Healthy;

            return sum;
        }

        /// <summary>
        /// Evaluates Layer 3 Shared Firewalls (excluding Dedicated 1:1 Enclave appliances from the site's
        /// shared Wireless/PIN air-gap check!) plus Active/Standby HA Pair status and inspection throttling.
        /// </summary>
        public static MsrFirewallFabricSummary EvaluateSharedFirewalls(
            MsrFirewallNode[] firewalls,
            int firewallCount,
            float sharedNorthSouthWanGbps,
            float sharedEncryptedOrTunnelGbps)
        {
            var sum = new MsrFirewallFabricSummary
            {
                TotalFirewalls = firewallCount,
                SharedWanThrottleScale = 1.0f,
                SharedCryptoOverheadMult = 1.40f
            };

            int hardenedShared = 0;
            float weightedOverhead = 0f;
            long firstRack = 0L;
            int firstFeed = 0;
            bool multiRack = false;
            bool multiFeed = false;

            for (int i = 0; i < firewallCount; i++)
            {
                MsrFirewallNode fw = firewalls[i];
                if (fw.IsDedicated)
                {
                    if (fw.IsOperational)
                    {
                        sum.OnlineDedicatedFirewalls++;
                        if (fw.BoundContractId <= 0)
                            sum.IdleDedicatedFirewalls++;
                    }
                    continue;
                }

                if (!fw.IsOperational) continue;

                sum.OnlineSharedFirewalls++;
                sum.SharedInspectedGbps += fw.InspectedGbps;
                sum.SharedMaxVlans += fw.MaxVlans;
                sum.SharedMaxTunnels += fw.MaxTunnels;
                weightedOverhead += fw.CryptoOverheadMult * fw.InspectedGbps;

                if (fw.IsHardenedL2)
                    hardenedShared++;

                if (fw.RackRefId != 0L)
                {
                    if (firstRack == 0L) firstRack = fw.RackRefId;
                    else if (fw.RackRefId != firstRack) multiRack = true;
                }
                if (fw.PowerFeedIndex > 0)
                {
                    if (firstFeed == 0) firstFeed = fw.PowerFeedIndex;
                    else if (fw.PowerFeedIndex != firstFeed) multiFeed = true;
                }
            }

            sum.DistinctSharedRacks = sum.OnlineSharedFirewalls == 0 ? 0 : (multiRack ? 2 : 1);
            sum.DistinctSharedPowerFeeds = sum.OnlineSharedFirewalls == 0 ? 0 : (multiFeed ? 2 : (firstFeed > 0 ? 1 : 0));
            sum.SharedFirewallHaActive = sum.OnlineSharedFirewalls >= 2 && multiRack;
            sum.SharedFirewallSpof = sum.OnlineSharedFirewalls == 1;

            if (sum.SharedInspectedGbps > 0.01f)
                sum.SharedCryptoOverheadMult = weightedOverhead / sum.SharedInspectedGbps;

            if (sum.OnlineSharedFirewalls <= 0)
            {
                sum.SharedSecurityLevel = MsrSecurityLevel.AirGappedUnprotected;
                sum.SharedBridgedAirGapBroken = false;
            }
            else if (hardenedShared == sum.OnlineSharedFirewalls)
            {
                sum.SharedSecurityLevel = MsrSecurityLevel.HardenedBlackBox;
                sum.SharedBridgedAirGapBroken = false;
            }
            else
            {
                sum.SharedSecurityLevel = MsrSecurityLevel.EncryptedPerimeter;
                sum.SharedBridgedAirGapBroken = hardenedShared > 0 && hardenedShared < sum.OnlineSharedFirewalls;
            }

            if (sum.OnlineSharedFirewalls > 0 && sharedNorthSouthWanGbps > 0.001f)
            {
                EvaluateFirewallInspection(
                    sharedNorthSouthWanGbps,
                    sharedEncryptedOrTunnelGbps,
                    sum.SharedInspectedGbps,
                    sum.SharedCryptoOverheadMult,
                    out sum.SharedLiveLoadGbps,
                    out sum.SharedUtilization01,
                    out sum.SharedInspectionLatencyMs,
                    out sum.SharedWanThrottleScale);
                sum.SharedInspectionSaturated = sum.SharedWanThrottleScale < 0.999f;
            }

            if (sum.OnlineSharedFirewalls == 0 && sum.OnlineDedicatedFirewalls == 0)
                sum.Health = MsrPipelineStageHealth.None;
            else if (sum.SharedInspectionSaturated)
                sum.Health = MsrPipelineStageHealth.Saturated;
            else if (sum.SharedInspectionLatencyMs > 0.5f || sum.SharedBridgedAirGapBroken)
                sum.Health = MsrPipelineStageHealth.Degraded;
            else if (sum.SharedFirewallSpof)
                sum.Health = MsrPipelineStageHealth.SpofWarn;
            else
                sum.Health = MsrPipelineStageHealth.Healthy;

            return sum;
        }
    }
}
