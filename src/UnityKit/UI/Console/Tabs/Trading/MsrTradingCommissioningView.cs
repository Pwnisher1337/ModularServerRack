using System;
using Assets.Scripts;
using ImGuiNET;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Trading Sub-Tab 2: Route Commissioning &amp; Trade Clearance Qualification Trials (T1 -> T4).
    /// Players can run and complete all Qualification Trials directly on their datacenter servers
    /// BEFORE building any Landing Pad; physical Pad/Hangar/Vending/Gas readiness is displayed cleanly
    /// alongside each route and enforced only when dispatching cargo shuttles.
    /// </summary>
    internal sealed class MsrTradingCommissioningView
    {
        private int _tierFilter; // 0 = All, 1..4 = specific Tier
        private bool _hideCommissioned;

        public void Reset()
        {
            _tierFilter = 0;
            _hideCommissioned = false;
        }

        public void Draw(MsrConsoleContext ctx, ref MsrTimedBanner feedback, Action<string> onTrialDeployed = null)
        {
            MsrNetworkSnapshot snap = ctx?.Snapshot;
            if (snap == null) return;

            // Helpful guidance banner
            MsrImGuiWidgets.InfoBox(
                "TradingCommInfo",
                "ROUTE COMMISSIONING — QUALIFICATION TRIALS",
                "Earn permanent zero-RNG orbital supply access by passing each Faction's server Qualification Trial. " +
                "No Landing Pad is required to start or complete trials — physical Pad Size, Breathable Hangar, " +
                "Refrigerated Vending, and Gas Pipe requirements are only verified when dispatching shuttles.",
                MsrImGuiStyle.AccentCyan,
                "NO PAD REQUIRED UPFRONT");
            ImGui.Spacing();

            // Tier filter strip
            DrawTierFilterButton("All Routes (8)", 0);
            ImGui.SameLine(0f, 5f);
            DrawTierFilterButton("Tier 1", 1);
            ImGui.SameLine(0f, 5f);
            DrawTierFilterButton("Tier 2", 2);
            ImGui.SameLine(0f, 5f);
            DrawTierFilterButton("Tier 3", 3);
            ImGui.SameLine(0f, 5f);
            DrawTierFilterButton("Tier 4", 4);
            ImGui.SameLine(0f, 14f);
            string hideLbl = _hideCommissioned ? "Hide Commissioned: ON##TrHideComm" : "Hide Commissioned: OFF##TrHideComm";
            if (MsrImGuiWidgets.Button(hideLbl, _hideCommissioned ? MsrImGuiStyle.TonePrimary : MsrImGuiStyle.ToneDark))
                _hideCommissioned = !_hideCommissioned;
            ImGui.Spacing();

            float availH = Mathf.Max(220f, ImGui.GetContentRegionAvail().y);
            if (!ImGui.BeginChild("##TradingCommissioningScroll", new Vector2(0f, availH), false))
            {
                ImGui.EndChild();
                return;
            }

            MsrTimedBanner localFb = feedback;
            for (int i = 0; i < MsrTradingCatalog.Routes.Length; i++)
            {
                MsrTradingRouteDef route = MsrTradingCatalog.Routes[i];
                if (_tierFilter > 0 && route.Tier != _tierFilter) continue;
                if (_hideCommissioned && MsrTradingEngine.IsRouteCommissioned(route.RouteId)) continue;

                DrawRouteCommissioningCard(ctx, snap, route, ref localFb, onTrialDeployed);
                ImGui.Spacing();
            }
            feedback = localFb;

            ImGui.EndChild();
        }

        private void DrawTierFilterButton(string label, int tier)
        {
            bool active = _tierFilter == tier;
            if (MsrImGuiWidgets.Button($"{label}##TrTierF_{tier}", active ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.ToneDark))
                _tierFilter = tier;
        }

        private static void DrawRouteCommissioningCard(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot snap,
            MsrTradingRouteDef route,
            ref MsrTimedBanner feedback,
            Action<string> onTrialDeployed)
        {
            bool commissioned = MsrTradingEngine.IsRouteCommissioned(route.RouteId);
            bool prereqMet = MsrTradingEngine.AreRoutePrereqsMet(route);
            MsrActiveContract activeTrial = commissioned ? null : MsrTradingEngine.FindActiveTrialContract(route.RouteId);
            bool hasMatchingPad = HasWiredPadMeetingRoute(snap, route);
            bool isCreative = !MsrUiRuntime.IsPreviewMode && WorldManager.IsCreative();

            Vector4 stripeCol = commissioned ? MsrImGuiStyle.StatusOk
                              : activeTrial != null ? MsrImGuiStyle.AccentCyan
                              : prereqMet ? MsrImGuiStyle.GetTierVec(route.Tier)
                              : MsrImGuiStyle.TextMuted;

            string statusBadge = commissioned ? "COMMISSIONED"
                               : activeTrial != null ? "TRIAL IN PROGRESS"
                               : prereqMet ? "READY TO QUALIFY"
                               : "PREREQ LOCKED";

            MsrTimedBanner localFb = feedback;

            MsrImGuiWidgets.FramedCard(
                $"CommCard_{route.RouteId}",
                MsrImGuiStyle.CardBg,
                activeTrial != null ? MsrImGuiStyle.AccentCyan : MsrImGuiStyle.Border,
                stripeCol,
                4f,
                padR =>
                {
                    // Header row
                    float badgeW = MsrImGuiWidgets.MeasureBadgeWidth(statusBadge) + padR + 6f;
                    MsrImGuiWidgets.Badge($"T{route.Tier}", MsrImGuiStyle.GetTierVec(route.Tier));
                    ImGui.SameLine(0f, 6f);
                    MsrImGuiWidgets.Badge(route.FactionTag, stripeCol);
                    ImGui.SameLine(0f, 8f);
                    string opName = route.TrialTitle;
                    int dashIdx = opName.IndexOf("—", StringComparison.Ordinal);
                    if (dashIdx >= 0 && dashIdx + 1 < opName.Length)
                        opName = opName.Substring(dashIdx + 1).Trim();
                    MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextPrimary,
                        $"{route.FactionName}  —  {route.RouteTitle}   ·   Op: {opName}",
                        Mathf.Max(160f, ImGui.GetContentRegionAvail().x - badgeW - 8f));
                    ImGui.SameLine();
                    MsrImGuiWidgets.AlignRight(badgeW, minGap: 8f);
                    MsrImGuiWidgets.Badge(statusBadge, stripeCol);

                    // Lore + Unlocks
                    float wrapW = Mathf.Max(200f, ImGui.GetContentRegionAvail().x - padR - 4f);
                    ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + wrapW);
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, route.LoreBrief);
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.AccentCyan, $"Permanent Unlock: {route.UnlockSummary}");
                    ImGui.PopTextWrapPos();
                    ImGui.Spacing();

                    // Two-column spec comparison: Qualification Trial (Server) vs Physical Logistics (Dispatch)
                    if (ImGui.BeginTable($"##CommSpec_{route.RouteId}", 2, ImGuiTableFlags.BordersInnerV | ImGuiTableFlags.SizingStretchSame))
                    {
                        ImGui.TableNextRow();
                        ImGui.TableNextColumn();
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.AccentOrange, "1. Qualification Trial (Server Workload · No Pad Needed)");
                        string modeTxt = route.TrialMode == MsrWorkloadMode.BatchJob
                            ? $"Batch Campaign ({route.BatchWorkUnits:F0} WU · {MsrConsoleFormatters.FormatTimeShort(route.BatchDeadlineSec)} deadline)"
                            : $"Qualification SLA ({route.SlaTermDays} Contract Day{(route.SlaTermDays == 1 ? "" : "s")})";
                        string gpuTxt = route.VmGpuCores > 0 ? $" · {route.VmGpuCores * route.TrialVmCount} vGPU" : string.Empty;
                        string secTxt = route.RequiresBlackBoxL2 ? "Hardened L2 (PIN + No WiFi)"
                                      : route.RequiresPinFirewall ? "L1 PIN Firewall"
                                      : "Standard WAN";
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, $"  Workload: {modeTxt}");
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary,
                            $"  Fleet: {route.TrialVmCount} VMs · {route.VmCpuCores * route.TrialVmCount} vCPU · {MsrHardwareSpecs.FormatCapacityGb(route.VmRamGb * route.TrialVmCount)}{gpuTxt}");
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary,
                            $"  SAN & Net: {MsrHardwareSpecs.FormatStorageTb(route.VmStorageTb * route.TrialVmCount + route.ExtraStorageTb)} · WAN T{route.MinWanTier}+ · {secTxt}");
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted,
                            $"  Reward: Permanent Trade Clearance + {route.ReputationReward} Rep XP (abort penalty-free)");

                        ImGui.TableNextColumn();
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.AccentCyan, "2. Physical Logistics Gate (Checked at Shuttle Dispatch)");
                        string padTxt = MsrTradingCatalog.FormatPadSize(route.MinPadSize);
                        string recTxt = route.IsGasTankerRoute ? "Landing Pad Gas Pump / Tank Connector"
                                      : route.RequiresRefrigeratedVending ? "Powered Refrigerated Vending Machine"
                                      : "Powered Vending Machine (100 slots)";
                        string atmTxt = route.RequiresBreathableHangar ? "Sealed Pressurized Breathable Hangar (20–200 kPa O2)" : "Vacuum / Outdoor Pad OK";
                        string l2Txt = route.RequiresL2SecurityForDispatch ? " · Hardened L2 Site" : string.Empty;
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, $"  Landing Pad: {padTxt} minimum{l2Txt}");
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, $"  Receiver: {recTxt}");
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, $"  Atmosphere: {atmTxt}");
                        MsrImGuiWidgets.TextColored(
                            hasMatchingPad ? MsrImGuiStyle.StatusOk : MsrImGuiStyle.TextMuted,
                            hasMatchingPad
                                ? "  Current Network Status: Matching wired pad READY now!"
                                : "  Current Network Status: Build later — does NOT block this trial.");

                        ImGui.EndTable();
                    }

                    ImGui.Spacing();

                    // Footer Action Row
                    if (commissioned)
                    {
                        if (MsrImGuiWidgets.Button($"Open {route.FactionName} Catalog ->##OpenCat_{route.RouteId}", MsrImGuiStyle.ToneOrange))
                        {
                            ctx.SelectedTradingRouteId = route.RouteId;
                            ctx.TradingSubTab = MsrTradingSubTab.SupplyCatalog;
                        }
                        if (isCreative)
                        {
                            ImGui.SameLine(0f, 8f);
                            if (ctx.ControlButton($"[Creative] Revoke##Rev_{route.RouteId}", MsrImGuiStyle.ToneDark))
                            {
                                ctx.Motherboard?.SendCreativeSetRouteCommissioned(route.RouteId, false);
                                localFb.Show($"Revoked '{route.RouteTitle}'.", 3.0f, MsrImGuiStyle.StatusWarn);
                                ctx.RequestRefresh();
                            }
                        }
                    }
                    else if (activeTrial != null)
                    {
                        float frac = activeTrial.Phase == MsrContractPhase.Downloading ? activeTrial.TransferFraction
                                   : activeTrial.Phase == MsrContractPhase.Uploading ? activeTrial.TransferFraction
                                   : activeTrial.Mode == MsrWorkloadMode.BatchJob ? activeTrial.BatchFraction
                                   : activeTrial.TermFraction;
                        string progTxt = activeTrial.Phase == MsrContractPhase.Downloading ? $"Downloading Workload {activeTrial.TransferFraction * 100f:F0}%"
                                       : activeTrial.Phase == MsrContractPhase.Uploading ? $"Uploading Certification Results {activeTrial.TransferFraction * 100f:F0}%"
                                       : activeTrial.Mode == MsrWorkloadMode.BatchJob ? $"Qualification Batch {activeTrial.BatchFraction * 100f:F0}% ({MsrConsoleFormatters.FormatTimeShort(activeTrial.BatchDeadlineRemainingSec)} left)"
                                       : $"Qualification SLA {activeTrial.TermFraction * 100f:F0}% · Health {activeTrial.SlaHealth:F0}% ({MsrCalendarAndMarketMath.FormatDaysShort(activeTrial.TermRemainingSeconds)} left)";

                        string jumpLbl = $"Inspect Active VMs##JmpTr_{route.RouteId}";
                        string abortLbl = $"Abort Trial##AbtTr_{route.RouteId}";
                        float btnsW = MsrImGuiWidgets.MeasureButtonWidth(jumpLbl) + MsrImGuiWidgets.MeasureButtonWidth(abortLbl) + 16f + padR;
                        float barW = Mathf.Max(180f, ImGui.GetContentRegionAvail().x - btnsW);

                        ImGui.PushItemWidth(barW);
                        MsrImGuiWidgets.UsageBar(frac, progTxt, MsrImGuiStyle.AccentCyan, height: 22f);
                        ImGui.PopItemWidth();

                        ImGui.SameLine(0f, 8f);
                        if (MsrImGuiWidgets.Button(jumpLbl, MsrImGuiStyle.TonePrimary))
                        {
                            ctx.SelectedContractId = activeTrial.ContractId;
                            ctx.OpenContracts(MsrContractsSubTab.Active);
                        }
                        ImGui.SameLine(0f, 6f);
                        if (ctx.ControlButton(abortLbl, MsrImGuiStyle.ToneDanger))
                        {
                            ctx.Motherboard?.SendCancelContract(activeTrial.ContractId, forceImmediate: true);
                            localFb.Show($"Aborted Qualification Trial '{route.TrialTitle}' (no penalty).", 4.0f, MsrImGuiStyle.StatusWarn);
                            ctx.RequestRefresh();
                        }
                    }
                    else if (!prereqMet)
                    {
                        MsrTradingRouteDef pre = MsrTradingCatalog.FindRoute(route.PrereqRouteId);
                        string preName = pre != null ? $"{pre.FactionName} — {pre.RouteTitle}" : route.PrereqRouteId;
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, $"Locked: Commission '{preName}' first.");
                        if (isCreative)
                        {
                            ImGui.SameLine(0f, 10f);
                            if (ctx.ControlButton($"[Creative] Unlock##UnlPr_{route.RouteId}", MsrImGuiStyle.ToneDark))
                            {
                                ctx.Motherboard?.SendCreativeSetRouteCommissioned(route.RouteId, true);
                                localFb.Show($"Commissioned '{route.RouteTitle}' (Creative).", 3.0f, MsrImGuiStyle.AccentCyan);
                                ctx.RequestRefresh();
                            }
                        }
                    }
                    else
                    {
                        string startLbl = $"Start Qualification Trial ->##StartTr_{route.RouteId}";
                        if (ctx.ControlButton(startLbl, MsrImGuiStyle.ToneOrange))
                        {
                            MsrContractOffer trialOffer = MsrTradingCatalog.BuildClearanceTrialOffer(route);
                            ctx.ContractDeployPopup.Open(trialOffer, onDeployed: msg =>
                            {
                                onTrialDeployed?.Invoke(msg);
                            });
                        }
                        ImGui.SameLine(0f, 10f);
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted,
                            "Opens Cluster & Site VLAN placement workbench (works on any Production cluster — no pad required)");

                        if (isCreative)
                        {
                            ImGui.SameLine(0f, 10f);
                            if (ctx.ControlButton($"[Creative] Unlock##UnlCr_{route.RouteId}", MsrImGuiStyle.ToneDark))
                            {
                                ctx.Motherboard?.SendCreativeSetRouteCommissioned(route.RouteId, true);
                                localFb.Show($"Commissioned '{route.RouteTitle}' (Creative).", 3.0f, MsrImGuiStyle.AccentCyan);
                                ctx.RequestRefresh();
                            }
                        }
                    }
                });

            feedback = localFb;
        }

        private static bool HasWiredPadMeetingRoute(MsrNetworkSnapshot snap, MsrTradingRouteDef route)
        {
            if (snap?.LandingPads == null || route == null) return false;
            for (int i = 0; i < snap.LandingPads.Count; i++)
            {
                MsrLandingPadSnapshot p = snap.LandingPads[i];
                if (p == null || !p.IsOperational) continue;
                if (p.MaxPadSize < route.MinPadSize) continue;
                if (route.RequiresBreathableHangar && !p.IsBreathableHangar) continue;
                if (route.IsGasTankerRoute)
                {
                    if (!p.HasGasConnector) continue;
                }
                else
                {
                    if (route.RequiresRefrigeratedVending && p.RefrigeratedVendingCount <= 0) continue;
                    if (!route.RequiresRefrigeratedVending && p.TotalVendingCount <= 0) continue;
                }
                return true;
            }
            return false;
        }
    }
}
