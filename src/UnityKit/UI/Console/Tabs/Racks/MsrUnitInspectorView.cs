using System;
using System.Collections.Generic;
using ImGuiNET;
using ModularServerRack.Models;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Pane 3 of Racks &amp; Servers: Framed Rack context card, Server header card,
    /// KPI strip, visual Motherboard/SSD/Network bay schematics, and Hosted VMs / live telemetry at bottom.
    /// </summary>
    internal sealed class MsrUnitInspectorView
    {
        private MsrInlineConfirmState _confirmRackOff;
        private readonly MsrAction[] _rackActBuf = new MsrAction[5];
        private readonly MsrVmViewState _hostVmViewState = new MsrVmViewState { GroupedByContract = false };

        public void ClearConfirmations()
        {
            _confirmRackOff.Clear();
        }

        public void Reset()
        {
            _confirmRackOff.Clear();
            _hostVmViewState.Reset();
            _hostVmViewState.GroupedByContract = false;
        }

        public bool TryHandleEscape()
        {
            if (!_confirmRackOff.IsActive) return false;
            _confirmRackOff.Clear();
            return true;
        }

        public void Draw(
            MsrConsoleContext ctx,
            MsrRackSnapshot selRack,
            MsrUnitSnapshot selUnit,
            MsrInlineRenameState renameState)
        {
            _confirmRackOff.TickExpiry();
            DrawRackControlHeader(ctx, selRack, renameState);
            ImGui.Spacing();

            if (selUnit == null)
            {
                MsrImGuiWidgets.InfoBox(
                    "EmptyRackInspectorInfo",
                    "No server selected or rack is empty",
                    "Mount 1U/2U Compute Servers, 2U Storage Servers, or 1U Modular Network Chassis onto this rack's U-rails, then click any block in the 12U Elevation diagram to inspect every installed CPU, RAM DIMM, GPU, SSD, LAN/WAN, and Firewall module.",
                    MsrImGuiStyle.TextSecondary);
            }
            else
            {
                DrawUnitHardwareInspector(ctx, selRack, selUnit, renameState);
            }
        }

        private void DrawRackControlHeader(MsrConsoleContext ctx, MsrRackSnapshot rack, MsrInlineRenameState renameState)
        {
            (string stTxt, Vector4 stCol) = MsrConsoleFormatters.GetRackStatus(rack);
            ImGuiStylePtr st = ImGui.GetStyle();
            string rackKey = $"rack:{rack.ReferenceId}";
            int confirmId = (int)(rack.ReferenceId & 0x7FFFFFFF);

            MsrNetworkSnapshot snap = ctx.GetActiveHardwareSnapshot() ?? ctx.Snapshot;
            // Inspect whether powering this rack OFF would impact live VMs or a Dedicated Hardware Floor
            int rackHostedVms = 0;
            bool rackHasDedicatedFloor = false;
            float worstRackSla = 100f;
            bool rackHasSlaAlert = false;
            for (int u = 0; u < rack.Units.Count; u++)
            {
                MsrUnitSnapshot unit = rack.Units[u];
                if (unit.Kind == MsrUnitKind.BladeChassis4U && unit.Blades != null)
                {
                    for (int b = 0; b < unit.Blades.Length; b++)
                    {
                        MsrUnitSnapshot bs = unit.Blades[b];
                        if (bs == null) continue;
                        List<MsrVmInstance> hvms = MsrHypervisorEngine.GetHostedVms(bs.ReferenceId);
                        if (hvms != null) rackHostedVms += hvms.Count;
                        if (!string.IsNullOrEmpty(bs.GroupName) &&
                            MsrHypervisorEngine.FindDedicatedContractForGroup(snap, bs.GroupName) != null)
                        {
                            rackHasDedicatedFloor = true;
                        }
                    }
                    continue;
                }
                if (unit.IsCompute)
                {
                    List<MsrVmInstance> hvms = MsrHypervisorEngine.GetHostedVms(unit.ReferenceId);
                    if (hvms != null) rackHostedVms += hvms.Count;
                }
                if (!string.IsNullOrEmpty(unit.GroupName) &&
                    MsrHypervisorEngine.FindDedicatedContractForGroup(snap, unit.GroupName) != null)
                {
                    rackHasDedicatedFloor = true;
                }
            }
            if (rack.RackRef != null && rack.IsOnline)
            {
                worstRackSla = MsrHypervisorEngine.GetRackWorstSlaHealth(rack.ReferenceId);
                bool hasFault = MsrHypervisorEngine.HasRackSlaFault(rack.ReferenceId);
                rackHasSlaAlert = hasFault || worstRackSla < 99.5f;
            }

            bool requiresOffConfirm = rack.IsCompleted && rack.IsOn && (rackHostedVms > 0 || rackHasDedicatedFloor);
            bool confirmingOff = requiresOffConfirm && _confirmRackOff.IsPending(confirmId) && !ctx.ViewOnly;

            string pwrLabel = rack.IsOn ? "Turn Rack OFF" : "Turn Rack ON";
            string confOffLabel = rackHostedVms > 0 ? $"Confirm OFF ({rackHostedVms} VM)?" : "Confirm OFF (Floor)?";

            int rackPaintRail = MsrPaintColors.IsCustomPainted(rack.PaintColorIndex) ? rack.PaintColorIndex : -1;
            int nameableInRack = !ctx.ViewOnly ? MsrAutoNamingService.CountNameableInRack(rack) : 0;
            int unnamedInRack = nameableInRack > 0 ? MsrAutoNamingService.CountUnnamedInRack(rack) : 0;
            MsrImGuiWidgets.FramedCard("RackCtxCard", MsrImGuiStyle.ChildBg, MsrImGuiStyle.BorderSubtle, stCol, 3.5f, padR =>
            {
                float availW = Mathf.Max(120f, ImGui.GetContentRegionAvail().x - padR);

                if (rack.RackRef != null && renameState.IsEditing(rackKey))
                {
                    if (renameState.DrawBar(
                            "RenameRack",
                            "Rename Rack:",
                            MsrImGuiStyle.AccentOrange,
                            32,
                            availW,
                            ctx.ViewOnly,
                            "Leave blank and click Save to restore default name. Updates physical rack nameplate immediately.",
                            out string newName))
                    {
                        ctx.CommitThingRename(rack.RackRef, newName);
                    }
                    return;
                }

                int groupableCount = MsrConsoleFormatters.CountGroupableServers(rack);
                bool hasGroupable = groupableCount > 0;
                string rackGrpState = hasGroupable ? MsrConsoleFormatters.DescribeRackGroupState(rack) : string.Empty;
                bool canAssign = hasGroupable && !ctx.ViewOnly && snap.Groups.Count > 0;
                string rackPoolBadge = string.Empty;
                string rackAssBtnLbl = string.Empty;
                int rackUnassCount = 0;
                if (hasGroupable)
                    MsrGroupPicker.MeasureRackAssignControlsWidth(rack, rackGrpState, canAssign, out rackPoolBadge, out rackAssBtnLbl, out rackUnassCount);

                string assignShort = rackUnassCount > 0 ? $"Assign ({rackUnassCount})..." : "Assign...";
                bool isLocating = MsrLocateBeacon.IsTargetRack(rack.ReferenceId);
                string locateLbl = isLocating ? "Stop Locate" : "Locate";
                string pwrHint = !confirmingOff && requiresOffConfirm
                    ? (rackHostedVms > 0
                        ? $"Rack hosts {rackHostedVms} active VM(s) — turning power OFF requires 2-step confirmation."
                        : "Rack contributes to an active Dedicated Group Hardware Floor — turning power OFF requires 2-step confirmation.")
                    : null;

                string autoNameLbl = unnamedInRack > 0 ? $"Auto-Name ({unnamedInRack})..." : "Auto-Name...";
                string autoNameHint = unnamedInRack > 0
                    ? $"Commission hostnames for {unnamedInRack} unnamed unit(s) or overwrite all {nameableInRack} names in this rack (with optional prefix & GPU/BLG tagging)."
                    : $"Standardize or overwrite hostnames across all {nameableInRack} unit(s) in this rack (with optional prefix & GPU/BLG tagging).";
                MsrAction aAssign = MsrAction.Ghost("##rkAss", assignShort, rackUnassCount > 0 ? MsrTone.Ok : MsrTone.Info,
                    hint: "Assign servers in this rack to MSR-VE clusters.", hintTag: "POOLS", active: rackUnassCount > 0, hidden: !canAssign);
                MsrAction aAutoName = MsrAction.Ghost("##rkAutoNm", autoNameLbl, MsrTone.Neutral,
                    hint: autoNameHint, hintTag: "COMMISSION", hidden: nameableInRack <= 0);
                MsrAction aLocate = MsrAction.Ghost("##rkLoc", locateLbl, MsrTone.Brand,
                    hint: isLocating ? "Stop 3D UID Locator Beacon." : "Locate this 12U Rack in 3D with the UID Beacon.",
                    hintTag: "LOCATE", active: isLocating);
                MsrAction aRename = MsrAction.Ghost("##rkRen", "Rename", MsrTone.Neutral,
                    hint: "Rename this 12U Rack nameplate.", hintTag: "RENAME", disabled: ctx.ViewOnly);
                MsrAction aPower = MsrAction.PrimaryBtn("##rkPwr", pwrLabel, rack.IsOn ? MsrTone.Danger : MsrTone.Ok,
                    hint: pwrHint, hintTag: "POWER", disabled: ctx.ViewOnly, hidden: !rack.IsCompleted,
                    hintTone: requiresOffConfirm ? MsrHintTone.Warn : MsrHintTone.Info);

                MsrAction aConfOff = MsrAction.Danger("##rkConf", confOffLabel, primary: true, separatorBefore: false);
                MsrAction aKeep = MsrAction.Ghost("##rkKeep", "Keep", MsrTone.Neutral);

                _rackActBuf[0] = aAssign;
                _rackActBuf[1] = aAutoName;
                _rackActBuf[2] = aLocate;
                _rackActBuf[3] = aRename;
                _rackActBuf[4] = aPower;

                float barW = confirmingOff
                    ? MsrKit.MeasureActionBar(aConfOff, aKeep)
                    : MsrKit.MeasureActionBar(_rackActBuf, 5);
                float poolW = hasGroupable ? (MsrKit.MeasureTag(rackPoolBadge) + MsrImGuiStyle.Space2) : 0f;
                float reserve = Mathf.Min(barW, availW * 0.52f) + poolW + padR;

                MsrKit.EntityTitle(rack.DisplayName, stTxt, stCol, reserve);
                if (hasGroupable)
                {
                    int rackGrpColor = (rackGrpState != "UNASSIGNED" && rackGrpState != "MIXED GROUPS" && snap != null)
                        ? MsrHypervisorEngine.GetClusterColorIndex(snap.ScopeId, rackGrpState)
                        : -1;
                    Vector4 poolCol = rackGrpState == "UNASSIGNED" ? MsrImGuiStyle.StatusWarn
                                    : rackGrpState == "MIXED GROUPS" ? MsrImGuiStyle.AccentCyan
                                    : MsrPaintColors.IsValid(rackGrpColor) ? MsrPaintColors.GetReadableAccent(rackGrpColor)
                                    : MsrImGuiStyle.AccentOrange;
                    ImGui.SameLine(0f, MsrImGuiStyle.Space2);
                    MsrKit.CellAlignToFrame(MsrKit.PillHeight);
                    MsrKit.Tag(rackPoolBadge, poolCol);
                }

                if (confirmingOff)
                {
                    int ca = MsrKit.ActionBar("##rkConfBar", aConfOff, aKeep, rightAlign: true, allowOverflow: false);
                    if (ca == 0)
                    {
                        _confirmRackOff.Clear();
                        MsrNetworkSnapshot.ToggleRackPower(rack.RackRef, ctx.Motherboard);
                        ctx.RequestRefresh();
                    }
                    else if (ca == 1)
                    {
                        _confirmRackOff.Clear();
                    }
                }
                else
                {
                    int ra = MsrKit.ActionBar("##rkActBar", _rackActBuf, 5, rightAlign: true, allowOverflow: true,
                        overflowHint: "Assign, Auto-Name unnamed units, Locate, or Rename this rack.");
                    switch (ra)
                    {
                        case 0:
                            ctx.HardwareAssignPopup.OpenForRack(snap, rack);
                            break;
                        case 1:
                            ctx.AutoNamePopup.OpenForRack(snap, rack);
                            break;
                        case 2:
                            if (isLocating) MsrLocateBeacon.Stop();
                            else MsrLocateBeacon.StartLocateRack(rack.ReferenceId, rack.DisplayName);
                            break;
                        case 3:
                            renameState.Begin(rackKey, MsrConsoleContext.GetInitialRenameText(rack.RackRef));
                            break;
                        case 4:
                            if (requiresOffConfirm)
                            {
                                _confirmRackOff.Arm(confirmId, 6f);
                            }
                            else
                            {
                                MsrNetworkSnapshot.ToggleRackPower(rack.RackRef, ctx.Motherboard);
                                ctx.RequestRefresh();
                            }
                            break;
                    }
                }

                if (rackHasSlaAlert || rackHasDedicatedFloor)
                {
                    if (rackHasDedicatedFloor)
                    {
                        MsrImGuiWidgets.Badge("DEDICATED FLOOR", MsrImGuiStyle.GetTierVec(4));
                        if (rackHasSlaAlert) ImGui.SameLine();
                    }
                    if (rackHasSlaAlert)
                    {
                        Vector4 slaCol = worstRackSla < 50f ? MsrImGuiStyle.StatusErr
                                       : worstRackSla < MsrHypervisorEngine.SlaPayoutMinHealth ? MsrImGuiStyle.StatusWarn
                                       : MsrImGuiStyle.AccentCyan;
                        MsrImGuiWidgets.Badge($"HOSTED MIN SLA {worstRackSla:F0}%", slaCol);
                    }
                }

                string baseTelemetry = $"{rack.UsedU}/12 U  ·  {MsrHardwareSpecs.FormatPower(rack.Watts)} (Peak {MsrHardwareSpecs.FormatPower(rack.PeakWatts)})  ·  {(rack.IsOnline ? "Grid OK" : rack.HasPowerFault ? "No Grid Power" : "Standby")}";
                bool isEmergencyEnv = !rack.IsInSealedRoom || rack.IsLowPressureShutdown || rack.IsThermalShutdown;

                if (isEmergencyEnv)
                {
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, baseTelemetry);

                    string envErr;
                    if (!rack.IsInSealedRoom)
                        envErr = $"Chassis {rack.ChassisTempC:F1}°C  ·  OUTDOORS / UNSEALED ({rack.AmbientPressureKpa:F0} kPa) — Must be inside a sealed Room! (Servers Halted)";
                    else if (rack.IsLowPressureShutdown)
                        envErr = $"Chassis {rack.ChassisTempC:F1}°C  ·  LOW PRESSURE ({rack.AmbientPressureKpa:F1} kPa < {MsrRackThermalState.MinOperatingPressureKpa:F0} kPa min) — Pressurize >= {MsrRackThermalState.PressureRecoveryKpa:F0} kPa! (Servers Halted)";
                    else
                        envErr = $"Chassis {rack.ChassisTempC:F1}°C  ·  THERMAL SHUTDOWN (cool below 60°C) — {rack.AmbientTempC:F1}°C @ {rack.AmbientPressureKpa:F0} kPa";

                    ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + availW);
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.StatusErr, envErr);
                    ImGui.PopTextWrapPos();
                }
                else
                {
                    string throttleTag = rack.ThermalStatus == MsrThermalStatus.Throttling
                        ? $" · THROTTLED ({rack.PerformanceScale * 100f:F0}%)"
                        : string.Empty;
                    string envTelemetry = $"Chassis {rack.ChassisTempC:F1}°C ({rack.AmbientTempC:F1}°C @ {rack.AmbientPressureKpa:F0} kPa, {rack.ConvectionEfficiency * 100f:F0}% air){throttleTag}";
                    Vector4 envCol = (rack.AmbientPressureKpa < MsrRackThermalState.LowPressureWarnKpa && rack.ThermalStatus == MsrThermalStatus.Nominal)
                        ? MsrImGuiStyle.StatusWarn
                        : MsrConsoleFormatters.GetThermalColor(rack.ThermalStatus);

                    const string sepTxt = "  ·  ";
                    float sepW = ImGui.CalcTextSize(sepTxt).x;
                    float paintW = rackPaintRail >= 0
                        ? (ImGui.CalcTextSize(MsrPaintColors.GetDisplayName(rackPaintRail)).x + 18f)
                        : 0f;
                    float combinedW = ImGui.CalcTextSize(baseTelemetry).x + sepW + ImGui.CalcTextSize(envTelemetry).x;
                    if (combinedW <= availW)
                    {
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, baseTelemetry);
                        ImGui.SameLine(0f, 0f);
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, sepTxt);
                        ImGui.SameLine(0f, 0f);
                        MsrImGuiWidgets.TextColored(envCol, envTelemetry);
                        if (rackPaintRail >= 0 && combinedW + sepW + paintW <= availW)
                        {
                            ImGui.SameLine(0f, 0f);
                            MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, sepTxt);
                            ImGui.SameLine(0f, 0f);
                            MsrPaintColors.DrawInlinePaintBadge(rackPaintRail, "Rack Paint");
                        }
                        else if (rackPaintRail >= 0)
                        {
                            MsrPaintColors.DrawInlinePaintBadge(rackPaintRail, "Rack Paint");
                        }
                    }
                    else
                    {
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, baseTelemetry);
                        if (rackPaintRail >= 0 && ImGui.CalcTextSize(baseTelemetry).x + sepW + paintW <= availW)
                        {
                            ImGui.SameLine(0f, 0f);
                            MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, sepTxt);
                            ImGui.SameLine(0f, 0f);
                            MsrPaintColors.DrawInlinePaintBadge(rackPaintRail, "Rack Paint");
                        }
                        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + availW);
                        MsrImGuiWidgets.TextColored(envCol, envTelemetry);
                        ImGui.PopTextWrapPos();
                    }
                }
            }, topPaintColorIndex: rackPaintRail);
        }

        private void DrawUnitHardwareInspector(
            MsrConsoleContext ctx,
            MsrRackSnapshot parentRack,
            MsrUnitSnapshot unit,
            MsrInlineRenameState renameState)
        {
            MsrNetworkSnapshot snap = ctx.GetActiveHardwareSnapshot() ?? ctx.Snapshot;
            bool isBlade = unit.Kind == MsrUnitKind.BladeCompute;
            bool isEnclosure = unit.Kind == MsrUnitKind.BladeChassis4U;
            Vector4 accent = isBlade ? MsrImGuiStyle.GetBladeKindVec(unit.BladeKind) : MsrImGuiStyle.GetUnitVec(unit.Kind);
            string posStr = MsrConsoleFormatters.FormatUnitURange(unit);
            bool canRenameUnit = unit.TargetThing != null && unit.Kind != MsrUnitKind.Blanking1U;
            bool hasGroupControls = unit.IsCompute || unit.Kind == MsrUnitKind.Storage2U;
            bool hasGroup = hasGroupControls && !string.IsNullOrEmpty(unit.GroupName);
            string unitKey = $"unit:{unit.ReferenceId}";

            int unitPaintRail = MsrPaintColors.IsCustomPainted(unit.PaintColorIndex) ? unit.PaintColorIndex : -1;
            MsrImGuiWidgets.FramedCard("UnitHdrCard", MsrImGuiStyle.CardBg, MsrImGuiStyle.Border, accent, 4f, padR =>
            {
                float availW = Mathf.Max(120f, ImGui.GetContentRegionAvail().x - padR);

                if (canRenameUnit && renameState.IsEditing(unitKey))
                {
                    if (renameState.DrawBar(
                            "RenameUnit",
                            isBlade ? "Rename Blade:" : "Rename Server:",
                            accent,
                            32,
                            availW,
                            ctx.ViewOnly,
                            "Leave blank and click Save to restore default name. Updates physical nameplate immediately.",
                            out string newName))
                    {
                        ctx.CommitThingRename(unit.TargetThing, newName);
                    }
                    return;
                }

                ImGuiStylePtr st = ImGui.GetStyle();
                bool showBackToEnc = isBlade && unit.ParentEnclosure != null;
                const string backEncLbl = "<- 4U Enclosure##BackToBladeEnc";
                float backEncW = showBackToEnc ? (MsrImGuiWidgets.MeasureButtonWidth(backEncLbl) + st.ItemSpacing.x) : 0f;

                string posBadge = isBlade
                    ? $"{MsrConsoleFormatters.FormatBladeTypeCode(unit.BladeKind)} · {posStr}"
                    : $"{unit.SpanU}U · {posStr}";
                float posBadgeW = MsrImGuiWidgets.MeasureBadgeWidth(posBadge);

                bool showNetSecBtn = unit.IsNetworkUnit;
                const string secBtnLbl = "Network & SDN ->##NetUnitJumpSec";
                float secBtnW = showNetSecBtn ? MsrImGuiWidgets.MeasureButtonWidth(secBtnLbl) : 0f;

                float locBtnW = canRenameUnit ? MsrLocateButton.MeasureUnitButtonWidth(unit) : 0f;
                float renameBtnW = canRenameUnit ? MsrImGuiWidgets.MeasureButtonWidth("Rename") : 0f;

                float rightBtnsW = 0f;
                if (showNetSecBtn)
                {
                    rightBtnsW += secBtnW;
                    if (canRenameUnit) rightBtnsW += st.ItemSpacing.x;
                }
                if (canRenameUnit)
                    rightBtnsW += locBtnW + st.ItemSpacing.x + renameBtnW;

                float grpLabelW = ImGui.CalcTextSize("Group:").x;
                string comboPreview = hasGroup ? unit.GroupName : "Unassigned";
                float comboOrBadgeW = !hasGroupControls ? 0f
                                    : !ctx.ViewOnly ? MsrImGuiWidgets.MeasureComboWidth(comboPreview, minWidth: 145f, maxWidth: 340f)
                                    : MsrImGuiWidgets.MeasureText(hasGroup ? unit.GroupName : "Unassigned").x + 4f;
                float openGrpW = hasGroup ? (st.ItemSpacing.x + MsrImGuiWidgets.MeasureButtonWidth("Open Group")) : 0f;
                float groupControlsW = hasGroupControls ? (grpLabelW + st.ItemSpacing.x + comboOrBadgeW + openGrpW) : 0f;

                bool groupInline = hasGroupControls && (130f + backEncW + posBadgeW + groupControlsW + rightBtnsW + 36f <= availW);
                float rightReserve = rightBtnsW > 0f ? (rightBtnsW + 16f) : 0f;
                float inlineGroupReserve = groupInline ? (groupControlsW + 16f) : 0f;
                bool showInlinePaintChip = unitPaintRail >= 0 && (!hasGroupControls || groupInline);
                float paintChipReserve = showInlinePaintChip ? 18f : 0f;
                float nameBudget = Mathf.Max(80f, availW - backEncW - posBadgeW - paintChipReserve - inlineGroupReserve - rightReserve - 16f);

                if (showBackToEnc)
                {
                    if (MsrImGuiWidgets.Button(backEncLbl, MsrImGuiStyle.ToneDark))
                        ctx.SelectedUnitId = unit.ParentEnclosure.ReferenceId;
                    ImGui.SameLine();
                }

                MsrKit.CellAlignText();
                MsrImGuiWidgets.TextColored(accent, MsrImGuiWidgets.TruncateToWidth(unit.DisplayName, nameBudget));
                ImGui.SameLine(0f, 8f);
                MsrKit.CellAlignToFrame(MsrKit.PillHeight);
                MsrKit.Tag(posBadge, MsrImGuiStyle.TextSecondary);
                if (showInlinePaintChip)
                {
                    ImGui.SameLine(0f, 6f);
                    MsrPaintColors.DrawInlinePaintChipOnly(unitPaintRail, isBlade ? "Blade Paint" : "Unit Paint");
                }

                if (groupInline)
                {
                    ImGui.SameLine(0f, 14f);
                    MsrGroupPicker.DrawUnitGroupControls(ctx, unit, hasGroup, comboPreview, comboOrBadgeW, snap);
                }

                if (rightBtnsW > 0f)
                {
                    ImGui.SameLine();
                    MsrImGuiWidgets.AlignRight(rightBtnsW + padR, minGap: 8f);
                    bool drewRight = false;
                    if (showNetSecBtn)
                    {
                        if (MsrImGuiWidgets.Button(secBtnLbl, MsrImGuiStyle.TonePrimary))
                        {
                            MsrSiteNetworkSubTab netSub =
                                (unit.Kind == MsrUnitKind.FirewallAppliance1U || unit.FirewallCount > 0)
                                    ? MsrSiteNetworkSubTab.FirewallAndSecurity
                                    : (unit.Kind == MsrUnitKind.AccessSwitch1U || unit.Kind == MsrUnitKind.CoreSwitch2U || unit.Kind == MsrUnitKind.WanRouter1U)
                                        ? MsrSiteNetworkSubTab.CoreAndAccess
                                        : MsrSiteNetworkSubTab.VlansAndTraffic;
                            ctx.OpenSiteNetwork(snap != null ? snap.ScopeId : 0L, netSub);
                        }
                        drewRight = true;
                    }
                    if (canRenameUnit)
                    {
                        if (drewRight) ImGui.SameLine();
                        MsrLocateButton.DrawUnitButton("UnitLocateBtn", parentRack, unit);
                        ImGui.SameLine();
                        if (ctx.ControlButton("Rename##UnitRenameBtn", MsrImGuiStyle.ToneDark))
                            renameState.Begin(unitKey, MsrConsoleContext.GetInitialRenameText(unit.TargetThing));
                    }
                }

                if (hasGroupControls && !groupInline)
                {
                    MsrGroupPicker.DrawUnitGroupControls(ctx, unit, hasGroup, comboPreview, comboOrBadgeW, snap);
                    if (unitPaintRail >= 0)
                    {
                        ImGui.SameLine(0f, 12f);
                        MsrKit.CellAlignText();
                        MsrPaintColors.DrawInlinePaintBadge(unitPaintRail, isBlade ? "Blade Paint" : "Unit Paint");
                    }
                }
            }, topPaintColorIndex: unitPaintRail);

            ImGui.Spacing();

            if (isEnclosure)
            {
                DrawBladeEnclosureInspector(ctx, snap, parentRack, unit);
            }
            else if (unit.IsCompute)
            {
                DrawComputeServerInspector(ctx, snap, parentRack, unit);
            }
            else if (unit.Kind == MsrUnitKind.Storage2U)
            {
                DrawStorageServerInspector(ctx, snap, parentRack, unit);
            }
            else if (unit.IsNetworkUnit)
            {
                DrawNetworkChassisInspector(ctx, snap, parentRack, unit);
            }
            else
            {
                MsrImGuiWidgets.InfoBox(
                    "BlankingPlateInfo",
                    "1U Enterprise Blanking Plate",
                    "Passive enterprise airflow baffle sealing unused rack elevation.",
                    MsrImGuiStyle.UnitBlank);
            }
        }

        private void DrawBladeEnclosureInspector(MsrConsoleContext ctx, MsrNetworkSnapshot snap, MsrRackSnapshot parentRack, MsrUnitSnapshot enclosure)
        {
            string encGrpState = MsrConsoleFormatters.DescribeEnclosureGroupState(enclosure);
            float encLoad = MsrHypervisorEngine.GetUnitLoad(enclosure.ReferenceId);
            float encCurrWatts = enclosure.SeatedBladeCount > 0
                ? Mathf.Lerp(enclosure.Specs.IdleWatts, enclosure.Specs.PeakLoadWatts, Mathf.Clamp01(encLoad))
                : 0f;

            int encVms = 0;
            if (enclosure.Blades != null)
            {
                for (int b = 0; b < enclosure.Blades.Length; b++)
                {
                    if (enclosure.Blades[b] != null)
                        encVms += MsrConsoleFormatters.GetHostVmStats(enclosure.Blades[b].ReferenceId).VmCount;
                }
            }

            MsrImGuiWidgets.KpiStrip(
                new MsrKpiItem("BLADE BAYS", $"{enclosure.SeatedBladeCount} / 8 Seated",
                    $"{encVms} VM(s) · {enclosure.LanPortDemand} LAN Port(s) · 40 W Midplane", MsrImGuiStyle.UnitCompute),
                new MsrKpiItem("AGGREGATE CPU", $"{enclosure.Specs.CpuCores} pCPU",
                    MsrHardwareSpecs.FormatCpuFreqMhz(enclosure.Specs.CpuMhz), MsrImGuiStyle.UnitCompute),
                new MsrKpiItem("MEMORY / GPU", MsrHardwareSpecs.FormatCapacityGb(enclosure.Specs.RamGb),
                    enclosure.Specs.GpuCores > 0
                        ? MsrHardwareSpecs.FormatGpuCoresAndClock(enclosure.Specs.GpuCores, enclosure.Specs.GpuMhz, enclosure.Specs.GpuVramGb)
                        : "No GPU Blades",
                    enclosure.Specs.GpuCores > 0 ? MsrImGuiStyle.AccentOrange : MsrImGuiStyle.AccentCyan),
                new MsrKpiItem("ENCLOSURE POWER", MsrHardwareSpecs.FormatPower(encCurrWatts),
                    $"Peak {MsrHardwareSpecs.FormatPower(enclosure.Specs.PeakLoadWatts)} · Load {encLoad * 100f:F0}%",
                    encLoad > 0.85f ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.StatusOk));
            ImGui.Spacing();

            // Safe per-blade VE pool assignment launcher (never blindly overwrites a mixed enclosure)
            if (enclosure.SeatedBladeCount > 0)
            {
                int unBlades = 0;
                if (enclosure.Blades != null)
                {
                    for (int b = 0; b < enclosure.Blades.Length; b++)
                        if (enclosure.Blades[b] != null && string.IsNullOrEmpty(enclosure.Blades[b].GroupName))
                            unBlades++;
                }

                string encBadge = encGrpState == "UNASSIGNED" ? "ALL UNASSIGNED"
                                : encGrpState == "MIXED GROUPS" ? "MIXED POOLS"
                                : encGrpState;
                Vector4 encBadgeCol = encGrpState == "UNASSIGNED" ? MsrImGuiStyle.StatusWarn
                                    : encGrpState == "MIXED GROUPS" ? MsrImGuiStyle.AccentCyan
                                    : MsrImGuiStyle.AccentOrange;

                MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "Blade Pools:");
                ImGui.SameLine();
                MsrImGuiWidgets.Badge(encBadge, encBadgeCol);

                if (!ctx.ViewOnly && snap.Groups.Count > 0)
                {
                    ImGui.SameLine();
                    string assLbl = unBlades > 0
                        ? $"Assign Blades ({unBlades} Unassigned)...##EncAssBtn"
                        : "Assign Blades...##EncAssBtn";
                    if (MsrImGuiWidgets.Button(assLbl, unBlades > 0 ? MsrImGuiStyle.ToneOk : MsrImGuiStyle.ToneDark))
                        ctx.HardwareAssignPopup.OpenForEnclosure(snap, parentRack, enclosure);
                }
                ImGui.Spacing();
            }

            MsrServerBaySchematics.DrawBladeEnclosureBays(ctx, parentRack, enclosure);
        }

        private void DrawComputeServerInspector(MsrConsoleContext ctx, MsrNetworkSnapshot snap, MsrRackSnapshot parentRack, MsrUnitSnapshot unit)
        {
            MsrHostVmStats hs = MsrConsoleFormatters.GetHostVmStats(unit.ReferenceId);
            float hostRatio = unit.Specs.CpuCores > 0 ? (float)hs.AllocVcpu / unit.Specs.CpuCores : 0f;

            int maxCpu = Math.Max(1, unit.CpuSlotCount);
            int maxRam = Math.Max(1, unit.RamSlotCount);
            int maxGpu = Math.Max(0, unit.GpuSlotCount);

            string cpuSub = unit.Specs.CpuCores > 0
                ? (hs.AllocVcpu > 0
                    ? $"Live {MsrHardwareSpecs.FormatCpuFreqMhz(hs.LiveCpuMhz)} · {hs.AllocVcpu} vCPU ({hostRatio:F1}:1)"
                    : $"{unit.Specs.AvgCpuClockGhz:F1} GHz base · {unit.CpuCount}/{maxCpu} CPUs")
                : "No CPU installed";

            string ramVal = hs.AllocRamGb > 0
                ? $"{MsrHardwareSpecs.FormatCapacityGb(hs.AllocRamGb)} / {MsrHardwareSpecs.FormatCapacityGb(unit.Specs.RamGb)}"
                : MsrHardwareSpecs.FormatCapacityGb(unit.Specs.RamGb);
            string ramSub = unit.Specs.RamGb > 0 && hs.AllocRamGb > 0
                ? $"Live {hs.LiveRamGb:F0} GB ({(float)hs.AllocRamGb / unit.Specs.RamGb * 100f:F0}% res · {unit.RamCount}/{maxRam} DIMMs)"
                : $"{unit.RamCount} / {maxRam} DIMMs";

            var cpuKpi = new MsrKpiItem("COMPUTE CPU", $"{unit.Specs.CpuCores} pCPU · {MsrHardwareSpecs.FormatCpuFreqMhz(unit.Specs.CpuMhz)}",
                cpuSub, MsrImGuiStyle.UnitCompute);
            var ramKpi = new MsrKpiItem("ECC MEMORY", ramVal, ramSub, MsrImGuiStyle.AccentCyan);
            var loadKpi = new MsrKpiItem("LIVE LOAD & DELAY", $"{hs.UnitLoad * 100f:F0}% · {hs.HostCpuDelayMs:F0} ms",
                hs.HostGpuDelayMs > 0.1f
                    ? $"{hs.VmCount} VM(s) · CPU +{hs.HostCpuDelayMs:F0}ms · GPU +{hs.HostGpuDelayMs:F0}ms"
                    : $"{hs.VmCount} VM(s) · {MsrHardwareSpecs.FormatCpuFreqMhz(hs.LiveCpuMhz)} / {MsrHardwareSpecs.FormatCpuFreqMhz(unit.Specs.CpuMhz)}",
                hs.AnyDegradedVm || hs.HostCpuDelayMs > 25f || hs.HostGpuDelayMs > 25f
                    ? MsrImGuiStyle.StatusErr
                    : (hs.UnitLoad > 0.85f || hs.HostCpuDelayMs > 12f || hs.HostGpuDelayMs > 12f ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.StatusOk));

            if (maxGpu > 0)
            {
                int ovc = !string.IsNullOrEmpty(unit.GroupName)
                    ? MsrHypervisorEngine.GetGroupOvercommitRatio(snap != null ? snap.ScopeId : 0L, unit.GroupName)
                    : MsrHypervisorEngine.DefaultOvercommitRatio;
                int maxHostVgpu = unit.Specs.GpuCores * ovc;
                string gpuVal = hs.AllocVgpu > 0
                    ? $"{hs.AllocVgpu} / {maxHostVgpu} vGPU"
                    : (unit.Specs.GpuCores > 0
                        ? $"{unit.Specs.GpuCores} pGPU · {MsrHardwareSpecs.FormatCpuFreqMhz(unit.Specs.GpuMhz)}"
                        : "0 pGPU");
                string gpuSub = unit.Specs.GpuCores > 0 && hs.AllocVgpu > 0
                    ? $"Live {MsrHardwareSpecs.FormatCpuFreqMhz(hs.LiveGpuMhz)} · {hs.AllocGpuVramGb}/{unit.Specs.GpuVramGb}G VRAM"
                    : $"{unit.GpuCount}/{maxGpu} GPUs · {unit.Specs.GpuCores} pGPU · {unit.Specs.GpuVramGb}G VRAM";
                MsrImGuiWidgets.KpiStrip(cpuKpi, ramKpi, new MsrKpiItem("GPU ACCEL", gpuVal, gpuSub, MsrImGuiStyle.AccentOrange), loadKpi);
            }
            else
            {
                MsrImGuiWidgets.KpiStrip(cpuKpi, ramKpi, loadKpi);
            }
            ImGui.Spacing();
            DrawComputeMaintenanceCard(ctx, snap, parentRack, unit, hs.VmCount);
            ImGui.Spacing();

            MsrServerBaySchematics.DrawComputeMotherboard(unit);
            ImGui.Spacing();

            if (hs.VmCount > 0)
            {
                string delayStr = hs.HostGpuDelayMs > 0.1f
                    ? $"Delay: CPU +{hs.HostCpuDelayMs:F0}ms / GPU +{hs.HostGpuDelayMs:F0}ms"
                    : $"CPU Delay: +{hs.HostCpuDelayMs:F0}ms";
                MsrImGuiWidgets.SectionHeader(
                    "LIVE HOST ALLOCATION",
                    hs.AnyDegradedVm ? $"Load {hs.UnitLoad * 100f:F0}% · CONTENTION! · {delayStr}" : $"Load {hs.UnitLoad * 100f:F0}% · Strict 1:1 RAM/VRAM · {delayStr}",
                    hs.AnyDegradedVm ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.UnitCompute);
                MsrResourcePoolBars.DrawComputeHostAllocationBars(
                    "##UnitHostAllocBars", unit, hs.LiveCpuMhz, hs.AllocRamGb, hs.AllocVgpu, hs.AnyDegradedVm,
                    hs.LiveRamGb, hs.LiveGpuMhz);
                ImGui.Spacing();
            }

            if (hs.VmCount == 0)
            {
                MsrImGuiWidgets.SectionHeader("HOSTED VMs ON THIS SERVER (0)", "Idle", MsrImGuiStyle.TextMuted);
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "No VMs currently hosted on this server.");
            }
            else
            {
                int pinnedOnHost = 0;
                if (hs.HostedVms != null)
                {
                    for (int vi = 0; vi < hs.HostedVms.Count; vi++)
                    {
                        if (hs.HostedVms[vi].VmId > 0 && hs.HostedVms[vi].IsHostPinned)
                            pinnedOnHost++;
                    }
                }

                string secTitle = pinnedOnHost > 0
                    ? $"HOSTED VMs ON THIS SERVER ({hs.VmCount} · {pinnedOnHost} PINNED)"
                    : $"HOSTED VMs ON THIS SERVER ({hs.VmCount})";
                MsrImGuiWidgets.SectionHeader(
                    secTitle,
                    "Click 'PIN x' / 'Pin' or 'Move' per VM · Click Workload to jump",
                    MsrImGuiStyle.AccentCyan);
                ImGui.Spacing();

                MsrVmTableView.DrawHostServerVmView(
                    ctx,
                    "##UnitHostedVmsTbl",
                    hs.HostedVms,
                    _hostVmViewState,
                    drawToolbarExtra: pinnedOnHost > 0 && !ctx.ViewOnly ? (Action)(() =>
                    {
                        string unpinLbl = $"Unpin All ({pinnedOnHost})##UnitUnpinAll";
                        MsrImGuiWidgets.AlignRight(MsrImGuiWidgets.MeasureButtonWidth(unpinLbl) + 4f, minGap: 8f);
                        if (ctx.ControlButton(unpinLbl, MsrImGuiStyle.TonePrimary))
                        {
                            ctx.Motherboard.SendUnpinHostVms(parentRack?.RackRef, unit.ReferenceId);
                            ctx.RequestRefresh();
                        }
                        if (ImGui.IsItemHovered())
                            MsrImGuiWidgets.SetHoverHint($"Clears the PIN lock on all {pinnedOnHost} pinned VM(s) on this server (kept running here, auto-placement re-enabled).", MsrHintTone.Info, "UNPIN");
                    }) : null);
            }
        }

        private static void DrawComputeMaintenanceCard(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot snap,
            MsrRackSnapshot parentRack,
            MsrUnitSnapshot unit,
            int liveVmCount)
        {
            MsrHostMaintenanceState state = unit.MaintenanceState;
            Vector4 cardAccent = state == MsrHostMaintenanceState.InMaintenance ? MsrImGuiStyle.StatusWarn
                               : state == MsrHostMaintenanceState.Draining ? MsrImGuiStyle.AccentCyan
                               : MsrImGuiStyle.StatusOk;
            string badgeTxt = state == MsrHostMaintenanceState.InMaintenance ? "IN MAINTENANCE"
                            : state == MsrHostMaintenanceState.Draining ? "DRAINING"
                            : "ACTIVE HOST";

            MsrImGuiWidgets.FramedCard(
                $"HostMaintCard_{unit.ReferenceId}",
                MsrImGuiStyle.CardBg,
                MsrImGuiStyle.BorderSubtle,
                cardAccent,
                4f,
                padR =>
                {
                    float availW = Mathf.Max(140f, ImGui.GetContentRegionAvail().x - padR);
                    MsrRack12U anchorRack = parentRack?.RackRef;

                    if (state == MsrHostMaintenanceState.Active)
                    {
                        int custVms = Math.Max(unit.HostedLiveCustVms, MsrHypervisorEngine.GetHostedLiveCustVms(unit.ReferenceId));
                        bool showMigBtn = !ctx.ViewOnly && custVms > 0;
                        string migLbl = "Migrate VMs...##HostMigOff";
                        string btnLbl = "Enter Maintenance Mode##HostMaintEnter";
                        float sp = ImGui.GetStyle().ItemSpacing.x;
                        float migW = showMigBtn ? MsrImGuiWidgets.MeasureButtonWidth(migLbl) + sp : 0f;
                        float btnW = MsrImGuiWidgets.MeasureButtonWidth(btnLbl) + 4f;
                        float rightW = migW + btnW;

                        MsrImGuiWidgets.Badge(badgeTxt, cardAccent);
                        ImGui.SameLine();

                        MsrGroupSnapshot grp = MsrConsoleContext.FindGroup(snap, unit.GroupName);
                        string note = (grp != null && grp.OnlineActiveComputeHosts >= 2)
                            ? "2+ active peers in cluster — Migrate VMs live without Maintenance, or Drain for hardware pull."
                            : custVms > 0
                                ? "Single Compute host — Draining will gracefully park VMs onto SAN with ZERO crash penalty."
                                : liveVmCount > 0
                                    ? "Only preemptible R&D workers hosted — safe for instant Maintenance Mode."
                                    : "Idle Compute host — safe for physical Wrench / Screwdriver maintenance.";
                        MsrImGuiWidgets.TextEllipsis(
                            MsrImGuiStyle.TextSecondary,
                            note,
                            Mathf.Max(90f, availW - MsrImGuiWidgets.MeasureBadgeWidth(badgeTxt) - rightW - 22f));

                        ImGui.SameLine();
                        MsrImGuiWidgets.AlignRight(rightW + padR, minGap: 8f);
                        if (showMigBtn)
                        {
                            if (MsrImGuiWidgets.Button(migLbl, MsrImGuiStyle.TonePrimary))
                                ctx.HostMigratePopup.Open(snap, parentRack, unit);
                            if (ImGui.IsItemHovered())
                                MsrImGuiWidgets.SetHoverHint("Live-migrate Customer VMs off this host onto peer hosts while keeping this host Online & Active.", MsrHintTone.Info, "MIGRATE");
                            ImGui.SameLine();
                        }
                        if (ctx.ControlButton(btnLbl, MsrImGuiStyle.ToneOrange))
                        {
                            ctx.Motherboard.SendSetHostMaintenance(anchorRack, unit.ReferenceId, enter: true);
                            ctx.RequestRefresh();
                        }
                    }
                    else if (state == MsrHostMaintenanceState.Draining)
                    {
                        string btnLbl = "Cancel Drain##HostMaintCancel";
                        float btnW = MsrImGuiWidgets.MeasureButtonWidth(btnLbl) + 4f;
                        MsrImGuiWidgets.Badge(badgeTxt, cardAccent);
                        ImGui.SameLine();
                        MsrGroupSnapshot grp = MsrConsoleContext.FindGroup(snap, unit.GroupName);
                        string drainDesc = (grp != null && grp.OnlineActiveComputeHosts >= 1)
                            ? $"Evacuating {unit.HostedLiveCustVms} VM(s) to peer hosts... {unit.MaintenanceDrainProgress01 * 100f:F0}%"
                            : $"Gracefully parking {unit.HostedLiveCustVms} VM(s) to SAN... {unit.MaintenanceDrainProgress01 * 100f:F0}%";
                        MsrImGuiWidgets.TextEllipsis(
                            MsrImGuiStyle.AccentCyan,
                            drainDesc,
                            Mathf.Max(90f, availW - MsrImGuiWidgets.MeasureBadgeWidth(badgeTxt) - btnW - 22f));

                        ImGui.SameLine();
                        MsrImGuiWidgets.AlignRight(btnW + padR, minGap: 8f);
                        if (ctx.ControlButton(btnLbl, MsrImGuiStyle.ToneDark))
                        {
                            ctx.Motherboard.SendSetHostMaintenance(anchorRack, unit.ReferenceId, enter: false);
                            ctx.RequestRefresh();
                        }

                        ImGui.Spacing();
                        MsrImGuiWidgets.UsageBar(unit.MaintenanceDrainProgress01, drainDesc, MsrImGuiStyle.AccentCyan);
                    }
                    else
                    {
                        string btnLbl = "Exit Maintenance Mode##HostMaintExit";
                        float btnW = MsrImGuiWidgets.MeasureButtonWidth(btnLbl) + 4f;
                        MsrImGuiWidgets.Badge(badgeTxt, cardAccent);
                        ImGui.SameLine();
                        MsrImGuiWidgets.TextEllipsis(
                            MsrImGuiStyle.StatusOk,
                            "SAFE FOR WRENCH / SCREWDRIVER REMOVAL — Zero Crash Penalty",
                            Mathf.Max(90f, availW - MsrImGuiWidgets.MeasureBadgeWidth(badgeTxt) - btnW - 22f));

                        ImGui.SameLine();
                        MsrImGuiWidgets.AlignRight(btnW + padR, minGap: 8f);
                        if (ctx.ControlButton(btnLbl, MsrImGuiStyle.ToneOk))
                        {
                            ctx.Motherboard.SendSetHostMaintenance(anchorRack, unit.ReferenceId, enter: false);
                            ctx.RequestRefresh();
                        }
                    }
                });
        }

        private static void DrawStorageServerInspector(MsrConsoleContext ctx, MsrNetworkSnapshot snap, MsrRackSnapshot parentRack, MsrUnitSnapshot unit)
        {
            bool unitActive = parentRack != null && parentRack.IsOnline && !parentRack.IsHalted;
            float uLoad = unitActive ? MsrHypervisorEngine.GetUnitLoad(unit.ReferenceId) : 0f;
            float liveWatts = unitActive
                ? Mathf.Lerp(unit.Specs.IdleWatts, unit.Specs.PeakLoadWatts, Mathf.Clamp01(uLoad))
                : (parentRack != null && parentRack.IsOnline ? unit.Specs.IdleWatts : 0f);

            MsrGroupSnapshot grp = !string.IsNullOrEmpty(unit.GroupName) ? MsrConsoleContext.FindGroup(snap, unit.GroupName) : null;
            MsrGroupAllocation alloc = grp != null ? MsrHypervisorEngine.ComputeGroupAllocation(snap, grp.GroupName) : default;

            float customerTransferGBps = 0f;
            float rdTransferGBps = 0f;
            int grpContracts = 0;
            if (grp != null)
            {
                List<MsrActiveContract> netContracts = MsrHypervisorEngine.GetContractsForSnapshot(snap);
                for (int i = 0; i < netContracts.Count; i++)
                {
                    MsrActiveContract c = netContracts[i];
                    bool sameGrp = string.Equals(c.GroupName, grp.GroupName, StringComparison.OrdinalIgnoreCase);
                    bool migDest = c.Phase == MsrContractPhase.Migrating &&
                                   string.Equals(c.MigratingToGroup, grp.GroupName, StringComparison.OrdinalIgnoreCase);
                    if (sameGrp) grpContracts++;
                    if (sameGrp && (c.Phase == MsrContractPhase.Downloading || c.Phase == MsrContractPhase.Uploading ||
                        (c.Phase == MsrContractPhase.Terminating && !c.IsInOffboardNotice)))
                        customerTransferGBps += Math.Max(0f, c.LastTransferRateGBps);
                    if ((sameGrp || migDest) && c.Phase == MsrContractPhase.Migrating)
                        customerTransferGBps += Math.Max(0f, c.LastMigrationRateGBps);
                }

                List<MsrHypervisorEngine.MsrRdVmEntry> rdVms = MsrHypervisorEngine.GetRdVmsForSnapshot(snap);
                for (int i = 0; i < rdVms.Count; i++)
                {
                    MsrHypervisorEngine.MsrRdVmEntry ent = rdVms[i];
                    if (ent.IsTransferWorker &&
                        ent.Vm.IsHoldingPoolResources &&
                        string.Equals(ent.GroupName, grp.GroupName, StringComparison.OrdinalIgnoreCase))
                    {
                        rdTransferGBps += ent.Vm.LiveStorageIoGbps;
                    }
                }
            }

            float totalTransferGBps = customerTransferGBps + rdTransferGBps;
            float grpLiveIo = alloc.LiveStorageIoGbps + customerTransferGBps;
            string ssdStatus = MsrConsoleFormatters.FormatStorageSsdStatus(unit);
            string capSub = (unit.FailedDriveCount > 0 || unit.WarnDriveCount > 0)
                ? ssdStatus
                : (grp != null && grp.OnlineStorageTb > 0.01f
                    ? $"{ssdStatus} · {(unit.Specs.StorageTb / grp.OnlineStorageTb * 100f):F0}% of '{grp.GroupName}'"
                    : ssdStatus);
            Vector4 capAccent = unit.FailedDriveCount > 0
                ? MsrImGuiStyle.StatusErr
                : (unit.WarnDriveCount > 0 ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.UnitStorage);
            float uUsable = unit.ArrayUsableTb > 0.01f || unit.ArrayHealth == MsrArrayHealth.Offline ? unit.ArrayUsableTb : unit.Specs.StorageTb;
            float uEffIo = unit.ArrayEffectiveIoGbps > 0.01f || unit.ArrayHealth == MsrArrayHealth.Offline ? unit.ArrayEffectiveIoGbps : unit.Specs.StorageThroughputGbps;
            Vector4 uArrAccent = unit.ArrayHealth == MsrArrayHealth.Offline || unit.FailedDriveCount > 0
                ? MsrImGuiStyle.StatusErr
                : unit.ArrayHealth == MsrArrayHealth.Rebuilding
                    ? MsrImGuiStyle.AccentCyan
                    : (unit.ArrayHealth == MsrArrayHealth.Degraded || unit.WarnDriveCount > 0)
                        ? MsrImGuiStyle.StatusWarn
                        : MsrImGuiStyle.UnitStorage;
            string ioSub = grp != null
                ? $"Pool {grpLiveIo:F1}/{grp.OnlineStorageThroughputGbps:F1} GB/s"
                : "Sustained NVMe SAN";
            int memCnt = unit.ArrayMemberCount > 0 ? unit.ArrayMemberCount : Math.Max(0, unit.SsdCount - unit.FailedDriveCount);
            string geomCompact = unit.SsdCount == 0 ? "EMPTY"
                               : unit.ArrayMode == MsrRaidMode.Raid5 ? $"RZ1 {Math.Max(0, memCnt - 1)}D+1P"
                               : unit.ArrayMode == MsrRaidMode.Raid6 ? $"RZ2 {Math.Max(0, memCnt - 2)}D+2P"
                               : unit.ArrayMode == MsrRaidMode.Raid10 ? $"MIR {memCnt / 2}x2M"
                               : $"STR {memCnt}D";
            string healthCompact = unit.ArrayHealth == MsrArrayHealth.Rebuilding
                ? (unit.ArrayRebuildingBayIndex == MsrStorageArrayState.VdevFormatInitIndex
                    ? $"INIT {unit.ArrayRebuildProgress01 * 100f:F0}%"
                    : $"RSLV {unit.ArrayRebuildProgress01 * 100f:F0}%")
                : unit.ArrayHealth == MsrArrayHealth.Degraded
                    ? "DEGR"
                    : MsrStorageArrayMath.FormatArrayHealthShort(unit.ArrayHealth);

            Vector4 poolAccent;
            if (grp != null)
            {
                bool thickOversubscribed = alloc.SanThinRatio <= 1.01f &&
                                           grp.OnlineStorageTb > 0.01f &&
                                           alloc.CommittedStorageTb > grp.OnlineStorageTb + 0.05f;
                poolAccent = unit.ArrayIsSanFull || alloc.IsSanFull
                    ? MsrImGuiStyle.StatusErr
                    : (unit.ArrayIsSanHigh || alloc.IsSanHigh || thickOversubscribed || grp.HasUnprotectedJbodOnly)
                        ? MsrImGuiStyle.StatusWarn
                        : MsrImGuiStyle.StatusOk;
            }
            else
            {
                poolAccent = MsrImGuiStyle.StatusWarn;
            }

            string shortPoolLabel = grp != null
                ? (MsrStorageArrayMath.IsDefaultPoolName(unit.ArrayPoolName) ? MsrStorageArrayMath.DefaultPoolLabel : unit.ArrayPoolName)
                : null;
            string lunSub = shortPoolLabel != null
                ? $"{shortPoolLabel} · {unit.ArrayLiveUsedTb:F1}/{unit.ArrayAllocatedTb:F1}T"
                : $"{unit.ArrayLiveUsedTb:F1}/{unit.ArrayAllocatedTb:F1} TB quota";
            string pwrSub = $"{unit.Specs.IdleWatts:F0}–{unit.Specs.PeakLoadWatts:F0} W range";

            MsrImGuiWidgets.KpiStrip(
                new MsrKpiItem("VDEV & USABLE", MsrHardwareSpecs.FormatStorageTb(uUsable), $"{geomCompact} · {healthCompact}", uArrAccent),
                new MsrKpiItem("VDEV I/O", $"{unit.ArrayLiveIoGbps:F1} / {uEffIo:F1} GB/s", ioSub, MsrImGuiStyle.AccentCyan),
                new MsrKpiItem("ZPOOL & ZVOLs", $"{unit.ArrayHostedVolumeCount} zvol", lunSub, poolAccent),
                new MsrKpiItem("POWER DRAW",
                    unitActive ? $"{MsrHardwareSpecs.FormatPower(liveWatts)} live" : $"{MsrHardwareSpecs.FormatPower(unit.Specs.IdleWatts)} idle",
                    pwrSub,
                    unitActive ? MsrImGuiStyle.StatusOk : MsrImGuiStyle.TextMuted));

            if (grp != null)
            {
                ImGui.Spacing();
                DrawStorageMaintenanceCard(ctx, snap, parentRack, unit, grp);
            }
            else if (!ctx.ViewOnly)
            {
                ImGui.Spacing();
                DrawStorageMaintenanceCard(ctx, snap, parentRack, unit, null);
            }

            ImGui.Spacing();
            MsrServerBaySchematics.DrawStorageDriveBays(unit, unitActive, uLoad);

            if (grp != null)
            {
                ImGui.Spacing();
                string sanHint = totalTransferGBps > 0.01f
                    ? $"{grp.GroupName} · Active Xfer {totalTransferGBps:F2} GB/s"
                    : (grpContracts == 0 && alloc.RdVmCount > 0)
                        ? $"{grp.GroupName} · {alloc.RdVmCount} R&D worker(s)"
                        : $"{grp.GroupName} · {grpContracts} contract(s)";
                MsrImGuiWidgets.SectionHeader("LIVE GROUP SAN TELEMETRY", sanHint, MsrImGuiStyle.UnitStorage);
                MsrResourcePoolBars.DrawGroupSanTelemetryBars("##UnitSanLiveTbl", grp, alloc, customerTransferGBps, totalTransferGBps);
            }
        }

        private static void DrawStorageMaintenanceCard(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot snap,
            MsrRackSnapshot parentRack,
            MsrUnitSnapshot unit,
            MsrGroupSnapshot grp)
        {
            MsrHostMaintenanceState state = unit.MaintenanceState;
            bool isStandby = state == MsrHostMaintenanceState.Active &&
                             parentRack != null && parentRack.IsOnline && !parentRack.IsHalted &&
                             unit.ArrayIsNvmeStandby;
            Vector4 cardAccent = state == MsrHostMaintenanceState.InMaintenance ? MsrImGuiStyle.StatusWarn
                               : state == MsrHostMaintenanceState.Draining ? MsrImGuiStyle.AccentCyan
                               : isStandby ? MsrImGuiStyle.AccentCyan
                               : MsrImGuiStyle.UnitStorage;
            string badgeTxt = state == MsrHostMaintenanceState.InMaintenance ? "IN MAINTENANCE"
                            : state == MsrHostMaintenanceState.Draining ? "DRAINING ZVOLs"
                            : isStandby ? "NVMe STANDBY"
                            : "ACTIVE VDEV";

            MsrImGuiWidgets.FramedCard(
                $"StorMaintCard_{unit.ReferenceId}",
                MsrImGuiStyle.CardBg,
                MsrImGuiStyle.BorderSubtle,
                cardAccent,
                4f,
                padR =>
                {
                    float availW = Mathf.Max(140f, ImGui.GetContentRegionAvail().x - padR);
                    MsrRack12U anchorRack = parentRack?.RackRef;
                    float sp = ImGui.GetStyle().ItemSpacing.x;
                    bool showManageBtn = grp != null;
                    string manageLbl = "zpool & VDEVs ->##InspOpenVeStor";
                    float manageW = showManageBtn ? MsrImGuiWidgets.MeasureButtonWidth(manageLbl) + sp : 0f;

                    if (state == MsrHostMaintenanceState.Active)
                    {
                        string btnLbl = "Enter Maintenance##StorMaintEnter";
                        float btnW = !ctx.ViewOnly ? MsrImGuiWidgets.MeasureButtonWidth(btnLbl) + 4f : 0f;
                        float rightW = manageW + btnW;

                        MsrImGuiWidgets.Badge(badgeTxt, cardAccent);
                        float leftBadgesW = MsrImGuiWidgets.MeasureBadgeWidth(badgeTxt);
                        if (unit.ArrayRebuildingBayIndex >= 0 || unit.ArrayHealth == MsrArrayHealth.Rebuilding)
                        {
                            string rebBadge = unit.ArrayRebuildingBayIndex == MsrStorageArrayState.VdevFormatInitIndex
                                ? $"INIT {unit.ArrayRebuildProgress01 * 100f:F0}%"
                                : $"RESLV {unit.ArrayRebuildProgress01 * 100f:F0}%";
                            ImGui.SameLine(0f, 6f);
                            MsrImGuiWidgets.Badge(rebBadge, MsrImGuiStyle.AccentCyan);
                            leftBadgesW += 6f + MsrImGuiWidgets.MeasureBadgeWidth(rebBadge);
                        }
                        ImGui.SameLine();

                        bool hasLuns = unit.ArrayHostedVolumeCount > 0 || unit.ArrayAllocatedTb > 0.01f;
                        string note = (grp != null && grp.OnlineActiveStorageCount >= 2 && hasLuns)
                                ? "Sibling VDEVs online — Maintenance live-evacuates ZVOL stripes across the zpool."
                                : hasLuns
                                    ? "Sole VDEV — Maintenance quiesces ZVOLs for safe SSD swap."
                                    : "0 ZVOL blocks — safe for instant Maintenance or SSD swap.";
                        MsrImGuiWidgets.TextEllipsis(
                            MsrImGuiStyle.TextSecondary,
                            note,
                            Mathf.Max(50f, availW - leftBadgesW - rightW - 26f));

                        if (rightW > 0f)
                        {
                            ImGui.SameLine();
                            MsrImGuiWidgets.AlignRight(rightW + padR, minGap: 8f);
                            if (showManageBtn)
                            {
                                if (MsrImGuiWidgets.Button(manageLbl, MsrImGuiStyle.TonePrimary))
                                {
                                    ctx.OpenCluster(unit.GroupName, MsrVeNodeKind.ClusterStorage, snap.ScopeId);
                                    MsrDatacenterConsole.SetPreviewSelectedStorageServer(unit.ReferenceId, unit.GroupName);
                                }
                                if (!ctx.ViewOnly) ImGui.SameLine();
                            }
                            if (!ctx.ViewOnly && ctx.ControlButton(btnLbl, MsrImGuiStyle.ToneOrange))
                            {
                                if (ctx.Motherboard != null)
                                    ctx.Motherboard.SendSetHostMaintenance(anchorRack, unit.ReferenceId, enter: true);
                                else if (MsrUiRuntime.IsPreviewMode)
                                    MsrHypervisorEngine.SetHostMaintenance(unit.ReferenceId, enter: true, unit.GroupName, out _);
                                ctx.RequestRefresh();
                            }
                        }
                    }
                    else if (state == MsrHostMaintenanceState.Draining)
                    {
                        string btnLbl = "Cancel Drain##StorMaintCancel";
                        float btnW = !ctx.ViewOnly ? MsrImGuiWidgets.MeasureButtonWidth(btnLbl) + 4f : 0f;
                        float rightW = manageW + btnW;

                        MsrImGuiWidgets.Badge(badgeTxt, cardAccent);
                        ImGui.SameLine();
                        string drainDesc = $"Evacuating ZVOL stripes to sibling VDEVs... {unit.MaintenanceDrainProgress01 * 100f:F0}%";
                        MsrImGuiWidgets.TextEllipsis(
                            MsrImGuiStyle.AccentCyan,
                            drainDesc,
                            Mathf.Max(80f, availW - MsrImGuiWidgets.MeasureBadgeWidth(badgeTxt) - rightW - 22f));

                        if (rightW > 0f)
                        {
                            ImGui.SameLine();
                            MsrImGuiWidgets.AlignRight(rightW + padR, minGap: 8f);
                            if (showManageBtn)
                            {
                                if (MsrImGuiWidgets.Button(manageLbl, MsrImGuiStyle.TonePrimary))
                                {
                                    ctx.OpenCluster(unit.GroupName, MsrVeNodeKind.ClusterStorage, snap.ScopeId);
                                    MsrDatacenterConsole.SetPreviewSelectedStorageServer(unit.ReferenceId, unit.GroupName);
                                }
                                if (!ctx.ViewOnly) ImGui.SameLine();
                            }
                            if (!ctx.ViewOnly && ctx.ControlButton(btnLbl, MsrImGuiStyle.ToneDark))
                            {
                                if (ctx.Motherboard != null)
                                    ctx.Motherboard.SendSetHostMaintenance(anchorRack, unit.ReferenceId, enter: false);
                                else if (MsrUiRuntime.IsPreviewMode)
                                    MsrHypervisorEngine.SetHostMaintenance(unit.ReferenceId, enter: false, unit.GroupName, out _);
                                ctx.RequestRefresh();
                            }
                        }

                        ImGui.Spacing();
                        MsrImGuiWidgets.UsageBar(unit.MaintenanceDrainProgress01, drainDesc, MsrImGuiStyle.AccentCyan);
                    }
                    else
                    {
                        string btnLbl = "Exit Maintenance##StorMaintExit";
                        float btnW = !ctx.ViewOnly ? MsrImGuiWidgets.MeasureButtonWidth(btnLbl) + 4f : 0f;
                        float rightW = manageW + btnW;
                        bool hasQuiesced = unit.ArrayHostedVolumeCount > 0 || unit.ArrayAllocatedTb > 0.01f;

                        MsrImGuiWidgets.Badge(badgeTxt, cardAccent);
                        ImGui.SameLine();
                        MsrImGuiWidgets.TextEllipsis(
                            hasQuiesced ? MsrImGuiStyle.AccentCyan : MsrImGuiStyle.StatusOk,
                            hasQuiesced
                                ? "VOLUMES QUIESCED — Safe to hot-swap SSDs (re-insert healthy drives before resuming)"
                                : "SAFE FOR SSD HOT-SWAP, ZFS RECONFIGURE & WRENCH REMOVAL — 0 Hosted Volumes",
                            Mathf.Max(80f, availW - MsrImGuiWidgets.MeasureBadgeWidth(badgeTxt) - rightW - 22f));

                        if (rightW > 0f)
                        {
                            ImGui.SameLine();
                            MsrImGuiWidgets.AlignRight(rightW + padR, minGap: 8f);
                            if (showManageBtn)
                            {
                                if (MsrImGuiWidgets.Button(manageLbl, MsrImGuiStyle.TonePrimary))
                                {
                                    ctx.OpenCluster(unit.GroupName, MsrVeNodeKind.ClusterStorage, snap.ScopeId);
                                    MsrDatacenterConsole.SetPreviewSelectedStorageServer(unit.ReferenceId, unit.GroupName);
                                }
                                if (!ctx.ViewOnly) ImGui.SameLine();
                            }
                            if (!ctx.ViewOnly && ctx.ControlButton(btnLbl, MsrImGuiStyle.ToneOk))
                            {
                                if (ctx.Motherboard != null)
                                    ctx.Motherboard.SendSetHostMaintenance(anchorRack, unit.ReferenceId, enter: false);
                                else if (MsrUiRuntime.IsPreviewMode)
                                    MsrHypervisorEngine.SetHostMaintenance(unit.ReferenceId, enter: false, unit.GroupName, out _);
                                ctx.RequestRefresh();
                            }
                        }
                    }

                    if (unit.ArrayHealth == MsrArrayHealth.Offline)
                    {
                        ImGui.Spacing();
                        bool canReinit = !ctx.ViewOnly && unit.FailedDriveCount == 0 && unit.HealthySsdCount > 0;
                        string faultDesc = unit.FailedDriveCount > 0
                            ? $"VDEV FAULTED: Pull {unit.FailedDriveCount} failed (0% SMART) SSD(s) and install healthy replacements."
                            : unit.HealthySsdCount == 0
                                ? "VDEV FAULTED: Insert healthy Enterprise SSDs into front bays to initialize a fresh VDEV."
                                : $"VDEV FAULTED: Format the {unit.HealthySsdCount} seated healthy SSD(s) as a fresh VDEV (affected ZVOLs require WAN Resync).";
                        MsrKit.Callout("##InspFaultCallout", MsrTone.Danger, "VDEV FAULTED", faultDesc);
                        if (canReinit)
                        {
                            ImGui.Spacing();
                            if (ctx.ControlButton($"Reinitialize VDEV ({unit.HealthySsdCount} SSDs)##InspReinitVdev", MsrImGuiStyle.ToneOrange))
                            {
                                if (!ctx.GuardPreviewMutation($"Reinitialize VDEV on {unit.DisplayName}"))
                                {
                                    string cleanPool = MsrStorageArrayMath.SanitizePoolName(unit.ArrayPoolName);
                                    MsrRaidMode topo = grp != null
                                        ? MsrHypervisorEngine.GetStoragePoolVdevMode(snap.ScopeId, grp.GroupName, cleanPool)
                                        : unit.ArrayMode;
                                    if (ctx.Motherboard != null && !MsrUiRuntime.IsPreviewMode)
                                    {
                                        ctx.Motherboard.SendStoragePoolAction(
                                            anchorRack,
                                            MsrStoragePoolOp.ReinitializeVdev,
                                            unit.GroupName ?? string.Empty,
                                            cleanPool,
                                            MsrPlacementPolicy.Balanced,
                                            new System.Collections.Generic.List<long> { unit.ReferenceId },
                                            0,
                                            topo);
                                    }
                                    else if (unit.UnitRef is MsrStorageServer srvReinit)
                                    {
                                        MsrStorageCommandService.TryReinitializeFaultedVdev(srvReinit, out _);
                                    }
                                    ctx.RequestRefresh();
                                }
                            }
                        }
                    }
                });
        }

        private static void DrawNetworkChassisInspector(MsrConsoleContext ctx, MsrNetworkSnapshot snap, MsrRackSnapshot parentRack, MsrUnitSnapshot unit)
        {
            bool unitActive = parentRack != null && parentRack.IsOnline && !parentRack.IsHalted;
            float uLoad = unitActive ? MsrHypervisorEngine.GetUnitLoad(unit.ReferenceId) : 0f;
            float liveWatts = unitActive
                ? Mathf.Lerp(unit.Specs.IdleWatts, unit.Specs.PeakLoadWatts, Mathf.Clamp01(uLoad))
                : (parentRack != null && parentRack.IsOnline ? unit.Specs.IdleWatts : 0f);

            List<MsrActiveContract> netContracts = MsrHypervisorEngine.GetContractsForSnapshot(snap);
            List<MsrHypervisorEngine.MsrRdVmEntry> netRdVms = MsrHypervisorEngine.GetRdVmsForSnapshot(snap);
            float usedWanGbps = 0f;
            float totalLiveWanGbps = 0f;
            float totalLiveLanGbps = 0f;
            float activeWanXferGBps = 0f;
            float activeLanMigGBps = 0f;
            for (int i = 0; i < netContracts.Count; i++)
            {
                MsrActiveContract c = netContracts[i];
                usedWanGbps += c.TotalWanGbps;
                totalLiveWanGbps += c.TotalLiveWanGbps;
                totalLiveLanGbps += c.TotalLiveLanGbps;
                if (c.Phase == MsrContractPhase.Downloading || c.Phase == MsrContractPhase.Uploading ||
                    (c.Phase == MsrContractPhase.Terminating && !c.IsInOffboardNotice))
                {
                    float xfer = Math.Max(0f, c.LastTransferRateGBps);
                    activeWanXferGBps += xfer;
                    totalLiveWanGbps += xfer * 8f;
                    totalLiveLanGbps += xfer * 8f;
                }
                if (c.Phase == MsrContractPhase.Migrating)
                {
                    float mig = Math.Max(0f, c.LastMigrationRateGBps);
                    activeLanMigGBps += mig;
                    totalLiveLanGbps += mig * 8f;
                }
            }
            for (int i = 0; i < netRdVms.Count; i++)
            {
                MsrVmInstance rvm = netRdVms[i].Vm;
                if (!rvm.IsHoldingPoolResources) continue;
                totalLiveWanGbps += rvm.LiveWanGbps;
                totalLiveLanGbps += rvm.LiveLanGbps;
                if (netRdVms[i].IsTransferWorker)
                    activeWanXferGBps += rvm.LiveWanGbps / 8f;
            }

            bool zeroLanFault = snap.ManagedServers > 0 && snap.TotalLanMaxServers == 0;
            string lanVal = unit.Specs.LanMaxServers > 0
                ? $"+{unit.Specs.LanMaxServers} Srv · {MsrHardwareSpecs.FormatBandwidthGbps(unit.Specs.LanFabricGbps)}"
                : "No LAN Module";
            string lanSub = zeroLanFault
                ? $"SEVERE FAULT: 0 LAN Switches ({snap.ManagedServers} Srv)!"
                : snap.LanCapacityShortfall
                    ? $"OVER-SUBSCRIBED ({snap.ManagedServers}/{snap.TotalLanMaxServers} Srv)!"
                    : $"Net {snap.ManagedServers}/{snap.TotalLanMaxServers} Srv · {totalLiveLanGbps:F1}/{snap.TotalLanFabricGbps:F0} Gbps";

            string wanCardVal = unit.Specs.WanBandwidthGbps > 0f
                ? $"+{MsrHardwareSpecs.FormatBandwidthGbps(unit.Specs.WanBandwidthGbps)}"
                : "No WAN Module";
            string wanCardSub = unit.Specs.WanMaxUplinks > 0
                ? $"{unit.Specs.WanMaxUplinks} Up · {unit.Specs.BestWanLatencyMs}ms · Net {totalLiveWanGbps:F1}/{usedWanGbps:F0}G"
                : $"Net WAN: {totalLiveWanGbps:F1} / {usedWanGbps:F1} / {snap.TotalWanBandwidthGbps:F1} Gbps";

            string secSub = snap.IsBridgedAirGapBroken
                ? $"Air-gap broken (bridged FW) · '{snap.SecurityNetworkId}'"
                : snap.HasFirewall
                    ? $"ID '{snap.SecurityNetworkId}' · PIN {(snap.HasPin ? "ON" : "OFF")} · WiFi {(snap.WirelessEnabled ? "ON" : "OFF")}"
                    : "No Firewall Module on net";
            Vector4 secAccent = snap.SecurityLevel == MsrSecurityLevel.HardenedBlackBox ? MsrImGuiStyle.StatusOk
                              : snap.IsBridgedAirGapBroken ? MsrImGuiStyle.StatusWarn
                              : snap.HasFirewall ? MsrImGuiStyle.AccentCyan
                              : MsrImGuiStyle.StatusErr;

            MsrKpiItem kpi1;
            MsrKpiItem kpi2;
            MsrKpiItem kpi3;
            MsrKpiItem kpi4 = new MsrKpiItem(
                "POWER DRAW",
                unitActive ? $"{MsrHardwareSpecs.FormatPower(liveWatts)} live" : $"{MsrHardwareSpecs.FormatPower(unit.Specs.IdleWatts)} idle",
                $"Idle {MsrHardwareSpecs.FormatPower(unit.Specs.IdleWatts)} · Peak {MsrHardwareSpecs.FormatPower(unit.Specs.PeakLoadWatts)}",
                unitActive ? MsrImGuiStyle.StatusOk : MsrImGuiStyle.TextMuted);

            if (unit.Kind == MsrUnitKind.CoreSwitch2U)
            {
                MsrCoreFabricSummary coreSum = snap.LiveEnterpriseFabric != null ? snap.LiveEnterpriseFabric.Core : default;
                kpi1 = new MsrKpiItem(
                    "CORE SPINE SWITCH",
                    unit.Specs.CoreTrunkPorts > 0 ? $"{unit.Specs.CoreTrunkPorts} Trunks · {MsrHardwareSpecs.FormatBandwidthGbps(unit.Specs.CoreBackplaneGbps)}" : "No Switch Modules",
                    $"Site {coreSum.UsedTrunkPorts}/{coreSum.TotalTrunkPorts} Trunks · {coreSum.LiveBackplaneTrafficGbps:F1}/{coreSum.TotalBackplaneGbps:F0}G",
                    (coreSum.TrunkShortfall || coreSum.BackplaneSaturated) ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.UnitNetwork);
                kpi2 = new MsrKpiItem("ACCESS FABRIC", $"{snap.ManagedServers}/{snap.TotalLanMaxServers} Ports", lanSub,
                    (zeroLanFault || snap.LanCapacityShortfall) ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.AccentCyan);
                kpi3 = new MsrKpiItem("FIREWALL & SECURITY", MsrHardwareSpecs.FormatSecurityLevelShort(snap.SecurityLevel), secSub, secAccent);
            }
            else if (unit.Kind == MsrUnitKind.AccessSwitch1U)
            {
                kpi1 = new MsrKpiItem("ACCESS SWITCH PORTS",
                    unit.Specs.LanMaxServers > 0 ? $"+{unit.Specs.LanMaxServers} Ports · {MsrHardwareSpecs.FormatBandwidthGbps(unit.Specs.LanFabricGbps)} Up" : "No Switch Modules",
                    lanSub, (zeroLanFault || snap.LanCapacityShortfall) ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.UnitNetwork);
                kpi2 = new MsrKpiItem("SITE WAN UPLINK", MsrHardwareSpecs.FormatBandwidthGbps(snap.TotalWanBandwidthGbps), wanCardSub, MsrImGuiStyle.AccentCyan);
                kpi3 = new MsrKpiItem("FIREWALL & SECURITY", MsrHardwareSpecs.FormatSecurityLevelShort(snap.SecurityLevel), secSub, secAccent);
            }
            else if (unit.Kind == MsrUnitKind.WanRouter1U)
            {
                kpi1 = new MsrKpiItem("WAN EDGE ROUTER", wanCardVal, wanCardSub,
                    unit.Specs.WanBandwidthGbps > 0.01f ? MsrImGuiStyle.AccentCyan : MsrImGuiStyle.StatusWarn);
                kpi2 = new MsrKpiItem("LAN ACCESS FABRIC", $"{snap.ManagedServers}/{snap.TotalLanMaxServers} Ports", lanSub,
                    (zeroLanFault || snap.LanCapacityShortfall) ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.UnitNetwork);
                kpi3 = new MsrKpiItem("FIREWALL & SECURITY", MsrHardwareSpecs.FormatSecurityLevelShort(snap.SecurityLevel), secSub, secAccent);
            }
            else if (unit.Kind == MsrUnitKind.FirewallAppliance1U)
            {
                MsrFirewallAppliance fwApp = unit.UnitRef as MsrFirewallAppliance;
                bool isDed = fwApp != null && fwApp.IsDedicated;
                string modeTag = isDed
                    ? (fwApp.BoundContractId > 0 ? $"Dedicated (Contract #{fwApp.BoundContractId})" : "Dedicated Enclave (Idle)")
                    : "Shared Site Perimeter";
                string fwPolSub = fwApp != null
                    ? $"ID '{fwApp.MgmtNetworkId}' · PIN {(fwApp.HasPin ? "ON" : "OFF")} · WiFi {(fwApp.WirelessEnabled ? "ON" : "OFF")}"
                    : secSub;
                kpi1 = new MsrKpiItem("FIREWALL DPI CAPACITY",
                    unit.Specs.FirewallInspectedGbps > 0.01f ? $"{MsrHardwareSpecs.FormatBandwidthGbps(unit.Specs.FirewallInspectedGbps)} DPI" : "No Firewall Cards",
                    modeTag,
                    unit.Specs.FirewallCount > 0 ? (isDed ? MsrImGuiStyle.GetTierVec(4) : MsrImGuiStyle.StatusOk) : MsrImGuiStyle.StatusWarn);
                kpi2 = new MsrKpiItem("VLAN / TUNNEL LIMIT",
                    unit.Specs.FirewallCount > 0 ? $"{unit.Specs.FirewallMaxVlans} VLAN · {unit.Specs.FirewallMaxTunnels} Tun" : "0 VLAN · 0 Tun",
                    fwPolSub, MsrImGuiStyle.AccentCyan);
                kpi3 = new MsrKpiItem("SITE SECURITY", MsrHardwareSpecs.FormatSecurityLevelShort(snap.SecurityLevel), secSub, secAccent);
            }
            else
            {
                kpi1 = new MsrKpiItem("LAN SWITCH FABRIC", lanVal, lanSub,
                    (zeroLanFault || snap.LanCapacityShortfall) ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.UnitNetwork);
                kpi2 = new MsrKpiItem("WAN EXTERNAL UPLINK", wanCardVal, wanCardSub, MsrImGuiStyle.AccentCyan);
                kpi3 = new MsrKpiItem("FIREWALL & SECURITY", MsrHardwareSpecs.FormatSecurityLevelShort(snap.SecurityLevel), secSub, secAccent);
            }

            MsrImGuiWidgets.KpiStrip(kpi1, kpi2, kpi3, kpi4);

            ImGui.Spacing();
            MsrServerBaySchematics.DrawNetworkModuleBays(ctx, unit);

            ImGui.Spacing();
            MsrImGuiWidgets.SectionHeader("LIVE NETWORK FABRIC TELEMETRY",
                snap.HasFirewall ? $"FW: {snap.SecurityNetworkId}" : "Shared Data Cable Net",
                MsrImGuiStyle.UnitNetwork);
            MsrResourcePoolBars.DrawNetworkFabricTelemetryBars(
                "##UnitNetLiveTbl", snap, usedWanGbps, totalLiveWanGbps, totalLiveLanGbps, activeWanXferGBps, activeLanMigGBps);
        }
    }
}
