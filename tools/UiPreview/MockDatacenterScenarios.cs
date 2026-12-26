using System;
using System.Collections.Generic;
using ModularServerRack.Models;
using ModularServerRack.Simulation;
using ModularServerRack.UI;
using UnityEngine;

namespace ModularServerRack.UiPreview
{
    internal enum PreviewScenarioKind
    {
        MidGame_Blades_And_Labs = 0,
        Starter_Onboarding = 1,
        Faults_And_Contention = 2,
        Stress_50_Racks = 3,
        Storage_HA_And_Replication = 4
    }

    internal enum PreviewDishTargetMode : byte
    {
        TrackGeoAlpha = 0,
        TrackIgso     = 1,
        TrackLeoOdd   = 2,
        TrackLeoEven  = 3,
        TrackLeoBest  = 4,
        VanillaTrading = 5
    }

    internal sealed class PreviewMockDishSpec
    {
        public long RefId;
        public string DisplayName;
        public MsrSatelliteDishTier Tier;
        public PreviewDishTargetMode TargetMode;
        public float SettingWatts;
        public float YawOffsetDeg;
        public float AimErrorDeg;
        public bool IsOnline = true;
        public bool IsObstructed;
        public bool IsIgnoredTrading;
    }

    internal sealed class PreviewSiteSatelliteSpec
    {
        public MsrNetworkSnapshot Snapshot;
        public float RawWanCardGbps;
        public int RawWanCardTier;
        public float EnvPropagation01 = 0.96f;
        public bool IsStormActive;
        public readonly List<PreviewMockDishSpec> Dishes = new List<PreviewMockDishSpec>();
    }

    internal sealed class PreviewScenarioState
    {
        public PreviewScenarioKind Kind;
        public string Label;
        public string Description;
        public MsrPlanetPreset PlanetPreset = MsrPlanetPreset.Mars;
        public MsrNetworkSnapshot PrimarySnapshot;
        public readonly List<MsrLinkedSiteSnapshot> LinkedSites = new List<MsrLinkedSiteSnapshot>();
        public readonly List<MsrCarriedCreditCard> CarriedCards = new List<MsrCarriedCreditCard>();
        public readonly List<PreviewSiteSatelliteSpec> SiteSatellites = new List<PreviewSiteSatelliteSpec>();
        public float SimElapsedSec;
        public float SampleAccumSec;
    }

    /// <summary>
    /// Deterministic, zero-Unity mock datacenter builder feeding real production
    /// <see cref="MsrNetworkSnapshot"/>, <see cref="MsrHypervisorContext"/>,
    /// <see cref="MsrResearchEngine"/>, <see cref="MsrGlobalMarketEngine"/>, and
    /// <see cref="MsrTelemetrySampler"/> data into the production Datacenter Console UI.
    /// </summary>
    internal static class MockDatacenterScenarios
    {
        private struct PreviewFirewallMeta
        {
            public bool IsDedicated;
            public bool HasPin;
            public bool WirelessEnabled;
            public int BoundContractId;
        }

        private static long _nextRefId = 10_000L;
        private static readonly Dictionary<long, PreviewFirewallMeta> _previewFwMeta = new Dictionary<long, PreviewFirewallMeta>();

        public static string GetScenarioName(PreviewScenarioKind kind)
        {
            switch (kind)
            {
                case PreviewScenarioKind.MidGame_Blades_And_Labs: return "MidGame_Blades_And_Labs";
                case PreviewScenarioKind.Starter_Onboarding:      return "Starter_Onboarding";
                case PreviewScenarioKind.Faults_And_Contention:      return "Faults_And_Contention";
                case PreviewScenarioKind.Stress_50_Racks:            return "Stress_50_Racks";
                case PreviewScenarioKind.Storage_HA_And_Replication: return "Storage_HA_And_Replication";
                default:                                             return kind.ToString();
            }
        }

        public static bool TryParseScenario(string raw, out PreviewScenarioKind kind)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                kind = PreviewScenarioKind.MidGame_Blades_And_Labs;
                return false;
            }
            string clean = raw.Trim();
            foreach (PreviewScenarioKind k in Enum.GetValues(typeof(PreviewScenarioKind)))
            {
                if (string.Equals(k.ToString(), clean, StringComparison.OrdinalIgnoreCase) ||
                    k.ToString().IndexOf(clean, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    kind = k;
                    return true;
                }
            }
            kind = PreviewScenarioKind.MidGame_Blades_And_Labs;
            return false;
        }

        public static PreviewScenarioState LoadScenario(PreviewScenarioKind kind, MsrTelemetrySampler telemetry)
        {
            _nextRefId = 10_000L;
            _previewFwMeta.Clear();
            MsrHypervisorContext.ResetStateInternal(preservePrevLedsAndBeacon: false);
            MsrResearchEngine.ResetForNetworkSync();
            telemetry?.Clear();

            PreviewScenarioState state;
            switch (kind)
            {
                case PreviewScenarioKind.Starter_Onboarding:
                    state = BuildStarterOnboarding();
                    break;
                case PreviewScenarioKind.Faults_And_Contention:
                    state = BuildFaultsAndContention();
                    break;
                case PreviewScenarioKind.Stress_50_Racks:
                    state = BuildStress50Racks();
                    break;
                case PreviewScenarioKind.Storage_HA_And_Replication:
                    state = BuildStorageHaAndReplication();
                    break;
                default:
                    state = BuildMidGameBladesAndLabs();
                    break;
            }

            // Populate realistic live Keplerian Satellite Dishes & RF summaries for every scenario & linked site
            SeedPreviewSatellites(state);

            // Seed rolling telemetry ring buffer so charts render full rich curves on Frame 1
            if (telemetry != null && state.PrimarySnapshot != null)
            {
                SeedTelemetryHistory(state, telemetry, samples: 96);
            }

            MsrHypervisorContext.StateRevision++;
            return state;
        }

        public static void TickLivePreview(PreviewScenarioState state, MsrTelemetrySampler telemetry, float dt)
        {
            if (state == null || state.PrimarySnapshot == null || dt <= 0f) return;
            state.SimElapsedSec += dt;
            state.SampleAccumSec += dt;
            MsrHypervisorContext.SimClockSeconds += dt * 4.0;
            MsrGlobalMarketEngine.Tick(dt * 8.0f);
            UpdatePreviewSatellites(state);

            float t = state.SimElapsedSec;

            // Gently animate VM load, contract cycles, batch progress & rack watts
            for (int c = 0; c < MsrHypervisorContext.ActiveContracts.Count; c++)
            {
                MsrActiveContract ac = MsrHypervisorContext.ActiveContracts[c];
                ac.AgeSeconds += dt;
                if (ac.Mode == MsrWorkloadMode.SlaContinuous)
                {
                    ac.TermElapsedSeconds = Math.Min(ac.ContractTermSeconds, ac.TermElapsedSeconds + dt * 4f);
                    ac.CycleTimerSeconds = (ac.CycleTimerSeconds + dt) % 60f;
                }
                else if (ac.Mode == MsrWorkloadMode.BatchJob && ac.Phase == MsrContractPhase.Running)
                {
                    ac.BatchProgressUnits = Math.Min(ac.BatchTotalUnits * 0.99f, ac.BatchProgressUnits + dt * 2.5f);
                    ac.BatchDeadlineRemainingSec = Math.Max(30f, ac.BatchDeadlineRemainingSec - dt);
                }

                for (int v = 0; v < ac.Vms.Count; v++)
                {
                    MsrVmInstance vm = ac.Vms[v];
                    if (vm.Status != MsrVmStatus.Running && vm.Status != MsrVmStatus.Degraded) continue;
                    float wave = 0.88f + 0.14f * Mathf.Sin(t * 0.9f + v * 1.13f + c * 0.7f);
                    float baseMhz = vm.CpuCores * 1450f;
                    vm.DemandCpuMhz = baseMhz * wave;
                    vm.LiveCpuMhz = vm.Status == MsrVmStatus.Degraded ? vm.DemandCpuMhz * 0.76f : vm.DemandCpuMhz;
                    vm.LiveCpuDuty = Mathf.Clamp01(vm.LiveCpuMhz / Math.Max(1f, vm.CpuCores * 2400f));
                    if (vm.GpuCores > 0)
                    {
                        vm.DemandGpuMhz = vm.GpuCores * 1500f * wave;
                        vm.LiveGpuMhz = vm.DemandGpuMhz * (vm.IsGpuClockCapped ? 0.72f : 0.96f);
                        vm.LiveGpuDuty = Mathf.Clamp01(vm.LiveGpuMhz / Math.Max(1f, vm.GpuCores * 2200f));
                    }
                    vm.LiveWanGbps = vm.WanGbps * (0.65f + 0.25f * Mathf.Sin(t * 0.6f + v));
                    vm.LiveStorageIoGbps = vm.StorageIoGbps * (0.55f + 0.30f * Mathf.Cos(t * 0.75f + v));
                }
            }

            // Gently advance active Research RP
            MsrResearchNode activeHw = MsrResearchEngine.GetNode(MsrResearchEngine.ActiveHwNodeId);
            if (activeHw != null && activeHw.Phase == MsrResearchPhase.Computing && activeHw.LiveRpPerSec > 0f)
            {
                activeHw.ProgressRp = Math.Min(activeHw.RequiredRp * 0.98, activeHw.ProgressRp + activeHw.LiveRpPerSec * dt * 25f);
            }

            // Gently animate Stage 2 ZFS replication seeding & snapshot age in live UI Sim
            foreach (MsrZpoolReplicationState rs in MsrHypervisorContext.ZpoolReplicationStates.Values)
            {
                if (rs == null) continue;
                if (rs.IsSeeding)
                {
                    rs.SeedDoneGb += Math.Max(1.5f, rs.LastReplRateGBps) * dt * 45f;
                    if (rs.SeedDoneGb >= rs.SeedTotalGb * 0.96f)
                        rs.SeedDoneGb = rs.SeedTotalGb * 0.28f; // loop preview seeding smoothly
                }
                else if (rs.HasValidSnapshot && !rs.IsPausedStale)
                {
                    rs.SecondsSinceLastSnapshot = (rs.SecondsSinceLastSnapshot + dt) % 60f;
                }
            }

            if (state.SampleAccumSec >= 0.5f && telemetry != null)
            {
                state.SampleAccumSec = 0f;
                telemetry.RecordSample(state.PrimarySnapshot);
            }
        }

        // =====================================================================
        // SCENARIO 1: MID-GAME BLADES, LIVING R&D LABS & FEDERATED SITE
        // =====================================================================
        private static PreviewScenarioState BuildMidGameBladesAndLabs()
        {
            var state = new PreviewScenarioState
            {
                Kind = PreviewScenarioKind.MidGame_Blades_And_Labs,
                Label = "Mid-Game Blades & Living Labs",
                Description = "4 local racks (1U/2U/4U Blades), 3 clusters (COM-NOGPU, msr-01, Research-Lab), active T3 R&D Lab fleet, 4 contracts, and 1 tunneled remote site."
            };

            MsrHypervisorContext.AccountCredits = 48_650;
            MsrHypervisorContext.SimClockSeconds = 14.35 * MsrCalendarAndMarketMath.ContractDaySeconds;
            MsrHypervisorContext.OnboardingDismissed = true;
            SetReputations(420, 290, 185, 160, 240, 130, 110, 65);
            SeedMarket(worldDays: 14.35, seed: 42421, evA: 0, evB: 1);

            const long localScopeId = 1001L;
            const long remoteScopeId = 2001L;

            // Configure Site-Wide VLANs & Cluster Policies before FinalizePreviewSnapshot
            MsrSiteNetworkConfig localNetCfg = MsrHypervisorContext.GetOrCreateSiteNetworkConfig(localScopeId);
            localNetCfg.SiteNumber = 1;
            localNetCfg.CustomSiteName = "Main Hall";
            localNetCfg.UpsertVlan(10, "Fin-Pin-Enclave", MsrVlanRoutingMode.FirewallPin, MsrVlanTenancyMode.SingleClientIsolated, 60);
            localNetCfg.UpsertVlan(20, "Batch-Bulk", MsrVlanRoutingMode.PublicWan, MsrVlanTenancyMode.SharedMultiTenant, 40);
            localNetCfg.UpsertVlan(100, "Enclave-Iso", MsrVlanRoutingMode.AirGapEnclave, MsrVlanTenancyMode.SingleClientIsolated, 100);

            MsrSiteNetworkConfig remoteNetCfg = MsrHypervisorContext.GetOrCreateSiteNetworkConfig(remoteScopeId);
            remoteNetCfg.SiteNumber = 2;
            remoteNetCfg.UpsertVlan(20, "Cold-Archive", MsrVlanRoutingMode.FirewallPin, MsrVlanTenancyMode.SharedMultiTenant, 90);

            ConfigureCluster(localScopeId, "COM-NOGPU", ovc: 2, thin: 1.5f,
                MsrPlacementPolicy.Balanced, MsrClusterHaPolicy.AutoQuorum, MsrClusterDrsMode.AutoLatencyAware, MsrClusterRole.Production);
            MsrHypervisorContext.SetClusterColorIndex(localScopeId, "COM-NOGPU", 15); // Metallic Gold
            ConfigureCluster(localScopeId, "msr-01", ovc: 2, thin: 1.0f,
                MsrPlacementPolicy.Balanced, MsrClusterHaPolicy.AutoQuorum, MsrClusterDrsMode.Manual, MsrClusterRole.Production);
            ConfigureCluster(localScopeId, "Research-Lab", ovc: 2, thin: 1.0f,
                MsrPlacementPolicy.Balanced, MsrClusterHaPolicy.AutoQuorum, MsrClusterDrsMode.AutoLatencyAware, MsrClusterRole.ResearchLab);
            MsrHypervisorContext.SetClusterColorIndex(localScopeId, "Research-Lab", 0); // Blue
            ConfigureCluster(remoteScopeId, "VAULT-ENCLAVE", ovc: 1, thin: 1.0f,
                MsrPlacementPolicy.Balanced, MsrClusterHaPolicy.AutoQuorum, MsrClusterDrsMode.AutoLatencyAware, MsrClusterRole.Production);
            MsrHypervisorContext.SetClusterColorIndex(remoteScopeId, "VAULT-ENCLAVE", 12); // Metallic Obsidian

            // Build Local Site Snapshot
            var localSnap = new MsrNetworkSnapshot
            {
                NetworkName = "Main Hall",
                ScopeId = localScopeId,
                CableNetworkId = 17429L,
                SiteNumber = 1,
                CustomSiteName = "Main Hall",
                HasDataNetwork = true,
                PrimaryFirewallRackOnline = true,
                PreviewHasFirewall = true,
                PreviewSecurityNetworkId = "NET-01",
                PreviewHasPin = true,
                PreviewWirelessEnabled = true,
                PreviewHideNetworkId = false,
                SecurityLevel = MsrSecurityLevel.EncryptedPerimeter
            };
            localSnap.SdnDiagnostics.OnlineFirewallCount = 1;
            localSnap.SdnDiagnostics.ConnectedConsoleCount = 1;

            // RACK-A1 (PWR-A): Core Spine #1 + Access Leaf + WAN Edge + Shared FW #1 + Production Compute/SAN
            var rackA1 = CreateRack(localScopeId, "RACK-A1", tempC: 24.4f, ambientC: 19.2f, kpa: 101.4f, MsrThermalStatus.Nominal);
            rackA1.PaintColorIndex = 15; // Metallic Gold
            rackA1.PowerFeedIndex = 1; // PWR-A
            var accA1 = BuildAccessSwitch1U("ACC-A1-01", 11, lanTiers: new[] { 3, 2 });
            AddUnit(rackA1, accA1);
            AddUnit(rackA1, BuildWanRouter1U("WAN-EDGE-01", 10, wanTiers: new[] { 4, 3 }));
            var sanProd01 = BuildStorage2U("SAN-PROD-01", 8, "COM-NOGPU", ssdTier: 2, ssdCount: 8,
                smartHealthPcts: new byte[] { 86, 0, 82, 79, 88, 91, 99, 100 });
            sanProd01.PaintColorIndex = 15; // Metallic Gold
            AddUnit(rackA1, sanProd01);
            var srvApp01 = BuildCompute2U("SRV-APP-01", 6, "COM-NOGPU", cpuTier: 2, cpuCount: 2, ramTier: 2, ramCount: 8, gpuTier: 2, gpuCount: 2, affinity: MsrHostAffinityRole.ControlAndLatency);
            srvApp01.PaintColorIndex = 15; // Metallic Gold
            var srvApp02 = BuildCompute2U("SRV-APP-02", 4, "COM-NOGPU", cpuTier: 2, cpuCount: 2, ramTier: 2, ramCount: 8, gpuTier: 2, gpuCount: 2, affinity: MsrHostAffinityRole.DataAndDb);
            srvApp02.PaintColorIndex = 0;  // Blue
            var srvApp03 = BuildCompute2U("SRV-APP-03", 2, "COM-NOGPU", cpuTier: 2, cpuCount: 2, ramTier: 2, ramCount: 8, gpuTier: 2, gpuCount: 1, affinity: MsrHostAffinityRole.ComputeAndBatch);
            srvApp03.PaintColorIndex = 4;  // Red
            AddUnit(rackA1, srvApp01);
            AddUnit(rackA1, srvApp02);
            AddUnit(rackA1, srvApp03);
            AddUnit(rackA1, BuildCoreSwitch2U("CORE-SPINE-01", 0, lanTiers: new[] { 3, 3 }));
            FinalizeRackTotals(rackA1, loadFactor: 0.56f);
            localSnap.Racks.Add(rackA1);

            // RACK-A2 (PWR-B): Core Spine #2 (Dual-Spine HA) + Access Leaf + Shared FW HA + Dedicated Black-Box FW + 4U Blades
            var rackA2 = CreateRack(localScopeId + 1, "RACK-A2", tempC: 27.6f, ambientC: 19.8f, kpa: 101.2f, MsrThermalStatus.Nominal);
            rackA2.PaintColorIndex = 0; // Blue
            rackA2.PowerFeedIndex = 2; // PWR-B
            AddUnit(rackA2, BuildAccessSwitch1U("ACC-A2-01", 11, lanTiers: new[] { 3, 2 }));
            AddUnit(rackA2, BuildFirewallAppliance1U("FW-SHARED-02", 10, fwTiers: new[] { 3 }, isDedicated: false, hasPin: true, wirelessEnabled: true));
            var sanProd02 = BuildStorage2U("SAN-PROD-02", 8, "COM-NOGPU", ssdTier: 2, ssdCount: 7,
                smartHealthPcts: new byte[] { 92, 90, 94, 88, 91, 89, 100 });
            AddUnit(rackA2, sanProd02);
            var blEnc01 = BuildBladeEnclosure4U("4U Twin-Node Blade Enclosure", 4);
            blEnc01.PaintColorIndex = 13; // Metallic Silver
            var blRd1 = SeatBlade(blEnc01, 0, "SRV-BL-01", BladeModelKind.Heavy, "Research-Lab", cpuTier: 2, ramTier: 2, gpuTier: 0, MsrHostAffinityRole.ControlAndLatency);
            blRd1.PaintColorIndex = 0;  // Blue
            var blRd2 = SeatBlade(blEnc01, 1, "SRV-BL-02", BladeModelKind.Heavy, "Research-Lab", cpuTier: 2, ramTier: 2, gpuTier: 0, MsrHostAffinityRole.DataAndDb);
            blRd2.PaintColorIndex = 0;  // Blue
            var blRd3 = SeatBlade(blEnc01, 2, "SRV-BL-03", BladeModelKind.Heavy, "Research-Lab", cpuTier: 2, ramTier: 2, gpuTier: 0, MsrHostAffinityRole.ComputeAndBatch);
            var blRd4 = SeatBlade(blEnc01, 3, "SRV-BL-04", BladeModelKind.Heavy, "Research-Lab", cpuTier: 2, ramTier: 2, gpuTier: 0, MsrHostAffinityRole.ComputeAndBatch);
            var blRd5 = SeatBlade(blEnc01, 4, "SRV-BL-05", BladeModelKind.Gpu, "Research-Lab", cpuTier: 2, ramTier: 2, gpuTier: 2, MsrHostAffinityRole.ComputeAndBatch);
            blRd5.PaintColorIndex = 15; // Metallic Gold
            var blRd6 = SeatBlade(blEnc01, 5, "SRV-BL-06", BladeModelKind.Gpu, "Research-Lab", cpuTier: 2, ramTier: 2, gpuTier: 2, MsrHostAffinityRole.ComputeAndBatch);
            blRd6.PaintColorIndex = 14; // Metallic Bronze
            AddUnit(rackA2, blEnc01);
            AddUnit(rackA2, BuildStorage2U("SAN-RD-01", 2, "Research-Lab", ssdTier: 3, ssdCount: 8));
            AddUnit(rackA2, BuildCoreSwitch2U("CORE-SPINE-02", 0, lanTiers: new[] { 3, 3 }));
            FinalizeRackTotals(rackA2, loadFactor: 0.68f);
            localSnap.Racks.Add(rackA2);

            // RACK-B1 (PWR-A): Shared FW #1 + Dedicated Black-Box L2 FW Enclave + Second Blade Enclosure + Edge Compute/SAN
            var rackB1 = CreateRack(localScopeId + 2, "RACK-B1", tempC: 23.1f, ambientC: 19.0f, kpa: 101.5f, MsrThermalStatus.Nominal);
            rackB1.PaintColorIndex = 14; // Metallic Bronze
            rackB1.PowerFeedIndex = 1; // PWR-A
            AddUnit(rackB1, BuildFirewallAppliance1U("FW-SHARED-01", 11, fwTiers: new[] { 3 }, isDedicated: false, hasPin: true, wirelessEnabled: true));
            AddUnit(rackB1, BuildFirewallAppliance1U("FW-DED-VAULT", 10, fwTiers: new[] { 4 }, isDedicated: true, hasPin: true, wirelessEnabled: false));
            var blEnc02 = BuildBladeEnclosure4U("4U Twin-Node Blade Enclosure", 6);
            var blProd1 = SeatBlade(blEnc02, 0, "SRV-BL-07", BladeModelKind.Standard, "COM-NOGPU", cpuTier: 2, ramTier: 2, gpuTier: 0);
            var blProd2 = SeatBlade(blEnc02, 1, "SRV-BL-08", BladeModelKind.Standard, "COM-NOGPU", cpuTier: 2, ramTier: 2, gpuTier: 0);
            var blProd3 = SeatBlade(blEnc02, 2, "SRV-BL-09", BladeModelKind.Gpu, "COM-NOGPU", cpuTier: 2, ramTier: 2, gpuTier: 2);
            var blProd4 = SeatBlade(blEnc02, 3, "SRV-BL-10", BladeModelKind.Gpu, "COM-NOGPU", cpuTier: 2, ramTier: 2, gpuTier: 2);
            AddUnit(rackB1, blEnc02);
            AddUnit(rackB1, BuildStorage2U("SAN-RD-02", 4, "Research-Lab", ssdTier: 2, ssdCount: 8));
            AddUnit(rackB1, BuildStorage2U("SAN-EDGE-01", 2, "msr-01", ssdTier: 2, ssdCount: 4));
            var srvRd01 = BuildCompute2U("SRV-RD-01", 0, "Research-Lab", cpuTier: 2, cpuCount: 2, ramTier: 2, ramCount: 8, gpuTier: 2, gpuCount: 2);
            AddUnit(rackB1, srvRd01);
            FinalizeRackTotals(rackB1, loadFactor: 0.49f);
            localSnap.Racks.Add(rackB1);

            // RACK-B2 (PWR-B): Expansion Access Switch + Edge Compute + Spare Hardware
            var rackB2 = CreateRack(localScopeId + 3, "RACK-B2", tempC: 21.8f, ambientC: 19.0f, kpa: 101.5f, MsrThermalStatus.Nominal);
            rackB2.PowerFeedIndex = 2; // PWR-B
            AddUnit(rackB2, BuildAccessSwitch1U("ACC-B2-01", 11, lanTiers: new[] { 2 }));
            var srvEdge01 = BuildCompute1U("SRV-EDGE-01", 10, "msr-01", cpuTier: 2, ramTier: 2, ramCount: 4);
            srvEdge01.PaintColorIndex = 7; // Black
            AddUnit(rackB2, srvEdge01);
            var srvRd02 = BuildCompute2U("SRV-RD-02", 8, "Research-Lab", cpuTier: 2, cpuCount: 2, ramTier: 2, ramCount: 8, gpuTier: 2, gpuCount: 2);
            AddUnit(rackB2, srvRd02);
            AddUnit(rackB2, BuildCompute2U("SRV-SPARE-01", 6, "", cpuTier: 2, cpuCount: 2, ramTier: 2, ramCount: 6, gpuTier: 0, gpuCount: 0));
            AddUnit(rackB2, BuildStorage2U("SAN-SPARE-01", 4, "", ssdTier: 2, ssdCount: 4));
            AddUnit(rackB2, BuildBlanking1U("Blanking Plate", 3));
            FinalizeRackTotals(rackB2, loadFactor: 0.24f);
            localSnap.Racks.Add(rackB2);

            // Showcase Access Pinning & Dual-Homed HA in Mid-Game Scenario!
            localNetCfg.SetServerDualHomed(sanProd01.ReferenceId, true);
            localNetCfg.SetServerDualHomed(srvApp01.ReferenceId, true);
            localNetCfg.SetServerAccessPin(srvEdge01.ReferenceId, accA1.ReferenceId);

            // Build Remote Federated Site (VAULT-NORTH)
            var remoteSnap = new MsrNetworkSnapshot
            {
                NetworkName = "VAULT-NORTH",
                ScopeId = remoteScopeId,
                HasDataNetwork = true,
                PrimaryFirewallRackOnline = true,
                PreviewHasFirewall = true,
                PreviewSecurityNetworkId = "VAULT-NORTH",
                PreviewHasPin = true,
                PreviewWirelessEnabled = true,
                PreviewHideNetworkId = false,
                SecurityLevel = MsrSecurityLevel.EncryptedPerimeter
            };
            remoteSnap.SdnDiagnostics.OnlineFirewallCount = 1;

            var remRack1 = CreateRack(remoteScopeId, "VAULT-R1", tempC: 19.6f, ambientC: 17.5f, kpa: 102.0f, MsrThermalStatus.Nominal);
            AddUnit(remRack1, BuildNetwork1U("NET-VAULT-01", 11, lanTiers: new[] { 2 }, wanTiers: new[] { 2 }, hasFirewall: true));
            AddUnit(remRack1, BuildStorage2U("SAN-VAULT-01", 9, "VAULT-ENCLAVE", ssdTier: 3, ssdCount: 8));
            AddUnit(remRack1, BuildCompute2U("SRV-VLT-01", 7, "VAULT-ENCLAVE", cpuTier: 2, cpuCount: 2, ramTier: 2, ramCount: 8, gpuTier: 0, gpuCount: 0));
            AddUnit(remRack1, BuildCompute2U("SRV-VLT-02", 5, "VAULT-ENCLAVE", cpuTier: 2, cpuCount: 2, ramTier: 2, ramCount: 8, gpuTier: 0, gpuCount: 0));
            FinalizeRackTotals(remRack1, loadFactor: 0.25f);
            remoteSnap.Racks.Add(remRack1);

            var remRack2 = CreateRack(remoteScopeId + 1, "VAULT-R2", tempC: 20.1f, ambientC: 17.5f, kpa: 102.0f, MsrThermalStatus.Nominal);
            AddUnit(remRack2, BuildStorage2U("SAN-VAULT-02", 9, "VAULT-ENCLAVE", ssdTier: 3, ssdCount: 8));
            AddUnit(remRack2, BuildCompute2U("SRV-VLT-03", 7, "VAULT-ENCLAVE", cpuTier: 2, cpuCount: 2, ramTier: 2, ramCount: 8, gpuTier: 0, gpuCount: 0));
            FinalizeRackTotals(remRack2, loadFactor: 0.20f);
            remoteSnap.Racks.Add(remRack2);

            // Populate Active Contracts
            var c1 = AddSlaContract(
                id: 1, client: "SolHarvest AgriCorp", title: "Hydroponics Sensor Mesh", prefix: "solh-9cf",
                path: MsrHostingPathKind.CloudVms, tier: 2, size: MsrContractSize.Low, diurnal: MsrDiurnalProfile.DayPeak,
                groupName: "COM-NOGPU", anchorRackId: rackA1.ReferenceId, vlanId: 1,
                termDays: 14, elapsedDays: 6.2f, payoutCrHr: 540, lockedMkt: 1.08f, slaHealth: 100f, extraSanTb: 6f,
                reqPin: false, reqL2: false, strict: false,
                new[]
                {
                    MakeVm("solh-9cf-gw-01",   2,  4, 0,  0, 0.5f, 0.25f, 0.30f, srvApp01, rackA1, 0.52f, delayMs: 0.9f),
                    MakeVm("solh-9cf-ing-01",  6, 12, 0,  0, 2.5f, 0.90f, 0.70f, srvApp01, rackA1, 0.64f, delayMs: 1.2f),
                    MakeVm("solh-9cf-tsdb-01", 6, 24, 0,  0, 5.0f, 1.40f, 0.35f, srvApp02, rackA1, 0.71f, delayMs: 1.8f),
                    MakeVm("solh-9cf-alrt-01", 2,  4, 0,  0, 0.5f, 0.20f, 0.15f, srvApp01, rackA1, 0.38f, delayMs: 0.8f),
                    MakeVm("solh-9cf-ing-02",  6, 12, 0,  0, 2.5f, 0.85f, 0.65f, blProd1,  rackB1, 0.58f, delayMs: 1.4f),
                });
            c1.MinVms = 4; c1.MaxVms = 9; c1.MaxExtraStorageTb = 16f;
            c1.PendingOrder = new MsrChangeOrder
            {
                OrderId = 41,
                DeltaVms = 2,
                DeltaExtraStorageTb = 4f,
                DeltaPayoutPerCycle = 145,
                ExpiresInSeconds = 195f,
                TotalWindowSeconds = 300f,
                Reason = "Greenhouse Sector 4 expansion — telemetry ingest spike"
            };

            var c2 = AddSlaContract(
                id: 2, client: "Ceres Orbital Exchange", title: "Low-Latency Clearing Feed", prefix: "cerx-4a",
                path: MsrHostingPathKind.FinancialTrading, tier: 2, size: MsrContractSize.Low, diurnal: MsrDiurnalProfile.AlwaysOn,
                groupName: "COM-NOGPU", anchorRackId: rackA1.ReferenceId, vlanId: 10,
                termDays: 21, elapsedDays: 19.6f, payoutCrHr: 980, lockedMkt: 1.16f, slaHealth: 98.4f, extraSanTb: 4f,
                reqPin: true, reqL2: false, strict: true,
                new[]
                {
                    MakeVm("cerx-4a-fix-01",  4,  8, 0,  0, 1.0f, 0.50f, 0.80f, srvApp01, rackA1, 0.74f, delayMs: 1.1f, pinned: true),
                    MakeVm("cerx-4a-mtch-01", 8, 16, 0,  0, 2.0f, 1.10f, 0.95f, srvApp03, rackA1, 0.82f, delayMs: 2.3f, pinned: true),
                    MakeVm("cerx-4a-book-01", 8, 32, 0,  0, 4.0f, 1.60f, 0.40f, srvApp02, rackA1, 0.78f, delayMs: 1.9f),
                    MakeVm("cerx-4a-aud-01",  4,  8, 0,  0, 2.0f, 0.60f, 0.25f, blProd2,  rackB1, 0.45f, delayMs: 1.3f),
                });
            c2.RenewalState = MsrRenewalState.OfferPending;
            c2.RenewalProposedTermDays = 21;
            c2.RenewalProposedMarketMult = 1.21f;

            AddBatchContract(
                id: 3, client: "Tycho AeroDynamics", title: "Habitat Hull CFD Sweep", prefix: "tych-cfd",
                path: MsrHostingPathKind.ScientificSims, tier: 2, size: MsrContractSize.Low,
                groupName: "COM-NOGPU", anchorRackId: rackA1.ReferenceId, vlanId: 20,
                totalUnits: 1200f, progressUnits: 768f, deadlineRemSec: 860f, initialDeadlineSec: 1800f,
                rewardCr: 4850,
                new[]
                {
                    MakeVm("tych-cfd-ctrl-01", 4,  8,  0,  0, 1.5f, 0.50f, 0.20f, blProd2,  rackB1, 0.55f, delayMs: 1.5f),
                    MakeVm("tych-cfd-mesh-01", 8, 16, 16, 16, 4.0f, 1.20f, 0.30f, blProd3,  rackB1, 0.91f, delayMs: 2.9f),
                    MakeVm("tych-cfd-mesh-02", 8, 16, 16, 16, 4.0f, 1.20f, 0.30f, blProd4,  rackB1, 0.89f, delayMs: 2.7f),
                    MakeVm("tych-cfd-vis-01",  4, 16,  8, 12, 2.0f, 0.80f, 0.40f, srvApp03, rackA1, 0.72f, delayMs: 2.1f),
                });

            // Seed realistic OpenZFS RAIDZ1 VDEV shelves (Resilvering + EvictedFailed + HotSpare, dual-layer >80% quota, striped ZVOLs & live move!)
            var arrProd1 = new MsrStorageArrayState
            {
                StorageRefId = sanProd01.ReferenceId,
                Mode = MsrRaidMode.Raid5,
                MemberCount = 6,
                SpareBayIndex = 7,
                EvictedFailedBayMask = (byte)(1 << 1),
                RebuildingBayIndex = 6,
                RebuildDoneGb = 110f,
                RebuildTotalGb = 240f,
                IsProactiveRebuild = false,
                LastRebuildRateGBps = 2.1f,
                UsableTb = 60f,
                RawOnlineTb = 72f,
                EffectiveIoGbps = 9.375f,
                AllocatedTb = 50.4f,
                LiveUsedTb = 34.2f,
                LiveIoGbps = 5.9f,
                ArraySanIoDelayMs = 0f,
                HostedVolumeCount = 2,
                HasMovingVolume = true,
                ActiveLogicalMembers = 5,
                ActiveLogicalFaults = 1,
                Health = MsrArrayHealth.Rebuilding,
                IsOnlineThisTick = true,
                HasTelemetryFromSync = true
            };
            arrProd1.LogicalMemberBays[0] = 0; arrProd1.LogicalMemberBays[1] = 6; arrProd1.LogicalMemberBays[2] = 2;
            arrProd1.LogicalMemberBays[3] = 3; arrProd1.LogicalMemberBays[4] = 4; arrProd1.LogicalMemberBays[5] = 5;
            for (int m = 0; m < 6; m++) arrProd1.LastKnownMemberTiers[m] = 2;
            for (int b = 0; b < 8; b++)
            {
                arrProd1.LastBayTier[b] = 2;
                arrProd1.LastBayDriveRefId[b] = b == 0 ? 3L : (b == 3 ? 11L : 100L + b);
                arrProd1.LastBaySmartPct[b] = sanProd01.Slots[b].SmartHealthPct;
                arrProd1.BayRoles[b] = b == 1 ? MsrBayRole.EvictedFailed
                                     : b == 6 ? MsrBayRole.Rebuilding
                                     : b == 7 ? MsrBayRole.HotSpare
                                     : b == 5 ? MsrBayRole.Parity
                                     : MsrBayRole.Data;
                arrProd1.LastFlushWriteGbByBay[b] = (b == 1 || b == 7) ? 0f : 4.2f;
            }
            MsrHypervisorContext.StorageArraysByRefId[sanProd01.ReferenceId] = arrProd1;

            var arrProd2 = new MsrStorageArrayState
            {
                StorageRefId = sanProd02.ReferenceId,
                Mode = MsrRaidMode.Raid5,
                MemberCount = 6,
                SpareBayIndex = 6,
                UsableTb = 60f,
                RawOnlineTb = 72f,
                EffectiveIoGbps = 12.5f,
                AllocatedTb = 28.6f,
                LiveUsedTb = 21.8f,
                LiveIoGbps = 3.4f,
                ArraySanIoDelayMs = 0f,
                HostedVolumeCount = 2,
                ActiveLogicalMembers = 6,
                ActiveLogicalFaults = 0,
                Health = MsrArrayHealth.Optimal,
                IsOnlineThisTick = true,
                HasTelemetryFromSync = true
            };
            for (int m = 0; m < 6; m++) { arrProd2.LogicalMemberBays[m] = (sbyte)m; arrProd2.LastKnownMemberTiers[m] = 2; }
            for (int b = 0; b < 7; b++)
            {
                arrProd2.LastBayTier[b] = 2;
                arrProd2.LastBayDriveRefId[b] = 200L + b;
                arrProd2.LastBaySmartPct[b] = sanProd02.Slots[b].SmartHealthPct;
                arrProd2.BayRoles[b] = b == 6 ? MsrBayRole.HotSpare : (b == 5 ? MsrBayRole.Parity : MsrBayRole.Data);
            }
            MsrHypervisorContext.StorageArraysByRefId[sanProd02.ReferenceId] = arrProd2;

            c1.VolumeExtents.Add(new MsrVolumeExtent { StorageRefId = sanProd01.ReferenceId, BayMask = 0xFF, ShareWeight = 0.60f });
            c1.VolumeExtents.Add(new MsrVolumeExtent { StorageRefId = sanProd02.ReferenceId, BayMask = 0xFF, ShareWeight = 0.40f });
            c2.VolumeExtents.Add(new MsrVolumeExtent
            {
                StorageRefId = sanProd01.ReferenceId,
                BayMask = 0xFF,
                ShareWeight = 1f,
                MovingToStorageRefId = sanProd02.ReferenceId,
                MovingToBayMask = 0xFF,
                MoveDoneGb = 78f,
                MoveTotalGb = 140f,
                LastMoveRateGBps = 3.2f
            });
            MsrActiveContract cBatchSeed = MsrHypervisorContext.FindActiveContract(3);
            if (cBatchSeed != null)
                cBatchSeed.VolumeExtents.Add(new MsrVolumeExtent { StorageRefId = sanProd02.ReferenceId, BayMask = 0xFF, ShareWeight = 1f });

            AddSlaContract(
                id: 4, client: "Europa Deep Relay", title: "Cryo Telemetry Archive", prefix: "eurp-sto",
                path: MsrHostingPathKind.ColdStorage, tier: 1, size: MsrContractSize.Low, diurnal: MsrDiurnalProfile.OffPeak,
                groupName: "msr-01", anchorRackId: rackA1.ReferenceId, vlanId: 1,
                termDays: 10, elapsedDays: 3.1f, payoutCrHr: 290, lockedMkt: 1.02f, slaHealth: 100f, extraSanTb: 14f,
                reqPin: false, reqL2: false, strict: false,
                new[]
                {
                    MakeVm("eurp-sto-idx-01",  2,  8, 0, 0, 4.0f, 0.90f, 0.45f, srvEdge01, rackA1, 0.44f, delayMs: 1.2f),
                    MakeVm("eurp-sto-arch-01", 4, 12, 0, 0, 8.0f, 1.20f, 0.65f, srvEdge01, rackA1, 0.51f, delayMs: 1.6f),
                    MakeVm("eurp-sto-scrub-01",2,  4, 0, 0, 2.0f, 0.50f, 0.15f, srvEdge01, rackA1, 0.33f, delayMs: 1.1f),
                });

            // Living R&D Labs: 8 nodes unlocked, SiliconT3 actively computing (Funded), BladeHeavyT3 Verifying
            UnlockNodes(
                MsrResearchNodeId.SiliconCpuT2,
                MsrResearchNodeId.SiliconGpuT2,
                MsrResearchNodeId.BladesT2,
                MsrResearchNodeId.BladeGpuT2,
                MsrResearchNodeId.StorageT2,
                MsrResearchNodeId.NetworkT2,
                MsrResearchNodeId.AutoDrs,
                MsrResearchNodeId.SanDedupT2);

            MsrResearchEngine.SetPreviewActiveNodes(MsrResearchNodeId.SiliconT3, MsrResearchNodeId.None, labWanCapPct: 30);

            MsrResearchNode silT3 = MsrResearchEngine.GetNode(MsrResearchNodeId.SiliconT3);
            silT3.Phase = MsrResearchPhase.Computing;
            silT3.FundingTier = MsrResearchFundingTier.Funded;
            silT3.PaidGrantCredits = MsrResearchEngine.ComputeGrantCost(silT3, MsrResearchFundingTier.Funded);
            silT3.DownloadDoneGb = silT3.DownloadDatasetGb;
            silT3.ProgressRp = silT3.RequiredRp * 0.42;
            silT3.AccumulatedStorageTb = silT3.EffectiveStorageTb * 0.42f;
            silT3.CleanScaleSampleSec = 1800f;
            silT3.CleanScaleWeightedSum = 1800f * 0.94f;
            silT3.LiveRpPerSec = 3120f;
            silT3.CoreFleetTotal = 6;
            silT3.CoreFleetRunning = 6;
            silT3.SweepWorkerCount = 1;
            silT3.AvgLabHostDelayMs = 3.4f;
            silT3.CtrlDbAvgDelayMs = 1.9f;
            silT3.ClockCappedVmCount = 0;
            silT3.ContendedVmCount = 0;
            silT3.PhaseStatusNote = "Stage 2/3 · Core Lab Fleet + 2 Sweep Workers active (Clean Scale 94%)";
            silT3.ScaleOutAdvice = "Add +1 GPU Compute host or 4U G1 Blade to launch 2 queued rd-gpu sweep VMs (+28% RP/s).";
            silT3.QueuedVms.Add(new MsrResearchQueuedVm
            {
                Name = "rd-silt3-gpu-03",
                RoleKind = MsrResearchRoleKind.GpuAccel,
                CpuCores = 8, RamGb = 32, GpuCores = 16, GpuVramGb = 24,
                MissingReason = "Needs 16 free pGPU + 24 GB VRAM on an R&D Lab host"
            });
            silT3.QueuedVms.Add(new MsrResearchQueuedVm
            {
                Name = "rd-silt3-sim-04",
                RoleKind = MsrResearchRoleKind.CpuSim,
                CpuCores = 16, RamGb = 32, GpuCores = 0, GpuVramGb = 0,
                MissingReason = "Waiting for additional R&D Lab compute headroom to keep host delay < 8 ms"
            });

            MsrResearchNode bldH2 = MsrResearchEngine.GetNode(MsrResearchNodeId.BladeHeavyT3);
            bldH2.Phase = MsrResearchPhase.Verifying;
            bldH2.FundingTier = MsrResearchFundingTier.Standard;
            bldH2.DownloadDoneGb = bldH2.DownloadDatasetGb;
            bldH2.ProgressRp = bldH2.RequiredRp;
            bldH2.UploadDoneGb = bldH2.UploadTelemetryGb;
            bldH2.VerificationDoneSec = bldH2.EffectiveVerifySeconds * 0.68f;
            bldH2.PhaseStatusNote = "Orbital Certification Lab validating tandem dual-socket thermal envelope";

            // Register Living R&D Lab VMs
            RegisterRdVm(localScopeId, "Research-Lab", silT3, "rd-silt3-ctrl-01", MsrResearchRoleKind.Control,  true,  false, 4, 16,  0,  0, blRd1, rackA2, 260f, 1.4f);
            RegisterRdVm(localScopeId, "Research-Lab", silT3, "rd-silt3-db-01",   MsrResearchRoleKind.Database, true,  false, 8, 48,  0,  0, blRd2, rackA2, 340f, 2.2f);
            RegisterRdVm(localScopeId, "Research-Lab", silT3, "rd-silt3-sim-01",  MsrResearchRoleKind.CpuSim,   true,  false, 16, 48, 0,  0, blRd3, rackA2, 520f, 3.8f);
            RegisterRdVm(localScopeId, "Research-Lab", silT3, "rd-silt3-sim-02",  MsrResearchRoleKind.CpuSim,   true,  false, 16, 48, 0,  0, blRd4, rackA2, 510f, 3.6f);
            RegisterRdVm(localScopeId, "Research-Lab", silT3, "rd-silt3-gpu-01",  MsrResearchRoleKind.GpuAccel, true,  false, 8, 32, 16, 24, blRd5, rackA2, 590f, 4.1f);
            RegisterRdVm(localScopeId, "Research-Lab", silT3, "rd-silt3-gpu-02",  MsrResearchRoleKind.GpuAccel, true,  false, 8, 32, 16, 24, blRd6, rackA2, 570f, 4.0f);
            RegisterRdVm(localScopeId, "Research-Lab", silT3, "rd-silt3-swp-01",  MsrResearchRoleKind.CpuSim,   false, true,  12, 32, 16, 24, srvRd01, rackA2, 330f, 2.6f);

            MsrResearchEngine.BeginTickTelemetry();
            MsrResearchEngine.AddWorldRdWanGBps(0.95f);
            MsrResearchEngine.RdStorageUsedByGroup[MsrHypervisorEngine.MakeScopedGroupKey(localScopeId, "Research-Lab")] = silT3.AccumulatedStorageTb;
            MsrResearchEngine.RecordGroupContribution(localScopeId, new MsrGroupRdTelemetry
            {
                ScopeId = localScopeId,
                SiteName = "MSR-CORE-01",
                GroupName = "Research-Lab",
                RdEnabled = true,
                RpPerSec = 3120f,
                Efficiency = 0.94f,
                FreeCpuCores = 84,
                FreeRamGb = 640,
                FreeGpuCores = 48,
                FreeGpuMhz = 105_600f,
                FreeStorageTb = 352f,
                PhysicalStorageTb = 352f,
                FreeStorageIoGbps = 68f,
                ReservedRdStorageTb = silT3.AccumulatedStorageTb,
                RunningVmCount = 7,
                QueuedVmCount = 2,
                AvgDelayMs = 3.4f,
                StatusNote = "Active Lab Fleet (6 Core + 1 Sweep · 2 Queued)"
            });

            // Sync per-host telemetry maps & finalize snapshots
            SyncHostTelemetryFromVms();

            // Seed wired Landing Pads, Commissioned Routes, active Freight Shuttle & Agrizero Qualification Trial
            localSnap.LandingPads.Add(new MsrLandingPadSnapshot
            {
                PadCenterRefId = 8801L,
                PadName = "Hangar Pad Alpha",
                IsPowered = true,
                HasPadError = false,
                IsCompleted = true,
                MaxPadSize = MsrPadSizeTier.Medium,
                HasTaxiThreshold = true,
                IsStormBlocked = false,
                HangarControlEnabled = true,
                IsBreathableHangar = true,
                PressureKpa = 101.4f,
                TemperatureC = 21.2f,
                OxygenKpa = 21.3f,
                ToxinsKpa = 0f,
                AtmosphereNote = "Breathable OK (101 kPa · 21°C · 21 kPa O2)",
                StandardVendingCount = 1,
                StandardFreeSlots = 74,
                StandardTotalSlots = 100,
                RefrigeratedVendingCount = 1,
                RefrigeratedFreeSlots = 88,
                RefrigeratedTotalSlots = 100,
                HasGasConnector = true,
                PadPipePressureKpa = 12400f,
                ActiveMsrDeliveryId = 1,
                BusyReason = "MSR Freight #1 (ExMin)"
            });
            localSnap.LandingPads.Add(new MsrLandingPadSnapshot
            {
                PadCenterRefId = 8802L,
                PadName = "Pad Beta (Outdoor)",
                IsPowered = true,
                HasPadError = false,
                IsCompleted = true,
                MaxPadSize = MsrPadSizeTier.Small,
                HasTaxiThreshold = false,
                IsStormBlocked = false,
                HangarControlEnabled = false,
                IsBreathableHangar = false,
                PressureKpa = 0f,
                TemperatureC = -68f,
                OxygenKpa = 0f,
                ToxinsKpa = 0f,
                AtmosphereNote = "Vacuum (unpressurized pad)",
                StandardVendingCount = 1,
                StandardFreeSlots = 92,
                StandardTotalSlots = 100,
                RefrigeratedVendingCount = 0,
                RefrigeratedFreeSlots = 0,
                RefrigeratedTotalSlots = 0,
                HasGasConnector = false,
                PadPipePressureKpa = 0f
            });

            var mockShuttle = new MsrFreightDelivery
            {
                DeliveryId = 1,
                NetworkScopeId = localScopeId,
                PadCenterRefId = 8801L,
                PadName = "Hangar Pad Alpha",
                RouteId = "exmin_rare",
                FactionName = "ExMin",
                ShuttleType = Assets.Scripts.ShuttleType.Medium,
                HoldForClearance = true,
                Phase = MsrFreightDeliveryPhase.HoldingOrbit,
                TransitTotalSec = 75f,
                TransitRemainingSec = 0f,
                StatusNote = "Holding in orbit — depressurize & open hangar door, then Clear to Land (or Activate = 1)",
                TotalCostCr = 4125
            };
            mockShuttle.Lines.Add(new MsrFreightManifestLine { ItemId = "exm_cobalt", DisplayName = "Cobalt Ore", OrderedUnits = 150, DeliveredUnits = 0, PricePerUnitCr = 18 });
            mockShuttle.Lines.Add(new MsrFreightManifestLine { ItemId = "exm_gold", DisplayName = "Gold Ore", OrderedUnits = 158, DeliveredUnits = 0, PricePerUnitCr = 9 });

            MsrTradingEngine.SeedPreviewState(
                new[] { "recurso_ores", "exmin_rare", "tksys_logistics" },
                activeDelivery: mockShuttle);

            MsrNetworkSnapshot.FinalizePreviewSnapshot(localSnap);
            MsrNetworkSnapshot.FinalizePreviewSnapshot(remoteSnap);

            state.PrimarySnapshot = localSnap;
            state.LinkedSites.Add(new MsrLinkedSiteSnapshot
            {
                ScopeId = remoteScopeId,
                SiteName = "VAULT-NORTH",
                Tunnel = new MsrSiteTunnelRecord { FirewallARefId = 9901, EpochA = 1, FirewallBRefId = 9902, EpochB = 1, CreatedOrder = 1 },
                TunnelStatus = MsrTunnelStatus.UpEncryptedL1,
                TunnelReason = "UP — Encrypted L1 <-> L1 WAN Tunnel (5 Gbps)",
                Snapshot = remoteSnap
            });

            SeedOffersAndHistory();
            SeedMockCreditCards(state.CarriedCards, 18_500, 0);
            return state;
        }

        // =====================================================================
        // SCENARIO 2: STARTER ONBOARDING (DAY 1 COMMISSIONING CHECKLIST)
        // =====================================================================
        private static PreviewScenarioState BuildStarterOnboarding()
        {
            var state = new PreviewScenarioState
            {
                Kind = PreviewScenarioKind.Starter_Onboarding,
                Label = "Starter Onboarding",
                Description = "Single T1 starter rack with unassigned servers, 0 clusters, 0 contracts — tests Commissioning Checklist & Offer readiness."
            };

            MsrHypervisorContext.AccountCredits = 1_250;
            MsrHypervisorContext.SimClockSeconds = 0.4 * MsrCalendarAndMarketMath.ContractDaySeconds;
            MsrHypervisorContext.OnboardingDismissed = false;
            SetReputations(0, 0, 0, 0, 0, 0, 0, 0);
            SeedMarket(worldDays: 0.4, seed: 10101, evA: -1, evB: -1);

            const long scopeId = 3001L;
            var snap = new MsrNetworkSnapshot
            {
                NetworkName = "OUTPOST-RACK-01",
                ScopeId = scopeId,
                HasDataNetwork = true,
                SecurityLevel = MsrSecurityLevel.AirGappedUnprotected
            };

            var rack1 = CreateRack(scopeId, "Starter Rack 01", tempC: 21.5f, ambientC: 20.0f, kpa: 101.0f, MsrThermalStatus.Nominal);
            AddUnit(rack1, BuildNetwork1U("1U Network Chassis", 11, lanTiers: new[] { 1 }, wanTiers: new[] { 1 }, hasFirewall: false));
            AddUnit(rack1, BuildCompute1U("SRV-START-01", 10, "", cpuTier: 1, ramTier: 1, ramCount: 2));
            AddUnit(rack1, BuildStorage2U("SAN-START-01", 8, "", ssdTier: 1, ssdCount: 2));
            FinalizeRackTotals(rack1, loadFactor: 0.08f);
            snap.Racks.Add(rack1);

            MsrNetworkSnapshot.FinalizePreviewSnapshot(snap);
            state.PrimarySnapshot = snap;

            SeedOffersAndHistory(includeHistory: false);
            SeedMockCreditCards(state.CarriedCards, 450);
            return state;
        }

        // =====================================================================
        // SCENARIO 3: FAULTS, CONTENTION, OVERHEAT, SPLIT-QUORUM & SLA DEBT
        // =====================================================================
        private static PreviewScenarioState BuildFaultsAndContention()
        {
            var state = new PreviewScenarioState
            {
                Kind = PreviewScenarioKind.Faults_And_Contention,
                Label = "Faults & Contention",
                Description = "Overheating rack, low-pressure halt, 42ms latency contention, T4 clock bottleneck on T1 CPU, SAN HIGH 91%, split quorum, and SLA Debt."
            };

            MsrHypervisorContext.AccountCredits = -4_250; // Triggers SLA Debt banner
            MsrHypervisorContext.SimClockSeconds = 22.8 * MsrCalendarAndMarketMath.ContractDaySeconds;
            MsrHypervisorContext.OnboardingDismissed = true;
            SetReputations(310, 210, 120, 380, 410, 90, 80, 140);
            SeedMarket(worldDays: 22.8, seed: 77711, evA: 9, evB: 2);

            const long scopeId = 4001L;
            ConfigureCluster(scopeId, "PROD-HOT", ovc: 6, thin: 2.0f,
                MsrPlacementPolicy.Consolidated, MsrClusterHaPolicy.AutoQuorum, MsrClusterDrsMode.Manual, MsrClusterRole.Production);
            ConfigureCluster(scopeId, "SPLIT-HA", ovc: 2, thin: 1.0f,
                MsrPlacementPolicy.Balanced, MsrClusterHaPolicy.AutoQuorum, MsrClusterDrsMode.Manual, MsrClusterRole.Production);

            var snap = new MsrNetworkSnapshot
            {
                NetworkName = "MARS-NOC-CRISIS",
                ScopeId = scopeId,
                HasDataNetwork = true,
                PrimaryFirewallRackOnline = true,
                PreviewHasFirewall = true,
                PreviewSecurityNetworkId = "MARS-NOC",
                PreviewHasPin = true,
                PreviewWirelessEnabled = true,
                SecurityLevel = MsrSecurityLevel.EncryptedPerimeter
            };
            snap.SdnDiagnostics.OnlineFirewallCount = 1;

            // Overheating throttling rack (2x Access Switches with 0 Core Switches -> CORE REQUIRED fault + T1 FW saturation!)
            var rackHot = CreateRack(scopeId, "RACK-HOT-01", tempC: 68.4f, ambientC: 44.2f, kpa: 92.0f, MsrThermalStatus.Throttling);
            rackHot.PerformanceScale = 0.61f;
            AddUnit(rackHot, BuildAccessSwitch1U("ACC-HOT-01", 11, lanTiers: new[] { 1 }));
            AddUnit(rackHot, BuildAccessSwitch1U("ACC-HOT-02", 10, lanTiers: new[] { 1 }));
            AddUnit(rackHot, BuildWanRouter1U("WAN-HOT-01", 9, wanTiers: new[] { 2 }));
            AddUnit(rackHot, BuildFirewallAppliance1U("FW-OVERLOAD-01", 8, fwTiers: new[] { 1 }, isDedicated: false, hasPin: true, wirelessEnabled: true));
            var sanTight01 = BuildStorage2U("SAN-TIGHT-01", 6, "PROD-HOT", ssdTier: 1, ssdCount: 7,
                smartHealthPcts: new byte[] { 88, 74, 42, 22, 12, 7, 0 }); // 6 healthy T1 = 24 TB physical + 1 failed
            AddUnit(rackHot, sanTight01);
            var srvOver = BuildCompute2U("SRV-OVERCOMMIT", 4, "PROD-HOT", cpuTier: 1, cpuCount: 2, ramTier: 2, ramCount: 8, gpuTier: 1, gpuCount: 2);
            var srvSplit1 = BuildCompute2U("SRV-HA-01", 2, "SPLIT-HA", cpuTier: 2, cpuCount: 2, ramTier: 2, ramCount: 6, gpuTier: 0, gpuCount: 0);
            AddUnit(rackHot, srvOver);
            AddUnit(rackHot, srvSplit1);
            var sanHa01 = BuildStorage2U("SAN-HA-01", 0, "SPLIT-HA", ssdTier: 2, ssdCount: 4,
                smartHealthPcts: new byte[] { 96, 82, 64, 14 });
            AddUnit(rackHot, sanHa01);
            FinalizeRackTotals(rackHot, loadFactor: 0.96f);
            snap.Racks.Add(rackHot);

            // Vacuum / depressurized halted rack causing Split-Quorum on SPLIT-HA!
            var rackVac = CreateRack(scopeId + 1, "RACK-VAC-02", tempC: 18.2f, ambientC: 12.0f, kpa: 4.2f, MsrThermalStatus.LowPressure);
            rackVac.IsLowPressureShutdown = true;
            rackVac.PerformanceScale = 0f;
            var srvSplit2 = BuildCompute2U("SRV-HA-02", 9, "SPLIT-HA", cpuTier: 2, cpuCount: 2, ramTier: 2, ramCount: 6, gpuTier: 0, gpuCount: 0);
            var srvSplit3 = BuildCompute2U("SRV-HA-03", 7, "SPLIT-HA", cpuTier: 2, cpuCount: 2, ramTier: 2, ramCount: 6, gpuTier: 0, gpuCount: 0);
            AddUnit(rackVac, srvSplit2);
            AddUnit(rackVac, srvSplit3);
            FinalizeRackTotals(rackVac, loadFactor: 0.0f);
            snap.Racks.Add(rackVac);

            // Contract 1: Strict Latency Trading on overcommitted T1 host -> 42 ms delay + Degraded!
            var cFin = AddSlaContract(
                id: 10, client: "Ganymede Quant Desk", title: "HFT Order Book Router", prefix: "gny-hft",
                path: MsrHostingPathKind.FinancialTrading, tier: 3, size: MsrContractSize.Low, diurnal: MsrDiurnalProfile.AlwaysOn,
                groupName: "PROD-HOT", anchorRackId: rackHot.ReferenceId, vlanId: 1,
                termDays: 14, elapsedDays: 9.0f, payoutCrHr: 1240, lockedMkt: 1.12f, slaHealth: 76.5f, extraSanTb: 10f,
                reqPin: true, reqL2: false, strict: true,
                new[]
                {
                    MakeVm("gny-hft-mtch-01", 8, 16, 0, 0, 4.0f, 1.2f, 0.9f, srvOver, rackHot, 0.98f, delayMs: 42.5f, status: MsrVmStatus.Degraded, cpuClockCap: true, note: "Host delay 42.5ms · CPU Clock Cap (2.4 < 3.7 GHz)"),
                    MakeVm("gny-hft-exec-01", 8, 16, 0, 0, 4.0f, 1.1f, 0.8f, srvOver, rackHot, 0.96f, delayMs: 39.8f, status: MsrVmStatus.Degraded, cpuClockCap: true, note: "Noisy neighbor contention + thermal throttle"),
                    MakeVm("gny-hft-risk-01", 6, 16, 0, 0, 3.0f, 0.9f, 0.4f, srvOver, rackHot, 0.92f, delayMs: 36.2f, status: MsrVmStatus.Degraded, cpuClockCap: true, note: "Host delay > 25ms latency threshold"),
                });
            cFin.SlaFaultSeverity = MsrSlaFaultSeverity.SevereFault;
            cFin.HealthNote = "Severe: Host Delay 42.5ms + Thermal Throttling (68.4°C) + CPU Clock Bottleneck";
            cFin.WorstVmDelayMs = 42.5f;
            cFin.LiveExtraStorageTb = 9.5f;

            // Contract 2: T4 AI workload squeezed onto T1 GPUs -> GPU Clock Cap + SAN HIGH (22.1/24 TB = 92%)
            var cAi = AddSlaContract(
                id: 11, client: "Ares Foundation AI", title: "Inference Distillation Node", prefix: "ares-llm",
                path: MsrHostingPathKind.AiTrainingHosting, tier: 4, size: MsrContractSize.Low, diurnal: MsrDiurnalProfile.DayPeak,
                groupName: "PROD-HOT", anchorRackId: rackHot.ReferenceId, vlanId: 1,
                termDays: 20, elapsedDays: 4.5f, payoutCrHr: 1890, lockedMkt: 0.94f, slaHealth: 83.2f, extraSanTb: 6f,
                reqPin: false, reqL2: false, strict: false,
                new[]
                {
                    MakeVm("ares-llm-inf-01", 8, 24, 8, 12, 3.5f, 1.4f, 0.6f, srvOver, rackHot, 0.95f, delayMs: 31.4f, status: MsrVmStatus.Degraded, cpuClockCap: true, gpuClockCap: true, note: "T4 workload on T1 GPU (1.5 < 3.8 GHz)"),
                    MakeVm("ares-llm-inf-02", 8, 24, 8, 12, 3.5f, 1.4f, 0.6f, srvOver, rackHot, 0.94f, delayMs: 29.8f, status: MsrVmStatus.Degraded, cpuClockCap: true, gpuClockCap: true, note: "SAN HIGH 92% · GPU clock cap"),
                });
            cAi.SlaFaultSeverity = MsrSlaFaultSeverity.MildTrouble;
            cAi.HealthNote = "Degraded: T4 Clock Bottleneck on T1 hardware · SAN HIGH (92% physical)";
            cAi.WorstVmDelayMs = 31.4f;
            cAi.LiveExtraStorageTb = 5.6f;

            // Contract 3: Split-Quorum offline VMs on SPLIT-HA
            var cSplit = AddSlaContract(
                id: 12, client: "Vesta Logistics", title: "Fleet Dispatch ERP", prefix: "vst-erp",
                path: MsrHostingPathKind.CloudVms, tier: 2, size: MsrContractSize.Low, diurnal: MsrDiurnalProfile.AlwaysOn,
                groupName: "SPLIT-HA", anchorRackId: rackHot.ReferenceId, vlanId: 1,
                termDays: 12, elapsedDays: 5.0f, payoutCrHr: 460, lockedMkt: 1.00f, slaHealth: 62.0f, extraSanTb: 2f,
                reqPin: false, reqL2: false, strict: false,
                new[]
                {
                    MakeVm("vst-erp-web-01", 4, 8, 0, 0, 1.5f, 0.4f, 0.3f, srvSplit1, rackHot, 0.50f, delayMs: 2.1f, status: MsrVmStatus.Running),
                    MakeVm("vst-erp-api-01", 4, 8, 0, 0, 1.5f, 0.4f, 0.3f, srvSplit2, rackVac, 0.00f, delayMs: 0.0f, status: MsrVmStatus.Offline, note: "Host offline (RACK-VAC-02 depressurized) — Split-Quorum HA paused"),
                    MakeVm("vst-erp-db-01",  6, 16, 0, 0, 3.0f, 0.8f, 0.2f, srvSplit3, rackVac, 0.00f, delayMs: 0.0f, status: MsrVmStatus.Offline, note: "Host offline — Quorum lost (1/3 online, need 2)"),
                });
            cSplit.SlaFaultSeverity = MsrSlaFaultSeverity.SevereFault;
            cSplit.HealthNote = "Split-Quorum Fault: 2/3 VMs offline after RACK-VAC-02 depressurization";

            // Seed JBOD Faults: SMART WARN w/ Evacuate Bay, FAST/LOW silicon lottery tags, SAN FULL, and NeedsResync!
            var arrTight = new MsrStorageArrayState
            {
                StorageRefId = sanTight01.ReferenceId,
                Mode = MsrRaidMode.Jbod,
                MemberCount = 6,
                UsableTb = 24f,
                RawOnlineTb = 24f,
                EffectiveIoGbps = 6.0f,
                AllocatedTb = 22.8f,
                LiveUsedTb = 23.95f,
                LiveIoGbps = 6.0f,
                ArraySanIoDelayMs = 55f,
                IsSanFull = true,
                HostedVolumeCount = 2,
                Health = MsrArrayHealth.Optimal,
                IsOnlineThisTick = true,
                HasTelemetryFromSync = true
            };
            for (int b = 0; b < 7; b++)
            {
                arrTight.LastBayTier[b] = 1;
                arrTight.LastBayDriveRefId[b] = b == 0 ? 1L : (b == 4 ? 11L : (b == 5 ? 12L : 300L + b));
                arrTight.LastBaySmartPct[b] = sanTight01.Slots[b].SmartHealthPct;
                arrTight.BayRoles[b] = b == 6 ? MsrBayRole.Failed : MsrBayRole.Data;
                arrTight.LastFlushWriteGbByBay[b] = b < 6 ? 2.5f : 0f;
            }
            arrTight.JbodBayAllocatedTb[4] = 3.8f; arrTight.JbodBayLiveUsedTb[4] = 3.4f;
            arrTight.JbodBayAllocatedTb[5] = 3.5f; arrTight.JbodBayLiveUsedTb[5] = 3.1f;
            MsrHypervisorContext.StorageArraysByRefId[sanTight01.ReferenceId] = arrTight;
            cFin.VolumeExtents.Add(new MsrVolumeExtent { StorageRefId = sanTight01.ReferenceId, BayMask = (byte)(1 << 4), ShareWeight = 1f });
            cAi.VolumeExtents.Add(new MsrVolumeExtent { StorageRefId = sanTight01.ReferenceId, BayMask = (byte)(1 << 6), ShareWeight = 1f, NeedsResync = true });

            var arrHa = new MsrStorageArrayState
            {
                StorageRefId = sanHa01.ReferenceId,
                Mode = MsrRaidMode.Raid5,
                MemberCount = 4,
                UsableTb = 36f,
                RawOnlineTb = 48f,
                EffectiveIoGbps = 5.625f,
                AllocatedTb = 8f,
                LiveUsedTb = 6.2f,
                LiveIoGbps = 1.4f,
                HostedVolumeCount = 1,
                ActiveLogicalMembers = 3,
                ActiveLogicalFaults = 1,
                Health = MsrArrayHealth.Degraded,
                IsOnlineThisTick = true,
                HasTelemetryFromSync = true
            };
            for (int m = 0; m < 4; m++) { arrHa.LogicalMemberBays[m] = (sbyte)m; arrHa.LastKnownMemberTiers[m] = 2; }
            for (int b = 0; b < 4; b++)
            {
                arrHa.LastBayTier[b] = 2;
                arrHa.LastBayDriveRefId[b] = 400L + b;
                arrHa.LastBaySmartPct[b] = sanHa01.Slots[b].SmartHealthPct;
                arrHa.BayRoles[b] = b == 3 ? MsrBayRole.Parity : MsrBayRole.Data;
            }
            MsrHypervisorContext.StorageArraysByRefId[sanHa01.ReferenceId] = arrHa;

            SyncHostTelemetryFromVms();
            MsrHypervisorContext.HostCpuDelayMsByRefId[srvOver.ReferenceId] = 42.5f;
            MsrHypervisorContext.HostGpuDelayMsByRefId[srvOver.ReferenceId] = 28.0f;
            MsrHypervisorContext.GroupSanIoDelayMsByKey[MsrHypervisorEngine.MakeScopedGroupKey(scopeId, "PROD-HOT")] = 14.5f;

            MsrNetworkSnapshot.FinalizePreviewSnapshot(snap);
            state.PrimarySnapshot = snap;

            SeedOffersAndHistory();
            SeedMockCreditCards(state.CarriedCards, 9_200, 15_000);
            return state;
        }

        // =====================================================================
        // SCENARIO 4: STRESS 50 RACKS / 200 HOSTS / 400+ VMs
        // =====================================================================
        private static PreviewScenarioState BuildStress50Racks()
        {
            var state = new PreviewScenarioState
            {
                Kind = PreviewScenarioKind.Stress_50_Racks,
                Label = "Stress: 50 Racks / 420 VMs",
                Description = "Late-game hyperscale campus: 50 racks, 200 hosts, 10 clusters, 35 contracts, ~420 live VMs for ImGui FPS & clipper testing."
            };

            MsrHypervisorContext.AccountCredits = 1_485_200;
            MsrHypervisorContext.SimClockSeconds = 48.0 * MsrCalendarAndMarketMath.ContractDaySeconds;
            MsrHypervisorContext.OnboardingDismissed = true;
            SetReputations(860, 820, 740, 910, 840, 680, 620, 520);
            SeedMarket(worldDays: 48.0, seed: 99991, evA: 4, evB: 8);

            const long scopeId = 5001L;
            string[] clusterNames =
            {
                "CORE-CLOUD-A", "CORE-CLOUD-B", "AI-FABRIC-01", "AI-FABRIC-02",
                "FIN-LOWLAT-01", "STORAGE-VAULT", "MEDIA-CDN-01", "CAD-RENDER-01",
                "BLACKBOX-SEC", "RD-MEGA-LAB"
            };
            for (int g = 0; g < clusterNames.Length; g++)
            {
                ConfigureCluster(scopeId, clusterNames[g], ovc: 2, thin: 1.5f,
                    MsrPlacementPolicy.Balanced, MsrClusterHaPolicy.AutoQuorum, MsrClusterDrsMode.AutoLatencyAware,
                    g == 9 ? MsrClusterRole.ResearchLab : MsrClusterRole.Production);
            }

            var snap = new MsrNetworkSnapshot
            {
                NetworkName = "HYPERSCALE-CAMPUS-01",
                ScopeId = scopeId,
                HasDataNetwork = true,
                PrimaryFirewallRackOnline = true,
                PreviewHasFirewall = true,
                PreviewSecurityNetworkId = "HYPER-L2",
                PreviewHasPin = true,
                PreviewWirelessEnabled = false,
                SecurityLevel = MsrSecurityLevel.HardenedBlackBox
            };
            snap.SdnDiagnostics.OnlineFirewallCount = 1;
            snap.SdnDiagnostics.HardenedOnlineFirewallCount = 1;

            var hostsByCluster = new Dictionary<string, List<(MsrUnitSnapshot unit, MsrRackSnapshot rack)>>();
            for (int g = 0; g < clusterNames.Length; g++)
                hostsByCluster[clusterNames[g]] = new List<(MsrUnitSnapshot, MsrRackSnapshot)>();

            for (int r = 0; r < 50; r++)
            {
                string cName = clusterNames[r % clusterNames.Length];
                var rack = CreateRack(scopeId + r, $"ROW-{(char)('A' + (r / 10))}-R{(r % 10) + 1:D2}",
                    tempC: 23.0f + (r % 7) * 2.1f, ambientC: 18.5f, kpa: 101.3f, MsrThermalStatus.Nominal);
                if (r % 5 == 0)
                    AddUnit(rack, BuildNetwork1U($"NET-{r + 1:D2}", 11, lanTiers: new[] { 4, 4 }, wanTiers: new[] { 4 }, hasFirewall: r == 0));
                AddUnit(rack, BuildStorage2U($"SAN-{r + 1:D2}", 9, cName, ssdTier: 4, ssdCount: 8));
                for (int h = 0; h < 4; h++)
                {
                    var host = BuildCompute2U($"SRV-{r + 1:D2}-{h + 1}", 7 - h * 2, cName,
                        cpuTier: 4, cpuCount: 2, ramTier: 4, ramCount: 8, gpuTier: 4, gpuCount: 2);
                    AddUnit(rack, host);
                    hostsByCluster[cName].Add((host, rack));
                }
                FinalizeRackTotals(rack, loadFactor: 0.55f + (r % 5) * 0.06f);
                snap.Racks.Add(rack);
            }

            // 35 contracts × 12 VMs = 420 VMs across the 9 Production clusters
            int cid = 1;
            for (int g = 0; g < 9; g++)
            {
                string cName = clusterNames[g];
                var hostList = hostsByCluster[cName];
                var path = (MsrHostingPathKind)(g % 8);
                int perCluster = g < 8 ? 4 : 3;
                for (int k = 0; k < perCluster; k++)
                {
                    var vms = new List<MsrVmInstance>(12);
                    string pfx = $"hs{cid:D2}";
                    for (int v = 0; v < 12; v++)
                    {
                        var hr = hostList[(k * 12 + v) % hostList.Count];
                        string role = (v % 4 == 0) ? "gw" : (v % 4 == 1) ? "api" : (v % 4 == 2) ? "db" : "inf";
                        vms.Add(MakeVm($"{pfx}-{role}-{v + 1:D2}", 8, 32, role == "inf" ? 16 : 0, role == "inf" ? 24 : 0,
                            3.0f, 1.2f, 0.5f, hr.unit, hr.rack, 0.55f + (v % 4) * 0.08f, delayMs: 1.1f + (v % 5) * 0.6f));
                    }
                    AddSlaContract(cid, $"Enterprise Tenant #{cid}", $"{MsrContractGenerator.GetPathShortName(path)} Cluster #{cid}",
                        pfx, path, tier: 4, size: MsrContractSize.Medium, diurnal: (MsrDiurnalProfile)(cid % 3),
                        groupName: cName, anchorRackId: hostList[0].rack.ReferenceId, vlanId: 1,
                        termDays: 30, elapsedDays: 5f + (cid % 18), payoutCrHr: 2400 + cid * 45, lockedMkt: 1.05f,
                        slaHealth: 99.5f, extraSanTb: 16f, reqPin: false, reqL2: false, strict: false, vms.ToArray());
                    cid++;
                }
            }

            // Unlock all T2/T3 nodes + active SiliconT4
            UnlockNodes(
                MsrResearchNodeId.SiliconCpuT2, MsrResearchNodeId.SiliconGpuT2, MsrResearchNodeId.SiliconT3,
                MsrResearchNodeId.BladesT2, MsrResearchNodeId.BladeGpuT2, MsrResearchNodeId.BladeHeavyT3,
                MsrResearchNodeId.StorageT2, MsrResearchNodeId.NetworkT2, MsrResearchNodeId.StorageT3, MsrResearchNodeId.NetworkT3,
                MsrResearchNodeId.AutoDrs, MsrResearchNodeId.SanDedupT2, MsrResearchNodeId.SchedTuningT3);
            MsrResearchEngine.SetPreviewActiveNodes(MsrResearchNodeId.SiliconT4, MsrResearchNodeId.TunnelCompT4, 35);
            MsrResearchNode s4 = MsrResearchEngine.GetNode(MsrResearchNodeId.SiliconT4);
            s4.Phase = MsrResearchPhase.Computing;
            s4.FundingTier = MsrResearchFundingTier.Accelerated;
            s4.DownloadDoneGb = s4.DownloadDatasetGb;
            s4.ProgressRp = s4.RequiredRp * 0.61;
            s4.AccumulatedStorageTb = s4.EffectiveStorageTb * 0.61f;
            s4.LiveRpPerSec = 18_400f;
            s4.CoreFleetTotal = 8; s4.CoreFleetRunning = 8; s4.SweepWorkerCount = 6;

            SyncHostTelemetryFromVms();
            MsrNetworkSnapshot.FinalizePreviewSnapshot(snap);
            state.PrimarySnapshot = snap;

            SeedOffersAndHistory();
            SeedMockCreditCards(state.CarriedCards, 94_000, 50_000);
            return state;
        }

        // =====================================================================
        // SCENARIO 5: HOST-LEVEL STORAGE REDUNDANCY (STAGE 2 ZFS REPL + STAGE 3 HA RF=2/3)
        // =====================================================================
        private static PreviewScenarioState BuildStorageHaAndReplication()
        {
            var state = new PreviewScenarioState
            {
                Kind = PreviewScenarioKind.Storage_HA_And_Replication,
                Label = "Storage HA & ZFS Replication",
                Description = "Showcases Stage 2 ZFS Replication (Synced, Seeding, Many-to-1 BACKUP-POOL, Emergency Failover) & Stage 3 Multi-Host HA (RF=2 Mirror, RF=3 Quorum, PWR-A/B/C & UNWIRED Fault Domains)."
            };

            MsrHypervisorContext.AccountCredits = 164_200;
            MsrHypervisorContext.SimClockSeconds = 26.5 * MsrCalendarAndMarketMath.ContractDaySeconds;
            MsrHypervisorContext.OnboardingDismissed = true;
            SetReputations(780, 520, 410, 340, 460, 280, 240, 190);
            SeedMarket(worldDays: 26.5, seed: 77421, evA: 1, evB: 2);

            const long scopeId = 5001L;

            MsrSiteNetworkConfig netCfg = MsrHypervisorContext.GetOrCreateSiteNetworkConfig(scopeId);
            netCfg.SiteNumber = 1;
            netCfg.CustomSiteName = "HA Storage Vault";
            netCfg.UpsertVlan(10, "HA-Finance-Pin", MsrVlanRoutingMode.FirewallPin, MsrVlanTenancyMode.SingleClientIsolated, 80);
            netCfg.UpsertVlan(20, "DR-Replication", MsrVlanRoutingMode.PublicWan, MsrVlanTenancyMode.SharedMultiTenant, 70);

            // Unlock Track 4B (ZFS Replication FW T2 + Multi-Host HA Storage FW T3) + T2/T3 prerequisites
            UnlockNodes(
                MsrResearchNodeId.SiliconCpuT2, MsrResearchNodeId.SiliconGpuT2, MsrResearchNodeId.SiliconT3,
                MsrResearchNodeId.BladesT2, MsrResearchNodeId.BladeGpuT2,
                MsrResearchNodeId.StorageT2, MsrResearchNodeId.StorageT3,
                MsrResearchNodeId.NetworkT2, MsrResearchNodeId.NetworkT3,
                MsrResearchNodeId.AutoDrs, MsrResearchNodeId.SanDedupT2,
                MsrResearchNodeId.ZfsReplicationT2, MsrResearchNodeId.HaDistributedSanT3);

            // Cluster 1: HA-FINANCE — full showcase of RF=2, RF=3, Synced Replication, Seeding, and Many-to-1 BACKUP-POOL
            ConfigureCluster(scopeId, "HA-FINANCE", ovc: 2, thin: 1.5f,
                MsrPlacementPolicy.Balanced, MsrClusterHaPolicy.AutoQuorum, MsrClusterDrsMode.AutoLatencyAware, MsrClusterRole.Production,
                cfg =>
                {
                    cfg.DefaultPoolVdevMode = MsrRaidMode.Raid5;
                    cfg.DefaultPoolRedundancyMode = MsrStoragePoolRedundancyMode.HaMirrorRf2;

                    cfg.UpsertStoragePool("QUORUM-VAULT", MsrPlacementPolicy.Balanced, MsrRaidMode.Raid5);
                    cfg.SetStoragePoolRedundancyMode("QUORUM-VAULT", MsrStoragePoolRedundancyMode.HaQuorumRf3);

                    cfg.UpsertStoragePool("FAST-PRIMARY", MsrPlacementPolicy.Balanced, MsrRaidMode.Raid10);
                    cfg.SetStoragePoolReplicationConfig("FAST-PRIMARY", "BACKUP-POOL", 60, autoFailover: true);

                    cfg.UpsertStoragePool("SEED-STAGING", MsrPlacementPolicy.Balanced, MsrRaidMode.Raid5);
                    cfg.SetStoragePoolReplicationConfig("SEED-STAGING", "BACKUP-POOL", 120, autoFailover: false);

                    cfg.UpsertStoragePool("BACKUP-POOL", MsrPlacementPolicy.Consolidated, MsrRaidMode.Raid6);
                });
            MsrHypervisorContext.SetClusterColorIndex(scopeId, "HA-FINANCE", 0); // Blue

            // Cluster 2: DR-FAILOVER-LAB — showcases Emergency Failover to Replica (~4s), Stale stream, & HA Single-Rack/UNWIRED Risk
            ConfigureCluster(scopeId, "DR-FAILOVER-LAB", ovc: 2, thin: 1.0f,
                MsrPlacementPolicy.Balanced, MsrClusterHaPolicy.AutoQuorum, MsrClusterDrsMode.Manual, MsrClusterRole.Production,
                cfg =>
                {
                    cfg.UpsertStoragePool("DEAD-PRIMARY", MsrPlacementPolicy.Balanced, MsrRaidMode.Raid5);
                    cfg.SetStoragePoolReplicationConfig("DEAD-PRIMARY", "DR-REPLICA", 60, autoFailover: false);

                    cfg.UpsertStoragePool("DR-REPLICA", MsrPlacementPolicy.Balanced, MsrRaidMode.Raid5);

                    cfg.UpsertStoragePool("RISK-HA-POOL", MsrPlacementPolicy.Balanced, MsrRaidMode.Raid5);
                    cfg.SetStoragePoolRedundancyMode("RISK-HA-POOL", MsrStoragePoolRedundancyMode.HaMirrorRf2);
                });
            MsrHypervisorContext.SetClusterColorIndex(scopeId, "DR-FAILOVER-LAB", 15); // Gold

            var snap = new MsrNetworkSnapshot
            {
                NetworkName = "HA Storage Vault",
                ScopeId = scopeId,
                CableNetworkId = 55001L,
                SiteNumber = 1,
                CustomSiteName = "HA Storage Vault",
                HasDataNetwork = true,
                PrimaryFirewallRackOnline = true,
                PreviewHasFirewall = true,
                PreviewSecurityNetworkId = "NET-HA01",
                PreviewHasPin = true,
                PreviewWirelessEnabled = true,
                SecurityLevel = MsrSecurityLevel.EncryptedPerimeter
            };
            snap.SdnDiagnostics.OnlineFirewallCount = 1;
            snap.SdnDiagnostics.ConnectedConsoleCount = 1;

            // RACK-A1 (PWR-A)
            var rackA1 = CreateRack(scopeId, "RACK-A1", tempC: 23.5f, ambientC: 19.0f, kpa: 101.4f, MsrThermalStatus.Nominal);
            rackA1.PowerFeedIndex = 1; // PWR-A
            rackA1.PaintColorIndex = 0;
            AddUnit(rackA1, BuildNetwork1U("NET-HA-01", 11, lanTiers: new[] { 3, 3 }, wanTiers: new[] { 3 }, hasFirewall: true));
            var sanMirA = BuildStorage2U("SAN-MIR-A1", 9, "HA-FINANCE", ssdTier: 2, ssdCount: 8);
            var sanQrmA = BuildStorage2U("SAN-QRM-A1", 7, "HA-FINANCE", ssdTier: 2, ssdCount: 8);
            var sanFast1 = BuildStorage2U("SAN-FAST-01", 5, "HA-FINANCE", ssdTier: 3, ssdCount: 8);
            var srvFin1 = BuildCompute2U("SRV-FIN-01", 3, "HA-FINANCE", cpuTier: 3, cpuCount: 2, ramTier: 3, ramCount: 8, gpuTier: 2, gpuCount: 1);
            var srvDr1 = BuildCompute2U("SRV-DR-01", 1, "DR-FAILOVER-LAB", cpuTier: 2, cpuCount: 2, ramTier: 2, ramCount: 8, gpuTier: 0, gpuCount: 0);
            AddUnit(rackA1, sanMirA); AddUnit(rackA1, sanQrmA); AddUnit(rackA1, sanFast1);
            AddUnit(rackA1, srvFin1); AddUnit(rackA1, srvDr1);
            FinalizeRackTotals(rackA1, loadFactor: 0.54f);
            snap.Racks.Add(rackA1);

            // RACK-B1 (PWR-B)
            var rackB1 = CreateRack(scopeId + 1, "RACK-B1", tempC: 24.2f, ambientC: 19.2f, kpa: 101.3f, MsrThermalStatus.Nominal);
            rackB1.PowerFeedIndex = 2; // PWR-B
            rackB1.PaintColorIndex = 13;
            AddUnit(rackB1, BuildNetwork1U("NET-HA-02", 11, lanTiers: new[] { 3 }, wanTiers: new[] { 3 }, hasFirewall: false));
            var sanMirB = BuildStorage2U("SAN-MIR-B1", 9, "HA-FINANCE", ssdTier: 2, ssdCount: 8);
            var sanQrmB = BuildStorage2U("SAN-QRM-B1", 7, "HA-FINANCE", ssdTier: 2, ssdCount: 8);
            var sanSeed1 = BuildStorage2U("SAN-SEED-01", 5, "HA-FINANCE", ssdTier: 2, ssdCount: 8);
            var sanDrRep = BuildStorage2U("SAN-DR-REP", 3, "DR-FAILOVER-LAB", ssdTier: 2, ssdCount: 8);
            var srvFin2 = BuildCompute2U("SRV-FIN-02", 1, "HA-FINANCE", cpuTier: 3, cpuCount: 2, ramTier: 3, ramCount: 8, gpuTier: 2, gpuCount: 1);
            AddUnit(rackB1, sanMirB); AddUnit(rackB1, sanQrmB); AddUnit(rackB1, sanSeed1); AddUnit(rackB1, sanDrRep); AddUnit(rackB1, srvFin2);
            FinalizeRackTotals(rackB1, loadFactor: 0.58f);
            snap.Racks.Add(rackB1);

            // RACK-C1 (PWR-C)
            var rackC1 = CreateRack(scopeId + 2, "RACK-C1", tempC: 22.8f, ambientC: 18.8f, kpa: 101.5f, MsrThermalStatus.Nominal);
            rackC1.PowerFeedIndex = 3; // PWR-C
            rackC1.PaintColorIndex = 14;
            var sanQrmC = BuildStorage2U("SAN-QRM-C1", 9, "HA-FINANCE", ssdTier: 2, ssdCount: 8);
            var sanBkp1 = BuildStorage2U("SAN-BACKUP-01", 7, "HA-FINANCE", ssdTier: 3, ssdCount: 8);
            var sanDead1 = BuildStorage2U("SAN-DEAD-01", 5, "DR-FAILOVER-LAB", ssdTier: 2, ssdCount: 8,
                smartHealthPcts: new byte[] { 0, 0, 74, 81, 86, 79, 88, 92 });
            var srvFin3 = BuildCompute2U("SRV-FIN-03", 3, "HA-FINANCE", cpuTier: 3, cpuCount: 2, ramTier: 3, ramCount: 8, gpuTier: 0, gpuCount: 0);
            var srvDr2 = BuildCompute2U("SRV-DR-02", 1, "DR-FAILOVER-LAB", cpuTier: 2, cpuCount: 2, ramTier: 2, ramCount: 8, gpuTier: 0, gpuCount: 0);
            AddUnit(rackC1, sanQrmC); AddUnit(rackC1, sanBkp1); AddUnit(rackC1, sanDead1); AddUnit(rackC1, srvFin3); AddUnit(rackC1, srvDr2);
            FinalizeRackTotals(rackC1, loadFactor: 0.48f);
            snap.Racks.Add(rackC1);

            // RACK-D1 (UNWIRED = PowerFeedIndex 0 — demonstrates UNWIRED + Single-Rack Risk on RISK-HA-POOL!)
            var rackD1 = CreateRack(scopeId + 3, "RACK-D1", tempC: 25.1f, ambientC: 19.5f, kpa: 101.1f, MsrThermalStatus.Nominal);
            rackD1.PowerFeedIndex = 0; // UNWIRED
            var sanRisk1 = BuildStorage2U("SAN-RISK-01", 9, "DR-FAILOVER-LAB", ssdTier: 2, ssdCount: 8);
            var sanRisk2 = BuildStorage2U("SAN-RISK-02", 7, "DR-FAILOVER-LAB", ssdTier: 2, ssdCount: 8);
            var sanEmptySpare = BuildStorage2U("SAN-FREE-01", 5, "HA-FINANCE", ssdTier: 2, ssdCount: 8);
            AddUnit(rackD1, sanRisk1); AddUnit(rackD1, sanRisk2); AddUnit(rackD1, sanEmptySpare);
            FinalizeRackTotals(rackD1, loadFactor: 0.34f);
            snap.Racks.Add(rackD1);

            // Helper to populate standard healthy RAID arrays cleanly
            MsrStorageArrayState MakePreviewArray(MsrUnitSnapshot u, string poolKey, MsrRaidMode mode, int ssdTier, float usableTb, float effIo, float allocTb, float liveTb, float liveIo, MsrArrayHealth health = MsrArrayHealth.Optimal, float replResTb = 0f, float syncDelayMs = 0f)
            {
                var a = new MsrStorageArrayState
                {
                    StorageRefId = u.ReferenceId,
                    PoolName = poolKey,
                    Mode = mode,
                    MemberCount = 8,
                    SpareBayIndex = -1,
                    UsableTb = health == MsrArrayHealth.Offline ? 0f : usableTb,
                    RawOnlineTb = health == MsrArrayHealth.Offline ? 0f : usableTb * 1.15f,
                    EffectiveIoGbps = health == MsrArrayHealth.Offline ? 0f : effIo,
                    AllocatedTb = allocTb + replResTb,
                    LiveUsedTb = liveTb + replResTb,
                    LiveIoGbps = liveIo,
                    ReplicaReservedTb = replResTb,
                    SanReplicationDelayMs = syncDelayMs,
                    HostedVolumeCount = liveTb > 0.1f ? 1 : 0,
                    ActiveLogicalMembers = health == MsrArrayHealth.Offline ? (byte)6 : (byte)8,
                    ActiveLogicalFaults = health == MsrArrayHealth.Offline ? (byte)2 : (byte)0,
                    Health = health,
                    IsOnlineThisTick = health != MsrArrayHealth.Offline,
                    HasTelemetryFromSync = true
                };
                for (int b = 0; b < 8; b++)
                {
                    a.LogicalMemberBays[b] = (sbyte)b;
                    a.LastKnownMemberTiers[b] = (byte)ssdTier;
                    a.LastBayTier[b] = (byte)ssdTier;
                    a.LastBaySmartPct[b] = (u.Slots != null && b < u.Slots.Count) ? u.Slots[b].SmartHealthPct : (byte)94;
                    a.BayRoles[b] = a.LastBaySmartPct[b] == 0 ? MsrBayRole.Failed
                                  : (mode == MsrRaidMode.Raid6 && b >= 6) ? MsrBayRole.Parity
                                  : (mode == MsrRaidMode.Raid5 && b == 7) ? MsrBayRole.Parity
                                  : (mode == MsrRaidMode.Raid10 && (b % 2) == 1) ? MsrBayRole.Mirror
                                  : MsrBayRole.Data;
                }
                MsrHypervisorContext.StorageArraysByRefId[u.ReferenceId] = a;
                return a;
            }

            // Populate Storage Arrays across all 8 pools
            MakePreviewArray(sanMirA, "",             MsrRaidMode.Raid5,  2,  84f, 17.5f, 38f, 31.4f, 5.2f);
            MakePreviewArray(sanMirB, "",             MsrRaidMode.Raid5,  2,  84f, 17.5f, 38f, 31.4f, 4.9f);
            MakePreviewArray(sanQrmA, "QUORUM-VAULT", MsrRaidMode.Raid5,  2,  84f, 17.5f, 26f, 22.0f, 3.8f);
            MakePreviewArray(sanQrmB, "QUORUM-VAULT", MsrRaidMode.Raid5,  2,  84f, 17.5f, 26f, 22.0f, 3.6f);
            MakePreviewArray(sanQrmC, "QUORUM-VAULT", MsrRaidMode.Raid5,  2,  84f, 17.5f, 26f, 22.0f, 5.9f);
            MakePreviewArray(sanFast1, "FAST-PRIMARY", MsrRaidMode.Raid10, 3, 128f, 35.0f, 32f, 26.0f, 8.4f);
            MakePreviewArray(sanSeed1, "SEED-STAGING", MsrRaidMode.Raid5,  2,  84f, 17.5f, 22f, 18.0f, 4.1f);
            MakePreviewArray(sanBkp1,  "BACKUP-POOL",  MsrRaidMode.Raid6,  3, 192f, 28.0f,  0f,  0.0f, 3.8f, replResTb: 47.5f);
            MakePreviewArray(sanEmptySpare, "", MsrRaidMode.Raid5, 2, 84f, 17.5f, 0f, 0f, 0f);

            MakePreviewArray(sanDead1, "DEAD-PRIMARY", MsrRaidMode.Raid5, 2, 84f, 17.5f, 24f, 19.5f, 0f, MsrArrayHealth.Offline);
            MakePreviewArray(sanDrRep, "DR-REPLICA",   MsrRaidMode.Raid5, 2, 84f, 17.5f,  0f,  0.0f, 0.2f, replResTb: 21.1f);
            MakePreviewArray(sanRisk1, "RISK-HA-POOL", MsrRaidMode.Raid5, 2, 84f, 17.5f, 16f, 12.0f, 2.1f);
            MakePreviewArray(sanRisk2, "RISK-HA-POOL", MsrRaidMode.Raid5, 2, 84f, 17.5f, 16f, 12.0f, 2.1f);

            // Stage 2 Replication States
            MsrZpoolReplicationState repFast = MsrHypervisorContext.GetOrCreateReplicationState(scopeId, "HA-FINANCE", "FAST-PRIMARY", "BACKUP-POOL");
            repFast.SeedDoneGb = 26_000f; repFast.SeedTotalGb = 26_000f;
            repFast.DirtyDeltaGb = 42f; repFast.SecondsSinceLastSnapshot = 22f;
            repFast.LastReplRateGBps = 0f; repFast.ReservedReplicaTb = 28.08f;
            repFast.HasValidSnapshot = true; repFast.IsPausedStale = false;

            MsrZpoolReplicationState repSeed = MsrHypervisorContext.GetOrCreateReplicationState(scopeId, "HA-FINANCE", "SEED-STAGING", "BACKUP-POOL");
            repSeed.SeedDoneGb = 11_520f; repSeed.SeedTotalGb = 18_000f;
            repSeed.DirtyDeltaGb = 0f; repSeed.SecondsSinceLastSnapshot = 0f;
            repSeed.LastReplRateGBps = 3.8f; repSeed.ReservedReplicaTb = 19.44f;
            repSeed.HasValidSnapshot = false; repSeed.IsPausedStale = false;

            MsrZpoolReplicationState repDead = MsrHypervisorContext.GetOrCreateReplicationState(scopeId, "DR-FAILOVER-LAB", "DEAD-PRIMARY", "DR-REPLICA");
            repDead.SeedDoneGb = 19_500f; repDead.SeedTotalGb = 19_500f;
            repDead.DirtyDeltaGb = 85f; repDead.SecondsSinceLastSnapshot = 38f;
            repDead.PrimaryOfflineSeconds = 4.5f;
            repDead.LastReplRateGBps = 0f; repDead.ReservedReplicaTb = 21.06f;
            repDead.HasValidSnapshot = true; repDead.IsPausedStale = false;

            // Active Contracts wired to HA & Replicated zpools
            var conMir = AddSlaContract(
                id: 1, client: "Ceres Clearing Corp", title: "RF=2 Synchronous Core Ledger", prefix: "cer-ha2",
                path: MsrHostingPathKind.FinancialTrading, tier: 3, size: MsrContractSize.Medium, diurnal: MsrDiurnalProfile.AlwaysOn,
                groupName: "HA-FINANCE", anchorRackId: rackA1.ReferenceId, vlanId: 10,
                termDays: 28, elapsedDays: 9.4f, payoutCrHr: 1620, lockedMkt: 1.18f, slaHealth: 100f, extraSanTb: 28f,
                reqPin: true, reqL2: false, strict: true,
                new[]
                {
                    MakeVm("cer-ha2-tx-01", 8, 24, 0, 0, 3.0f, 1.4f, 0.9f, srvFin1, rackA1, 0.72f, 1.1f),
                    MakeVm("cer-ha2-tx-02", 8, 24, 0, 0, 3.0f, 1.4f, 0.9f, srvFin2, rackB1, 0.69f, 1.2f)
                });
            conMir.PreferredStoragePool = "Default";
            conMir.VolumeExtents.Add(new MsrVolumeExtent
            {
                StorageRefId = sanMirA.ReferenceId, BayMask = 0xFF, ShareWeight = 1f,
                Replica1StorageRefId = sanMirB.ReferenceId, Replica1BayMask = 0xFF,
                ReplicaFlags = MsrVolumeExtent.FlagPrimaryHwOk | MsrVolumeExtent.FlagReplica1HwOk
            });

            var conQrm = AddSlaContract(
                id: 2, client: "Ganymede Central Bank", title: "RF=3 Quorum Settlement Vault", prefix: "gcb-ha3",
                path: MsrHostingPathKind.ColdStorage, tier: 3, size: MsrContractSize.Medium, diurnal: MsrDiurnalProfile.AlwaysOn,
                groupName: "HA-FINANCE", anchorRackId: rackA1.ReferenceId, vlanId: 1,
                termDays: 35, elapsedDays: 12.1f, payoutCrHr: 1450, lockedMkt: 1.14f, slaHealth: 99.6f, extraSanTb: 20f,
                reqPin: false, reqL2: false, strict: false,
                new[]
                {
                    MakeVm("gcb-ha3-vlt-01", 6, 16, 0, 0, 2.0f, 1.1f, 0.5f, srvFin2, rackB1, 0.61f, 1.8f),
                    MakeVm("gcb-ha3-vlt-02", 6, 16, 0, 0, 2.0f, 1.1f, 0.5f, srvFin3, rackC1, 0.59f, 1.7f)
                });
            conQrm.PreferredStoragePool = "QUORUM-VAULT";
            conQrm.VolumeExtents.Add(new MsrVolumeExtent
            {
                StorageRefId = sanQrmA.ReferenceId, BayMask = 0xFF, ShareWeight = 1f,
                Replica1StorageRefId = sanQrmB.ReferenceId, Replica1BayMask = 0xFF,
                Replica2StorageRefId = sanQrmC.ReferenceId, Replica2BayMask = 0xFF,
                Replica2DirtyGb = 14.0f,
                ReplicaFlags = MsrVolumeExtent.FlagPrimaryHwOk | MsrVolumeExtent.FlagReplica1HwOk | MsrVolumeExtent.FlagReplica2HwOk | MsrVolumeExtent.FlagHealing
            });

            var conFast = AddSlaContract(
                id: 3, client: "Helios Orbital Grid", title: "Replicated Telemetry Stream", prefix: "hel-rep",
                path: MsrHostingPathKind.CloudVms, tier: 3, size: MsrContractSize.Medium, diurnal: MsrDiurnalProfile.DayPeak,
                groupName: "HA-FINANCE", anchorRackId: rackA1.ReferenceId, vlanId: 20,
                termDays: 20, elapsedDays: 4.8f, payoutCrHr: 1120, lockedMkt: 1.10f, slaHealth: 100f, extraSanTb: 24f,
                reqPin: false, reqL2: false, strict: false,
                new[]
                {
                    MakeVm("hel-rep-ing-01", 8, 16, 0, 0, 4.0f, 1.8f, 0.7f, srvFin1, rackA1, 0.64f, 1.4f),
                    MakeVm("hel-rep-ing-02", 8, 16, 0, 0, 4.0f, 1.8f, 0.7f, srvFin3, rackC1, 0.62f, 1.3f)
                });
            conFast.PreferredStoragePool = "FAST-PRIMARY";
            conFast.VolumeExtents.Add(new MsrVolumeExtent { StorageRefId = sanFast1.ReferenceId, BayMask = 0xFF, ShareWeight = 1f });

            var conSeed = AddSlaContract(
                id: 4, client: "Mars Geological Survey", title: "Seismic Core Archive (Seeding)", prefix: "mgs-sed",
                path: MsrHostingPathKind.ColdStorage, tier: 2, size: MsrContractSize.Low, diurnal: MsrDiurnalProfile.AlwaysOn,
                groupName: "HA-FINANCE", anchorRackId: rackA1.ReferenceId, vlanId: 20,
                termDays: 14, elapsedDays: 2.0f, payoutCrHr: 640, lockedMkt: 1.04f, slaHealth: 100f, extraSanTb: 16f,
                reqPin: false, reqL2: false, strict: false,
                new[]
                {
                    MakeVm("mgs-sed-01", 4, 12, 0, 0, 4.0f, 0.9f, 0.4f, srvFin3, rackC1, 0.48f, 1.1f)
                });
            conSeed.PreferredStoragePool = "SEED-STAGING";
            conSeed.VolumeExtents.Add(new MsrVolumeExtent { StorageRefId = sanSeed1.ReferenceId, BayMask = 0xFF, ShareWeight = 1f });

            // Emergency Failover contract on DR-FAILOVER-LAB (Primary VDEV faulted -> Awaiting Replica Failover!)
            var conFailover = AddSlaContract(
                id: 5, client: "Europa Cryo Logistics", title: "Cryo Vault (Awaiting Failover)", prefix: "eur-dr",
                path: MsrHostingPathKind.ColdStorage, tier: 2, size: MsrContractSize.Low, diurnal: MsrDiurnalProfile.AlwaysOn,
                groupName: "DR-FAILOVER-LAB", anchorRackId: rackA1.ReferenceId, vlanId: 1,
                termDays: 18, elapsedDays: 7.2f, payoutCrHr: 780, lockedMkt: 1.09f, slaHealth: 88.5f, extraSanTb: 18f,
                reqPin: false, reqL2: false, strict: false,
                new[]
                {
                    MakeVm("eur-dr-vlt-01", 4, 12, 0, 0, 6.0f, 0f, 0f, srvDr1, rackA1, 0f, 0f, status: MsrVmStatus.Offline, note: "Primary zpool lost — ZFS Replica ready")
                });
            conFailover.PreferredStoragePool = "DEAD-PRIMARY";
            conFailover.AwaitingReplicaFailover = true;
            conFailover.SlaFaultSeverity = MsrSlaFaultSeverity.SevereFault;
            conFailover.HealthNote = "Primary zpool lost — Replica 'DR-REPLICA' ready (1-click Failover ~4s)";
            conFailover.VolumeExtents.Add(new MsrVolumeExtent { StorageRefId = sanDead1.ReferenceId, BayMask = 0xFF, ShareWeight = 1f, NeedsResync = true });

            var conRisk = AddSlaContract(
                id: 6, client: "Phobos Refinery Ops", title: "Single-Rack HA Risk Workload", prefix: "pho-rsk",
                path: MsrHostingPathKind.CloudVms, tier: 2, size: MsrContractSize.Low, diurnal: MsrDiurnalProfile.DayPeak,
                groupName: "DR-FAILOVER-LAB", anchorRackId: rackA1.ReferenceId, vlanId: 1,
                termDays: 12, elapsedDays: 3.5f, payoutCrHr: 520, lockedMkt: 1.02f, slaHealth: 100f, extraSanTb: 10f,
                reqPin: false, reqL2: false, strict: false,
                new[]
                {
                    MakeVm("pho-rsk-01", 4, 12, 0, 0, 2.0f, 0.8f, 0.3f, srvDr2, rackC1, 0.55f, 1.2f)
                });
            conRisk.PreferredStoragePool = "RISK-HA-POOL";
            conRisk.VolumeExtents.Add(new MsrVolumeExtent
            {
                StorageRefId = sanRisk1.ReferenceId, BayMask = 0xFF, ShareWeight = 1f,
                Replica1StorageRefId = sanRisk2.ReferenceId, Replica1BayMask = 0xFF,
                ReplicaFlags = MsrVolumeExtent.FlagPrimaryHwOk | MsrVolumeExtent.FlagReplica1HwOk
            });

            SyncHostTelemetryFromVms();
            MsrNetworkSnapshot.FinalizePreviewSnapshot(snap);
            state.PrimarySnapshot = snap;

            SeedOffersAndHistory();
            SeedMockCreditCards(state.CarriedCards, 64_000, 32_000);
            return state;
        }

        // =====================================================================
        // SYNTHETIC HARDWARE & CONTRACT BUILDER HELPERS
        // =====================================================================
        private static long NextId() => ++_nextRefId;

        private static void ConfigureCluster(
            long scopeId, string name, int ovc, float thin,
            MsrPlacementPolicy placement, MsrClusterHaPolicy ha, MsrClusterDrsMode drs, MsrClusterRole role,
            Action<MsrVeClusterConfig> extra = null)
        {
            MsrVeClusterConfig cfg = MsrHypervisorContext.GetOrCreateClusterConfig(scopeId, name, allowAutoDrsDefault: false);
            cfg.OvercommitRatio = ovc;
            cfg.SanThinRatio = thin;
            cfg.PlacementPolicy = placement;
            cfg.HaPolicy = ha;
            cfg.DrsMode = drs;
            cfg.Role = role;
            extra?.Invoke(cfg);
        }

        private static MsrRackSnapshot CreateRack(long refId, string name, float tempC, float ambientC, float kpa, MsrThermalStatus status)
        {
            return new MsrRackSnapshot
            {
                ReferenceId = refId,
                DisplayName = name,
                IsCompleted = true,
                IsOn = true,
                IsPowered = true,
                ChassisTempC = tempC,
                AmbientTempC = ambientC,
                AmbientPressureKpa = kpa,
                ConvectionEfficiency = kpa >= 20f ? 1.0f : 0.05f,
                PerformanceScale = status == MsrThermalStatus.Nominal || status == MsrThermalStatus.Warm ? 1f : 0.6f,
                ThermalStatus = status,
                IsInSealedRoom = status != MsrThermalStatus.NoRoom,
                IsLowPressureShutdown = status == MsrThermalStatus.LowPressure,
                IsThermalShutdown = status == MsrThermalStatus.Shutdown
            };
        }

        private static void AddUnit(MsrRackSnapshot rack, MsrUnitSnapshot unit)
        {
            rack.Units.Add(unit);
            rack.UsedU += unit.SpanU;
            for (int dy = 0; dy < unit.SpanU; dy++)
            {
                int idx = unit.BottomU + dy;
                if (idx >= 0 && idx < RackSpecs.TotalUnits)
                    rack.UnitByU[idx] = unit;
            }
        }

        private static void FinalizeRackTotals(MsrRackSnapshot rack, float loadFactor)
        {
            rack.Units.Sort((a, b) => b.BottomU.CompareTo(a.BottomU));
            var cap = new MsrRackCapacity
            {
                IdleWatts = MsrHardwareSpecs.RackBaseIdleWatts,
                PeakLoadWatts = MsrHardwareSpecs.RackBaseIdleWatts
            };
            for (int i = 0; i < rack.Units.Count; i++)
            {
                MsrUnitSnapshot u = rack.Units[i];
                if (u.Kind == MsrUnitKind.Compute2U || u.Kind == MsrUnitKind.Compute1U) cap.ComputeServerCount++;
                else if (u.Kind == MsrUnitKind.BladeChassis4U) cap.ComputeServerCount += u.SeatedBladeCount;
                else if (u.Kind == MsrUnitKind.Storage2U) cap.StorageServerCount++;
                else if (u.Kind == MsrUnitKind.Network1U) cap.NetworkChassisCount++;

                cap.CpuCores += u.Specs.CpuCores;
                cap.CpuMhz += u.Specs.CpuMhz;
                if (u.Specs.MaxCpuClockGhz > cap.MaxCpuClockGhz) cap.MaxCpuClockGhz = u.Specs.MaxCpuClockGhz;
                cap.RamGb += u.Specs.RamGb;
                cap.GpuCores += u.Specs.GpuCores;
                cap.GpuMhz += u.Specs.GpuMhz;
                if (u.Specs.MaxGpuClockGhz > cap.MaxGpuClockGhz) cap.MaxGpuClockGhz = u.Specs.MaxGpuClockGhz;
                cap.GpuVramGb += u.Specs.GpuVramGb;
                cap.StorageTb += u.Specs.StorageTb;
                cap.StorageThroughputGbps += u.Specs.StorageThroughputGbps;
                cap.WarnDriveCount += u.Specs.WarnDriveCount;
                cap.FailedDriveCount += u.Specs.FailedDriveCount;
                cap.LanMaxServers += u.Specs.LanMaxServers;
                cap.LanFabricGbps += u.Specs.LanFabricGbps;
                cap.WanBandwidthGbps += u.Specs.WanBandwidthGbps;
                cap.WanMaxUplinks += u.Specs.WanMaxUplinks;
                if (u.Specs.BestWanTier > cap.BestWanTier)
                {
                    cap.BestWanTier = u.Specs.BestWanTier;
                    cap.BestWanLatencyMs = u.Specs.BestWanLatencyMs;
                }
                cap.FirewallCount += u.Specs.FirewallCount;
                cap.IdleWatts += u.Specs.IdleWatts;
                cap.PeakLoadWatts += u.Specs.PeakLoadWatts;
            }
            rack.Specs = cap;
            rack.IdleWatts = cap.IdleWatts;
            rack.PeakWatts = cap.PeakLoadWatts;
            rack.Watts = rack.IsOnline && !rack.IsHalted
                ? Mathf.Lerp(cap.IdleWatts, cap.PeakLoadWatts, Mathf.Clamp01(loadFactor))
                : (rack.IsOnline ? cap.IdleWatts * 0.25f : 0f);
        }

        private static MsrUnitSnapshot BuildCompute2U(
            string name, int bottomU, string groupName,
            int cpuTier, int cpuCount, int ramTier, int ramCount, int gpuTier, int gpuCount,
            MsrHostAffinityRole affinity = MsrHostAffinityRole.Any)
        {
            long id = NextId();
            var u = new MsrUnitSnapshot
            {
                ReferenceId = id,
                Kind = MsrUnitKind.Compute2U,
                DisplayName = name,
                BottomU = bottomU,
                SpanU = 2,
                TotalSlots = 14,
                CpuSlotCount = 2,
                RamSlotCount = 8,
                GpuSlotCount = 4,
                GroupName = groupName ?? string.Empty,
                AffinityRole = affinity,
                LanPortDemand = 1
            };
            if (affinity != MsrHostAffinityRole.Any)
                MsrHypervisorContext.HostAffinityByRefId[id] = affinity;

            var cap = new MsrUnitCapacity
            {
                IdleWatts = MsrHardwareSpecs.ComputeChassisIdleWatts,
                PeakLoadWatts = MsrHardwareSpecs.ComputeChassisIdleWatts
            };

            int idx = 0;
            for (int i = 0; i < 2; i++)
            {
                bool inst = i < cpuCount && cpuTier > 0;
                u.Slots.Add(MakeSlot(idx++, $"CPU {i + 1}", MsrComponentKind.Cpu, inst ? MsrComponentKind.Cpu : MsrComponentKind.None, inst ? cpuTier : 0, inst ? $"Server CPU T{cpuTier}" : null));
                if (inst) { AddCpuToCap(ref cap, cpuTier); u.CpuCount++; u.PopulatedSlots++; }
            }
            for (int i = 0; i < 8; i++)
            {
                bool inst = i < ramCount && ramTier > 0;
                u.Slots.Add(MakeSlot(idx++, $"R{i + 1}", MsrComponentKind.Ram, inst ? MsrComponentKind.Ram : MsrComponentKind.None, inst ? ramTier : 0, inst ? $"ECC RAM T{ramTier}" : null));
                if (inst) { AddRamToCap(ref cap, ramTier); u.RamCount++; u.PopulatedSlots++; }
            }
            for (int i = 0; i < 4; i++)
            {
                bool inst = i < gpuCount && gpuTier > 0;
                u.Slots.Add(MakeSlot(idx++, $"GPU {i + 1}", MsrComponentKind.Gpu, inst ? MsrComponentKind.Gpu : MsrComponentKind.None, inst ? gpuTier : 0, inst ? $"Compute GPU T{gpuTier}" : null));
                if (inst) { AddGpuToCap(ref cap, gpuTier); u.GpuCount++; u.PopulatedSlots++; }
            }
            u.Specs = cap;
            return u;
        }

        private static MsrUnitSnapshot BuildCompute1U(string name, int bottomU, string groupName, int cpuTier, int ramTier, int ramCount)
        {
            long id = NextId();
            var u = new MsrUnitSnapshot
            {
                ReferenceId = id,
                Kind = MsrUnitKind.Compute1U,
                DisplayName = name,
                BottomU = bottomU,
                SpanU = 1,
                TotalSlots = 5,
                CpuSlotCount = 1,
                RamSlotCount = 4,
                GpuSlotCount = 0,
                GroupName = groupName ?? string.Empty,
                LanPortDemand = 1
            };
            var cap = new MsrUnitCapacity
            {
                IdleWatts = MsrHardwareSpecs.Compute1UChassisIdleWatts,
                PeakLoadWatts = MsrHardwareSpecs.Compute1UChassisIdleWatts
            };
            u.Slots.Add(MakeSlot(0, "CPU 1", MsrComponentKind.Cpu, MsrComponentKind.Cpu, cpuTier, $"Server CPU T{cpuTier}"));
            AddCpuToCap(ref cap, cpuTier); u.CpuCount = 1; u.PopulatedSlots = 1;
            for (int i = 0; i < 4; i++)
            {
                bool inst = i < ramCount && ramTier > 0;
                u.Slots.Add(MakeSlot(1 + i, $"R{i + 1}", MsrComponentKind.Ram, inst ? MsrComponentKind.Ram : MsrComponentKind.None, inst ? ramTier : 0, inst ? $"ECC RAM T{ramTier}" : null));
                if (inst) { AddRamToCap(ref cap, ramTier); u.RamCount++; u.PopulatedSlots++; }
            }
            u.Specs = cap;
            return u;
        }

        private static MsrUnitSnapshot BuildBladeEnclosure4U(string name, int bottomU)
        {
            return new MsrUnitSnapshot
            {
                ReferenceId = NextId(),
                Kind = MsrUnitKind.BladeChassis4U,
                DisplayName = name,
                BottomU = bottomU,
                SpanU = 4,
                TotalSlots = 8,
                Blades = new MsrUnitSnapshot[8],
                LanPortDemand = 4
            };
        }

        private static MsrUnitSnapshot SeatBlade(
            MsrUnitSnapshot enc, int bayIdx, string name, BladeModelKind kind, string groupName,
            int cpuTier, int ramTier, int gpuTier, MsrHostAffinityRole affinity = MsrHostAffinityRole.Any)
        {
            long id = NextId();
            int cpuSlots = kind == BladeModelKind.Heavy ? 2 : 1;
            int ramSlots = kind == BladeModelKind.Heavy ? 16 : (kind == BladeModelKind.Standard ? 8 : 4);
            int gpuSlots = kind == BladeModelKind.Gpu ? 1 : 0;

            var bl = new MsrUnitSnapshot
            {
                ReferenceId = id,
                Kind = MsrUnitKind.BladeCompute,
                BladeKind = kind,
                BladeBayIndex = bayIdx,
                ParentEnclosure = enc,
                DisplayName = name,
                BottomU = enc.BottomU,
                SpanU = enc.SpanU,
                TotalSlots = cpuSlots + ramSlots + gpuSlots,
                CpuSlotCount = cpuSlots,
                RamSlotCount = ramSlots,
                GpuSlotCount = gpuSlots,
                GroupName = groupName ?? string.Empty,
                AffinityRole = affinity
            };
            if (affinity != MsrHostAffinityRole.Any)
                MsrHypervisorContext.HostAffinityByRefId[id] = affinity;

            var cap = new MsrUnitCapacity();
            int idx = 0;
            for (int i = 0; i < cpuSlots; i++)
            {
                bl.Slots.Add(MakeSlot(idx++, $"CPU {i + 1}", MsrComponentKind.Cpu, MsrComponentKind.Cpu, cpuTier, $"Server CPU T{cpuTier}"));
                AddCpuToCap(ref cap, cpuTier); bl.CpuCount++; bl.PopulatedSlots++;
            }
            for (int i = 0; i < ramSlots; i++)
            {
                bl.Slots.Add(MakeSlot(idx++, $"R{i + 1}", MsrComponentKind.Ram, MsrComponentKind.Ram, ramTier, $"ECC RAM T{ramTier}"));
                AddRamToCap(ref cap, ramTier); bl.RamCount++; bl.PopulatedSlots++;
            }
            for (int i = 0; i < gpuSlots; i++)
            {
                bl.Slots.Add(MakeSlot(idx++, "GPU 1", MsrComponentKind.Gpu, MsrComponentKind.Gpu, gpuTier, $"Compute GPU T{gpuTier}"));
                AddGpuToCap(ref cap, gpuTier); bl.GpuCount++; bl.PopulatedSlots++;
            }
            bl.Specs = cap;

            enc.Blades[bayIdx] = bl;
            enc.SeatedBladeCount++;
            enc.PopulatedSlots = enc.SeatedBladeCount;

            // Roll up into enclosure Specs
            MsrUnitCapacity ec = enc.Specs;
            if (enc.SeatedBladeCount == 1)
            {
                ec.IdleWatts += MsrHardwareSpecs.BladeChassis4UIdleWatts;
                ec.PeakLoadWatts += MsrHardwareSpecs.BladeChassis4UIdleWatts;
            }
            ec.CpuCores += cap.CpuCores;
            ec.CpuMhz += cap.CpuMhz;
            if (cap.MaxCpuClockGhz > ec.MaxCpuClockGhz) ec.MaxCpuClockGhz = cap.MaxCpuClockGhz;
            ec.RamGb += cap.RamGb;
            ec.GpuCores += cap.GpuCores;
            ec.GpuMhz += cap.GpuMhz;
            if (cap.MaxGpuClockGhz > ec.MaxGpuClockGhz) ec.MaxGpuClockGhz = cap.MaxGpuClockGhz;
            ec.GpuVramGb += cap.GpuVramGb;
            ec.IdleWatts += cap.IdleWatts;
            ec.PeakLoadWatts += cap.PeakLoadWatts;
            enc.Specs = ec;

            return bl;
        }

        private static MsrUnitSnapshot BuildStorage2U(string name, int bottomU, string groupName, int ssdTier, int ssdCount, byte[] smartHealthPcts = null)
        {
            var u = new MsrUnitSnapshot
            {
                ReferenceId = NextId(),
                Kind = MsrUnitKind.Storage2U,
                DisplayName = name,
                BottomU = bottomU,
                SpanU = 2,
                TotalSlots = 8,
                GroupName = groupName ?? string.Empty,
                LanPortDemand = 1,
                WorstDriveHealthPct = 100
            };
            var cap = new MsrUnitCapacity
            {
                IdleWatts = MsrHardwareSpecs.StorageChassisIdleWatts,
                PeakLoadWatts = MsrHardwareSpecs.StorageChassisIdleWatts
            };
            MsrDriveSpec dSpec = MsrHardwareSpecs.GetDrive(ssdTier);
            for (int i = 0; i < 8; i++)
            {
                bool inst = i < ssdCount && ssdTier > 0;
                MsrSlotSnapshot slot = MakeSlot(i, $"Bay {i + 1}", MsrComponentKind.Drive, inst ? MsrComponentKind.Drive : MsrComponentKind.None, inst ? ssdTier : 0, inst ? $"Enterprise SSD T{ssdTier}" : null);
                if (inst)
                {
                    byte pct = (smartHealthPcts != null && i < smartHealthPcts.Length) ? smartHealthPcts[i] : (byte)100;
                    slot.SmartHealthPct = pct;
                    if (pct < u.WorstDriveHealthPct) u.WorstDriveHealthPct = pct;
                    u.SsdCount++;
                    u.PopulatedSlots++;
                    if (pct == 0)
                    {
                        cap.FailedDriveCount++;
                        u.FailedDriveCount++;
                    }
                    else
                    {
                        if (pct < 15)
                        {
                            cap.WarnDriveCount++;
                            u.WarnDriveCount++;
                        }
                        cap.StorageTb += dSpec.CapacityTb;
                        cap.StorageThroughputGbps += dSpec.ThroughputGbps;
                        cap.IdleWatts += dSpec.IdleWatts;
                        cap.PeakLoadWatts += dSpec.LoadWatts;
                    }
                }
                u.Slots.Add(slot);
            }
            u.Specs = cap;
            return u;
        }

        private static MsrUnitSnapshot BuildNetwork1U(string name, int bottomU, int[] lanTiers, int[] wanTiers, bool hasFirewall)
        {
            var u = new MsrUnitSnapshot
            {
                ReferenceId = NextId(),
                Kind = MsrUnitKind.Network1U,
                DisplayName = name,
                BottomU = bottomU,
                SpanU = 1,
                TotalSlots = 4
            };
            var cap = new MsrUnitCapacity
            {
                IdleWatts = MsrHardwareSpecs.NetworkChassisIdleWatts,
                PeakLoadWatts = MsrHardwareSpecs.NetworkChassisIdleWatts
            };
            int slotIdx = 0;
            if (lanTiers != null)
            {
                for (int i = 0; i < lanTiers.Length && slotIdx < 4; i++)
                {
                    MsrLanSpec ls = MsrHardwareSpecs.GetLan(lanTiers[i]);
                    u.Slots.Add(MakeSlot(slotIdx++, $"Bay {slotIdx}", MsrComponentKind.None, MsrComponentKind.LanModule, lanTiers[i], $"LAN Switch T{lanTiers[i]}"));
                    cap.LanMaxServers += ls.MaxServers;
                    cap.LanFabricGbps += ls.FabricGbps;
                    cap.IdleWatts += ls.IdleWatts;
                    cap.PeakLoadWatts += ls.LoadWatts;
                    u.LanCount++;
                    u.PopulatedSlots++;
                }
            }
            if (wanTiers != null)
            {
                for (int i = 0; i < wanTiers.Length && slotIdx < 4; i++)
                {
                    MsrWanSpec ws = MsrHardwareSpecs.GetWan(wanTiers[i]);
                    u.Slots.Add(MakeSlot(slotIdx++, $"Bay {slotIdx}", MsrComponentKind.None, MsrComponentKind.WanModule, wanTiers[i], $"WAN Uplink T{wanTiers[i]}"));
                    cap.WanBandwidthGbps += ws.BandwidthGbps;
                    cap.WanMaxUplinks += ws.MaxUplinks;
                    if (wanTiers[i] > cap.BestWanTier)
                    {
                        cap.BestWanTier = wanTiers[i];
                        cap.BestWanLatencyMs = ws.LatencyMs;
                    }
                    cap.IdleWatts += ws.IdleWatts;
                    cap.PeakLoadWatts += ws.LoadWatts;
                    u.WanCount++;
                    u.PopulatedSlots++;
                }
            }
            if (hasFirewall && slotIdx < 4)
            {
                u.Slots.Add(MakeSlot(slotIdx++, $"Bay {slotIdx}", MsrComponentKind.None, MsrComponentKind.FirewallModule, 1, "Hot-Swap Firewall & Mgmt"));
                cap.FirewallCount++;
                cap.IdleWatts += MsrHardwareSpecs.FirewallIdleWatts;
                cap.PeakLoadWatts += MsrHardwareSpecs.FirewallLoadWatts;
                u.FirewallCount++;
                u.PopulatedSlots++;
            }
            while (slotIdx < 4)
            {
                u.Slots.Add(MakeSlot(slotIdx++, $"Bay {slotIdx}", MsrComponentKind.None, MsrComponentKind.None, 0, null));
            }
            u.Specs = cap;
            return u;
        }

        private static MsrUnitSnapshot BuildAccessSwitch1U(string name, int bottomU, int[] lanTiers)
        {
            var u = new MsrUnitSnapshot
            {
                ReferenceId = NextId(),
                Kind = MsrUnitKind.AccessSwitch1U,
                DisplayName = name,
                BottomU = bottomU,
                SpanU = 1,
                TotalSlots = 2
            };
            var cap = new MsrUnitCapacity
            {
                IdleWatts = MsrHardwareSpecs.AccessSwitch1UIdleWatts,
                PeakLoadWatts = MsrHardwareSpecs.AccessSwitch1UIdleWatts
            };
            int slotIdx = 0;
            if (lanTiers != null)
            {
                for (int i = 0; i < lanTiers.Length && slotIdx < 2; i++)
                {
                    MsrLanSpec ls = MsrHardwareSpecs.GetLan(lanTiers[i]);
                    u.Slots.Add(MakeSlot(slotIdx++, $"LAN {slotIdx}", MsrComponentKind.LanModule, MsrComponentKind.LanModule, lanTiers[i], $"LAN Switch T{lanTiers[i]}"));
                    cap.LanMaxServers += ls.MaxServers;
                    cap.LanFabricGbps += ls.FabricGbps;
                    cap.IdleWatts += ls.IdleWatts;
                    cap.PeakLoadWatts += ls.LoadWatts;
                    u.LanCount++;
                    u.PopulatedSlots++;
                }
            }
            while (slotIdx < 2)
                u.Slots.Add(MakeSlot(slotIdx++, $"LAN {slotIdx}", MsrComponentKind.LanModule, MsrComponentKind.None, 0, null));
            u.Specs = cap;
            return u;
        }

        private static MsrUnitSnapshot BuildCoreSwitch2U(string name, int bottomU, int[] lanTiers)
        {
            var u = new MsrUnitSnapshot
            {
                ReferenceId = NextId(),
                Kind = MsrUnitKind.CoreSwitch2U,
                DisplayName = name,
                BottomU = bottomU,
                SpanU = 2,
                TotalSlots = 4
            };
            var cap = new MsrUnitCapacity
            {
                IdleWatts = MsrHardwareSpecs.CoreSwitch2UIdleWatts,
                PeakLoadWatts = MsrHardwareSpecs.CoreSwitch2UIdleWatts
            };
            int slotIdx = 0;
            if (lanTiers != null)
            {
                for (int i = 0; i < lanTiers.Length && slotIdx < 4; i++)
                {
                    MsrLanSpec ls = MsrHardwareSpecs.GetLan(lanTiers[i]);
                    u.Slots.Add(MakeSlot(slotIdx++, $"TRK {slotIdx}", MsrComponentKind.LanModule, MsrComponentKind.LanModule, lanTiers[i], $"LAN Switch T{lanTiers[i]}"));
                    cap.CoreTrunkPorts += ls.CoreTrunkPorts;
                    cap.CoreBackplaneGbps += ls.CoreBackplaneGbps;
                    cap.IdleWatts += ls.IdleWatts;
                    cap.PeakLoadWatts += ls.LoadWatts;
                    u.LanCount++;
                    u.PopulatedSlots++;
                }
            }
            while (slotIdx < 4)
                u.Slots.Add(MakeSlot(slotIdx++, $"TRK {slotIdx}", MsrComponentKind.LanModule, MsrComponentKind.None, 0, null));
            u.Specs = cap;
            return u;
        }

        private static MsrUnitSnapshot BuildWanRouter1U(string name, int bottomU, int[] wanTiers)
        {
            var u = new MsrUnitSnapshot
            {
                ReferenceId = NextId(),
                Kind = MsrUnitKind.WanRouter1U,
                DisplayName = name,
                BottomU = bottomU,
                SpanU = 1,
                TotalSlots = 2
            };
            var cap = new MsrUnitCapacity
            {
                IdleWatts = MsrHardwareSpecs.WanRouter1UIdleWatts,
                PeakLoadWatts = MsrHardwareSpecs.WanRouter1UIdleWatts
            };
            int slotIdx = 0;
            if (wanTiers != null)
            {
                for (int i = 0; i < wanTiers.Length && slotIdx < 2; i++)
                {
                    MsrWanSpec ws = MsrHardwareSpecs.GetWan(wanTiers[i]);
                    u.Slots.Add(MakeSlot(slotIdx++, $"WAN {slotIdx}", MsrComponentKind.WanModule, MsrComponentKind.WanModule, wanTiers[i], $"WAN Uplink T{wanTiers[i]}"));
                    cap.WanBandwidthGbps += ws.BandwidthGbps;
                    cap.WanMaxUplinks += ws.MaxUplinks;
                    if (wanTiers[i] > cap.BestWanTier)
                    {
                        cap.BestWanTier = wanTiers[i];
                        cap.BestWanLatencyMs = ws.LatencyMs;
                    }
                    cap.IdleWatts += ws.IdleWatts;
                    cap.PeakLoadWatts += ws.LoadWatts;
                    u.WanCount++;
                    u.PopulatedSlots++;
                }
            }
            while (slotIdx < 2)
                u.Slots.Add(MakeSlot(slotIdx++, $"WAN {slotIdx}", MsrComponentKind.WanModule, MsrComponentKind.None, 0, null));
            u.Specs = cap;
            return u;
        }

        private static MsrUnitSnapshot BuildFirewallAppliance1U(
            string name, int bottomU, int[] fwTiers, bool isDedicated, bool hasPin, bool wirelessEnabled, int boundContractId = 0)
        {
            var u = new MsrUnitSnapshot
            {
                ReferenceId = NextId(),
                Kind = MsrUnitKind.FirewallAppliance1U,
                DisplayName = name,
                BottomU = bottomU,
                SpanU = 1,
                TotalSlots = 2
            };
            var cap = new MsrUnitCapacity
            {
                IdleWatts = MsrHardwareSpecs.FirewallAppliance1UIdleWatts,
                PeakLoadWatts = MsrHardwareSpecs.FirewallAppliance1UIdleWatts
            };
            int slotIdx = 0;
            if (fwTiers != null)
            {
                for (int i = 0; i < fwTiers.Length && slotIdx < 2; i++)
                {
                    MsrFirewallSpec fs = MsrHardwareSpecs.GetFirewall(fwTiers[i]);
                    u.Slots.Add(MakeSlot(slotIdx++, $"FW {slotIdx}", MsrComponentKind.FirewallModule, MsrComponentKind.FirewallModule, fwTiers[i], $"Firewall / Crypto T{fwTiers[i]}"));
                    cap.FirewallCount++;
                    cap.FirewallInspectedGbps += fs.InspectedGbps;
                    cap.IdleWatts += fs.IdleWatts;
                    cap.PeakLoadWatts += fs.LoadWatts;
                    u.FirewallCount++;
                    u.PopulatedSlots++;
                }
            }
            while (slotIdx < 2)
                u.Slots.Add(MakeSlot(slotIdx++, $"FW {slotIdx}", MsrComponentKind.FirewallModule, MsrComponentKind.None, 0, null));
            u.Specs = cap;
            _previewFwMeta[u.ReferenceId] = new PreviewFirewallMeta
            {
                IsDedicated = isDedicated,
                HasPin = hasPin,
                WirelessEnabled = wirelessEnabled,
                BoundContractId = boundContractId
            };
            return u;
        }

        private static MsrUnitSnapshot BuildBlanking1U(string name, int bottomU)
        {
            return new MsrUnitSnapshot
            {
                ReferenceId = NextId(),
                Kind = MsrUnitKind.Blanking1U,
                DisplayName = name,
                BottomU = bottomU,
                SpanU = 1,
                TotalSlots = 0
            };
        }

        private static MsrSlotSnapshot MakeSlot(int idx, string label, MsrComponentKind expected, MsrComponentKind installed, int tier, string name)
        {
            return new MsrSlotSnapshot
            {
                SlotIndex = idx,
                SlotLabel = label,
                ExpectedKind = expected,
                InstalledKind = installed,
                InstalledTier = tier,
                InstalledName = name ?? string.Empty
            };
        }

        private static void AddCpuToCap(ref MsrUnitCapacity cap, int tier)
        {
            MsrCpuSpec s = MsrHardwareSpecs.GetCpu(tier);
            cap.CpuCores += s.Cores;
            cap.CpuMhz += s.TotalMhz;
            if (s.ClockGhz > cap.MaxCpuClockGhz) cap.MaxCpuClockGhz = s.ClockGhz;
            cap.IdleWatts += s.IdleWatts;
            cap.PeakLoadWatts += s.LoadWatts;
        }

        private static void AddRamToCap(ref MsrUnitCapacity cap, int tier)
        {
            MsrRamSpec s = MsrHardwareSpecs.GetRam(tier);
            cap.RamGb += s.CapacityGb;
            cap.IdleWatts += s.IdleWatts;
            cap.PeakLoadWatts += s.LoadWatts;
        }

        private static void AddGpuToCap(ref MsrUnitCapacity cap, int tier)
        {
            MsrGpuSpec s = MsrHardwareSpecs.GetGpu(tier);
            cap.GpuCores += s.Cores;
            cap.GpuMhz += s.TotalMhz;
            if (s.ClockGhz > cap.MaxGpuClockGhz) cap.MaxGpuClockGhz = s.ClockGhz;
            cap.GpuVramGb += s.VramGb;
            cap.IdleWatts += s.IdleWatts;
            cap.PeakLoadWatts += s.LoadWatts;
        }

        private static MsrVmInstance MakeVm(
            string name, int cpu, int ram, int gpu, int vram, float sanTb, float sanIo, float wanGbps,
            MsrUnitSnapshot host, MsrRackSnapshot rack, float duty, float delayMs,
            MsrVmStatus status = MsrVmStatus.Running, bool pinned = false,
            bool cpuClockCap = false, bool gpuClockCap = false, string note = null)
        {
            float baseCpuMhz = cpu * 2400f * duty;
            float baseGpuMhz = gpu * 2200f * duty;
            return new MsrVmInstance
            {
                VmId = MsrHypervisorContext.NextVmId++,
                Name = name,
                CpuCores = cpu,
                RamGb = ram,
                GpuCores = gpu,
                GpuVramGb = vram,
                StorageTb = sanTb,
                StorageIoGbps = sanIo,
                WanGbps = wanGbps,
                Status = status,
                StatusNote = note ?? (status == MsrVmStatus.Running ? "Nominal" : "Degraded"),
                HostComputeRefId = host.ReferenceId,
                HostComputeName = host.DisplayName,
                HostRackName = rack.DisplayName,
                IsHostPinned = pinned,
                DemandCpuMhz = baseCpuMhz,
                LiveCpuMhz = status == MsrVmStatus.Offline ? 0f : (status == MsrVmStatus.Degraded ? baseCpuMhz * 0.78f : baseCpuMhz),
                LiveCpuDuty = status == MsrVmStatus.Offline ? 0f : duty,
                ContentionPct = delayMs > 12f ? Math.Min(45f, delayMs * 0.8f) : 0f,
                LiveStorageTb = sanTb * 0.82f,
                LiveRamGb = status == MsrVmStatus.Offline ? 0f : ram * (0.68f + duty * 0.22f),
                GpuLoadProfile = gpu > 0 ? MsrGpuLoadProfile.Medium : MsrGpuLoadProfile.None,
                DemandGpuMhz = baseGpuMhz,
                LiveGpuMhz = status == MsrVmStatus.Offline ? 0f : (gpuClockCap ? baseGpuMhz * 0.65f : baseGpuMhz),
                LiveGpuDuty = gpu > 0 && status != MsrVmStatus.Offline ? duty : 0f,
                LiveStorageIoGbps = status == MsrVmStatus.Offline ? 0f : sanIo * (0.55f + duty * 0.35f),
                LiveWanGbps = status == MsrVmStatus.Offline ? 0f : wanGbps * (0.55f + duty * 0.35f),
                LiveLanGbps = status == MsrVmStatus.Offline ? 0f : (wanGbps + sanIo * 0.5f) * 0.8f,
                EffectiveDelayMs = delayMs,
                IsCpuClockCapped = cpuClockCap,
                IsGpuClockCapped = gpuClockCap
            };
        }

        private static MsrActiveContract AddSlaContract(
            int id, string client, string title, string prefix,
            MsrHostingPathKind path, int tier, MsrContractSize size, MsrDiurnalProfile diurnal,
            string groupName, long anchorRackId, int vlanId,
            int termDays, float elapsedDays, int payoutCrHr, float lockedMkt, float slaHealth, float extraSanTb,
            bool reqPin, bool reqL2, bool strict, MsrVmInstance[] vms)
        {
            var c = new MsrActiveContract
            {
                ContractId = id,
                ClientName = client,
                Title = title,
                VmPrefix = prefix,
                Path = path,
                Mode = MsrWorkloadMode.SlaContinuous,
                Tier = tier,
                Size = size,
                DiurnalProfile = diurnal,
                GroupName = groupName,
                AnchorRackRefId = anchorRackId,
                VlanId = vlanId,
                MinVms = Math.Max(2, vms.Length - 1),
                MaxVms = vms.Length + 3,
                CurrentExtraStorageTb = extraSanTb,
                LiveExtraStorageTb = extraSanTb * 0.78f,
                MinWanTier = tier,
                RequiresPinFirewall = reqPin,
                RequiresBlackBoxL2 = reqL2,
                StrictZeroThrottle = strict,
                Phase = MsrContractPhase.Running,
                AgeSeconds = elapsedDays * MsrCalendarAndMarketMath.ContractDaySeconds,
                CycleTimerSeconds = 24f,
                SlaHealth = slaHealth,
                BasePayoutPerCycle = payoutCrHr,
                CurrentPayoutPerCycle = payoutCrHr,
                ReputationReward = 35 * tier,
                TotalEarnedCredits = (long)(elapsedDays * 3.2f * payoutCrHr),
                CyclesPaid = (int)(elapsedDays * 18),
                TermDays = termDays,
                ContractTermSeconds = termDays * MsrCalendarAndMarketMath.ContractDaySeconds,
                TermElapsedSeconds = elapsedDays * MsrCalendarAndMarketMath.ContractDaySeconds,
                BillingCadence = termDays >= 20 ? MsrBillingCadence.Weekly : MsrBillingCadence.Daily,
                LockedMarketRateMultiplier = lockedMkt,
                LiveUsageIndex = 0.86f,
                LiveRateCrHr = payoutCrHr * lockedMkt * 0.89f,
                HealthNote = slaHealth >= 95f ? "Nominal — meeting all SLA targets" : "Degraded SLA — inspect telemetry"
            };
            float worstDelay = 0f;
            for (int i = 0; i < vms.Length; i++)
            {
                c.Vms.Add(vms[i]);
                if (vms[i].EffectiveDelayMs > worstDelay) worstDelay = vms[i].EffectiveDelayMs;
            }
            c.WorstVmDelayMs = worstDelay;
            MsrHypervisorContext.ActiveContracts.Add(c);
            MsrHypervisorContext.NextContractId = Math.Max(MsrHypervisorContext.NextContractId, id + 1);
            return c;
        }

        private static MsrActiveContract AddBatchContract(
            int id, string client, string title, string prefix,
            MsrHostingPathKind path, int tier, MsrContractSize size,
            string groupName, long anchorRackId, int vlanId,
            float totalUnits, float progressUnits, float deadlineRemSec, float initialDeadlineSec,
            int rewardCr, MsrVmInstance[] vms)
        {
            var c = new MsrActiveContract
            {
                ContractId = id,
                ClientName = client,
                Title = title,
                VmPrefix = prefix,
                Path = path,
                Mode = MsrWorkloadMode.BatchJob,
                Tier = tier,
                Size = size,
                DiurnalProfile = MsrDiurnalProfile.AlwaysOn,
                GroupName = groupName,
                AnchorRackRefId = anchorRackId,
                VlanId = vlanId,
                Phase = MsrContractPhase.Running,
                AgeSeconds = initialDeadlineSec - deadlineRemSec,
                SlaHealth = 100f,
                BatchTotalUnits = totalUnits,
                BatchProgressUnits = progressUnits,
                BatchLastCheckpointUnits = Mathf.Floor(progressUnits / (totalUnits * 0.25f)) * (totalUnits * 0.25f),
                BatchDeadlineRemainingSec = deadlineRemSec,
                BatchInitialDeadlineSeconds = initialDeadlineSec,
                LiveBatchSpeedRatio = 1.12f,
                BasePayoutPerCycle = rewardCr,
                CurrentPayoutPerCycle = rewardCr,
                ReputationReward = 45 * tier,
                LockedMarketRateMultiplier = 1.08f,
                HealthNote = "Running ahead of schedule (1.12x pace)"
            };
            for (int i = 0; i < vms.Length; i++) c.Vms.Add(vms[i]);
            MsrHypervisorContext.ActiveContracts.Add(c);
            MsrHypervisorContext.NextContractId = Math.Max(MsrHypervisorContext.NextContractId, id + 1);
            return c;
        }

        private static void RegisterRdVm(
            long scopeId, string groupName, MsrResearchNode node, string name,
            MsrResearchRoleKind role, bool isCore, bool isSweep,
            int cpu, int ram, int gpu, int vram,
            MsrUnitSnapshot host, MsrRackSnapshot rack, float rpPerSec, float delayMs)
        {
            var vm = MakeVm(name, cpu, ram, gpu, vram, 4.0f, 1.5f, 0.2f, host, rack, 0.78f, delayMs, note: $"R&D Lab ({node.ShortLabel})");
            vm.VmId = -Math.Abs(vm.VmId);
            MsrHypervisorContext.RegisterRdVm(new MsrHypervisorEngine.MsrRdVmEntry
            {
                Vm = vm,
                ScopeId = scopeId,
                GroupName = groupName,
                ProjectTitle = node.Title,
                NodeId = node.Id,
                SlotKey = name,
                RoleKind = role,
                IsCoreFleet = isCore,
                IsSweepWorker = isSweep,
                HostRackRefId = rack.ReferenceId,
                EffectiveLoad = 0.78f,
                HostRpPerSec = rpPerSec,
                EffectiveDelayMs = delayMs,
                DesiredThisTick = true
            });
        }

        private static void SyncHostTelemetryFromVms()
        {
            for (int c = 0; c < MsrHypervisorContext.ActiveContracts.Count; c++)
            {
                MsrActiveContract ac = MsrHypervisorContext.ActiveContracts[c];
                for (int v = 0; v < ac.Vms.Count; v++)
                {
                    MsrVmInstance vm = ac.Vms[v];
                    long hid = vm.HostComputeRefId;
                    if (hid == 0L) continue;

                    if (!MsrHypervisorContext.VmsByHostRefId.TryGetValue(hid, out var list))
                    {
                        list = MsrHypervisorContext.RentVmHostList();
                        MsrHypervisorContext.VmsByHostRefId[hid] = list;
                    }
                    list.Add(vm);

                    if (vm.Status != MsrVmStatus.Offline)
                    {
                        MsrHypervisorContext.HostedLiveCustVmsByRefId.TryGetValue(hid, out int cnt);
                        MsrHypervisorContext.HostedLiveCustVmsByRefId[hid] = cnt + 1;

                        MsrHypervisorContext.HostAllocatedVcpuByRefId.TryGetValue(hid, out int vcpu);
                        MsrHypervisorContext.HostAllocatedVcpuByRefId[hid] = vcpu + vm.CpuCores;

                        MsrHypervisorContext.HostLiveCpuMhzByRefId.TryGetValue(hid, out float cmhz);
                        MsrHypervisorContext.HostLiveCpuMhzByRefId[hid] = cmhz + vm.LiveCpuMhz;

                        MsrHypervisorContext.HostAllocatedVgpuByRefId.TryGetValue(hid, out int vgpu);
                        MsrHypervisorContext.HostAllocatedVgpuByRefId[hid] = vgpu + vm.GpuCores;

                        MsrHypervisorContext.HostLiveGpuMhzByRefId.TryGetValue(hid, out float gmhz);
                        MsrHypervisorContext.HostLiveGpuMhzByRefId[hid] = gmhz + vm.LiveGpuMhz;

                        MsrHypervisorContext.HostCpuDelayMsByRefId.TryGetValue(hid, out float cdly);
                        if (vm.EffectiveDelayMs > cdly)
                            MsrHypervisorContext.HostCpuDelayMsByRefId[hid] = vm.EffectiveDelayMs;
                    }
                }
            }

            // Also include R&D VMs in host CPU/GPU allocation maps
            for (int i = 0; i < MsrHypervisorContext.ActiveRdVms.Count; i++)
            {
                MsrVmInstance vm = MsrHypervisorContext.ActiveRdVms[i].Vm;
                long hid = vm.HostComputeRefId;
                if (hid == 0L) continue;

                MsrHypervisorContext.HostAllocatedVcpuByRefId.TryGetValue(hid, out int vcpu);
                MsrHypervisorContext.HostAllocatedVcpuByRefId[hid] = vcpu + vm.CpuCores;

                MsrHypervisorContext.HostLiveCpuMhzByRefId.TryGetValue(hid, out float cmhz);
                MsrHypervisorContext.HostLiveCpuMhzByRefId[hid] = cmhz + vm.LiveCpuMhz;

                MsrHypervisorContext.HostAllocatedVgpuByRefId.TryGetValue(hid, out int vgpu);
                MsrHypervisorContext.HostAllocatedVgpuByRefId[hid] = vgpu + vm.GpuCores;

                MsrHypervisorContext.HostLiveGpuMhzByRefId.TryGetValue(hid, out float gmhz);
                MsrHypervisorContext.HostLiveGpuMhzByRefId[hid] = gmhz + vm.LiveGpuMhz;

                MsrHypervisorContext.HostCpuDelayMsByRefId.TryGetValue(hid, out float cdly);
                if (vm.EffectiveDelayMs > cdly)
                    MsrHypervisorContext.HostCpuDelayMsByRefId[hid] = vm.EffectiveDelayMs;
            }
        }

        private static void UnlockNodes(params MsrResearchNodeId[] ids)
        {
            for (int i = 0; i < ids.Length; i++)
            {
                MsrResearchNode n = MsrResearchEngine.GetNode(ids[i]);
                if (n == null) continue;
                n.Unlocked = true;
                n.Phase = MsrResearchPhase.Unlocked;
                n.DownloadDoneGb = n.DownloadDatasetGb;
                n.ProgressRp = n.RequiredRp;
                n.UploadDoneGb = n.UploadTelemetryGb;
                n.VerificationDoneSec = n.EffectiveVerifySeconds;
                n.AccumulatedStorageTb = 0f;
            }
        }

        private static void SetReputations(params int[] xps)
        {
            for (int i = 0; i < MsrHypervisorContext.Reputations.Length && i < xps.Length; i++)
            {
                MsrHypervisorContext.Reputations[i].Xp = xps[i];
                MsrHypervisorContext.Reputations[i].CompletedContracts = Math.Max(0, xps[i] / 45);
            }
        }

        private static void SeedMarket(double worldDays, int seed, int evA, int evB)
        {
            MsrGlobalMarketEngine.Reset(seed);
            MsrGlobalMarketEngine.WorldCalendarSeconds = worldDays * MsrCalendarAndMarketMath.ContractDaySeconds;
            MsrGlobalMarketEngine.ActiveEvents.Clear();
            if (evA >= 0)
            {
                MsrGlobalMarketEngine.ActiveEvents.Add(new MsrActiveMarketEvent
                {
                    CatalogId = evA,
                    TotalDurationSec = 5.0f * MsrCalendarAndMarketMath.ContractDaySeconds,
                    RemainingSec = 3.2f * MsrCalendarAndMarketMath.ContractDaySeconds
                });
            }
            if (evB >= 0)
            {
                MsrGlobalMarketEngine.ActiveEvents.Add(new MsrActiveMarketEvent
                {
                    CatalogId = evB,
                    TotalDurationSec = 4.0f * MsrCalendarAndMarketMath.ContractDaySeconds,
                    RemainingSec = 1.9f * MsrCalendarAndMarketMath.ContractDaySeconds
                });
            }
            MsrGlobalMarketEngine.BackfillHistoryFromCurrentClock();
            MsrGlobalMarketEngine.RecomputeLiveRates();
        }

        private static void SeedOffersAndHistory(bool includeHistory = true)
        {
            MsrStoryArcService.ResetWorldProgress();
            if (includeHistory)
            {
                MsrStoryArcService.ImportSerializedLine("story_oda_01");
                MsrStoryArcService.ImportSerializedLine("story_exmin_01");
            }

            MsrHypervisorContext.AvailableOffers.Clear();
            MsrHypervisorContext.NextOfferId = 100;
            MsrTenderBoardService.EnsureBoardPopulated();
            if (MsrHypervisorContext.AvailableOffers.Count >= 4)
            {
                MsrHypervisorContext.AvailableOffers[0].AgeOnBoardSec = 42f;
                MsrHypervisorContext.AvailableOffers[3].RemainingWindowSec = 215f;
            }
            MsrHypervisorContext.NextTenderArrivalSec = 148f;

            MsrHypervisorContext.RecentHistory.Clear();
            if (includeHistory)
            {
                MsrHypervisorContext.RecentHistory.Add(new MsrCompletedLogEntry
                {
                    ContractId = 98, Title = "Lorenz Spectrometer Calibration Batch", ClientName = "ExMin",
                    Path = MsrHostingPathKind.ScientificSims, Succeeded = true, TotalEarnedCredits = 3_420, RepDelta = +85,
                    OutcomeNote = "Batch completed (+3,420 Cr) — ExMin Exploration verified your calibration curves"
                });
                MsrHypervisorContext.RecentHistory.Add(new MsrCompletedLogEntry
                {
                    ContractId = 95, Title = "Stationeer Program Beacon Sync", ClientName = "ODA",
                    Path = MsrHostingPathKind.CloudVms, Succeeded = true, TotalEarnedCredits = 8_940, RepDelta = +75,
                    OutcomeNote = "MATURED: Term completed (4d) — ODA logged your outpost as a Certified Colonial Relay"
                });
                MsrHypervisorContext.RecentHistory.Add(new MsrCompletedLogEntry
                {
                    ContractId = 91, Title = "Kigamboni Chute Kinetic Stress Sim", ClientName = "TK Systems",
                    Path = MsrHostingPathKind.CadRendering, Succeeded = true, TotalEarnedCredits = 5_180, RepDelta = +80,
                    OutcomeNote = "Zero checkpoint rollbacks"
                });
            }
        }

        private static void SeedMockCreditCards(List<MsrCarriedCreditCard> dst, params int[] balances)
        {
            dst.Clear();
            string[] locs = { "Uniform", "Backpack", "Belt" };
            string[] names = { "Station Credit Card", "Reserve Vault Card", "Petty Cash Card" };
            for (int i = 0; i < balances.Length; i++)
            {
                int bal = Mathf.Clamp(balances[i], 0, MsrCreditCardPayout.MaxCardCurrency);
                dst.Add(new MsrCarriedCreditCard
                {
                    Card = null,
                    ReferenceId = 80_000L + i,
                    LocationLabel = locs[i % locs.Length],
                    CardLabel = names[i % names.Length],
                    CurrentCredits = bal,
                    FreeRoom = MsrCreditCardPayout.MaxCardCurrency - bal
                });
            }
        }

        private static void SeedTelemetryHistory(PreviewScenarioState state, MsrTelemetrySampler telemetry, int samples)
        {
            MsrNetworkSnapshot snap = state.PrimarySnapshot;
            List<MsrActiveContract> contracts = MsrHypervisorEngine.GetContractsForSnapshot(snap);
            List<MsrHypervisorEngine.MsrRdVmEntry> rdVms = MsrHypervisorEngine.GetRdVmsForSnapshot(snap);
            MsrNetworkLiveSummary baseSum = MsrTelemetrySampler.ComputeSummary(snap, contracts, rdVms);

            for (int i = 0; i < samples; i++)
            {
                float phase = i * 0.16f;
                float w1 = Mathf.Sin(phase) * 0.08f + Mathf.Sin(phase * 0.43f) * 0.05f;
                float w2 = Mathf.Cos(phase * 0.85f) * 0.06f;

                telemetry.PowerKw.Push(Mathf.Max(0.05f, baseSum.PowerKw * (1f + w1 * 0.6f)));
                telemetry.MaxRackTempC.Push(Mathf.Max(14f, baseSum.MaxRackTempC + w2 * 3.5f));
                telemetry.CpuUtilPct.Push(Mathf.Clamp(baseSum.CpuUtilPct * (1f + w1 * 1.4f), 0f, 100f));
                telemetry.RamUtilPct.Push(Mathf.Clamp(baseSum.RamUtilPct * (1f + w2 * 0.35f), 0f, 100f));
                telemetry.GpuUtilPct.Push(Mathf.Clamp(baseSum.GpuUtilPct * (1f + w1 * 1.2f), 0f, 100f));
                telemetry.SanUtilPct.Push(Mathf.Clamp(baseSum.SanUtilPct * (1f + (i / (float)samples - 0.5f) * 0.04f), 0f, 100f));
                telemetry.SlaIncomePerHr.Push(Mathf.Max(0f, baseSum.SlaIncomePerHr * (1f + w1 * 0.4f)));
                telemetry.WorstSlaPct.Push(Mathf.Clamp(baseSum.WorstSlaPct + w2 * 1.5f, 0f, 100f));
                telemetry.WanGbps.Push(Mathf.Max(0f, baseSum.LiveWanGbps * (1f + w1)));
                telemetry.LanGbps.Push(Mathf.Max(0f, baseSum.LiveLanGbps * (1f + w2)));
                telemetry.SanIoGBps.Push(Mathf.Max(0f, baseSum.LiveSanIo * (1f + w1 * 1.1f)));
                telemetry.MarketIndexPct.Push(baseSum.MarketIndexPct + Mathf.Sin(phase * 0.3f) * 2.2f);
                telemetry.PortfolioLockPct.Push(baseSum.PortfolioLockPct);
            }
            telemetry.RecordSample(snap);
        }

        // =====================================================================
        // LIVE KEPLERIAN SATELLITE DISH SIMULATION FOR UIPREVIEW SCENARIOS
        // =====================================================================
        private static readonly MsrSatelliteRelayState[] _previewRelays =
            new MsrSatelliteRelayState[MsrSatelliteOrbitalMath.MaxRelayCount];
        private static MsrSatelliteDishEval[] _previewEvalScratch = new MsrSatelliteDishEval[16];

        private static void SeedPreviewSatellites(PreviewScenarioState state)
        {
            if (state == null || state.PrimarySnapshot == null) return;
            state.SiteSatellites.Clear();

            // Showcase different planetary orbital regimes across the 5 UiPreview scenarios!
            switch (state.Kind)
            {
                case PreviewScenarioKind.Starter_Onboarding:         state.PlanetPreset = MsrPlanetPreset.Moon;   break;
                case PreviewScenarioKind.Faults_And_Contention:      state.PlanetPreset = MsrPlanetPreset.Venus;  break;
                case PreviewScenarioKind.Stress_50_Racks:            state.PlanetPreset = MsrPlanetPreset.Vulcan; break;
                case PreviewScenarioKind.Storage_HA_And_Replication: state.PlanetPreset = MsrPlanetPreset.Europa; break;
                default:                                             state.PlanetPreset = MsrPlanetPreset.Mars;   break;
            }
            MsrPlanetOrbitalProfile prof = MsrSatelliteOrbitalMath.GetPresetProfile(state.PlanetPreset);
            MsrSatelliteDishService.SetPreviewPlanetProfile(in prof);

            MsrNetworkSnapshot primary = state.PrimarySnapshot;
            var pSite = new PreviewSiteSatelliteSpec
            {
                Snapshot = primary,
                RawWanCardGbps = Math.Max(primary.RawWanCardBandwidthGbps, primary.TotalWanBandwidthGbps),
                RawWanCardTier = Math.Max(1, primary.BestWanTier),
                EnvPropagation01 = 0.96f,
                IsStormActive = false
            };

            switch (state.Kind)
            {
                case PreviewScenarioKind.Starter_Onboarding:
                    pSite.EnvPropagation01 = 1.00f; // Vacuum moon starter
                    pSite.Dishes.Add(new PreviewMockDishSpec
                    {
                        RefId = NextId(), DisplayName = "ROOF-SAT-01", Tier = MsrSatelliteDishTier.Small,
                        TargetMode = PreviewDishTargetMode.TrackGeoAlpha, SettingWatts = 200f, YawOffsetDeg = 0f
                    });
                    break;

                case PreviewScenarioKind.Faults_And_Contention:
                    pSite.EnvPropagation01 = 0.66f; // Active Mars dust storm RF attenuation!
                    pSite.IsStormActive = true;
                    pSite.Dishes.Add(new PreviewMockDishSpec
                    {
                        RefId = NextId(), DisplayName = "SAT-IGSO-01", Tier = MsrSatelliteDishTier.Medium,
                        TargetMode = PreviewDishTargetMode.TrackIgso, SettingWatts = 680f, YawOffsetDeg = 90f, AimErrorDeg = 2.5f
                    });
                    pSite.Dishes.Add(new PreviewMockDishSpec
                    {
                        RefId = NextId(), DisplayName = "SAT-BAY-OBSTRUCTED", Tier = MsrSatelliteDishTier.Large,
                        TargetMode = PreviewDishTargetMode.TrackIgso, SettingWatts = 3500f, YawOffsetDeg = 180f, IsObstructed = true
                    });
                    pSite.Dishes.Add(new PreviewMockDishSpec
                    {
                        RefId = NextId(), DisplayName = "SAT-MISALIGNED", Tier = MsrSatelliteDishTier.Small,
                        TargetMode = PreviewDishTargetMode.TrackGeoAlpha, SettingWatts = 200f, YawOffsetDeg = 270f, AimErrorDeg = 28f
                    });
                    break;

                case PreviewScenarioKind.Stress_50_Racks:
                    pSite.EnvPropagation01 = 0.95f;
                    pSite.Dishes.Add(new PreviewMockDishSpec
                    {
                        RefId = NextId(), DisplayName = "MEGA-IGSO-01", Tier = MsrSatelliteDishTier.Large,
                        TargetMode = PreviewDishTargetMode.TrackIgso, SettingWatts = 4000f, YawOffsetDeg = 0f
                    });
                    pSite.Dishes.Add(new PreviewMockDishSpec
                    {
                        RefId = NextId(), DisplayName = "MEGA-IGSO-02", Tier = MsrSatelliteDishTier.Large,
                        TargetMode = PreviewDishTargetMode.TrackIgso, SettingWatts = 4000f, YawOffsetDeg = 90f
                    });
                    pSite.Dishes.Add(new PreviewMockDishSpec
                    {
                        RefId = NextId(), DisplayName = "MEGA-LEO-A1", Tier = MsrSatelliteDishTier.Medium,
                        TargetMode = PreviewDishTargetMode.TrackLeoOdd, SettingWatts = 1500f, YawOffsetDeg = 0f
                    });
                    pSite.Dishes.Add(new PreviewMockDishSpec
                    {
                        RefId = NextId(), DisplayName = "MEGA-LEO-B1", Tier = MsrSatelliteDishTier.Medium,
                        TargetMode = PreviewDishTargetMode.TrackLeoEven, SettingWatts = 1500f, YawOffsetDeg = 180f
                    });
                    pSite.Dishes.Add(new PreviewMockDishSpec
                    {
                        RefId = NextId(), DisplayName = "MEGA-LEO-A2", Tier = MsrSatelliteDishTier.Medium,
                        TargetMode = PreviewDishTargetMode.TrackLeoOdd, SettingWatts = 1500f, YawOffsetDeg = 90f
                    });
                    pSite.Dishes.Add(new PreviewMockDishSpec
                    {
                        RefId = NextId(), DisplayName = "MEGA-LEO-B2", Tier = MsrSatelliteDishTier.Medium,
                        TargetMode = PreviewDishTargetMode.TrackLeoEven, SettingWatts = 1500f, YawOffsetDeg = 270f
                    });
                    pSite.Dishes.Add(new PreviewMockDishSpec
                    {
                        RefId = NextId(), DisplayName = "NPC-TRADER-01", Tier = MsrSatelliteDishTier.Small,
                        TargetMode = PreviewDishTargetMode.VanillaTrading, SettingWatts = 200f, YawOffsetDeg = 0f, IsIgnoredTrading = true
                    });
                    break;

                case PreviewScenarioKind.Storage_HA_And_Replication:
                    pSite.EnvPropagation01 = 0.96f;
                    pSite.Dishes.Add(new PreviewMockDishSpec
                    {
                        RefId = NextId(), DisplayName = "SAN-IGSO-01", Tier = MsrSatelliteDishTier.Large,
                        TargetMode = PreviewDishTargetMode.TrackIgso, SettingWatts = 4000f, YawOffsetDeg = 90f
                    });
                    pSite.Dishes.Add(new PreviewMockDishSpec
                    {
                        RefId = NextId(), DisplayName = "SAN-LEO-A", Tier = MsrSatelliteDishTier.Medium,
                        TargetMode = PreviewDishTargetMode.TrackLeoOdd, SettingWatts = 1500f, YawOffsetDeg = 0f
                    });
                    pSite.Dishes.Add(new PreviewMockDishSpec
                    {
                        RefId = NextId(), DisplayName = "SAN-LEO-B", Tier = MsrSatelliteDishTier.Medium,
                        TargetMode = PreviewDishTargetMode.TrackLeoEven, SettingWatts = 1500f, YawOffsetDeg = 270f
                    });
                    break;

                default: // MidGame_Blades_And_Labs
                    pSite.EnvPropagation01 = 0.96f;
                    pSite.Dishes.Add(new PreviewMockDishSpec
                    {
                        RefId = NextId(), DisplayName = "ROOF-IGSO-01", Tier = MsrSatelliteDishTier.Large,
                        TargetMode = PreviewDishTargetMode.TrackIgso, SettingWatts = 4000f, YawOffsetDeg = 90f
                    });
                    pSite.Dishes.Add(new PreviewMockDishSpec
                    {
                        RefId = NextId(), DisplayName = "ROOF-LEO-A", Tier = MsrSatelliteDishTier.Medium,
                        TargetMode = PreviewDishTargetMode.TrackLeoOdd, SettingWatts = 1500f, YawOffsetDeg = 0f
                    });
                    pSite.Dishes.Add(new PreviewMockDishSpec
                    {
                        RefId = NextId(), DisplayName = "ROOF-LEO-B", Tier = MsrSatelliteDishTier.Medium,
                        TargetMode = PreviewDishTargetMode.TrackLeoEven, SettingWatts = 1500f, YawOffsetDeg = 180f
                    });
                    pSite.Dishes.Add(new PreviewMockDishSpec
                    {
                        RefId = NextId(), DisplayName = "TRADER-DISH-01", Tier = MsrSatelliteDishTier.Small,
                        TargetMode = PreviewDishTargetMode.VanillaTrading, SettingWatts = 200f, YawOffsetDeg = 0f, IsIgnoredTrading = true
                    });
                    break;
            }
            state.SiteSatellites.Add(pSite);

            // Also populate any linked federated sites (e.g. VAULT-NORTH in Mid-Game scenario)
            for (int i = 0; i < state.LinkedSites.Count; i++)
            {
                MsrNetworkSnapshot remote = state.LinkedSites[i]?.Snapshot;
                if (remote == null || remote == primary) continue;
                var rSite = new PreviewSiteSatelliteSpec
                {
                    Snapshot = remote,
                    RawWanCardGbps = Math.Max(remote.RawWanCardBandwidthGbps, remote.TotalWanBandwidthGbps),
                    RawWanCardTier = Math.Max(1, remote.BestWanTier),
                    EnvPropagation01 = 0.96f,
                    IsStormActive = false
                };
                rSite.Dishes.Add(new PreviewMockDishSpec
                {
                    RefId = NextId(), DisplayName = "VAULT-SAT-01", Tier = MsrSatelliteDishTier.Medium,
                    TargetMode = PreviewDishTargetMode.TrackGeoAlpha, SettingWatts = 1500f, YawOffsetDeg = 270f
                });
                state.SiteSatellites.Add(rSite);
            }

            UpdatePreviewSatellites(state);
        }

        private static void UpdatePreviewSatellites(PreviewScenarioState state)
        {
            if (state == null || state.SiteSatellites.Count == 0) return;

            MsrPlanetOrbitalProfile prof = MsrSatelliteOrbitalMath.GetPresetProfile(state.PlanetPreset);
            MsrSatelliteDishService.SetPreviewPlanetProfile(in prof);

            int activeCount = MsrSatelliteOrbitalMath.EvaluateRelays(
                in prof,
                MsrGlobalMarketEngine.WorldMarketSeed,
                MsrGlobalMarketEngine.WorldCalendarSeconds,
                _previewRelays);

            int leoStart = MsrSatelliteOrbitalMath.GetLeoStartIndex(prof.Regime);

            // Best deep-space relays (for MovingLagrangePlanet like Vulcan/Venus, pick highest currently visible!)
            int primaryDeepIdx = 0;
            int secondaryDeepIdx = Math.Min(1, Math.Max(0, leoStart - 1));
            if (prof.Regime == MsrOrbitalRegime.MovingLagrangePlanet)
            {
                float e1 = -999f, e2 = -999f;
                for (int di = 0; di < leoStart && di < activeCount; di++)
                {
                    if (_previewRelays[di].ElevationDeg > e1)
                    {
                        e2 = e1; secondaryDeepIdx = primaryDeepIdx;
                        e1 = _previewRelays[di].ElevationDeg; primaryDeepIdx = di;
                    }
                    else if (_previewRelays[di].ElevationDeg > e2)
                    {
                        e2 = _previewRelays[di].ElevationDeg; secondaryDeepIdx = di;
                    }
                }
            }

            // Pick best Plane A, best Plane B, and best overall Walker(8/2/1) LEO satellite
            int bestLeoIdx = leoStart, bestPlaneA = leoStart, bestPlaneB = Math.Min(leoStart + 4, activeCount - 1);
            float bestLeoEl = -999f, bestAEl = -999f, bestBEl = -999f;
            for (int li = leoStart; li < activeCount; li++)
            {
                float el = _previewRelays[li].ElevationDeg;
                if (el > bestLeoEl) { bestLeoEl = el; bestLeoIdx = li; }
                if (_previewRelays[li].LeoPlane == 0 && el > bestAEl) { bestAEl = el; bestPlaneA = li; }
                if (_previewRelays[li].LeoPlane == 1 && el > bestBEl) { bestBEl = el; bestPlaneB = li; }
            }

            float maxAimZen = Math.Max(10f, 90f - prof.HorizonMaskDeg - 1f);

            for (int s = 0; s < state.SiteSatellites.Count; s++)
            {
                PreviewSiteSatelliteSpec site = state.SiteSatellites[s];
                MsrNetworkSnapshot snap = site.Snapshot;
                if (snap == null) continue;

                int count = site.Dishes.Count;
                if (_previewEvalScratch.Length < count)
                    _previewEvalScratch = new MsrSatelliteDishEval[Math.Max(16, count * 2)];

                snap.SatelliteDishes.Clear();
                for (int i = 0; i < count; i++)
                {
                    PreviewMockDishSpec spec = site.Dishes[i];
                    MsrSatelliteDishSpecs dSpecs = MsrSatelliteOrbitalMath.GetDishSpecs(spec.Tier);
                    float minW = dSpecs.MinDatacenterWatts;
                    float maxW = dSpecs.MaxDatacenterWatts;
                    float clampedW = Mathf.Clamp(spec.SettingWatts, minW, maxW);

                    MsrSatelliteRelayState targetRelay;
                    switch (spec.TargetMode)
                    {
                        case PreviewDishTargetMode.TrackIgso:
                            targetRelay = _previewRelays[secondaryDeepIdx];
                            break;
                        case PreviewDishTargetMode.TrackLeoOdd:
                            targetRelay = _previewRelays[bestPlaneA];
                            break;
                        case PreviewDishTargetMode.TrackLeoEven:
                            targetRelay = _previewRelays[bestPlaneB];
                            break;
                        case PreviewDishTargetMode.TrackLeoBest:
                            targetRelay = _previewRelays[bestLeoIdx];
                            break;
                        default:
                            targetRelay = _previewRelays[primaryDeepIdx];
                            break;
                    }

                    float aimAz = spec.TargetMode == PreviewDishTargetMode.VanillaTrading
                        ? 42f
                        : MsrSatelliteOrbitalMath.Wrap360(targetRelay.AzimuthDeg + spec.AimErrorDeg);
                    float aimZen = spec.TargetMode == PreviewDishTargetMode.VanillaTrading
                        ? 45f
                        : Mathf.Clamp(targetRelay.ZenithDeg, 0f, maxAimZen);
                    float aimEl = 90f - aimZen;

                    MsrSatelliteOrbitalMath.SkyAnglesToDirection(aimAz, aimEl, out float ax, out float ay, out float az);

                    MsrSatelliteDishEval eval = MsrSatelliteOrbitalMath.EvaluateDishRfLink(
                        spec.Tier, spec.IsOnline, spec.IsIgnoredTrading, spec.IsObstructed,
                        ax, ay, az,
                        clampedW, minW, maxW,
                        site.EnvPropagation01, _previewRelays, activeCount,
                        prof.HorizonMaskDeg, prof.FullSkyElevDeg);
                    _previewEvalScratch[i] = eval;

                    var info = new MsrSatelliteDishLiveInfo
                    {
                        ReferenceId = spec.RefId,
                        ScopeId = snap.ScopeId,
                        DisplayName = spec.DisplayName,
                        Tier = spec.Tier,
                        IsOnline = spec.IsOnline,
                        IsIgnoredTrading = spec.IsIgnoredTrading,
                        IsObstructed = spec.IsObstructed,
                        SettingWatts = clampedW,
                        RawDialWatts = spec.SettingWatts,
                        MinWatts = minW,
                        MaxWatts = maxW,
                        LiveTransmitWatts = (!spec.IsIgnoredTrading && spec.IsOnline) ? clampedW : 0f,
                        RawLocalHorizontalDeg = MsrSatelliteOrbitalMath.Wrap360(aimAz - spec.YawOffsetDeg),
                        RawLocalVerticalDeg = aimZen,
                        WorldAimAzimuthDeg = aimAz,
                        WorldAimElevationDeg = aimEl,
                        WorldAimZenithDeg = aimZen,
                        CalibratedAzOffsetDeg = spec.YawOffsetDeg,
                        HasCalibratedOffset = true,
                        TargetPrimaryDeepLocalH = MsrSatelliteOrbitalMath.Wrap360(_previewRelays[primaryDeepIdx].AzimuthDeg - spec.YawOffsetDeg),
                        TargetPrimaryDeepLocalV = _previewRelays[primaryDeepIdx].ZenithDeg,
                        TargetPrimaryDeepCode = _previewRelays[primaryDeepIdx].Code,
                        TargetPrimaryDeepVisible = _previewRelays[primaryDeepIdx].IsAboveHorizon,
                        TargetSecondaryDeepLocalH = MsrSatelliteOrbitalMath.Wrap360(_previewRelays[secondaryDeepIdx].AzimuthDeg - spec.YawOffsetDeg),
                        TargetSecondaryDeepLocalV = _previewRelays[secondaryDeepIdx].ZenithDeg,
                        TargetSecondaryDeepCode = _previewRelays[secondaryDeepIdx].Code,
                        TargetSecondaryDeepVisible = _previewRelays[secondaryDeepIdx].IsAboveHorizon,
                        TargetBestLeoLocalH = MsrSatelliteOrbitalMath.Wrap360(_previewRelays[bestLeoIdx].AzimuthDeg - spec.YawOffsetDeg),
                        TargetBestLeoLocalV = _previewRelays[bestLeoIdx].ZenithDeg,
                        TargetBestLeoCode = _previewRelays[bestLeoIdx].Code,
                        TargetBestLeoVisible = _previewRelays[bestLeoIdx].IsAboveHorizon,
                        Eval = eval
                    };
                    snap.SatelliteDishes.Add(info);
                }

                float c1 = 0f, c2 = 0f, c3 = 0f, c4 = 0f;
                for (int r = 0; r < snap.Racks.Count; r++)
                {
                    MsrRackSnapshot rk = snap.Racks[r];
                    if (!rk.IsOnline || rk.IsHalted) continue;
                    for (int u = 0; u < rk.Units.Count; u++)
                    {
                        MsrUnitSnapshot un = rk.Units[u];
                        if (un.Kind != MsrUnitKind.WanRouter1U && un.Kind != MsrUnitKind.Network1U) continue;
                        for (int sl = 0; sl < un.Slots.Count; sl++)
                        {
                            MsrSlotSnapshot ss = un.Slots[sl];
                            if (ss.IsOccupied && ss.InstalledKind == MsrComponentKind.WanModule)
                            {
                                MsrWanSpec ws = MsrHardwareSpecs.GetWan(ss.InstalledTier);
                                if (ws.Tier >= 4) c4 += ws.BandwidthGbps;
                                else if (ws.Tier == 3) c3 += ws.BandwidthGbps;
                                else if (ws.Tier == 2) c2 += ws.BandwidthGbps;
                                else c1 += ws.BandwidthGbps;
                            }
                        }
                    }
                }
                if (c1 + c2 + c3 + c4 <= 0.001f && site.RawWanCardGbps > 0.001f)
                {
                    if (site.RawWanCardTier >= 4) c4 = site.RawWanCardGbps;
                    else if (site.RawWanCardTier == 3) c3 = site.RawWanCardGbps;
                    else if (site.RawWanCardTier == 2) c2 = site.RawWanCardGbps;
                    else c1 = site.RawWanCardGbps;
                }

                MsrSiteSatelliteSummary summary = MsrSatelliteOrbitalMath.AggregateSiteWanWithDishes(
                    MsrSatelliteDishMode.Enforced,
                    c1, c2, c3, c4,
                    hasExistingActiveContracts: true,
                    siteEverHadClaimedDish: count > 0,
                    site.EnvPropagation01,
                    site.IsStormActive,
                    _previewEvalScratch,
                    count);

                summary.IsAlmanacSynced = true;
                summary.AlmanacRemainingDays = (float)MsrSatelliteOrbitalMath.AlmanacCacheDays;
                summary.AlmanacSyncProgress01 = 1f;

                snap.RawWanCardBandwidthGbps = c1 + c2 + c3 + c4;
                snap.SatelliteSummary = summary;
                snap.WanRfJitterMs = summary.AverageRfJitterMs;
                snap.TotalWanBandwidthGbps = summary.EffectiveWanBandwidthGbps;
                snap.BestWanTier = summary.EffectiveWanTier;
                snap.BestWanLatencyMs = summary.EffectiveWanLatencyMs;

                PopulatePreviewEnterpriseFabric(snap, in summary.TieredWan);
            }
        }

        private static void PopulatePreviewEnterpriseFabric(MsrNetworkSnapshot snap, in MsrTieredWanResult tieredWan)
        {
            if (snap == null) return;
            MsrSiteEnterpriseFabric fab = snap.LiveEnterpriseFabric ?? new MsrSiteEnterpriseFabric();
            fab.ResetForTick();
            fab.TieredWan = tieredWan;

            MsrSiteNetworkConfig siteCfg = MsrHypervisorEngine.FindSiteNetworkConfig(snap.ScopeId);
            for (int r = 0; r < snap.Racks.Count; r++)
            {
                MsrRackSnapshot rk = snap.Racks[r];
                bool rackOnline = rk.IsOnline && !rk.IsHalted;
                for (int u = 0; u < rk.Units.Count; u++)
                {
                    MsrUnitSnapshot un = rk.Units[u];
                    switch (un.Kind)
                    {
                        case MsrUnitKind.AccessSwitch1U:
                            fab.AddAccessSwitch(new MsrAccessSwitchNode
                            {
                                UnitRefId = un.ReferenceId,
                                RackRefId = rk.ReferenceId,
                                PowerFeedIndex = rk.PowerFeedIndex,
                                TotalPorts = un.Specs.LanMaxServers,
                                UplinkGbps = un.Specs.LanFabricGbps,
                                IsOnline = rackOnline && un.Specs.LanMaxServers > 0,
                                IsStarterChassis = false
                            });
                            break;

                        case MsrUnitKind.Network1U:
                            fab.StarterChassisCount++;
                            if (rackOnline) fab.OnlineStarterChassisCount++;
                            if (un.Specs.LanMaxServers > 0)
                            {
                                fab.AddAccessSwitch(new MsrAccessSwitchNode
                                {
                                    UnitRefId = un.ReferenceId,
                                    RackRefId = rk.ReferenceId,
                                    PowerFeedIndex = rk.PowerFeedIndex,
                                    TotalPorts = un.Specs.LanMaxServers,
                                    UplinkGbps = un.Specs.LanFabricGbps,
                                    IsOnline = rackOnline,
                                    IsStarterChassis = true
                                });
                            }
                            if (un.FirewallCount > 0)
                            {
                                MsrFirewallSpec fs = MsrHardwareSpecs.GetFirewall(1);
                                fab.AddFirewall(new MsrFirewallNode
                                {
                                    UnitRefId = un.ReferenceId,
                                    RackRefId = rk.ReferenceId,
                                    PowerFeedIndex = rk.PowerFeedIndex,
                                    InspectedGbps = fs.InspectedGbps * un.FirewallCount,
                                    MaxVlans = fs.MaxVlans * un.FirewallCount,
                                    MaxTunnels = fs.MaxTunnels * un.FirewallCount,
                                    CryptoOverheadMult = fs.CryptoOverheadMult,
                                    BestTier = 1,
                                    IsOnline = rackOnline,
                                    HasInstalledModule = true,
                                    IsStarterLegacyModule = true,
                                    HasPin = snap.HasPin,
                                    WirelessEnabled = snap.WirelessEnabled
                                });
                            }
                            break;

                        case MsrUnitKind.CoreSwitch2U:
                            fab.AddCoreSwitch(new MsrCoreSwitchNode
                            {
                                UnitRefId = un.ReferenceId,
                                RackRefId = rk.ReferenceId,
                                PowerFeedIndex = rk.PowerFeedIndex,
                                TrunkPorts = un.Specs.CoreTrunkPorts,
                                BackplaneGbps = un.Specs.CoreBackplaneGbps,
                                IsOnline = rackOnline && un.Specs.CoreTrunkPorts > 0
                            });
                            break;

                        case MsrUnitKind.WanRouter1U:
                            fab.WanRouterCount++;
                            if (rackOnline && un.WanCount > 0) fab.OnlineWanRouterCount++;
                            break;

                        case MsrUnitKind.FirewallAppliance1U:
                            _previewFwMeta.TryGetValue(un.ReferenceId, out PreviewFirewallMeta meta);
                            float fwGbps = 0f;
                            int fwVlans = 0, fwTuns = 0, bestT = 0;
                            float bestOh = 1.40f;
                            for (int sl = 0; sl < un.Slots.Count; sl++)
                            {
                                if (un.Slots[sl].IsOccupied && un.Slots[sl].InstalledKind == MsrComponentKind.FirewallModule)
                                {
                                    MsrFirewallSpec fs = MsrHardwareSpecs.GetFirewall(un.Slots[sl].InstalledTier);
                                    fwGbps += fs.InspectedGbps;
                                    fwVlans += fs.MaxVlans;
                                    fwTuns += fs.MaxTunnels;
                                    if (fs.Tier > bestT) { bestT = fs.Tier; bestOh = fs.CryptoOverheadMult; }
                                }
                            }
                            fab.AddFirewall(new MsrFirewallNode
                            {
                                UnitRefId = un.ReferenceId,
                                RackRefId = rk.ReferenceId,
                                PowerFeedIndex = rk.PowerFeedIndex,
                                InspectedGbps = fwGbps,
                                MaxVlans = fwVlans,
                                MaxTunnels = fwTuns,
                                CryptoOverheadMult = bestOh,
                                BestTier = bestT,
                                IsOnline = rackOnline,
                                HasInstalledModule = un.FirewallCount > 0,
                                IsStarterLegacyModule = false,
                                HasPin = meta.HasPin,
                                WirelessEnabled = meta.WirelessEnabled,
                                IsDedicated = meta.IsDedicated,
                                BoundContractId = meta.BoundContractId
                            });
                            break;

                        case MsrUnitKind.BladeChassis4U:
                            if (rackOnline && un.SeatedBladeCount > 0)
                                fab.PopulatedBladeEnclosureCount++;
                            break;

                        case MsrUnitKind.Compute1U:
                        case MsrUnitKind.Compute2U:
                        case MsrUnitKind.Storage2U:
                            fab.AddManagedServer(new MsrServerAccessInput
                            {
                                UnitRefId = un.ReferenceId,
                                RackRefId = rk.ReferenceId,
                                PinnedSwitchRefId = siteCfg != null ? siteCfg.GetServerAccessPin(un.ReferenceId) : 0L,
                                DualHomedRequested = siteCfg != null && siteCfg.IsServerDualHomed(un.ReferenceId),
                                IsOnline = rackOnline
                            });
                            break;
                    }
                }
            }

            fab.Access = MsrNetworkFabricMath.EvaluateAccessSwitching(
                fab.AccessSwitches, fab.AccessSwitchCount,
                fab.ServerInputs, fab.ServerCount,
                fab.ServerAssignments);

            float siteWan = 0f, siteEncWan = 0f, crossLan = 0f;
            List<MsrActiveContract> cons = MsrHypervisorEngine.GetContractsForSnapshot(snap);
            for (int i = 0; i < cons.Count; i++)
            {
                MsrActiveContract c = cons[i];
                float w = Math.Max(0.4f, c.TotalLiveWanGbps);
                siteWan += w;
                if (c.RequiresPinFirewall || c.RequiresBlackBoxL2) siteEncWan += w;
                crossLan += Math.Max(1.5f, c.TotalLiveStorageIoGbps * 4f);
            }
            fab.CrossSwitchLanGbps = crossLan;
            fab.NorthSouthSharedWanGbps = siteWan;
            fab.NorthSouthSharedEncryptedGbps = siteEncWan;
            for (int s = 0; s < fab.AccessSwitchCount; s++)
            {
                if (fab.AccessSwitches[s].IsOnline && fab.AccessSwitches[s].AttachedServerCount > 0)
                    fab.AccessSwitches[s].LiveUplinkTrafficGbps = Math.Min(fab.AccessSwitches[s].UplinkGbps * 0.45f, fab.AccessSwitches[s].AttachedServerCount * 2.4f);
            }
            fab.FinalizeLiveTrafficPhysics(siteWan, siteEncWan);
            snap.LiveEnterpriseFabric = fab;
        }
    }
}
