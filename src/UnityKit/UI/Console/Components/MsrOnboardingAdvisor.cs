using System;
using System.Collections.Generic;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    internal readonly struct MsrCommissioningStep
    {
        public readonly int StepNumber;
        public readonly string Title;
        public readonly bool IsComplete;
        public readonly string StatusHint;
        public readonly string PrimaryLabel;
        public readonly bool PrimaryEmphasized;
        public readonly bool PrimaryRequiresControl;
        public readonly Action<MsrConsoleContext> OnPrimary;
        public readonly string SecondaryLabel;
        public readonly Action<MsrConsoleContext> OnSecondary;

        public MsrCommissioningStep(
            int stepNumber,
            string title,
            bool isComplete,
            string statusHint,
            string primaryLabel = null,
            bool primaryEmphasized = false,
            bool primaryRequiresControl = false,
            Action<MsrConsoleContext> onPrimary = null,
            string secondaryLabel = null,
            Action<MsrConsoleContext> onSecondary = null)
        {
            StepNumber = stepNumber;
            Title = title ?? string.Empty;
            IsComplete = isComplete;
            StatusHint = statusHint ?? string.Empty;
            PrimaryLabel = primaryLabel ?? string.Empty;
            PrimaryEmphasized = primaryEmphasized;
            PrimaryRequiresControl = primaryRequiresControl;
            OnPrimary = onPrimary;
            SecondaryLabel = secondaryLabel ?? string.Empty;
            OnSecondary = onSecondary;
        }
    }

    /// <summary>
    /// Live onboarding evaluator for Overview's 5-step commissioning checklist.
    /// </summary>
    internal static class MsrOnboardingAdvisor
    {
        public static bool HasWorldGraduated()
        {
            if (MsrHypervisorContext.RecentHistory.Count > 0 ||
                MsrHypervisorContext.AccountCredits != 0L ||
                MsrResearchEngine.CountUnlockedNodes() > 0)
                return true;

            MsrPathReputation[] reps = MsrHypervisorEngine.Reputations;
            for (int i = 0; i < reps.Length; i++)
            {
                if (reps[i].CompletedContracts > 0)
                    return true;
            }
            return false;
        }

        public static bool ShouldShowCommissioningGuide(MsrNetworkSnapshot snap, bool forceShowLocal)
        {
            if (forceShowLocal) return true;
            if (MsrHypervisorContext.OnboardingDismissed) return false;
            return !HasWorldGraduated();
        }

        public static bool IsGroupRdContributingOnSnapshot(MsrNetworkSnapshot snap, MsrNetworkLiveSummary live)
        {
            if (live.RdVmCount > 0) return true;
            if (snap == null) return false;

            long scopeId = MsrHypervisorEngine.GetNetworkScopeId(snap);
            bool hasActiveNode = MsrResearchEngine.GetActiveNode() != null;
            for (int i = 0; i < snap.Groups.Count; i++)
            {
                string gName = snap.Groups[i].GroupName;
                if (MsrResearchEngine.TryGetGroupTelemetry(scopeId, gName, out MsrGroupRdTelemetry tel) && tel.RpPerSec > 0.01f)
                    return true;
                if (hasActiveNode && MsrHypervisorEngine.IsClusterResearchLab(scopeId, gName))
                    return true;
            }
            return false;
        }

        public static int EvaluateCommissioning(
            MsrNetworkSnapshot snap,
            MsrNetworkLiveSummary live,
            MsrCommissioningStep[] dst5)
        {
            if (dst5 == null || dst5.Length < 5) return 0;

            if (snap == null)
            {
                for (int i = 0; i < 5; i++)
                    dst5[i] = new MsrCommissioningStep(i + 1, "Waiting for Snapshot", false, "No network snapshot");
                return 0;
            }

            // Step 1: Pressurized & Powered 12U Rack
            MsrRackSnapshot healthyRack = FindOnlineHealthyRack(snap);
            MsrRackSnapshot inspectTarget = FindFirstFaultedOrAnyRack(snap);
            bool step1Ok = snap.OnlineRacks > 0 && healthyRack != null;
            string step1Hint;
            if (step1Ok)
            {
                step1Hint = $"{snap.OnlineRacks}/{snap.TotalRacks} rack online ({healthyRack.AmbientPressureKpa:F0} kPa · {healthyRack.ChassisTempC:F1}°C)";
            }
            else if (snap.TotalRacks == 0)
            {
                step1Hint = "Wire Data Cable from Computer to a 12U Rack DATA port";
            }
            else
            {
                step1Hint = DescribeRackBlocker(inspectTarget);
            }
            long inspectRackId = inspectTarget != null ? inspectTarget.ReferenceId : 0L;
            dst5[0] = new MsrCommissioningStep(
                1,
                "Pressurized & Powered 12U Rack",
                step1Ok,
                step1Hint,
                primaryLabel: snap.TotalRacks > 0 ? "Inspect Rack" : null,
                onPrimary: snap.TotalRacks > 0 ? (Action<MsrConsoleContext>)(c => c.InspectRack(inspectRackId)) : null);

            // Step 2: Assemble & Mount Compute Server
            bool step2Ok = snap.TotalCpuCores > 0 && snap.TotalRamGb > 0;
            string step2Hint;
            if (step2Ok)
            {
                step2Hint = $"{snap.TotalCpuCores} pCPU · {MsrHardwareSpecs.FormatCapacityGb(snap.TotalRamGb)} RAM online";
            }
            else if (snap.ComputeServers == 0 && snap.BladeEnclosures == 0)
            {
                step2Hint = "Assemble a 1U or 2U Compute Server (CPU + RAM) on the Workbench & mount it";
            }
            else if (snap.TotalCpus == 0 || snap.TotalRams == 0)
            {
                step2Hint = "Mounted server is missing CPU or ECC RAM — pack with Wrench & populate on Workbench";
            }
            else
            {
                step2Hint = "Bring the rack hosting your Compute Server online & pressurized";
            }
            dst5[1] = new MsrCommissioningStep(
                2,
                "Assemble & Mount Compute Server",
                step2Ok,
                step2Hint,
                primaryLabel: "Hardware",
                onPrimary: c => c.SwitchTab(MsrConsoleTabId.Hardware));

            // Step 3: Mount SAN Storage, Network Fabric & Satellite Dish
            bool hasSan = snap.TotalStorageTb >= 4f;
            bool hasLan = snap.TotalLanMaxServers > 0 && !snap.LanCapacityShortfall;
            bool coreMissing = snap.LiveEnterpriseFabric != null && snap.LiveEnterpriseFabric.Core.CoreRequiredMissing;
            bool hasWan = snap.TotalWanBandwidthGbps >= 1f;
            bool dishesEnforced = MsrConfig.SatelliteDishMode == MsrSatelliteDishMode.Enforced;
            bool wanCardsPresentButDishNeeded = !hasWan && dishesEnforced && snap.RawWanCardBandwidthGbps >= 1f;
            bool step3Ok = hasSan && hasLan && !coreMissing && hasWan;
            string step3Hint;
            if (step3Ok)
            {
                step3Hint = $"{MsrHardwareSpecs.FormatStorageTb(snap.TotalStorageTb)} SAN · {snap.ManagedServers}/{snap.TotalLanMaxServers} LAN · {snap.TotalWanBandwidthGbps:F0} Gbps WAN";
            }
            else
            {
                var missing = new List<string>(4);
                if (!hasSan) missing.Add("2U Storage Server + SSD (4+ TB)");
                if (snap.TotalLanMaxServers == 0) missing.Add("1U Starter Network Chassis (or 1U Access Switch) + LAN Switch Module");
                else if (snap.LanCapacityShortfall) missing.Add($"extra Access Switch / LAN Module ({snap.ManagedServers}/{snap.TotalLanMaxServers} ports)");
                if (coreMissing) missing.Add("2U Core Switch (required for 2+ Access/FW or Blade+Access)");
                if (!hasWan)
                {
                    if (wanCardsPresentButDishNeeded)
                    {
                        if (snap.SatelliteSummary.ClaimedDishes == 0)
                            missing.Add("outdoor Satellite Dish wired to Data Cable (aim at GEO/Lagrange)");
                        else if (snap.SatelliteSummary.ObstructedDishes > 0)
                            missing.Add("clear Satellite Dish sky obstruction");
                        else
                            missing.Add("lock Satellite Dish onto GEO/Lagrange relay");
                    }
                    else
                    {
                        missing.Add("WAN Uplink Module (in 1U Starter Chassis or 1U WAN Edge Router)");
                    }
                }
                step3Hint = "Missing: " + string.Join(", ", missing);
            }

            long step3Scope = snap.ScopeId;
            string step3Btn = (!hasSan || (!hasWan && !wanCardsPresentButDishNeeded) || snap.TotalLanMaxServers == 0)
                ? "Hardware"
                : wanCardsPresentButDishNeeded
                    ? "Satellites"
                    : "Network & SDN";
            Action<MsrConsoleContext> step3Act = (!hasSan || (!hasWan && !wanCardsPresentButDishNeeded) || snap.TotalLanMaxServers == 0)
                ? (Action<MsrConsoleContext>)(c => c.SwitchTab(MsrConsoleTabId.Hardware))
                : wanCardsPresentButDishNeeded
                    ? (Action<MsrConsoleContext>)(c => c.OpenSiteNetwork(step3Scope, MsrSiteNetworkSubTab.SatelliteUplinks))
                    : (Action<MsrConsoleContext>)(c => c.OpenSiteNetwork(step3Scope, MsrSiteNetworkSubTab.CoreAndAccess));

            dst5[2] = new MsrCommissioningStep(
                3,
                "Mount SAN, Network Fabric & Satellite Dish",
                step3Ok,
                step3Hint,
                primaryLabel: step3Btn,
                onPrimary: step3Act);

            // Step 4: Create Starter Cluster & Pool Servers
            MsrGroupSnapshot readyGrp = FindStarterReadyGroup(snap);
            bool step4Ok = readyGrp != null;
            bool unassignedCompute = snap.UnassignedGroup.OnlineComputeCount > 0;
            bool unassignedStorage = snap.UnassignedGroup.OnlineStorageCount > 0;
            bool canAutoStarter = snap.Groups.Count == 0 && unassignedCompute && unassignedStorage;
            bool canAutoAssignSingle = snap.Groups.Count == 1 && (unassignedCompute || unassignedStorage);

            string step4Hint;
            string step4Btn = "Open MSR-VE";
            bool step4Emph = false;
            bool step4Ctrl = false;
            Action<MsrConsoleContext> step4Act = c => c.SwitchTab(MsrConsoleTabId.MsrVe);

            if (step4Ok)
            {
                step4Hint = $"Cluster '{readyGrp.GroupName}' online ({readyGrp.OnlineComputeCount}C · {readyGrp.OnlineStorageCount}S · {readyGrp.OnlineCpuCores} pCPU)";
            }
            else if (snap.Groups.Count == 0)
            {
                step4Hint = (unassignedCompute && unassignedStorage)
                    ? "Pool your Compute & Storage servers into a starter cluster (msr-01)"
                    : "Pool at least 1 Compute Server + 1 Storage Server into a starter cluster";
            }
            else
            {
                MsrGroupSnapshot firstGrp = snap.Groups[0];
                if (firstGrp.OnlineComputeCount == 0 || firstGrp.OnlineStorageCount == 0)
                    step4Hint = $"Cluster '{firstGrp.GroupName}' needs both a Compute Server and a 2U Storage Server assigned";
                else
                    step4Hint = $"Cluster '{firstGrp.GroupName}' needs >= 8 pCPU, 16 GB RAM & 4 TB SAN online";
            }

            if (!step4Ok)
            {
                if (canAutoStarter)
                {
                    step4Btn = "Auto-Create Starter Cluster";
                    step4Emph = true;
                    step4Ctrl = true;
                    step4Act = c =>
                    {
                        c.Motherboard.SendAutoCreateStarterGroup(c.GetAnchorRackForGroupOps(), "msr-01");
                        c.RequestRefresh();
                    };
                }
                else if (canAutoAssignSingle)
                {
                    string target = snap.Groups[0].GroupName;
                    step4Btn = $"Pool Unassigned -> '{target}'";
                    step4Emph = true;
                    step4Ctrl = true;
                    step4Act = c =>
                    {
                        c.Motherboard.SendAutoCreateStarterGroup(c.GetAnchorRackForGroupOps(), target);
                        c.RequestRefresh();
                    };
                }
            }

            dst5[3] = new MsrCommissioningStep(
                4,
                "Create Starter Cluster & Pool Servers",
                step4Ok,
                step4Hint,
                primaryLabel: step4Btn,
                primaryEmphasized: step4Emph,
                primaryRequiresControl: step4Ctrl,
                onPrimary: step4Act);

            // Step 5: Launch First Tier 1 Contract (or R&D)
            bool rdActive = IsGroupRdContributingOnSnapshot(snap, live);
            bool step5Ok = live.ActiveContracts > 0 || MsrHypervisorContext.RecentHistory.Count > 0 || rdActive;
            string step5Hint = live.ActiveContracts > 0
                ? $"{live.ActiveContracts} active contract(s) running on fleet"
                : rdActive
                    ? "R&D workers active on cluster"
                    : MsrHypervisorContext.RecentHistory.Count > 0
                        ? $"{MsrHypervisorContext.RecentHistory.Count} contract(s) in history"
                        : "Open Available Offers to onboard a Tier 1 client, or convert an idle cluster to R&D Lab in Research";

            dst5[4] = new MsrCommissioningStep(
                5,
                "Launch First Tier 1 Contract (or R&D)",
                step5Ok,
                step5Hint,
                primaryLabel: "Browse Offers ->",
                primaryEmphasized: step1Ok && step2Ok && step3Ok && step4Ok && !step5Ok,
                onPrimary: c => c.OpenContracts(MsrContractsSubTab.Offers),
                secondaryLabel: "Research",
                onSecondary: c => c.OpenResearch());

            int completed = 0;
            for (int i = 0; i < 5; i++)
            {
                if (dst5[i].IsComplete) completed++;
            }
            return completed;
        }

        private static MsrRackSnapshot FindOnlineHealthyRack(MsrNetworkSnapshot snap)
        {
            for (int i = 0; i < snap.Racks.Count; i++)
            {
                MsrRackSnapshot r = snap.Racks[i];
                if (r.IsOnline && !r.IsHalted)
                    return r;
            }
            return null;
        }

        private static MsrRackSnapshot FindFirstFaultedOrAnyRack(MsrNetworkSnapshot snap)
        {
            MsrRackSnapshot fallback = null;
            for (int i = 0; i < snap.Racks.Count; i++)
            {
                MsrRackSnapshot r = snap.Racks[i];
                if (fallback == null) fallback = r;
                if (!r.IsOnline || r.IsHalted)
                    return r;
            }
            return fallback;
        }

        private static MsrGroupSnapshot FindStarterReadyGroup(MsrNetworkSnapshot snap)
        {
            for (int i = 0; i < snap.Groups.Count; i++)
            {
                MsrGroupSnapshot g = snap.Groups[i];
                if (g.OnlineComputeCount > 0 &&
                    g.OnlineStorageCount > 0 &&
                    g.OnlineCpuCores >= 8 &&
                    g.OnlineRamGb >= 16 &&
                    g.OnlineStorageTb >= 4f)
                {
                    return g;
                }
            }
            return null;
        }

        private static string DescribeRackBlocker(MsrRackSnapshot r)
        {
            if (r == null) return "No 12U Server Racks detected";
            if (!r.IsCompleted) return "Finish constructing 12U Rack frame";
            if (r.HasPowerFault || !r.IsOn) return "Wire power & switch 12U Rack ON";
            if (!r.IsInSealedRoom) return "Pressurize sealed room to >= 20 kPa (not in sealed room)";
            if (r.IsLowPressureShutdown) return $"Pressurize sealed room to >= 20 kPa (currently {r.AmbientPressureKpa:F0} kPa)";
            if (r.IsThermalShutdown) return $"Cool room below 75°C to clear thermal shutdown ({r.ChassisTempC:F1}°C)";
            return "Bring 12U Rack online";
        }
    }
}
