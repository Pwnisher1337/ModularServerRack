using System;
using System.Collections.Generic;
using ImGuiNET;
using ModularServerRack.Models;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Groups Sub-Tab 3 (Hypervisor Policy, Overcommit, DRS Placement &amp; Rebalance, R&amp;D,
    /// Dedicated Lease Floor, and Cluster Operations) and Sub-Tab 4 (8 Hosting Paths Readiness).
    /// </summary>
    internal sealed class MsrGroupPolicyView
    {
        private MsrInlineConfirmState _confirmUnassignAll;

        public void Reset()
        {
            _confirmUnassignAll.Clear();
        }

        public bool TryHandleEscape()
        {
            if (!_confirmUnassignAll.IsActive) return false;
            _confirmUnassignAll.Clear();
            return true;
        }

        public void DrawPolicyAndOps(
            MsrConsoleContext ctx,
            MsrGroupSnapshot grp,
            MsrGroupAllocation grpAlloc,
            MsrActiveContract dedLease,
            ref MsrTimedBanner feedback)
        {
            MsrNetworkSnapshot snap = ctx.Snapshot;
            if (snap == null || grp == null) return;

            _confirmUnassignAll.TickExpiry();

            long scopeId = MsrHypervisorEngine.GetNetworkScopeId(snap);
            int curOvc = MsrHypervisorEngine.GetGroupOvercommitRatio(scopeId, grp.GroupName);
            MsrPlacementPolicy curPol = MsrHypervisorEngine.GetGroupPlacementPolicy(scopeId, grp.GroupName);
            bool rdOn = MsrResearchEngine.IsGroupRdEnabled(scopeId, grp.GroupName);
            bool rdAirGapLocked = MsrHypervisorEngine.IsGroupBlackBoxDedicatedLocked(snap, grp.GroupName);

            // =================================================================
            // 1. DEDICATED GROUP LEASE FLOOR (WHEN LEASED — SHARED COMPONENT)
            // =================================================================
            if (dedLease != null)
            {
                MsrDedicatedFloorTable.Draw(ctx, dedLease, "grp_policy");
                ImGui.Spacing();
            }

            // =================================================================
            // 2. HYPERVISOR SCHEDULING & OVERCOMMIT CARD
            // =================================================================
            MsrTimedBanner localFeedback = feedback;
            bool ovcOverFloor = dedLease != null && dedLease.MaxGroupOvercommitRatio > 0 && curOvc > dedLease.MaxGroupOvercommitRatio;
            Vector4 schedAccent = ovcOverFloor ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.UnitCompute;

            MsrImGuiWidgets.FramedCard(
                $"GrpSchedCard_{grp.GroupName}",
                MsrImGuiStyle.CardBg,
                MsrImGuiStyle.Border,
                schedAccent,
                4f,
                padR =>
                {
                    MsrImGuiWidgets.Badge("HYPERVISOR SCHEDULING", schedAccent);
                    ImGui.SameLine();
                    int maxVcpu = grp.OnlineCpuCores * curOvc;
                    float liveRatio = grp.OnlineCpuCores > 0 ? (float)grpAlloc.CommittedCpuCores / grp.OnlineCpuCores : 0f;
                    MsrImGuiWidgets.TextEllipsis(
                        MsrImGuiStyle.TextSecondary,
                        $"vCPU Pool: {grpAlloc.CommittedCpuCores} / {maxVcpu} vCPU ({liveRatio:F1}:1 live vs {curOvc}:1 cap)",
                        Mathf.Max(120f, ImGui.GetContentRegionAvail().x - padR));

                    ImGui.Spacing();

                    // Overcommit Cap Combo
                    string ovcPrev = $"vCPU Cap: {curOvc}:1";
                    if (!ctx.ViewOnly)
                    {
                        if (MsrImGuiWidgets.BeginAutoCombo("##GrpOvcCombo", ovcPrev, minWidth: 155f))
                        {
                            int[] ratios = { 1, 2, 4, 6 };
                            string[] labels =
                            {
                                "1:1 Dedicated (Zero contention — HFT / CPU HPC Batch)",
                                "2:1 Conservative (AI Training / Render / DB / Media)",
                                "4:1 Enterprise (Cloud Web / API / GPU Inference)",
                                "6:1 High Density (Control / Storage / Light Cloud)"
                            };
                            for (int ri = 0; ri < ratios.Length; ri++)
                            {
                                if (ImGui.Selectable($"{labels[ri]}##ovc_{ratios[ri]}", curOvc == ratios[ri]))
                                {
                                    ctx.Motherboard.SendSetGroupOvercommit(ctx.GetAnchorRackForGroupOps(), grp.GroupName, ratios[ri]);
                                    localFeedback.Show($"Set '{grp.GroupName}' CPU overcommit cap to {ratios[ri]}:1 ({grp.OnlineCpuCores * ratios[ri]} max vCPU).", 4.5f, MsrImGuiStyle.AccentCyan);
                                }
                            }
                            ImGui.EndCombo();
                        }
                    }
                    else
                    {
                        MsrImGuiWidgets.Badge(ovcPrev, MsrImGuiStyle.UnitCompute);
                    }

                    // Placement Policy Combo
                    ImGui.SameLine();
                    string polPrev = $"Placement: {MsrHypervisorEngine.FormatPlacementPolicyShort(curPol)}";
                    if (!ctx.ViewOnly)
                    {
                        if (MsrImGuiWidgets.BeginAutoCombo("##GrpPolCombo", polPrev, minWidth: 195f))
                        {
                            MsrPlacementPolicy[] pols = { MsrPlacementPolicy.Balanced, MsrPlacementPolicy.Consolidated };
                            string[] polLabels =
                            {
                                "Balanced (Spread VMs evenly across matching hosts)",
                                "Consolidated (Pack active hosts up to ~80% MHz before spilling)"
                            };
                            for (int pi = 0; pi < pols.Length; pi++)
                            {
                                if (ImGui.Selectable($"{polLabels[pi]}##pol_{(int)pols[pi]}", curPol == pols[pi]))
                                {
                                    ctx.Motherboard.SendSetGroupPlacementPolicy(ctx.GetAnchorRackForGroupOps(), grp.GroupName, pols[pi]);
                                    localFeedback.Show($"Set '{grp.GroupName}' placement policy to {MsrHypervisorEngine.FormatPlacementPolicyShort(pols[pi])} — click Rebalance to re-lay out existing VMs.", 4.5f);
                                }
                            }
                            ImGui.EndCombo();
                        }
                    }
                    else
                    {
                        MsrImGuiWidgets.Badge(polPrev, MsrImGuiStyle.AccentCyan);
                    }

                    ImGui.SameLine();
                    if (ctx.ControlButton("Rebalance Now##GrpRebal", MsrImGuiStyle.TonePrimary))
                    {
                        ctx.Motherboard.SendRebalanceGroup(ctx.GetAnchorRackForGroupOps(), grp.GroupName);
                        localFeedback.Show($"Rebalanced '{grp.GroupName}' using {MsrHypervisorEngine.FormatPlacementPolicyShort(curPol)} policy.", 4.5f, MsrImGuiStyle.StatusOk);
                        ctx.RequestRefresh();
                    }
                    if (ImGui.IsItemHovered())
                        MsrImGuiWidgets.ShowTooltip($"Re-places all running VMs in '{grp.GroupName}' according to the active {MsrHypervisorEngine.FormatPlacementPolicyShort(curPol)} policy while strictly enforcing per-host RAM & GPU limits.");

                    if (ovcOverFloor)
                    {
                        ImGui.Spacing();
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.StatusErr,
                            $"FLOOR VIOLATION: Active Dedicated lease requires vCPU Cap <= {dedLease.MaxGroupOvercommitRatio}:1 (currently {curOvc}:1).");
                    }
                });

            ImGui.Spacing();

            // =================================================================
            // 3. PREEMPTIBLE R&D PARTICIPATION CARD
            // =================================================================
            Vector4 rdAccent = rdAirGapLocked ? MsrImGuiStyle.StatusWarn
                             : rdOn ? MsrImGuiStyle.AccentOrange
                             : MsrImGuiStyle.TextMuted;
            MsrImGuiWidgets.FramedCard(
                $"GrpRdCard_{grp.GroupName}",
                MsrImGuiStyle.CardBg,
                MsrImGuiStyle.Border,
                rdAccent,
                4f,
                padR =>
                {
                    string rdBadge = rdAirGapLocked ? "R&D AIR-GAP LOCKED" : (rdOn ? "R&D ENABLED" : "R&D DISABLED");
                    MsrImGuiWidgets.Badge(rdBadge, rdAccent);
                    ImGui.SameLine();
                    string rdDesc = rdAirGapLocked
                        ? "Air-gapped Black-Box Dedicated lease prohibits background R&D workloads on this Group."
                        : rdOn
                            ? $"Spare physical GHz & SAN headroom contribute to Research ({grpAlloc.RdVmCount} R&D VM(s) · {MsrHardwareSpecs.FormatStorageTb(grpAlloc.RdStorageTb)} scratch · yields automatically to Contracts)."
                            : "Enable to put idle Compute GHz & free SAN space to work on Research projects.";
                    MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextSecondary, rdDesc, Mathf.Max(120f, ImGui.GetContentRegionAvail().x - padR));

                    ImGui.Spacing();
                    if (rdAirGapLocked)
                    {
                        MsrImGuiWidgets.ControlButton("R&D Locked by Black-Box Lease##GrpRdLock", MsrImGuiStyle.ToneDark, disabled: true);
                    }
                    else
                    {
                        if (ctx.ControlButton(rdOn ? "Disable R&D on Group##GrpRdTog" : "Enable R&D on Group##GrpRdTog",
                                rdOn ? MsrImGuiStyle.ToneDark : MsrImGuiStyle.ToneOrange))
                        {
                            ctx.Motherboard.SendSetGroupRd(ctx.GetAnchorRackForGroupOps(), grp.GroupName, !rdOn);
                            localFeedback.Show(!rdOn
                                ? $"Enabled R&D on '{grp.GroupName}' — unused physical GHz & SAN headroom now contribute to Research."
                                : $"Disabled R&D on '{grp.GroupName}'.", 4.5f, MsrImGuiStyle.AccentOrange);
                        }
                    }

                    ImGui.SameLine();
                    if (MsrImGuiWidgets.Button("Open Research Tab##GrpToRes", MsrImGuiStyle.ToneDark))
                        ctx.OpenResearch();
                });

            ImGui.Spacing();

            // =================================================================
            // 4. CLUSTER MAINTENANCE & EVACUATION CARD
            // =================================================================
            MsrImGuiWidgets.FramedCard(
                $"GrpOpsCard_{grp.GroupName}",
                MsrImGuiStyle.CardBg,
                MsrImGuiStyle.Border,
                MsrImGuiStyle.AccentCyan,
                4f,
                padR =>
                {
                    MsrImGuiWidgets.Badge("CLUSTER OPERATIONS", MsrImGuiStyle.AccentCyan);
                    ImGui.SameLine();
                    MsrImGuiWidgets.TextEllipsis(
                        MsrImGuiStyle.TextSecondary,
                        "Live-migrate contracts off this cluster before maintenance or clear all server assignments.",
                        Mathf.Max(120f, ImGui.GetContentRegionAvail().x - padR));

                    ImGui.Spacing();

                    bool hasEvacuate = !ctx.ViewOnly && grpAlloc.ActiveContractCount > 0 && snap.Groups.Count > 1;
                    if (hasEvacuate)
                    {
                        if (MsrGroupPicker.DrawAnnotatedGroupCombo(
                                snap,
                                "##GrpOpsEvacCombo",
                                "Evacuate All Contracts to...",
                                selectedGroup: null,
                                evaluateGroup: dst =>
                                {
                                    MsrActiveContract ded = MsrHypervisorEngine.FindDedicatedContractForGroup(snap, dst.GroupName);
                                    bool ok = ded == null && dst.OnlineComputeCount > 0;
                                    string lbl = ded != null
                                        ? $"{dst.GroupName}  [Exclusively leased]"
                                        : dst.OnlineComputeCount <= 0
                                            ? $"{dst.GroupName}  [No online Compute]"
                                            : $"{dst.GroupName}  ({dst.OnlineComputeCount}C · {MsrHardwareSpecs.FormatCapacityGb(dst.OnlineRamGb)} · {MsrHardwareSpecs.FormatStorageTb(dst.OnlineStorageTb)})";
                                    return (ok, lbl);
                                },
                                out string destGroup,
                                excludeGroup: grp.GroupName,
                                disableNonReady: true,
                                minWidth: 230f))
                        {
                            ctx.Motherboard.SendEvacuateGroup(ctx.GetAnchorRackForGroupOps(), grp.GroupName, destGroup);
                            localFeedback.Show($"Started evacuating '{grp.GroupName}' -> '{destGroup}'.", 4.5f, MsrImGuiStyle.AccentOrange);
                            ctx.RequestRefresh();
                        }
                        ImGui.SameLine();
                    }

                    bool canUnassignAll = !ctx.ViewOnly && grp.Members.Count > 0 && grpAlloc.ActiveContractCount == 0;
                    if (canUnassignAll)
                    {
                        if (_confirmUnassignAll.IsPending(1))
                        {
                            if (ctx.ControlButton($"Confirm Unassign {grp.Members.Count} Servers##UnallConf", MsrImGuiStyle.ToneDanger))
                            {
                                _confirmUnassignAll.Clear();
                                for (int i = 0; i < grp.Members.Count; i++)
                                    ctx.Motherboard.SendSetUnitGroup(grp.Members[i].Unit.UnitRef, string.Empty);
                                localFeedback.Show($"Returned {grp.Members.Count} server(s) from '{grp.GroupName}' to Unassigned.", 4.5f);
                                ctx.RequestRefresh();
                            }
                            ImGui.SameLine();
                            if (MsrImGuiWidgets.Button("Keep##UnallKeep", MsrImGuiStyle.ToneDark))
                                _confirmUnassignAll.Clear();
                        }
                        else if (ctx.ControlButton($"Unassign All Servers ({grp.Members.Count})##UnallBtn", MsrImGuiStyle.ToneDark))
                        {
                            _confirmUnassignAll.Arm(1, 5f);
                        }
                    }
                    else if (!hasEvacuate)
                    {
                        string opsHint = grpAlloc.ActiveContractCount > 0
                            ? "Create a second Server Group to evacuate active contracts off this cluster."
                            : "Assign servers on the Members tab to manage cluster operations.";
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, opsHint);
                    }
                });

            feedback = localFeedback;
        }

        public static void DrawPathReadiness(MsrConsoleContext ctx, MsrGroupSnapshot grp, List<MsrHostingPathReadiness> groupPaths)
        {
            MsrNetworkSnapshot snap = ctx.Snapshot;
            if (snap == null || grp == null || groupPaths == null) return;

            int readyCnt = 0;
            for (int i = 0; i < groupPaths.Count; i++)
                if (groupPaths[i].IsReady) readyCnt++;

            // Shared Network Fabric summary strip
            Vector4 fabricAccent = snap.LanCapacityShortfall ? MsrImGuiStyle.StatusErr
                                 : snap.TotalWanBandwidthGbps <= 0.01f ? MsrImGuiStyle.StatusWarn
                                 : MsrImGuiStyle.AccentCyan;
            MsrImGuiWidgets.FramedCard(
                $"GrpFabricCard_{grp.GroupName}",
                MsrImGuiStyle.CardBg,
                MsrImGuiStyle.BorderSubtle,
                fabricAccent,
                4f,
                padR =>
                {
                    float sp = ImGui.GetStyle().ItemSpacing.x;
                    float secW = MsrImGuiWidgets.MeasureButtonWidth("Security Tab##GrpRdSec");
                    float offW = MsrImGuiWidgets.MeasureButtonWidth("Browse Offers##GrpRdOff");
                    float rightW = secW + sp + offW + 4f;

                    MsrImGuiWidgets.Badge("SHARED FABRIC", fabricAccent);
                    ImGui.SameLine();
                    string wanTxt = snap.TotalWanBandwidthGbps > 0.01f
                        ? $"WAN {MsrHardwareSpecs.FormatBandwidthGbps(snap.TotalWanBandwidthGbps)} (T{snap.BestWanTier} · {snap.BestWanLatencyMs}ms)"
                        : "No WAN Uplink";
                    string fabLine = $"LAN {snap.ManagedServers}/{snap.TotalLanMaxServers} Srv  ·  {wanTxt}  ·  {MsrHardwareSpecs.FormatSecurityLevelShort(snap.SecurityLevel)}";
                    MsrImGuiWidgets.TextEllipsis(
                        snap.LanCapacityShortfall ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.TextPrimary,
                        fabLine,
                        Mathf.Max(120f, ImGui.GetContentRegionAvail().x - rightW - padR - 12f));

                    ImGui.SameLine();
                    MsrImGuiWidgets.AlignRight(rightW + padR, minGap: 8f);
                    if (MsrImGuiWidgets.Button("Security Tab##GrpRdSec", MsrImGuiStyle.ToneDark))
                        ctx.OpenSecurity();
                    ImGui.SameLine();
                    if (MsrImGuiWidgets.Button("Browse Offers##GrpRdOff", MsrImGuiStyle.ToneOrange))
                        ctx.OpenContracts(MsrContractsSubTab.Offers);
                });

            ImGui.Spacing();

            MsrImGuiWidgets.BadgedSectionHeader(
                "8 HOSTING PATHS ELIGIBILITY",
                $"Evaluated from '{grp.GroupName}' online pool + shared LAN/WAN/Firewall",
                $"{readyCnt} / 8 READY",
                readyCnt >= 6 ? MsrImGuiStyle.StatusOk : (readyCnt > 0 ? MsrImGuiStyle.AccentOrange : MsrImGuiStyle.StatusWarn),
                "Shows which Hosting Path categories this Group can qualify for. Individual offers may also require higher capacity or an exclusive Group.",
                MsrImGuiStyle.AccentOrange);
            ImGui.Spacing();

            MsrHostingPathsTable.Draw("##GroupHostingPathsTable", groupPaths);
        }
    }
}
