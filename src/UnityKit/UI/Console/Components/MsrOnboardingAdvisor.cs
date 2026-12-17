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

    internal readonly struct MsrOfferBlockerDiagnosis
    {
        public readonly string Badge;
        public readonly string Headline;
        public readonly string Detail;
        public readonly Vector4 Accent;
        public readonly bool IsSetupBlocker;
        public readonly string PrimaryLabel;
        public readonly bool PrimaryRequiresControl;
        public readonly bool PrimaryEmphasized;
        public readonly string FeedbackMessage;
        public readonly Action<MsrConsoleContext> OnPrimary;
        public readonly string SecondaryLabel;
        public readonly Action<MsrConsoleContext> OnSecondary;

        public MsrOfferBlockerDiagnosis(
            string badge,
            string headline,
            string detail,
            Vector4 accent,
            bool isSetupBlocker,
            string primaryLabel,
            bool primaryRequiresControl,
            bool primaryEmphasized,
            Action<MsrConsoleContext> onPrimary,
            string secondaryLabel = null,
            Action<MsrConsoleContext> onSecondary = null,
            string feedbackMessage = null)
        {
            Badge = badge ?? "BLOCKED";
            Headline = headline ?? string.Empty;
            Detail = detail ?? string.Empty;
            Accent = accent;
            IsSetupBlocker = isSetupBlocker;
            PrimaryLabel = primaryLabel ?? string.Empty;
            PrimaryRequiresControl = primaryRequiresControl;
            PrimaryEmphasized = primaryEmphasized;
            OnPrimary = onPrimary;
            SecondaryLabel = secondaryLabel ?? string.Empty;
            OnSecondary = onSecondary;
            FeedbackMessage = feedbackMessage ?? string.Empty;
        }
    }

    /// <summary>
    /// Shared live onboarding evaluator for Overview's 5-step commissioning checklist and
    /// Offers' plain-language root-cause blocker diagnosis.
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

            // Step 3: Mount SAN Storage & LAN/WAN Fabric
            bool hasSan = snap.TotalStorageTb >= 4f;
            bool hasLan = snap.TotalLanMaxServers > 0 && !snap.LanCapacityShortfall;
            bool hasWan = snap.TotalWanBandwidthGbps >= 1f;
            bool step3Ok = hasSan && hasLan && hasWan;
            string step3Hint;
            if (step3Ok)
            {
                step3Hint = $"{MsrHardwareSpecs.FormatStorageTb(snap.TotalStorageTb)} SAN · {snap.ManagedServers}/{snap.TotalLanMaxServers} LAN · {snap.TotalWanBandwidthGbps:F0} Gbps WAN";
            }
            else
            {
                var missing = new List<string>(3);
                if (!hasSan) missing.Add("2U Storage Server + SSD (4+ TB)");
                if (snap.TotalLanMaxServers == 0) missing.Add("1U Network Chassis + LAN Switch");
                else if (snap.LanCapacityShortfall) missing.Add($"extra LAN Switch ({snap.ManagedServers}/{snap.TotalLanMaxServers} ports)");
                if (!hasWan) missing.Add("WAN Uplink Module");
                step3Hint = "Missing: " + string.Join(", ", missing);
            }
            dst5[2] = new MsrCommissioningStep(
                3,
                "Mount SAN Storage & LAN/WAN Fabric",
                step3Ok,
                step3Hint,
                primaryLabel: "Hardware",
                onPrimary: c => c.SwitchTab(MsrConsoleTabId.Hardware));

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
                    step4Hint = $"Group '{firstGrp.GroupName}' needs both a Compute Server and a 2U Storage Server assigned";
                else
                    step4Hint = $"Group '{firstGrp.GroupName}' needs >= 8 pCPU, 16 GB RAM & 4 TB SAN online";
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
                        : "Open Contract Offers to accept a READY Tier 1 contract, or enable R&D on your cluster";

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

        public static MsrOfferBlockerDiagnosis DiagnoseOffersZeroReady(MsrNetworkSnapshot snap)
        {
            if (snap == null || snap.TotalRacks == 0)
            {
                return new MsrOfferBlockerDiagnosis(
                    "NO RACKS",
                    "Connect a 12U Server Rack to this Computer via Data Cable",
                    "Wire a Data Cable from this Computer's Data port to the rear-right DATA port of a 12U Server Rack, then follow the Commissioning Guide.",
                    MsrImGuiStyle.StatusErr,
                    isSetupBlocker: true,
                    primaryLabel: "Open Overview Guide",
                    primaryRequiresControl: false,
                    primaryEmphasized: true,
                    onPrimary: c => c.SwitchTab(MsrConsoleTabId.Overview));
            }

            MsrRackSnapshot healthyRack = FindOnlineHealthyRack(snap);
            if (snap.OnlineRacks == 0 || healthyRack == null)
            {
                MsrRackSnapshot faultRack = FindFirstFaultedOrAnyRack(snap);
                long faultRackId = faultRack != null ? faultRack.ReferenceId : 0L;
                string faultDesc = DescribeRackBlocker(faultRack);
                string badge = faultRack != null && faultRack.IsHalted ? "RACK HALTED" : "RACK OFFLINE";
                return new MsrOfferBlockerDiagnosis(
                    badge,
                    $"Rack '{faultRack?.DisplayName ?? "12U Rack"}' is not operational",
                    $"{faultDesc}. Contracts require at least one powered, pressurized (< 75°C) 12U Rack.",
                    MsrImGuiStyle.StatusErr,
                    isSetupBlocker: true,
                    primaryLabel: "Inspect Rack",
                    primaryRequiresControl: false,
                    primaryEmphasized: true,
                    onPrimary: c => c.InspectRack(faultRackId));
            }

            if (snap.TotalCpuCores < 8 || snap.TotalRamGb < 16)
            {
                string headline;
                string detail;
                if (snap.ComputeServers == 0 && snap.BladeEnclosures == 0)
                {
                    headline = "No Compute Server mounted on online racks";
                    detail = "Assemble a 1U or 2U Compute Server (with CPU + ECC RAM) on the Server Workbench and mount it into your 12U Rack.";
                }
                else if (snap.TotalCpus == 0 || snap.TotalRams == 0)
                {
                    headline = "Mounted Compute Server is missing CPU or ECC RAM";
                    detail = "Pack the mounted Compute Server with a Wrench and populate at least 1x CPU + 16 GB ECC RAM on the Workbench.";
                }
                else
                {
                    headline = $"Compute capacity below Tier 1 floor ({snap.TotalCpuCores} pCPU · {MsrHardwareSpecs.FormatCapacityGb(snap.TotalRamGb)} RAM)";
                    detail = "Tier 1 contracts require at least 8 physical CPU cores and 16 GB ECC RAM online on a non-halted rack.";
                }
                return new MsrOfferBlockerDiagnosis(
                    "NEED COMPUTE",
                    headline,
                    detail,
                    MsrImGuiStyle.StatusWarn,
                    isSetupBlocker: true,
                    primaryLabel: "Inspect Hardware",
                    primaryRequiresControl: false,
                    primaryEmphasized: true,
                    onPrimary: c => c.SwitchTab(MsrConsoleTabId.Hardware));
            }

            if (snap.TotalStorageTb < 4f)
            {
                return new MsrOfferBlockerDiagnosis(
                    "NEED SAN",
                    "Mount a 2U Storage Server with at least one T1 Enterprise SSD (4+ TB)",
                    $"Currently {MsrHardwareSpecs.FormatStorageTb(snap.TotalStorageTb)} online SAN detected. Populate SSDs in a 2U Storage Server on the Workbench and mount it.",
                    MsrImGuiStyle.StatusWarn,
                    isSetupBlocker: true,
                    primaryLabel: "Inspect Hardware",
                    primaryRequiresControl: false,
                    primaryEmphasized: true,
                    onPrimary: c => c.SwitchTab(MsrConsoleTabId.Hardware));
            }

            if (snap.TotalLanMaxServers == 0 || snap.LanCapacityShortfall)
            {
                bool oversubscribed = snap.TotalLanMaxServers > 0 && snap.LanCapacityShortfall;
                FindFirstNetworkChassis(snap, out long netRackId, out long netUnitId);
                return new MsrOfferBlockerDiagnosis(
                    oversubscribed ? "LAN OVER" : "NEED LAN",
                    oversubscribed
                        ? $"LAN Switch over-subscribed ({snap.ManagedServers}/{snap.TotalLanMaxServers} servers)"
                        : "Install a LAN Switch Module in a 1U Network Chassis",
                    oversubscribed
                        ? "Install another LAN Switch Module in a 1U Network Chassis so every mounted Compute & Storage server has a fabric port."
                        : "A powered 1U Network Chassis with at least 1x LAN Switch Module is required to connect your servers.",
                    MsrImGuiStyle.StatusErr,
                    isSetupBlocker: true,
                    primaryLabel: "Inspect Network Chassis",
                    primaryRequiresControl: false,
                    primaryEmphasized: true,
                    onPrimary: c =>
                    {
                        if (netRackId != 0L) c.InspectRack(netRackId, netUnitId);
                        else c.SwitchTab(MsrConsoleTabId.Hardware);
                    });
            }

            if (snap.TotalWanBandwidthGbps < 1f)
            {
                FindFirstNetworkChassis(snap, out long netRackId, out long netUnitId);
                return new MsrOfferBlockerDiagnosis(
                    "NEED WAN",
                    "Install a WAN Uplink Module in a 1U Network Chassis so off-world clients can connect",
                    "No online WAN Uplink Module detected. Insert a T1+ WAN Uplink Module into a 1U Network Chassis on the Workbench.",
                    MsrImGuiStyle.StatusWarn,
                    isSetupBlocker: true,
                    primaryLabel: "Inspect Network Chassis",
                    primaryRequiresControl: false,
                    primaryEmphasized: true,
                    onPrimary: c =>
                    {
                        if (netRackId != 0L) c.InspectRack(netRackId, netUnitId);
                        else c.SwitchTab(MsrConsoleTabId.Hardware);
                    });
            }

            // Step 7: Servers Not Pooled Together (No group has both online Compute + online Storage)
            bool anyPooledComputeAndStorage = false;
            for (int g = 0; g < snap.Groups.Count; g++)
            {
                MsrGroupSnapshot grp = snap.Groups[g];
                if (grp.OnlineComputeCount > 0 && grp.OnlineStorageCount > 0)
                {
                    anyPooledComputeAndStorage = true;
                    break;
                }
            }

            if (!anyPooledComputeAndStorage)
            {
                bool unassignedCompute = snap.UnassignedGroup.OnlineComputeCount > 0;
                bool unassignedStorage = snap.UnassignedGroup.OnlineStorageCount > 0;

                if (snap.Groups.Count == 0 && unassignedCompute && unassignedStorage)
                {
                    return new MsrOfferBlockerDiagnosis(
                        "POOL SERVERS",
                        "Your hardware is online! Pool your Compute & Storage servers into a Cluster to unlock Tier 1 contracts.",
                        "Contracts deploy onto a named MSR-VE cluster containing both Compute and Storage servers. Auto-create starter cluster 'msr-01' in one click or configure clusters manually.",
                        MsrImGuiStyle.AccentOrange,
                        isSetupBlocker: true,
                        primaryLabel: "Auto-Create Starter Cluster (msr-01)",
                        primaryRequiresControl: true,
                        primaryEmphasized: true,
                        onPrimary: c =>
                        {
                            c.Motherboard.SendAutoCreateStarterGroup(c.GetAnchorRackForGroupOps(), "msr-01");
                            c.RequestRefresh();
                        },
                        secondaryLabel: "Open MSR-VE Tab",
                        onSecondary: c => c.SwitchTab(MsrConsoleTabId.MsrVe),
                        feedbackMessage: "Created starter cluster 'msr-01' and pooled unassigned servers!");
                }

                string targetGrpName = snap.Groups.Count > 0 ? snap.Groups[0].GroupName : "msr-01";
                int unassignedCnt = snap.UnassignedGroup.Members.Count;
                string missingRole = snap.Groups.Count > 0
                    ? (snap.Groups[0].OnlineComputeCount == 0 && snap.Groups[0].OnlineStorageCount == 0
                        ? "Compute & Storage servers"
                        : snap.Groups[0].OnlineStorageCount == 0
                            ? "a 2U Storage Server"
                            : "a Compute Server")
                    : "Compute & Storage servers";

                if (snap.Groups.Count == 1 && unassignedCnt > 0 && (unassignedCompute || unassignedStorage))
                {
                    return new MsrOfferBlockerDiagnosis(
                        "POOL SERVERS",
                        $"Cluster '{targetGrpName}' is missing {missingRole} — {unassignedCnt} server(s) are still Unassigned.",
                        $"Contracts require at least one Compute Server and one 2U Storage Server in the same MSR-VE cluster.",
                        MsrImGuiStyle.AccentOrange,
                        isSetupBlocker: true,
                        primaryLabel: $"Assign Unassigned Servers to '{targetGrpName}'",
                        primaryRequiresControl: true,
                        primaryEmphasized: true,
                        onPrimary: c =>
                        {
                            c.Motherboard.SendAutoCreateStarterGroup(c.GetAnchorRackForGroupOps(), targetGrpName);
                            c.RequestRefresh();
                        },
                        secondaryLabel: $"Open Cluster '{targetGrpName}'",
                        onSecondary: c => c.OpenCluster(targetGrpName),
                        feedbackMessage: $"Assigned unassigned servers to '{targetGrpName}'.");
                }

                return new MsrOfferBlockerDiagnosis(
                    "POOL SERVERS",
                    snap.Groups.Count > 0
                        ? $"Cluster '{targetGrpName}' needs both Compute & Storage servers assigned"
                        : "Pool your Compute & Storage servers into an MSR-VE cluster",
                    "Open the MSR-VE tab to assign at least one online Compute Server and one online 2U Storage Server into the same cluster.",
                    MsrImGuiStyle.StatusWarn,
                    isSetupBlocker: true,
                    primaryLabel: snap.Groups.Count > 0 ? $"Open Cluster '{targetGrpName}'" : "Open MSR-VE Tab",
                    primaryRequiresControl: false,
                    primaryEmphasized: true,
                    onPrimary: c =>
                    {
                        if (snap.Groups.Count > 0) c.OpenCluster(targetGrpName);
                        else c.SwitchTab(MsrConsoleTabId.MsrVe);
                    });
            }

            // Step 8: Hardware & Clusters Valid — Capacity / Tier / Security Gated
            return BuildCapacityOrSecuritySummary(snap);
        }

        private static MsrOfferBlockerDiagnosis BuildCapacityOrSecuritySummary(MsrNetworkSnapshot snap)
        {
            MsrGroupSnapshot bestGrp = null;
            for (int g = 0; g < snap.Groups.Count; g++)
            {
                MsrGroupSnapshot cand = snap.Groups[g];
                if (cand.OnlineComputeCount > 0 && cand.OnlineStorageCount > 0)
                {
                    if (bestGrp == null || cand.OnlineRamGb > bestGrp.OnlineRamGb)
                        bestGrp = cand;
                }
            }
            if (bestGrp == null && snap.Groups.Count > 0)
                bestGrp = snap.Groups[0];

            string grpName = bestGrp != null ? bestGrp.GroupName : "msr-01";
            MsrGroupAllocation alloc = bestGrp != null ? MsrHypervisorEngine.ComputeGroupAllocation(snap, grpName) : default;
            long scopeId = MsrHypervisorEngine.GetNetworkScopeId(snap);
            float sanThin = bestGrp != null ? MsrHypervisorEngine.GetGroupSanThinRatio(scopeId, grpName) : 1f;
            int freeRam = bestGrp != null ? Math.Max(0, bestGrp.OnlineRamGb - alloc.CommittedRamGb) : 0;
            float freeTb = bestGrp != null ? Math.Max(0f, bestGrp.OnlineStorageTb * sanThin - alloc.CommittedStorageTb) : 0f;

            int secBlockedCount = 0;
            int highTierCount = 0;
            var offers = MsrHypervisorEngine.AvailableOffers;
            for (int i = 0; i < offers.Count; i++)
            {
                MsrContractOffer o = offers[i];
                bool secMissing = (o.RequiresBlackBoxL2 && snap.SecurityLevel != MsrSecurityLevel.HardenedBlackBox) ||
                                  (o.RequiresPinFirewall && !(snap.HasFirewall && snap.HasPin && snap.PrimaryFirewallRackOnline));
                if (secMissing) secBlockedCount++;
                if (o.Tier >= 2) highTierCount++;
            }

            string headline;
            string detail;
            bool mostlySecurityGated = offers.Count > 0 && secBlockedCount == offers.Count;
            if (alloc.ActiveContractCount > 0 && (freeRam < 16 || freeTb < 4f))
            {
                headline = $"Cluster '{grpName}' is full from active contracts ({MsrHardwareSpecs.FormatCapacityGb(freeRam)} RAM / {MsrHardwareSpecs.FormatStorageTb(freeTb)} SAN free)";
                detail = "Expand cluster hardware with more Compute/Storage servers, create a new Group, or click Refresh Offers to check for smaller workloads.";
            }
            else if (mostlySecurityGated)
            {
                headline = "All current offers require Firewall PIN security";
                detail = "Install & configure a Firewall Module PIN in MSR-VE -> Firewall & SDN, or click Refresh Offers to pull open-network contracts.";
            }
            else if (highTierCount == offers.Count && offers.Count > 0)
            {
                headline = "Current offers require Tier 2+ hardware, GPU compute, or higher capacity";
                detail = "Click Refresh Offers to roll fresh Tier 1 starter contracts, or inspect individual cards below to see exact requirements.";
            }
            else
            {
                headline = $"No current offer matches '{grpName}' ({MsrHardwareSpecs.FormatCapacityGb(freeRam)} RAM / {MsrHardwareSpecs.FormatStorageTb(freeTb)} SAN free)";
                detail = "Click any offer below to view its Live Compatibility Checklist, or click Refresh Offers for fresh client proposals.";
            }

            return new MsrOfferBlockerDiagnosis(
                "NO FIT",
                headline,
                detail,
                MsrImGuiStyle.AccentCyan,
                isSetupBlocker: false,
                primaryLabel: "Refresh Offers",
                primaryRequiresControl: true,
                primaryEmphasized: true,
                onPrimary: c => c.Motherboard.SendRefreshOffers(),
                secondaryLabel: mostlySecurityGated ? "Firewall & SDN" : $"Inspect Cluster '{grpName}'",
                onSecondary: c =>
                {
                    if (mostlySecurityGated) c.OpenSiteSecurity();
                    else c.OpenCluster(grpName);
                },
                feedbackMessage: "Refreshed available client contract offers.");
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

        private static void FindFirstNetworkChassis(MsrNetworkSnapshot snap, out long rackId, out long unitId)
        {
            rackId = 0L;
            unitId = 0L;
            for (int r = 0; r < snap.Racks.Count; r++)
            {
                MsrRackSnapshot rack = snap.Racks[r];
                for (int u = 0; u < rack.Units.Count; u++)
                {
                    if (rack.Units[u].Kind == MsrUnitKind.Network1U)
                    {
                        rackId = rack.ReferenceId;
                        unitId = rack.Units[u].ReferenceId;
                        return;
                    }
                }
            }
        }
    }
}
