using System;
using System.Collections.Generic;
using ImGuiNET;
using ModularServerRack.Models;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Right detail pane for a selected Server Group: pinned framed context header, Dedicated Lease
    /// callout, 4-card KPI strip, live pool utilization bars, and 4 focused sub-tabs
    /// (Members, Workloads, Policy &amp; Ops, Path Readiness).
    /// </summary>
    internal sealed class MsrGroupDetailView
    {
        private const string GroupRenameKey = "group";

        private readonly MsrInlineRenameState _renameState = new MsrInlineRenameState();
        private MsrInlineConfirmState _confirmDelete;
        private readonly MsrGroupMembersView _membersView;
        private readonly MsrGroupWorkloadsView _workloadsView = new MsrGroupWorkloadsView();
        private readonly MsrGroupPolicyView _policyView = new MsrGroupPolicyView();

        public MsrGroupDetailView(MsrGroupMembersView membersView)
        {
            _membersView = membersView;
        }

        public void Reset()
        {
            _renameState.Cancel();
            _confirmDelete.Clear();
            _membersView.Reset();
            _workloadsView.Reset();
            _policyView.Reset();
        }

        public void OnGroupSwitched()
        {
            _renameState.Cancel();
            _confirmDelete.Clear();
            _policyView.Reset();
        }

        public void OnViewOnlyEnforced()
        {
            _renameState.Cancel();
            _confirmDelete.Clear();
            _policyView.Reset();
        }

        public bool TryHandleEscape()
        {
            if (_renameState.IsActive)
            {
                _renameState.Cancel();
                return true;
            }
            if (_confirmDelete.IsActive)
            {
                _confirmDelete.Clear();
                return true;
            }
            return _policyView.TryHandleEscape();
        }

        public void Draw(
            MsrConsoleContext ctx,
            MsrGroupSnapshot grp,
            List<MsrActiveContract> netContracts,
            List<MsrHypervisorEngine.MsrRdVmEntry> netRdVms,
            ref MsrTimedBanner feedback)
        {
            MsrNetworkSnapshot snap = ctx.Snapshot;
            if (snap == null || grp == null) return;

            _confirmDelete.TickExpiry();

            long scopeId = MsrHypervisorEngine.GetNetworkScopeId(snap);
            int curOvc = MsrHypervisorEngine.GetGroupOvercommitRatio(scopeId, grp.GroupName);
            MsrPlacementPolicy curPol = MsrHypervisorEngine.GetGroupPlacementPolicy(scopeId, grp.GroupName);
            float curSanThin = MsrHypervisorEngine.GetGroupSanThinRatio(scopeId, grp.GroupName);
            bool rdOn = MsrResearchEngine.IsGroupRdEnabled(scopeId, grp.GroupName);
            bool rdLocked = MsrHypervisorEngine.IsGroupBlackBoxDedicatedLocked(snap, grp.GroupName);
            MsrActiveContract dedLease = MsrHypervisorEngine.FindDedicatedContractForGroup(snap, grp.GroupName);
            MsrGroupAllocation grpAlloc = MsrHypervisorEngine.ComputeGroupAllocation(snap, grp.GroupName);

            // =================================================================
            // 1. PINNED FRAMED HEADER CARD
            // =================================================================
            if (!DrawHeaderCard(ctx, grp, curOvc, curPol, curSanThin, grpAlloc, rdOn && !rdLocked, dedLease, ref feedback))
                return; // Group was deleted this frame

            ImGui.Spacing();

            // =================================================================
            // 2. CONTEXTUAL ALERTS (DEDICATED LEASE / LAN OVERSUBSCRIPTION)
            // =================================================================
            if (dedLease != null)
            {
                Vector4 leaseCol = dedLease.IsDedicatedFloorBreached ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.GetTierVec(4);
                MsrImGuiWidgets.FramedCard(
                    $"GrpDedLeaseBanner_{grp.GroupName}",
                    MsrImGuiStyle.CardBg,
                    leaseCol,
                    leaseCol,
                    4f,
                    padR =>
                    {
                        const string jumpLbl = "Inspect Lease##GrpDedJump";
                        float btnW = MsrImGuiWidgets.MeasureButtonWidth(jumpLbl) + 4f;

                        MsrImGuiWidgets.Badge(dedLease.IsDedicatedFloorBreached ? "FLOOR BREACH" : "DEDICATED LEASE", leaseCol);
                        ImGui.SameLine();
                        string rdNote = dedLease.RequiresBlackBoxL2 ? "Air-Gapped (R&D Locked)" : "R&D allowed on idle headroom";
                        MsrImGuiWidgets.TextEllipsis(
                            MsrImGuiStyle.TextPrimary,
                            $"Exclusive Tenant: {dedLease.Title} ({dedLease.ClientName})  ·  SLA {dedLease.SlaHealth:F0}%  ·  {rdNote}",
                            Mathf.Max(120f, ImGui.GetContentRegionAvail().x - btnW - padR - 12f));

                        ImGui.SameLine();
                        MsrImGuiWidgets.AlignRight(btnW + padR, minGap: 8f);
                        if (MsrImGuiWidgets.Button(jumpLbl, MsrImGuiStyle.TonePrimary))
                            ctx.OpenContract(dedLease.ContractId);
                    });
                ImGui.Spacing();
            }

            if (snap.LanCapacityShortfall)
            {
                MsrImGuiWidgets.FramedCard(
                    $"GrpLanWarn_{grp.GroupName}",
                    MsrImGuiStyle.CardBg,
                    MsrImGuiStyle.StatusErr,
                    MsrImGuiStyle.StatusErr,
                    4f,
                    padR =>
                    {
                        MsrImGuiWidgets.Badge("LAN OVER-SUBSCRIBED", MsrImGuiStyle.StatusErr);
                        ImGui.SameLine();
                        MsrImGuiWidgets.TextEllipsis(
                            MsrImGuiStyle.StatusWarn,
                            $"Shared Data Cable network has {snap.ManagedServers}/{snap.TotalLanMaxServers} servers — install additional LAN Switch Modules!",
                            Mathf.Max(120f, ImGui.GetContentRegionAvail().x - padR));
                    });
                ImGui.Spacing();
            }

            if (grpAlloc.IsSanFull)
            {
                MsrImGuiWidgets.FramedCard(
                    $"GrpSanFullWarn_{grp.GroupName}",
                    MsrImGuiStyle.CardBg,
                    MsrImGuiStyle.StatusErr,
                    MsrImGuiStyle.StatusErr,
                    4f,
                    padR =>
                    {
                        MsrImGuiWidgets.Badge("SAN FULL", MsrImGuiStyle.StatusErr);
                        ImGui.SameLine();
                        MsrImGuiWidgets.TextEllipsis(
                            MsrImGuiStyle.StatusErr,
                            $"Physical SSDs reached 100% ({MsrHardwareSpecs.FormatStorageTb(grpAlloc.LiveTotalStorageTb)} / {MsrHardwareSpecs.FormatStorageTb(grp.OnlineStorageTb)})! Contracts are taking Severe SLA drain, writes/downloads paused, compaction accelerated — add SSDs, evacuate, or cancel a workload.",
                            Mathf.Max(120f, ImGui.GetContentRegionAvail().x - padR));
                    });
                ImGui.Spacing();
            }
            else if (grpAlloc.IsSanHigh)
            {
                MsrImGuiWidgets.FramedCard(
                    $"GrpSanHighWarn_{grp.GroupName}",
                    MsrImGuiStyle.CardBg,
                    MsrImGuiStyle.StatusWarn,
                    MsrImGuiStyle.StatusWarn,
                    4f,
                    padR =>
                    {
                        MsrImGuiWidgets.Badge("SAN HIGH", MsrImGuiStyle.StatusWarn);
                        ImGui.SameLine();
                        MsrImGuiWidgets.TextEllipsis(
                            MsrImGuiStyle.StatusWarn,
                            $"Oversubscribed SAN at >= 85% physical fill ({MsrHardwareSpecs.FormatStorageTb(grpAlloc.LiveTotalStorageTb)} / {MsrHardwareSpecs.FormatStorageTb(grp.OnlineStorageTb)} live · {MsrHardwareSpecs.FormatStorageTb(grpAlloc.CommittedStorageTb)} reserved). Add SSDs before hitting 100% SAN FULL!",
                            Mathf.Max(120f, ImGui.GetContentRegionAvail().x - padR));
                    });
                ImGui.Spacing();
            }

            // =================================================================
            // 3. PINNED 4-CARD KPI STRIP (WITH REAL LIVE POWER DRAW)
            // =================================================================
            float liveWatts = ComputeLiveGroupWatts(grp);
            string compSub = grp.OnlineComputeCount < grp.ComputeCount
                ? $"{grp.OnlineComputeCount}/{grp.ComputeCount} Compute online · {MsrHardwareSpecs.FormatCapacityGb(grp.OnlineRamGb)} RAM"
                : $"{MsrHardwareSpecs.FormatCapacityGb(grp.OnlineRamGb)} RAM · {grp.OnlineComputeCount} Compute Srv";
            string storSub = grp.OnlineStorageCount < grp.StorageCount
                ? $"{grp.OnlineStorageCount}/{grp.StorageCount} Storage online · {grp.OnlineStorageThroughputGbps:F1} GB/s"
                : $"{grp.OnlineStorageThroughputGbps:F1} GB/s · {grp.OnlineStorageCount} Storage Srv";
            string pwrSub = grp.MemberCount > 0
                ? $"Peak {MsrHardwareSpecs.FormatPower(grp.PeakWatts)} · Max {grp.MaxTempC:F0}°C"
                : "Assign servers to pool capacity";
            Vector4 pwrAccent = grp.HasOverheatMember ? MsrImGuiStyle.StatusErr
                              : grp.HasOfflineMember ? MsrImGuiStyle.StatusWarn
                              : MsrImGuiStyle.StatusOk;

            MsrImGuiWidgets.KpiStrip(
                new MsrKpiItem("POOLED COMPUTE", $"{grp.OnlineCpuCores} pCPU · {MsrHardwareSpecs.FormatCpuFreqMhz(grp.OnlineCpuMhz)}", compSub, MsrImGuiStyle.UnitCompute),
                new MsrKpiItem("POOLED GPU", $"{grp.OnlineGpuTflops:F0} TF", $"{grp.OnlineGpuVramGb} GB VRAM", MsrImGuiStyle.AccentOrange),
                new MsrKpiItem("POOLED SAN", MsrHardwareSpecs.FormatStorageTb(grp.OnlineStorageTb), storSub, MsrImGuiStyle.UnitStorage),
                new MsrKpiItem("POWER & THERMAL", MsrHardwareSpecs.FormatPower(liveWatts), pwrSub, pwrAccent));

            ImGui.Spacing();

            // =================================================================
            // 4. PINNED LIVE ALLOCATION BARS (ALWAYS VISIBLE FOR HEADROOM SCAN)
            // =================================================================
            string allocHint;
            if (grpAlloc.ActiveContractCount > 0 || grpAlloc.RdVmCount > 0 || grpAlloc.IncomingMigrationCount > 0)
            {
                float liveRatio = grp.OnlineCpuCores > 0 ? (float)grpAlloc.CommittedCpuCores / grp.OnlineCpuCores : 0f;
                allocHint = $"{grpAlloc.CommittedCpuCores} vCPU ({liveRatio:F1}:1 / {curOvc}:1 cap)";
                if (grpAlloc.HasCpuContention) allocHint += " · CPU CONTENTION!";
                if (grpAlloc.IncomingMigrationCount > 0) allocHint += $" · +{grpAlloc.IncomingMigrationCount} Migrating In";
                if (grpAlloc.RdStorageTb > 0.01f) allocHint += $" · {MsrHardwareSpecs.FormatStorageTb(grpAlloc.RdStorageTb)} R&D";
            }
            else
            {
                allocHint = $"Idle · Max {grp.OnlineCpuCores * curOvc} vCPU at {curOvc}:1";
            }

            MsrImGuiWidgets.SectionHeader("LIVE POOL UTILIZATION", allocHint,
                grpAlloc.HasCpuContention ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.AccentCyan);
            MsrResourcePoolBars.DrawGroupAllocationBars("##GrpAllocBars", grp, grpAlloc);

            ImGui.Spacing();

            // =================================================================
            // 5. 4-SUB-TAB NAVIGATION BAR (Members | Workloads | Policy & Ops | Path Readiness)
            // =================================================================
            List<MsrHostingPathReadiness> groupPaths = MsrServerGroups.EvaluateHostingPaths(
                grp.OnlineCpuCores,
                grp.OnlineRamGb,
                grp.OnlineGpuTflops,
                grp.OnlineGpuVramGb,
                grp.OnlineStorageTb,
                grp.OnlineStorageThroughputGbps,
                snap.TotalLanMaxServers,
                snap.LanCapacityShortfall,
                snap.TotalWanBandwidthGbps,
                snap.BestWanTier,
                snap.HasFirewall && snap.HasPin && snap.PrimaryFirewallRackOnline,
                snap.SecurityLevel,
                snap.IsBridgedAirGapBroken);

            int readyPaths = 0;
            for (int i = 0; i < groupPaths.Count; i++)
                if (groupPaths[i].IsReady) readyPaths++;

            int groupVmTotal = grpAlloc.TotalVmCount + grpAlloc.RdVmCount;
            string memLbl = $"Members ({grp.MemberCount})##gsub_mem";
            string wkLbl = groupVmTotal > 0
                ? $"Workloads ({grpAlloc.ActiveContractCount} · {groupVmTotal} VM)##gsub_wk"
                : $"Workloads ({grpAlloc.ActiveContractCount})##gsub_wk";
            bool policyAlert = (dedLease != null && dedLease.IsDedicatedFloorBreached) || grpAlloc.IsSanFull;
            string polLbl = (dedLease != null && dedLease.IsDedicatedFloorBreached) ? "Policy & Ops (!FLOOR)##gsub_pol"
                          : grpAlloc.IsSanFull ? "Policy & Ops (!SAN)##gsub_pol"
                          : "Policy & Ops##gsub_pol";
            string rdLbl = $"Path Readiness ({readyPaths}/8)##gsub_rdy";

            if (MsrImGuiWidgets.Button(memLbl, ctx.GroupSubTab == MsrGroupSubTab.Members ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.TonePrimary))
                ctx.GroupSubTab = MsrGroupSubTab.Members;
            ImGui.SameLine();
            if (MsrImGuiWidgets.Button(wkLbl, ctx.GroupSubTab == MsrGroupSubTab.Workloads ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.TonePrimary))
                ctx.GroupSubTab = MsrGroupSubTab.Workloads;
            ImGui.SameLine();
            if (MsrImGuiWidgets.Button(polLbl, ctx.GroupSubTab == MsrGroupSubTab.Policy ? MsrImGuiStyle.ToneOrange : (policyAlert ? MsrImGuiStyle.ToneDanger : MsrImGuiStyle.TonePrimary)))
                ctx.GroupSubTab = MsrGroupSubTab.Policy;
            ImGui.SameLine();
            if (MsrImGuiWidgets.Button(rdLbl, ctx.GroupSubTab == MsrGroupSubTab.Readiness ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.TonePrimary))
                ctx.GroupSubTab = MsrGroupSubTab.Readiness;

            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();

            // =================================================================
            // 6. ACTIVE SUB-TAB CONTENT
            // =================================================================
            switch (ctx.GroupSubTab)
            {
                case MsrGroupSubTab.Members:
                    _membersView.Draw(ctx, grp, ref feedback);
                    break;
                case MsrGroupSubTab.Workloads:
                    _workloadsView.Draw(ctx, grp, grpAlloc, netContracts, netRdVms, ref feedback);
                    break;
                case MsrGroupSubTab.Policy:
                    _policyView.DrawPolicyAndOps(ctx, grp, grpAlloc, dedLease, ref feedback);
                    break;
                default:
                    MsrGroupPolicyView.DrawPathReadiness(ctx, grp, groupPaths);
                    break;
            }
        }

        /// <summary>
        /// Draws the framed top context header. Returns false if the Group was deleted this frame.
        /// </summary>
        private bool DrawHeaderCard(
            MsrConsoleContext ctx,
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
                                          : grp.MemberCount == 0 ? ("EMPTY", MsrImGuiStyle.StatusOff)
                                          : grp.HasOfflineMember ? ("DEGRADED", MsrImGuiStyle.StatusWarn)
                                          : ("ONLINE", MsrImGuiStyle.StatusOk);

            bool deletedThisFrame = false;
            MsrTimedBanner localFeedback = feedback;

            MsrImGuiWidgets.FramedCard(
                $"GrpHeaderCard_{grp.GroupName}",
                MsrImGuiStyle.ChildBg,
                MsrImGuiStyle.BorderSubtle,
                stCol,
                4f,
                padR =>
                {
                    float availW = Mathf.Max(140f, ImGui.GetContentRegionAvail().x - padR);

                    if (_renameState.IsEditing(GroupRenameKey))
                    {
                        if (_renameState.DrawBar(
                                "RenameGroup",
                                "Rename Group:",
                                MsrImGuiStyle.AccentOrange,
                                MsrServerGroups.MaxGroupNameLength,
                                availW,
                                ctx.ViewOnly,
                                null,
                                out string rawNewName))
                        {
                            string cleanNew = MsrServerGroups.SanitizeGroupName(rawNewName);
                            if (!string.IsNullOrEmpty(cleanNew))
                            {
                                ctx.Motherboard.SendRenameGroup(ctx.GetAnchorRackForGroupOps(), grp.GroupName, cleanNew);
                                if (string.Equals(ctx.WorkloadsGroupFilter, grp.GroupName, StringComparison.OrdinalIgnoreCase))
                                    ctx.WorkloadsGroupFilter = cleanNew;
                                ctx.SelectGroupOptimistic(cleanNew, grp.GroupName);
                                _confirmDelete.Clear();
                                localFeedback.Show($"Renamed group to '{cleanNew}'.", 4.0f, MsrImGuiStyle.StatusOk);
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

                    // Row 1: Group Name + Status Badge + Rename/Delete controls
                    float stBadgeW = MsrImGuiWidgets.MeasureBadgeWidth(stTxt);
                    float nameBudget = Mathf.Max(90f, availW - stBadgeW - rightW - 22f);
                    MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.AccentOrange, grp.GroupName, nameBudget);
                    ImGui.SameLine();
                    MsrImGuiWidgets.Badge(stTxt, stCol);

                    ImGui.SameLine();
                    MsrImGuiWidgets.AlignRight(rightW + padR, minGap: 8f);
                    if (ctx.ControlButton("Rename##GrpRenameBtn", MsrImGuiStyle.ToneDark))
                    {
                        _confirmDelete.Clear();
                        _renameState.Begin(GroupRenameKey, grp.GroupName);
                    }
                    ImGui.SameLine();
                    if (confirmDel)
                    {
                        if (ctx.ControlButton("Confirm Delete?##GrpDelConf", MsrImGuiStyle.ToneDanger))
                        {
                            _confirmDelete.Clear();
                            string deletedName = grp.GroupName;
                            ctx.Motherboard.SendDeleteGroup(ctx.GetAnchorRackForGroupOps(), deletedName);
                            ctx.OpenGroup(string.Empty);
                            if (string.Equals(ctx.WorkloadsGroupFilter, deletedName, StringComparison.OrdinalIgnoreCase))
                                ctx.WorkloadsGroupFilter = string.Empty;
                            localFeedback.Show($"Deleted '{deletedName}' — members returned to Unassigned.", 4.0f);
                            ctx.RequestRefresh();
                            deletedThisFrame = true;
                            return;
                        }
                        ImGui.SameLine();
                        if (MsrImGuiWidgets.Button("Keep##GrpDelKeep", MsrImGuiStyle.ToneDark))
                            _confirmDelete.Clear();
                    }
                    else if (ctx.ControlButton("Delete##GrpDelBtn", MsrImGuiStyle.ToneDanger))
                    {
                        _confirmDelete.Arm(1, 6f);
                    }

                    // Row 2: Compact cluster posture badges
                    string ovcBadgeTxt = curOvc == 1 ? "1:1 DEDICATED" : $"{curOvc}:1 vCPU";
                    Vector4 ovcBadgeCol = curOvc == 1 ? MsrImGuiStyle.StatusOk : (curOvc >= 6 ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.UnitCompute);
                    string polTag = curPol == MsrPlacementPolicy.Consolidated ? "CONSOLIDATED" : "BALANCED";

                    MsrImGuiWidgets.Badge(dedLease != null ? "EXCLUSIVE LEASE" : "SHARED POOL",
                        dedLease != null ? MsrImGuiStyle.GetTierVec(4) : MsrImGuiStyle.TextSecondary);
                    ImGui.SameLine();
                    MsrImGuiWidgets.Badge(ovcBadgeTxt, ovcBadgeCol);
                    ImGui.SameLine();
                    MsrImGuiWidgets.Badge(polTag, MsrImGuiStyle.AccentCyan);

                    if (curSanThin > 1.01f)
                    {
                        ImGui.SameLine();
                        Vector4 thinCol = grpAlloc.IsSanFull ? MsrImGuiStyle.StatusErr
                                        : grpAlloc.IsSanHigh ? MsrImGuiStyle.StatusWarn
                                        : MsrImGuiStyle.AccentOrange;
                        MsrImGuiWidgets.Badge($"SAN {MsrHypervisorEngine.FormatSanThinRatioShort(curSanThin).ToUpperInvariant()}", thinCol);
                    }

                    if (grp.HasComputeRedundancy) { ImGui.SameLine(); MsrImGuiWidgets.Badge("N+1 COMPUTE", MsrImGuiStyle.UnitCompute); }
                    if (grp.HasStorageRedundancy) { ImGui.SameLine(); MsrImGuiWidgets.Badge("N+1 STORAGE", MsrImGuiStyle.UnitStorage); }
                    if (rdActive)                 { ImGui.SameLine(); MsrImGuiWidgets.Badge("R&D ON", MsrImGuiStyle.AccentOrange); }
                });

            feedback = localFeedback;
            return !deletedThisFrame;
        }

        private static float ComputeLiveGroupWatts(MsrGroupSnapshot grp)
        {
            if (grp == null) return 0f;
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
