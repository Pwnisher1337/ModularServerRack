using System;
using System.Collections.Generic;
using ImGuiNET;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Centered floating modal (<see cref="IMsrPopupWindow"/>) for live-migrating Customer VMs off a
    /// Compute Host onto peer hosts in the same MSR-VE cluster WITHOUT locking the host into Maintenance Mode,
    /// plus 1-click bulk unpinning of all pinned VMs on the host.
    /// </summary>
    internal sealed class MsrHostMigratePopup : IMsrPopupWindow
    {
        private bool _isOpen;
        private int _focusVersion;
        private long _scopeId;
        private long _rackRefId;
        private long _hostRefId;
        private bool _includePinned = true;
        private bool _pinOnTarget;
        private MsrTimedBanner _feedback;

        private readonly List<MsrGroupMemberSnapshot> _peerBuf = new List<MsrGroupMemberSnapshot>(16);

        public string WindowId => "MsrHostMigratePopup";
        public bool IsOpen => _isOpen;
        public int FocusVersion => _focusVersion;

        public void Open(MsrNetworkSnapshot snap, MsrRackSnapshot rack, MsrUnitSnapshot hostUnit)
        {
            if (snap == null || hostUnit == null || !hostUnit.IsCompute) return;
            _scopeId = snap.ScopeId;
            _rackRefId = rack != null ? rack.ReferenceId : 0L;
            _hostRefId = hostUnit.ReferenceId;
            _includePinned = true;
            _pinOnTarget = false;
            _feedback.Clear();
            _isOpen = true;
            _focusVersion++;
        }

        public void Close()
        {
            _isOpen = false;
            _hostRefId = 0L;
            _rackRefId = 0L;
            _scopeId = 0L;
            _feedback.Clear();
        }

        public bool TryHandleEscape()
        {
            if (!_isOpen) return false;
            Close();
            return true;
        }

        public void Draw(MsrConsoleContext ctx)
        {
            if (!_isOpen || ctx == null || ctx.Snapshot == null || _hostRefId == 0L) return;

            MsrNetworkSnapshot siteSnap = ctx.GetSiteSnapshot(_scopeId, allowPaused: false) ?? ctx.Snapshot;
            MsrRackSnapshot rack = _rackRefId != 0L
                ? MsrConsoleContext.FindRack(siteSnap, _rackRefId)
                : MsrConsoleContext.FindRackContainingUnit(siteSnap, _hostRefId);
            MsrUnitSnapshot host = MsrConsoleContext.FindUnit(rack, _hostRefId);

            if (host == null || !host.IsCompute)
            {
                Close();
                return;
            }

            float sw = MsrUiRuntime.ScreenWidth;
            float sh = MsrUiRuntime.ScreenHeight;
            float w = Mathf.Clamp(1000f, 680f, sw * 0.90f);
            float h = Mathf.Clamp(580f, 390f, sh * 0.86f);

            ImGui.SetNextWindowSize(new Vector2(w, h), ImGuiCond.Appearing);
            ImGui.SetNextWindowPos(new Vector2((sw - w) * 0.5f, (sh - h) * 0.5f), ImGuiCond.Appearing);
            ImGui.SetNextWindowSizeConstraints(new Vector2(620f, 360f), new Vector2(sw * 0.94f, sh * 0.90f));

            bool keepOpen = _isOpen;
            string rackName = rack != null ? rack.DisplayName : "Rack";
            string title = $"Migrate VMs Off Host — {host.DisplayName} ({rackName})###MsrHostMigratePopup";
            bool expanded = ImGui.Begin(title, ref keepOpen, ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoCollapse);
            try
            {
                if (!keepOpen)
                {
                    Close();
                    return;
                }

                if (expanded)
                {
                    MsrImGuiWidgets.BeginConsoleFrameHints();
                    DrawBody(ctx, siteSnap, rack, host);
                }
            }
            finally
            {
                ImGui.End();
            }
        }

        private void DrawBody(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot siteSnap,
            MsrRackSnapshot rack,
            MsrUnitSnapshot host)
        {
            _feedback.Draw();
            if (_feedback.IsActive) ImGui.Spacing();

            MsrGroupSnapshot grp = !string.IsNullOrEmpty(host.GroupName)
                ? MsrConsoleContext.FindGroup(siteSnap, host.GroupName)
                : null;
            MsrHostVmStats hs = MsrConsoleFormatters.GetHostVmStats(host.ReferenceId);
            int custCount = 0;
            int pinnedCount = 0;
            int rdCount = 0;
            if (hs.HostedVms != null)
            {
                for (int i = 0; i < hs.HostedVms.Count; i++)
                {
                    MsrVmInstance vm = hs.HostedVms[i];
                    if (vm.VmId < 0) { rdCount++; continue; }
                    if (vm.Status == MsrVmStatus.ShuttingDown || vm.IsDownloadingExpansion || vm.IsMaintenanceParked) continue;
                    custCount++;
                    if (vm.IsHostPinned) pinnedCount++;
                }
            }

            MsrRack12U anchorRack = rack?.RackRef ?? ctx.GetAnchorRackForSnapshot(siteSnap);
            int ovc = grp != null ? MsrHypervisorEngine.GetGroupOvercommitRatio(siteSnap.ScopeId, grp.GroupName) : 2;

            // 1. Source Host Summary Card
            float worstDelay = Math.Max(hs.HostCpuDelayMs, hs.HostGpuDelayMs);
            Vector4 sumAccent = host.IsInMaintenance ? MsrImGuiStyle.StatusWarn
                              : host.IsDraining ? MsrImGuiStyle.AccentCyan
                              : custCount > 0 ? MsrImGuiStyle.UnitCompute
                              : MsrImGuiStyle.StatusOk;
            MsrImGuiWidgets.FramedCard(
                $"HostMigSummary_{host.ReferenceId}",
                MsrImGuiStyle.CardBg,
                MsrImGuiStyle.Border,
                sumAccent,
                4f,
                padR =>
                {
                    string stateBadge = host.IsDraining ? "DRAINING"
                                      : host.IsInMaintenance ? "MAINTENANCE"
                                      : custCount > 0 ? $"{custCount} CUSTOMER VM{(custCount == 1 ? "" : "s")}"
                                      : "IDLE";
                    MsrImGuiWidgets.Badge(stateBadge, sumAccent);
                    if (pinnedCount > 0)
                    {
                        ImGui.SameLine(0f, 6f);
                        MsrImGuiWidgets.Badge($"{pinnedCount} PINNED", MsrImGuiStyle.AccentCyan);
                    }
                    if (rdCount > 0)
                    {
                        ImGui.SameLine(0f, 6f);
                        MsrImGuiWidgets.Badge($"{rdCount} R&D", MsrImGuiStyle.AccentOrange);
                    }
                    ImGui.SameLine(0f, 8f);
                    string grpTxt = grp != null ? $"Cluster '{grp.GroupName}' ({ovc}:1 vCPU/vGPU)" : "Unassigned";
                    MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextPrimary,
                        $"{host.DisplayName}  ·  {grpTxt}",
                        Mathf.Max(120f, ImGui.GetContentRegionAvail().x - padR));

                    string gpuLine = host.Specs.GpuCores > 0
                        ? $" · GPU {hs.AllocVgpu}/{host.Specs.GpuCores * ovc}v ({hs.AllocGpuVramGb}/{host.Specs.GpuVramGb} GB)"
                        : string.Empty;
                    MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextSecondary,
                        $"Load: {hs.AllocVcpu}/{host.Specs.CpuCores * ovc} vCPU ({host.Specs.AvgCpuClockGhz:F2} GHz) · RAM {MsrHardwareSpecs.FormatCapacityGb(hs.AllocRamGb)}/{MsrHardwareSpecs.FormatCapacityGb(host.Specs.RamGb)}{gpuLine} · Delay +{worstDelay:F0} ms",
                        Mathf.Max(140f, ImGui.GetContentRegionAvail().x - padR));
                });

            ImGui.Spacing();

            // 2. Scrollable Body (Auto-Migrate + Peer Targets Table)
            float footerReserve = 66f + MsrImGuiWidgets.LineHeight + 16f;
            float bodyH = Mathf.Max(140f, ImGui.GetContentRegionAvail().y - footerReserve);
            if (ImGui.BeginChild("##HostMigBodyScroll", new Vector2(0f, bodyH), false))
            {
                if (grp == null)
                {
                    MsrImGuiWidgets.InfoBox(
                        "HostMigNoGrp",
                        "Host is not assigned to an MSR-VE Cluster",
                        "Assign this host to a multi-host MSR-VE cluster before live-migrating VMs to peer nodes.",
                        MsrImGuiStyle.TextSecondary,
                        badgeText: "UNASSIGNED");
                }
                else if (custCount == 0)
                {
                    string emptyBody = rdCount > 0
                        ? $"This host only runs {rdCount} preemptible R&D worker VM(s), which automatically spread across all Active Lab hosts. Use Maintenance Mode below if you need to pull hardware safely."
                        : "Zero active Customer VMs are currently running on this host. It is already clear.";
                    MsrImGuiWidgets.InfoBox(
                        "HostMigEmpty",
                        "No Customer VMs to Migrate",
                        emptyBody,
                        MsrImGuiStyle.StatusOk,
                        badgeText: "CLEAR");
                }
                else
                {
                    // Collect sibling Compute hosts up front so single-host clusters display a crisp notice
                    _peerBuf.Clear();
                    for (int i = 0; i < grp.Members.Count; i++)
                    {
                        MsrGroupMemberSnapshot m = grp.Members[i];
                        if (m.Unit != null && m.Unit.IsCompute && m.Unit.ReferenceId != host.ReferenceId)
                            _peerBuf.Add(m);
                    }

                    if (_peerBuf.Count == 0)
                    {
                        MsrImGuiWidgets.InfoBox(
                            "HostMigNoPeers",
                            $"Single-Host Cluster '{grp.GroupName}' — No Peer Compute Hosts Available",
                            $"Assign another Compute Server or Blade to '{grp.GroupName}' to live-migrate VMs off '{host.DisplayName}' without downtime. To remove hardware right now with zero crash penalty, use Maintenance Mode below (gracefully parks VMs onto SAN).",
                            MsrImGuiStyle.StatusWarn,
                            badgeText: "SINGLE HOST",
                            drawFooter: pinnedCount > 0 && !ctx.ViewOnly ? (Action)(() =>
                            {
                                if (ctx.ControlButton($"Unpin All on Host ({pinnedCount})##hmUnpinSolo", MsrImGuiStyle.TonePrimary))
                                {
                                    ctx.Motherboard.SendUnpinHostVms(anchorRack, host.ReferenceId);
                                    _feedback.Show($"Unpinned all {pinnedCount} VM(s) on '{host.DisplayName}'.", 4.5f, MsrImGuiStyle.AccentCyan);
                                    ctx.RequestRefresh();
                                }
                            }) : null);
                    }
                    else
                    {
                        // Dry-run Auto-Migrate preview
                        MsrHypervisorEngine.SimulateMigrateHostVmsPreview(
                            siteSnap, host.ReferenceId, 0L, _includePinned,
                            out int autoMovable, out int autoFit, out int autoPinSkip, out int autoBlocked);

                        // Auto-Migrate & Bulk Unpin Controls Card
                        MsrImGuiWidgets.FramedCard(
                            $"HostMigAutoCard_{host.ReferenceId}",
                            MsrImGuiStyle.CardBg,
                            MsrImGuiStyle.Border,
                            MsrImGuiStyle.AccentCyan,
                            4f,
                            padR =>
                            {
                                MsrImGuiWidgets.Badge("LIVE vMOTION", MsrImGuiStyle.AccentCyan);
                                ImGui.SameLine(0f, 8f);
                                MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextPrimary,
                                    "Auto-Distribute to Cluster Peers (Host Stays Online & Active)",
                                    Mathf.Max(140f, ImGui.GetContentRegionAvail().x - padR));
                                ImGui.Spacing();

                                if (pinnedCount > 0)
                                {
                                    ImGui.Checkbox($"Include {pinnedCount} pinned VM(s) (unpin on move)##hmIncPin", ref _includePinned);
                                    if (ImGui.IsItemHovered())
                                        MsrImGuiWidgets.SetHoverHint("When checked, host-pinned VMs are unpinned and live-migrated to peers too. Uncheck to migrate only unpinned VMs.", MsrHintTone.Info, "PIN");
                                    ImGui.SameLine(0f, 16f);
                                }

                                ImGui.Checkbox("Pin migrated VMs on destination##hmPinDst", ref _pinOnTarget);
                                if (ImGui.IsItemHovered())
                                    MsrImGuiWidgets.SetHoverHint("Leave unchecked to keep VMs unpinned (recommended so Auto-DRS / Rebalance can move them later).", MsrHintTone.Info, "PIN");

                                ImGui.Spacing();

                                Vector4 prevCol = autoFit == autoMovable && autoFit > 0 ? MsrImGuiStyle.StatusOk
                                                : autoFit > 0 ? MsrImGuiStyle.StatusWarn
                                                : MsrImGuiStyle.StatusErr;
                                string prevTxt;
                                if (autoMovable == 0 && autoPinSkip > 0)
                                    prevTxt = $"All {autoPinSkip} VM(s) on this host are Pinned — check 'Include pinned VMs' or click 'Unpin All' below.";
                                else if (autoFit == autoMovable && autoFit > 0)
                                    prevTxt = $"Ready: all {autoFit} VM(s) fit cleanly onto peer host(s) with zero downtime." + (autoPinSkip > 0 ? $" ({autoPinSkip} pinned kept here.)" : "");
                                else if (autoFit > 0)
                                    prevTxt = $"Partial fit: {autoFit}/{autoMovable} VM(s) will migrate; {autoBlocked} will stay running safely on this host (peers lack 1:1 RAM/VRAM or vCPU).";
                                else
                                    prevTxt = "No peer host currently has enough free 1:1 RAM/VRAM or vCPU headroom for these VMs.";

                                MsrImGuiWidgets.TextEllipsis(prevCol, prevTxt, Mathf.Max(160f, ImGui.GetContentRegionAvail().x - padR));
                                ImGui.Spacing();

                                string autoBtnLbl = autoFit > 0
                                    ? $"Auto-Migrate {autoFit} VM{(autoFit == 1 ? "" : "s")} to Peers##hmAutoBtn"
                                    : "Auto-Migrate to Peers##hmAutoBtn";
                                if (ctx.ControlButton(autoBtnLbl, MsrImGuiStyle.ToneOrange, disabled: autoFit <= 0))
                                {
                                    ctx.Motherboard.SendMigrateHostVms(anchorRack, host.ReferenceId, 0L, _includePinned, _pinOnTarget);
                                    _feedback.Show($"Live-migrated {autoFit} VM(s) off '{host.DisplayName}' onto cluster peers.", 4.5f, MsrImGuiStyle.StatusOk);
                                    ctx.RequestRefresh();
                                }

                                if (pinnedCount > 0)
                                {
                                    ImGui.SameLine(0f, 8f);
                                    if (ctx.ControlButton($"Unpin All on Host ({pinnedCount})##hmUnpinAll", MsrImGuiStyle.TonePrimary))
                                    {
                                        ctx.Motherboard.SendUnpinHostVms(anchorRack, host.ReferenceId);
                                        _feedback.Show($"Unpinned all {pinnedCount} VM(s) on '{host.DisplayName}' (kept running here, auto-placement re-enabled).", 4.5f, MsrImGuiStyle.AccentCyan);
                                        ctx.RequestRefresh();
                                    }
                                    if (ImGui.IsItemHovered())
                                        MsrImGuiWidgets.SetHoverHint("Clears the PIN lock on every VM on this host without moving them right away.", MsrHintTone.Info, "UNPIN");
                                }
                            });

                        ImGui.Spacing();

                        MsrImGuiWidgets.SectionHeader(
                            $"OR MIGRATE TO A SPECIFIC PEER HOST IN '{grp.GroupName}' ({_peerBuf.Count})",
                            "Strict 1:1 RAM/VRAM check · VMs stay on target host",
                            MsrImGuiStyle.UnitCompute);
                        ImGui.Spacing();

                        DrawPeerTargetsTable(ctx, siteSnap, anchorRack, host, ovc);
                    }
                }
            }
            ImGui.EndChild();

            ImGui.Spacing();

            // 3. Footer Bar (Maintenance Mode alternative + Close)
            MsrImGuiWidgets.FramedCard(
                $"HostMigFooter_{host.ReferenceId}",
                MsrImGuiStyle.CardBg,
                MsrImGuiStyle.BorderSubtle,
                MsrImGuiStyle.Border,
                3f,
                padR =>
                {
                    float sp = ImGui.GetStyle().ItemSpacing.x;
                    string closeLbl = "Close##hmClose";
                    float closeW = MsrImGuiWidgets.MeasureButtonWidth(closeLbl);
                    bool showMaintBtn = !host.IsDraining && !host.IsInMaintenance;
                    string maintLbl = "Enter Maintenance Mode##hmMaintAlt";
                    float maintW = showMaintBtn ? MsrImGuiWidgets.MeasureButtonWidth(maintLbl) + sp : 0f;
                    float rightW = closeW + maintW + 4f;
                    float leftW = Mathf.Max(140f, ImGui.GetContentRegionAvail().x - rightW - padR - 12f);

                    MsrImGuiWidgets.TextEllipsis(
                        MsrImGuiStyle.TextSecondary,
                        "Host stays Online & Active. Pulling hardware? Use Maintenance Mode.",
                        leftW);

                    ImGui.SameLine();
                    MsrImGuiWidgets.AlignRight(rightW + padR, minGap: 8f);
                    if (showMaintBtn)
                    {
                        if (ctx.ControlButton(maintLbl, MsrImGuiStyle.ToneDark))
                        {
                            ctx.Motherboard.SendSetHostMaintenance(anchorRack, host.ReferenceId, enter: true);
                            ctx.RequestRefresh();
                            Close();
                        }
                        if (ImGui.IsItemHovered())
                            MsrImGuiWidgets.SetHoverHint("Drains ALL VMs and locks this host into Maintenance Mode (Amber LED) for safe Wrench / Screwdriver removal.", MsrHintTone.Info, "MAINT");
                        ImGui.SameLine();
                    }
                    if (MsrImGuiWidgets.Button(closeLbl, MsrImGuiStyle.ToneDark, minWidth: closeW))
                        Close();
                });

            ImGui.Spacing();
            ImGui.Separator();
            float hintW = Mathf.Max(180f, ImGui.GetContentRegionAvail().x - 24f);
            if (!MsrImGuiWidgets.DrawHoverHintLine(hintW))
            {
                MsrImGuiWidgets.TextEllipsis(
                    MsrImGuiStyle.TextMuted,
                    "Use Auto-Migrate to spread VMs across healthy peers, or pick a specific target host · Esc to close",
                    hintW);
            }
        }

        private void DrawPeerTargetsTable(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot siteSnap,
            MsrRack12U anchorRack,
            MsrUnitSnapshot sourceHost,
            int ovc)
        {
            ImGuiStylePtr st = ImGui.GetStyle();
            float stW = Mathf.Max(80f, MsrImGuiWidgets.MeasureBadgeWidth("DRAINING") + st.CellPadding.x * 2f);
            float clkW = Mathf.Max(114f, ImGui.CalcTextSize("3.80 GHz · +99ms").x + st.CellPadding.x * 2f + 4f);
            float fitW = Mathf.Max(78f, ImGui.CalcTextSize("99/99 fit").x + st.CellPadding.x * 2f + 6f);
            float actW = Mathf.Max(90f, MsrImGuiWidgets.MeasureButtonWidth("Move Here") + st.CellPadding.x * 2f + 6f);

            ImGuiTableFlags flags = ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg |
                                    ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.PadOuterX;
            if (!ImGui.BeginTable($"##HostMigPeers_{sourceHost.ReferenceId}", 6, flags)) return;

            ImGui.TableSetupColumn("Status", ImGuiTableColumnFlags.WidthFixed, stW);
            ImGui.TableSetupColumn("Peer Host", ImGuiTableColumnFlags.WidthStretch, 1.35f);
            ImGui.TableSetupColumn("Clock & Delay", ImGuiTableColumnFlags.WidthFixed, clkW);
            ImGui.TableSetupColumn("Free Headroom", ImGuiTableColumnFlags.WidthStretch, 1.50f);
            ImGui.TableSetupColumn("Fit", ImGuiTableColumnFlags.WidthFixed, fitW);
            ImGui.TableSetupColumn("Action", ImGuiTableColumnFlags.WidthFixed, actW);
            ImGui.TableHeadersRow();

            float rowH = Mathf.Ceil(MsrImGuiWidgets.FrameHeight + 8f);
            for (int i = 0; i < _peerBuf.Count; i++)
            {
                MsrGroupMemberSnapshot m = _peerBuf[i];
                MsrUnitSnapshot u = m.Unit;
                bool active = m.Rack != null && m.Rack.IsOnline && !m.Rack.IsHalted && !u.IsDraining && !u.IsInMaintenance;
                MsrHostVmStats phs = MsrConsoleFormatters.GetHostVmStats(u.ReferenceId);
                int freeCpu = Math.Max(0, u.Specs.CpuCores * ovc - phs.AllocVcpu);
                int freeRam = Math.Max(0, u.Specs.RamGb - phs.AllocRamGb);
                int freeGpu = Math.Max(0, u.Specs.GpuCores * ovc - phs.AllocVgpu);
                int freeVram = Math.Max(0, u.Specs.GpuVramGb - phs.AllocGpuVramGb);

                int movable = 0, fit = 0;
                if (active)
                {
                    MsrHypervisorEngine.SimulateMigrateHostVmsPreview(
                        siteSnap, sourceHost.ReferenceId, u.ReferenceId, _includePinned,
                        out movable, out fit, out _, out _);
                }

                ImGui.PushID((int)(u.ReferenceId & 0x7FFFFFFF));
                ImGui.TableNextRow(ImGuiTableRowFlags.None, rowH);

                ImGui.TableSetColumnIndex(0);
                if (u.IsDraining) MsrImGuiWidgets.Badge("DRAINING", MsrImGuiStyle.AccentCyan);
                else if (u.IsInMaintenance) MsrImGuiWidgets.Badge("MAINT", MsrImGuiStyle.StatusWarn);
                else if (m.Rack == null || !m.Rack.IsOnline || m.Rack.IsHalted) MsrImGuiWidgets.Badge("OFFLINE", MsrImGuiStyle.StatusErr);
                else MsrImGuiWidgets.Badge("ACTIVE", MsrImGuiStyle.StatusOk);

                ImGui.TableSetColumnIndex(1);
                string rkLbl = m.Rack != null ? m.Rack.DisplayName : "Rack";
                string affTag = u.AffinityRole != MsrHostAffinityRole.Any ? $" [{MsrHostAffinityHelper.FormatShort(u.AffinityRole)}]" : string.Empty;
                MsrImGuiWidgets.TextEllipsis(active ? MsrImGuiStyle.UnitCompute : MsrImGuiStyle.TextMuted,
                    $"{u.DisplayName} ({rkLbl}){affTag}");

                ImGui.TableSetColumnIndex(2);
                float pDelay = Math.Max(phs.HostCpuDelayMs, phs.HostGpuDelayMs);
                Vector4 dCol = pDelay > 25f ? MsrImGuiStyle.StatusErr : pDelay > 10f ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.TextSecondary;
                MsrImGuiWidgets.TextColored(dCol, $"{u.Specs.AvgCpuClockGhz:F2} GHz · +{pDelay:F0}ms");

                ImGui.TableSetColumnIndex(3);
                string gpuPart = u.Specs.GpuCores > 0 ? $" · GPU {freeGpu}v/{freeVram}G" : string.Empty;
                MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextSecondary,
                    $"{freeCpu}v · {MsrHardwareSpecs.FormatCapacityGb(freeRam)}{gpuPart} ({phs.VmCount} VM)");

                ImGui.TableSetColumnIndex(4);
                if (!active)
                {
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "Unavailable");
                }
                else if (fit > 0)
                {
                    MsrImGuiWidgets.TextColored(fit == movable ? MsrImGuiStyle.StatusOk : MsrImGuiStyle.StatusWarn,
                        $"{fit}/{movable} fit");
                }
                else
                {
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.StatusErr, $"0/{movable} fit");
                }

                ImGui.TableSetColumnIndex(5);
                bool canMoveHere = active && fit > 0;
                if (ctx.ControlButton("Move Here##hmPeerGo", canMoveHere ? MsrImGuiStyle.TonePrimary : MsrImGuiStyle.ToneDark, disabled: !canMoveHere))
                {
                    ctx.Motherboard.SendMigrateHostVms(anchorRack, sourceHost.ReferenceId, u.ReferenceId, _includePinned, _pinOnTarget);
                    _feedback.Show($"Live-migrated {fit} VM(s) from '{sourceHost.DisplayName}' -> '{u.DisplayName}'.", 4.5f, MsrImGuiStyle.StatusOk);
                    ctx.RequestRefresh();
                }

                ImGui.PopID();
            }

            ImGui.EndTable();
        }
    }
}
