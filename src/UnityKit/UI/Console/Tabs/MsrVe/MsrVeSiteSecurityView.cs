using System;
using System.Collections.Generic;
using ImGuiNET;
using ModularServerRack.Models;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Site &amp; Firewall &amp; SDN Inspector inside Tab 3 (MSR-VE):
    /// Bridged-Cable SDN Diagnostics, Wired/Laptop Firewall Policy Administration (preserving
    /// Laptop Read-Only security), Multi-Site Encrypted WAN Tunnels, Compliance &amp; Hardware Inventory.
    /// </summary>
    internal sealed class MsrVeSiteSecurityView
    {
        private const int ConfirmRiskySaveId     = 1;
        private const int ConfirmRotatePinId     = 2;
        private const int ConfirmRevokeLaptopsId = 3;
        private const int ConfirmClearPinId      = 4;
        private const int ConfirmForgetLaptopId  = 5;
        private const int ConfirmUnlinkTunnelId  = 6;

        private struct SiteSecuritySummary
        {
            public int ActiveFinancialContracts;
            public int ActiveBlackBoxContracts;
            public int NetworkChassisCount;
            public int OnlineFirewallCount;
            public int UnhardenedOnlineFirewallCount;
            public int WirelessOnlineFirewallCount;
            public MsrRackSnapshot PrimaryFwRack;
            public MsrUnitSnapshot PrimaryFwUnit;
            public MsrRackSnapshot OpenChassisRack;
            public MsrUnitSnapshot OpenChassisUnit;
        }

        private long _editFirewallId;
        private string _editNetworkId = MsrFirewallModuleItem.DefaultNetworkId;
        private string _editPin = string.Empty;
        private bool _editWireless = true;
        private bool _editHideId;
        private bool _showPin;

        // Inline Site / Network display name rename buffer (cosmetic — does not alter Firewall auth)
        private long _editSiteScopeId;
        private string _editSiteName = string.Empty;
        private string _editSiteLoadedName = string.Empty;

        // Multi-Site Tunnel pairing state
        private readonly List<MsrDiscoverableFirewallInfo> _discoverable = new List<MsrDiscoverableFirewallInfo>();
        private long _selectedRemoteFwId;
        private bool _manualStealthEntry;
        private string _pairNetworkId = string.Empty;
        private string _pairPin = string.Empty;
        private long _pendingUnlinkFwA;
        private long _pendingUnlinkFwB;

        private readonly List<MsrChecklistRow> _complianceRows = new List<MsrChecklistRow>(4);
        private readonly MsrVeVlansView _vlansView = new MsrVeVlansView();
        private readonly MsrVeSatelliteView _satelliteView = new MsrVeSatelliteView();
        private MsrInlineConfirmState _confirm;

        public void Reset(MsrConsoleContext ctx)
        {
            _editFirewallId = 0L;
            _editSiteScopeId = 0L;
            _editSiteName = string.Empty;
            _editSiteLoadedName = string.Empty;
            _selectedRemoteFwId = 0L;
            _manualStealthEntry = false;
            _pairNetworkId = string.Empty;
            _pairPin = string.Empty;
            _pendingUnlinkFwA = 0L;
            _pendingUnlinkFwB = 0L;
            _confirm.Clear();
            _vlansView.Reset();
            SyncFirewallEditBuffer(ctx);
        }

        public void ClearConfirmations()
        {
            _confirm.Clear();
            _pendingUnlinkFwA = 0L;
            _pendingUnlinkFwB = 0L;
            _vlansView.ResetEditState();
        }

        public bool TryHandleEscape()
        {
            if (!_confirm.IsActive) return false;
            ClearConfirmations();
            return true;
        }

        public void SyncFirewallEditBuffer(MsrConsoleContext ctx)
        {
            MsrNetworkSnapshot snap = ctx?.GetSiteSnapshot(ctx.MsrVeSelection.SiteScopeId, allowPaused: true) ?? ctx?.Snapshot;
            MsrFirewallModuleItem fw = snap?.PrimaryFirewall;
            if (fw == null)
            {
                _editFirewallId = 0L;
            _editSiteScopeId = 0L;
            _editSiteName = string.Empty;
            _editSiteLoadedName = string.Empty;
                return;
            }
            if (_editFirewallId != fw.ReferenceId)
                LoadBufferFromFirewall(fw);
        }

        public void Draw(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot snap,
            MsrRack12U anchorRack,
            ref MsrTimedBanner feedback)
        {
            if (snap == null) return;
            _confirm.TickExpiry();

            bool isLocalSite = ctx.Snapshot != null && snap.ScopeId == ctx.Snapshot.ScopeId;
            SiteSecuritySummary summary = BuildSummary(snap);
            long displayScopeId = snap.SdnDiagnostics.HasPendingBridgeMerge
                ? snap.SdnDiagnostics.BridgedEstablishedScopes[0]
                : snap.ScopeId;
            MsrSiteNetworkConfig siteCfg = MsrHypervisorEngine.FindSiteNetworkConfig(displayScopeId);
            int vlanCount = siteCfg != null && siteCfg.Vlans.Count > 0 ? siteCfg.Vlans.Count : 1;

            string wireSuffix = snap.CableNetworkId > 0L ? $"Cable Wire #{snap.CableNetworkId} · " : string.Empty;
            MsrImGuiWidgets.BadgedSectionHeader(
                $"NETWORK & SDN — {snap.NetworkName}",
                isLocalSite
                    ? $"{wireSuffix}LAN fabric, WAN uplinks, Firewall perimeter, VLANs & Multi-Site Tunnels"
                    : $"{wireSuffix}Federated remote network over WAN Tunnel",
                isLocalSite ? "LOCAL NET" : "LINKED NET",
                isLocalSite ? MsrImGuiStyle.AccentOrange : MsrImGuiStyle.AccentCyan,
                null,
                MsrImGuiStyle.UnitNetwork,
                helpCtx: ctx,
                helpTopic: MsrGuideTopicId.NetLanWanBridge);
            ImGui.Spacing();

            if (snap.SdnDiagnostics.HasPendingBridgeMerge)
            {
                DrawPendingBridgeMergeBanner(ctx, snap);
                ImGui.Spacing();
            }

            DrawNetworkIdentityBar(ctx, snap, anchorRack, siteCfg, ref feedback);
            ImGui.Spacing();

            DrawKpiStrip(ctx, snap, summary, siteCfg, isLocalSite);
            ImGui.Spacing();

            if (snap.SdnDiagnostics.IsBridgedAirGapBroken ||
                snap.SdnDiagnostics.HasConflictingNetworkIds ||
                snap.SdnDiagnostics.HasMultipleOnlineFirewalls)
            {
                DrawBridgedSdnDiagnosticsBanner(ctx, snap, summary, ref feedback);
                ImGui.Spacing();
            }

            // Sub-Tab Selector Bar (VLANs & Traffic Lanes | Firewall & Security | Multi-Site Tunnels)
            MsrSiteNetworkSubTab activeSub = ctx.SiteNetworkSubTab;
            if (!isLocalSite && activeSub == MsrSiteNetworkSubTab.MultiSiteTunnels)
            {
                activeSub = MsrSiteNetworkSubTab.VlansAndTraffic;
                ctx.SiteNetworkSubTab = activeSub;
            }

            MsrNav.SubTabsBegin("##VeNetSubTabs");
            if (MsrNav.SubTab($"VLANs & Traffic Lanes ({vlanCount})##VeNetSubVlan", activeSub == MsrSiteNetworkSubTab.VlansAndTraffic))
            {
                ctx.SiteNetworkSubTab = MsrSiteNetworkSubTab.VlansAndTraffic;
                ctx.FocusSiteTunnels = false;
                activeSub = MsrSiteNetworkSubTab.VlansAndTraffic;
            }
            ImGui.SameLine();
            MsrSiteSatelliteSummary satSum = snap.SatelliteSummary;
            bool satAlert = MsrConfig.SatelliteDishMode == MsrSatelliteDishMode.Enforced &&
                            snap.RawWanCardBandwidthGbps > 0.01f &&
                            (satSum.ObstructedDishes > 0 || satSum.LockedDishes == 0 || satSum.DegradedOrWeakDishes > 0 || satSum.IsLegacyNoDishGrace);
            string satLbl = satAlert
                ? $"Satellite Uplinks (!{satSum.LockedDishes}/{satSum.ClaimedDishes})##VeNetSubSat"
                : $"Satellite Uplinks ({satSum.LockedDishes}/{satSum.ClaimedDishes})##VeNetSubSat";
            if (MsrNav.SubTab(satLbl, activeSub == MsrSiteNetworkSubTab.SatelliteUplinks))
            {
                ctx.SiteNetworkSubTab = MsrSiteNetworkSubTab.SatelliteUplinks;
                ctx.FocusSiteTunnels = false;
                activeSub = MsrSiteNetworkSubTab.SatelliteUplinks;
            }
            ImGui.SameLine();
            string fwLbl = snap.IsBridgedAirGapBroken
                ? "Firewall & Security (!FAULT)##VeNetSubFw"
                : "Firewall & Security##VeNetSubFw";
            if (MsrNav.SubTab(fwLbl, activeSub == MsrSiteNetworkSubTab.FirewallAndSecurity))
            {
                ctx.SiteNetworkSubTab = MsrSiteNetworkSubTab.FirewallAndSecurity;
                ctx.FocusSiteTunnels = false;
                activeSub = MsrSiteNetworkSubTab.FirewallAndSecurity;
            }
            if (isLocalSite)
            {
                ImGui.SameLine();
                if (MsrNav.SubTab($"Multi-Site Tunnels ({ctx.LinkedSites.Count})##VeNetSubTun", activeSub == MsrSiteNetworkSubTab.MultiSiteTunnels))
                {
                    ctx.SiteNetworkSubTab = MsrSiteNetworkSubTab.MultiSiteTunnels;
                    ctx.FocusSiteTunnels = true;
                    activeSub = MsrSiteNetworkSubTab.MultiSiteTunnels;
                }
                MsrNav.SubTabsEnd();
            }
            else
            {
                MsrNav.SubTabsEnd();
                MsrLinkedSiteSnapshot remoteLink = null;
                for (int s = 0; s < ctx.LinkedSites.Count; s++)
                {
                    MsrLinkedSiteSnapshot cand = ctx.LinkedSites[s];
                    if (cand != null && cand.ScopeId == snap.ScopeId) { remoteLink = cand; break; }
                }

                float sp = ImGui.GetStyle().ItemSpacing.x;
                string allTunLbl = "All Tunnels ->##VeRemAllTun";
                bool canUnlinkRemote = !ctx.ViewOnly && remoteLink?.Tunnel != null;
                bool confirmingRemote = canUnlinkRemote &&
                                        _confirm.IsPending(ConfirmUnlinkTunnelId) &&
                                        _pendingUnlinkFwA == remoteLink.Tunnel.FirewallARefId &&
                                        _pendingUnlinkFwB == remoteLink.Tunnel.FirewallBRefId;
                float unlinkAreaW = !canUnlinkRemote ? 0f
                    : confirmingRemote
                        ? (MsrImGuiWidgets.MeasureButtonWidth("Confirm Unlink") + sp + MsrImGuiWidgets.MeasureButtonWidth("Keep") + sp)
                        : (MsrImGuiWidgets.MeasureButtonWidth("Unlink Tunnel") + sp);
                float rightW = MsrImGuiWidgets.MeasureButtonWidth(allTunLbl) + unlinkAreaW + 4f;

                ImGui.SameLine();
                MsrImGuiWidgets.AlignRight(rightW, minGap: 8f);

                if (canUnlinkRemote)
                {
                    if (confirmingRemote)
                    {
                        if (ctx.ControlButton("Confirm Unlink##VeRemUnlConf", MsrImGuiStyle.ToneDanger))
                        {
                            MsrRack12U localAnchor = ctx.GetAnchorRackForSnapshot(ctx.Snapshot);
                            ctx.Motherboard.SendUnlinkSiteTunnel(localAnchor, remoteLink.Tunnel.FirewallARefId, remoteLink.Tunnel.FirewallBRefId);
                            ClearConfirmations();
                            feedback.Show($"Unlinked tunnel with '{remoteLink.SiteName}'.", 4.0f, MsrImGuiStyle.StatusWarn);
                            ctx.MsrVeSelection = new MsrVeTreeSelection
                            {
                                Kind = MsrVeNodeKind.DatacenterRoot,
                                SiteScopeId = ctx.Snapshot != null ? ctx.Snapshot.ScopeId : 0L,
                                ClusterName = string.Empty
                            };
                            ctx.RequestRefresh();
                        }
                        ImGui.SameLine();
                        if (MsrImGuiWidgets.Button("Keep##VeRemUnlKeep", MsrImGuiStyle.ToneDark))
                            ClearConfirmations();
                    }
                    else if (ctx.ControlButton("Unlink Tunnel##VeRemUnl", MsrImGuiStyle.ToneDanger))
                    {
                        _pendingUnlinkFwA = remoteLink.Tunnel.FirewallARefId;
                        _pendingUnlinkFwB = remoteLink.Tunnel.FirewallBRefId;
                        _confirm.Arm(ConfirmUnlinkTunnelId, 6f);
                    }
                    if (ImGui.IsItemHovered())
                        MsrImGuiWidgets.SetHoverHint($"Remove the Firewall-to-Firewall tunnel connecting '{remoteLink.SiteName}'.", MsrHintTone.Warn, "TUNNEL");
                    ImGui.SameLine();
                }

                if (MsrImGuiWidgets.Button(allTunLbl, MsrImGuiStyle.ToneDark) && ctx.Snapshot != null)
                    ctx.OpenSiteSecurity(ctx.Snapshot.ScopeId, focusTunnels: true);
            }

            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();

            if (activeSub == MsrSiteNetworkSubTab.VlansAndTraffic)
            {
                _vlansView.Draw(ctx, snap, anchorRack, ref feedback);
                return;
            }

            if (activeSub == MsrSiteNetworkSubTab.SatelliteUplinks)
            {
                _satelliteView.Draw(ctx, snap, anchorRack, ref feedback);
                return;
            }

            if (activeSub == MsrSiteNetworkSubTab.MultiSiteTunnels && isLocalSite)
            {
                DrawMultiSiteTunnelsSection(ctx, snap, anchorRack, ref feedback);
                return;
            }

            // Firewall & Security sub-tab: 2-Column Policy & Compliance Layout (responsive)
            float availW = ImGui.GetContentRegionAvail().x;
            if (availW >= 820f)
            {
                float gap = ImGui.GetStyle().ItemSpacing.x;
                float leftW = Mathf.Floor((availW - gap) * 0.47f);

                if (ImGui.BeginChild("##VeSecLeftPane", new Vector2(leftW, 0f), false))
                    DrawPolicyColumn(ctx, snap, anchorRack, summary, ref feedback);
                ImGui.EndChild();

                ImGui.SameLine();

                if (ImGui.BeginChild("##VeSecRightPane", Vector2.zero, false))
                    DrawPostureAndInventoryColumn(ctx, snap, summary);
                ImGui.EndChild();
            }
            else
            {
                DrawPolicyColumn(ctx, snap, anchorRack, summary, ref feedback);
                ImGui.Spacing();
                DrawPostureAndInventoryColumn(ctx, snap, summary);
            }
        }

        private static void DrawPendingBridgeMergeBanner(MsrConsoleContext ctx, MsrNetworkSnapshot snap)
        {
            MsrImGuiWidgets.FramedCard(
                $"VeBridgeHoldBanner_{snap.ScopeId}",
                MsrImGuiStyle.CardBg,
                MsrImGuiStyle.StatusWarn,
                MsrImGuiStyle.StatusWarn,
                4f,
                padR =>
                {
                    float availW = Mathf.Max(220f, ImGui.GetContentRegionAvail().x - padR);
                    string mergeBtn = "Merge Networks...##VeOpenBridgeMerge";
                    float btnW = MsrImGuiWidgets.MeasureButtonWidth(mergeBtn) + 8f;

                    MsrImGuiWidgets.Badge("BRIDGED NETWORKS — HOLD ACTIVE", MsrImGuiStyle.StatusWarn);
                    ImGui.SameLine();
                    string sumTxt = !string.IsNullOrEmpty(snap.SdnDiagnostics.BridgedNetworksSummary)
                        ? snap.SdnDiagnostics.BridgedNetworksSummary
                        : $"{snap.SdnDiagnostics.BridgedEstablishedScopes.Count} established networks share this cable";
                    float txtBudget = Mathf.Max(100f, availW - MsrImGuiWidgets.MeasureBadgeWidth("BRIDGED NETWORKS — HOLD ACTIVE") - btnW - 18f);
                    MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextPrimary, sumTxt, txtBudget);

                    if (!ctx.ViewOnly)
                    {
                        ImGui.SameLine();
                        MsrImGuiWidgets.AlignRight(btnW + padR, minGap: 8f);
                        if (MsrImGuiWidgets.Button(mergeBtn, MsrImGuiStyle.ToneOrange))
                            ctx.NetworkMergePopup.Open(snap);
                    }

                    ImGui.Spacing();
                    ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + availW);
                    MsrImGuiWidgets.TextColored(
                        MsrImGuiStyle.TextSecondary,
                        "Zero configs were overwritten (Auto-DRS & new contract onboarding paused). Accidental touch? Cut the bridging wire to restore both networks instantly — or click Merge Networks... to combine them safely.");
                    ImGui.PopTextWrapPos();
                });
        }

        private void DrawNetworkIdentityBar(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot snap,
            MsrRack12U anchorRack,
            MsrSiteNetworkConfig siteCfg,
            ref MsrTimedBanner feedback)
        {
            string currentDisplay = snap.NetworkName ?? "NET-01";
            int siteNum = siteCfg != null && siteCfg.SiteNumber > 0
                ? siteCfg.SiteNumber
                : (snap.SiteNumber > 0 ? snap.SiteNumber : 1);
            string defaultCode = MsrSiteNetworkConfig.FormatDefaultNetworkCode(siteNum);
            string savedCustom = siteCfg != null ? (siteCfg.CustomSiteName ?? string.Empty) : (snap.CustomSiteName ?? string.Empty);

            if (_editSiteScopeId != snap.ScopeId || !string.Equals(_editSiteLoadedName, currentDisplay, StringComparison.Ordinal))
            {
                _editSiteScopeId = snap.ScopeId;
                _editSiteLoadedName = currentDisplay;
                _editSiteName = currentDisplay;
            }

            string wireBadge = snap.CableNetworkId > 0L ? $"WIRE #{snap.CableNetworkId}" : string.Empty;
            float wireW = !string.IsNullOrEmpty(wireBadge) ? (MsrImGuiWidgets.MeasureBadgeWidth(wireBadge) + 8f) : 0f;

            ImGui.AlignTextToFramePadding();
            MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, "Network Name:");
            ImGui.SameLine();

            if (!ctx.ViewOnly && snap.ScopeId > 0L && !snap.SdnDiagnostics.HasPendingBridgeMerge)
            {
                string sanitizedEdit = MsrSiteNetworkConfig.SanitizeSiteName(_editSiteName);
                bool isDirty = !string.Equals(sanitizedEdit, currentDisplay, StringComparison.Ordinal) &&
                               !(string.IsNullOrEmpty(sanitizedEdit) && string.IsNullOrEmpty(savedCustom));
                bool hasCustom = !string.IsNullOrEmpty(savedCustom);
                float sp = ImGui.GetStyle().ItemSpacing.x;
                float saveW = MsrImGuiWidgets.MeasureButtonWidth("Save Name");
                float resetW = hasCustom ? (MsrImGuiWidgets.MeasureButtonWidth($"Reset ({defaultCode})") + sp) : 0f;
                float avail = ImGui.GetContentRegionAvail().x;
                float inputW = Mathf.Clamp(avail - saveW - resetW - wireW - sp * 3f - 10f, 130f, 230f);

                ImGui.SetNextItemWidth(inputW);
                bool enterPressed = ImGui.InputText("##VeNetNameInput", ref _editSiteName, (uint)MsrSiteNetworkConfig.MaxSiteNameLength, ImGuiInputTextFlags.EnterReturnsTrue);
                if (ImGui.IsItemHovered())
                {
                    MsrImGuiWidgets.SetHoverHint(
                        $"Cosmetic label for this Data Cable network (default: {defaultCode}). Renaming never disconnects wireless laptops or tunnels.",
                        MsrHintTone.Info,
                        "NET");
                }

                ImGui.SameLine();
                bool clickedSave = ctx.ControlButton("Save Name##VeNetNameSave", isDirty ? MsrImGuiStyle.ToneOk : MsrImGuiStyle.ToneDark, disabled: !isDirty);
                if ((clickedSave || (enterPressed && isDirty)) && !ctx.GuardPreviewMutation("Rename network"))
                {
                    ctx.Motherboard.SendRenameSiteNetwork(anchorRack, sanitizedEdit);
                    string shown = string.IsNullOrEmpty(sanitizedEdit) ? defaultCode : sanitizedEdit;
                    _editSiteLoadedName = shown;
                    _editSiteName = shown;
                    feedback.Show($"Renamed network to '{shown}'.", 3.5f, MsrImGuiStyle.StatusOk);
                    ctx.RequestRefresh();
                }

                if (hasCustom)
                {
                    ImGui.SameLine();
                    if (ctx.ControlButton($"Reset ({defaultCode})##VeNetNameReset", MsrImGuiStyle.ToneDark) &&
                        !ctx.GuardPreviewMutation("Reset network name"))
                    {
                        ctx.Motherboard.SendRenameSiteNetwork(anchorRack, string.Empty);
                        _editSiteLoadedName = defaultCode;
                        _editSiteName = defaultCode;
                        feedback.Show($"Reset network name to '{defaultCode}'.", 3.5f);
                        ctx.RequestRefresh();
                    }
                }
            }
            else
            {
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextPrimary, currentDisplay);
            }

            if (!string.IsNullOrEmpty(wireBadge))
            {
                ImGui.SameLine();
                MsrImGuiWidgets.AlignRight(wireW, minGap: 8f);
                MsrImGuiWidgets.Badge(wireBadge, MsrImGuiStyle.TextMuted);
                if (ImGui.IsItemHovered())
                {
                    MsrImGuiWidgets.SetHoverHint(
                        $"Stationeers live CableNetwork ID (#{snap.CableNetworkId}) — matches the Network Analyzer tablet. Stable ID for this network is {defaultCode}.",
                        MsrHintTone.Info,
                        "WIRE");
                }
            }
        }

        private void DrawPostureAndInventoryColumn(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot snap,
            SiteSecuritySummary summary)
        {
            DrawHostingComplianceSection(ctx, snap, summary);
            ImGui.Spacing();
            DrawFirewallHardwareSection(ctx, snap, summary);
        }

        private void DrawBridgedSdnDiagnosticsBanner(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot snap,
            SiteSecuritySummary summary,
            ref MsrTimedBanner feedback)
        {
            MsrSdnDiagnostics sdn = snap.SdnDiagnostics;
            MsrTimedBanner localFeedback = feedback;
            Vector4 col = (snap.IsBridgedAirGapBroken || sdn.HasConflictingNetworkIds)
                ? MsrImGuiStyle.StatusErr
                : MsrImGuiStyle.StatusWarn;

            MsrImGuiWidgets.FramedCard(
                $"VeSdnDiagCard_{snap.ScopeId}",
                MsrImGuiStyle.CardBg,
                col,
                col,
                4f,
                padR =>
                {
                    MsrImGuiWidgets.Badge("BRIDGED DATA CABLE SDN FAULT", col);
                    ImGui.SameLine();
                    MsrImGuiWidgets.TextColored(col,
                        $"{sdn.OnlineFirewallCount} online Firewalls share this Data Cable network ({sdn.ConnectedConsoleCount} wired console(s))");

                    ImGui.Spacing();
                    if (sdn.HasConflictingNetworkIds)
                    {
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.StatusWarn,
                            $"  - Conflicting Network IDs merged on one cable: {sdn.ConflictingNetworkIdsSummary}");
                    }
                    if (snap.IsBridgedAirGapBroken)
                    {
                        string offTxt = !string.IsNullOrEmpty(sdn.OffendingFirewallDisplayName)
                            ? $"Offending module: {sdn.OffendingFirewallDisplayName} has Wireless ON or no PIN — drops L2 security to L1!"
                            : $"{summary.UnhardenedOnlineFirewallCount} bridged Firewall(s) lack PIN or have Wireless ON!";
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.StatusErr, $"  - {offTxt}");
                    }
                    else if (sdn.HasMultipleOnlineFirewalls)
                    {
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary,
                            "  - Split separate security wings onto isolated Data Cable networks and connect via WAN Tunnels instead of physical bridges.");
                    }

                    ImGui.Spacing();
                    if (sdn.OffendingFirewallRackRefId != 0L)
                    {
                        if (MsrImGuiWidgets.Button("Inspect Offending FW##SdnInspOff", MsrImGuiStyle.TonePrimary))
                            ctx.InspectRack(sdn.OffendingFirewallRackRefId);
                        ImGui.SameLine();
                    }
                    if (!ctx.IsLaptop && !ctx.ViewOnly && snap.IsBridgedAirGapBroken && snap.PrimaryFirewall != null)
                    {
                        if (ctx.ControlButton("Harden All Online Firewalls (PIN + WiFi OFF)##SdnHardenAll", MsrImGuiStyle.ToneOrange))
                            HardenAllOnlineFirewalls(ctx, snap, snap.PrimaryFirewall, ref localFeedback);
                    }
                });
            feedback = localFeedback;
        }

        private void DrawMultiSiteTunnelsSection(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot localSnap,
            MsrRack12U localAnchor,
            ref MsrTimedBanner feedback)
        {
            MsrImGuiWidgets.BadgedSectionHeader(
                $"MULTI-SITE ENCRYPTED TUNNELS ({ctx.LinkedSites.Count})",
                "Connect separate Data Cable sites over WAN Uplinks without physical cable bridging",
                ctx.LinkedSites.Count > 0 ? $"{ctx.LinkedSites.Count} PAIRED" : "NONE",
                ctx.LinkedSites.Count > 0 ? MsrImGuiStyle.AccentCyan : MsrImGuiStyle.TextMuted,
                null,
                MsrImGuiStyle.AccentCyan,
                helpCtx: ctx,
                helpTopic: MsrGuideTopicId.NetFirewallsTunnels);
            ImGui.Spacing();

            // Pair Remote Wing card
            if (!ctx.IsLaptop)
            {
                MsrSiteTunnelService.CollectDiscoverableRemoteFirewalls(localSnap, _discoverable);
                MsrTimedBanner localFeedback = feedback;

                MsrImGuiWidgets.FramedCard(
                    "VePairRemoteWingCard",
                    MsrImGuiStyle.CardBg,
                    MsrImGuiStyle.Border,
                    MsrImGuiStyle.AccentCyan,
                    4f,
                    padR =>
                    {
                        float availW = Mathf.Max(160f, ImGui.GetContentRegionAvail().x - padR);
                        MsrImGuiWidgets.Badge("PAIR REMOTE WING", MsrImGuiStyle.AccentCyan);
                        ImGui.SameLine();
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary,
                            "Both sites require online WAN Uplinks (>= 1 Gbps) and Primary Firewalls with Access PINs.");
                        ImGui.Spacing();

                        bool prereqOk = localSnap.HasFirewall && localSnap.PrimaryFirewallRackOnline &&
                                        localSnap.HasPin && localSnap.TotalWanBandwidthGbps >= 0.99f;
                        if (!prereqOk)
                        {
                            string missing = !localSnap.HasFirewall || !localSnap.PrimaryFirewallRackOnline
                                ? "Local site needs an online Primary Firewall Module."
                                : !localSnap.HasPin
                                    ? "Set an Access PIN on your local Firewall first."
                                    : "Local site requires at least one online WAN Uplink (>= 1 Gbps).";
                            MsrImGuiWidgets.TextColored(MsrImGuiStyle.StatusWarn, missing);
                            return;
                        }

                        MsrDiscoverableFirewallInfo chosen = null;
                        for (int i = 0; i < _discoverable.Count; i++)
                        {
                            if (_discoverable[i].FirewallRefId == _selectedRemoteFwId)
                            {
                                chosen = _discoverable[i];
                                break;
                            }
                        }
                        if (chosen == null && _discoverable.Count > 0)
                        {
                            for (int i = 0; i < _discoverable.Count; i++)
                            {
                                if (!_discoverable[i].IsAlreadyPaired) { chosen = _discoverable[i]; break; }
                            }
                            if (chosen == null) chosen = _discoverable[0];
                            _selectedRemoteFwId = chosen.FirewallRefId;
                            if (!_manualStealthEntry) _pairNetworkId = chosen.NetworkId;
                        }

                        string comboPrev = chosen != null
                            ? $"{chosen.NetworkId} ({(chosen.Online ? "Online" : "Standby")} · {chosen.WanBandwidthGbps:F0}G WAN){(chosen.IsAlreadyPaired ? " [Paired]" : "")}"
                            : "No broadcast remote Firewalls found";
                        if (MsrImGuiWidgets.BeginAutoCombo("##VeTunRemoteCombo", comboPrev, minWidth: Mathf.Min(320f, availW)))
                        {
                            for (int i = 0; i < _discoverable.Count; i++)
                            {
                                MsrDiscoverableFirewallInfo df = _discoverable[i];
                                string lbl = $"{df.NetworkId}  ·  {(df.Online ? "Online" : "Offline")} · PIN {(df.HasPin ? "ON" : "OFF")} · {df.WanBandwidthGbps:F0}G WAN{(df.IsAlreadyPaired ? " [Paired]" : "")}##df_{df.FirewallRefId}";
                                if (ImGui.Selectable(lbl, _selectedRemoteFwId == df.FirewallRefId))
                                {
                                    _selectedRemoteFwId = df.FirewallRefId;
                                    if (!_manualStealthEntry) _pairNetworkId = df.NetworkId;
                                }
                            }
                            ImGui.EndCombo();
                        }

                        ImGui.SameLine();
                        if (ImGui.Checkbox("Manual Stealth ID##VeTunManualStealth", ref _manualStealthEntry))
                        {
                            if (!_manualStealthEntry && chosen != null)
                                _pairNetworkId = chosen.NetworkId;
                        }

                        if (_manualStealthEntry)
                        {
                            MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "Stealth Remote Network ID (for hidden remote Firewalls):");
                            ImGui.SetNextItemWidth(Mathf.Min(260f, availW));
                            ImGui.InputText("##VeTunStealthId", ref _pairNetworkId, 24);
                        }

                        ImGui.Spacing();
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, "Remote Firewall Access PIN:");
                        ImGui.SameLine();
                        ImGui.SetNextItemWidth(130f);
                        ImGui.InputText("##VeTunPin", ref _pairPin, 8, ImGuiInputTextFlags.Password | ImGuiInputTextFlags.CharsNoBlank);
                        ImGui.SameLine();

                        long targetFwId = _selectedRemoteFwId;
                        if (targetFwId == 0L && _manualStealthEntry && !string.IsNullOrWhiteSpace(_pairNetworkId))
                        {
                            string cleanStealth = MsrFirewallModuleItem.SanitizeNetworkId(_pairNetworkId);
                            foreach (MsrFirewallModuleItem fwCand in MsrFirewallModuleItem.ActiveModules)
                            {
                                if (fwCand != null && !fwCand.IsBeingDestroyed &&
                                    string.Equals(fwCand.MgmtNetworkId, cleanStealth, StringComparison.OrdinalIgnoreCase) &&
                                    (localSnap.PrimaryFirewall == null || fwCand.ReferenceId != localSnap.PrimaryFirewall.ReferenceId))
                                {
                                    targetFwId = fwCand.ReferenceId;
                                    break;
                                }
                            }
                        }

                        bool canSendPair = !ctx.ViewOnly && targetFwId != 0L && !string.IsNullOrEmpty(_pairPin);
                        if (ctx.ControlButton("Establish Tunnel##VePairBtn", MsrImGuiStyle.ToneOrange, disabled: !canSendPair))
                        {
                            MsrFirewallModuleItem remoteFw = MsrSiteTunnelService.FindActiveFirewall(targetFwId);
                            if (remoteFw != null && !remoteFw.VerifyPin(_pairPin))
                            {
                                localFeedback.Show("Incorrect Remote Access PIN.", 4.0f, MsrImGuiStyle.StatusErr);
                            }
                            else
                            {
                                ctx.Motherboard.SendPairSiteTunnel(localAnchor, targetFwId, _pairNetworkId, _pairPin);
                                _pairPin = string.Empty;
                                localFeedback.Show($"Requested encrypted tunnel to '{_pairNetworkId}'.", 4.5f, MsrImGuiStyle.StatusOk);
                                ctx.RequestRefresh();
                            }
                        }
                    });
                feedback = localFeedback;
                ImGui.Spacing();
            }

            if (ctx.LinkedSites.Count == 0)
            {
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "No multi-site tunnels paired yet.");
                return;
            }

            ImGuiStylePtr st = ImGui.GetStyle();
            float statW = Mathf.Max(118f, MsrImGuiWidgets.MeasureBadgeWidth("BLOCKED: MISMATCH") + 8f);
            float bwW = Mathf.Max(76f, ImGui.CalcTextSize("99.9 Gbps").x + 8f);
            float actW = MsrImGuiWidgets.MeasureButtonWidth("Inspect") +
                         MsrImGuiWidgets.MeasureButtonWidth("Confirm?") +
                         MsrImGuiWidgets.MeasureButtonWidth("Keep") +
                         st.ItemSpacing.x * 2f + 12f;

            ImGuiTableFlags flags = ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.BordersOuter | ImGuiTableFlags.RowBg |
                                    ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.PadOuterX;
            if (ImGui.BeginTable("##VeActiveTunnelsTbl", 5, flags))
            {
                ImGui.TableSetupColumn("Remote Site", ImGuiTableColumnFlags.WidthStretch, 0.9f);
                ImGui.TableSetupColumn("Bandwidth", ImGuiTableColumnFlags.WidthFixed, bwW);
                ImGui.TableSetupColumn("Tunnel Security", ImGuiTableColumnFlags.WidthFixed, statW);
                ImGui.TableSetupColumn("Status", ImGuiTableColumnFlags.WidthStretch, 1.35f);
                ImGui.TableSetupColumn("Actions", ImGuiTableColumnFlags.WidthFixed, actW);
                MsrKit.TableHeaders();

                float rH = Mathf.Ceil(MsrImGuiWidgets.FrameHeight + 10f);
                for (int i = 0; i < ctx.LinkedSites.Count; i++)
                {
                    MsrLinkedSiteSnapshot ls = ctx.LinkedSites[i];
                    if (ls == null) continue;

                    ImGui.PushID(i);
                    ImGui.TableNextRow(ImGuiTableRowFlags.None, rH);

                    ImGui.TableSetColumnIndex(0);
                    MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextPrimary, ls.SiteName);

                    ImGui.TableSetColumnIndex(1);
                    float bw = ls.Snapshot != null
                        ? Mathf.Min(localSnap.TotalWanBandwidthGbps, ls.Snapshot.TotalWanBandwidthGbps)
                        : 0f;
                    MsrImGuiWidgets.TextColored(bw > 0.01f ? MsrImGuiStyle.AccentCyan : MsrImGuiStyle.TextMuted,
                        bw > 0.01f ? MsrHardwareSpecs.FormatBandwidthGbps(bw) : "—");

                    ImGui.TableSetColumnIndex(2);
                    (string tBadge, Vector4 tCol) = FormatTunnelBadge(ls.TunnelStatus);
                    MsrImGuiWidgets.Badge(tBadge, tCol);

                    ImGui.TableSetColumnIndex(3);
                    MsrImGuiWidgets.TextEllipsis(tCol, ls.TunnelReason);

                    ImGui.TableSetColumnIndex(4);
                    if (ls.Snapshot != null)
                    {
                        if (MsrImGuiWidgets.Button($"Inspect##tunInsp_{i}", MsrImGuiStyle.TonePrimary))
                        {
                            ctx.MsrVeSelection = new MsrVeTreeSelection
                            {
                                Kind = MsrVeNodeKind.SiteRoot,
                                SiteScopeId = ls.ScopeId,
                                ClusterName = string.Empty
                            };
                        }
                        ImGui.SameLine();
                    }

                    if (!ctx.ViewOnly && ls.Tunnel != null)
                    {
                        bool confirming = _confirm.IsPending(ConfirmUnlinkTunnelId) &&
                                          _pendingUnlinkFwA == ls.Tunnel.FirewallARefId &&
                                          _pendingUnlinkFwB == ls.Tunnel.FirewallBRefId;
                        if (confirming)
                        {
                            if (ctx.ControlButton($"Confirm?##tunConf_{i}", MsrImGuiStyle.ToneDanger))
                            {
                                ctx.Motherboard.SendUnlinkSiteTunnel(localAnchor, ls.Tunnel.FirewallARefId, ls.Tunnel.FirewallBRefId);
                                ClearConfirmations();
                                feedback.Show($"Unlinked tunnel with '{ls.SiteName}'.", 4.0f, MsrImGuiStyle.StatusWarn);
                                ctx.RequestRefresh();
                            }
                            ImGui.SameLine();
                            if (MsrImGuiWidgets.Button($"Keep##tunKeep_{i}", MsrImGuiStyle.ToneDark))
                                ClearConfirmations();
                        }
                        else if (ctx.ControlButton($"Unlink##tunUnl_{i}", MsrImGuiStyle.ToneDanger))
                        {
                            _pendingUnlinkFwA = ls.Tunnel.FirewallARefId;
                            _pendingUnlinkFwB = ls.Tunnel.FirewallBRefId;
                            _confirm.Arm(ConfirmUnlinkTunnelId, 6f);
                        }
                    }

                    ImGui.PopID();
                }

                ImGui.EndTable();
            }
        }

        private void DrawPolicyColumn(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot snap,
            MsrRack12U anchorRack,
            SiteSecuritySummary summary,
            ref MsrTimedBanner feedback)
        {
            if (!snap.HasFirewall)
            {
                MsrImGuiWidgets.InfoBox(
                    "VeAirGappedBox",
                    "No Hot-Swap Firewall & Mgmt Module installed on this site",
                    "Without a Firewall Module, this datacenter network has no Access PIN protection, cannot pair multi-site tunnels, cannot host Financial Trading or Black-Box Defense contracts, and does not broadcast wirelessly to Laptops.\n\n" +
                    "  1. Print a Hot-Swap Firewall & Mgmt Module in the Electronics Printer.\n" +
                    "  2. Plug it into a 1U Network Chassis bay.\n" +
                    "  3. Return to MSR-VE -> Network & SDN from a wired Desktop Computer.",
                    MsrImGuiStyle.StatusWarn,
                    badgeText: "AIR-GAPPED SITE",
                    drawFooter: summary.OpenChassisUnit != null ? (Action)(() =>
                    {
                        if (MsrImGuiWidgets.Button($"Inspect 1U Chassis ({summary.OpenChassisUnit.DisplayName}) ->##VeOpenCh", MsrImGuiStyle.ToneOrange))
                            ctx.InspectRack(summary.OpenChassisRack.ReferenceId, summary.OpenChassisUnit.ReferenceId);
                    }) : null);
                return;
            }

            MsrFirewallModuleItem fw = snap.PrimaryFirewall;
            if (fw == null)
            {
                MsrImGuiWidgets.SectionHeader("ACTIVE FIREWALL POLICY", "Offline UI Preview (mock firewall state)", MsrImGuiStyle.AccentCyan);
                MsrImGuiWidgets.KeyValueTable("##VePreviewSecSummary", 230f,
                    new MsrKeyValueRow("Network ID", snap.SecurityNetworkId, MsrImGuiStyle.TextPrimary),
                    new MsrKeyValueRow("PIN Protection", snap.HasPin ? "Enabled (Authenticated)" : "Disabled (Open Network)", snap.HasPin ? MsrImGuiStyle.StatusOk : MsrImGuiStyle.StatusWarn),
                    new MsrKeyValueRow("Wireless Mgmt (35 m)", snap.WirelessEnabled ? "Enabled" : "Disabled (Air-Gapped)", snap.WirelessEnabled ? MsrImGuiStyle.StatusOk : MsrImGuiStyle.TextMuted),
                    new MsrKeyValueRow("Stealth Mode (Hide ID)", snap.HideNetworkId ? "Hidden from scans" : "Visible in scans", MsrImGuiStyle.TextSecondary),
                    new MsrKeyValueRow("Security Tier", MsrHardwareSpecs.FormatSecurityLevelShort(snap.SecurityLevel), MsrImGuiStyle.AccentCyan));
                return;
            }
            if (_editFirewallId != fw.ReferenceId)
                LoadBufferFromFirewall(fw);

            if (!snap.PrimaryFirewallRackOnline)
            {
                MsrImGuiWidgets.InfoBox(
                    "VeFwStandbyWarn",
                    "Primary Firewall Host Rack is Standby / Offline",
                    "Wireless beacons and hardened perimeter checks are paused until the host rack is powered ON.",
                    MsrImGuiStyle.StatusWarn,
                    badgeText: "RACK STANDBY",
                    drawFooter: summary.PrimaryFwRack != null ? (Action)(() =>
                    {
                        if (MsrImGuiWidgets.Button($"Inspect {summary.PrimaryFwRack.DisplayName} ->##VeJumpFwRack", MsrImGuiStyle.ToneOrange))
                            ctx.InspectRack(summary.PrimaryFwRack.ReferenceId, summary.PrimaryFwUnit != null ? summary.PrimaryFwUnit.ReferenceId : 0L);
                    }) : null);
                ImGui.Spacing();
            }

            if (ctx.IsLaptop)
            {
                DrawLaptopReadOnlyView(ctx, fw, ref feedback);
                return;
            }

            DrawWiredAdminPolicyCard(ctx, snap, fw, summary, ref feedback);
            ImGui.Spacing();
            DrawSessionCredentialsCard(ctx, fw, summary, ref feedback);
        }

        private void DrawLaptopReadOnlyView(MsrConsoleContext ctx, MsrFirewallModuleItem fw, ref MsrTimedBanner feedback)
        {
            MsrImGuiWidgets.InfoBox(
                "VeLaptopReadOnlySec",
                "Security Policy Administration",
                "For multiplayer security, Firewall Network ID, PIN changes, wireless toggles, tunnel pairing, and token revocations can only be modified from a wired Desktop Computer.",
                MsrImGuiStyle.AccentCyan,
                badgeText: "READ-ONLY ON LAPTOP");

            ImGui.Spacing();
            MsrImGuiWidgets.SectionHeader("ACTIVE FIREWALL POLICY", "Live synced state", MsrImGuiStyle.AccentCyan);
            MsrImGuiWidgets.KeyValueTable("##VeLaptopSecSummary", 230f,
                new MsrKeyValueRow("Network ID", fw.MgmtNetworkId, MsrImGuiStyle.TextPrimary),
                new MsrKeyValueRow("PIN Protection", fw.HasPin ? "Enabled (Authenticated)" : "Disabled (Open Network)", fw.HasPin ? MsrImGuiStyle.StatusOk : MsrImGuiStyle.StatusWarn),
                new MsrKeyValueRow("Wireless Mgmt (35 m)", fw.WirelessEnabled ? "Enabled" : "Disabled (Direct Tap only)", fw.WirelessEnabled ? MsrImGuiStyle.StatusOk : MsrImGuiStyle.TextMuted),
                new MsrKeyValueRow("Stealth Mode (Hide ID)", fw.HideNetworkId ? "Hidden from scans" : "Visible in scans", MsrImGuiStyle.TextSecondary),
                new MsrKeyValueRow("Auth Token Epoch", $"#{fw.AuthEpoch}", MsrImGuiStyle.AccentCyan));

            ImGui.Spacing();
            int savedCnt = ctx.Motherboard != null ? ctx.Motherboard.SavedCredentialCount : 0;
            MsrTimedBanner localFeedback = feedback;
            MsrImGuiWidgets.FramedCard(
                "VeLaptopCredsCard",
                MsrImGuiStyle.CardBg,
                MsrImGuiStyle.Border,
                savedCnt > 0 ? MsrImGuiStyle.AccentOrange : MsrImGuiStyle.TextMuted,
                4f,
                padR =>
                {
                    MsrImGuiWidgets.Badge("LAPTOP CREDENTIALS", savedCnt > 0 ? MsrImGuiStyle.AccentOrange : MsrImGuiStyle.TextMuted);
                    ImGui.SameLine();
                    MsrImGuiWidgets.TextEllipsis(
                        MsrImGuiStyle.TextSecondary,
                        savedCnt > 0
                            ? $"{savedCnt} saved network PIN token(s) cached on this Laptop."
                            : "No saved PIN credentials stored on this Laptop.",
                        Mathf.Max(120f, ImGui.GetContentRegionAvail().x - padR));

                    if (savedCnt > 0)
                    {
                        ImGui.Spacing();
                        if (_confirm.IsPending(ConfirmForgetLaptopId))
                        {
                            if (MsrImGuiWidgets.Button("Confirm Forget All Saved PINs?##VeLapForgetConf", MsrImGuiStyle.ToneDanger))
                            {
                                _confirm.Clear();
                                ctx.Motherboard.ClearSavedCredentials();
                                localFeedback.Show("Cleared all saved PIN credentials from this Laptop.", 4.5f, MsrImGuiStyle.StatusWarn);
                                ctx.RequestRefresh();
                            }
                            ImGui.SameLine();
                            if (MsrImGuiWidgets.Button("Keep##VeLapForgetKeep", MsrImGuiStyle.ToneDark))
                                _confirm.Clear();
                        }
                        else if (MsrImGuiWidgets.Button("Forget Saved PINs on This Laptop##VeLapForgetBtn", MsrImGuiStyle.ToneDanger))
                        {
                            _confirm.Arm(ConfirmForgetLaptopId, 6f);
                        }
                    }
                });
            feedback = localFeedback;
        }

        private void DrawWiredAdminPolicyCard(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot snap,
            MsrFirewallModuleItem fw,
            SiteSecuritySummary summary,
            ref MsrTimedBanner feedback)
        {
            string cleanNetId = MsrFirewallModuleItem.SanitizeNetworkId(_editNetworkId);
            string cleanPin = MsrFirewallModuleItem.SanitizePin(_editPin);
            bool dirty = !string.Equals(cleanNetId, fw.MgmtNetworkId ?? string.Empty, StringComparison.Ordinal) ||
                         !string.Equals(cleanPin, fw.AccessPin ?? string.Empty, StringComparison.Ordinal) ||
                         _editWireless != fw.WirelessEnabled ||
                         _editHideId != fw.HideNetworkId;

            bool pendingHasPin = !string.IsNullOrEmpty(cleanPin);
            bool breaksBlackBox = summary.ActiveBlackBoxContracts > 0 && (!pendingHasPin || _editWireless);
            bool breaksFinancial = summary.ActiveFinancialContracts > 0 && !pendingHasPin;
            bool riskySave = breaksBlackBox || breaksFinancial;

            Vector4 stripeCol = riskySave ? MsrImGuiStyle.StatusErr
                              : dirty ? MsrImGuiStyle.StatusWarn
                              : MsrImGuiStyle.AccentOrange;
            MsrTimedBanner localFeedback = feedback;

            MsrImGuiWidgets.FramedCard(
                $"VeWiredAdminCard_{fw.ReferenceId}",
                MsrImGuiStyle.CardBg,
                MsrImGuiStyle.Border,
                stripeCol,
                4f,
                padR =>
                {
                    float availW = Mathf.Max(160f, ImGui.GetContentRegionAvail().x - padR);
                    string stateBadge = riskySave ? "CONTRACT RISK!" : (dirty ? "UNSAVED CHANGES" : "SYNCED");
                    Vector4 stateCol = riskySave ? MsrImGuiStyle.StatusErr : (dirty ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.StatusOk);

                    MsrImGuiWidgets.Badge("WIRED ADMIN", MsrImGuiStyle.AccentOrange);
                    ImGui.SameLine();
                    MsrImGuiWidgets.TextEllipsis(
                        MsrImGuiStyle.TextPrimary,
                        "Network Identity & Access Policy",
                        Mathf.Max(90f, availW - MsrImGuiWidgets.MeasureBadgeWidth("WIRED ADMIN") - MsrImGuiWidgets.MeasureBadgeWidth(stateBadge) - 24f));
                    ImGui.SameLine();
                    MsrImGuiWidgets.AlignRight(MsrImGuiWidgets.MeasureBadgeWidth(stateBadge) + padR, minGap: 6f);
                    MsrImGuiWidgets.Badge(stateBadge, stateCol);

                    ImGui.Spacing();
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, "Network ID (1-24 chars):");
                    ImGui.SetNextItemWidth(Mathf.Min(320f, availW));
                    ImGui.InputText("##VeSecNetId", ref _editNetworkId, 24);

                    ImGui.Spacing();
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, "Access PIN (up to 8 chars, required for Tunnels & Financial/Black-Box):");
                    ImGuiInputTextFlags pinFlags = ImGuiInputTextFlags.CharsNoBlank;
                    if (!_showPin) pinFlags |= ImGuiInputTextFlags.Password;
                    ImGui.SetNextItemWidth(Mathf.Min(195f, availW * 0.50f));
                    ImGui.InputText("##VeSecPin", ref _editPin, 8, pinFlags);
                    ImGui.SameLine();
                    ImGui.Checkbox("Show PIN##VeShowPin", ref _showPin);
                    ImGui.SameLine();
                    if (MsrImGuiWidgets.Button("Generate 4-Digit##VeGenPin", MsrImGuiStyle.ToneDark))
                    {
                        _editPin = UnityEngine.Random.Range(1000, 10000).ToString();
                        _showPin = true;
                    }

                    ImGui.Spacing();
                    ImGui.Checkbox("Enable Wireless Laptop Management (35 m range)##VeWifiChk", ref _editWireless);
                    if (!_editWireless)
                    {
                        ImGui.SameLine();
                        MsrImGuiWidgets.Badge(snap.IsBridgedAirGapBroken ? "BRIDGED LEAK" : "AIR-GAPPED",
                            snap.IsBridgedAirGapBroken ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.StatusOk);
                    }
                    ImGui.Checkbox("Hide Network ID (Stealth Mode)##VeStealthChk", ref _editHideId);

                    if (riskySave)
                    {
                        ImGui.Spacing();
                        string riskTxt = breaksBlackBox
                            ? $"WARNING: Breaks Hardened L2 Air-Gap required by {summary.ActiveBlackBoxContracts} Black-Box contract(s)!"
                            : $"WARNING: Clearing Access PIN breaks Financial PIN compliance for {summary.ActiveFinancialContracts} contract(s)!";
                        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + availW);
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.StatusErr, riskTxt);
                        ImGui.PopTextWrapPos();
                    }

                    ImGui.Spacing();
                    ImGui.Separator();
                    ImGui.Spacing();

                    if (riskySave && _confirm.IsPending(ConfirmRiskySaveId))
                    {
                        if (ctx.ControlButton("Confirm Risky Save?##VeRiskyConf", MsrImGuiStyle.ToneDanger))
                        {
                            _confirm.Clear();
                            CommitPolicy(ctx, fw, ref localFeedback);
                        }
                        ImGui.SameLine();
                        if (MsrImGuiWidgets.Button("Cancel##VeRiskyCanc", MsrImGuiStyle.ToneDark))
                            _confirm.Clear();
                    }
                    else
                    {
                        if (ctx.ControlButton(
                                dirty ? "Save Changes##VeSavePol" : "Save Policy##VeSavePol",
                                riskySave ? MsrImGuiStyle.ToneDanger : (dirty ? MsrImGuiStyle.ToneOk : MsrImGuiStyle.ToneDark)))
                        {
                            if (riskySave)
                            {
                                _confirm.Arm(ConfirmRiskySaveId, 6f);
                            }
                            else
                            {
                                _confirm.Clear();
                                CommitPolicy(ctx, fw, ref localFeedback);
                            }
                        }

                        if (dirty)
                        {
                            ImGui.SameLine();
                            if (MsrImGuiWidgets.Button("Revert##VeRevPol", MsrImGuiStyle.ToneDark))
                            {
                                _confirm.Clear();
                                LoadBufferFromFirewall(fw);
                                localFeedback.Show("Reverted unsaved policy edits.", 3.5f, MsrImGuiStyle.TextSecondary);
                            }
                        }
                    }
                });
            feedback = localFeedback;
        }

        private void DrawSessionCredentialsCard(
            MsrConsoleContext ctx,
            MsrFirewallModuleItem fw,
            SiteSecuritySummary summary,
            ref MsrTimedBanner feedback)
        {
            MsrTimedBanner localFeedback = feedback;
            MsrImGuiWidgets.FramedCard(
                $"VeSessionCredsCard_{fw.ReferenceId}",
                MsrImGuiStyle.CardBg,
                MsrImGuiStyle.Border,
                MsrImGuiStyle.AccentCyan,
                4f,
                padR =>
                {
                    float availW = Mathf.Max(160f, ImGui.GetContentRegionAvail().x - padR);
                    MsrImGuiWidgets.Badge("SESSION & TOKEN CONTROLS", MsrImGuiStyle.AccentCyan);
                    ImGui.SameLine();
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, $"Token Epoch #{fw.AuthEpoch}");
                    ImGui.Spacing();

                    ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + availW);
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary,
                        "Rotating the AuthEpoch revokes cached Laptop tokens AND paired remote tunnels using stale credentials until re-paired.");
                    ImGui.PopTextWrapPos();
                    ImGui.Spacing();

                    if (_confirm.IsPending(ConfirmRotatePinId))
                    {
                        if (ctx.ControlButton("Confirm Rotate PIN?##VeRotConf", MsrImGuiStyle.ToneOrange))
                        {
                            _confirm.Clear();
                            string freshPin = UnityEngine.Random.Range(1000, 10000).ToString();
                            _editPin = freshPin;
                            _showPin = true;
                            ctx.Motherboard.SendRevokeAllLaptops(fw, freshPin);
                            localFeedback.Show($"Rotated PIN to '{freshPin}' and revoked old sessions (Epoch #{fw.AuthEpoch}).", 5.0f, MsrImGuiStyle.StatusOk);
                            ctx.RequestRefresh();
                        }
                        ImGui.SameLine();
                        if (MsrImGuiWidgets.Button("Keep##VeRotKeep", MsrImGuiStyle.ToneDark))
                            _confirm.Clear();
                    }
                    else if (_confirm.IsPending(ConfirmRevokeLaptopsId))
                    {
                        if (ctx.ControlButton("Confirm Revoke All Sessions?##VeRevConf", MsrImGuiStyle.ToneDanger))
                        {
                            _confirm.Clear();
                            ctx.Motherboard.SendRevokeAllLaptops(fw, optionalNewPin: null);
                            localFeedback.Show($"Revoked all remembered Laptop sessions (Epoch #{fw.AuthEpoch}).", 4.5f, MsrImGuiStyle.StatusOk);
                            ctx.RequestRefresh();
                        }
                        ImGui.SameLine();
                        if (MsrImGuiWidgets.Button("Keep##VeRevKeep", MsrImGuiStyle.ToneDark))
                            _confirm.Clear();
                    }
                    else if (_confirm.IsPending(ConfirmClearPinId))
                    {
                        bool breaksAny = summary.ActiveBlackBoxContracts > 0 || summary.ActiveFinancialContracts > 0;
                        if (ctx.ControlButton(
                                breaksAny ? "Confirm Clear PIN (Breaks Contracts!)?##VeClrConf" : "Confirm Clear PIN?##VeClrConf",
                                MsrImGuiStyle.ToneDanger))
                        {
                            _confirm.Clear();
                            _editPin = string.Empty;
                            ctx.Motherboard.SendApplyFirewallConfig(fw, _editNetworkId, string.Empty, _editWireless, _editHideId, bumpEpoch: true);
                            localFeedback.Show("Cleared Access PIN — site is now open access.", 4.5f, MsrImGuiStyle.StatusWarn);
                            ctx.RequestRefresh();
                        }
                        ImGui.SameLine();
                        if (MsrImGuiWidgets.Button("Keep##VeClrKeep", MsrImGuiStyle.ToneDark))
                            _confirm.Clear();
                    }
                    else
                    {
                        if (ctx.ControlButton("Rotate PIN & Revoke##VeRotBtn", MsrImGuiStyle.ToneOrange))
                            _confirm.Arm(ConfirmRotatePinId, 6f);
                        ImGui.SameLine();
                        if (ctx.ControlButton("Revoke All Sessions##VeRevBtn", MsrImGuiStyle.ToneDanger))
                            _confirm.Arm(ConfirmRevokeLaptopsId, 6f);
                        if (fw.HasPin)
                        {
                            ImGui.SameLine();
                            if (ctx.ControlButton("Clear PIN##VeClrBtn", MsrImGuiStyle.ToneDark))
                                _confirm.Arm(ConfirmClearPinId, 6f);
                        }
                    }
                });
            feedback = localFeedback;
        }

        private void DrawHostingComplianceSection(MsrConsoleContext ctx, MsrNetworkSnapshot snap, SiteSecuritySummary summary)
        {
            MsrImGuiWidgets.BadgedSectionHeader(
                "HOSTING POLICY COMPLIANCE",
                "Site-wide contract security eligibility",
                snap.IsBridgedAirGapBroken ? "Air-Gap Broken" : MsrHardwareSpecs.FormatSecurityLevelShort(snap.SecurityLevel),
                snap.SecurityLevel == MsrSecurityLevel.HardenedBlackBox ? MsrImGuiStyle.StatusOk
                    : snap.IsBridgedAirGapBroken ? (summary.ActiveBlackBoxContracts > 0 ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.StatusWarn)
                    : snap.HasFirewall ? MsrImGuiStyle.AccentCyan
                    : MsrImGuiStyle.StatusWarn,
                null,
                MsrImGuiStyle.UnitNetwork,
                helpCtx: ctx,
                helpTopic: MsrGuideTopicId.NetFirewallsTunnels);
            ImGui.Spacing();

            bool fwOnline = snap.HasFirewall && snap.PrimaryFirewallRackOnline;
            bool finOk = fwOnline && snap.HasPin;
            bool bbOk = snap.SecurityLevel == MsrSecurityLevel.HardenedBlackBox;

            _complianceRows.Clear();
            _complianceRows.Add(MsrChecklistRow.Create(true, "OK", "Standard Hosting (6 Paths)", "No Firewall req.",
                fwOnline ? "Encrypted Perimeter active" : "Allowed on Air-Gapped net"));
            _complianceRows.Add(MsrChecklistRow.Create(finOk,
                finOk ? "OK" : (!snap.HasFirewall ? "NO FW" : !fwOnline ? "STANDBY" : "NO PIN"),
                "5. Financial Trading", "Firewall + PIN ON",
                finOk
                    ? (summary.ActiveFinancialContracts > 0 ? $"Compliant · {summary.ActiveFinancialContracts} active" : "Eligible")
                    : (summary.ActiveFinancialContracts > 0 ? $"BREACH RISK ({summary.ActiveFinancialContracts} active)" : "Enable Access PIN"),
                summary.ActiveFinancialContracts > 0 ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.StatusWarn));
            _complianceRows.Add(MsrChecklistRow.Create(bbOk,
                bbOk ? "OK" : (!snap.HasFirewall ? "NO FW" : !fwOnline ? "STANDBY" : snap.IsBridgedAirGapBroken ? "BRIDGED" : !snap.HasPin ? "NO PIN" : "WIFI ON"),
                "8. Black-Box Defense", "PIN ON + WiFi OFF",
                bbOk
                    ? (summary.ActiveBlackBoxContracts > 0 ? $"Hardened · {summary.ActiveBlackBoxContracts} active" : "Eligible")
                    : snap.IsBridgedAirGapBroken ? "Air-gap broken (bridged FW)" : (!snap.HasPin ? "Set PIN ON + WiFi OFF" : "Turn Wireless OFF"),
                summary.ActiveBlackBoxContracts > 0 ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.StatusWarn));

            MsrImGuiWidgets.StatusChecklistTable("##VeSecComplianceTbl", _complianceRows,
                requirementHeader: "Hosting Class", neededHeader: "Policy Required", actualHeader: "Live Status", widestBadgeHint: "STANDBY");
            ImGui.Spacing();
            if (MsrImGuiWidgets.Button("Active Contracts ->##VeSecAct", MsrImGuiStyle.ToneDark))
                ctx.OpenContracts(MsrContractsSubTab.Active);
            ImGui.SameLine();
            if (MsrImGuiWidgets.Button("Browse Offers ->##VeSecOff", MsrImGuiStyle.TonePrimary))
                ctx.OpenContracts(MsrContractsSubTab.Offers);
        }

        private static void DrawFirewallHardwareSection(MsrConsoleContext ctx, MsrNetworkSnapshot snap, SiteSecuritySummary summary)
        {
            MsrImGuiWidgets.SectionHeader($"FIREWALL HARDWARE ({snap.TotalFirewallModules})",
                snap.IsBridgedAirGapBroken
                    ? $"Air-gap broken · {summary.UnhardenedOnlineFirewallCount}/{summary.OnlineFirewallCount} online FW unhardened"
                    : $"{snap.TotalFirewallModules} module(s) detected on site",
                MsrImGuiStyle.UnitNetwork);
            ImGui.Spacing();

            if (snap.TotalFirewallModules == 0)
            {
                MsrImGuiWidgets.InfoBox("VeNoFwHwBox", "No Firewall Modules Installed",
                    "Mount a 1U Modular Network Chassis and plug in a Hot-Swap Firewall & Mgmt Module.",
                    MsrImGuiStyle.TextSecondary);
                return;
            }

            ImGuiStylePtr st = ImGui.GetStyle();
            float roleW = Mathf.Max(92f, MsrImGuiWidgets.MeasureBadgeWidth("SECONDARY") + st.CellPadding.x * 2f + 6f);
            float stateW = Mathf.Max(94f, MsrImGuiWidgets.MeasureBadgeWidth("UNSECURED") + st.CellPadding.x * 2f + 6f);
            float actW = MsrImGuiWidgets.MeasureButtonWidth("Inspect") + MsrImGuiWidgets.MeasureButtonWidth("Locate") + st.ItemSpacing.x + st.CellPadding.x * 2f + 12f;

            ImGuiTableFlags flags = ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.BordersOuter | ImGuiTableFlags.RowBg |
                                    ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.PadOuterX;
            if (ImGui.BeginTable("##VeSecFwHwTbl", 4, flags))
            {
                ImGui.TableSetupColumn("Role", ImGuiTableColumnFlags.WidthFixed, roleW);
                ImGui.TableSetupColumn("Rack & Chassis", ImGuiTableColumnFlags.WidthStretch, 1.4f);
                ImGui.TableSetupColumn("Status", ImGuiTableColumnFlags.WidthFixed, stateW);
                ImGui.TableSetupColumn("Actions", ImGuiTableColumnFlags.WidthFixed, actW);
                MsrKit.TableHeaders();

                long primaryId = snap.PrimaryFirewall != null ? snap.PrimaryFirewall.ReferenceId : 0L;
                float rH = Mathf.Ceil(MsrImGuiWidgets.FrameHeight + 8f);
                int idx = 0;

                for (int r = 0; r < snap.Racks.Count; r++)
                {
                    MsrRackSnapshot rack = snap.Racks[r];
                    for (int u = 0; u < rack.Units.Count; u++)
                    {
                        MsrUnitSnapshot unit = rack.Units[u];
                        if (unit.Kind != MsrUnitKind.Network1U || unit.FirewallCount <= 0) continue;

                        for (int sl = 0; sl < unit.Slots.Count; sl++)
                        {
                            MsrSlotSnapshot slot = unit.Slots[sl];
                            if (!slot.IsOccupied || slot.InstalledKind != MsrComponentKind.FirewallModule || slot.FirewallRef == null)
                                continue;

                            bool isPrimary = slot.FirewallRef.ReferenceId == primaryId;
                            bool online = rack.IsOnline && !rack.IsHalted;

                            ImGui.PushID($"vefwrow_{idx++}_{slot.FirewallRef.ReferenceId}");
                            ImGui.TableNextRow(ImGuiTableRowFlags.None, rH);

                            ImGui.TableSetColumnIndex(0);
                            MsrImGuiWidgets.Badge(isPrimary ? "PRIMARY" : online ? "SECONDARY" : "STANDBY",
                                isPrimary ? MsrImGuiStyle.StatusOk : online ? MsrImGuiStyle.AccentCyan : MsrImGuiStyle.TextMuted);

                            ImGui.TableSetColumnIndex(1);
                            MsrFirewallModuleItem fwRef = slot.FirewallRef;
                            string locTxt = $"{rack.DisplayName}  ·  {unit.DisplayName} ({slot.SlotLabel})  ·  PIN {(fwRef.HasPin ? "ON" : "OFF")} · WiFi {(fwRef.WirelessEnabled ? "ON" : "OFF")}";
                            MsrImGuiWidgets.TextEllipsis(isPrimary ? MsrImGuiStyle.TextPrimary : MsrImGuiStyle.TextSecondary, locTxt);

                            ImGui.TableSetColumnIndex(2);
                            bool fwHardened = fwRef.HasPin && !fwRef.WirelessEnabled;
                            if (!online)
                            {
                                (string rSt, Vector4 rCol) = MsrConsoleFormatters.GetRackStatus(rack);
                                MsrImGuiWidgets.Badge(rSt, rCol);
                            }
                            else if (snap.IsBridgedAirGapBroken && !fwHardened)
                            {
                                MsrImGuiWidgets.Badge("UNSECURED", summary.ActiveBlackBoxContracts > 0 ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.StatusWarn);
                            }
                            else
                            {
                                MsrImGuiWidgets.Badge(fwHardened ? "HARDENED" : "ONLINE", MsrImGuiStyle.StatusOk);
                            }

                            ImGui.TableSetColumnIndex(3);
                            if (MsrImGuiWidgets.Button("Inspect##VeFwInsp", MsrImGuiStyle.ToneDark))
                                ctx.InspectRack(rack.ReferenceId, unit.ReferenceId);
                            ImGui.SameLine();
                            MsrLocateButton.DrawUnitButton("VeFwLoc", rack, unit);

                            ImGui.PopID();
                        }
                    }
                }

                ImGui.EndTable();
            }
        }

        private static void DrawKpiStrip(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot snap,
            SiteSecuritySummary summary,
            MsrSiteNetworkConfig siteCfg,
            bool isLocalSite)
        {
            bool fwOnline = snap.HasFirewall && snap.PrimaryFirewallRackOnline;
            int vlanCount = siteCfg != null && siteCfg.Vlans.Count > 0 ? siteCfg.Vlans.Count : 1;
            int isolatedCount = 0;
            if (siteCfg != null)
            {
                for (int i = 0; i < siteCfg.Vlans.Count; i++)
                {
                    if (siteCfg.Vlans[i].TenancyMode == MsrVlanTenancyMode.SingleClientIsolated)
                        isolatedCount++;
                }
            }

            float liveWan = 0f;
            List<MsrActiveContract> contracts = MsrHypervisorEngine.GetContractsForSnapshot(snap);
            for (int i = 0; i < contracts.Count; i++)
            {
                liveWan += contracts[i].TotalLiveWanGbps;
                if (contracts[i].Phase == MsrContractPhase.Downloading || contracts[i].Phase == MsrContractPhase.Uploading)
                    liveWan += Math.Max(0f, contracts[i].LastTransferRateGBps) * 8f;
            }

            bool lanBad = snap.TotalLanMaxServers == 0 || snap.LanCapacityShortfall;
            Vector4 lanCol = lanBad ? MsrImGuiStyle.StatusErr
                           : snap.TotalLanMaxServers > 0 && snap.ManagedLanPorts >= snap.TotalLanMaxServers * 0.85f ? MsrImGuiStyle.StatusWarn
                           : MsrImGuiStyle.AccentCyan;
            string lanVal = snap.TotalLanMaxServers == 0
                ? "NO SWITCH"
                : $"{snap.ManagedLanPorts} / {snap.TotalLanMaxServers} ports";
            string lanSub = snap.TotalLanMaxServers == 0
                ? $"{snap.ManagedLanPorts} port(s) needed"
                : $"{MsrHardwareSpecs.FormatBandwidthGbps(snap.TotalLanFabricGbps)} · {snap.TotalLanModules} LAN mod";

            bool wanBad = snap.TotalWanBandwidthGbps < 0.01f || liveWan >= snap.TotalWanBandwidthGbps * 0.98f;
            Vector4 wanCol = wanBad ? MsrImGuiStyle.StatusErr
                           : liveWan >= snap.TotalWanBandwidthGbps * 0.80f ? MsrImGuiStyle.StatusWarn
                           : MsrImGuiStyle.StatusOk;
            string wanVal = snap.TotalWanBandwidthGbps > 0.01f
                ? $"{liveWan:F1} / {MsrHardwareSpecs.FormatBandwidthGbps(snap.TotalWanBandwidthGbps)}"
                : "NO UPLINK";
            string wanSub = snap.TotalWanModules > 0
                ? $"{snap.TotalWanModules} WAN mod{(snap.TotalWanModules == 1 ? "" : "s")} · {snap.BestWanLatencyMs} ms ping"
                : "Install WAN Uplink module";

            string levelVal = snap.IsBridgedAirGapBroken ? "Air-Gap Broken" : MsrHardwareSpecs.FormatSecurityLevelShort(snap.SecurityLevel);
            Vector4 levelCol = snap.SecurityLevel == MsrSecurityLevel.HardenedBlackBox ? MsrImGuiStyle.StatusOk
                             : snap.IsBridgedAirGapBroken ? MsrImGuiStyle.StatusErr
                             : (fwOnline && snap.HasPin) ? MsrImGuiStyle.AccentCyan
                             : MsrImGuiStyle.StatusWarn;
            string levelSub = snap.IsBridgedAirGapBroken
                ? $"{summary.UnhardenedOnlineFirewallCount} bridged FW unhardened"
                : !snap.HasFirewall ? "No Firewall Module"
                : $"PIN {(snap.HasPin ? "ON" : "OFF")} · WiFi {(snap.WirelessEnabled ? "ON" : "OFF")}";

            int tunCount = isLocalSite ? ctx.LinkedSites.Count : 0;
            string sdnVal = tunCount > 0
                ? $"{vlanCount} VLAN{(vlanCount == 1 ? "" : "s")} · {tunCount} Tun"
                : $"{vlanCount} Site VLAN{(vlanCount == 1 ? "" : "s")}";
            string sdnSub = isolatedCount > 0
                ? $"{isolatedCount} Isolated · {(snap.SdnDiagnostics.HasBridgedFault ? "BRIDGED!" : "SDN OK")}"
                : (snap.SdnDiagnostics.HasBridgedFault ? "BRIDGED FAULT!" : "Shared site switching");
            Vector4 sdnCol = snap.SdnDiagnostics.HasBridgedFault ? MsrImGuiStyle.StatusErr
                           : vlanCount > 1 ? MsrImGuiStyle.AccentCyan
                           : MsrImGuiStyle.TextPrimary;

            MsrImGuiWidgets.KpiStrip(
                new MsrKpiItem("LAN SWITCH FABRIC", lanVal, lanSub, lanCol),
                new MsrKpiItem("WAN UPLINKS", wanVal, wanSub, wanCol),
                new MsrKpiItem("FIREWALL PERIMETER", levelVal, levelSub, levelCol),
                new MsrKpiItem("VLANs & TUNNELS", sdnVal, sdnSub, sdnCol));
        }

        private void HardenAllOnlineFirewalls(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot snap,
            MsrFirewallModuleItem primaryFw,
            ref MsrTimedBanner feedback)
        {
            string sharedPin = (primaryFw != null && primaryFw.HasPin) ? primaryFw.AccessPin : null;
            if (string.IsNullOrEmpty(sharedPin))
            {
                for (int i = 0; i < snap.InstalledFirewalls.Count; i++)
                {
                    MsrFirewallModuleItem cand = snap.InstalledFirewalls[i];
                    if (cand != null && !cand.IsBeingDestroyed && cand.IsSeatedInOnlineRack(out _) && cand.HasPin)
                    {
                        sharedPin = cand.AccessPin;
                        break;
                    }
                }
            }
            if (string.IsNullOrEmpty(sharedPin)) return;

            int hardenedCount = 0;
            for (int i = 0; i < snap.InstalledFirewalls.Count; i++)
            {
                MsrFirewallModuleItem cand = snap.InstalledFirewalls[i];
                if (cand == null || cand.IsBeingDestroyed || !cand.IsSeatedInOnlineRack(out _)) continue;
                if (cand.HasPin && !cand.WirelessEnabled) continue;

                string pinToUse = cand.HasPin ? cand.AccessPin : sharedPin;
                ctx.Motherboard.SendApplyFirewallConfig(cand, cand.MgmtNetworkId, pinToUse, wirelessEnabled: false, cand.HideNetworkId, bumpEpoch: false);
                if (primaryFw != null && cand.ReferenceId == primaryFw.ReferenceId)
                {
                    _editPin = pinToUse;
                    _editWireless = false;
                }
                hardenedCount++;
            }

            if (hardenedCount > 0)
            {
                _confirm.Clear();
                feedback.Show($"Hardened {hardenedCount} online Firewall module(s) (PIN ON + WiFi OFF).", 4.5f, MsrImGuiStyle.StatusOk);
                ctx.RequestRefresh();
            }
        }

        private void CommitPolicy(MsrConsoleContext ctx, MsrFirewallModuleItem fw, ref MsrTimedBanner feedback)
        {
            ctx.Motherboard.SendApplyFirewallConfig(fw, _editNetworkId, _editPin, _editWireless, _editHideId, bumpEpoch: false);
            _editNetworkId = MsrFirewallModuleItem.SanitizeNetworkId(_editNetworkId);
            _editPin = MsrFirewallModuleItem.SanitizePin(_editPin);
            feedback.Show("Security policy saved to Firewall Module.", 4.5f, MsrImGuiStyle.StatusOk);
            ctx.RequestRefresh();
        }

        private void LoadBufferFromFirewall(MsrFirewallModuleItem fw)
        {
            _editFirewallId = fw.ReferenceId;
            _editNetworkId = fw.MgmtNetworkId ?? MsrFirewallModuleItem.DefaultNetworkId;
            _editPin = fw.AccessPin ?? string.Empty;
            _editWireless = fw.WirelessEnabled;
            _editHideId = fw.HideNetworkId;
        }

        private static SiteSecuritySummary BuildSummary(MsrNetworkSnapshot snap)
        {
            var s = new SiteSecuritySummary();
            List<MsrActiveContract> contracts = MsrHypervisorEngine.GetContractsForSnapshot(snap);
            for (int i = 0; i < contracts.Count; i++)
            {
                if (contracts[i].RequiresPinFirewall) s.ActiveFinancialContracts++;
                if (contracts[i].RequiresBlackBoxL2) s.ActiveBlackBoxContracts++;
            }

            long primaryId = snap.PrimaryFirewall != null ? snap.PrimaryFirewall.ReferenceId : 0L;
            for (int r = 0; r < snap.Racks.Count; r++)
            {
                MsrRackSnapshot rack = snap.Racks[r];
                for (int u = 0; u < rack.Units.Count; u++)
                {
                    MsrUnitSnapshot unit = rack.Units[u];
                    if (unit.Kind != MsrUnitKind.Network1U) continue;
                    s.NetworkChassisCount++;
                    bool hasEmpty = false;
                    for (int sl = 0; sl < unit.Slots.Count; sl++)
                    {
                        MsrSlotSnapshot slot = unit.Slots[sl];
                        if (!slot.IsOccupied)
                        {
                            hasEmpty = true;
                        }
                        else if (slot.InstalledKind == MsrComponentKind.FirewallModule)
                        {
                            if (slot.FirewallRef != null)
                            {
                                if (rack.IsOnline && !rack.IsHalted)
                                {
                                    s.OnlineFirewallCount++;
                                    if (!slot.FirewallRef.HasPin || slot.FirewallRef.WirelessEnabled)
                                        s.UnhardenedOnlineFirewallCount++;
                                    if (slot.FirewallRef.WirelessEnabled)
                                        s.WirelessOnlineFirewallCount++;
                                }
                                if (primaryId != 0L && slot.FirewallRef.ReferenceId == primaryId)
                                {
                                    s.PrimaryFwRack = rack;
                                    s.PrimaryFwUnit = unit;
                                }
                            }
                            else if (snap.HasFirewall)
                            {
                                if (rack.IsOnline && !rack.IsHalted)
                                {
                                    s.OnlineFirewallCount++;
                                    if (!snap.HasPin || snap.WirelessEnabled)
                                        s.UnhardenedOnlineFirewallCount++;
                                    if (snap.WirelessEnabled)
                                        s.WirelessOnlineFirewallCount++;
                                }
                                if (s.PrimaryFwRack == null)
                                {
                                    s.PrimaryFwRack = rack;
                                    s.PrimaryFwUnit = unit;
                                }
                            }
                        }
                    }
                    if (hasEmpty && s.OpenChassisUnit == null)
                    {
                        s.OpenChassisRack = rack;
                        s.OpenChassisUnit = unit;
                    }
                }
            }
            return s;
        }

        private static (string text, Vector4 color) FormatTunnelBadge(MsrTunnelStatus st)
        {
            switch (st)
            {
                case MsrTunnelStatus.UpHardenedL2:          return ("L2 HARDENED", MsrImGuiStyle.StatusOk);
                case MsrTunnelStatus.UpEncryptedL1:         return ("L1 ENCRYPTED", MsrImGuiStyle.AccentCyan);
                case MsrTunnelStatus.BlockedSecurityMismatch: return ("BLOCKED: MISMATCH", MsrImGuiStyle.StatusErr);
                case MsrTunnelStatus.InvalidatedAuthEpoch:  return ("PIN REVOKED", MsrImGuiStyle.StatusErr);
                default:                                    return ("PAUSED", MsrImGuiStyle.StatusWarn);
            }
        }
    }
}
