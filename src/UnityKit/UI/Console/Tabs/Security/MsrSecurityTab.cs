using System.Collections.Generic;
using ImGuiNET;
using ModularServerRack.Models;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Snapshot-derived security context shared between <see cref="MsrSecurityPolicyView"/>
    /// and <see cref="MsrSecurityPostureView"/>.
    /// </summary>
    internal struct MsrSecuritySummary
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

    /// <summary>
    /// Tab 4: Modular Firewall &amp; Network Security NOC Console
    /// (4-card KPI Strip + 2-column Policy Administration &amp; Compliance / Hardware Inventory).
    /// </summary>
    internal sealed class MsrSecurityTab : IMsrConsoleTab
    {
        private readonly MsrSecurityPolicyView _policyView = new MsrSecurityPolicyView();
        private readonly MsrSecurityPostureView _postureView = new MsrSecurityPostureView();

        public MsrConsoleTabId Id => MsrConsoleTabId.Security;

        public string GetTabLabel(MsrConsoleContext ctx)
        {
            return (ctx.Snapshot != null && ctx.Snapshot.HasFirewall && ctx.Snapshot.HasPin)
                ? "Security (PIN)"
                : "Security";
        }

        public void OnComputerChanged(MsrConsoleContext ctx)
        {
            _policyView.Reset(ctx);
        }

        public void OnSnapshotRefreshed(MsrConsoleContext ctx)
        {
            _policyView.SyncFirewallEditBuffer(ctx);
        }

        public void OnViewOnlyEnforced(MsrConsoleContext ctx)
        {
            _policyView.ClearConfirmations();
        }

        public bool TryHandleEscape(MsrConsoleContext ctx)
        {
            return _policyView.TryHandleEscape();
        }

        public void OnClose(MsrConsoleContext ctx)
        {
            _policyView.ClearConfirmations();
        }

        public void Draw(MsrConsoleContext ctx)
        {
            MsrNetworkSnapshot snap = ctx.Snapshot;
            if (snap == null) return;

            MsrSecuritySummary summary = BuildSummary(snap);

            // =================================================================
            // 1. TOP 4-CARD SECURITY KPI STRIP
            // =================================================================
            DrawKpiStrip(snap, summary);
            ImGui.Spacing();

            // =================================================================
            // 2. RESPONSIVE 2-COLUMN NOC LAYOUT (POLICY LEFT | POSTURE & HW RIGHT)
            // =================================================================
            float availW = ImGui.GetContentRegionAvail().x;
            if (availW >= 820f)
            {
                float gap = ImGui.GetStyle().ItemSpacing.x;
                float leftW = Mathf.Floor((availW - gap) * 0.56f);

                if (ImGui.BeginChild("##SecLeftPane", new Vector2(leftW, 0f), false))
                    _policyView.Draw(ctx, summary);
                ImGui.EndChild();

                ImGui.SameLine();

                if (ImGui.BeginChild("##SecRightPane", new Vector2(0f, 0f), false))
                    _postureView.Draw(ctx, summary);
                ImGui.EndChild();
            }
            else
            {
                _policyView.Draw(ctx, summary);
                ImGui.Spacing();
                _postureView.Draw(ctx, summary);
            }
        }

        private static void DrawKpiStrip(MsrNetworkSnapshot snap, MsrSecuritySummary summary)
        {
            MsrFirewallModuleItem fw = snap.PrimaryFirewall;
            bool fwOnline = snap.HasFirewall && snap.PrimaryFirewallRackOnline;

            string levelVal = snap.IsBridgedAirGapBroken
                ? "Air-Gap Broken"
                : MsrHardwareSpecs.FormatSecurityLevelShort(snap.SecurityLevel);
            string levelSub = snap.SecurityLevel == MsrSecurityLevel.HardenedBlackBox
                ? "Black Box & Financial eligible"
                : snap.IsBridgedAirGapBroken
                    ? $"L2->L1 · {summary.UnhardenedOnlineFirewallCount} bridged FW unhardened"
                    : (fwOnline && snap.HasPin)
                        ? (fw.WirelessEnabled ? "Financial OK · Wireless active" : "Financial OK")
                        : fwOnline
                            ? "Open perimeter · Set PIN to harden"
                            : snap.HasFirewall
                                ? "Host rack standby — power ON"
                                : "Install Firewall in 1U Chassis";
            Vector4 levelCol = snap.SecurityLevel == MsrSecurityLevel.HardenedBlackBox ? MsrImGuiStyle.StatusOk
                             : snap.IsBridgedAirGapBroken ? (summary.ActiveBlackBoxContracts > 0 ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.StatusWarn)
                             : (fwOnline && snap.HasPin) ? MsrImGuiStyle.AccentCyan
                             : MsrImGuiStyle.StatusWarn;

            string pinVal = !snap.HasFirewall ? "NONE"
                          : fw.HasPin ? "PIN LOCKED"
                          : "OPEN ACCESS";
            string pinSub = !snap.HasFirewall
                ? "Unprotected cable network"
                : $"Auth Token Epoch #{fw.AuthEpoch}";
            Vector4 pinCol = !snap.HasFirewall ? MsrImGuiStyle.TextMuted
                           : fw.HasPin ? MsrImGuiStyle.AccentOrange
                           : MsrImGuiStyle.AccentCyan;

            string wifiVal, wifiSub;
            Vector4 wifiCol;
            if (!snap.HasFirewall)
            {
                wifiVal = "UNAVAILABLE";
                wifiSub = "Requires Firewall Module";
                wifiCol = MsrImGuiStyle.TextMuted;
            }
            else if (!fw.WirelessEnabled && summary.WirelessOnlineFirewallCount > 0)
            {
                wifiVal = "BRIDGED WIFI ON";
                wifiSub = $"Primary OFF · {summary.WirelessOnlineFirewallCount} bridged FW on WiFi";
                wifiCol = summary.ActiveBlackBoxContracts > 0 ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.StatusWarn;
            }
            else if (!fw.WirelessEnabled && snap.IsBridgedAirGapBroken)
            {
                wifiVal = "PRIMARY OFF";
                wifiSub = "Bridged FW missing Access PIN";
                wifiCol = summary.ActiveBlackBoxContracts > 0 ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.StatusWarn;
            }
            else
            {
                wifiVal = !fw.WirelessEnabled ? "AIR-GAPPED (OFF)"
                        : fw.HideNetworkId ? "STEALTH (35m)"
                        : "BROADCAST (35m)";
                wifiSub = !fw.WirelessEnabled
                    ? "Direct Crash-Cart Tap only"
                    : fw.HideNetworkId
                        ? $"Hidden ID '{fw.MgmtNetworkId}'"
                        : $"Visible ID '{fw.MgmtNetworkId}'";
                wifiCol = !fw.WirelessEnabled ? MsrImGuiStyle.StatusOk
                        : fwOnline ? MsrImGuiStyle.AccentCyan
                        : MsrImGuiStyle.StatusWarn;
            }

            string hwVal = !snap.HasFirewall ? "0 MODULES"
                         : fwOnline ? "FIREWALL ONLINE"
                         : "HOST STANDBY";
            string rackName = summary.PrimaryFwRack != null ? summary.PrimaryFwRack.DisplayName
                            : (snap.PrimaryFirewallRack != null ? snap.PrimaryFirewallRack.DisplayName : "No Host");
            string hwSub = !snap.HasFirewall
                ? $"{summary.NetworkChassisCount} Network Chassis on net"
                : $"{rackName} · {snap.TotalFirewallModules} module(s)";
            Vector4 hwCol = !snap.HasFirewall ? MsrImGuiStyle.StatusWarn
                          : fwOnline ? MsrImGuiStyle.StatusOk
                          : MsrImGuiStyle.StatusWarn;

            MsrImGuiWidgets.KpiStrip(
                new MsrKpiItem("SECURITY LEVEL", levelVal, levelSub, levelCol),
                new MsrKpiItem("ACCESS PIN", pinVal, pinSub, pinCol),
                new MsrKpiItem("WIRELESS MGMT", wifiVal, wifiSub, wifiCol),
                new MsrKpiItem("FIREWALL HARDWARE", hwVal, hwSub, hwCol));
        }

        private static MsrSecuritySummary BuildSummary(MsrNetworkSnapshot snap)
        {
            var s = new MsrSecuritySummary();
            if (snap == null) return s;

            List<MsrActiveContract> contracts = MsrHypervisorEngine.GetContractsForSnapshot(snap);
            for (int i = 0; i < contracts.Count; i++)
            {
                MsrActiveContract c = contracts[i];
                if (c.RequiresPinFirewall) s.ActiveFinancialContracts++;
                if (c.RequiresBlackBoxL2) s.ActiveBlackBoxContracts++;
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

                    bool hasEmptyBay = false;
                    for (int sl = 0; sl < unit.Slots.Count; sl++)
                    {
                        MsrSlotSnapshot slot = unit.Slots[sl];
                        if (!slot.IsOccupied)
                        {
                            hasEmptyBay = true;
                        }
                        else if (slot.InstalledKind == MsrComponentKind.FirewallModule && slot.FirewallRef != null)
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
                    }

                    if (hasEmptyBay && s.OpenChassisUnit == null)
                    {
                        s.OpenChassisRack = rack;
                        s.OpenChassisUnit = unit;
                    }
                }
            }

            return s;
        }
    }
}
