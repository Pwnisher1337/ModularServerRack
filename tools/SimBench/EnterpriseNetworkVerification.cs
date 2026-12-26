using System;
using System.Text;
using ModularServerRack.Simulation;

namespace ModularServerRack.SimBench
{
    /// <summary>
    /// Pure-C# verification suite for Phase 2B's 5-Layer Enterprise Networking &amp; Security physics:
    ///   1. Per-tier WAN + Satellite Dish cumulative waterfall (anti-padding &amp; down-tier fallback)
    ///   2. Layer 5 Access Switching (same-rack priority, pinning, Dual-Homed HA, oversubscription &amp; uplink latency)
    ///   3. Layer 4 Spine-Leaf Core Backbone (Starter Direct-Link Bypass, scale-out triggers, SPOF/HA, dual-spine trunks)
    ///   4. Layer 3 Shared vs. Dedicated Firewalls (inspection latency/throttle, crypto overhead, Per-Enclave Black-Box L2)
    ///   5. CON| wire-codec persistence &amp; pre-Phase-2 V7 Legacy Grace backward compatibility
    ///   6. Zero-GC (0 B/tick) steady-state invariant over 1,000 full 5-layer evaluations
    /// </summary>
    internal static class EnterpriseNetworkVerification
    {
        public static bool Run()
        {
            Console.WriteLine("====================================================================================");
            Console.WriteLine(" 5-Layer Enterprise Networking & Security Physics Verification (Phase 2B)");
            Console.WriteLine("====================================================================================");

            int passed = 0;
            int failed = 0;

            void Check(bool cond, string label)
            {
                if (cond)
                {
                    passed++;
                    Console.WriteLine($"  [PASS] {label}");
                }
                else
                {
                    failed++;
                    Console.WriteLine($"  [FAIL] {label}");
                }
            }

            // =========================================================================
            // 1. Per-Tier WAN + Satellite Dish Cumulative Waterfall
            // =========================================================================
            {
                // 1a. Anti-padding exploit: 1x T4 (80G) + 10x T1 (10G) cards vs 2x 50G LEO (100G) dishes
                // T4 traffic must be capped at 80G (not 90G!), while T1 total is 90G.
                MsrTieredWanResult antiPad = MsrNetworkFabricMath.ComputeTieredWanCapacity(
                    cardT1: 10f, cardT2: 0f, cardT3: 0f, cardT4: 80f,
                    dishT1: 0f, dishT2: 0f, dishT3: 0f, dishT4: 100f,
                    enforceDishes: true);

                Check(Math.Abs(antiPad.EffectiveAtLeastT4 - 80f) < 0.01f &&
                      Math.Abs(antiPad.EffectiveAtLeastT3 - 80f) < 0.01f &&
                      Math.Abs(antiPad.EffectiveAtLeastT2 - 80f) < 0.01f &&
                      Math.Abs(antiPad.EffectiveAtLeastT1 - 90f) < 0.01f &&
                      antiPad.BestEffectiveTier == 4,
                    $"1a. Anti-padding waterfall: 1xT4(80G)+10xT1(10G) on 100G LEO -> T4={antiPad.EffectiveAtLeastT4:F0}G, T1={antiPad.EffectiveAtLeastT1:F0}G");

                // 1b. Graceful down-tier fallback: 1x T4 (80G) card on 1x 25G GEO (T2) dish -> 25G @ T2, 0G @ T3/T4
                MsrTieredWanResult downTier = MsrNetworkFabricMath.ComputeTieredWanCapacity(
                    cardT1: 0f, cardT2: 0f, cardT3: 0f, cardT4: 80f,
                    dishT1: 0f, dishT2: 25f, dishT3: 0f, dishT4: 0f,
                    enforceDishes: true);

                Check(downTier.EffectiveAtLeastT4 == 0f &&
                      downTier.EffectiveAtLeastT3 == 0f &&
                      Math.Abs(downTier.EffectiveAtLeastT2 - 25f) < 0.01f &&
                      Math.Abs(downTier.EffectiveAtLeastT1 - 25f) < 0.01f &&
                      downTier.BestEffectiveTier == 2,
                    $"1b. Graceful down-tier fallback: 80G T4 card on 25G GEO dish -> T4=0G, T2={downTier.EffectiveAtLeastT2:F0}G (Best T{downTier.BestEffectiveTier})");

                // 1c. Dish faster than WAN card: 1x T1 (1G) card on 50G LEO (T4) dish -> 1G @ T1 only
                MsrTieredWanResult cardLimited = MsrNetworkFabricMath.ComputeTieredWanCapacity(
                    cardT1: 1f, cardT2: 0f, cardT3: 0f, cardT4: 0f,
                    dishT1: 0f, dishT2: 0f, dishT3: 0f, dishT4: 50f,
                    enforceDishes: true);

                Check(cardLimited.EffectiveAtLeastT4 == 0f &&
                      cardLimited.EffectiveAtLeastT2 == 0f &&
                      Math.Abs(cardLimited.EffectiveAtLeastT1 - 1f) < 0.01f &&
                      cardLimited.BestEffectiveTier == 1,
                    $"1c. Card-tier ceiling: 1G T1 card on 50G LEO dish -> T1={cardLimited.EffectiveAtLeastT1:F0}G, T2..T4=0G");

                // 1d. MonitorOnly bypass (enforceDishes = false) + end-to-end AggregateSiteWanWithDishes overload
                MsrTieredWanResult monitorBypass = MsrNetworkFabricMath.ComputeTieredWanCapacity(
                    cardT1: 5f, cardT2: 20f, cardT3: 0f, cardT4: 80f,
                    dishT1: 0f, dishT2: 0f, dishT3: 0f, dishT4: 0f,
                    enforceDishes: false);

                var dishEvals = new MsrSatelliteDishEval[2];
                dishEvals[0] = new MsrSatelliteDishEval
                {
                    LockedRelay = MsrSatelliteRelayId.LeoA1,
                    LinkState = MsrSatelliteLinkState.Locked,
                    EffectiveTier = 4,
                    RatedBandwidthGbps = 50f,
                    EffectiveBandwidthGbps = 50f,
                    Signal01 = 1f,
                    JitterMs = 0f
                };
                dishEvals[1] = new MsrSatelliteDishEval
                {
                    LockedRelay = MsrSatelliteRelayId.GeoAlpha,
                    LinkState = MsrSatelliteLinkState.Locked,
                    EffectiveTier = 2,
                    RatedBandwidthGbps = 25f,
                    EffectiveBandwidthGbps = 25f,
                    Signal01 = 1f,
                    JitterMs = 0f
                };

                MsrSiteSatelliteSummary siteSat = MsrSatelliteOrbitalMath.AggregateSiteWanWithDishes(
                    MsrSatelliteDishMode.Enforced,
                    wanCardT1Gbps: 5f, wanCardT2Gbps: 10f, wanCardT3Gbps: 0f, wanCardT4Gbps: 80f,
                    hasExistingActiveContracts: true, siteEverHadClaimedDish: true,
                    envPropagation01: 1f, isStormActive: false,
                    dishEvals, dishEvals.Length);

                // Cards: T4=80, T2+=90, T1+=95; Dishes: T4=50, T2+=75, T1+=75 -> T4=50, T3=50, T2=75, T1=75
                Check(Math.Abs(monitorBypass.EffectiveAtLeastT4 - 80f) < 0.01f &&
                      Math.Abs(monitorBypass.EffectiveAtLeastT2 - 100f) < 0.01f &&
                      Math.Abs(monitorBypass.EffectiveAtLeastT1 - 105f) < 0.01f &&
                      Math.Abs(siteSat.TieredWan.EffectiveAtLeastT4 - 50f) < 0.01f &&
                      Math.Abs(siteSat.TieredWan.EffectiveAtLeastT2 - 75f) < 0.01f &&
                      Math.Abs(siteSat.EffectiveWanBandwidthGbps - 75f) < 0.01f &&
                      siteSat.EffectiveWanTier == 4,
                    $"1d. MonitorOnly bypass & AggregateSiteWanWithDishes tiered merge (T4={siteSat.TieredWan.EffectiveAtLeastT4:F0}G, T2={siteSat.TieredWan.EffectiveAtLeastT2:F0}G)");
            }

            // =========================================================================
            // 2. Layer 5 Access Switching (Same-Rack, Pinning, Dual-Homed HA, Oversub)
            // =========================================================================
            {
                var sw = new MsrAccessSwitchNode[2];
                sw[0] = new MsrAccessSwitchNode { UnitRefId = 101, RackRefId = 10, PowerFeedIndex = 1, TotalPorts = 12, UplinkGbps = 40f, IsOnline = true };
                sw[1] = new MsrAccessSwitchNode { UnitRefId = 102, RackRefId = 20, PowerFeedIndex = 2, TotalPorts = 12, UplinkGbps = 40f, IsOnline = true };

                var srvs = new MsrServerAccessInput[4];
                // Server 0 in Rack 10 -> auto same-rack to sw 101
                srvs[0] = new MsrServerAccessInput { UnitRefId = 1001, RackRefId = 10, PinnedSwitchRefId = 0, DualHomedRequested = false, IsOnline = true };
                // Server 1 in Rack 20 -> auto same-rack to sw 102
                srvs[1] = new MsrServerAccessInput { UnitRefId = 1002, RackRefId = 20, PinnedSwitchRefId = 0, DualHomedRequested = false, IsOnline = true };
                // Server 2 in Rack 10 explicitly pinned to sw 102
                srvs[2] = new MsrServerAccessInput { UnitRefId = 1003, RackRefId = 10, PinnedSwitchRefId = 102, DualHomedRequested = false, IsOnline = true };
                // Server 3 in Rack 10 requesting Dual-Homed HA -> primary sw 101 + secondary sw 102
                srvs[3] = new MsrServerAccessInput { UnitRefId = 1004, RackRefId = 10, PinnedSwitchRefId = 0, DualHomedRequested = true, IsOnline = true };

                var asn = new MsrServerAccessAssignment[4];
                MsrAccessFabricSummary acc = MsrNetworkFabricMath.EvaluateAccessSwitching(sw, 2, srvs, 4, asn);

                Check(acc.Health == MsrPipelineStageHealth.Healthy &&
                      acc.AttachedServers == 4 && acc.UsedServerPorts == 5 &&
                      asn[0].PrimarySwitchRefId == 101 && asn[0].IsSameRackSwitch &&
                      asn[1].PrimarySwitchRefId == 102 && asn[1].IsSameRackSwitch &&
                      asn[2].PrimarySwitchRefId == 102 && !asn[2].IsSameRackSwitch &&
                      asn[3].PrimarySwitchRefId == 101 && asn[3].SecondarySwitchRefId == 102 &&
                      asn[3].IsDualHomedActive && !asn[3].IsDualHomedDegraded &&
                      acc.DualHomedActiveCount == 1,
                    $"2a. Access same-rack priority, explicit pinning & Dual-Homed HA ({acc.UsedServerPorts}/{acc.TotalServerPorts} ports, HA={acc.DualHomedActiveCount})");

                // 2b. Switch 102 goes offline -> pinned Server 2 falls back to sw 101, Dual-Homed Server 3 degrades cleanly
                sw[1].IsOnline = false;
                MsrAccessFabricSummary accFail = MsrNetworkFabricMath.EvaluateAccessSwitching(sw, 2, srvs, 4, asn);

                Check(accFail.Health == MsrPipelineStageHealth.Degraded &&
                      accFail.AttachedServers == 4 &&
                      asn[2].PrimarySwitchRefId == 101 && asn[2].HasConnectivity &&
                      asn[3].PrimarySwitchRefId == 101 && !asn[3].IsDualHomedActive && asn[3].IsDualHomedDegraded &&
                      accFail.DualHomedDegradedCount == 1,
                    $"2b. Switch failover: pinned server fallback & Dual-Homed graceful degradation (Health={accFail.Health})");

                // 2c. Port oversubscription & complete switch loss fault + Access Uplink latency curve
                sw[0].TotalPorts = 2; // 4 servers on 2 ports -> 2 oversubscribed
                MsrAccessFabricSummary accOver = MsrNetworkFabricMath.EvaluateAccessSwitching(sw, 2, srvs, 4, asn);
                sw[0].IsOnline = false;
                MsrAccessFabricSummary accFault = MsrNetworkFabricMath.EvaluateAccessSwitching(sw, 2, srvs, 4, asn);

                float lat70 = MsrNetworkFabricMath.ComputeFabricLatencyMs(28f, 40f);   // 70% -> 0 ms
                float lat75 = MsrNetworkFabricMath.ComputeFabricLatencyMs(30f, 40f);   // 75% -> 0 ms
                float lat875 = MsrNetworkFabricMath.ComputeFabricLatencyMs(35f, 40f);  // 87.5% -> 4.5 ms
                float lat100 = MsrNetworkFabricMath.ComputeFabricLatencyMs(40f, 40f);  // 100% -> 18.0 ms
                float lat150 = MsrNetworkFabricMath.ComputeFabricLatencyMs(60f, 40f);  // 150% -> 48.0 ms
                float latMax = MsrNetworkFabricMath.ComputeFabricLatencyMs(400f, 40f); // cap -> 120.0 ms

                Check(accOver.OversubscribedPorts == 2 && accOver.AnyPortShortfall && accOver.Health == MsrPipelineStageHealth.Saturated &&
                      accFault.UnattachedServers == 4 && accFault.Health == MsrPipelineStageHealth.Fault &&
                      lat70 == 0f && lat75 == 0f && Math.Abs(lat875 - 4.5f) < 0.05f &&
                      Math.Abs(lat100 - 18f) < 0.05f && Math.Abs(lat150 - 48f) < 0.05f && Math.Abs(latMax - 120f) < 0.05f,
                    $"2c. Port oversub ({accOver.OversubscribedPorts}), total switch loss fault & fabric latency curve ({lat875:F1}/{lat100:F1}/{lat150:F1}/{latMax:F0} ms)");
            }

            // =========================================================================
            // 3. Layer 4 Spine-Leaf Core Backbone
            // =========================================================================
            {
                var cores = new MsrCoreSwitchNode[2];

                // 3a. Starter Direct-Link Bypass: 1 Enterprise Access + 1 FW, AND Pure Legacy Starter-Only site (3 Starter Chassis)
                MsrCoreFabricSummary smallBypass = MsrNetworkFabricMath.EvaluateCoreBackbone(
                    cores, 0, onlineEnterpriseAccessCount: 1, onlineStarterChassisCount: 0,
                    populatedBladeEnclosureCount: 0, onlineEnterpriseFirewallCount: 1, crossSwitchAndNorthSouthGbps: 20f);
                MsrCoreFabricSummary legacyStarterBypass = MsrNetworkFabricMath.EvaluateCoreBackbone(
                    cores, 0, onlineEnterpriseAccessCount: 0, onlineStarterChassisCount: 3,
                    populatedBladeEnclosureCount: 1, onlineEnterpriseFirewallCount: 0, crossSwitchAndNorthSouthGbps: 30f);

                Check(!smallBypass.NeedsCoreSwitch && smallBypass.StarterDirectLinkBypass && !smallBypass.CoreRequiredMissing && smallBypass.Health == MsrPipelineStageHealth.None &&
                      !legacyStarterBypass.NeedsCoreSwitch && legacyStarterBypass.StarterDirectLinkBypass && !legacyStarterBypass.CoreRequiredMissing && legacyStarterBypass.Health == MsrPipelineStageHealth.None,
                    "3a. Starter Direct-Link Bypass (1 Access + 1 FW & pure Legacy Starter-only sites require 0 Core Switches)");

                // 3b. Mandatory Core scale-out triggers
                MsrCoreFabricSummary need2Acc = MsrNetworkFabricMath.EvaluateCoreBackbone(cores, 0, 2, 0, 0, 1, 20f);
                MsrCoreFabricSummary need2Fw = MsrNetworkFabricMath.EvaluateCoreBackbone(cores, 0, 1, 0, 0, 2, 20f);
                MsrCoreFabricSummary needBladeAcc = MsrNetworkFabricMath.EvaluateCoreBackbone(cores, 0, 1, 0, 1, 0, 20f);
                MsrCoreFabricSummary need2Blade = MsrNetworkFabricMath.EvaluateCoreBackbone(cores, 0, 0, 0, 2, 0, 20f);

                Check(need2Acc.CoreRequiredMissing && need2Acc.Health == MsrPipelineStageHealth.Fault &&
                      need2Fw.CoreRequiredMissing && need2Fw.Health == MsrPipelineStageHealth.Fault &&
                      needBladeAcc.CoreRequiredMissing && needBladeAcc.Health == MsrPipelineStageHealth.Fault &&
                      need2Blade.CoreRequiredMissing && need2Blade.Health == MsrPipelineStageHealth.Fault,
                    "3b. Core Switch scale-out rules enforced (2+ Access, 2+ FW, Blade+Access, 2+ Blades)");

                // 3c. Single Core SPOF + Trunk shortfall check
                cores[0] = new MsrCoreSwitchNode { UnitRefId = 201, RackRefId = 10, PowerFeedIndex = 1, TrunkPorts = 8, BackplaneGbps = 160f, IsOnline = true };
                MsrCoreFabricSummary singleCore = MsrNetworkFabricMath.EvaluateCoreBackbone(cores, 1, 3, 0, 1, 2, 80f);
                MsrCoreFabricSummary trunkShort = MsrNetworkFabricMath.EvaluateCoreBackbone(cores, 1, 6, 0, 2, 2, 80f); // demand = 10 > 8

                Check(singleCore.CoreSpof && !singleCore.CoreHaActive && !singleCore.TrunkShortfall &&
                      singleCore.UsedTrunkPorts == 6 && singleCore.Health == MsrPipelineStageHealth.SpofWarn &&
                      trunkShort.TrunkShortfall && trunkShort.Health == MsrPipelineStageHealth.Fault,
                    $"3c. Single Core SPOF ({singleCore.UsedTrunkPorts}/{singleCore.TotalTrunkPorts} trunks) & Trunk shortfall fault");

                // 3d. Dual-Spine Active/Active HA across 2 racks/feeds + >75% Degraded + >100% Saturated
                cores[1] = new MsrCoreSwitchNode { UnitRefId = 202, RackRefId = 20, PowerFeedIndex = 2, TrunkPorts = 8, BackplaneGbps = 160f, IsOnline = true };
                MsrCoreFabricSummary dualHaHealthy = MsrNetworkFabricMath.EvaluateCoreBackbone(cores, 2, 3, 0, 1, 2, 160f); // 50% of 320G, demand 6 -> 12 HA trunks <= 16
                MsrCoreFabricSummary dualHaDegraded = MsrNetworkFabricMath.EvaluateCoreBackbone(cores, 2, 3, 0, 1, 2, 288f); // 90% of 320G
                MsrCoreFabricSummary dualHaSaturated = MsrNetworkFabricMath.EvaluateCoreBackbone(cores, 2, 3, 0, 1, 2, 360f); // 112.5% of 320G

                Check(dualHaHealthy.CoreHaActive && dualHaHealthy.DualSpineTrunksActive && !dualHaHealthy.CoreSpof &&
                      dualHaHealthy.UsedTrunkPorts == 12 && Math.Abs(dualHaHealthy.TotalBackplaneGbps - 320f) < 0.01f &&
                      dualHaHealthy.Health == MsrPipelineStageHealth.Healthy &&
                      dualHaDegraded.Health == MsrPipelineStageHealth.Degraded && dualHaDegraded.FabricLatencyMs > 5f &&
                      dualHaSaturated.BackplaneSaturated && dualHaSaturated.Health == MsrPipelineStageHealth.Saturated,
                    $"3d. Dual-Spine Core HA (320G, 12/16 HA trunks), Degraded ({dualHaDegraded.FabricLatencyMs:F1} ms) & Saturated ({dualHaSaturated.FabricLatencyMs:F1} ms)");
            }

            // =========================================================================
            // 4. Layer 3 Shared vs. Dedicated Firewalls & Per-Enclave Black-Box L2
            // =========================================================================
            {
                // 4a. Inspection throughput & crypto overhead physics
                MsrNetworkFabricMath.EvaluateFirewallInspection(
                    rawNorthSouthGbps: 20f, encryptedOrTunnelGbps: 10f, inspectedCapacityGbps: 40f, cryptoOverheadMult: 1.40f,
                    out float effLoad, out float util01, out float latMs, out float throttle);
                // Plain 10G + Enc 10G * 1.40 = 24G -> 60% util -> 0 ms, 1.0x throttle
                MsrNetworkFabricMath.EvaluateFirewallInspection(
                    rawNorthSouthGbps: 30f, encryptedOrTunnelGbps: 20f, inspectedCapacityGbps: 40f, cryptoOverheadMult: 1.30f,
                    out float effHigh, out _, out float latHigh, out float thHigh);
                // Plain 10G + Enc 20G * 1.30 = 36G -> 90% util -> smooth latency, no throttle
                MsrNetworkFabricMath.EvaluateFirewallInspection(
                    rawNorthSouthGbps: 50f, encryptedOrTunnelGbps: 50f, inspectedCapacityGbps: 40f, cryptoOverheadMult: 1.20f,
                    out float effSat, out _, out float latSat, out float thSat);
                // 50G * 1.20 = 60G on 40G cap -> throttle = 40/60 = 0.6667, lat = 22 + 0.5*55 = 49.5 ms

                Check(Math.Abs(effLoad - 24f) < 0.01f && Math.Abs(util01 - 0.60f) < 0.01f && latMs == 0f && throttle == 1f &&
                      Math.Abs(effHigh - 36f) < 0.01f && latHigh > 7f && latHigh < 9f && thHigh == 1f &&
                      Math.Abs(effSat - 60f) < 0.01f && Math.Abs(thSat - (40f / 60f)) < 0.01f && Math.Abs(latSat - 49.5f) < 0.1f,
                    $"4a. Firewall inspection & crypto overhead (60%={latMs:F1}ms, 90%={latHigh:F1}ms, 150%={latSat:F1}ms / {thSat:P0} WAN)");

                // 4b. Per-Enclave Black-Box L2 Isolation:
                // 2 Shared Firewalls across 2 racks (PIN ON, Wireless ON -> EncryptedPerimeter, HA Active)
                // + 1 Dedicated Bound Black-Box Firewall (PIN ON, Wireless OFF -> IsHardenedL2 == true)
                // + 1 Dedicated Idle Firewall (PIN ON, Wireless OFF -> IdleDedicatedFirewalls == 1)
                var fws = new MsrFirewallNode[4];
                fws[0] = new MsrFirewallNode { UnitRefId = 301, RackRefId = 10, PowerFeedIndex = 1, InspectedGbps = 50f, MaxVlans = 8, MaxTunnels = 2, CryptoOverheadMult = 1.20f, BestTier = 3, IsOnline = true, HasInstalledModule = true, HasPin = true, WirelessEnabled = true, IsDedicated = false };
                fws[1] = new MsrFirewallNode { UnitRefId = 302, RackRefId = 20, PowerFeedIndex = 2, InspectedGbps = 50f, MaxVlans = 8, MaxTunnels = 2, CryptoOverheadMult = 1.20f, BestTier = 3, IsOnline = true, HasInstalledModule = true, HasPin = true, WirelessEnabled = true, IsDedicated = false };
                fws[2] = new MsrFirewallNode { UnitRefId = 303, RackRefId = 10, PowerFeedIndex = 1, InspectedGbps = 120f, MaxVlans = 16, MaxTunnels = 4, CryptoOverheadMult = 1.10f, BestTier = 4, IsOnline = true, HasInstalledModule = true, HasPin = true, WirelessEnabled = false, IsDedicated = true, BoundContractId = 77 };
                fws[3] = new MsrFirewallNode { UnitRefId = 304, RackRefId = 20, PowerFeedIndex = 2, InspectedGbps = 50f, MaxVlans = 8, MaxTunnels = 2, CryptoOverheadMult = 1.20f, BestTier = 3, IsOnline = true, HasInstalledModule = true, HasPin = true, WirelessEnabled = false, IsDedicated = true, BoundContractId = 0 };

                MsrFirewallFabricSummary fwSum = MsrNetworkFabricMath.EvaluateSharedFirewalls(fws, 4, sharedNorthSouthWanGbps: 40f, sharedEncryptedOrTunnelGbps: 10f);

                Check(fwSum.OnlineSharedFirewalls == 2 && fwSum.SharedFirewallHaActive && !fwSum.SharedFirewallSpof &&
                      Math.Abs(fwSum.SharedInspectedGbps - 100f) < 0.01f && fwSum.SharedMaxVlans == 16 && fwSum.SharedMaxTunnels == 4 &&
                      fwSum.OnlineDedicatedFirewalls == 2 && fwSum.IdleDedicatedFirewalls == 1 &&
                      fws[2].IsHardenedL2 &&
                      fwSum.SharedSecurityLevel == MsrSecurityLevel.EncryptedPerimeter &&
                      !fwSum.SharedBridgedAirGapBroken &&
                      fwSum.Health == MsrPipelineStageHealth.Healthy,
                    $"4b. Per-Enclave Black-Box L2 (Dedicated L2 isolated without breaking Shared Wireless HA; Shared={fwSum.SharedInspectedGbps:F0}G, Ded={fwSum.OnlineDedicatedFirewalls}/{fwSum.IdleDedicatedFirewalls} idle)");

                // 4c. VIP Dedicated Firewall requirement matrix
                bool reqMatrixOk =
                    MsrNetworkFabricMath.DoesContractRequireDedicatedFirewall(MsrHostingPathKind.BlackBoxDefense, 1, MsrContractSize.Low, true) &&
                    MsrNetworkFabricMath.DoesContractRequireDedicatedFirewall(MsrHostingPathKind.CloudVms, 2, MsrContractSize.DedicatedGroup, false) &&
                    MsrNetworkFabricMath.DoesContractRequireDedicatedFirewall(MsrHostingPathKind.FinancialTrading, 3, MsrContractSize.Medium, false) &&
                    MsrNetworkFabricMath.DoesContractRequireDedicatedFirewall(MsrHostingPathKind.FinancialTrading, 4, MsrContractSize.High, false) &&
                    !MsrNetworkFabricMath.DoesContractRequireDedicatedFirewall(MsrHostingPathKind.FinancialTrading, 2, MsrContractSize.Medium, false) &&
                    !MsrNetworkFabricMath.DoesContractRequireDedicatedFirewall(MsrHostingPathKind.CloudVms, 4, MsrContractSize.High, false);

                Check(reqMatrixOk, "4c. VIP Dedicated Firewall requirement matrix (BlackBox, DedicatedGroup, HFT T3-T4 = true; SaaS/T2 HFT = false)");
            }

            // =========================================================================
            // 5. CON| Wire-Codec Persistence & Pre-Phase-2 V7 Legacy Grace Migration
            // =========================================================================
            {
                var sb = new StringBuilder(512);
                var srcCon = new MsrActiveContract
                {
                    ContractId = 42,
                    ClientName = "Helios Defense",
                    Title = "Black-Box Enclave",
                    VmPrefix = "bbx",
                    Path = MsrHostingPathKind.BlackBoxDefense,
                    Mode = MsrWorkloadMode.SlaContinuous,
                    Tier = 3,
                    Size = MsrContractSize.Medium,
                    GroupName = "Vault",
                    AnchorRackRefId = 9001L,
                    RequiresPinFirewall = true,
                    RequiresBlackBoxL2 = true,
                    DedicatedFirewallRefId = 88776655L,
                    IsLegacyNetworkGrace = false,
                    Phase = MsrContractPhase.Running,
                    SlaHealth = 99.5f
                };

                MsrTelemetryWireCodec.AppendContractLine(sb, srcCon);
                string line = sb.ToString().Trim();
                string[] parts = line.Split('|');
                bool parsedOk = MsrTelemetryWireCodec.TryParseContractLine(parts, isPreV4Save: false, isPreV6Save: false, out MsrActiveContract rt);

                // Simulate a pre-Phase-2 V7 save (exact 96 columns, before cols 96 & 97 existed)
                string[] legacyParts = new string[96];
                Array.Copy(parts, 0, legacyParts, 0, 96);
                bool legacyOk = MsrTelemetryWireCodec.TryParseContractLine(legacyParts, isPreV4Save: false, isPreV6Save: false, out MsrActiveContract legacyRt);

                Check(parsedOk && rt != null &&
                      rt.DedicatedFirewallRefId == 88776655L && !rt.IsLegacyNetworkGrace && rt.RequiresDedicatedFirewall &&
                      legacyOk && legacyRt != null &&
                      legacyRt.DedicatedFirewallRefId == 0L && legacyRt.IsLegacyNetworkGrace,
                    $"5. CON| wire-codec round-trip (DedFW={rt?.DedicatedFirewallRefId}, Grace={rt?.IsLegacyNetworkGrace}) & pre-Phase-2 V7 Legacy Grace migration (Grace={legacyRt?.IsLegacyNetworkGrace})");
            }

            // =========================================================================
            // 6. Zero-GC Steady-State Check (0 B/tick over 1,000 full 5-layer ticks)
            // =========================================================================
            {
                var sw = new MsrAccessSwitchNode[4];
                for (int i = 0; i < sw.Length; i++)
                    sw[i] = new MsrAccessSwitchNode { UnitRefId = 100 + i, RackRefId = 10 + i, PowerFeedIndex = 1 + (i & 1), TotalPorts = 24, UplinkGbps = 80f, IsOnline = true };

                var srvs = new MsrServerAccessInput[32];
                for (int i = 0; i < srvs.Length; i++)
                    srvs[i] = new MsrServerAccessInput { UnitRefId = 1000 + i, RackRefId = 10 + (i % 4), PinnedSwitchRefId = (i % 7 == 0) ? 101 : 0, DualHomedRequested = (i % 4 == 0), IsOnline = true };

                var asn = new MsrServerAccessAssignment[32];
                var cores = new MsrCoreSwitchNode[2];
                cores[0] = new MsrCoreSwitchNode { UnitRefId = 201, RackRefId = 10, PowerFeedIndex = 1, TrunkPorts = 16, BackplaneGbps = 320f, IsOnline = true };
                cores[1] = new MsrCoreSwitchNode { UnitRefId = 202, RackRefId = 11, PowerFeedIndex = 2, TrunkPorts = 16, BackplaneGbps = 320f, IsOnline = true };

                var fws = new MsrFirewallNode[3];
                fws[0] = new MsrFirewallNode { UnitRefId = 301, RackRefId = 10, PowerFeedIndex = 1, InspectedGbps = 50f, MaxVlans = 8, MaxTunnels = 2, CryptoOverheadMult = 1.20f, BestTier = 3, IsOnline = true, HasInstalledModule = true, HasPin = true, WirelessEnabled = true };
                fws[1] = new MsrFirewallNode { UnitRefId = 302, RackRefId = 11, PowerFeedIndex = 2, InspectedGbps = 50f, MaxVlans = 8, MaxTunnels = 2, CryptoOverheadMult = 1.20f, BestTier = 3, IsOnline = true, HasInstalledModule = true, HasPin = true, WirelessEnabled = true };
                fws[2] = new MsrFirewallNode { UnitRefId = 303, RackRefId = 12, PowerFeedIndex = 1, InspectedGbps = 120f, MaxVlans = 16, MaxTunnels = 4, CryptoOverheadMult = 1.10f, BestTier = 4, IsOnline = true, HasInstalledModule = true, HasPin = true, WirelessEnabled = false, IsDedicated = true, BoundContractId = 1 };

                // Warm up JIT
                for (int w = 0; w < 20; w++)
                {
                    _ = MsrNetworkFabricMath.ComputeTieredWanCapacity(5f, 20f, 40f, 80f, 0f, 25f, 50f, 100f, true);
                    _ = MsrNetworkFabricMath.EvaluateAccessSwitching(sw, sw.Length, srvs, srvs.Length, asn);
                    _ = MsrNetworkFabricMath.EvaluateCoreBackbone(cores, cores.Length, 4, 0, 2, 3, 210f);
                    _ = MsrNetworkFabricMath.EvaluateSharedFirewalls(fws, fws.Length, 70f, 25f);
                }

                long gc0 = GC.GetAllocatedBytesForCurrentThread();
                float sink = 0f;
                for (int iter = 0; iter < 1000; iter++)
                {
                    MsrTieredWanResult tw = MsrNetworkFabricMath.ComputeTieredWanCapacity(5f, 20f, 40f, 80f, 0f, 25f, 50f, 100f, true);
                    MsrAccessFabricSummary a = MsrNetworkFabricMath.EvaluateAccessSwitching(sw, sw.Length, srvs, srvs.Length, asn);
                    MsrCoreFabricSummary c = MsrNetworkFabricMath.EvaluateCoreBackbone(cores, cores.Length, a.EnterpriseAccessCount, 0, 2, 3, 210f);
                    MsrFirewallFabricSummary f = MsrNetworkFabricMath.EvaluateSharedFirewalls(fws, fws.Length, 70f, 25f);
                    MsrNetworkFabricMath.EvaluateFirewallInspection(60f, 60f, 120f, 1.10f, out _, out _, out float dedLat, out _);
                    sink += tw.EffectiveAtLeastT4 + c.FabricLatencyMs + f.SharedInspectionLatencyMs + dedLat;
                }
                long gcDelta = GC.GetAllocatedBytesForCurrentThread() - gc0;
                Check(gcDelta == 0L && sink >= 0f, $"6. 1,000-tick full 5-Layer Enterprise Fabric evaluation allocated {gcDelta} B (0 B/tick)");
            }

            // =========================================================================
            // 7. Regression Guards: Firewall Anti-Oscillation, Transfer+VM Accounting & 0-Cap Throttle
            // =========================================================================
            {
                var fab = new MsrSiteEnterpriseFabric();
                bool steadyAllTicks = true;
                float lastSharedTh = 1f;
                float lastDedTh = 1f;
                for (int t = 0; t < 10; t++)
                {
                    fab.ResetForTick();
                    fab.AddFirewall(new MsrFirewallNode
                    {
                        UnitRefId = 401, RackRefId = 1, PowerFeedIndex = 1,
                        InspectedGbps = 15f, MaxVlans = 8, MaxTunnels = 2, CryptoOverheadMult = 1.0f,
                        BestTier = 2, IsOnline = true, HasInstalledModule = true, HasPin = true, WirelessEnabled = true
                    });
                    fab.AddFirewall(new MsrFirewallNode
                    {
                        UnitRefId = 402, RackRefId = 2, PowerFeedIndex = 2,
                        InspectedGbps = 10f, MaxVlans = 8, MaxTunnels = 2, CryptoOverheadMult = 1.0f,
                        BestTier = 2, IsOnline = true, HasInstalledModule = true, HasPin = true, WirelessEnabled = false,
                        IsDedicated = true, BoundContractId = 7
                    });
                    // Simulate Pass 2 feeding unthrottled offered demand (30G shared, 20G ded) while delivered LiveWan is throttled
                    float deliveredShared = 30f * fab.PrevSharedFirewallWanThrottle;
                    fab.GetPrevDedicatedFirewallPhysics(402, out _, out float prevDedTh);
                    float deliveredDed = 20f * prevDedTh;

                    fab.NorthSouthSharedWanGbps += 30f;
                    fab.RecordDedicatedFirewallTraffic(402, 20f, encrypted: false);
                    fab.FinalizeLiveTrafficPhysics(deliveredShared + deliveredDed, 0f);

                    lastSharedTh = fab.Firewall.SharedWanThrottleScale;
                    fab.TryGetFirewallNode(402, out MsrFirewallNode dedAfter);
                    lastDedTh = dedAfter.WanThrottleScale;
                    if (t >= 1 && (!fab.Firewall.SharedInspectionSaturated ||
                                   Math.Abs(fab.PrevSharedFirewallWanThrottle - 0.50f) > 0.02f ||
                                   Math.Abs(prevDedTh - 0.50f) > 0.02f ||
                                   Math.Abs(lastSharedTh - 0.50f) > 0.02f ||
                                   Math.Abs(lastDedTh - 0.50f) > 0.02f))
                    {
                        steadyAllTicks = false;
                    }
                }
                Check(steadyAllTicks,
                    $"7a. Anti-oscillation steady saturation over 10 ticks (SharedTh={lastSharedTh:F2}, DedTh={lastDedTh:F2}, no 0.5s flapping)");

                // 7b: Transfer + encrypted tunnel WAN adds on top of running Shared VM WAN (never dropped)
                fab.FullReset();
                fab.AddFirewall(new MsrFirewallNode
                {
                    UnitRefId = 501, RackRefId = 1, PowerFeedIndex = 1,
                    InspectedGbps = 50f, MaxVlans = 12, MaxTunnels = 4, CryptoOverheadMult = 1.25f,
                    BestTier = 3, IsOnline = true, HasInstalledModule = true, HasPin = true, WirelessEnabled = false
                });
                fab.NorthSouthSharedWanGbps = 10f;
                fab.TransferSharedWanGbps = 8f;
                fab.TransferSharedEncryptedGbps = 8f; // e.g. encrypted tunnel migration: 8 * 1.25 = 10G effective
                fab.FinalizeLiveTrafficPhysics(18f, 8f);
                Check(Math.Abs(fab.Firewall.SharedLiveLoadGbps - 20f) < 0.05f,
                    $"7b. Shared VM + encrypted Tunnel WAN additive inspection load (10G plain + 8G*1.25x = {fab.Firewall.SharedLiveLoadGbps:F1}G)");

                // 7c: Zero-capacity firewall preserves 0.0x throttle across ResetForTick (never falsely resets to 1.0x)
                fab.FullReset();
                fab.AddFirewall(new MsrFirewallNode
                {
                    UnitRefId = 601, RackRefId = 1, PowerFeedIndex = 1,
                    InspectedGbps = 0f, MaxVlans = 0, MaxTunnels = 0, CryptoOverheadMult = 1.40f,
                    BestTier = 1, IsOnline = true, HasInstalledModule = false, HasPin = true, WirelessEnabled = false,
                    IsDedicated = true, BoundContractId = 9
                });
                fab.RecordDedicatedFirewallTraffic(601, 5f, encrypted: true);
                fab.FinalizeLiveTrafficPhysics(5f, 5f);
                fab.ResetForTick();
                fab.GetPrevDedicatedFirewallPhysics(601, out _, out float zeroCapTh);
                Check(zeroCapTh < 0.001f,
                    $"7c. Zero-capacity Dedicated Firewall preserves 0.00x throttle across ResetForTick (got {zeroCapTh:F2})");
            }

            Console.WriteLine($"  5-Layer Network Assertions: {passed} passed, {failed} failed");
            return failed == 0;
        }
    }
}
