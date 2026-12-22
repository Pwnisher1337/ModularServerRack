using System;
using System.Collections.Generic;
using ImGuiNET;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Cluster Summary Dashboard inside Tab 3 (MSR-VE):
    /// Clean read-at-a-glance operational overview — Header with UI color swatch &amp; policy tags,
    /// active alerts, 4 KPI cards, live pool utilization bars, Dedicated Floor (if leased),
    /// and 8-Path Hosting Eligibility. Deep configuration lives cleanly in <see cref="MsrVeClusterPoliciesView"/>.
    /// </summary>
    internal sealed class MsrVeClusterSummaryView
    {
        public void Reset() { }
        public void OnViewOnlyEnforced() { }
        public bool TryHandleEscape() => false;

        public void Draw(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot snap,
            MsrRack12U anchorRack,
            MsrGroupSnapshot grp,
            ref MsrTimedBanner feedback)
        {
            if (snap == null || grp == null) return;

            long scopeId = snap.ScopeId;
            int curOvc = MsrHypervisorEngine.GetGroupOvercommitRatio(scopeId, grp.GroupName);
            MsrPlacementPolicy curPol = MsrHypervisorEngine.GetGroupPlacementPolicy(scopeId, grp.GroupName);
            float curSanThin = MsrHypervisorEngine.GetGroupSanThinRatio(scopeId, grp.GroupName);
            bool rdOn = MsrHypervisorEngine.IsClusterResearchLab(scopeId, grp.GroupName);
            int blockingContracts = MsrHypervisorEngine.CountContractsBlockingResearchRole(scopeId, grp.GroupName);
            bool rdLocked = MsrHypervisorEngine.IsGroupBlackBoxDedicatedLocked(snap, grp.GroupName) || blockingContracts > 0;
            MsrActiveContract dedLease = MsrHypervisorEngine.FindDedicatedContractForGroup(snap, grp.GroupName);
            MsrGroupAllocation grpAlloc = MsrHypervisorEngine.ComputeGroupAllocation(snap, grp.GroupName);

            DrawHeaderCard(ctx, snap, anchorRack, grp, curOvc, curPol, curSanThin, rdOn && !rdLocked, dedLease, ref feedback);
            ImGui.Spacing();
            DrawAlerts(ctx, snap, anchorRack, grp, grpAlloc, dedLease, ref feedback);

            // KPI Strip
            float liveWatts = ComputeLiveGroupWatts(grp);
            string compSub = grp.OnlineActiveComputeHosts < grp.TotalRegisteredComputeHosts
                ? $"{grp.OnlineActiveComputeHosts}/{grp.TotalRegisteredComputeHosts} active · {MsrHardwareSpecs.FormatCapacityGb(grp.OnlineRamGb)} RAM"
                : $"{MsrHardwareSpecs.FormatCapacityGb(grp.OnlineRamGb)} RAM · {grp.OnlineActiveComputeHosts} Host(s)";
            string storSub = grp.OnlineStorageCount < grp.StorageCount
                ? $"{grp.OnlineStorageCount}/{grp.StorageCount} Storage online · {grp.OnlineStorageThroughputGbps:F1} GB/s"
                : $"{grp.OnlineStorageThroughputGbps:F1} GB/s · {grp.OnlineStorageCount} Storage";
            Vector4 pwrAccent = grp.HasOverheatMember ? MsrImGuiStyle.StatusErr
                              : grp.HasOfflineMember ? MsrImGuiStyle.StatusWarn
                              : MsrImGuiStyle.StatusOk;

            MsrImGuiWidgets.KpiStrip(
                new MsrKpiItem("POOLED COMPUTE", $"{grp.OnlineCpuCores} pCPU · {MsrHardwareSpecs.FormatCpuFreqMhz(grp.OnlineCpuMhz)}", compSub, MsrImGuiStyle.UnitCompute),
                new MsrKpiItem("POOLED GPU", $"{grp.OnlineGpuCores} pGPU · {MsrHardwareSpecs.FormatCpuFreqMhz(grp.OnlineGpuMhz)}", $"{grp.OnlineGpuVramGb} GB VRAM", MsrImGuiStyle.AccentOrange),
                new MsrKpiItem("POOLED SAN", MsrHardwareSpecs.FormatStorageTb(grp.OnlineStorageTb), storSub, MsrImGuiStyle.UnitStorage),
                new MsrKpiItem("POWER & THERMAL", MsrHardwareSpecs.FormatPower(liveWatts),
                    grp.MemberCount > 0 ? $"Peak {MsrHardwareSpecs.FormatPower(grp.PeakWatts)} · Max {grp.MaxTempC:F0}°C" : "Assign servers via + Assign Hardware",
                    pwrAccent));

            ImGui.Spacing();

            // Live Pool Utilization Bars
            string allocHint = (grpAlloc.ActiveContractCount > 0 || grpAlloc.RdVmCount > 0 || grpAlloc.IncomingMigrationCount > 0)
                ? $"{grpAlloc.CommittedCpuCores} vCPU ({(grp.OnlineCpuCores > 0 ? (float)grpAlloc.CommittedCpuCores / grp.OnlineCpuCores : 0f):F1}:1 / {curOvc}:1)"
                : $"Idle · Max {grp.OnlineCpuCores * curOvc} vCPU at {curOvc}:1";
            MsrImGuiWidgets.SectionHeader("LIVE POOL UTILIZATION", allocHint,
                grpAlloc.HasCpuContention ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.AccentCyan);
            MsrResourcePoolBars.DrawGroupAllocationBars("##VeClstAllocBars", grp, grpAlloc);
            ImGui.Spacing();

            if (dedLease != null)
            {
                MsrDedicatedFloorTable.Draw(ctx, dedLease, "msrve_clst_policy");
                ImGui.Spacing();
            }

            DrawPathReadinessSection(ctx, snap, grp);
        }

        private static void DrawHeaderCard(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot snap,
            MsrRack12U anchorRack,
            MsrGroupSnapshot grp,
            int curOvc,
            MsrPlacementPolicy curPol,
            float curSanThin,
            bool rdActive,
            MsrActiveContract dedLease,
            ref MsrTimedBanner feedback)
        {
            (string stTxt, Vector4 stCol) = grp.HasOverheatMember ? ("OVERHEAT", MsrImGuiStyle.StatusErr)
                                          : grp.IsSplitQuorumFault ? ("SPLIT-QUORUM", MsrImGuiStyle.StatusErr)
                                          : grp.MemberCount == 0 ? ("EMPTY", MsrImGuiStyle.StatusOff)
                                          : grp.HasOfflineMember ? ("DEGRADED", MsrImGuiStyle.StatusWarn)
                                          : ("ONLINE", MsrImGuiStyle.StatusOk);

            MsrTimedBanner localFeedback = feedback;
            int curColorIdx = MsrHypervisorEngine.GetClusterColorIndex(snap.ScopeId, grp.GroupName);
            Vector4 clstNameCol = MsrPaintColors.IsValid(curColorIdx)
                ? MsrPaintColors.GetReadableAccent(curColorIdx)
                : MsrImGuiStyle.AccentOrange;
            string colorPopupId = $"##VeClstColPop_{snap.ScopeId}_{grp.GroupName}";

            MsrImGuiWidgets.FramedCard(
                $"VeClstHdrCard_{snap.ScopeId}_{grp.GroupName}",
                MsrImGuiStyle.ChildBg,
                MsrImGuiStyle.BorderSubtle,
                stCol,
                4f,
                padR =>
                {
                    float availW = Mathf.Max(140f, ImGui.GetContentRegionAvail().x - padR);
                    bool canRebal = !ctx.ViewOnly && grp.OnlineActiveComputeHosts >= 2;
                    float rebalW = canRebal ? (MsrImGuiWidgets.MeasureButtonWidth("Rebalance") + 6f) : 0f;
                    float polBtnW = MsrImGuiWidgets.MeasureButtonWidth("Policies ->") + 4f;
                    float rightW = rebalW + polBtnW + 4f;

                    float swatchBtnW = ImGui.GetFrameHeight() + 8f;
                    if (MsrPaintColors.DrawClusterSwatchButton($"VeClstColBtn_{snap.ScopeId}_{grp.GroupName}", curColorIdx, interactive: !ctx.ViewOnly))
                        ImGui.OpenPopup(colorPopupId);

                    if (MsrPaintColors.DrawClusterColorPickerPopup(colorPopupId, curColorIdx, out int pickedColor))
                    {
                        if (ctx.Motherboard == null)
                        {
                            MsrHypervisorEngine.SetClusterColorIndex(snap.ScopeId, grp.GroupName, pickedColor);
                            grp.ClusterColorIndex = pickedColor;
                            localFeedback.Show(
                                MsrPaintColors.IsValid(pickedColor)
                                    ? $"Cluster color set to {MsrPaintColors.GetDisplayName(pickedColor)}."
                                    : $"Cluster '{grp.GroupName}' reset to Default color.",
                                3.5f, MsrPaintColors.IsValid(pickedColor) ? MsrPaintColors.GetReadableAccent(pickedColor) : MsrImGuiStyle.StatusOk);
                        }
                        else if (!ctx.GuardPreviewMutation($"Cluster Color -> {MsrPaintColors.GetDisplayName(pickedColor)}"))
                        {
                            ctx.Motherboard.SendSetClusterColor(anchorRack, grp.GroupName, pickedColor);
                            grp.ClusterColorIndex = pickedColor;
                            localFeedback.Show(
                                MsrPaintColors.IsValid(pickedColor)
                                    ? $"Cluster color set to {MsrPaintColors.GetDisplayName(pickedColor)}."
                                    : $"Cluster '{grp.GroupName}' reset to Default color.",
                                3.5f, MsrPaintColors.IsValid(pickedColor) ? MsrPaintColors.GetReadableAccent(pickedColor) : MsrImGuiStyle.StatusOk);
                            ctx.RequestRefresh();
                        }
                    }

                    ImGui.SameLine(0f, 8f);
                    float stPillW = MsrKit.MeasureStatusPill(stTxt) + 10f;
                    MsrKit.CellAlignText();
                    MsrImGuiWidgets.TextEllipsis(clstNameCol, grp.GroupName, Mathf.Max(80f, availW - swatchBtnW - stPillW - rightW - 18f));
                    ImGui.SameLine(0f, 8f);
                    MsrKit.CellAlignToFrame(MsrKit.PillHeight);
                    MsrKit.StatusPill(stTxt, stCol);

                    ImGui.SameLine();
                    MsrImGuiWidgets.AlignRight(rightW + padR, minGap: 8f);
                    if (canRebal)
                    {
                        if (ctx.ControlButton("Rebalance##VeSumRebal", MsrImGuiStyle.ToneDark))
                        {
                            ctx.Motherboard.SendRebalanceGroup(anchorRack, grp.GroupName);
                            localFeedback.Show($"Rebalanced '{grp.GroupName}' using {MsrHypervisorEngine.FormatPlacementPolicyShort(curPol)}.", 4.0f, MsrImGuiStyle.StatusOk);
                            ctx.RequestRefresh();
                        }
                        ImGui.SameLine(0f, 6f);
                    }
                    if (MsrImGuiWidgets.Button("Policies ->##VeSumPol", MsrImGuiStyle.TonePrimary))
                        ctx.OpenCluster(grp.GroupName, MsrVeNodeKind.ClusterPolicies, snap.ScopeId);

                    // Row 2: Calm clickable summary tags (click any policy tag to jump straight to Policies!)
                    (string haTxt, Vector4 haCol) = FormatHaBadge(grp);
                    bool drsAuto = grp.DrsMode == MsrClusterDrsMode.AutoLatencyAware &&
                                   MsrResearchEngine.IsUnlocked(MsrResearchNodeId.AutoDrs);
                    bool openPolicies = false;

                    MsrKit.BeginTagRow();
                    if (MsrKit.RowTag(haTxt, haCol, "Click to configure HA Quorum policy.", clickable: true)) openPolicies = true;
                    if (MsrKit.RowTag(drsAuto ? "DRS: AUTO" : "DRS: MANUAL", drsAuto ? MsrImGuiStyle.StatusOk : MsrImGuiStyle.TextSecondary, "Click to configure Auto-DRS.", clickable: true)) openPolicies = true;
                    if (MsrKit.RowTag(curOvc == 1 ? "1:1 DED" : $"{curOvc}:1 vCPU", curOvc >= 4 ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.UnitCompute, "Click to adjust vCPU overcommit.", clickable: true)) openPolicies = true;
                    if (curPol == MsrPlacementPolicy.Consolidated && MsrKit.RowTag("CONSOLIDATED", MsrImGuiStyle.TextSecondary, "Click to change Host Packing.", clickable: true)) openPolicies = true;
                    if (curSanThin > 1.01f && MsrKit.RowTag($"SAN {MsrHypervisorEngine.FormatSanThinRatioShort(curSanThin).ToUpperInvariant()}", MsrImGuiStyle.AccentOrange, "Click to adjust SAN provisioning.", clickable: true)) openPolicies = true;
                    if (dedLease != null) MsrKit.RowTag("LEASED", MsrImGuiStyle.GetTierVec(4));
                    if (rdActive && MsrKit.RowTag("R&D LAB", MsrImGuiStyle.AccentCyan, "Click to manage Cluster Role.", clickable: true)) openPolicies = true;
                    MsrKit.EndTagRow();

                    if (openPolicies)
                        ctx.OpenCluster(grp.GroupName, MsrVeNodeKind.ClusterPolicies, snap.ScopeId);
                },
                topPaintColorIndex: curColorIdx);

            feedback = localFeedback;
        }

        private static void DrawAlerts(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot snap,
            MsrRack12U anchorRack,
            MsrGroupSnapshot grp,
            MsrGroupAllocation grpAlloc,
            MsrActiveContract dedLease,
            ref MsrTimedBanner feedback)
        {
            if (grp.SplitQuorumOfflineVms > 0 && !grp.HasQuorum)
            {
                MsrTimedBanner localFeedback = feedback;
                MsrImGuiWidgets.FramedCard(
                    $"VeSplitQuorumCard_{grp.GroupName}",
                    MsrImGuiStyle.CardBg,
                    MsrImGuiStyle.StatusErr,
                    MsrImGuiStyle.StatusErr,
                    4f,
                    padR =>
                    {
                        string btnLbl = $"Force Recover Offline VMs ({grp.SplitQuorumOfflineVms})##VeForceRec";
                        float btnW = MsrImGuiWidgets.MeasureButtonWidth(btnLbl) + 4f;
                        MsrImGuiWidgets.Badge("NO HA QUORUM", MsrImGuiStyle.StatusErr);
                        ImGui.SameLine();
                        MsrImGuiWidgets.TextEllipsis(
                            MsrImGuiStyle.StatusErr,
                            $"{grp.SplitQuorumOfflineVms} VM(s) remain Offline on a down host (need >= 3 nodes + Auto Quorum HA to fail over automatically).",
                            Mathf.Max(120f, ImGui.GetContentRegionAvail().x - btnW - padR - 22f));
                        ImGui.SameLine();
                        MsrImGuiWidgets.AlignRight(btnW + padR, minGap: 8f);
                        if (ctx.ControlButton(btnLbl, MsrImGuiStyle.ToneDanger))
                        {
                            ctx.Motherboard.SendForceRecoverSplitQuorum(anchorRack, grp.GroupName);
                            localFeedback.Show($"Triggered manual cold-recovery onto surviving host(s) in '{grp.GroupName}'.", 4.5f, MsrImGuiStyle.StatusWarn);
                            ctx.RequestRefresh();
                        }
                    });
                feedback = localFeedback;
                ImGui.Spacing();
            }

            if (grp.HasSingleRackQuorumRisk)
            {
                MsrImGuiWidgets.FramedCard(
                    $"VeSingleRackQuorumRisk_{grp.GroupName}",
                    MsrImGuiStyle.CardBg,
                    MsrImGuiStyle.StatusWarn,
                    MsrImGuiStyle.StatusWarn,
                    4f,
                    padR =>
                    {
                        MsrImGuiWidgets.Badge("SINGLE-RACK QUORUM RISK", MsrImGuiStyle.StatusWarn);
                        ImGui.SameLine();
                        MsrImGuiWidgets.TextEllipsis(
                            MsrImGuiStyle.StatusWarn,
                            $"All or most of '{grp.GroupName}'s {grp.TotalRegisteredComputeHosts} Compute hosts sit in {grp.DistinctComputeRackCount} rack(s). Spread Compute hosts across >= 2 separate 12U Racks so one rack fault cannot break {grp.QuorumNeeded}-node quorum!",
                            Mathf.Max(120f, ImGui.GetContentRegionAvail().x - padR));
                    });
                ImGui.Spacing();
            }

            if (dedLease != null)
            {
                Vector4 leaseCol = dedLease.IsDedicatedFloorBreached ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.GetTierVec(4);
                MsrImGuiWidgets.FramedCard(
                    $"VeDedLease_{grp.GroupName}",
                    MsrImGuiStyle.CardBg,
                    leaseCol,
                    leaseCol,
                    4f,
                    padR =>
                    {
                        const string jLbl = "Inspect Lease##VeDedJump";
                        float bw = MsrImGuiWidgets.MeasureButtonWidth(jLbl) + 4f;
                        MsrImGuiWidgets.Badge(dedLease.IsDedicatedFloorBreached ? "FLOOR BREACH" : "DEDICATED LEASE", leaseCol);
                        ImGui.SameLine();
                        MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextPrimary,
                            $"Tenant: {dedLease.Title} ({dedLease.ClientName}) · SLA {dedLease.SlaHealth:F0}%",
                            Mathf.Max(100f, ImGui.GetContentRegionAvail().x - bw - padR - 20f));
                        ImGui.SameLine();
                        MsrImGuiWidgets.AlignRight(bw + padR, minGap: 8f);
                        if (MsrImGuiWidgets.Button(jLbl, MsrImGuiStyle.TonePrimary))
                            ctx.OpenContract(dedLease.ContractId);
                    });
                ImGui.Spacing();
            }

            if (grpAlloc.IsSanFull || grpAlloc.IsSanHigh || snap.LanCapacityShortfall)
            {
                Vector4 c = (grpAlloc.IsSanFull || snap.LanCapacityShortfall) ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.StatusWarn;
                string msg = snap.LanCapacityShortfall
                    ? $"LAN Fabric over-subscribed ({snap.ManagedServers}/{snap.TotalLanMaxServers} ports)."
                    : grpAlloc.IsSanFull
                        ? $"SAN FULL ({MsrHardwareSpecs.FormatStorageTb(grpAlloc.LiveTotalStorageTb)} / {MsrHardwareSpecs.FormatStorageTb(grp.OnlineStorageTb)}) — add SSDs or evacuate!"
                        : $"SAN HIGH >= 85% ({MsrHardwareSpecs.FormatStorageTb(grpAlloc.LiveTotalStorageTb)} / {MsrHardwareSpecs.FormatStorageTb(grp.OnlineStorageTb)}).";
                MsrImGuiWidgets.TextColored(c, msg);
                ImGui.Spacing();
            }
        }

        private static void DrawPathReadinessSection(MsrConsoleContext ctx, MsrNetworkSnapshot snap, MsrGroupSnapshot grp)
        {
            List<MsrHostingPathReadiness> paths = MsrServerGroups.EvaluateHostingPaths(
                grp.OnlineCpuCores, grp.OnlineRamGb, grp.OnlineGpuCores, grp.OnlineGpuVramGb,
                grp.OnlineStorageTb, grp.OnlineStorageThroughputGbps, snap.TotalLanMaxServers,
                snap.LanCapacityShortfall, snap.TotalWanBandwidthGbps, snap.BestWanTier,
                snap.HasFirewall && snap.HasPin && snap.PrimaryFirewallRackOnline, snap.SecurityLevel, snap.IsBridgedAirGapBroken);

            int readyCnt = 0;
            for (int i = 0; i < paths.Count; i++)
                if (paths[i].IsReady) readyCnt++;

            MsrImGuiWidgets.BadgedSectionHeader(
                "8 HOSTING PATHS ELIGIBILITY",
                $"LAN {snap.ManagedServers}/{snap.TotalLanMaxServers} · WAN {MsrHardwareSpecs.FormatBandwidthGbps(snap.TotalWanBandwidthGbps)} · {MsrHardwareSpecs.FormatSecurityLevelShort(snap.SecurityLevel)}",
                $"{readyCnt} / 8 READY",
                readyCnt >= 6 ? MsrImGuiStyle.StatusOk : readyCnt > 0 ? MsrImGuiStyle.AccentOrange : MsrImGuiStyle.StatusWarn,
                null, MsrImGuiStyle.AccentOrange,
                helpCtx: ctx,
                helpTopic: MsrGuideTopicId.ClustersAndRoles);
            ImGui.Spacing();

            if (MsrImGuiWidgets.Button("Network & SDN ->##VeRdSec", MsrImGuiStyle.ToneDark))
                ctx.OpenSiteNetwork(snap.ScopeId, MsrSiteNetworkSubTab.VlansAndTraffic);
            ImGui.SameLine();
            if (MsrImGuiWidgets.Button("Browse Offers ->##VeRdOff", MsrImGuiStyle.ToneOrange))
                ctx.OpenContracts(MsrContractsSubTab.Offers);
            ImGui.Spacing();

            MsrHostingPathsTable.Draw("##VeClusterPathsTable", paths);
        }

        public static (string text, Vector4 color) FormatHaBadge(MsrGroupSnapshot grp)
        {
            if (grp.IsSplitQuorumFault)
                return ($"SPLIT-QUORUM ({grp.SplitQuorumOfflineVms} VM)", MsrImGuiStyle.StatusErr);
            if (grp.TotalRegisteredComputeHosts >= 3)
            {
                return grp.HaPolicy == MsrClusterHaPolicy.AutoQuorum
                    ? (grp.HasQuorum ? $"HA: 3-NODE ({grp.OnlineActiveComputeHosts}/{grp.TotalRegisteredComputeHosts})" : $"HA LOST ({grp.OnlineActiveComputeHosts}/{grp.QuorumNeeded})",
                        grp.HasQuorum ? MsrImGuiStyle.StatusOk : MsrImGuiStyle.StatusErr)
                    : ("HA: DISABLED", MsrImGuiStyle.TextMuted);
            }
            if (grp.TotalRegisteredComputeHosts == 2)
                return ("2-NODE (LIVE-MIG)", MsrImGuiStyle.AccentCyan);
            return ("1-NODE (STANDALONE)", MsrImGuiStyle.TextSecondary);
        }

        private static float ComputeLiveGroupWatts(MsrGroupSnapshot grp)
        {
            float watts = 0f;
            for (int i = 0; i < grp.Members.Count; i++)
            {
                MsrGroupMemberSnapshot m = grp.Members[i];
                if (m.Rack == null || !m.Rack.IsOnline || m.Rack.IsHalted) continue;
                float load = MsrHypervisorEngine.GetUnitLoad(m.Unit.ReferenceId);
                watts += Mathf.Lerp(m.Unit.Specs.IdleWatts, m.Unit.Specs.PeakLoadWatts, Mathf.Clamp01(load));
            }
            return watts;
        }
    }
}
