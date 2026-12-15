using System;
using ImGuiNET;
using ModularServerRack.Models;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Security Left Column: Wired Desktop Firewall Policy Editor (with dirty state, live active-contract
    /// impact warnings, and 2-step credential confirmations), or Read-Only Laptop policy &amp; credentials view.
    /// </summary>
    internal sealed class MsrSecurityPolicyView
    {
        private const int ConfirmRiskySaveId     = 1;
        private const int ConfirmRotatePinId     = 2;
        private const int ConfirmRevokeLaptopsId = 3;
        private const int ConfirmClearPinId      = 4;
        private const int ConfirmForgetLaptopId  = 5;

        private long _editFirewallId;
        private string _editNetworkId = MsrFirewallModuleItem.DefaultNetworkId;
        private string _editPin = string.Empty;
        private bool _editWireless = true;
        private bool _editHideId = false;
        private bool _showPin = false;
        private MsrInlineConfirmState _confirm;
        private MsrTimedBanner _feedback;

        public void Reset(MsrConsoleContext ctx)
        {
            _editFirewallId = 0L;
            _confirm.Clear();
            _feedback.Clear();
            SyncFirewallEditBuffer(ctx);
        }

        public void ClearConfirmations()
        {
            _confirm.Clear();
        }

        public bool TryHandleEscape()
        {
            if (!_confirm.IsActive) return false;
            _confirm.Clear();
            return true;
        }

        public void SyncFirewallEditBuffer(MsrConsoleContext ctx)
        {
            MsrFirewallModuleItem fw = ctx?.Snapshot?.PrimaryFirewall;
            if (fw == null)
            {
                _editFirewallId = 0L;
                return;
            }
            if (_editFirewallId != fw.ReferenceId)
            {
                LoadBufferFromFirewall(fw);
            }
        }

        public void Draw(MsrConsoleContext ctx, MsrSecuritySummary summary)
        {
            MsrNetworkSnapshot snap = ctx.Snapshot;
            if (snap == null) return;

            _confirm.TickExpiry();

            if (!snap.HasFirewall)
            {
                DrawAirGappedGuide(ctx, summary);
                return;
            }

            MsrFirewallModuleItem fw = snap.PrimaryFirewall;
            SyncFirewallEditBuffer(ctx);

            if (!snap.PrimaryFirewallRackOnline)
            {
                MsrImGuiWidgets.InfoBox(
                    "FwStandbyWarn",
                    "Primary Firewall Host Rack is Standby / Offline",
                    "Wireless beacons and hardened perimeter checks are paused until the host rack is powered ON (Access PIN enforcement remains active once powered).",
                    MsrImGuiStyle.StatusWarn,
                    badgeText: "RACK STANDBY",
                    drawFooter: summary.PrimaryFwRack != null ? (Action)(() =>
                    {
                        if (MsrImGuiWidgets.Button($"Inspect {summary.PrimaryFwRack.DisplayName} ->##SecJumpFwRack", MsrImGuiStyle.ToneOrange))
                            ctx.InspectRack(summary.PrimaryFwRack.ReferenceId, summary.PrimaryFwUnit != null ? summary.PrimaryFwUnit.ReferenceId : 0L);
                    }) : null);
                ImGui.Spacing();
            }

            if (snap.IsBridgedAirGapBroken)
            {
                MsrImGuiWidgets.InfoBox(
                    "BridgedAirGapWarn",
                    "Air-gap broken (bridged wireless/unsecured firewall)",
                    $"Hardened Black-Box (L2) requires every online Firewall on this Data Cable network to have PIN ON + Wireless OFF. Currently {summary.UnhardenedOnlineFirewallCount} of {summary.OnlineFirewallCount} online Firewall module(s) have Wireless ON or lack an Access PIN, dropping network security to Firewall Active (L1).",
                    summary.ActiveBlackBoxContracts > 0 ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.StatusWarn,
                    badgeText: "AIR-GAP BROKEN",
                    drawFooter: (!ctx.IsLaptop && !ctx.ViewOnly) ? (Action)(() =>
                    {
                        if (ctx.ControlButton("Harden All Online Firewalls (PIN + WiFi OFF)##SecHardenBridged", MsrImGuiStyle.ToneOrange))
                            HardenAllOnlineFirewalls(ctx, snap, fw);
                    }) : null);
                ImGui.Spacing();
            }

            if (ctx.IsLaptop)
            {
                DrawLaptopReadOnlyView(ctx, fw);
                return;
            }

            DrawWiredAdminPolicyCard(ctx, snap, fw, summary);
            ImGui.Spacing();
            DrawSessionCredentialsCard(ctx, fw, summary);
        }

        private static void DrawAirGappedGuide(MsrConsoleContext ctx, MsrSecuritySummary summary)
        {
            MsrImGuiWidgets.InfoBox(
                "AirGappedBox",
                "No Hot-Swap Firewall & Mgmt Module installed on this network",
                "Without a Firewall Module, this datacenter network has no Access PIN protection, cannot host Financial Trading or Black-Box Defense contracts, and does not broadcast wirelessly to handheld Laptops.\n\n" +
                "How to enable Network Security & Wireless Laptop Troubleshooting:\n" +
                "  1. Print a Hot-Swap Firewall & Mgmt Module in the Electronics Printer.\n" +
                "  2. Plug it into any open bay of a 1U Modular Network Chassis inside any 12U Rack on this Data Cable network.\n" +
                "  3. Return to this Security tab from a physically wired Desktop Computer to configure Network ID, PIN lock, Stealth mode, and 35 m wireless access.",
                MsrImGuiStyle.StatusWarn,
                badgeText: "AIR-GAPPED NETWORK",
                drawFooter: summary.OpenChassisUnit != null ? (Action)(() =>
                {
                    if (MsrImGuiWidgets.Button(
                            $"Inspect Open 1U Chassis ({summary.OpenChassisUnit.DisplayName}) ->##SecOpenChassis",
                            MsrImGuiStyle.ToneOrange))
                    {
                        ctx.InspectRack(summary.OpenChassisRack.ReferenceId, summary.OpenChassisUnit.ReferenceId);
                    }
                }) : null);
        }

        private void DrawLaptopReadOnlyView(MsrConsoleContext ctx, MsrFirewallModuleItem fw)
        {
            MsrImGuiWidgets.InfoBox(
                "LaptopReadOnlySec",
                "Security Policy Administration",
                "For multiplayer security, Firewall Network ID, PIN changes, wireless toggles, and token revocations can only be modified from a physically wired Desktop Computer on this Data Cable network.",
                MsrImGuiStyle.AccentCyan,
                badgeText: "READ-ONLY ON LAPTOP");

            ImGui.Spacing();
            MsrImGuiWidgets.SectionHeader("ACTIVE FIREWALL POLICY", "Live synced state", MsrImGuiStyle.AccentCyan);
            MsrImGuiWidgets.KeyValueTable("##LaptopSecSummary", 230f,
                new MsrKeyValueRow("Network ID", fw.MgmtNetworkId, MsrImGuiStyle.TextPrimary),
                new MsrKeyValueRow("PIN Protection", fw.HasPin ? "Enabled (Authenticated on this Laptop)" : "Disabled (Open Network)", fw.HasPin ? MsrImGuiStyle.StatusOk : MsrImGuiStyle.StatusWarn),
                new MsrKeyValueRow("Wireless Mgmt (35 m)", fw.WirelessEnabled ? "Enabled" : "Disabled (Direct Tap only)", fw.WirelessEnabled ? MsrImGuiStyle.StatusOk : MsrImGuiStyle.TextMuted),
                new MsrKeyValueRow("Stealth Mode (Hide ID)", fw.HideNetworkId ? "Hidden from wireless scans" : "Visible in wireless scans", MsrImGuiStyle.TextSecondary),
                new MsrKeyValueRow("Auth Token Epoch", $"#{fw.AuthEpoch}", MsrImGuiStyle.AccentCyan));

            ImGui.Spacing();
            int savedCnt = ctx.Motherboard != null ? ctx.Motherboard.SavedCredentialCount : 0;
            MsrImGuiWidgets.FramedCard(
                "LaptopCredsCard",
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
                            ? $"{savedCnt} saved network PIN token(s) cached on this handheld Laptop."
                            : "No saved PIN credentials stored on this Laptop.",
                        Mathf.Max(120f, ImGui.GetContentRegionAvail().x - padR));

                    if (savedCnt > 0)
                    {
                        ImGui.Spacing();
                        if (_confirm.IsPending(ConfirmForgetLaptopId))
                        {
                            if (MsrImGuiWidgets.Button("Confirm Forget All Saved PINs?##LapForgetConf", MsrImGuiStyle.ToneDanger))
                            {
                                _confirm.Clear();
                                ctx.Motherboard.ClearSavedCredentials();
                                _feedback.Show("Cleared all saved PIN credentials from this Laptop.", 4.5f, MsrImGuiStyle.StatusWarn);
                                ctx.RequestRefresh();
                            }
                            ImGui.SameLine();
                            if (MsrImGuiWidgets.Button("Keep##LapForgetKeep", MsrImGuiStyle.ToneDark))
                                _confirm.Clear();
                        }
                        else if (MsrImGuiWidgets.Button("Forget Saved PINs on This Laptop##LapForgetBtn", MsrImGuiStyle.ToneDanger))
                        {
                            _confirm.Arm(ConfirmForgetLaptopId, 6f);
                        }
                    }
                    _feedback.Draw(spacingBefore: true);
                });
        }

        private void DrawWiredAdminPolicyCard(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot snap,
            MsrFirewallModuleItem fw,
            MsrSecuritySummary summary)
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

            MsrImGuiWidgets.FramedCard(
                "WiredAdminPolicyCard",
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
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted,
                        "Changes sync immediately to the Hot-Swap Firewall Module across multiplayer and persist in your world save.");
                    ImGui.Spacing();

                    // Network ID
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, "Network ID (1–24 chars — broadcast name for wireless Laptops):");
                    ImGui.SetNextItemWidth(Mathf.Min(340f, availW));
                    ImGui.InputText("##SecNetId", ref _editNetworkId, 24);

                    ImGui.Spacing();

                    // Access PIN
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, "Access PIN (optional, up to 8 chars — leave blank for Open network):");
                    ImGuiInputTextFlags pinFlags = ImGuiInputTextFlags.CharsNoBlank;
                    if (!_showPin) pinFlags |= ImGuiInputTextFlags.Password;
                    ImGui.SetNextItemWidth(Mathf.Min(210f, availW * 0.52f));
                    ImGui.InputText("##SecPin", ref _editPin, 8, pinFlags);
                    ImGui.SameLine();
                    ImGui.Checkbox("Show PIN", ref _showPin);
                    ImGui.SameLine();
                    if (MsrImGuiWidgets.Button("Generate 4-Digit##SecGenPin", MsrImGuiStyle.ToneDark))
                    {
                        _editPin = UnityEngine.Random.Range(1000, 10000).ToString();
                        _showPin = true;
                    }

                    ImGui.Spacing();

                    // Wireless + Stealth
                    ImGui.Checkbox("Enable Wireless Laptop Management (35 m range)", ref _editWireless);
                    if (!_editWireless)
                    {
                        ImGui.SameLine();
                        if (snap.IsBridgedAirGapBroken)
                            MsrImGuiWidgets.Badge("BRIDGED LEAK", MsrImGuiStyle.StatusWarn);
                        else
                            MsrImGuiWidgets.Badge("AIR-GAPPED", MsrImGuiStyle.StatusOk);
                    }
                    ImGui.Checkbox("Hide Network ID (Stealth Mode — requires typing exact ID on Laptop)", ref _editHideId);
                    if (!_editWireless && _editHideId)
                    {
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted,
                            "  (Stealth flag saved, inactive while Wireless is OFF.)");
                    }

                    if (riskySave)
                    {
                        ImGui.Spacing();
                        string riskTxt = breaksBlackBox
                            ? $"WARNING: Saving this policy breaks Hardened Air-Gap (PIN ON + Wireless OFF) required by {summary.ActiveBlackBoxContracts} active Black-Box Defense contract(s) — payouts will suspend and SLA will decay!"
                            : $"WARNING: Clearing the Access PIN breaks Firewall PIN compliance required by {summary.ActiveFinancialContracts} active Financial Trading contract(s)!";
                        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + availW);
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.StatusErr, riskTxt);
                        ImGui.PopTextWrapPos();
                    }

                    ImGui.Spacing();
                    ImGui.Separator();
                    ImGui.Spacing();

                    if (riskySave && _confirm.IsPending(ConfirmRiskySaveId))
                    {
                        if (ctx.ControlButton("Confirm Risky Save?##SecRiskyConf", MsrImGuiStyle.ToneDanger))
                        {
                            _confirm.Clear();
                            CommitPolicy(ctx, fw);
                        }
                        ImGui.SameLine();
                        if (MsrImGuiWidgets.Button("Cancel##SecRiskyCanc", MsrImGuiStyle.ToneDark))
                            _confirm.Clear();
                    }
                    else
                    {
                        if (ctx.ControlButton(
                                dirty ? "Save Changes##SecSaveBtn" : "Save Policy##SecSaveBtn",
                                riskySave ? MsrImGuiStyle.ToneDanger : (dirty ? MsrImGuiStyle.ToneOk : MsrImGuiStyle.ToneDark)))
                        {
                            if (riskySave)
                            {
                                _confirm.Arm(ConfirmRiskySaveId, 6f);
                            }
                            else
                            {
                                _confirm.Clear();
                                CommitPolicy(ctx, fw);
                            }
                        }

                        if (dirty)
                        {
                            ImGui.SameLine();
                            if (MsrImGuiWidgets.Button("Revert##SecRevertBtn", MsrImGuiStyle.ToneDark))
                            {
                                _confirm.Clear();
                                LoadBufferFromFirewall(fw);
                                _feedback.Show("Reverted unsaved policy edits.", 3.5f, MsrImGuiStyle.TextSecondary);
                            }
                        }
                    }

                    _feedback.Draw(spacingBefore: true);
                });
        }

        private void DrawSessionCredentialsCard(
            MsrConsoleContext ctx,
            MsrFirewallModuleItem fw,
            MsrSecuritySummary summary)
        {
            MsrImGuiWidgets.FramedCard(
                "WiredSessionCredsCard",
                MsrImGuiStyle.CardBg,
                MsrImGuiStyle.Border,
                MsrImGuiStyle.AccentCyan,
                4f,
                padR =>
                {
                    float availW = Mathf.Max(160f, ImGui.GetContentRegionAvail().x - padR);
                    MsrImGuiWidgets.Badge("SESSION & TOKEN CONTROLS", MsrImGuiStyle.AccentCyan);
                    ImGui.SameLine();
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, $"Current Token Epoch #{fw.AuthEpoch}");

                    ImGui.Spacing();
                    ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + availW);
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary,
                        "Bumping the Auth Token Epoch immediately invalidates cached credentials on every handheld Laptop until operators re-enter the current PIN.");
                    ImGui.PopTextWrapPos();

                    ImGui.Spacing();

                    // Action 1: Rotate PIN & Revoke
                    if (_confirm.IsPending(ConfirmRotatePinId))
                    {
                        if (ctx.ControlButton("Confirm Rotate PIN?##SecRotConf", MsrImGuiStyle.ToneOrange))
                        {
                            _confirm.Clear();
                            string freshPin = UnityEngine.Random.Range(1000, 10000).ToString();
                            _editPin = freshPin;
                            _showPin = true;
                            ctx.Motherboard.SendRevokeAllLaptops(fw, freshPin);
                            _feedback.Show($"Rotated PIN to '{freshPin}' and revoked all Laptop sessions (Epoch #{fw.AuthEpoch}).", 5.0f, MsrImGuiStyle.StatusOk);
                            ctx.RequestRefresh();
                        }
                        ImGui.SameLine();
                        if (MsrImGuiWidgets.Button("Keep##SecRotKeep", MsrImGuiStyle.ToneDark))
                            _confirm.Clear();
                    }
                    else if (_confirm.IsPending(ConfirmRevokeLaptopsId))
                    {
                        if (ctx.ControlButton("Confirm Revoke All Laptops?##SecRevConf", MsrImGuiStyle.ToneDanger))
                        {
                            _confirm.Clear();
                            ctx.Motherboard.SendRevokeAllLaptops(fw, optionalNewPin: null);
                            _feedback.Show($"Revoked all remembered Laptop sessions (Epoch #{fw.AuthEpoch}).", 4.5f, MsrImGuiStyle.StatusOk);
                            ctx.RequestRefresh();
                        }
                        ImGui.SameLine();
                        if (MsrImGuiWidgets.Button("Keep##SecRevKeep", MsrImGuiStyle.ToneDark))
                            _confirm.Clear();
                    }
                    else if (_confirm.IsPending(ConfirmClearPinId))
                    {
                        bool breaksAny = summary.ActiveBlackBoxContracts > 0 || summary.ActiveFinancialContracts > 0;
                        if (ctx.ControlButton(
                                breaksAny ? "Confirm Clear PIN (Breaks Contracts!)?##SecClrConf" : "Confirm Clear PIN?##SecClrConf",
                                MsrImGuiStyle.ToneDanger))
                        {
                            _confirm.Clear();
                            _editPin = string.Empty;
                            ctx.Motherboard.SendApplyFirewallConfig(fw, _editNetworkId, string.Empty, _editWireless, _editHideId, bumpEpoch: true);
                            _feedback.Show("Cleared Access PIN — network is now open.", 4.5f, MsrImGuiStyle.StatusWarn);
                            ctx.RequestRefresh();
                        }
                        ImGui.SameLine();
                        if (MsrImGuiWidgets.Button("Keep##SecClrKeep", MsrImGuiStyle.ToneDark))
                            _confirm.Clear();
                    }
                    else
                    {
                        if (ctx.ControlButton("Rotate PIN & Revoke##SecRotBtn", MsrImGuiStyle.ToneOrange))
                            _confirm.Arm(ConfirmRotatePinId, 6f);
                        if (ImGui.IsItemHovered())
                            MsrImGuiWidgets.ShowTooltip("Generates a fresh random 4-digit PIN and revokes all saved Laptop sessions.");

                        ImGui.SameLine();
                        if (ctx.ControlButton("Revoke All Laptops##SecRevBtn", MsrImGuiStyle.ToneDanger))
                            _confirm.Arm(ConfirmRevokeLaptopsId, 6f);
                        if (ImGui.IsItemHovered())
                            MsrImGuiWidgets.ShowTooltip("Increments Auth Token Epoch so all handheld Laptops must re-authenticate.");

                        if (fw.HasPin)
                        {
                            ImGui.SameLine();
                            if (ctx.ControlButton("Clear PIN##SecClrBtn", MsrImGuiStyle.ToneDark))
                                _confirm.Arm(ConfirmClearPinId, 6f);
                            if (ImGui.IsItemHovered())
                            {
                                string clrTip = (summary.ActiveBlackBoxContracts > 0 || summary.ActiveFinancialContracts > 0)
                                    ? "WARNING: Clearing PIN will violate active Financial / Black-Box contracts!"
                                    : "Removes the Access PIN and switches this network back to Open Access.";
                                MsrImGuiWidgets.ShowTooltip(clrTip);
                            }
                        }
                    }
                });
        }

        private void HardenAllOnlineFirewalls(MsrConsoleContext ctx, MsrNetworkSnapshot snap, MsrFirewallModuleItem primaryFw)
        {
            if (ctx?.Motherboard == null || snap == null) return;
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
                _feedback.Show($"Hardened {hardenedCount} online Firewall module(s) (PIN ON + Wireless OFF).", 4.5f, MsrImGuiStyle.StatusOk);
                ctx.RequestRefresh();
            }
        }

        private void CommitPolicy(MsrConsoleContext ctx, MsrFirewallModuleItem fw)
        {
            ctx.Motherboard.SendApplyFirewallConfig(fw, _editNetworkId, _editPin, _editWireless, _editHideId, bumpEpoch: false);
            _editNetworkId = MsrFirewallModuleItem.SanitizeNetworkId(_editNetworkId);
            _editPin = MsrFirewallModuleItem.SanitizePin(_editPin);
            _feedback.Show("Security policy saved to Firewall Module.", 4.5f, MsrImGuiStyle.StatusOk);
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
    }
}
