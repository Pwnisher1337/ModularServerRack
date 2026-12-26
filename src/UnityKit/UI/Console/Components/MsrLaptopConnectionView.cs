using System;
using System.Collections.Generic;
using ImGuiNET;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Stateful Mobile NOC Laptop connection bar, wireless scanner hub, signal-lost view, and Firewall PIN auth gate.
    /// </summary>
    internal sealed class MsrLaptopConnectionView
    {
        private const float WirelessScanInterval = 1.50f;

        private List<MsrWirelessEndpoint> _wirelessEndpoints = new List<MsrWirelessEndpoint>();
        private float _nextWirelessScanTime;
        private string _manualNetworkIdInput = string.Empty;
        private MsrTimedBanner _statusBanner;

        private long _authPromptFirewallId;
        private string _pinEntryInput = string.Empty;
        private bool _showPinEntry;
        private string _pinErrorText = string.Empty;

        public int NearbyWirelessCount => _wirelessEndpoints.Count;

        public void OnOpen(bool switchingComputer)
        {
            _pinErrorText = string.Empty;
            if (switchingComputer)
            {
                _authPromptFirewallId = 0L;
                _pinEntryInput = string.Empty;
                _statusBanner.Clear();
            }
        }

        public void RefreshWirelessScan(MsrConsoleContext ctx, bool force)
        {
            if (ctx == null || ctx.Motherboard == null || !ctx.IsLaptop) return;
            if (!force && MsrUiRuntime.UnscaledTime < _nextWirelessScanTime) return;
            _nextWirelessScanTime = MsrUiRuntime.UnscaledTime + WirelessScanInterval;
            _wirelessEndpoints = MsrLaptopBridge.DiscoverWirelessNetworks(ctx.Motherboard.GetHostWorldPosition());
        }

        public void DrawConnectionBar(MsrConsoleContext ctx)
        {
            MsrRackControlMotherboard mobo = ctx.Motherboard;
            MsrLaptopLinkMode mode = mobo.ActiveLaptopMode;

            if (mode == MsrLaptopLinkMode.DirectTap)
                MsrImGuiWidgets.Badge(ctx.Snapshot.IsLocalSingleRack ? "LOCAL TAP" : "DIRECT TAP", MsrImGuiStyle.AccentCyan);
            else if (mode == MsrLaptopLinkMode.Wireless)
                MsrImGuiWidgets.Badge(
                    mobo.IsWirelessOutOfRange
                        ? "NO SIGNAL"
                        : $"WIRELESS  {mobo.LastWirelessDistance:F0}m / {MsrLaptopBridge.WirelessRangeMeters:F0}m",
                    mobo.IsWirelessOutOfRange ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.StatusOk);
            else
                MsrImGuiWidgets.Badge("UNLINKED", MsrImGuiStyle.StatusWarn);

            ImGui.SameLine();
            ImGui.SetNextItemWidth(260f);
            string preview = _wirelessEndpoints.Count > 0
                ? $"Nearby Wireless ({_wirelessEndpoints.Count})..."
                : "No visible Wireless in 35m";
            if (mode == MsrLaptopLinkMode.Wireless && mobo.WirelessFirewall != null)
                preview = mobo.WirelessFirewall.MgmtNetworkId;

            if (ImGui.BeginCombo("##NearbyWifiCombo", preview))
            {
                if (_wirelessEndpoints.Count == 0)
                {
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "No visible Firewall Modules within 35 m.");
                }
                else
                {
                    for (int i = 0; i < _wirelessEndpoints.Count; i++)
                    {
                        MsrWirelessEndpoint ep = _wirelessEndpoints[i];
                        bool isCur = mode == MsrLaptopLinkMode.Wireless && mobo.WirelessFirewall == ep.Firewall;
                        string lockStr = ep.HasPin ? (mobo.IsAuthorizedFor(ep.Firewall) ? "Saved Key" : "PIN") : "Open";
                        string itemLabel = $"{ep.NetworkId}  ({ep.DistanceMeters:F0}m · {lockStr} · {ep.RackCount}R)##wifi_{ep.Firewall.FirewallRefId}";
                        if (ImGui.Selectable(itemLabel, isCur))
                            ConnectWirelessEndpoint(ctx, ep);
                    }
                }
                ImGui.EndCombo();
            }

            ImGui.SameLine();
            if (MsrImGuiWidgets.Button("Scan", MsrImGuiStyle.ToneDark))
                RefreshWirelessScan(ctx, force: true);

            ImGui.SameLine();
            bool submitManual = MsrImGuiWidgets.InputTextWithPlaceholder(
                "##HiddenNetIdBar",
                ref _manualNetworkIdInput,
                24,
                "Hidden Net ID...",
                175f,
                ImGuiInputTextFlags.EnterReturnsTrue);

            ImGui.SameLine();
            if (MsrImGuiWidgets.Button("Join", MsrImGuiStyle.TonePrimary) || submitManual)
                TryConnectManualWireless(ctx, _manualNetworkIdInput);

            if (mode != MsrLaptopLinkMode.None)
            {
                ImGui.SameLine();
                if (MsrImGuiWidgets.Button("Disconnect", MsrImGuiStyle.ToneDanger))
                {
                    mobo.DisconnectLaptop();
                    _pinEntryInput = string.Empty;
                    _pinErrorText = string.Empty;
                    ctx.RequestRefresh();
                }
            }

            _statusBanner.Draw(sameLine: true);
        }

        public void DrawConnectionHub(MsrConsoleContext ctx)
        {
            MsrRackControlMotherboard mobo = ctx.Motherboard;
            float availW = ImGui.GetContentRegionAvail().x;
            float leftW = Mathf.Max(420f, availW * 0.56f);

            if (ImGui.BeginChild("##WifiListPane", new Vector2(leftW, 0f), true))
            {
                MsrImGuiWidgets.SectionHeader(
                    $"WIRELESS NETWORKS ({_wirelessEndpoints.Count})",
                    $"Range: {MsrLaptopBridge.WirelessRangeMeters:F0} m",
                    MsrImGuiStyle.AccentCyan);
                ImGui.Spacing();

                if (_wirelessEndpoints.Count == 0)
                {
                    MsrImGuiWidgets.InfoBox(
                        "NoWifiInfo",
                        "No visible Firewall wireless beacons detected in range",
                        "To enable wireless roaming on a datacenter:\n" +
                        "  1. Mount a Shared 1U Firewall Appliance (with a Firewall Module) or plug a Firewall Module into a 1U Starter Network Chassis.\n" +
                        "  2. Power on the host 12U Server Rack.\n" +
                        "  3. Open MSR-VE -> Network & SDN on a wired Desktop Computer to set your Network ID & PIN.\n\n" +
                        "If your target network has Stealth (Hide Network ID) enabled, type its exact ID on the right.",
                        MsrImGuiStyle.StatusWarn,
                        badgeText: "SCANNING",
                        drawFooter: () =>
                        {
                            if (MsrImGuiWidgets.Button("Rescan Wireless", MsrImGuiStyle.TonePrimary))
                                RefreshWirelessScan(ctx, force: true);
                        });
                }
                else
                {
                    for (int i = 0; i < _wirelessEndpoints.Count; i++)
                    {
                        MsrWirelessEndpoint ep = _wirelessEndpoints[i];
                        bool hasSavedKey = ep.HasPin && mobo.IsAuthorizedFor(ep.Firewall);
                        Vector4 dotCol = !ep.HasPin ? MsrImGuiStyle.StatusOk
                                       : hasSavedKey ? MsrImGuiStyle.AccentCyan
                                       : MsrImGuiStyle.StatusWarn;
                        string rightTag = !ep.HasPin ? "OPEN"
                                        : hasSavedKey ? "SAVED KEY"
                                        : "PIN LOCKED";
                        string sub = $"{ep.DistanceMeters:F1}m / {MsrLaptopBridge.WirelessRangeMeters:F0}m  ·  {ep.RackCount} Rack(s)  ·  Host: {ep.HostRack.DisplayName}";

                        if (MsrImGuiWidgets.SelectableCard(
                                $"wifi_{ep.Firewall.FirewallRefId}",
                                ep.NetworkId,
                                sub,
                                dotCol,
                                selected: false,
                                rightTag: rightTag,
                                rightTagColor: dotCol))
                        {
                            ConnectWirelessEndpoint(ctx, ep);
                        }
                    }
                }
            }
            ImGui.EndChild();

            ImGui.SameLine();

            if (ImGui.BeginChild("##LaptopToolsPane", Vector2.zero, true))
            {
                MsrImGuiWidgets.InfoBox(
                    "StealthJoinBox",
                    "Join Hidden (Stealth) Network",
                    "Networks with 'Hide Network ID' enabled do not appear in wireless scans. Enter the exact Network ID while within 35 m:",
                    MsrImGuiStyle.AccentOrange,
                    badgeText: "STEALTH",
                    drawFooter: () =>
                    {
                        float joinBtnW = MsrImGuiWidgets.MeasureButtonWidth("Connect");
                        ImGui.SetNextItemWidth(Mathf.Max(140f, ImGui.GetContentRegionAvail().x - joinBtnW - MsrImGuiStyle.ItemSpacing.x));
                        bool enterJoin = ImGui.InputText("##HiddenNetInputHub", ref _manualNetworkIdInput, 24, ImGuiInputTextFlags.EnterReturnsTrue);
                        ImGui.SameLine();
                        if (MsrImGuiWidgets.Button("Connect", MsrImGuiStyle.TonePrimary) || enterJoin)
                            TryConnectManualWireless(ctx, _manualNetworkIdInput);

                        _statusBanner.Draw(spacingBefore: true);
                    });

                ImGui.Spacing();

                MsrImGuiWidgets.InfoBox(
                    "DirectTapInfoBox",
                    "Direct Crash-Cart Tap (Physical)",
                    "Need to troubleshoot a rack without wireless or with a broken Data Cable? Close this window and Left-Click any 12U Server Rack or mounted Server while holding this powered Laptop. You will tap directly into that rack's Data Cable network (or local single-rack mode if unwired) and jump straight to the server you clicked.",
                    MsrImGuiStyle.AccentCyan,
                    badgeText: "DIRECT TAP");

                ImGui.Spacing();

                MsrImGuiWidgets.InfoBox(
                    "SavedKeysBox",
                    $"Saved Laptop Credentials: {mobo.SavedCredentialCount}",
                    "Authenticated Firewall PIN tokens are stored on this Laptop's Rack Control Motherboard and survive Save/Load until rotated or revoked.",
                    MsrImGuiStyle.TextSecondary,
                    drawFooter: mobo.SavedCredentialCount > 0 ? (Action)(() =>
                    {
                        if (MsrImGuiWidgets.Button("Forget All Saved PINs", MsrImGuiStyle.ToneDanger))
                        {
                            mobo.ClearSavedCredentials();
                            _statusBanner.Show("Cleared all saved Laptop PIN tokens.", 5.0f, MsrImGuiStyle.StatusWarn);
                        }
                    }) : null);
            }
            ImGui.EndChild();
        }

        public void DrawSignalLostView(MsrConsoleContext ctx)
        {
            ImGui.Spacing();
            float cardW = Mathf.Min(600f, ImGui.GetContentRegionAvail().x - 40f);
            ImGui.SetCursorPosX(Mathf.Max(12f, (ImGui.GetContentRegionAvail().x - cardW) * 0.5f));

            if (ImGui.BeginChild("##SignalLostWrap", new Vector2(cardW, 0f), false))
            {
                MsrImGuiWidgets.InfoBox(
                    "SignalLostInfo",
                    $"Network: {ctx.Snapshot.NetworkName}",
                    string.IsNullOrEmpty(ctx.Motherboard.LaptopLinkWarning)
                        ? "Lost wireless connection to the Firewall Module."
                        : ctx.Motherboard.LaptopLinkWarning,
                    MsrImGuiStyle.StatusErr,
                    badgeText: "WIRELESS SIGNAL LOST",
                    drawFooter: () =>
                    {
                        if (MsrImGuiWidgets.Button("Back to Network Scanner", MsrImGuiStyle.ToneOrange))
                        {
                            ctx.Motherboard.DisconnectLaptop();
                            ctx.RequestRefresh(refreshWireless: true);
                        }
                    });
            }
            ImGui.EndChild();
        }

        public void DrawFirewallPinAuthGate(MsrConsoleContext ctx, IMsrFirewallEndpoint fw)
        {
            if (fw == null) return;
            MsrRackControlMotherboard mobo = ctx.Motherboard;
            if (_authPromptFirewallId != fw.FirewallRefId)
            {
                _authPromptFirewallId = fw.FirewallRefId;
                _pinEntryInput = string.Empty;
                _pinErrorText = string.Empty;
            }

            ImGui.Spacing();
            float cardW = Mathf.Min(560f, ImGui.GetContentRegionAvail().x - 40f);
            ImGui.SetCursorPosX(Mathf.Max(12f, (ImGui.GetContentRegionAvail().x - cardW) * 0.5f));

            if (ImGui.BeginChild("##AuthGateWrap", new Vector2(cardW, 0f), false))
            {
                string linkInfo = mobo.ActiveLaptopMode == MsrLaptopLinkMode.DirectTap
                    ? "Link: Direct Crash-Cart Tap"
                    : $"Link: Wireless ({mobo.LastWirelessDistance:F1}m / {MsrLaptopBridge.WirelessRangeMeters:F0}m)";

                MsrImGuiWidgets.InfoBox(
                    "PinAuthBox",
                    $"Network ID: {fw.MgmtNetworkId}",
                    $"{linkInfo}\n\nEnter the Network Access PIN configured on this datacenter's Hot-Swap Firewall Module. Once authenticated, this Laptop remembers the token across saves until the PIN is rotated or revoked.",
                    MsrImGuiStyle.StatusWarn,
                    badgeText: "PIN REQUIRED",
                    drawFooter: () =>
                    {
                        ImGuiInputTextFlags pinFlags = ImGuiInputTextFlags.EnterReturnsTrue | ImGuiInputTextFlags.CharsNoBlank;
                        if (!_showPinEntry) pinFlags |= ImGuiInputTextFlags.Password;

                        ImGui.SetNextItemWidth(220f);
                        bool pressedEnter = ImGui.InputText("##FirewallPinInput", ref _pinEntryInput, 8, pinFlags);
                        ImGui.SameLine();
                        ImGui.Checkbox("Show PIN", ref _showPinEntry);

                        ImGui.Spacing();
                        if (ctx.ControlButton("Authenticate", MsrImGuiStyle.ToneOrange) || (pressedEnter && !ctx.ViewOnly))
                        {
                            if (mobo.TryAuthenticateLaptop(fw, _pinEntryInput))
                            {
                                _pinEntryInput = string.Empty;
                                _pinErrorText = string.Empty;
                                ctx.RequestRefresh();
                            }
                            else
                            {
                                _pinErrorText = "Access denied — invalid Network PIN.";
                                _pinEntryInput = string.Empty;
                            }
                        }

                        ImGui.SameLine();
                        if (MsrImGuiWidgets.Button("Cancel / Disconnect", MsrImGuiStyle.ToneDark))
                        {
                            _pinEntryInput = string.Empty;
                            _pinErrorText = string.Empty;
                            mobo.DisconnectLaptop();
                            ctx.RequestRefresh();
                        }

                        if (!string.IsNullOrEmpty(_pinErrorText))
                        {
                            ImGui.Spacing();
                            MsrImGuiWidgets.TextColored(MsrImGuiStyle.StatusErr, _pinErrorText);
                        }
                    });
            }
            ImGui.EndChild();
        }

        private void ConnectWirelessEndpoint(MsrConsoleContext ctx, MsrWirelessEndpoint ep)
        {
            if (ep == null || ep.Firewall == null) return;
            _pinEntryInput = string.Empty;
            _pinErrorText = string.Empty;
            _authPromptFirewallId = ep.Firewall.FirewallRefId;
            ctx.Motherboard.BindWireless(ep.Firewall);
            ctx.SelectedRackId = 0L;
            ctx.SelectedUnitId = 0L;
            ctx.RequestRefresh();
        }

        private void TryConnectManualWireless(MsrConsoleContext ctx, string rawId)
        {
            string query = (rawId ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(query))
            {
                _statusBanner.Show("Enter a Network ID to join.", 5.0f, MsrImGuiStyle.StatusWarn);
                return;
            }

            if (MsrLaptopBridge.TryFindWirelessByNetworkId(
                    ctx.Motherboard.GetHostWorldPosition(),
                    query,
                    MsrLaptopBridge.WirelessRangeMeters,
                    out MsrWirelessEndpoint match))
            {
                _manualNetworkIdInput = string.Empty;
                _statusBanner.Clear();
                ConnectWirelessEndpoint(ctx, match);
            }
            else
            {
                _statusBanner.Show($"No wireless Firewall '{query}' within {MsrLaptopBridge.WirelessRangeMeters:F0}m.", 5.0f, MsrImGuiStyle.StatusErr);
            }
        }
    }
}
