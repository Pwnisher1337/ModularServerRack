using System;
using System.Collections.Generic;
using ImGuiNET;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Overview Right Column (~42% width): Live Operations Pulse uniting a roomy 2-panel
    /// 60s rolling telemetry strip (with Pop-Out), prioritized Active Contracts &amp; Deadlines,
    /// and the Living R&amp;D Pipeline summary.
    /// </summary>
    internal sealed class MsrOverviewSidebarView
    {
        private const int MaxContractPulseRows = 4;

        private bool _fabricTelemetryMode;
        private readonly List<MsrActiveContract> _sortedContracts = new List<MsrActiveContract>(16);

        public void Reset()
        {
            _fabricTelemetryMode = false;
            _sortedContracts.Clear();
        }

        public void Draw(
            MsrConsoleContext ctx,
            MsrNetworkLiveSummary live,
            List<MsrActiveContract> netContracts)
        {
            MsrNetworkSnapshot snap = ctx?.Snapshot;
            if (snap == null) return;

            // =================================================================
            // 1. ROOMY 2-PANEL LIVE TELEMETRY + POP-OUT
            // =================================================================
            DrawLiveTelemetrySection(ctx, snap, ctx.Telemetry);
            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();

            // =================================================================
            // 2. ACTIVE CONTRACTS & DEADLINES PULSE
            // =================================================================
            DrawContractsPulseSection(ctx, netContracts);
            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();

            // =================================================================
            // 3. LIVING R&D PIPELINE
            // =================================================================
            DrawResearchSection(ctx);
        }

        private void DrawLiveTelemetrySection(MsrConsoleContext ctx, MsrNetworkSnapshot snap, MsrTelemetrySampler sampler)
        {
            if (sampler == null) return;

            float sp = ImGui.GetStyle().ItemSpacing.x;
            const string m0Lbl = "Compute##OvTelM0";
            const string m1Lbl = "Fabric##OvTelM1";
            bool popOpen = ctx.TelemetryPopup != null && ctx.TelemetryPopup.IsOpen;
            string popLbl = popOpen ? "Close Popout##OvTelPop" : "Pop Out##OvTelPop";
            float rightW = MsrImGuiWidgets.MeasureButtonWidth(m0Lbl) + sp +
                           MsrImGuiWidgets.MeasureButtonWidth(m1Lbl) + sp +
                           MsrImGuiWidgets.MeasureButtonWidth(popLbl) + 2f;

            MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, "LIVE TELEMETRY (60s)");
            ImGui.SameLine();
            MsrImGuiWidgets.AlignRight(rightW, minGap: 6f);
            if (MsrImGuiWidgets.Button(m0Lbl, !_fabricTelemetryMode ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.ToneDark))
                _fabricTelemetryMode = false;
            ImGui.SameLine();
            if (MsrImGuiWidgets.Button(m1Lbl, _fabricTelemetryMode ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.ToneDark))
                _fabricTelemetryMode = true;
            ImGui.SameLine();
            if (MsrImGuiWidgets.Button(popLbl, popOpen ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.TonePrimary))
                ctx.TelemetryPopup?.Toggle();

            ImGui.Spacing();

            const float plotH = 90f;
            if (ImGui.BeginTable("##OvPulseTelemetryTbl", 2, ImGuiTableFlags.SizingStretchSame))
            {
                ImGui.TableNextRow();
                if (!_fabricTelemetryMode)
                {
                    ImGui.TableSetColumnIndex(0);
                    MsrImGuiCharts.TimeSeriesPlot(
                        "OvPulseUtil",
                        "Compute",
                        plotH,
                        0f,
                        100f,
                        "%",
                        warnThreshold: 90f,
                        new MsrChartSeriesSpec("CPU", sampler.CpuUtilPct, MsrImGuiStyle.UnitCompute),
                        new MsrChartSeriesSpec("RAM", sampler.RamUtilPct, MsrImGuiStyle.AccentCyan));

                    ImGui.TableSetColumnIndex(1);
                    float peakKw = Mathf.Max(1f, snap.TotalPeakWatts / 1000f);
                    MsrImGuiCharts.TimeSeriesPlot(
                        "OvPulsePower",
                        $"Power ({snap.MaxRackTempC:F0}°C)",
                        plotH,
                        0f,
                        Mathf.Max(peakKw * 1.10f, sampler.PowerKw.Max * 1.15f),
                        " kW",
                        warnThreshold: float.NaN,
                        new MsrChartSeriesSpec("Draw", sampler.PowerKw, MsrImGuiStyle.AccentOrange));
                }
                else
                {
                    ImGui.TableSetColumnIndex(0);
                    float netMax = Mathf.Max(1f, Mathf.Max(snap.TotalWanBandwidthGbps, Mathf.Max(sampler.WanGbps.Max, sampler.LanGbps.Max)) * 1.15f);
                    float wanWarn = snap.TotalWanBandwidthGbps > 0.01f ? snap.TotalWanBandwidthGbps : float.NaN;
                    MsrImGuiCharts.TimeSeriesPlot(
                        "OvPulseNet",
                        "Network",
                        plotH,
                        0f,
                        netMax,
                        " Gbps",
                        warnThreshold: wanWarn,
                        new MsrChartSeriesSpec("WAN", sampler.WanGbps, MsrImGuiStyle.AccentCyan),
                        new MsrChartSeriesSpec("LAN", sampler.LanGbps, MsrImGuiStyle.UnitNetwork));

                    ImGui.TableSetColumnIndex(1);
                    float revMax = Mathf.Max(100f, sampler.SlaIncomePerHr.Max * 1.15f);
                    MsrImGuiCharts.TimeSeriesPlot(
                        "OvPulseRev",
                        "Revenue",
                        plotH,
                        0f,
                        revMax,
                        " Cr/hr",
                        warnThreshold: float.NaN,
                        valueFormat: "N0",
                        new MsrChartSeriesSpec("SLA", sampler.SlaIncomePerHr, MsrImGuiStyle.AccentOrange));
                }
                ImGui.EndTable();
            }
        }

        private void DrawContractsPulseSection(MsrConsoleContext ctx, List<MsrActiveContract> netContracts)
        {
            int activeCount = netContracts != null ? netContracts.Count : 0;
            float mktMult = MsrGlobalMarketEngine.CompositeMarketMultiplier;
            string jumpLbl = activeCount > 0 ? "Contracts ->##OvConJump" : "Offers ->##OvOffJump";
            float jumpW = MsrImGuiWidgets.MeasureButtonWidth(jumpLbl) + 2f;

            MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, $"ACTIVE CONTRACTS ({activeCount})");
            ImGui.SameLine(0f, 8f);
            Vector4 mktCol = mktMult >= 1.06f ? MsrImGuiStyle.StatusOk : mktMult <= 0.94f ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.TextMuted;
            MsrImGuiWidgets.TextColored(mktCol, $"Market {mktMult:F2}x");
            ImGui.SameLine();
            MsrImGuiWidgets.AlignRight(jumpW, minGap: 6f);
            if (MsrImGuiWidgets.Button(jumpLbl, activeCount > 0 ? MsrImGuiStyle.ToneDark : MsrImGuiStyle.TonePrimary))
                ctx.OpenContracts(activeCount > 0 ? MsrContractsSubTab.Active : MsrContractsSubTab.Offers);

            ImGui.Spacing();

            if (activeCount == 0)
            {
                int offerCount = MsrHypervisorEngine.AvailableOffers.Count;
                MsrImGuiWidgets.FramedCard(
                    "OvNoContractsCard",
                    MsrImGuiStyle.CardBg,
                    MsrImGuiStyle.BorderSubtle,
                    MsrImGuiStyle.TextMuted,
                    3.5f,
                    padR =>
                    {
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary,
                            "No active client contracts on this datacenter.");
                        ImGui.Spacing();
                        if (MsrImGuiWidgets.Button($"Browse Available Offers ({offerCount}) ->##OvEmptyOff", MsrImGuiStyle.TonePrimary))
                            ctx.OpenContracts(MsrContractsSubTab.Offers);
                    });
                return;
            }

            _sortedContracts.Clear();
            for (int i = 0; i < netContracts.Count; i++)
                _sortedContracts.Add(netContracts[i]);

            _sortedContracts.Sort((a, b) =>
            {
                int pa = GetContractUrgencyRank(a);
                int pb = GetContractUrgencyRank(b);
                if (pa != pb) return pa.CompareTo(pb);
                return b.CurrentPayoutPerCycle.CompareTo(a.CurrentPayoutPerCycle);
            });

            ImDrawListPtr dl = ImGui.GetWindowDrawList();
            float cardW = Mathf.Max(220f, ImGui.GetContentRegionAvail().x);
            float cardH = Mathf.Ceil(MsrImGuiWidgets.LineHeight * 2f + 17f);
            int limit = Math.Min(MaxContractPulseRows, _sortedContracts.Count);

            for (int i = 0; i < limit; i++)
            {
                MsrActiveContract c = _sortedContracts[i];
                if (i > 0) ImGui.Dummy(new Vector2(0f, 3f));
                if (DrawContractPulseCard(dl, c, i, cardW, cardH))
                    ctx.OpenContract(c.ContractId);
            }

            if (_sortedContracts.Count > MaxContractPulseRows)
            {
                int rem = _sortedContracts.Count - MaxContractPulseRows;
                ImGui.Spacing();
                if (MsrImGuiWidgets.Button($"+{rem} more active contract{(rem == 1 ? "" : "s")} ->##OvMoreCon", MsrImGuiStyle.ToneDark))
                    ctx.OpenContracts(MsrContractsSubTab.Active);
            }
        }

        private static int GetContractUrgencyRank(MsrActiveContract c)
        {
            if (c.IsDedicatedFloorBreached || c.SlaHealth < MsrHypervisorEngine.SlaPayoutMinHealth || c.SlaFaultSeverity == MsrSlaFaultSeverity.SevereFault)
                return 0;
            if (c.PendingOrder != null || c.RenewalState == MsrRenewalState.OfferPending)
                return 1;
            if (c.RunningVmCount < c.ActiveVmCount)
                return 2;
            if (c.Mode == MsrWorkloadMode.BatchJob)
                return 3;
            return 4;
        }

        private static bool DrawContractPulseCard(ImDrawListPtr dl, MsrActiveContract c, int idx, float width, float height)
        {
            bool isCritical = c.IsDedicatedFloorBreached || c.SlaHealth < MsrHypervisorEngine.SlaPayoutMinHealth || c.SlaFaultSeverity == MsrSlaFaultSeverity.SevereFault;
            bool hasAction = c.PendingOrder != null || c.RenewalState == MsrRenewalState.OfferPending;
            bool isDegraded = !isCritical && (c.RunningVmCount < c.ActiveVmCount || c.SlaFaultSeverity == MsrSlaFaultSeverity.MildTrouble);

            Vector4 dotCol = isCritical ? MsrImGuiStyle.StatusErr
                           : (isDegraded || hasAction) ? MsrImGuiStyle.StatusWarn
                           : c.Mode == MsrWorkloadMode.BatchJob ? MsrImGuiStyle.AccentCyan
                           : MsrImGuiStyle.StatusOk;

            string rightText;
            Vector4 rightCol;
            if (isCritical)
            {
                float breachEta = MsrWorkloadSlaEvaluator.EstimateSecondsToBreach(c);
                rightText = !float.IsInfinity(breachEta) && breachEta > 0.5f
                    ? $"SLA {c.SlaHealth:F0}% · {MsrConsoleFormatters.FormatTimeShort(breachEta)}"
                    : $"SLA {c.SlaHealth:F0}%!";
                rightCol = MsrImGuiStyle.StatusErr;
            }
            else if (c.PendingOrder != null)
            {
                rightText = c.PendingOrder.IsScaleUp ? "!SCALE-UP" : "!SCALE-DN";
                rightCol = MsrImGuiStyle.StatusWarn;
            }
            else if (c.RenewalState == MsrRenewalState.OfferPending)
            {
                rightText = $"RENEW {MsrCalendarAndMarketMath.FormatDaysShort(c.TermRemainingSeconds)}";
                rightCol = MsrImGuiStyle.AccentOrange;
            }
            else if (c.Mode == MsrWorkloadMode.BatchJob)
            {
                rightText = $"Batch {c.BatchFraction * 100f:F0}%";
                rightCol = MsrImGuiStyle.AccentCyan;
            }
            else
            {
                float effMult = MsrGlobalMarketEngine.GetContractEffectiveRateMultiplier(c);
                int liveRate = MsrMeteredBilling.GetDisplayLiveSlaRateInt(c, MsrDifficultyProfile.EffectivePayoutMult, effMult);
                rightText = $"+{liveRate:N0}/hr";
                rightCol = MsrImGuiStyle.AccentOrange;
            }

            Vector2 pMin = ImGui.GetCursorScreenPos();
            Vector2 pMax = new Vector2(pMin.x + width, pMin.y + height);
            bool clicked = ImGui.InvisibleButton($"##OvConCard_{idx}_{c.ContractId}", new Vector2(width, height));
            bool hovered = ImGui.IsItemHovered();

            Vector4 bg = hovered ? MsrImGuiStyle.CardHoverBg : MsrImGuiStyle.CardBg;
            Vector4 bd = hovered ? dotCol : (isCritical ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.BorderSubtle);

            dl.AddRectFilled(pMin, pMax, MsrImGuiStyle.ToU32(bg), 4f);
            if (isCritical || hasAction)
                dl.AddRectFilled(pMin, new Vector2(pMin.x + 3f, pMax.y), MsrImGuiStyle.ToU32(dotCol), 4f);
            dl.AddRect(pMin, pMax, MsrImGuiStyle.ToU32(bd), 4f, ImDrawFlags.None, 1f);

            float lh = MsrImGuiWidgets.LineHeight;
            float y1 = pMin.y + 5f;
            float y2 = y1 + lh + 2f;
            float xL = pMin.x + 11f;

            // Line 1: dot + title + right highlight
            dl.AddCircleFilled(new Vector2(xL + 2f, y1 + lh * 0.5f), 3.2f, MsrImGuiStyle.ToU32(dotCol));
            float rW = ImGui.CalcTextSize(rightText).x;
            float titleBudget = Mathf.Max(60f, width - 24f - rW - 10f);
            dl.AddText(new Vector2(xL + 9f, y1), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextPrimary),
                MsrImGuiWidgets.TruncateToWidth(c.Title, titleBudget));
            dl.AddText(new Vector2(pMax.x - 9f - rW, y1), MsrImGuiStyle.ToU32(rightCol), rightText);

            // Line 2: cluster · VMs · remaining term/deadline
            string timePart = c.Mode == MsrWorkloadMode.BatchJob
                ? $"{MsrConsoleFormatters.FormatTimeShort(c.BatchDeadlineRemainingSec)} left"
                : $"{MsrCalendarAndMarketMath.FormatDaysShort(c.TermRemainingSeconds)} left";
            string sub = $"{c.GroupName} · {c.RunningVmCount}/{c.ActiveVmCount} VMs · {timePart}";
            dl.AddText(new Vector2(xL + 9f, y2), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextMuted),
                MsrImGuiWidgets.TruncateToWidth(sub, width - 26f));

            // Subtle 2.5px bottom progress micro-bar (Batch or Term completion)
            float prog = c.Mode == MsrWorkloadMode.BatchJob ? c.BatchFraction : c.TermFraction;
            if (prog > 0.005f)
            {
                float barY = pMax.y - 3f;
                dl.AddRectFilled(new Vector2(pMin.x + 3f, barY), new Vector2(pMax.x - 1f, pMax.y - 0.5f),
                    MsrImGuiStyle.ToU32(new Vector4(dotCol.x, dotCol.y, dotCol.z, 0.14f)), 2f);
                float fillW = Mathf.Max(4f, (width - 4f) * Mathf.Clamp01(prog));
                dl.AddRectFilled(new Vector2(pMin.x + 3f, barY), new Vector2(pMin.x + 3f + fillW, pMax.y - 0.5f),
                    MsrImGuiStyle.ToU32(new Vector4(dotCol.x, dotCol.y, dotCol.z, 0.65f)), 2f);
            }

            return clicked;
        }

        private static void DrawResearchSection(MsrConsoleContext ctx)
        {
            var activeList = MsrResearchEngine.FillActiveNodes();
            MsrResearchNode primary = activeList.Count > 0 ? activeList[0] : null;
            int totalNodes = MsrResearchEngine.Nodes.Length;
            int unlocked = MsrResearchEngine.CountUnlockedNodes();
            int verifying = MsrResearchEngine.CountVerifyingNodes();
            float speedMult = MsrDifficultyProfile.EffectiveResearchSpeedMult;
            float worldRpPerSec = MsrResearchEngine.TotalWorldRpPerSec * speedMult;

            float activeRpSum = 0f;
            for (int ai = 0; ai < activeList.Count; ai++)
                activeRpSum += activeList[ai].LiveRpPerSec * speedMult;
            float displayRp = Mathf.Max(worldRpPerSec, activeRpSum);

            bool anyStalled = MsrResearchEngine.AnyActiveStorageStalled();
            string jumpLbl = "Research ->##OvRdJump";
            float jumpW = MsrImGuiWidgets.MeasureButtonWidth(jumpLbl) + 2f;

            string rdStat = anyStalled ? "SAN FULL!"
                          : displayRp > 0.1f ? $"{displayRp:F0} RP/s"
                          : activeList.Count > 0 ? $"{activeList.Count} Active"
                          : verifying > 0 ? $"{verifying} Verifying"
                          : "Idle";
            Vector4 rdStatCol = anyStalled ? MsrImGuiStyle.StatusErr
                              : (displayRp > 0.1f || activeList.Count > 0) ? MsrImGuiStyle.AccentCyan
                              : verifying > 0 ? MsrImGuiStyle.StatusOk
                              : MsrImGuiStyle.TextMuted;

            MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, $"LIVING R&D ({unlocked}/{totalNodes})");
            ImGui.SameLine(0f, 8f);
            MsrImGuiWidgets.TextColored(rdStatCol, rdStat);
            ImGui.SameLine();
            MsrImGuiWidgets.AlignRight(jumpW, minGap: 6f);
            if (MsrImGuiWidgets.Button(jumpLbl, MsrImGuiStyle.ToneDark))
                ctx.OpenResearch();

            ImGui.Spacing();

            if (activeList.Count > 0)
            {
                Vector4 accent = anyStalled ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.AccentOrange;
                MsrImGuiWidgets.FramedCard(
                    "OvRdActiveCard",
                    MsrImGuiStyle.CardBg,
                    MsrImGuiStyle.BorderSubtle,
                    accent,
                    3.5f,
                    padR =>
                    {
                        for (int ai = 0; ai < activeList.Count; ai++)
                        {
                            MsrResearchNode active = activeList[ai];
                            if (ai > 0) ImGui.Spacing();

                            string title = activeList.Count > 1 ? $"[Slot {ai + 1}] {active.Title}" : active.Title;
                            MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextPrimary, title, Mathf.Max(100f, ImGui.GetContentRegionAvail().x - padR - 4f));

                            float nodeRp = (active.LiveRpPerSec > 0.001f ? active.LiveRpPerSec : MsrResearchEngine.TotalWorldRpPerSec) * speedMult;
                            MsrResearchProgressView.DrawNodePhaseBar(active, nodeRp, speedMult, compact: true);

                            // Compact living lab fleet line
                            int runVms = active.CoreFleetRunning + active.SweepWorkerCount;
                            int qVms = active.QueuedVms.Count;
                            if (runVms > 0 || qVms > 0)
                            {
                                string labNote = qVms > 0
                                    ? $"Lab Fleet: {runVms} Running · {qVms} Queued (scale out for more RP/s) · Clean {active.CleanScaleScore * 100f:F0}%"
                                    : $"Lab Fleet: {runVms} Running · Clean Cert {active.CleanScaleScore * 100f:F0}%";
                                MsrImGuiWidgets.TextEllipsis(qVms > 0 ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.TextMuted,
                                    labNote, Mathf.Max(100f, ImGui.GetContentRegionAvail().x - padR - 4f));
                            }
                        }

                        // Compact Orbital Lab verification line if another project is concurrently verifying
                        if (verifying > 0)
                        {
                            for (int i = 0; i < MsrResearchEngine.Nodes.Length; i++)
                            {
                                MsrResearchNode vn = MsrResearchEngine.Nodes[i];
                                if (!vn.Unlocked && vn.Phase == MsrResearchPhase.Verifying)
                                {
                                    ImGui.Spacing();
                                    MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.StatusOk,
                                        $"Orbital Lab Verifying: {vn.ShortLabel} ({vn.VerifyFraction * 100f:F0}% · {MsrConsoleFormatters.FormatTimeShort(vn.RemainingVerifySec)})",
                                        Mathf.Max(100f, ImGui.GetContentRegionAvail().x - padR - 4f));
                                }
                            }
                        }
                    });
            }
            else
            {
                MsrImGuiWidgets.FramedCard(
                    "OvRdIdleCard",
                    MsrImGuiStyle.CardBg,
                    MsrImGuiStyle.BorderSubtle,
                    verifying > 0 ? MsrImGuiStyle.StatusOk : MsrImGuiStyle.TextMuted,
                    3.5f,
                    padR =>
                    {
                        string techStr = $"Sil T{MsrResearchEngine.GetHighestUnlockedTier(MsrResearchBranch.Silicon)} · Chs T{MsrResearchEngine.GetHighestUnlockedTier(MsrResearchBranch.Chassis)} · SAN T{MsrResearchEngine.GetHighestUnlockedStorageTier()} · Net T{MsrResearchEngine.GetHighestUnlockedNetworkTier()}";
                        MsrImGuiWidgets.TextEllipsis(
                            MsrImGuiStyle.TextSecondary,
                            verifying > 0 ? $"{verifying} project(s) verifying at Orbital Lab · {techStr}" : $"Tech Baseline: {techStr}",
                            Mathf.Max(100f, ImGui.GetContentRegionAvail().x - padR - 4f));
                        ImGui.Spacing();
                        string btnLbl = unlocked >= totalNodes ? "View Tech Tree ->##OvRdEmptyJump" : "Start Research Project ->##OvRdEmptyJump";
                        if (MsrImGuiWidgets.Button(btnLbl, MsrImGuiStyle.ToneDark))
                            ctx.OpenResearch();
                    });
            }
        }
    }
}
