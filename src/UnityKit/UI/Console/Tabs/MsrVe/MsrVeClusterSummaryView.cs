using System;
using System.Collections.Generic;
using ImGuiNET;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Cluster Root Inspector inside Tab 3 (MSR-VE):
    /// Cluster Header (HA Quorum + DRS badges, Rename/Delete), Split-Quorum recovery, Single-Rack
    /// Failure-Domain warning, KPIs, Pool Bars, HA/Auto-DRS/Overcommit/Thin-SAN/R&amp;D Policies, and 8-Path Readiness.
    /// </summary>
    internal sealed class MsrVeClusterSummaryView
    {
        private const string ClusterRenameKey = "msrve_cluster";

        private readonly MsrInlineRenameState _renameState = new MsrInlineRenameState();
        private MsrInlineConfirmState _confirmDelete;
        private MsrInlineConfirmState _confirmUnassignAll;
        private bool _advancedExpanded;
        private bool _advancedUserToggled;

        public void Reset()
        {
            _renameState.Cancel();
            _confirmDelete.Clear();
            _confirmUnassignAll.Clear();
            _advancedExpanded = false;
            _advancedUserToggled = false;
        }

        public void OnViewOnlyEnforced()
        {
            _renameState.Cancel();
            _confirmDelete.Clear();
            _confirmUnassignAll.Clear();
        }

        public bool TryHandleEscape()
        {
            if (_renameState.IsActive) { _renameState.Cancel(); return true; }
            if (_confirmDelete.IsActive) { _confirmDelete.Clear(); return true; }
            if (_confirmUnassignAll.IsActive) { _confirmUnassignAll.Clear(); return true; }
            return false;
        }

        public void Draw(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot snap,
            MsrRack12U anchorRack,
            MsrGroupSnapshot grp,
            ref MsrTimedBanner feedback)
        {
            if (snap == null || grp == null) return;
            _confirmDelete.TickExpiry();
            _confirmUnassignAll.TickExpiry();

            long scopeId = snap.ScopeId;
            int curOvc = MsrHypervisorEngine.GetGroupOvercommitRatio(scopeId, grp.GroupName);
            MsrPlacementPolicy curPol = MsrHypervisorEngine.GetGroupPlacementPolicy(scopeId, grp.GroupName);
            float curSanThin = MsrHypervisorEngine.GetGroupSanThinRatio(scopeId, grp.GroupName);
            bool rdOn = MsrHypervisorEngine.IsClusterResearchLab(scopeId, grp.GroupName);
            int blockingContracts = MsrHypervisorEngine.CountContractsBlockingResearchRole(scopeId, grp.GroupName);
            bool rdLocked = MsrHypervisorEngine.IsGroupBlackBoxDedicatedLocked(snap, grp.GroupName) || blockingContracts > 0;
            MsrActiveContract dedLease = MsrHypervisorEngine.FindDedicatedContractForGroup(snap, grp.GroupName);
            MsrGroupAllocation grpAlloc = MsrHypervisorEngine.ComputeGroupAllocation(snap, grp.GroupName);

            if (!DrawHeaderCard(ctx, snap, anchorRack, grp, curOvc, curPol, curSanThin, grpAlloc, rdOn && !rdLocked, dedLease, ref feedback))
                return;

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
                    grp.MemberCount > 0 ? $"Peak {MsrHardwareSpecs.FormatPower(grp.PeakWatts)} · Max {grp.MaxTempC:F0}°C" : "Assign servers in Nodes/Storage",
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

            DrawHaDrsAndSchedulingCard(ctx, snap, anchorRack, grp, grpAlloc, dedLease, curOvc, curPol, curSanThin, ref feedback);
            ImGui.Spacing();
            DrawRdAndOperationsCards(ctx, snap, anchorRack, grp, grpAlloc, rdOn, rdLocked, ref feedback);
            ImGui.Spacing();
            DrawPathReadinessSection(ctx, snap, grp);
        }

        private bool DrawHeaderCard(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot snap,
            MsrRack12U anchorRack,
            MsrGroupSnapshot grp,
            int curOvc,
            MsrPlacementPolicy curPol,
            float curSanThin,
            MsrGroupAllocation grpAlloc,
            bool rdActive,
            MsrActiveContract dedLease,
            ref MsrTimedBanner feedback)
        {
            ImGuiStylePtr st = ImGui.GetStyle();
            (string stTxt, Vector4 stCol) = grp.HasOverheatMember ? ("OVERHEAT", MsrImGuiStyle.StatusErr)
                                          : grp.IsSplitQuorumFault ? ("SPLIT-QUORUM", MsrImGuiStyle.StatusErr)
                                          : grp.MemberCount == 0 ? ("EMPTY", MsrImGuiStyle.StatusOff)
                                          : grp.HasOfflineMember ? ("DEGRADED", MsrImGuiStyle.StatusWarn)
                                          : ("ONLINE", MsrImGuiStyle.StatusOk);
            bool deletedThisFrame = false;
            MsrTimedBanner localFeedback = feedback;

            MsrImGuiWidgets.FramedCard(
                $"VeClstHdrCard_{snap.ScopeId}_{grp.GroupName}",
                MsrImGuiStyle.ChildBg,
                MsrImGuiStyle.BorderSubtle,
                stCol,
                4f,
                padR =>
                {
                    float availW = Mathf.Max(140f, ImGui.GetContentRegionAvail().x - padR);
                    if (_renameState.IsEditing(ClusterRenameKey))
                    {
                        if (_renameState.DrawBar(
                                "RenameVeCluster",
                                "Rename Cluster:",
                                MsrImGuiStyle.AccentOrange,
                                MsrServerGroups.MaxGroupNameLength,
                                availW,
                                ctx.ViewOnly,
                                null,
                                out string rawNewName))
                        {
                            string cleanNew = MsrServerGroups.SanitizeGroupName(rawNewName);
                            if (!string.IsNullOrEmpty(cleanNew) && !ctx.GuardPreviewMutation($"Rename Cluster -> {cleanNew}"))
                            {
                                ctx.Motherboard.SendRenameGroup(anchorRack, grp.GroupName, cleanNew);
                                if (string.Equals(ctx.MonitoringGroupFilter, grp.GroupName, StringComparison.OrdinalIgnoreCase))
                                    ctx.MonitoringGroupFilter = cleanNew;
                                if (snap.ScopeId == ctx.Snapshot.ScopeId)
                                    ctx.SelectGroupOptimistic(cleanNew, grp.GroupName);
                                ctx.MsrVeSelection.ClusterName = cleanNew;
                                _confirmDelete.Clear();
                                localFeedback.Show($"Renamed cluster to '{cleanNew}'.", 4.0f, MsrImGuiStyle.StatusOk);
                                ctx.RequestRefresh();
                            }
                        }
                        return;
                    }

                    bool confirmDel = _confirmDelete.IsPending(1) && !ctx.ViewOnly;
                    float renameW = MsrImGuiWidgets.MeasureButtonWidth("Rename");
                    float rightW = confirmDel
                        ? renameW + st.ItemSpacing.x + MsrImGuiWidgets.MeasureButtonWidth("Confirm Delete?") + st.ItemSpacing.x + MsrImGuiWidgets.MeasureButtonWidth("Keep") + 6f
                        : renameW + st.ItemSpacing.x + MsrImGuiWidgets.MeasureButtonWidth("Delete") + 6f;

                    float stBadgeW = MsrImGuiWidgets.MeasureBadgeWidth(stTxt);
                    MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.AccentOrange, grp.GroupName, Mathf.Max(90f, availW - stBadgeW - rightW - 22f));
                    ImGui.SameLine();
                    MsrImGuiWidgets.Badge(stTxt, stCol);

                    ImGui.SameLine();
                    MsrImGuiWidgets.AlignRight(rightW + padR, minGap: 8f);
                    if (ctx.ControlButton("Rename##VeClstRename", MsrImGuiStyle.ToneDark))
                    {
                        _confirmDelete.Clear();
                        _renameState.Begin(ClusterRenameKey, grp.GroupName);
                    }
                    ImGui.SameLine();
                    if (confirmDel)
                    {
                        if (ctx.ControlButton("Confirm Delete?##VeClstDelConf", MsrImGuiStyle.ToneDanger))
                        {
                            _confirmDelete.Clear();
                            string deletedName = grp.GroupName;
                            ctx.Motherboard.SendDeleteGroup(anchorRack, deletedName);
                            ctx.OpenCluster(string.Empty, MsrVeNodeKind.SiteRoot, snap.ScopeId);
                            localFeedback.Show($"Deleted '{deletedName}' — servers returned to Unassigned.", 4.0f);
                            ctx.RequestRefresh();
                            deletedThisFrame = true;
                            return;
                        }
                        ImGui.SameLine();
                        if (MsrImGuiWidgets.Button("Keep##VeClstDelKeep", MsrImGuiStyle.ToneDark))
                            _confirmDelete.Clear();
                    }
                    else if (ctx.ControlButton("Delete##VeClstDel", MsrImGuiStyle.ToneDanger))
                    {
                        _confirmDelete.Arm(1, 6f);
                    }

                    // Row 2 Badges: HA Quorum Tier + DRS Mode + OVC + SAN Thin + R&D
                    (string haTxt, Vector4 haCol) = FormatHaBadge(grp);
                    MsrImGuiWidgets.Badge(haTxt, haCol);
                    ImGui.SameLine();
                    bool drsAuto = grp.DrsMode == MsrClusterDrsMode.AutoLatencyAware &&
                                   MsrResearchEngine.IsUnlocked(MsrResearchNodeId.AutoDrs);
                    MsrImGuiWidgets.Badge(drsAuto ? "DRS: AUTO" : "DRS: MANUAL",
                        drsAuto ? MsrImGuiStyle.StatusOk : MsrImGuiStyle.TextSecondary);
                    ImGui.SameLine();
                    MsrImGuiWidgets.Badge(curOvc == 1 ? "1:1 DED" : $"{curOvc}:1 vCPU",
                        curOvc >= 6 ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.UnitCompute);
                    if (curSanThin > 1.01f)
                    {
                        ImGui.SameLine();
                        MsrImGuiWidgets.Badge($"SAN {MsrHypervisorEngine.FormatSanThinRatioShort(curSanThin).ToUpperInvariant()}",
                            grpAlloc.IsSanFull ? MsrImGuiStyle.StatusErr : grpAlloc.IsSanHigh ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.AccentOrange);
                    }
                    if (dedLease != null) { ImGui.SameLine(); MsrImGuiWidgets.Badge("LEASED", MsrImGuiStyle.GetTierVec(4)); }
                    if (rdActive) { ImGui.SameLine(); MsrImGuiWidgets.Badge("R&D LAB", MsrImGuiStyle.AccentCyan); }
                });

            feedback = localFeedback;
            return !deletedThisFrame;
        }

        private void DrawAlerts(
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

        private void DrawHaDrsAndSchedulingCard(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot snap,
            MsrRack12U anchorRack,
            MsrGroupSnapshot grp,
            MsrGroupAllocation grpAlloc,
            MsrActiveContract dedLease,
            int curOvc,
            MsrPlacementPolicy curPol,
            float curSanThin,
            ref MsrTimedBanner feedback)
        {
            MsrTimedBanner localFeedback = feedback;
            bool drsUnlocked = MsrResearchEngine.IsUnlocked(MsrResearchNodeId.AutoDrs);
            bool hasActiveAdv = curOvc > 2 || curPol == MsrPlacementPolicy.Consolidated || curSanThin > 1.01f;
            bool showAdv = _advancedUserToggled ? _advancedExpanded : hasActiveAdv;
            bool ovcOverFloor = dedLease != null && dedLease.MaxGroupOvercommitRatio > 0 && curOvc > dedLease.MaxGroupOvercommitRatio;

            MsrImGuiWidgets.FramedCard(
                $"VeHaDrsCard_{grp.GroupName}",
                MsrImGuiStyle.CardBg,
                MsrImGuiStyle.Border,
                ovcOverFloor ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.UnitCompute,
                4f,
                padR =>
                {
                    MsrImGuiWidgets.Badge("HA QUORUM & AUTO-DRS", MsrImGuiStyle.UnitCompute);
                    ImGui.SameLine();
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary,
                        grp.TotalRegisteredComputeHosts >= 3
                            ? $"3-Node Quorum Active ({grp.OnlineActiveComputeHosts + grp.PlannedMaintComputeHosts}/{grp.QuorumNeeded} votes)"
                            : "Requires 3+ Compute Hosts for unattended HA Quorum failover");
                    ImGui.Spacing();

                    // HA Policy Combo
                    string haPrev = grp.HaPolicy == MsrClusterHaPolicy.AutoQuorum ? "HA: Auto 3-Node Quorum" : "HA: Disabled";
                    if (!ctx.ViewOnly && MsrImGuiWidgets.BeginAutoCombo("##VeHaCombo", haPrev, minWidth: 195f))
                    {
                        if (ImGui.Selectable("Auto 3-Node Quorum (Recommended)##ha_auto", grp.HaPolicy == MsrClusterHaPolicy.AutoQuorum))
                        {
                            ctx.Motherboard.SendSetClusterHaAndDrs(anchorRack, grp.GroupName, MsrClusterHaPolicy.AutoQuorum, grp.DrsMode);
                            localFeedback.Show($"Enabled Auto 3-Node Quorum HA on '{grp.GroupName}'.", 4.0f, MsrImGuiStyle.StatusOk);
                        }
                        if (ImGui.Selectable("Disabled (Manual recovery only)##ha_dis", grp.HaPolicy == MsrClusterHaPolicy.Disabled))
                        {
                            ctx.Motherboard.SendSetClusterHaAndDrs(anchorRack, grp.GroupName, MsrClusterHaPolicy.Disabled, grp.DrsMode);
                            localFeedback.Show($"Disabled automatic HA on '{grp.GroupName}'.", 4.0f, MsrImGuiStyle.StatusWarn);
                        }
                        ImGui.EndCombo();
                    }
                    else if (ctx.ViewOnly)
                    {
                        MsrImGuiWidgets.Badge(haPrev, MsrImGuiStyle.AccentCyan);
                    }

                    ImGui.SameLine();
                    string drsPrev = !drsUnlocked
                        ? "DRS: Manual (Research T2 Auto-DRS)"
                        : grp.DrsMode == MsrClusterDrsMode.AutoLatencyAware ? "DRS: Auto-DRS (15s)" : "DRS: Manual";
                    if (!ctx.ViewOnly && drsUnlocked)
                    {
                        if (MsrImGuiWidgets.BeginAutoCombo("##VeDrsCombo", drsPrev, minWidth: 210f))
                        {
                            if (ImGui.Selectable("Auto-DRS Latency-Aware (15s anti-thrash)##drs_auto", grp.DrsMode == MsrClusterDrsMode.AutoLatencyAware))
                            {
                                ctx.Motherboard.SendSetClusterHaAndDrs(anchorRack, grp.GroupName, grp.HaPolicy, MsrClusterDrsMode.AutoLatencyAware);
                                localFeedback.Show($"Enabled Auto-DRS on '{grp.GroupName}'.", 4.0f, MsrImGuiStyle.StatusOk);
                            }
                            if (ImGui.Selectable("Manual Placement##drs_man", grp.DrsMode == MsrClusterDrsMode.Manual))
                            {
                                ctx.Motherboard.SendSetClusterHaAndDrs(anchorRack, grp.GroupName, grp.HaPolicy, MsrClusterDrsMode.Manual);
                                localFeedback.Show($"Set DRS to Manual on '{grp.GroupName}'.", 4.0f);
                            }
                            ImGui.EndCombo();
                        }
                    }
                    else
                    {
                        MsrImGuiWidgets.Badge(drsPrev, drsUnlocked ? MsrImGuiStyle.TextSecondary : MsrImGuiStyle.StatusWarn);
                        if (!drsUnlocked)
                        {
                            ImGui.SameLine();
                            if (MsrImGuiWidgets.Button("Research Auto-DRS ->##VeJumpAutoDrs", MsrImGuiStyle.ToneOrange))
                                ctx.OpenResearch(MsrResearchSubTab.TechTree);
                        }
                    }

                    ImGui.SameLine();
                    if (ctx.ControlButton("Rebalance Now##VeRebal", MsrImGuiStyle.TonePrimary))
                    {
                        ctx.Motherboard.SendRebalanceGroup(anchorRack, grp.GroupName);
                        localFeedback.Show($"Rebalanced '{grp.GroupName}' using {MsrHypervisorEngine.FormatPlacementPolicyShort(curPol)}.", 4.0f, MsrImGuiStyle.StatusOk);
                        ctx.RequestRefresh();
                    }

                    ImGui.Spacing();
                    ImGui.Separator();
                    ImGui.Spacing();

                    // Overcommit & Advanced policies
                    string stOvcPrev = curOvc > 2 ? $"vCPU Cap: {curOvc}:1 (Advanced)" : $"vCPU Cap: {curOvc}:1";
                    if (!ctx.ViewOnly && MsrImGuiWidgets.BeginAutoCombo("##VeStOvcCombo", stOvcPrev, minWidth: 165f))
                    {
                        if (ImGui.Selectable("1:1 Dedicated (Zero contention)##sov_1", curOvc == 1) && !ctx.GuardPreviewMutation("Set Overcommit 1:1"))
                            ctx.Motherboard.SendSetGroupOvercommit(anchorRack, grp.GroupName, 1);
                        if (ImGui.Selectable("2:1 Conservative (Recommended)##sov_2", curOvc == 2) && !ctx.GuardPreviewMutation("Set Overcommit 2:1"))
                            ctx.Motherboard.SendSetGroupOvercommit(anchorRack, grp.GroupName, 2);
                        ImGui.EndCombo();
                    }

                    ImGui.SameLine();
                    if (MsrImGuiWidgets.Button(showAdv ? "[-] Hide Advanced##VeAdv" : "[+] Advanced Policies (4:1-6:1 / Thin SAN)##VeAdv",
                            hasActiveAdv ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.ToneDark))
                    {
                        _advancedUserToggled = true;
                        _advancedExpanded = !showAdv;
                        showAdv = _advancedExpanded;
                    }

                    if (showAdv && !ctx.ViewOnly)
                    {
                        ImGui.Spacing();
                        if (MsrImGuiWidgets.BeginAutoCombo("##VeAdvOvcCombo", $"High-Density vCPU: {curOvc}:1", minWidth: 195f))
                        {
                            int[] ratios = { 1, 2, 4, 6 };
                            for (int ri = 0; ri < ratios.Length; ri++)
                            {
                                if (ImGui.Selectable($"{ratios[ri]}:1 vCPU##aov_{ratios[ri]}", curOvc == ratios[ri]) && !ctx.GuardPreviewMutation($"Set Overcommit {ratios[ri]}:1"))
                                    ctx.Motherboard.SendSetGroupOvercommit(anchorRack, grp.GroupName, ratios[ri]);
                            }
                            ImGui.EndCombo();
                        }
                        ImGui.SameLine();
                        if (MsrImGuiWidgets.BeginAutoCombo("##VePolCombo", $"Packing: {MsrHypervisorEngine.FormatPlacementPolicyShort(curPol)}", minWidth: 195f))
                        {
                            if (ImGui.Selectable("Balanced (Spread load evenly)##vpol_0", curPol == MsrPlacementPolicy.Balanced) && !ctx.GuardPreviewMutation("Set Packing Balanced"))
                                ctx.Motherboard.SendSetGroupPlacementPolicy(anchorRack, grp.GroupName, MsrPlacementPolicy.Balanced);
                            if (ImGui.Selectable("Consolidated (Pack hosts up to ~80%)##vpol_1", curPol == MsrPlacementPolicy.Consolidated) && !ctx.GuardPreviewMutation("Set Packing Consolidated"))
                                ctx.Motherboard.SendSetGroupPlacementPolicy(anchorRack, grp.GroupName, MsrPlacementPolicy.Consolidated);
                            ImGui.EndCombo();
                        }
                        ImGui.SameLine();
                        if (MsrImGuiWidgets.BeginAutoCombo("##VeSanCombo", $"SAN: {MsrHypervisorEngine.FormatSanThinRatioShort(curSanThin)}", minWidth: 185f))
                        {
                            float[] thinRatios = { 1.0f, 1.5f, 2.0f, 3.0f };
                            for (int ti = 0; ti < thinRatios.Length; ti++)
                            {
                                if (ImGui.Selectable($"{MsrHypervisorEngine.FormatSanThinRatioShort(thinRatios[ti])}##vsan_{ti}", Mathf.Abs(curSanThin - thinRatios[ti]) < 0.1f) && !ctx.GuardPreviewMutation("Set SAN Thin Ratio"))
                                    ctx.Motherboard.SendSetGroupSanThin(anchorRack, grp.GroupName, thinRatios[ti]);
                            }
                            ImGui.EndCombo();
                        }
                    }

                    if (ovcOverFloor)
                    {
                        ImGui.Spacing();
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.StatusErr,
                            $"FLOOR VIOLATION: Active Dedicated lease requires <= {dedLease.MaxGroupOvercommitRatio}:1.");
                    }
                });
            feedback = localFeedback;
        }

        private void DrawRdAndOperationsCards(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot snap,
            MsrRack12U anchorRack,
            MsrGroupSnapshot grp,
            MsrGroupAllocation grpAlloc,
            bool rdOn,
            bool rdLocked,
            ref MsrTimedBanner feedback)
        {
            MsrTimedBanner localFeedback = feedback;
            int blockingContracts = MsrHypervisorEngine.CountContractsBlockingResearchRole(snap.ScopeId, grp.GroupName);
            Vector4 roleAccent = rdOn ? MsrImGuiStyle.AccentCyan : (rdLocked ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.UnitCompute);

            MsrImGuiWidgets.FramedCard(
                $"VeRdCard_{grp.GroupName}",
                MsrImGuiStyle.CardBg,
                MsrImGuiStyle.Border,
                roleAccent,
                4f,
                padR =>
                {
                    MsrImGuiWidgets.Badge("CLUSTER ROLE", MsrImGuiStyle.TextSecondary);
                    ImGui.SameLine();
                    MsrImGuiWidgets.Badge(rdOn ? "R&D LAB" : "PRODUCTION", roleAccent);
                    ImGui.SameLine();
                    MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextSecondary,
                        rdOn
                            ? $"Dedicated Research Lab ({grpAlloc.RdVmCount} Lab VM(s) · {MsrHardwareSpecs.FormatStorageTb(grpAlloc.RdStorageTb)} SAN · Contracts disabled)"
                            : (rdLocked
                                ? $"Locked in Production ({blockingContracts} active/migrating contract(s) in cluster)."
                                : "Hosts Production Contracts. Switch empty cluster to R&D Lab for Research."),
                        Mathf.Max(120f, ImGui.GetContentRegionAvail().x - padR));
                    ImGui.Spacing();

                    bool canToProd = rdOn;
                    bool canToLab = !rdOn && !rdLocked;
                    if (ctx.ControlButton("Production##VeRoleProd", !rdOn ? MsrImGuiStyle.TonePrimary : MsrImGuiStyle.ToneDark, !canToProd) && canToProd)
                    {
                        ctx.Motherboard.SendSetGroupRd(anchorRack, grp.GroupName, false);
                        localFeedback.Show($"Switched '{grp.GroupName}' to Production Role.", 4.0f, MsrImGuiStyle.TextSecondary);
                    }
                    ImGui.SameLine();
                    if (ctx.ControlButton("R&D Lab##VeRoleLab", rdOn ? MsrImGuiStyle.ToneOk : (canToLab ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.ToneDark), !canToLab) && canToLab)
                    {
                        ctx.Motherboard.SendSetGroupRd(anchorRack, grp.GroupName, true);
                        localFeedback.Show($"Dedicated '{grp.GroupName}' as an R&D Lab cluster.", 4.0f, MsrImGuiStyle.AccentCyan);
                    }
                    if (!canToLab && !rdOn && ImGui.IsItemHovered())
                        MsrImGuiWidgets.SetHoverHint($"Locked in Production while {blockingContracts} active or migrating contract(s) exist on this cluster.", MsrHintTone.Warn, "LOCK");

                    ImGui.SameLine();
                    if (MsrImGuiWidgets.Button("Open Research Tab##VeToRes", MsrImGuiStyle.ToneDark))
                        ctx.OpenResearch(rdOn ? MsrResearchSubTab.Clusters : MsrResearchSubTab.TechTree);
                });

            ImGui.Spacing();

            MsrImGuiWidgets.FramedCard(
                $"VeOpsCard_{grp.GroupName}",
                MsrImGuiStyle.CardBg,
                MsrImGuiStyle.Border,
                MsrImGuiStyle.AccentCyan,
                4f,
                padR =>
                {
                    MsrImGuiWidgets.Badge("CLUSTER OPERATIONS", MsrImGuiStyle.AccentCyan);
                    ImGui.Spacing();

                    bool hasEvacuate = !ctx.ViewOnly && grpAlloc.ActiveContractCount > 0 && snap.Groups.Count > 1;
                    if (hasEvacuate)
                    {
                        if (MsrGroupPicker.DrawAnnotatedGroupCombo(
                                snap, "##VeOpsEvacCombo", "Evacuate All Contracts to...", selectedGroup: null,
                                evaluateGroup: dst =>
                                {
                                    bool ok = MsrHypervisorEngine.FindDedicatedContractForGroup(snap, dst.GroupName) == null && dst.OnlineComputeCount > 0;
                                    return (ok, ok ? $"{dst.GroupName} ({dst.OnlineComputeCount}C · {MsrHardwareSpecs.FormatCapacityGb(dst.OnlineRamGb)})" : $"{dst.GroupName} [Unavailable]");
                                },
                                out string destGroup, excludeGroup: grp.GroupName, disableNonReady: true, minWidth: 230f))
                        {
                            if (!ctx.GuardPreviewMutation($"Evacuate {grp.GroupName} -> {destGroup}"))
                            {
                                ctx.Motherboard.SendEvacuateGroup(anchorRack, grp.GroupName, destGroup);
                                localFeedback.Show($"Started evacuating '{grp.GroupName}' -> '{destGroup}'.", 4.5f, MsrImGuiStyle.AccentOrange);
                                ctx.RequestRefresh();
                            }
                        }
                        ImGui.SameLine();
                    }

                    bool canUnassignAll = !ctx.ViewOnly && grp.Members.Count > 0 && grpAlloc.ActiveContractCount == 0;
                    if (canUnassignAll)
                    {
                        if (_confirmUnassignAll.IsPending(1))
                        {
                            if (ctx.ControlButton($"Confirm Unassign {grp.Members.Count} Servers##VeUnallConf", MsrImGuiStyle.ToneDanger))
                            {
                                _confirmUnassignAll.Clear();
                                for (int i = 0; i < grp.Members.Count; i++)
                                    ctx.Motherboard.SendSetUnitGroup(grp.Members[i].Unit.TargetThing, string.Empty);
                                localFeedback.Show($"Returned {grp.Members.Count} server(s) to Unassigned.", 4.5f);
                                ctx.RequestRefresh();
                            }
                            ImGui.SameLine();
                            if (MsrImGuiWidgets.Button("Keep##VeUnallKeep", MsrImGuiStyle.ToneDark))
                                _confirmUnassignAll.Clear();
                        }
                        else if (ctx.ControlButton($"Unassign All Servers ({grp.Members.Count})##VeUnallBtn", MsrImGuiStyle.ToneDark))
                        {
                            _confirmUnassignAll.Arm(1, 5f);
                        }
                    }
                    else if (!hasEvacuate)
                    {
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted,
                            grpAlloc.ActiveContractCount > 0 ? "Create another cluster to evacuate active workloads." : "Assign Compute & Storage hosts to manage cluster.");
                    }
                });
            feedback = localFeedback;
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
                null, MsrImGuiStyle.AccentOrange);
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
