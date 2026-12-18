using System;
using System.Collections.Generic;
using ImGuiNET;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Contracts Sub-Tab 3: Solar-System Calendar, Live Global Market Index, 28-Day Sector Trends,
    /// 8 Hosting Paths Standing Yield &amp; Reputation table, and Contract / Term History log.
    /// Zero-GC ImGui rendering using pre-allocated ring buffers and chart descriptors.
    /// </summary>
    internal sealed class MsrContractMarketAndRepView
    {
        private enum TrendGroup
        {
            TopMovers = 0,
            ComputeAi = 1,
            FinDef = 2,
            StorageMedia = 3
        }

        private static readonly Vector4[] PathColors =
        {
            MsrImGuiStyle.UnitCompute,    // CloudVms
            MsrImGuiStyle.AccentCyan,     // ScientificSims
            MsrImGuiStyle.UnitStorage,    // ColdStorage
            MsrImGuiStyle.AccentOrange,   // AiTrainingHosting
            MsrImGuiStyle.StatusOk,       // FinancialTrading
            new Vector4(0.86f, 0.45f, 0.92f, 1.0f), // MediaEntertainment
            new Vector4(0.45f, 0.85f, 0.72f, 1.0f), // CadRendering
            MsrImGuiStyle.StatusWarn      // BlackBoxDefense
        };

        private readonly MsrRingSeries[] _pathTrendSeries = new MsrRingSeries[8];
        private readonly MsrChartSeriesSpec[] _chartSpecs4 = new MsrChartSeriesSpec[4];
        private readonly MsrChartSeriesSpec[] _chartSpecs2 = new MsrChartSeriesSpec[2];
        private readonly int[] _topMovers = new int[4];
        private readonly int[] _activeCountByPath = new int[8];
        private readonly float[] _lockedSumByPath = new float[8];
        private int _lastSyncedHistRev = -1;
        private TrendGroup _trendGroup = TrendGroup.TopMovers;
        private bool _showFactionsView;

        public MsrContractMarketAndRepView()
        {
            for (int p = 0; p < 8; p++)
                _pathTrendSeries[p] = new MsrRingSeries(MsrCalendarAndMarketMath.HistorySampleCount);
        }

        private void EnsureTrendsSynced()
        {
            int rev = MsrGlobalMarketEngine.HistoryRevision;
            if (rev == _lastSyncedHistRev && _pathTrendSeries[0].Count > 0)
                return;

            _lastSyncedHistRev = rev;
            int n = MsrCalendarAndMarketMath.HistorySampleCount;
            for (int p = 0; p < 8; p++)
            {
                MsrRingSeries ser = _pathTrendSeries[p];
                ser.Clear();
                for (int i = 0; i < n; i++)
                    ser.Push(MsrGlobalMarketEngine.GetHistorySample(p, i) * 100f);
            }
        }

        private void ComputeTopMoverPaths()
        {
            // Select top 4 sectors with greatest current deviation from 1.00x (zero alloc)
            _topMovers[0] = 0;
            _topMovers[1] = 1;
            _topMovers[2] = 2;
            _topMovers[3] = 3;

            float d0 = -1f, d1 = -1f, d2 = -1f, d3 = -1f;
            for (int p = 0; p < 8; p++)
            {
                float dev = Mathf.Abs(MsrGlobalMarketEngine.GetPathMarketMultiplier((MsrHostingPathKind)p) - 1.0f);
                if (dev > d0)
                {
                    d3 = d2; _topMovers[3] = _topMovers[2];
                    d2 = d1; _topMovers[2] = _topMovers[1];
                    d1 = d0; _topMovers[1] = _topMovers[0];
                    d0 = dev; _topMovers[0] = p;
                }
                else if (dev > d1)
                {
                    d3 = d2; _topMovers[3] = _topMovers[2];
                    d2 = d1; _topMovers[2] = _topMovers[1];
                    d1 = dev; _topMovers[1] = p;
                }
                else if (dev > d2)
                {
                    d3 = d2; _topMovers[3] = _topMovers[2];
                    d2 = dev; _topMovers[2] = p;
                }
                else if (dev > d3)
                {
                    d3 = dev; _topMovers[3] = p;
                }
            }
        }

        public void Draw(
            MsrConsoleContext ctx,
            List<MsrActiveContract> contracts,
            ref MsrTimedBanner feedback,
            Action<MsrHostingPathKind> onJumpToOffers = null,
            Action<MsrFactionId> onJumpToFaction = null)
        {
            EnsureTrendsSynced();

            Array.Clear(_activeCountByPath, 0, 8);
            Array.Clear(_lockedSumByPath, 0, 8);
            if (contracts != null)
            {
                for (int i = 0; i < contracts.Count; i++)
                {
                    MsrActiveContract c = contracts[i];
                    if (c.Mode != MsrWorkloadMode.SlaContinuous) continue;
                    int pIdx = (int)c.Path;
                    if (pIdx < 0 || pIdx >= 8) continue;
                    _activeCountByPath[pIdx]++;
                    _lockedSumByPath[pIdx] += Math.Max(0.50f, c.LockedMarketRateMultiplier);
                }
            }

            int doneCh = MsrStoryArcService.GetTotalCompletedChapters();
            int totCh = MsrStoryArcService.GetTotalChapters();
            if (MsrImGuiWidgets.Button("Solar Market & Sector Standing##MktSubMkt", !_showFactionsView ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.ToneDark))
                _showFactionsView = false;
            ImGui.SameLine();
            if (MsrImGuiWidgets.Button($"12 Factions & Story Arcs ({doneCh}/{totCh})##MktSubFac", _showFactionsView ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.ToneDark))
                _showFactionsView = true;
            ImGui.Spacing();

            if (_showFactionsView)
            {
                DrawFactionsStoryArcSection(ref feedback, onJumpToFaction);
                ImGui.Spacing();
                DrawContractHistoryTable();
                return;
            }

            // =================================================================
            // 1. SOLAR-SYSTEM CALENDAR CLOCK & ACTIVE MARKET EVENTS CARD
            // =================================================================
            DrawCalendarAndEventsCard();
            ImGui.Spacing();

            // =================================================================
            // 2. 28-DAY SECTOR MARKET RATES CHART (56 HALF-DAY SAMPLES)
            // =================================================================
            DrawMarketTrendsPlot();
            ImGui.Spacing();

            // =================================================================
            // 3. 8 HOSTING PATHS: MARKET, WAVE, STANDING YIELD & REPUTATION
            // =================================================================
            DrawSectorMarketAndRepTable(onJumpToOffers);
            ImGui.Spacing();

            // =================================================================
            // 4. RECENT CONTRACT & TERM HISTORY LOG
            // =================================================================
            DrawContractHistoryTable();
        }

        private static void DrawCalendarAndEventsCard()
        {
            MsrCalendarDate date = MsrGlobalMarketEngine.GetCurrentDate();
            float compMult = MsrGlobalMarketEngine.CompositeMarketMultiplier;
            Vector4 compCol = compMult >= 1.03f ? MsrImGuiStyle.StatusOk
                            : compMult <= 0.95f ? MsrImGuiStyle.StatusErr
                            : MsrImGuiStyle.AccentCyan;

            MsrImGuiWidgets.FramedCard(
                "SolarMarketCalCard",
                MsrImGuiStyle.CardBg,
                compCol,
                MsrImGuiStyle.Border,
                5f,
                padR =>
                {
                    MsrImGuiWidgets.Badge(MsrCalendarAndMarketMath.FormatDateShort(in date), MsrImGuiStyle.AccentCyan);
                    ImGui.SameLine();
                    MsrImGuiWidgets.Badge($"INDEX {compMult:F2}x", compCol);
                    ImGui.SameLine();
                    MsrImGuiWidgets.TextEllipsis(
                        MsrImGuiStyle.TextPrimary,
                        $"{MsrCalendarAndMarketMath.FormatDateFull(in date)}  ·  1 Contract Day = 20m real-time",
                        Mathf.Max(120f, ImGui.GetContentRegionAvail().x - padR));

                    ImGui.Spacing();

                    int evCnt = MsrGlobalMarketEngine.ActiveEvents.Count;
                    if (evCnt == 0)
                    {
                        MsrImGuiWidgets.Badge("STEADY CYCLE", MsrImGuiStyle.TextSecondary);
                        ImGui.SameLine();
                        MsrImGuiWidgets.TextEllipsis(
                            MsrImGuiStyle.TextSecondary,
                            "No solar-system market shock active — calm weekly/monthly waves across all 8 hosting sectors. SLA contracts lock their market multiplier at signing.",
                            Mathf.Max(120f, ImGui.GetContentRegionAvail().x - padR));
                    }
                    else
                    {
                        for (int i = 0; i < evCnt; i++)
                        {
                            MsrActiveMarketEvent ev = MsrGlobalMarketEngine.ActiveEvents[i];
                            MsrMarketEventDef def = MsrGlobalMarketEngine.GetEventDef(ev.CatalogId);
                            bool isBoom = def.PrimaryDelta >= 0f;
                            Vector4 evCol = isBoom ? MsrImGuiStyle.StatusOk : MsrImGuiStyle.StatusErr;

                            MsrImGuiWidgets.Badge(isBoom ? "SECTOR BOOM" : "SECTOR SLUMP", evCol);
                            ImGui.SameLine();
                            MsrImGuiWidgets.TextEllipsis(
                                MsrImGuiStyle.TextPrimary,
                                $"{def.Title}: {def.Summary}  ({MsrCalendarAndMarketMath.FormatDaysShort(ev.RemainingSec)} left)",
                                Mathf.Max(120f, ImGui.GetContentRegionAvail().x - padR));
                        }
                    }
                });
        }

        private void DrawMarketTrendsPlot()
        {
            float compPct = MsrGlobalMarketEngine.CompositeMarketMultiplier * 100f;
            Vector4 compCol = compPct >= 103f ? MsrImGuiStyle.StatusOk
                            : compPct <= 95f ? MsrImGuiStyle.StatusErr
                            : MsrImGuiStyle.AccentCyan;

            MsrImGuiWidgets.BadgedSectionHeader(
                "28-DAY SECTOR MARKET RATES (% PAR)",
                "56 half-day snapshots · Fixed-term contracts lock signing market multiplier",
                $"INDEX {compPct:F0}%",
                compCol,
                "100% = neutral market par. Lock in long-term SLA contracts during Sector Booms (>=115%); use Short Bridge contracts during Slumps (<=88%).",
                MsrImGuiStyle.AccentOrange);
            ImGui.Spacing();

            if (MsrImGuiWidgets.Button("Top Movers (4)##MktGrp0", _trendGroup == TrendGroup.TopMovers ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.ToneDark))
                _trendGroup = TrendGroup.TopMovers;
            ImGui.SameLine();
            if (MsrImGuiWidgets.Button("Compute & AI##MktGrp1", _trendGroup == TrendGroup.ComputeAi ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.ToneDark))
                _trendGroup = TrendGroup.ComputeAi;
            ImGui.SameLine();
            if (MsrImGuiWidgets.Button("Finance & Defense##MktGrp2", _trendGroup == TrendGroup.FinDef ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.ToneDark))
                _trendGroup = TrendGroup.FinDef;
            ImGui.SameLine();
            if (MsrImGuiWidgets.Button("Storage & Media##MktGrp3", _trendGroup == TrendGroup.StorageMedia ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.ToneDark))
                _trendGroup = TrendGroup.StorageMedia;

            ImGui.Spacing();

            MsrChartSeriesSpec[] specs;
            string plotTitle;
            if (_trendGroup == TrendGroup.TopMovers)
            {
                ComputeTopMoverPaths();
                for (int i = 0; i < 4; i++)
                {
                    int p = _topMovers[i];
                    _chartSpecs4[i] = new MsrChartSeriesSpec(
                        MsrContractGenerator.GetPathShortName((MsrHostingPathKind)p),
                        _pathTrendSeries[p],
                        PathColors[p]);
                }
                specs = _chartSpecs4;
                plotTitle = "Top 4 Market Movers";
            }
            else if (_trendGroup == TrendGroup.ComputeAi)
            {
                _chartSpecs4[0] = new MsrChartSeriesSpec(MsrContractGenerator.GetPathShortName(MsrHostingPathKind.CloudVms), _pathTrendSeries[0], PathColors[0]);
                _chartSpecs4[1] = new MsrChartSeriesSpec(MsrContractGenerator.GetPathShortName(MsrHostingPathKind.ScientificSims), _pathTrendSeries[1], PathColors[1]);
                _chartSpecs4[2] = new MsrChartSeriesSpec(MsrContractGenerator.GetPathShortName(MsrHostingPathKind.AiTrainingHosting), _pathTrendSeries[3], PathColors[3]);
                _chartSpecs4[3] = new MsrChartSeriesSpec(MsrContractGenerator.GetPathShortName(MsrHostingPathKind.CadRendering), _pathTrendSeries[6], PathColors[6]);
                specs = _chartSpecs4;
                plotTitle = "Compute, Simulation, AI & CAD";
            }
            else if (_trendGroup == TrendGroup.FinDef)
            {
                _chartSpecs2[0] = new MsrChartSeriesSpec(MsrContractGenerator.GetPathShortName(MsrHostingPathKind.FinancialTrading), _pathTrendSeries[4], PathColors[4]);
                _chartSpecs2[1] = new MsrChartSeriesSpec(MsrContractGenerator.GetPathShortName(MsrHostingPathKind.BlackBoxDefense), _pathTrendSeries[7], PathColors[7]);
                specs = _chartSpecs2;
                plotTitle = "Financial Trading & Black-Box Defense";
            }
            else
            {
                _chartSpecs2[0] = new MsrChartSeriesSpec(MsrContractGenerator.GetPathShortName(MsrHostingPathKind.ColdStorage), _pathTrendSeries[2], PathColors[2]);
                _chartSpecs2[1] = new MsrChartSeriesSpec(MsrContractGenerator.GetPathShortName(MsrHostingPathKind.MediaEntertainment), _pathTrendSeries[5], PathColors[5]);
                specs = _chartSpecs2;
                plotTitle = "Cold Storage & Media CDN";
            }

            float minPct = 76f;
            float maxPct = 128f;
            for (int i = 0; i < specs.Length; i++)
            {
                MsrRingSeries d = specs[i].Data;
                if (d == null || d.Count == 0) continue;
                minPct = Mathf.Min(minPct, d.Min - 4f);
                maxPct = Mathf.Max(maxPct, d.Max + 4f);
            }

            MsrImGuiCharts.TimeSeriesPlot(
                "MarketTrends28d",
                plotTitle,
                148f,
                minPct,
                maxPct,
                "%",
                warnThreshold: 100f,
                valueFormat: "F0",
                specs);
        }

        private void DrawSectorMarketAndRepTable(Action<MsrHostingPathKind> onJumpToOffers)
        {
            MsrImGuiWidgets.SectionHeader(
                "8 HOSTING PATHS — LIVE MARKET, WAVE, STANDING YIELD & REPUTATION",
                "Standing Yield lifts all contracts in sector up to +20% (1.20x at 800 XP)",
                MsrImGuiStyle.AccentOrange);
            ImGui.Spacing();

            ImGuiStylePtr st = ImGui.GetStyle();
            float mktW = Mathf.Max(118f, ImGui.CalcTextSize("1.40x  (+24%)").x + st.CellPadding.x * 2f + 10f);
            float yieldW = Mathf.Max(105f, ImGui.CalcTextSize("+20% (1.20x)").x + st.CellPadding.x * 2f + 10f);
            float rankW = Mathf.Max(104f, MsrImGuiWidgets.MeasureBadgeWidth("RANK 4 / 4") + st.CellPadding.x * 2f + 6f);
            float actW = Mathf.Max(92f, MsrImGuiWidgets.MeasureButtonWidth("Offers ->##MktJump_0") + st.CellPadding.x * 2f + 8f);

            ImGuiTableFlags flags = ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg |
                                    ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.PadOuterX;
            if (ImGui.BeginTable("##MarketRepTable", 7, flags))
            {
                ImGui.TableSetupColumn("Hosting Path", ImGuiTableColumnFlags.WidthStretch, 1.15f);
                ImGui.TableSetupColumn("Live Market", ImGuiTableColumnFlags.WidthFixed, mktW);
                ImGui.TableSetupColumn("Calendar Wave", ImGuiTableColumnFlags.WidthStretch, 0.95f);
                ImGui.TableSetupColumn("Standing Yield", ImGuiTableColumnFlags.WidthFixed, yieldW);
                ImGui.TableSetupColumn("Sector Rank", ImGuiTableColumnFlags.WidthFixed, rankW);
                ImGui.TableSetupColumn("XP Progress & Locks", ImGuiTableColumnFlags.WidthStretch, 1.25f);
                ImGui.TableSetupColumn("Deals", ImGuiTableColumnFlags.WidthFixed, actW);
                ImGui.TableHeadersRow();

                float rH = Mathf.Ceil(MsrImGuiWidgets.LineHeight + 14f);
                double calSec = MsrGlobalMarketEngine.WorldCalendarSeconds;
                for (int i = 0; i < MsrHypervisorEngine.Reputations.Length; i++)
                {
                    MsrPathReputation rep = MsrHypervisorEngine.Reputations[i];
                    int pIdx = (int)rep.Path;
                    float liveMult = MsrGlobalMarketEngine.GetPathMarketMultiplier(rep.Path);
                    float d24h = MsrGlobalMarketEngine.GetPathDelta24h(rep.Path);
                    float calWave = MsrCalendarAndMarketMath.EvaluateCalendarLoadMultiplier(rep.Path, calSec);
                    string waveTag = MsrCalendarAndMarketMath.FormatCalendarWaveTag(rep.Path, calSec);
                    float repYield = MsrCalendarAndMarketMath.EvaluateReputationYieldMultiplier(rep.Xp);
                    float yieldPct = (repYield - 1.0f) * 100f;

                    ImGui.TableNextRow(ImGuiTableRowFlags.None, rH);

                    // Col 0: Hosting Path
                    ImGui.TableSetColumnIndex(0);
                    MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextPrimary, MsrContractGenerator.GetPathShortName(rep.Path));

                    // Col 1: Live Market Multiplier + 24h delta
                    ImGui.TableSetColumnIndex(1);
                    Vector4 mktCol = liveMult >= 1.15f ? MsrImGuiStyle.StatusOk
                                   : liveMult <= 0.88f ? MsrImGuiStyle.StatusErr
                                   : liveMult >= 1.03f ? MsrImGuiStyle.AccentCyan
                                   : MsrImGuiStyle.TextPrimary;
                    int dPct = Mathf.RoundToInt(d24h * 100f);
                    string mktTxt = dPct == 0 ? $"{liveMult:F2}x (0%)" : $"{liveMult:F2}x ({(dPct > 0 ? "+" : "")}{dPct}%)";
                    MsrImGuiWidgets.TextColored(mktCol, mktTxt);
                    if (ImGui.IsItemHovered())
                    {
                        string advice = liveMult >= 1.15f
                            ? "BOOM: Great time to sign Long-Anchor (25-50d) contracts to lock in this high multiplier!"
                            : liveMult <= 0.88f
                                ? "SLUMP: Prefer Short-Bridge (3-10d) deals and avoid locking low long-term rates."
                                : "Near neutral market parity (1.00x).";
                        MsrImGuiWidgets.SetHoverHint($"{MsrContractGenerator.GetPathShortName(rep.Path)} Spot {liveMult:F2}x ({(dPct >= 0 ? "+" : "")}{dPct}% 24h) · {advice}", MsrHintTone.Metric, "MARKET");
                    }

                    // Col 2: Calendar Load Wave
                    ImGui.TableSetColumnIndex(2);
                    Vector4 waveCol = calWave >= 1.04f ? MsrImGuiStyle.StatusOk
                                    : calWave <= 0.94f ? MsrImGuiStyle.StatusWarn
                                    : MsrImGuiStyle.TextSecondary;
                    MsrImGuiWidgets.TextEllipsis(waveCol, waveTag, tooltipWhenTruncated: $"{waveTag} — current client calendar demand wave {calWave * 100f:F0}% of baseline.");

                    // Col 3: Standing Yield
                    ImGui.TableSetColumnIndex(3);
                    Vector4 yieldCol = yieldPct >= 14.5f ? MsrImGuiStyle.StatusOk
                                     : yieldPct > 0.5f ? MsrImGuiStyle.AccentCyan
                                     : MsrImGuiStyle.TextMuted;
                    MsrImGuiWidgets.TextColored(yieldCol, $"+{yieldPct:F0}% ({repYield:F2}x)");
                    if (ImGui.IsItemHovered())
                        MsrImGuiWidgets.SetHoverHint($"Sector Standing Yield bonus: {repYield:F2}x applied dynamically to all contracts in this path (ranks 1->4 scale 1.00x -> 1.20x at 800 XP).", MsrHintTone.Metric, "YIELD");

                    // Col 4: Sector Rank
                    ImGui.TableSetColumnIndex(4);
                    MsrImGuiWidgets.Badge($"RANK {rep.Rank} / 4", MsrImGuiStyle.GetTierVec(rep.Rank));

                    // Col 5: XP Progress & Active Locks
                    ImGui.TableSetColumnIndex(5);
                    string lockNote = _activeCountByPath[pIdx] > 0
                        ? $" · {_activeCountByPath[pIdx]} @ {_lockedSumByPath[pIdx] / _activeCountByPath[pIdx]:F2}x"
                        : string.Empty;
                    string xpTxt = rep.Rank >= 4
                        ? $"{rep.Xp}/{MsrPathReputation.MaxXp} XP · {rep.CompletedContracts} done{lockNote}"
                        : $"{rep.Xp}/{rep.NextRankXp} XP · {rep.CompletedContracts} done{lockNote}";
                    MsrImGuiWidgets.UsageBar(rep.RankProgress, xpTxt, MsrImGuiStyle.GetTierVec(rep.Rank));

                    // Col 6: Jump to Path Offers
                    ImGui.TableSetColumnIndex(6);
                    if (MsrImGuiWidgets.Button($"Offers ->##MktJump_{i}", MsrImGuiStyle.ToneDark))
                        onJumpToOffers?.Invoke(rep.Path);
                }
                ImGui.EndTable();
            }
        }

        private static void DrawFactionsStoryArcSection(
            ref MsrTimedBanner feedback,
            Action<MsrFactionId> onJumpToFaction)
        {
            int doneTotal = MsrStoryArcService.GetTotalCompletedChapters();
            int allTotal = MsrStoryArcService.GetTotalChapters();
            MsrContractLoadReport rep = MsrContractXmlLoader.LastReport;

            MsrImGuiWidgets.SectionHeader(
                $"STATIONEERS FACTIONS & STORY ARCS ({doneTotal}/{allTotal} CHAPTERS)",
                "Complete each faction's 3-stage lore contracts as they roll onto the Tender Board",
                MsrFactionBadge.StoryGold);
            ImGui.Spacing();

            IReadOnlyList<MsrFactionDef> factions = MsrFactionCatalog.All;
            ImGuiTableFlags tblFlags = ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg |
                                       ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.PadOuterX;
            if (ImGui.BeginTable("##FactionsStoryTable", 5, tblFlags))
            {
                ImGui.TableSetupColumn("Faction", ImGuiTableColumnFlags.WidthFixed, 175f);
                ImGui.TableSetupColumn("Corporate Profile", ImGuiTableColumnFlags.WidthStretch, 1.35f);
                ImGui.TableSetupColumn("Arc", ImGuiTableColumnFlags.WidthFixed, 86f);
                ImGui.TableSetupColumn("Next Story Chapter", ImGuiTableColumnFlags.WidthStretch, 1.10f);
                ImGui.TableSetupColumn("Tenders", ImGuiTableColumnFlags.WidthFixed, 92f);
                ImGui.TableHeadersRow();

                float rH = Mathf.Ceil(MsrImGuiWidgets.LineHeight + 12f);
                for (int i = 0; i < factions.Count; i++)
                {
                    MsrFactionDef f = factions[i];
                    int done = MsrStoryArcService.GetCompletedCount(f.Id);
                    int tot = MsrStoryArcService.GetTotalCount(f.Id);
                    MsrStoryArcChapterDef next = MsrStoryArcService.GetNextUnlockedChapter(f.Id);
                    bool complete = tot > 0 && done >= tot;
                    bool onBoard = next != null && MsrStoryArcService.IsChapterActiveOrOnBoard(next.Id);

                    ImGui.TableNextRow(ImGuiTableRowFlags.None, rH);

                    ImGui.TableSetColumnIndex(0);
                    MsrImGuiWidgets.Badge(f.ShortTag, f.AccentColor);
                    ImGui.SameLine(0f, 6f);
                    MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextPrimary, f.DisplayName);
                    if (ImGui.IsItemHovered())
                        MsrImGuiWidgets.SetHoverHint($"{f.DisplayName}: {f.LoreSummary}", MsrHintTone.Info, f.ShortTag);

                    ImGui.TableSetColumnIndex(1);
                    MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextSecondary, f.Tagline);

                    ImGui.TableSetColumnIndex(2);
                    Vector4 arcCol = complete ? MsrImGuiStyle.StatusOk : (done > 0 ? MsrFactionBadge.StoryGold : MsrImGuiStyle.TextMuted);
                    MsrImGuiWidgets.Badge(complete ? $"{done}/{tot} DONE" : $"{done}/{tot}", arcCol);

                    ImGui.TableSetColumnIndex(3);
                    if (complete)
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.StatusOk, "Story Arc Complete!");
                    else if (next != null)
                        MsrImGuiWidgets.TextEllipsis(onBoard ? MsrFactionBadge.StoryGold : MsrImGuiStyle.TextPrimary,
                            $"Ch {next.Stage} (T{next.Tier}): {next.Title}{(onBoard ? " [LIVE]" : string.Empty)}");
                    else
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "No chapters configured");

                    ImGui.TableSetColumnIndex(4);
                    if (onJumpToFaction != null && MsrImGuiWidgets.Button($"Tenders##FacJmp_{(int)f.Id}", MsrImGuiStyle.ToneDark))
                        onJumpToFaction(f.Id);
                }
                ImGui.EndTable();
            }

            ImGui.Spacing();
            string xmlSummary = $"XML Catalog: {rep.BuiltInContracts} commercial + {rep.StoryChapters} story" +
                                (rep.CustomContracts > 0 || rep.CustomStoryChapters > 0
                                    ? $" (+{rep.CustomContracts} custom / +{rep.CustomStoryChapters} custom story)"
                                    : string.Empty) +
                                $"  ·  Custom folder: BepInEx/config/ModularServerRack/Contracts/*.xml";
            string reloadLbl = "Reload XML Packs##ReloadXmlBtn";
            float reloadW = MsrImGuiWidgets.MeasureButtonWidth(reloadLbl) + 4f;
            MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextMuted, xmlSummary, Mathf.Max(140f, ImGui.GetContentRegionAvail().x - reloadW - 14f));
            ImGui.SameLine();
            MsrImGuiWidgets.AlignRight(reloadW, minGap: 8f);
            if (MsrImGuiWidgets.Button(reloadLbl, MsrImGuiStyle.ToneDark))
            {
                MsrContractLoadReport r = MsrContractXmlLoader.ReloadAll();
                feedback.Show(
                    $"Reloaded XML contracts: {r.BuiltInContracts + r.CustomContracts} commercial, {r.StoryChapters + r.CustomStoryChapters} story ({r.Errors.Count} error(s)).",
                    5.0f,
                    r.Errors.Count > 0 ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.StatusOk);
            }
        }

        private static void DrawContractHistoryTable()
        {
            int histCount = MsrHypervisorEngine.RecentHistory.Count;
            int succeededCnt = 0;
            int breachedCnt = 0;
            long netHistoryCr = 0L;
            for (int i = 0; i < histCount; i++)
            {
                MsrCompletedLogEntry h = MsrHypervisorEngine.RecentHistory[i];
                if (h.Succeeded) succeededCnt++;
                else if (h.RepDelta < 0) breachedCnt++;
                netHistoryCr += h.TotalEarnedCredits;
            }

            string histHint = histCount > 0
                ? $"{succeededCnt} matured/completed · {breachedCnt} breached/early-broken · Net {(netHistoryCr >= 0 ? "+" : "")}{netHistoryCr:N0} Cr"
                : null;
            MsrImGuiWidgets.SectionHeader($"RECENT CONTRACT & TERM HISTORY ({histCount})", histHint);
            ImGui.Spacing();

            if (histCount == 0)
            {
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "No completed, matured, or terminated contracts yet.");
                return;
            }

            ImGuiStylePtr st = ImGui.GetStyle();
            ImGuiTableFlags flags = ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg |
                                    ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.PadOuterX;
            if (ImGui.BeginTable("##HistoryTable", 5, flags))
            {
                float outW = Mathf.Max(112f, MsrImGuiWidgets.MeasureBadgeWidth("EARLY BREAK") + st.CellPadding.x * 2f + 6f);
                ImGui.TableSetupColumn("Outcome", ImGuiTableColumnFlags.WidthFixed, outW);
                ImGui.TableSetupColumn("Contract", ImGuiTableColumnFlags.WidthStretch, 1.25f);
                ImGui.TableSetupColumn("Path", ImGuiTableColumnFlags.WidthFixed, 138f);
                ImGui.TableSetupColumn("Net Cr", ImGuiTableColumnFlags.WidthFixed, 125f);
                ImGui.TableSetupColumn("Term & Settlement Details", ImGuiTableColumnFlags.WidthStretch, 1.55f);
                ImGui.TableHeadersRow();

                float rH = Mathf.Ceil(MsrImGuiWidgets.LineHeight + 12f);
                for (int i = 0; i < histCount; i++)
                {
                    MsrCompletedLogEntry h = MsrHypervisorEngine.RecentHistory[i];
                    ImGui.TableNextRow(ImGuiTableRowFlags.None, rH);
                    ImGui.TableSetColumnIndex(0);

                    string histBadge;
                    Vector4 histCol;
                    if (h.OutcomeNote.StartsWith("RENEWED:", StringComparison.Ordinal))
                    {
                        histBadge = "RENEWED";
                        histCol = MsrImGuiStyle.StatusOk;
                    }
                    else if (h.OutcomeNote.StartsWith("MATURED:", StringComparison.Ordinal))
                    {
                        histBadge = "MATURED";
                        histCol = MsrImGuiStyle.StatusOk;
                    }
                    else if (h.Succeeded)
                    {
                        histBadge = "COMPLETED";
                        histCol = MsrImGuiStyle.StatusOk;
                    }
                    else if (h.OutcomeNote.StartsWith("EARLY BREAK:", StringComparison.Ordinal))
                    {
                        histBadge = "EARLY BREAK";
                        histCol = h.RepDelta < 0 ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.StatusWarn;
                    }
                    else if (h.RepDelta < 0)
                    {
                        histBadge = "BREACHED";
                        histCol = MsrImGuiStyle.StatusErr;
                    }
                    else
                    {
                        histBadge = "CANCELLED";
                        histCol = MsrImGuiStyle.StatusWarn;
                    }

                    MsrImGuiWidgets.Badge(histBadge, histCol);
                    ImGui.TableSetColumnIndex(1);
                    MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextPrimary, $"{h.Title} ({h.ClientName})");
                    ImGui.TableSetColumnIndex(2);
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, MsrContractGenerator.GetPathShortName(h.Path));
                    ImGui.TableSetColumnIndex(3);
                    Vector4 crCol = h.TotalEarnedCredits < 0L ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.AccentOrange;
                    string crStr = h.TotalEarnedCredits > 0L ? $"+{h.TotalEarnedCredits:N0} Cr" : $"{h.TotalEarnedCredits:N0} Cr";
                    MsrImGuiWidgets.TextColored(crCol, crStr);
                    ImGui.TableSetColumnIndex(4);
                    MsrImGuiWidgets.TextEllipsis(h.RepDelta < 0 ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.TextSecondary, h.OutcomeNote);
                }
                ImGui.EndTable();
            }
        }
    }
}
