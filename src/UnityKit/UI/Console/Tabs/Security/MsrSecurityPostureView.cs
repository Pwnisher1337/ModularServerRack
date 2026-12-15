using System.Collections.Generic;
using ImGuiNET;
using ModularServerRack.Models;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Security Right Column: Live Hosting Policy Compliance checklist (Standard, Financial Trading,
    /// Black-Box Defense with active contract counts) and Installed Firewall Hardware inventory
    /// with Inspect and Locate shortcuts.
    /// </summary>
    internal sealed class MsrSecurityPostureView
    {
        private readonly List<MsrChecklistRow> _complianceRows = new List<MsrChecklistRow>(4);

        public void Draw(MsrConsoleContext ctx, MsrSecuritySummary summary)
        {
            MsrNetworkSnapshot snap = ctx.Snapshot;
            if (snap == null) return;

            DrawHostingComplianceSection(ctx, snap, summary);
            ImGui.Spacing();
            DrawFirewallHardwareSection(ctx, snap, summary);
        }

        private void DrawHostingComplianceSection(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot snap,
            MsrSecuritySummary summary)
        {
            MsrImGuiWidgets.BadgedSectionHeader(
                "HOSTING POLICY COMPLIANCE",
                "Network-wide contract security eligibility",
                snap.IsBridgedAirGapBroken ? "Air-Gap Broken" : MsrHardwareSpecs.FormatSecurityLevelShort(snap.SecurityLevel),
                snap.SecurityLevel == MsrSecurityLevel.HardenedBlackBox ? MsrImGuiStyle.StatusOk
                    : snap.IsBridgedAirGapBroken ? (summary.ActiveBlackBoxContracts > 0 ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.StatusWarn)
                    : snap.HasFirewall ? MsrImGuiStyle.AccentCyan
                    : MsrImGuiStyle.StatusWarn,
                "Hosting paths check this Data Cable network's active Firewall policy (and bridged Firewall modules) in real time.",
                MsrImGuiStyle.UnitNetwork);
            ImGui.Spacing();

            bool fwOnline = snap.HasFirewall && snap.PrimaryFirewallRackOnline;
            bool finOk = fwOnline && snap.HasPin;
            bool bbOk = snap.SecurityLevel == MsrSecurityLevel.HardenedBlackBox;

            _complianceRows.Clear();

            // 1. Standard Hosting
            _complianceRows.Add(MsrChecklistRow.Create(
                ok: true,
                badgeText: "OK",
                requirement: "Standard Hosting (6 Paths)",
                needed: "No Firewall req.",
                actual: fwOnline ? "Encrypted Perimeter active" : "Allowed on Air-Gapped net"));

            // 2. Financial Trading (PIN ON)
            string finBadge = finOk ? "OK"
                            : !snap.HasFirewall ? "NO FW"
                            : !fwOnline ? "STANDBY"
                            : "NO PIN";
            string finActual = finOk
                ? (summary.ActiveFinancialContracts > 0 ? $"Compliant · {summary.ActiveFinancialContracts} active contract(s)" : "Eligible for Financial offers")
                : (summary.ActiveFinancialContracts > 0
                    ? $"BREACH RISK ({summary.ActiveFinancialContracts} active) — Enable PIN!"
                    : (!snap.HasFirewall ? "Install Firewall + enable PIN" : !fwOnline ? "Power ON Firewall rack" : "Set Access PIN on left"));
            _complianceRows.Add(MsrChecklistRow.Create(
                ok: finOk,
                badgeText: finBadge,
                requirement: "5. Financial Trading",
                needed: "Firewall + PIN ON",
                actual: finActual,
                failActualColor: summary.ActiveFinancialContracts > 0 ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.StatusWarn));

            // 3. Black-Box Defense (PIN ON + Wireless OFF)
            string bbBadge = bbOk ? "OK"
                           : !snap.HasFirewall ? "NO FW"
                           : !fwOnline ? "STANDBY"
                           : snap.IsBridgedAirGapBroken ? "BRIDGED"
                           : !snap.HasPin ? "NO PIN"
                           : "WIFI ON";
            string bbActual = bbOk
                ? (summary.ActiveBlackBoxContracts > 0 ? $"Hardened · {summary.ActiveBlackBoxContracts} active contract(s)" : "Eligible for Black-Box offers")
                : snap.IsBridgedAirGapBroken
                    ? (summary.ActiveBlackBoxContracts > 0
                        ? $"BREACH RISK ({summary.ActiveBlackBoxContracts} active) — Bridged wireless/unsecured firewall!"
                        : "Air-gap broken (bridged wireless/unsecured firewall)")
                    : (summary.ActiveBlackBoxContracts > 0
                        ? $"BREACH RISK ({summary.ActiveBlackBoxContracts} active) — Set PIN ON + WiFi OFF!"
                        : (!snap.HasFirewall ? "Install Firewall + PIN + WiFi OFF"
                            : !fwOnline ? "Power ON Firewall rack"
                            : !snap.HasPin ? "Enable PIN + turn Wireless OFF"
                            : "Turn Wireless OFF (Air-Gap)"));
            _complianceRows.Add(MsrChecklistRow.Create(
                ok: bbOk,
                badgeText: bbBadge,
                requirement: "8. Black-Box Defense",
                needed: "PIN ON + WiFi OFF",
                actual: bbActual,
                failActualColor: summary.ActiveBlackBoxContracts > 0 ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.StatusWarn));

            MsrImGuiWidgets.StatusChecklistTable(
                "##SecComplianceTbl",
                _complianceRows,
                requirementHeader: "Hosting Class",
                neededHeader: "Policy Required",
                actualHeader: "Live Status",
                widestBadgeHint: "STANDBY");

            ImGui.Spacing();
            if (MsrImGuiWidgets.Button("Active Contracts ->##SecJumpActCon", MsrImGuiStyle.ToneDark))
                ctx.OpenContracts(MsrContractsSubTab.Active);
            ImGui.SameLine();
            if (MsrImGuiWidgets.Button("Browse Offers ->##SecJumpOffCon", MsrImGuiStyle.TonePrimary))
                ctx.OpenContracts(MsrContractsSubTab.Offers);
        }

        private static void DrawFirewallHardwareSection(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot snap,
            MsrSecuritySummary summary)
        {
            string hint = snap.IsBridgedAirGapBroken
                ? $"Air-gap broken · {summary.UnhardenedOnlineFirewallCount}/{summary.OnlineFirewallCount} online FW unhardened"
                : snap.TotalFirewallModules > 1
                    ? $"{snap.TotalFirewallModules} modules detected · Lowest online RefId is Primary"
                    : snap.TotalFirewallModules == 1
                        ? "1 Firewall module seated on this Data Cable network"
                        : $"{summary.NetworkChassisCount} 1U Network Chassis on network";

            MsrImGuiWidgets.SectionHeader($"FIREWALL HARDWARE ({snap.TotalFirewallModules})", hint, MsrImGuiStyle.UnitNetwork);
            ImGui.Spacing();

            if (snap.TotalFirewallModules == 0)
            {
                MsrImGuiWidgets.InfoBox(
                    "NoFwHardwareBox",
                    "No Firewall Modules Installed",
                    summary.NetworkChassisCount > 0
                        ? $"Detected {summary.NetworkChassisCount} 1U Network Chassis on this network. Insert a Hot-Swap Firewall & Mgmt Module into any open bay to enable PIN protection & wireless management."
                        : "Mount a 1U Modular Network Chassis inside any 12U Rack on this Data Cable network, then plug in a Hot-Swap Firewall & Mgmt Module.",
                    MsrImGuiStyle.TextSecondary);
                return;
            }

            ImGuiStylePtr st = ImGui.GetStyle();
            float roleW = Mathf.Max(92f, MsrImGuiWidgets.MeasureBadgeWidth("SECONDARY") + st.CellPadding.x * 2f + 6f);
            float stateW = Mathf.Max(94f, MsrImGuiWidgets.MeasureBadgeWidth("UNSECURED") + st.CellPadding.x * 2f + 6f);
            float actW = MsrImGuiWidgets.MeasureButtonWidth("Inspect") + MsrImGuiWidgets.MeasureButtonWidth("Locate") + st.ItemSpacing.x + st.CellPadding.x * 2f + 12f;

            ImGuiTableFlags flags = ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg |
                                    ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.PadOuterX;

            if (ImGui.BeginTable("##SecFwHardwareTbl", 4, flags))
            {
                ImGui.TableSetupColumn("Role", ImGuiTableColumnFlags.WidthFixed, roleW);
                ImGui.TableSetupColumn("Rack & Chassis", ImGuiTableColumnFlags.WidthStretch, 1.4f);
                ImGui.TableSetupColumn("Status", ImGuiTableColumnFlags.WidthFixed, stateW);
                ImGui.TableSetupColumn("Actions", ImGuiTableColumnFlags.WidthFixed, actW);
                ImGui.TableHeadersRow();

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

                            ImGui.PushID($"fwrow_{idx++}_{slot.FirewallRef.ReferenceId}");
                            ImGui.TableNextRow(ImGuiTableRowFlags.None, rH);

                            ImGui.TableSetColumnIndex(0);
                            if (isPrimary)
                                MsrImGuiWidgets.Badge("PRIMARY", MsrImGuiStyle.StatusOk);
                            else if (online)
                                MsrImGuiWidgets.Badge("SECONDARY", MsrImGuiStyle.AccentCyan);
                            else
                                MsrImGuiWidgets.Badge("STANDBY", MsrImGuiStyle.TextMuted);

                            ImGui.TableSetColumnIndex(1);
                            MsrFirewallModuleItem fwRef = slot.FirewallRef;
                            string polTxt = $"PIN {(fwRef.HasPin ? "ON" : "OFF")} · WiFi {(fwRef.WirelessEnabled ? "ON" : "OFF")}";
                            string locTxt = $"{rack.DisplayName}  ·  {unit.DisplayName} ({slot.SlotLabel})  ·  {polTxt}";
                            MsrImGuiWidgets.TextEllipsis(
                                isPrimary ? MsrImGuiStyle.TextPrimary : MsrImGuiStyle.TextSecondary,
                                locTxt,
                                Mathf.Max(80f, ImGui.GetContentRegionAvail().x),
                                $"{locTxt}\nNetwork ID: '{fwRef.MgmtNetworkId}'  ·  Epoch #{fwRef.AuthEpoch}");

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
                            else if (fwHardened)
                            {
                                MsrImGuiWidgets.Badge("HARDENED", MsrImGuiStyle.StatusOk);
                            }
                            else
                            {
                                MsrImGuiWidgets.Badge("ONLINE", MsrImGuiStyle.StatusOk);
                            }

                            ImGui.TableSetColumnIndex(3);
                            if (MsrImGuiWidgets.Button("Inspect##FwInsp", MsrImGuiStyle.ToneDark))
                                ctx.InspectRack(rack.ReferenceId, unit.ReferenceId);
                            ImGui.SameLine();
                            MsrLocateButton.DrawUnitButton("FwLoc", rack, unit);

                            ImGui.PopID();
                        }
                    }
                }

                ImGui.EndTable();
            }
        }
    }
}
