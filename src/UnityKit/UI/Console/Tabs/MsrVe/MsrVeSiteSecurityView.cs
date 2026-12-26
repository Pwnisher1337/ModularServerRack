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
            public int SharedActiveFinancialContracts;
            public int SharedActiveBlackBoxContracts;
            public int NetworkChassisCount;
            public int OnlineFirewallCount;
            public int UnhardenedOnlineFirewallCount;
            public int WirelessOnlineFirewallCount;
            public MsrRackSnapshot PrimaryFwRack;
            public MsrUnitSnapshot PrimaryFwUnit;
            public MsrRackSnapshot OpenChassisRack;
            public MsrUnitSnapshot OpenChassisUnit;
        }

        private long _selectedFirewallId;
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
        private readonly MsrVeNetworkFabricView _networkFabricView = new MsrVeNetworkFabricView();
        private MsrInlineConfirmState _confirm;

        public void Reset(MsrConsoleContext ctx)
        {
            _selectedFirewallId = 0L;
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
            IMsrFirewallEndpoint fw = ResolveEditableFirewall(snap);
            if (fw == null)
            {
                _editFirewallId = 0L;
                _editSiteScopeId = 0L;
                _editSiteName = string.Empty;
                _editSiteLoadedName = string.Empty;
                return;
            }
            if (_editFirewallId != fw.FirewallRefId)
                LoadBufferFromFirewall(fw);
        }

        private IMsrFirewallEndpoint ResolveEditableFirewall(MsrNetworkSnapshot snap)
        {
            if (snap == null) return null;
            if (_selectedFirewallId != 0L)
            {
                for (int i = 0; i < snap.InstalledFirewallAppliances.Count; i++)
                {
                    MsrFirewallAppliance app = snap.InstalledFirewallAppliances[i];
                    if (app != null && !app.IsBeingDestroyed && app.ReferenceId == _selectedFirewallId)
                        return app;
                }
                for (int i = 0; i < snap.InstalledFirewalls.Count; i++)
                {
                    MsrFirewallModuleItem mod = snap.InstalledFirewalls[i];
                    if (mod != null && !mod.IsBeingDestroyed && mod.ReferenceId == _selectedFirewallId)
                        return mod;
                }
                _selectedFirewallId = 0L;
            }
            IMsrFirewallEndpoint prim = snap.PrimaryFirewallEndpoint ?? snap.PrimaryFirewall;
            if (prim != null) return prim;
            // Dedicated-only sites (0 Shared Firewalls) still expose their Dedicated Firewall Appliances for policy editing
            for (int i = 0; i < snap.InstalledFirewallAppliances.Count; i++)
            {
                MsrFirewallAppliance app = snap.InstalledFirewallAppliances[i];
                if (app != null && !app.IsBeingDestroyed)
                    return app;
            }
            return null;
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

            DrawEnterprisePipelineStrip(ctx, snap, summary, siteCfg, isLocalSite);
            ImGui.Spacing();

            if (snap.LiveEnterpriseFabric != null && snap.LiveEnterpriseFabric.IsLegacyStarterOnlySite)
            {
                MsrImGuiWidgets.InfoBox(
                    "VeStarterLegacyBanner",
                    "Legacy / Starter Network Wing (1U Starter Network Chassis)",
                    "Starter Chassis supports T1 Shared contracts indefinitely and keeps pre-overhaul active T2–T4 contracts alive under Legacy Grace. " +
                    "Deploy enterprise appliances (1U Access Switch, 1U WAN Edge Router, 1U Firewall Appliance, and 2U Core Switch on multi-switch sites) to accept new T2–T4 or VIP Dedicated-Firewall contracts.",
                    MsrImGuiStyle.AccentOrange,
                    badgeText: "STARTER / LEGACY");
                ImGui.Spacing();
            }

            if (snap.SdnDiagnostics.IsBridgedAirGapBroken ||
                snap.SdnDiagnostics.HasConflictingNetworkIds ||
                snap.SdnDiagnostics.HasUnexpectedMultipleFirewalls)
            {
                DrawBridgedSdnDiagnosticsBanner(ctx, snap, summary, ref feedback);
                ImGui.Spacing();
            }

            // Sub-Tab Selector Bar (VLANs | Satellites | Firewalls | Core & Access | Multi-Site Tunnels)
            MsrSiteNetworkSubTab activeSub = ctx.SiteNetworkSubTab;
            if (!isLocalSite && activeSub == MsrSiteNetworkSubTab.MultiSiteTunnels)
            {
                activeSub = MsrSiteNetworkSubTab.VlansAndTraffic;
                ctx.SiteNetworkSubTab = activeSub;
            }

            MsrNav.SubTabsBegin("##VeNetSubTabs");
            if (MsrNav.SubTab($"VLANs & Traffic ({vlanCount})##VeNetSubVlan", activeSub == MsrSiteNetworkSubTab.VlansAndTraffic))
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
                ? $"Satellites (!{satSum.LockedDishes}/{satSum.ClaimedDishes})##VeNetSubSat"
                : $"Satellites ({satSum.LockedDishes}/{satSum.ClaimedDishes})##VeNetSubSat";
            if (MsrNav.SubTab(satLbl, activeSub == MsrSiteNetworkSubTab.SatelliteUplinks))
            {
                ctx.SiteNetworkSubTab = MsrSiteNetworkSubTab.SatelliteUplinks;
                ctx.FocusSiteTunnels = false;
                activeSub = MsrSiteNetworkSubTab.SatelliteUplinks;
            }
            ImGui.SameLine();
            bool fwSat = snap.LiveEnterpriseFabric != null && snap.LiveEnterpriseFabric.Firewall.SharedInspectionSaturated;
            string fwLbl = snap.IsBridgedAirGapBroken ? "Firewalls (!FAULT)##VeNetSubFw"
                         : fwSat ? "Firewalls (!SAT)##VeNetSubFw"
                         : "Firewalls & Security##VeNetSubFw";
            if (MsrNav.SubTab(fwLbl, activeSub == MsrSiteNetworkSubTab.FirewallAndSecurity))
            {
                ctx.SiteNetworkSubTab = MsrSiteNetworkSubTab.FirewallAndSecurity;
                ctx.FocusSiteTunnels = false;
                activeSub = MsrSiteNetworkSubTab.FirewallAndSecurity;
            }
            ImGui.SameLine();
            MsrSiteEnterpriseFabric fabTab = snap.LiveEnterpriseFabric;
            bool switchFault = fabTab != null && (fabTab.Core.CoreRequiredMissing || fabTab.Core.TrunkShortfall || fabTab.Access.AnyPortShortfall || fabTab.Core.BackplaneSaturated || fabTab.Access.AnyUplinkSaturated);
            string swLbl = switchFault ? "WAN, Core & Access (!FAULT)##VeNetSubSw" : "WAN, Core & Access##VeNetSubSw";
            if (MsrNav.SubTab(swLbl, activeSub == MsrSiteNetworkSubTab.CoreAndAccess))
            {
                ctx.SiteNetworkSubTab = MsrSiteNetworkSubTab.CoreAndAccess;
                ctx.FocusSiteTunnels = false;
                activeSub = MsrSiteNetworkSubTab.CoreAndAccess;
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

            if (activeSub == MsrSiteNetworkSubTab.CoreAndAccess)
            {
                _networkFabricView.Draw(ctx, snap, anchorRack, ref feedback);
                return;
            }

            if (activeSub == MsrSiteNetworkSubTab.MultiSiteTunnels && isLocalSite)
            {
                DrawMultiSiteTunnelsSection(ctx, snap, anchorRack, ref feedback);
                return;
            }

            // Firewall & Security sub-tab: Top 2-Column Policy & Compliance + Full-Width Firewall Hardware Table
            float availW = ImGui.GetContentRegionAvail().x;
            if (availW >= 820f)
            {
                float gap = ImGui.GetStyle().ItemSpacing.x;
                float leftW = Mathf.Floor((availW - gap) * 0.46f);
                float rightW = Mathf.Max(200f, availW - leftW - gap);

                ImGuiTableFlags splitFlags = ImGuiTableFlags.None;
                if (ImGui.BeginTable("##VeSecTopSplit", 2, splitFlags))
                {
                    ImGui.TableSetupColumn("##LeftPol", ImGuiTableColumnFlags.WidthFixed, leftW);
                    ImGui.TableSetupColumn("##RightComp", ImGuiTableColumnFlags.WidthFixed, rightW);
                    ImGui.TableNextRow();
                    ImGui.TableSetColumnIndex(0);
                    DrawPolicyColumn(ctx, snap, anchorRack, summary, ref feedback);
                    ImGui.TableSetColumnIndex(1);
                    DrawFirewallThroughputHaCard(snap);
                    ImGui.Spacing();
                    DrawHostingComplianceSection(ctx, snap, summary);
                    ImGui.EndTable();
                }
            }
            else
            {
                DrawPolicyColumn(ctx, snap, anchorRack, summary, ref feedback);
                ImGui.Spacing();
                DrawFirewallThroughputHaCard(snap);
                ImGui.Spacing();
                DrawHostingComplianceSection(ctx, snap, summary);
            }

            ImGui.Spacing();
            DrawFirewallHardwareSection(ctx, snap, summary, ref feedback);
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
                    IMsrFirewallEndpoint primFw = snap.PrimaryFirewallEndpoint ?? snap.PrimaryFirewall;
                    if (!ctx.IsLaptop && !ctx.ViewOnly && snap.IsBridgedAirGapBroken && primFw != null)
                    {
                        if (ctx.ControlButton("Harden All Shared Firewalls (PIN + WiFi OFF)##SdnHardenAll", MsrImGuiStyle.ToneOrange))
                            HardenAllOnlineFirewalls(ctx, snap, primFw, ref localFeedback);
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
                        IMsrFirewallEndpoint localPrimaryFw = localSnap.PrimaryFirewallEndpoint ?? localSnap.PrimaryFirewall;
                        if (targetFwId == 0L && _manualStealthEntry && !string.IsNullOrWhiteSpace(_pairNetworkId))
                        {
                            string cleanStealth = MsrFirewallModuleItem.SanitizeNetworkId(_pairNetworkId);
                            foreach (MsrFirewallAppliance appCand in MsrFirewallAppliance.ActiveAppliances)
                            {
                                if (appCand != null && !appCand.IsBeingDestroyed && !appCand.IsDedicated &&
                                    string.Equals(appCand.MgmtNetworkId, cleanStealth, StringComparison.OrdinalIgnoreCase) &&
                                    (localPrimaryFw == null || appCand.ReferenceId != localPrimaryFw.FirewallRefId))
                                {
                                    targetFwId = appCand.ReferenceId;
                                    break;
                                }
                            }
                            if (targetFwId == 0L)
                            {
                                foreach (MsrFirewallModuleItem fwCand in MsrFirewallModuleItem.ActiveModules)
                                {
                                    if (fwCand != null && !fwCand.IsBeingDestroyed &&
                                        fwCand.IsFirewallOnline(out _) &&
                                        string.Equals(fwCand.MgmtNetworkId, cleanStealth, StringComparison.OrdinalIgnoreCase) &&
                                        (localPrimaryFw == null || fwCand.ReferenceId != localPrimaryFw.FirewallRefId))
                                    {
                                        targetFwId = fwCand.ReferenceId;
                                        break;
                                    }
                                }
                            }
                        }

                        bool canSendPair = !ctx.ViewOnly && targetFwId != 0L && !string.IsNullOrEmpty(_pairPin);
                        if (ctx.ControlButton("Establish Tunnel##VePairBtn", MsrImGuiStyle.ToneOrange, disabled: !canSendPair))
                        {
                            IMsrFirewallEndpoint remoteFw = MsrSiteTunnelService.FindActiveEndpoint(targetFwId);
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
            IMsrFirewallEndpoint fw = ResolveEditableFirewall(snap);
            if (!snap.HasFirewall && fw == null)
            {
                MsrImGuiWidgets.InfoBox(
                    "VeAirGappedBox",
                    "No Firewall Appliance or Module installed on this site",
                    "Without a Firewall, this datacenter network has no Access PIN protection, cannot pair multi-site tunnels, cannot host Financial Trading or Black-Box Defense contracts, and does not broadcast wirelessly to Laptops.\n\n" +
                    "  1. Mount a 1U Firewall Appliance (or 1U Starter Network Chassis) with a Firewall / Crypto Module (T1–T4).\n" +
                    "  2. Power on the host 12U Server Rack.\n" +
                    "  3. Return to MSR-VE -> Network & SDN from a wired Desktop Computer.",
                    MsrImGuiStyle.StatusWarn,
                    badgeText: "AIR-GAPPED SITE",
                    drawFooter: summary.OpenChassisUnit != null ? (Action)(() =>
                    {
                        if (MsrImGuiWidgets.Button($"Inspect Chassis ({summary.OpenChassisUnit.DisplayName}) ->##VeOpenCh", MsrImGuiStyle.ToneOrange))
                            ctx.InspectRack(summary.OpenChassisRack.ReferenceId, summary.OpenChassisUnit.ReferenceId);
                    }) : null);
                return;
            }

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
            if (_editFirewallId != fw.FirewallRefId)
                LoadBufferFromFirewall(fw);

            bool fwOnline = fw.IsFirewallOnline(out _);
            if (!fwOnline)
            {
                MsrImGuiWidgets.InfoBox(
                    "VeFwStandbyWarn",
                    $"Selected Firewall ({fw.FirewallDisplayName}) is Standby / Unpopulated",
                    "Power on the host rack and ensure at least one Firewall / Crypto Module (T1–T4) is slotted.",
                    MsrImGuiStyle.StatusWarn,
                    badgeText: "OFFLINE / EMPTY",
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

        private void DrawLaptopReadOnlyView(MsrConsoleContext ctx, IMsrFirewallEndpoint fw, ref MsrTimedBanner feedback)
        {
            MsrImGuiWidgets.InfoBox(
                "VeLaptopReadOnlySec",
                "Security Policy Administration",
                "For multiplayer security, Firewall Network ID, PIN changes, wireless toggles, tunnel pairing, and token revocations can only be modified from a wired Desktop Computer.",
                MsrImGuiStyle.AccentCyan,
                badgeText: "READ-ONLY ON LAPTOP");

            ImGui.Spacing();
            MsrImGuiWidgets.SectionHeader("ACTIVE FIREWALL POLICY", fw.IsDedicatedEnclave ? "Dedicated Enclave (Read-Only)" : "Live synced state", MsrImGuiStyle.AccentCyan);
            MsrImGuiWidgets.KeyValueTable("##VeLaptopSecSummary", 230f,
                new MsrKeyValueRow("Endpoint", $"{fw.FirewallDisplayName} ({(fw.IsDedicatedEnclave ? "Dedicated" : "Shared")})", MsrImGuiStyle.TextPrimary),
                new MsrKeyValueRow("Network ID", fw.MgmtNetworkId, MsrImGuiStyle.TextPrimary),
                new MsrKeyValueRow("PIN Protection", fw.HasPin ? "Enabled (Authenticated)" : "Disabled (Open Network)", fw.HasPin ? MsrImGuiStyle.StatusOk : MsrImGuiStyle.StatusWarn),
                new MsrKeyValueRow("Wireless Mgmt (35 m)", fw.WirelessEnabled ? "Enabled" : "Disabled (Air-Gapped)", fw.WirelessEnabled ? MsrImGuiStyle.StatusOk : MsrImGuiStyle.TextMuted),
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
            IMsrFirewallEndpoint fw,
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
            bool isDedicated = fw.IsDedicatedEnclave;
            bool breaksBlackBox = false;
            bool breaksFinancial = false;
            if (isDedicated)
            {
                if (fw.BoundContractId > 0)
                {
                    MsrActiveContract boundCon = MsrHypervisorContext.FindActiveContract(fw.BoundContractId);
                    if (boundCon != null)
                    {
                        breaksBlackBox = boundCon.RequiresBlackBoxL2 && (!pendingHasPin || _editWireless);
                        breaksFinancial = boundCon.RequiresPinFirewall && !pendingHasPin;
                    }
                }
            }
            else
            {
                breaksBlackBox = summary.SharedActiveBlackBoxContracts > 0 && (!pendingHasPin || _editWireless);
                breaksFinancial = summary.SharedActiveFinancialContracts > 0 && !pendingHasPin;
            }
            bool riskySave = breaksBlackBox || breaksFinancial;

            Vector4 stripeCol = riskySave ? MsrImGuiStyle.StatusErr
                              : isDedicated ? MsrImGuiStyle.GetTierVec(4)
                              : dirty ? MsrImGuiStyle.StatusWarn
                              : MsrImGuiStyle.AccentOrange;
            MsrTimedBanner localFeedback = feedback;

            MsrImGuiWidgets.FramedCard(
                $"VeWiredAdminCard_{fw.FirewallRefId}",
                MsrImGuiStyle.CardBg,
                MsrImGuiStyle.Border,
                stripeCol,
                4f,
                padR =>
                {
                    float availW = Mathf.Max(160f, ImGui.GetContentRegionAvail().x - padR);
                    string roleBadge = isDedicated ? "DEDICATED ENCLAVE" : "SHARED POLICY";
                    Vector4 roleCol = isDedicated ? MsrImGuiStyle.GetTierVec(4) : MsrImGuiStyle.AccentOrange;
                    string stateBadge = riskySave ? "CONTRACT RISK!" : (dirty ? "UNSAVED CHANGES" : "SYNCED");
                    Vector4 stateCol = riskySave ? MsrImGuiStyle.StatusErr : (dirty ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.StatusOk);

                    MsrImGuiWidgets.Badge(roleBadge, roleCol);
                    ImGui.SameLine();
                    MsrImGuiWidgets.TextEllipsis(
                        MsrImGuiStyle.TextPrimary,
                        fw.FirewallDisplayName,
                        Mathf.Max(90f, availW - MsrImGuiWidgets.MeasureBadgeWidth(roleBadge) - MsrImGuiWidgets.MeasureBadgeWidth(stateBadge) - 24f));
                    ImGui.SameLine();
                    MsrImGuiWidgets.AlignRight(MsrImGuiWidgets.MeasureBadgeWidth(stateBadge) + padR, minGap: 6f);
                    MsrImGuiWidgets.Badge(stateBadge, stateCol);

                    if (isDedicated)
                    {
                        ImGui.Spacing();
                        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + availW);
                        MsrImGuiWidgets.TextColored(
                            MsrImGuiStyle.AccentCyan,
                            "Per-Enclave Black-Box L2: Setting PIN ON + Wireless OFF here satisfies Black-Box L2 for this enclave's contract without disabling Wireless Laptop access on Shared Firewalls!");
                        ImGui.PopTextWrapPos();
                    }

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
                    ImGui.Checkbox(
                        isDedicated ? "Enable Wireless Radio (OFF required for Black-Box L2)##VeWifiChk"
                                    : "Enable Wireless Laptop Management (35 m range)##VeWifiChk",
                        ref _editWireless);
                    if (!_editWireless)
                    {
                        ImGui.SameLine();
                        bool leak = !isDedicated && snap.IsBridgedAirGapBroken;
                        MsrImGuiWidgets.Badge(leak ? "BRIDGED LEAK" : "AIR-GAPPED L2",
                            leak ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.StatusOk);
                    }
                    if (!isDedicated)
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
            IMsrFirewallEndpoint fw,
            SiteSecuritySummary summary,
            ref MsrTimedBanner feedback)
        {
            MsrTimedBanner localFeedback = feedback;
            MsrImGuiWidgets.FramedCard(
                $"VeSessionCredsCard_{fw.FirewallRefId}",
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
                            ctx.Motherboard.SendApplyFirewallEndpointConfig(fw, _editNetworkId, string.Empty, _editWireless, _editHideId, bumpEpoch: true);
                            localFeedback.Show("Cleared Access PIN — endpoint is now open access.", 4.5f, MsrImGuiStyle.StatusWarn);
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

        private static void DrawFirewallThroughputHaCard(MsrNetworkSnapshot snap)
        {
            MsrSiteEnterpriseFabric fab = snap.LiveEnterpriseFabric;
            if (fab == null || (fab.Firewall.OnlineSharedFirewalls == 0 && fab.Firewall.OnlineDedicatedFirewalls == 0))
                return;

            MsrFirewallFabricSummary fwSum = fab.Firewall;
            Vector4 stripeCol = MsrVeNetworkFabricView.GetStageColor(fwSum.Health);
            string haBadge = fwSum.SharedFirewallHaActive ? "SHARED HA PAIR"
                           : fwSum.SharedFirewallSpof ? "SHARED SPOF"
                           : fwSum.OnlineSharedFirewalls > 0 ? "SAME-RACK FWs"
                           : "DEDICATED ONLY";
            Vector4 haCol = fwSum.SharedFirewallHaActive ? MsrImGuiStyle.StatusOk
                          : fwSum.SharedFirewallSpof ? MsrImGuiStyle.StatusWarn
                          : MsrImGuiStyle.AccentCyan;

            MsrImGuiWidgets.FramedCard(
                "VeFwThroughputHaCard",
                MsrImGuiStyle.CardBg,
                MsrImGuiStyle.Border,
                stripeCol,
                4f,
                padR =>
                {
                    float availW = Mathf.Max(180f, ImGui.GetContentRegionAvail().x - padR);
                    MsrImGuiWidgets.Badge("LAYER 3 · INSPECTION & HA", stripeCol);
                    ImGui.SameLine(0f, 6f);
                    MsrImGuiWidgets.Badge(haBadge, haCol);
                    ImGui.Spacing();

                    if (fwSum.OnlineSharedFirewalls > 0)
                    {
                        float utilPct = fwSum.SharedUtilization01 * 100f;
                        string latTag = fwSum.SharedInspectionLatencyMs > 0.1f ? $" · +{fwSum.SharedInspectionLatencyMs:F1} ms" : " · 0.0 ms";
                        string thrTag = fwSum.SharedInspectionSaturated ? $" · THROTTLED ({fwSum.SharedWanThrottleScale * 100f:F0}%)" : string.Empty;
                        MsrImGuiWidgets.UsageBar(
                            fwSum.SharedUtilization01,
                            $"Shared: {fwSum.SharedLiveLoadGbps:F1} / {MsrHardwareSpecs.FormatBandwidthGbps(fwSum.SharedInspectedGbps)} ({utilPct:F0}%){latTag}{thrTag}",
                            stripeCol,
                            height: 0f,
                            rightInset: padR);
                        ImGui.Spacing();
                    }

                    string dedStr = fwSum.OnlineDedicatedFirewalls > 0
                        ? $"Dedicated Enclaves: {fwSum.OnlineDedicatedFirewalls} online ({fwSum.IdleDedicatedFirewalls} idle)"
                        : "Dedicated Enclaves: 0 online";
                    MsrImGuiWidgets.TextEllipsis(
                        MsrImGuiStyle.TextSecondary,
                        $"{dedStr}   ·   Crypto Overhead: {fwSum.SharedCryptoOverheadMult:F2}x   ·   Max {fwSum.SharedMaxVlans} VLAN / {fwSum.SharedMaxTunnels} Tun",
                        availW);
                });
        }

        private void DrawHostingComplianceSection(MsrConsoleContext ctx, MsrNetworkSnapshot snap, SiteSecuritySummary summary)
        {
            MsrSiteEnterpriseFabric fab = snap.LiveEnterpriseFabric;
            bool hasHardenedDedEnclave = false;
            int idleHardenedDed = 0;
            if (fab != null)
            {
                for (int i = 0; i < fab.FirewallCount; i++)
                {
                    if (fab.Firewalls[i].IsDedicated && fab.Firewalls[i].IsHardenedL2)
                    {
                        hasHardenedDedEnclave = true;
                        if (fab.Firewalls[i].BoundContractId <= 0) idleHardenedDed++;
                    }
                }
            }

            MsrImGuiWidgets.BadgedSectionHeader(
                "HOSTING POLICY COMPLIANCE",
                "Site-wide & per-enclave contract security eligibility",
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
            bool bbOk = snap.SecurityLevel == MsrSecurityLevel.HardenedBlackBox || hasHardenedDedEnclave;

            _complianceRows.Clear();
            _complianceRows.Add(MsrChecklistRow.Create(true, "OK", "Standard Hosting (6 Paths)", "No Firewall req.",
                fwOnline ? "Encrypted Perimeter active" : "Allowed on Air-Gapped net"));
            _complianceRows.Add(MsrChecklistRow.Create(finOk,
                finOk ? "OK" : (!snap.HasFirewall ? "NO FW" : !fwOnline ? "STANDBY" : "NO PIN"),
                "5. Financial Trading", "PIN ON (T3–T4: Ded FW)",
                finOk
                    ? (summary.ActiveFinancialContracts > 0 ? $"Compliant · {summary.ActiveFinancialContracts} active" : "Eligible")
                    : (summary.ActiveFinancialContracts > 0 ? $"BREACH RISK ({summary.ActiveFinancialContracts} active)" : "Enable Access PIN"),
                summary.ActiveFinancialContracts > 0 ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.StatusWarn));
            _complianceRows.Add(MsrChecklistRow.Create(bbOk,
                bbOk ? (hasHardenedDedEnclave ? "ENCLAVE" : "OK") : (!snap.HasFirewall ? "NO FW" : !fwOnline ? "STANDBY" : snap.IsBridgedAirGapBroken ? "BRIDGED" : !snap.HasPin ? "NO PIN" : "WIFI ON"),
                "8. Black-Box Defense", "Ded FW (PIN ON + WiFi OFF)",
                hasHardenedDedEnclave
                    ? $"Per-Enclave L2 ready ({idleHardenedDed} idle) · Shared WiFi unaffected"
                    : bbOk
                        ? (summary.ActiveBlackBoxContracts > 0 ? $"Hardened · {summary.ActiveBlackBoxContracts} active" : "Eligible")
                        : snap.IsBridgedAirGapBroken ? "Air-gap broken (bridged FW)" : "Set Dedicated FW PIN ON + WiFi OFF",
                summary.ActiveBlackBoxContracts > 0 ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.StatusWarn));

            MsrImGuiWidgets.StatusChecklistTable("##VeSecComplianceTbl", _complianceRows,
                requirementHeader: "Hosting Class", neededHeader: "Policy Required", actualHeader: "Live Status", widestBadgeHint: "ENCLAVE");
            ImGui.Spacing();
            if (MsrImGuiWidgets.Button("Active Contracts ->##VeSecAct", MsrImGuiStyle.ToneDark))
                ctx.OpenContracts(MsrContractsSubTab.Active);
            ImGui.SameLine();
            if (MsrImGuiWidgets.Button("Browse Offers ->##VeSecOff", MsrImGuiStyle.TonePrimary))
                ctx.OpenContracts(MsrContractsSubTab.Offers);
        }

        private void DrawFirewallHardwareSection(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot snap,
            SiteSecuritySummary summary,
            ref MsrTimedBanner feedback)
        {
            int appCount = snap.InstalledFirewallAppliances.Count;
            // Count mock preview FirewallAppliance1U units if live list is empty
            int uiAppRows = 0;
            for (int r = 0; r < snap.Racks.Count; r++)
            {
                for (int u = 0; u < snap.Racks[r].Units.Count; u++)
                {
                    if (snap.Racks[r].Units[u].Kind == MsrUnitKind.FirewallAppliance1U)
                        uiAppRows++;
                }
            }
            int totalFwCount = Math.Max(appCount, uiAppRows) + snap.InstalledFirewalls.Count;

            MsrImGuiWidgets.SectionHeader($"FIREWALL HARDWARE ({Math.Max(totalFwCount, snap.TotalFirewallModules)})",
                snap.IsBridgedAirGapBroken
                    ? $"Air-gap broken · {summary.UnhardenedOnlineFirewallCount}/{summary.OnlineFirewallCount} Shared FW unhardened"
                    : $"{uiAppRows} Firewall Appliance(s) · {snap.TotalFirewallModules} module(s) installed",
                MsrImGuiStyle.UnitNetwork);
            ImGui.Spacing();

            if (uiAppRows == 0 && snap.TotalFirewallModules == 0)
            {
                MsrImGuiWidgets.InfoBox("VeNoFwHwBox", "No Firewall Hardware Installed",
                    "Mount a 1U Firewall Appliance (or 1U Starter Network Chassis) and plug in a Hot-Swap Firewall / Crypto Module (T1–T4).",
                    MsrImGuiStyle.TextSecondary);
                return;
            }

            ImGuiStylePtr st = ImGui.GetStyle();
            float roleW = Mathf.Max(98f, MsrImGuiWidgets.MeasureBadgeWidth("DEDICATED") + st.CellPadding.x * 2f + 6f);
            float stateW = Mathf.Max(94f, MsrImGuiWidgets.MeasureBadgeWidth("UNSECURED") + st.CellPadding.x * 2f + 6f);
            float actW = MsrImGuiWidgets.MeasureButtonWidth("Dedicated") +
                         MsrImGuiWidgets.MeasureButtonWidth("Policy") +
                         MsrImGuiWidgets.MeasureButtonWidth("Inspect") +
                         st.ItemSpacing.x * 2f + st.CellPadding.x * 2f + 12f;

            ImGuiTableFlags flags = ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.BordersOuter | ImGuiTableFlags.RowBg |
                                    ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.PadOuterX;
            if (!ImGui.BeginTable("##VeSecFwHwTbl", 4, flags)) return;

            ImGui.TableSetupColumn("Mode / Role", ImGuiTableColumnFlags.WidthFixed, roleW);
            ImGui.TableSetupColumn("Appliance, Throughput & Policy", ImGuiTableColumnFlags.WidthStretch, 1.45f);
            ImGui.TableSetupColumn("Status", ImGuiTableColumnFlags.WidthFixed, stateW);
            ImGui.TableSetupColumn("Actions", ImGuiTableColumnFlags.WidthFixed, actW);
            MsrKit.TableHeaders();

            long primaryId = (snap.PrimaryFirewallEndpoint ?? snap.PrimaryFirewall)?.FirewallRefId ?? 0L;
            MsrSiteEnterpriseFabric fab = snap.LiveEnterpriseFabric;
            float rH = Mathf.Ceil(MsrImGuiWidgets.FrameHeight + 8f);
            int idx = 0;

            for (int r = 0; r < snap.Racks.Count; r++)
            {
                MsrRackSnapshot rack = snap.Racks[r];
                bool rackOnline = rack.IsOnline && !rack.IsHalted;

                for (int u = 0; u < rack.Units.Count; u++)
                {
                    MsrUnitSnapshot unit = rack.Units[u];

                    // 1. Enterprise 1U Firewall Appliance
                    if (unit.Kind == MsrUnitKind.FirewallAppliance1U)
                    {
                        MsrFirewallAppliance app = unit.UnitRef as MsrFirewallAppliance;
                        MsrFirewallNode fwNode = default;
                        bool hasNode = fab != null && fab.TryGetFirewallNode(unit.ReferenceId, out fwNode);
                        bool isDed = app != null ? app.IsDedicated : (hasNode && fwNode.IsDedicated);
                        int boundConId = app != null ? app.BoundContractId : (hasNode ? fwNode.BoundContractId : 0);
                        bool hasPin = app != null ? app.HasPin : (hasNode && fwNode.HasPin);
                        bool wifiOn = app != null ? app.WirelessEnabled : (hasNode && fwNode.WirelessEnabled);
                        bool hasMod = app != null ? app.HasAnyInstalledFirewallModule : (unit.FirewallCount > 0 || (hasNode && fwNode.HasInstalledModule));
                        bool isPrimary = unit.ReferenceId == primaryId;
                        bool isEditing = _editFirewallId == unit.ReferenceId;
                        float capGbps = hasNode ? fwNode.InspectedGbps : unit.Specs.FirewallInspectedGbps;
                        float liveGbps = hasNode ? fwNode.LiveInspectedLoadGbps : 0f;

                        ImGui.PushID($"vefwapp_{idx++}_{unit.ReferenceId}");
                        ImGui.TableNextRow(ImGuiTableRowFlags.None, rH);

                        ImGui.TableSetColumnIndex(0);
                        string roleTxt = isDed ? (boundConId > 0 ? "DED BOUND" : "DEDICATED") : (isPrimary ? "SHARED PRI" : "SHARED HA");
                        Vector4 roleCol = isDed ? MsrImGuiStyle.GetTierVec(4) : (isPrimary ? MsrImGuiStyle.StatusOk : MsrImGuiStyle.AccentCyan);
                        MsrImGuiWidgets.Badge(roleTxt, roleCol);

                        ImGui.TableSetColumnIndex(1);
                        string boundStr = string.Empty;
                        if (isDed && boundConId > 0)
                        {
                            MsrActiveContract bc = MsrHypervisorContext.FindActiveContract(boundConId);
                            boundStr = bc != null ? $" -> {bc.Title}" : $" -> #{boundConId}";
                        }
                        string thrStr = hasMod ? $"{liveGbps:F1}/{capGbps:F0}G" : "Empty";
                        string locTxt = $"{unit.DisplayName} ({rack.DisplayName}) · {thrStr} · PIN {(hasPin ? "ON" : "OFF")} · WiFi {(wifiOn ? "ON" : "OFF")}{boundStr}";
                        MsrImGuiWidgets.TextEllipsis(isEditing ? MsrImGuiStyle.AccentOrange : MsrImGuiStyle.TextPrimary, locTxt);

                        ImGui.TableSetColumnIndex(2);
                        bool hardened = hasPin && !wifiOn;
                        if (!rackOnline)
                        {
                            (string rSt, Vector4 rCol) = MsrConsoleFormatters.GetRackStatus(rack);
                            MsrImGuiWidgets.Badge(rSt, rCol);
                        }
                        else if (!hasMod)
                        {
                            MsrImGuiWidgets.Badge("EMPTY", MsrImGuiStyle.StatusWarn);
                        }
                        else if (hasNode && fwNode.WanThrottleScale > 0.001f && fwNode.WanThrottleScale < 0.995f)
                        {
                            MsrImGuiWidgets.Badge("SATURATED", MsrImGuiStyle.StatusErr);
                        }
                        else if (!isDed && snap.IsBridgedAirGapBroken && !hardened)
                        {
                            MsrImGuiWidgets.Badge("UNSECURED", summary.ActiveBlackBoxContracts > 0 ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.StatusWarn);
                        }
                        else
                        {
                            MsrImGuiWidgets.Badge(hardened ? "L2 HARDENED" : "ONLINE", MsrImGuiStyle.StatusOk);
                        }

                        ImGui.TableSetColumnIndex(3);
                        bool canToggleMode = !ctx.IsLaptop && !ctx.ViewOnly && boundConId <= 0;
                        string modeBtnLbl = isDed ? "Shared##FwMode" : "Dedicated##FwMode";
                        if (ctx.ControlButton(modeBtnLbl, isDed ? MsrImGuiStyle.ToneDark : MsrImGuiStyle.TonePrimary, disabled: !canToggleMode))
                        {
                            if (app != null && ctx.Motherboard != null && !MsrUiRuntime.IsPreviewMode)
                            {
                                ctx.Motherboard.SendSetFirewallDedicatedMode(app, !isDed);
                                feedback.Show($"Switched {unit.DisplayName} to {(!isDed ? "Dedicated Enclave" : "Shared Perimeter")} mode.", 4.0f, MsrImGuiStyle.StatusOk);
                                ctx.RequestRefresh();
                            }
                            else
                            {
                                ctx.GuardPreviewMutation("Toggle Firewall Shared/Dedicated Mode");
                            }
                        }
                        if (ImGui.IsItemHovered())
                            MsrImGuiWidgets.SetHoverHint(
                                boundConId > 0
                                    ? "Dedicated Firewall is bound to an active contract — terminates/releases automatically when the contract finishes."
                                    : (isDed ? "Switch back to Shared site perimeter pool (supports Wireless Laptops & Multi-Site Tunnels)."
                                             : "Switch to 1:1 Dedicated Customer Enclave (isolates Black-Box L2 air-gap without disabling Shared site Wireless)."),
                                MsrHintTone.Info, "FIREWALL MODE");

                        ImGui.SameLine();
                        if (app != null)
                        {
                            if (MsrImGuiWidgets.Button(isEditing ? "Editing##FwEdit" : "Policy##FwEdit", isEditing ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.ToneDark))
                            {
                                _selectedFirewallId = app.ReferenceId;
                                LoadBufferFromFirewall(app);
                            }
                            ImGui.SameLine();
                        }
                        if (MsrImGuiWidgets.Button("Inspect##VeFwInsp", MsrImGuiStyle.ToneDark))
                            ctx.InspectRack(rack.ReferenceId, unit.ReferenceId);

                        ImGui.PopID();
                        continue;
                    }

                    // 2. Legacy Firewall Module seated inside 1U Starter Network Chassis
                    if (unit.Kind != MsrUnitKind.Network1U || unit.FirewallCount <= 0) continue;

                    for (int sl = 0; sl < unit.Slots.Count; sl++)
                    {
                        MsrSlotSnapshot slot = unit.Slots[sl];
                        if (!slot.IsOccupied || slot.InstalledKind != MsrComponentKind.FirewallModule || slot.FirewallRef == null)
                            continue;

                        bool isPrimary = slot.FirewallRef.ReferenceId == primaryId;
                        bool isEditing = _editFirewallId == slot.FirewallRef.ReferenceId;

                        ImGui.PushID($"vefwrow_{idx++}_{slot.FirewallRef.ReferenceId}");
                        ImGui.TableNextRow(ImGuiTableRowFlags.None, rH);

                        ImGui.TableSetColumnIndex(0);
                        MsrImGuiWidgets.Badge(isPrimary ? "STARTER PRI" : rackOnline ? "STARTER FW" : "STANDBY",
                            isPrimary ? MsrImGuiStyle.StatusOk : rackOnline ? MsrImGuiStyle.AccentCyan : MsrImGuiStyle.TextMuted);

                        ImGui.TableSetColumnIndex(1);
                        MsrFirewallModuleItem fwRef = slot.FirewallRef;
                        string locTxt = $"{rack.DisplayName} · {unit.DisplayName} ({slot.SlotLabel}) · PIN {(fwRef.HasPin ? "ON" : "OFF")} · WiFi {(fwRef.WirelessEnabled ? "ON" : "OFF")}";
                        MsrImGuiWidgets.TextEllipsis(isEditing ? MsrImGuiStyle.AccentOrange : (isPrimary ? MsrImGuiStyle.TextPrimary : MsrImGuiStyle.TextSecondary), locTxt);

                        ImGui.TableSetColumnIndex(2);
                        bool fwHardened = fwRef.HasPin && !fwRef.WirelessEnabled;
                        if (!rackOnline)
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
                        if (MsrImGuiWidgets.Button(isEditing ? "Editing##VeFwEd" : "Policy##VeFwEd", isEditing ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.ToneDark))
                        {
                            _selectedFirewallId = fwRef.ReferenceId;
                            LoadBufferFromFirewall(fwRef);
                        }
                        ImGui.SameLine();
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

        private static void DrawEnterprisePipelineStrip(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot snap,
            SiteSecuritySummary summary,
            MsrSiteNetworkConfig siteCfg,
            bool isLocalSite)
        {
            MsrSiteEnterpriseFabric fab = snap.LiveEnterpriseFabric;
            MsrSiteSatelliteSummary sat = snap.SatelliteSummary;

            float liveWan = 0f;
            List<MsrActiveContract> contracts = MsrHypervisorEngine.GetContractsForSnapshot(snap);
            for (int i = 0; i < contracts.Count; i++)
            {
                liveWan += contracts[i].TotalLiveWanGbps;
                if (contracts[i].Phase == MsrContractPhase.Downloading || contracts[i].Phase == MsrContractPhase.Uploading)
                    liveWan += Math.Max(0f, contracts[i].LastTransferRateGBps) * 8f;
            }

            // Stage 1: Satellite Dishes
            bool dishEnf = MsrConfig.SatelliteDishMode == MsrSatelliteDishMode.Enforced;
            MsrPipelineStageHealth satHealth =
                !dishEnf ? MsrPipelineStageHealth.None
                : (sat.ObstructedDishes > 0 || (snap.RawWanCardBandwidthGbps > 0.01f && sat.LockedDishes == 0 && !sat.IsLegacyNoDishGrace)) ? MsrPipelineStageHealth.Fault
                : (sat.DegradedOrWeakDishes > 0 || sat.IsStormActive) ? MsrPipelineStageHealth.Degraded
                : sat.IsLegacyNoDishGrace ? MsrPipelineStageHealth.SpofWarn
                : sat.LockedDishes > 0 ? MsrPipelineStageHealth.Healthy : MsrPipelineStageHealth.None;
            string satVal = dishEnf
                ? $"{sat.LockedDishes}/{sat.ClaimedDishes} · {MsrHardwareSpecs.FormatBandwidthGbps(sat.TotalEffectiveDishGbps)}"
                : "MONITOR / OFF";
            string satSub = sat.IsLegacyNoDishGrace ? "Legacy Grace"
                          : sat.IsStormActive ? $"Storm · {sat.WeightedSignal01 * 100f:F0}% RF"
                          : sat.BestDishTier > 0 ? $"Best T{sat.BestDishTier} · {(sat.IsAlmanacSynced ? $"TLE {sat.AlmanacRemainingDays:F1}d" : "Cold Start")}"
                          : "Aim at GEO/L1–L5";

            // Stage 2: WAN Edge Routers
            MsrTieredWanResult tw = fab != null && fab.TieredWan.TotalCardGbps > 0.001f ? fab.TieredWan : sat.TieredWan;
            MsrPipelineStageHealth wanHealth =
                snap.TotalWanBandwidthGbps < 0.01f ? MsrPipelineStageHealth.Fault
                : liveWan >= snap.TotalWanBandwidthGbps * 0.98f ? MsrPipelineStageHealth.Saturated
                : liveWan >= snap.TotalWanBandwidthGbps * 0.80f ? MsrPipelineStageHealth.Degraded
                : (fab != null && fab.IsLegacyStarterOnlySite) ? MsrPipelineStageHealth.SpofWarn
                : MsrPipelineStageHealth.Healthy;
            string wanVal = snap.TotalWanBandwidthGbps > 0.01f
                ? $"{liveWan:F1} / {MsrHardwareSpecs.FormatBandwidthGbps(snap.TotalWanBandwidthGbps)}"
                : "NO UPLINK";
            string wanSub = tw.BestEffectiveTier > 0
                ? $"T{tw.BestEffectiveTier} ({snap.BestWanLatencyMs}ms) · {(fab != null && fab.OnlineWanRouterCount > 0 ? $"{fab.OnlineWanRouterCount} Rtr" : $"{snap.TotalWanModules} Mod")}"
                : "Install WAN Card";

            // Stage 3: Firewalls (Shared + Dedicated)
            MsrFirewallFabricSummary fwSum = fab != null ? fab.Firewall : default;
            MsrPipelineStageHealth fwHealth = fab != null
                ? fwSum.Health
                : (snap.IsBridgedAirGapBroken ? MsrPipelineStageHealth.Fault : snap.HasFirewall ? MsrPipelineStageHealth.Healthy : MsrPipelineStageHealth.None);
            string fwVal = fab != null && (fwSum.OnlineSharedFirewalls > 0 || fwSum.OnlineDedicatedFirewalls > 0)
                ? $"{fwSum.SharedLiveLoadGbps:F1} / {MsrHardwareSpecs.FormatBandwidthGbps(fwSum.SharedInspectedGbps)}"
                : (snap.HasFirewall ? MsrHardwareSpecs.FormatSecurityLevelShort(snap.SecurityLevel) : "NO FIREWALL");
            string fwSub = fab != null && (fwSum.OnlineSharedFirewalls > 0 || fwSum.OnlineDedicatedFirewalls > 0)
                ? $"{(fwSum.SharedFirewallHaActive ? "HA" : fwSum.SharedFirewallSpof ? "SPOF" : "0 Sh")} · {fwSum.OnlineDedicatedFirewalls} Ded ({fwSum.IdleDedicatedFirewalls} idle)"
                : (snap.HasFirewall ? $"PIN {(snap.HasPin ? "ON" : "OFF")} · WiFi {(snap.WirelessEnabled ? "ON" : "OFF")}" : "Optional for T1");

            // Stage 4: Core Switches
            MsrCoreFabricSummary coreSum = fab != null ? fab.Core : default;
            MsrPipelineStageHealth coreHealth = fab != null ? coreSum.Health : MsrPipelineStageHealth.None;
            string coreVal = fab == null || coreSum.StarterDirectLinkBypass ? "DIRECT BYPASS"
                           : coreSum.CoreRequiredMissing ? "CORE REQUIRED!"
                           : $"{coreSum.UsedTrunkPorts}/{coreSum.TotalTrunkPorts} Trunks";
            string coreSub = fab == null || coreSum.StarterDirectLinkBypass ? "0 Core needed"
                           : coreSum.CoreRequiredMissing ? "Add 2U Core Switch"
                           : $"{coreSum.LiveBackplaneTrafficGbps:F0}/{coreSum.TotalBackplaneGbps:F0}G · {(coreSum.CoreHaActive ? "HA" : coreSum.CoreSpof ? "SPOF" : "OK")}";

            // Stage 5: Access Switches
            MsrAccessFabricSummary accSum = fab != null ? fab.Access : default;
            MsrPipelineStageHealth accHealth = fab != null
                ? accSum.Health
                : (snap.TotalLanMaxServers == 0 || snap.LanCapacityShortfall ? MsrPipelineStageHealth.Fault : MsrPipelineStageHealth.Healthy);
            string accVal = fab != null && accSum.TotalServerPorts > 0
                ? $"{accSum.UsedServerPorts} / {accSum.TotalServerPorts} Ports"
                : (snap.TotalLanMaxServers > 0 ? $"{snap.ManagedLanPorts} / {snap.TotalLanMaxServers} Ports" : "NO ACCESS");
            string accSub = fab != null && accSum.OnlineAccessSwitchCount > 0
                ? $"{accSum.OnlineAccessSwitchCount} SW · {accSum.SameRackAttachedServers} Local · {accSum.DualHomedActiveCount} HA"
                : $"{snap.ManagedLanPorts} port(s) needed";

            float availW = ImGui.GetContentRegionAvail().x;
            const float arrowW = 14f;
            float tileW = Mathf.Max(110f, Mathf.Floor((availW - arrowW * 4f - 8f) / 5f));
            float tileH = Mathf.Ceil(MsrImGuiWidgets.LineHeight * 3.0f + 16f);

            DrawPipelineStageTile(ctx, "##PipeSat", "1. SAT DISHES", satVal, satSub, satHealth,
                ctx.SiteNetworkSubTab == MsrSiteNetworkSubTab.SatelliteUplinks, MsrSiteNetworkSubTab.SatelliteUplinks, tileW, tileH);
            DrawPipelineArrow(arrowW, tileH);
            DrawPipelineStageTile(ctx, "##PipeWan", "2. WAN ROUTERS", wanVal, wanSub, wanHealth,
                ctx.SiteNetworkSubTab == MsrSiteNetworkSubTab.CoreAndAccess, MsrSiteNetworkSubTab.CoreAndAccess, tileW, tileH);
            DrawPipelineArrow(arrowW, tileH);
            DrawPipelineStageTile(ctx, "##PipeFw", "3. FIREWALLS", fwVal, fwSub, fwHealth,
                ctx.SiteNetworkSubTab == MsrSiteNetworkSubTab.FirewallAndSecurity, MsrSiteNetworkSubTab.FirewallAndSecurity, tileW, tileH);
            DrawPipelineArrow(arrowW, tileH);
            DrawPipelineStageTile(ctx, "##PipeCore", "4. CORE SPINE", coreVal, coreSub, coreHealth,
                ctx.SiteNetworkSubTab == MsrSiteNetworkSubTab.CoreAndAccess, MsrSiteNetworkSubTab.CoreAndAccess, tileW, tileH);
            DrawPipelineArrow(arrowW, tileH);
            DrawPipelineStageTile(ctx, "##PipeAcc", "5. ACCESS LEAF", accVal, accSub, accHealth,
                ctx.SiteNetworkSubTab == MsrSiteNetworkSubTab.CoreAndAccess, MsrSiteNetworkSubTab.CoreAndAccess, tileW, tileH);
        }

        private static void DrawPipelineArrow(float arrowW, float tileH)
        {
            ImGui.SameLine(0f, 0f);
            Vector2 pos = ImGui.GetCursorPos();
            ImGui.SetCursorPos(new Vector2(pos.x + 2f, pos.y + (tileH - MsrImGuiWidgets.LineHeight) * 0.5f));
            MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, ">");
            ImGui.SameLine(0f, 2f);
        }

        private static void DrawPipelineStageTile(
            MsrConsoleContext ctx,
            string id,
            string title,
            string value,
            string sub,
            MsrPipelineStageHealth health,
            bool isSelected,
            MsrSiteNetworkSubTab targetTab,
            float width,
            float height)
        {
            Vector4 col = MsrVeNetworkFabricView.GetStageColor(health);
            Vector2 p0 = ImGui.GetCursorScreenPos();
            Vector2 p1 = new Vector2(p0.x + width, p0.y + height);
            ImDrawListPtr dl = ImGui.GetWindowDrawList();

            bool clicked = ImGui.InvisibleButton(id, new Vector2(width, height));
            bool hovered = ImGui.IsItemHovered();

            uint bg = ImGui.ColorConvertFloat4ToU32(hovered ? MsrImGuiStyle.CardHoverBg : MsrImGuiStyle.CardBg);
            uint brd = ImGui.ColorConvertFloat4ToU32(isSelected ? col : (hovered ? MsrImGuiStyle.AccentCyan : MsrImGuiStyle.Border));
            uint stripe = ImGui.ColorConvertFloat4ToU32(col);

            dl.AddRectFilled(p0, p1, bg, 4f);
            dl.AddRectFilled(p0, new Vector2(p0.x + 3.5f, p1.y), stripe, 4f);
            dl.AddRect(p0, p1, brd, 4f, ImDrawFlags.None, isSelected ? 1.6f : 1.0f);

            float textX = p0.x + 9f;
            float maxTextW = Math.Max(40f, width - 14f);
            float lh = MsrImGuiWidgets.LineHeight;
            float y0 = p0.y + 5f;

            ImGui.PushClipRect(new Vector2(textX, p0.y), new Vector2(p1.x - 4f, p1.y), true);
            dl.AddText(new Vector2(textX, y0), ImGui.ColorConvertFloat4ToU32(MsrImGuiStyle.TextSecondary), title);
            dl.AddText(new Vector2(textX, y0 + lh + 2f), ImGui.ColorConvertFloat4ToU32(col), value);
            dl.AddText(new Vector2(textX, y0 + lh * 2f + 4f), ImGui.ColorConvertFloat4ToU32(MsrImGuiStyle.TextMuted), sub);
            ImGui.PopClipRect();

            if (hovered)
                MsrImGuiWidgets.SetHoverHint($"Click to inspect {title} ({value} — {sub}).", MsrHintTone.Info, "PIPELINE");

            if (clicked)
            {
                ctx.SiteNetworkSubTab = targetTab;
                ctx.FocusSiteTunnels = targetTab == MsrSiteNetworkSubTab.MultiSiteTunnels;
            }
        }

        private void HardenAllOnlineFirewalls(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot snap,
            IMsrFirewallEndpoint primaryFw,
            ref MsrTimedBanner feedback)
        {
            string sharedPin = (primaryFw != null && primaryFw.HasPin) ? primaryFw.AccessPin : null;
            if (string.IsNullOrEmpty(sharedPin))
            {
                for (int i = 0; i < snap.InstalledFirewallAppliances.Count; i++)
                {
                    MsrFirewallAppliance app = snap.InstalledFirewallAppliances[i];
                    if (app != null && !app.IsBeingDestroyed && !app.IsDedicated && app.IsFirewallOnline(out _) && app.HasPin)
                    {
                        sharedPin = app.AccessPin;
                        break;
                    }
                }
            }
            if (string.IsNullOrEmpty(sharedPin))
            {
                for (int i = 0; i < snap.InstalledFirewalls.Count; i++)
                {
                    MsrFirewallModuleItem cand = snap.InstalledFirewalls[i];
                    if (cand != null && !cand.IsBeingDestroyed && cand.IsFirewallOnline(out _) && cand.HasPin)
                    {
                        sharedPin = cand.AccessPin;
                        break;
                    }
                }
            }
            if (string.IsNullOrEmpty(sharedPin)) return;

            int hardenedCount = 0;
            for (int i = 0; i < snap.InstalledFirewallAppliances.Count; i++)
            {
                MsrFirewallAppliance app = snap.InstalledFirewallAppliances[i];
                if (app == null || app.IsBeingDestroyed || app.IsDedicated || !app.IsFirewallOnline(out _)) continue;
                if (app.HasPin && !app.WirelessEnabled) continue;

                string pinToUse = app.HasPin ? app.AccessPin : sharedPin;
                ctx.Motherboard.SendApplyFirewallEndpointConfig(app, app.MgmtNetworkId, pinToUse, wirelessEnabled: false, app.HideNetworkId, bumpEpoch: false);
                if (primaryFw != null && app.ReferenceId == primaryFw.FirewallRefId)
                {
                    _editPin = pinToUse;
                    _editWireless = false;
                }
                hardenedCount++;
            }
            for (int i = 0; i < snap.InstalledFirewalls.Count; i++)
            {
                MsrFirewallModuleItem cand = snap.InstalledFirewalls[i];
                if (cand == null || cand.IsBeingDestroyed || !cand.IsFirewallOnline(out _)) continue;
                if (cand.HasPin && !cand.WirelessEnabled) continue;

                string pinToUse = cand.HasPin ? cand.AccessPin : sharedPin;
                ctx.Motherboard.SendApplyFirewallEndpointConfig(cand, cand.MgmtNetworkId, pinToUse, wirelessEnabled: false, cand.HideNetworkId, bumpEpoch: false);
                if (primaryFw != null && cand.ReferenceId == primaryFw.FirewallRefId)
                {
                    _editPin = pinToUse;
                    _editWireless = false;
                }
                hardenedCount++;
            }

            if (hardenedCount > 0)
            {
                _confirm.Clear();
                feedback.Show($"Hardened {hardenedCount} Shared Firewall(s) (PIN ON + WiFi OFF).", 4.5f, MsrImGuiStyle.StatusOk);
                ctx.RequestRefresh();
            }
        }

        private void CommitPolicy(MsrConsoleContext ctx, IMsrFirewallEndpoint fw, ref MsrTimedBanner feedback)
        {
            ctx.Motherboard.SendApplyFirewallEndpointConfig(fw, _editNetworkId, _editPin, _editWireless, _editHideId, bumpEpoch: false);
            _editNetworkId = MsrFirewallModuleItem.SanitizeNetworkId(_editNetworkId);
            _editPin = MsrFirewallModuleItem.SanitizePin(_editPin);
            feedback.Show($"Security policy saved to {fw.FirewallDisplayName}.", 4.5f, MsrImGuiStyle.StatusOk);
            ctx.RequestRefresh();
        }

        private void LoadBufferFromFirewall(IMsrFirewallEndpoint fw)
        {
            _editFirewallId = fw.FirewallRefId;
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
                MsrActiveContract c = contracts[i];
                if (c.RequiresPinFirewall)
                {
                    s.ActiveFinancialContracts++;
                    if (c.DedicatedFirewallRefId == 0L) s.SharedActiveFinancialContracts++;
                }
                if (c.RequiresBlackBoxL2)
                {
                    s.ActiveBlackBoxContracts++;
                    if (c.DedicatedFirewallRefId == 0L) s.SharedActiveBlackBoxContracts++;
                }
            }

            long primaryId = (snap.PrimaryFirewallEndpoint ?? snap.PrimaryFirewall)?.FirewallRefId ?? 0L;
            for (int r = 0; r < snap.Racks.Count; r++)
            {
                MsrRackSnapshot rack = snap.Racks[r];
                for (int u = 0; u < rack.Units.Count; u++)
                {
                    MsrUnitSnapshot unit = rack.Units[u];
                    if (unit.Kind == MsrUnitKind.FirewallAppliance1U)
                    {
                        s.NetworkChassisCount++;
                        MsrFirewallAppliance app = unit.UnitRef as MsrFirewallAppliance;
                        bool isDed = app != null && app.IsDedicated;
                        if (unit.PopulatedSlots < unit.TotalSlots && s.OpenChassisUnit == null)
                        {
                            s.OpenChassisRack = rack;
                            s.OpenChassisUnit = unit;
                        }
                        if (app != null && !isDed && app.HasAnyInstalledFirewallModule && rack.IsOnline && !rack.IsHalted)
                        {
                            s.OnlineFirewallCount++;
                            if (!app.HasPin || app.WirelessEnabled) s.UnhardenedOnlineFirewallCount++;
                            if (app.WirelessEnabled) s.WirelessOnlineFirewallCount++;
                        }
                        if (primaryId != 0L && unit.ReferenceId == primaryId)
                        {
                            s.PrimaryFwRack = rack;
                            s.PrimaryFwUnit = unit;
                        }
                        continue;
                    }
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
