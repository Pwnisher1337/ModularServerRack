using System;
using System.Collections.Generic;
using ImGuiNET;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Contracts Sub-Tab 2: Neutral Master–Detail Client RFP ("Available Offers") board.
    /// Lists incoming off-world client proposals without pre-grading cluster fit or spoiling
    /// hardware compatibility; operators inspect client specs and launch the centered
    /// <see cref="MsrContractDeployPopup"/> to choose target cluster, Site VLAN, and VM placement.
    /// </summary>
    internal sealed class MsrContractOffersView
    {
        private enum OfferSortMode
        {
            StoryFirst = 0,
            Tier = 1,
            ExpiringSoon = 2,
            HighestPayout = 3,
            BestMarketLockIn = 4,
            ShortestBridgeTerm = 5,
            LongestBoomLockIn = 6,
            Scale = 7
        }

        private int _offerFactionFilter = -1; // -1 = All, -2 = Story Arcs Only, 1..12 = MsrFactionId
        private int _offerPathFilter = -1;
        private int _offerTierFilter;
        private int _offerSizeFilter = -1;
        private OfferSortMode _sortMode = OfferSortMode.StoryFirst;
        private int _selectedOfferId;

        private readonly List<MsrContractOffer> _filteredOffers = new List<MsrContractOffer>();

        public void Reset()
        {
            _selectedOfferId = 0;
        }

        public void SelectPathFilter(MsrHostingPathKind path)
        {
            _offerFactionFilter = -1;
            _offerPathFilter = (int)path;
            _offerTierFilter = 0;
            _offerSizeFilter = -1;
        }

        public void SelectFactionFilter(MsrFactionId faction)
        {
            _offerFactionFilter = faction != MsrFactionId.None ? (int)faction : -1;
            _offerPathFilter = -1;
            _offerTierFilter = 0;
            _offerSizeFilter = -1;
        }

        public void Draw(MsrConsoleContext ctx, ref MsrTimedBanner feedback, Action<string> onOfferAccepted)
        {
            MsrNetworkSnapshot snap = ctx.Snapshot;
            if (snap == null) return;

            _filteredOffers.Clear();
            int totalOffers = MsrHypervisorEngine.AvailableOffers.Count;

            for (int i = 0; i < totalOffers; i++)
            {
                MsrContractOffer o = MsrHypervisorEngine.AvailableOffers[i];
                if (_offerFactionFilter == -2 && !o.IsStoryArc) continue;
                if (_offerFactionFilter > 0)
                {
                    MsrFactionId fId = MsrFactionCatalog.ResolveFaction(o.Faction, o.ClientName, o.Path);
                    if ((int)fId != _offerFactionFilter) continue;
                }
                if (_offerPathFilter >= 0 && (int)o.Path != _offerPathFilter) continue;
                if (_offerTierFilter > 0 && o.Tier != _offerTierFilter) continue;
                if (_offerSizeFilter >= 0 && (int)o.Size != _offerSizeFilter) continue;
                _filteredOffers.Add(o);
            }

            _filteredOffers.Sort(CompareOffers);

            // Compact single-row filter & sort toolbar + live rolling tender cadence
            DrawFilterToolbar(ctx, ref feedback);
            ImGui.Spacing();

            if (_filteredOffers.Count == 0)
            {
                string nextIn = MsrTenderBoardService.FormatCountdown(MsrTenderBoardService.NextTenderArrivalSec);
                MsrImGuiWidgets.InfoBox(
                    "NoMatchingOffersBox",
                    "No open tenders match the active filters",
                    $"Reset your Faction / Path / Tier / Size filters or check back after a mining run — new off-world tenders flow onto the board naturally (next arrival in ~{nextIn}).",
                    MsrImGuiStyle.TextSecondary,
                    badgeText: "EMPTY",
                    drawFooter: () =>
                    {
                        if (MsrImGuiWidgets.Button("Reset Filters##ResetOffFlt", MsrImGuiStyle.TonePrimary))
                        {
                            _offerFactionFilter = -1;
                            _offerPathFilter = -1;
                            _offerTierFilter = 0;
                            _offerSizeFilter = -1;
                        }
                    });
                return;
            }

            // Keep selection sticky by OfferId
            MsrContractOffer selectedOffer = _filteredOffers[0];
            bool foundSel = false;
            for (int i = 0; i < _filteredOffers.Count; i++)
            {
                if (_filteredOffers[i].OfferId == _selectedOfferId)
                {
                    selectedOffer = _filteredOffers[i];
                    foundSel = true;
                    break;
                }
            }
            if (!foundSel)
                _selectedOfferId = selectedOffer.OfferId;

            float totalAvailW = ImGui.GetContentRegionAvail().x;
            float minLeftW = Mathf.Ceil(ImGui.CalcTextSize("T4 DED · AI Training · +999 Cr/hr · 24 VMs").x + 48f);
            float maxLeftW = Mathf.Max(minLeftW + 40f, Mathf.Floor(totalAvailW * 0.42f));
            float leftW = Mathf.Clamp(Mathf.Floor(totalAvailW * 0.39f), minLeftW, maxLeftW);
            float hardCapLeftW = Mathf.Max(320f, Mathf.Floor(totalAvailW * 0.44f));
            if (leftW > hardCapLeftW) leftW = hardCapLeftW;

            // --- PANE 1: Scrollable Client RFP List ---
            if (ImGui.BeginChild("##OffersListPane", new Vector2(leftW, 0f), true))
            {
                MsrImGuiWidgets.SectionHeader(
                    $"OPEN TENDERS ({_filteredOffers.Count}/{totalOffers})",
                    $"{MsrContractCatalog.All.Length} catalog · {MsrStoryArcService.GetTotalChapters()} story",
                    MsrImGuiStyle.AccentOrange);
                ImGui.Spacing();

                for (int i = 0; i < _filteredOffers.Count; i++)
                {
                    MsrContractOffer o = _filteredOffers[i];
                    bool isSel = o.OfferId == selectedOffer.OfferId;
                    if (DrawOfferListCard(o, isSel))
                    {
                        _selectedOfferId = o.OfferId;
                        selectedOffer = o;
                    }
                }
            }
            ImGui.EndChild();

            ImGui.SameLine();

            // --- PANE 2: Selected Client RFP Brief ---
            if (ImGui.BeginChild("##OfferDealSheetPane", Vector2.zero, true))
            {
                DrawOfferRfpBrief(ctx, selectedOffer, onOfferAccepted);
            }
            ImGui.EndChild();
        }

        private void DrawFilterToolbar(MsrConsoleContext ctx, ref MsrTimedBanner feedback)
        {
            float sp = ImGui.GetStyle().ItemSpacing.x;

            // Faction / Story Filter Combo
            string facPrev = _offerFactionFilter == -1 ? "Faction: All"
                           : _offerFactionFilter == -2 ? "Faction: Story Arcs"
                           : $"Faction: {MsrFactionCatalog.Get((MsrFactionId)_offerFactionFilter).DisplayName}";
            if (MsrImGuiWidgets.BeginAutoCombo("##OfferFactionCombo", facPrev, minWidth: 132f, maxWidth: 185f))
            {
                if (ImGui.Selectable("All 12 Factions##of_all", _offerFactionFilter == -1))
                    _offerFactionFilter = -1;
                if (ImGui.Selectable("Story Arcs Only##of_story", _offerFactionFilter == -2))
                    _offerFactionFilter = -2;
                ImGui.Separator();
                IReadOnlyList<MsrFactionDef> factions = MsrFactionCatalog.All;
                for (int i = 0; i < factions.Count; i++)
                {
                    MsrFactionDef f = factions[i];
                    if (ImGui.Selectable($"[{f.ShortTag}] {f.DisplayName}##of_{(int)f.Id}", _offerFactionFilter == (int)f.Id))
                        _offerFactionFilter = (int)f.Id;
                }
                ImGui.EndCombo();
            }

            // Path Combo
            ImGui.SameLine();
            string pathPrev = _offerPathFilter < 0
                ? "Path: All"
                : $"Path: {MsrContractGenerator.GetPathShortName((MsrHostingPathKind)_offerPathFilter)}";
            if (MsrImGuiWidgets.BeginAutoCombo("##OfferPathCombo", pathPrev, minWidth: 122f))
            {
                if (ImGui.Selectable("All Hosting Paths##op_all", _offerPathFilter == -1))
                    _offerPathFilter = -1;
                ImGui.Separator();
                for (int p = 0; p < 8; p++)
                {
                    string pName = MsrContractGenerator.GetPathShortName((MsrHostingPathKind)p);
                    if (ImGui.Selectable($"{pName}##op_{p}", _offerPathFilter == p))
                        _offerPathFilter = p;
                }
                ImGui.EndCombo();
            }

            // Tier Combo (shows locked status for tiers above current Dual-Gate ceiling)
            int globalUnlockedTier = MsrContractTierGate.GetGlobalMaxUnlockedTier();
            ImGui.SameLine();
            string tierPrev = _offerTierFilter == 0 ? "Tier: All" : $"Tier: T{_offerTierFilter}";
            if (MsrImGuiWidgets.BeginAutoCombo("##OfferTierCombo", tierPrev, minWidth: 84f))
            {
                if (ImGui.Selectable("All Tiers##ot_0", _offerTierFilter == 0))
                    _offerTierFilter = 0;
                for (int t = 1; t <= 4; t++)
                {
                    string lockTag = t > globalUnlockedTier ? " (Locked)" : string.Empty;
                    if (ImGui.Selectable($"Tier {t} (T{t}){lockTag}##ot_{t}", _offerTierFilter == t))
                        _offerTierFilter = t;
                }
                ImGui.EndCombo();
            }

            // Size Combo
            ImGui.SameLine();
            string[] sizeComboLabels = { "All Sizes", "Low (3–8 VMs)", "Medium (8–16 VMs)", "High (16–28 VMs)", "Dedicated Group" };
            int[] sizeVals = { -1, 0, 1, 2, 3 };
            string sizePrev = _offerSizeFilter < 0
                ? "Size: All"
                : $"Size: {MsrContractGenerator.GetContractSizeShort((MsrContractSize)_offerSizeFilter)}";
            if (MsrImGuiWidgets.BeginAutoCombo("##OfferSizeCombo", sizePrev, minWidth: 102f))
            {
                for (int si = 0; si < sizeComboLabels.Length; si++)
                {
                    if (ImGui.Selectable($"{sizeComboLabels[si]}##os_{si}", _offerSizeFilter == sizeVals[si]))
                        _offerSizeFilter = sizeVals[si];
                }
                ImGui.EndCombo();
            }

            // Sort Combo
            ImGui.SameLine();
            string[] sortLabels =
            {
                "Story First",
                "Tier",
                "Expiring Soon",
                "Effective Payout",
                "Best Market Lock",
                "Shortest Bridge Term",
                "Longest Boom Lock",
                "Scale / Size"
            };
            string sortPrev = $"Sort: {sortLabels[(int)_sortMode]}";
            if (MsrImGuiWidgets.BeginAutoCombo("##OfferSortCombo", sortPrev, minWidth: 136f))
            {
                for (int s = 0; s < sortLabels.Length; s++)
                {
                    if (ImGui.Selectable($"{sortLabels[s]}##osort_{s}", (int)_sortMode == s))
                        _sortMode = (OfferSortMode)s;
                }
                ImGui.EndCombo();
            }

            bool anyFilter = _offerFactionFilter != -1 || _offerPathFilter >= 0 || _offerTierFilter > 0 || _offerSizeFilter >= 0;
            bool allowCreativeReroll = MsrDifficultyProfile.AllowManualOfferRefresh;
            string accessTxt = globalUnlockedTier <= 1 ? "ACCESS T1" : $"ACCESS T1–T{globalUnlockedTier}";
            string tickerTxt = MsrHypervisorEngine.AvailableOffers.Count >= MsrTenderBoardService.MaxTenders
                ? $"BOARD FULL ({MsrHypervisorEngine.AvailableOffers.Count}/{MsrTenderBoardService.MaxTenders})"
                : $"NEXT {MsrTenderBoardService.FormatCountdown(MsrTenderBoardService.NextTenderArrivalSec)}";

            float accessW = MsrImGuiWidgets.MeasureBadgeWidth(accessTxt);
            float tickerW = MsrImGuiWidgets.MeasureBadgeWidth(tickerTxt);
            float rerollW = allowCreativeReroll ? (MsrImGuiWidgets.MeasureButtonWidth("Reroll##RefOffersBtn") + sp) : 0f;
            float resetW = anyFilter ? (MsrImGuiWidgets.MeasureButtonWidth("Reset##RstOffTop") + sp) : 0f;
            float rightW = resetW + rerollW + accessW + sp + tickerW + 6f;

            ImGui.SameLine();
            MsrImGuiWidgets.AlignRight(rightW, minGap: 8f);
            if (anyFilter)
            {
                if (MsrImGuiWidgets.Button("Reset##RstOffTop", MsrImGuiStyle.ToneDark))
                {
                    _offerFactionFilter = -1;
                    _offerPathFilter = -1;
                    _offerTierFilter = 0;
                    _offerSizeFilter = -1;
                }
                ImGui.SameLine();
            }
            if (allowCreativeReroll)
            {
                if (ctx.ControlButton("Reroll##RefOffersBtn", MsrImGuiStyle.ToneDark))
                {
                    ctx.Motherboard.SendRefreshOffers();
                    feedback.Show("Creative sandbox: rerolled Tender Board.", 4.0f);
                }
                ImGui.SameLine();
            }
            MsrImGuiWidgets.Badge(accessTxt, MsrImGuiStyle.GetTierVec(globalUnlockedTier));
            if (ImGui.IsItemHovered())
                MsrImGuiWidgets.SetHoverHint(MsrContractTierGate.FormatTierAccessHint(), MsrHintTone.Info, "ACCESS");
            ImGui.SameLine();
            MsrImGuiWidgets.Badge(tickerTxt, MsrImGuiStyle.AccentCyan);
            if (ImGui.IsItemHovered())
            {
                MsrImGuiWidgets.SetHoverHint(
                    "Organic off-world Tender Board: tenders stay open 20–55 min and rotate in/out automatically (persisted across reloads).",
                    MsrHintTone.Info,
                    "MARKET");
            }
        }

        private static bool DrawOfferListCard(MsrContractOffer o, bool selected)
        {
            MsrFactionDef fDef = MsrFactionBadge.ResolveDef(o.Faction, o.ClientName, o.Path);
            Vector4 dotCol = o.IsStoryArc ? MsrFactionBadge.StoryGold
                           : o.IsDedicatedGroup ? MsrImGuiStyle.GetTierVec(4)
                           : fDef.AccentColor;

            string rightTag;
            Vector4 rightCol;
            if (o.IsStoryArc)
            {
                int totalCh = Math.Max(o.StoryStage, MsrStoryArcService.GetTotalCount(fDef.Id));
                rightTag = $"STORY {o.StoryStage}/{totalCh}";
                rightCol = MsrFactionBadge.StoryGold;
            }
            else if (o.IsDedicatedGroup)
            {
                rightTag = "DEDICATED";
                rightCol = MsrImGuiStyle.GetTierVec(4);
            }
            else if (o.Mode == MsrWorkloadMode.BatchJob)
            {
                rightTag = "BATCH";
                rightCol = MsrImGuiStyle.UnitCompute;
            }
            else
            {
                rightTag = $"T{o.Tier} SLA";
                rightCol = MsrImGuiStyle.GetTierVec(o.Tier);
            }

            float effMult = MsrGlobalMarketEngine.GetOfferEffectiveRateMultiplier(o);
            int dispPay = Math.Max(1, Mathf.RoundToInt(o.PayoutPerCycle * MsrDifficultyProfile.EffectivePayoutMult * effMult));
            string payPart = o.Mode == MsrWorkloadMode.SlaContinuous ? $"+{dispPay:N0}/hr" : $"{dispPay:N0} Cr";
            string sizeShort = MsrContractGenerator.GetContractSizeShort(o.Size);
            string winPart = o.IsFreshTender
                ? "NEW"
                : (o.TotalWindowSec > 1f
                    ? (o.IsExpiringSoon
                        ? $"!{MsrTenderBoardService.FormatCountdown(o.RemainingWindowSec)}"
                        : $"{Mathf.CeilToInt(o.RemainingWindowSec / 60f)}m left")
                    : MsrContractGenerator.GetPathShortName(o.Path));
            string sub = $"[{fDef.ShortTag}] T{o.Tier} {sizeShort} · {payPart} · {o.StartVms} VM · {winPart}";

            Vector4? borderTint = !selected
                ? (o.IsStoryArc ? (Vector4?)MsrFactionBadge.StoryGold
                    : (o.IsExpiringSoon ? (Vector4?)MsrImGuiStyle.StatusWarn : null))
                : null;

            return MsrImGuiWidgets.SelectableCard(
                $"offer_row_{o.OfferId}",
                o.Title,
                sub,
                dotCol,
                selected,
                rightTag: rightTag,
                rightTagColor: rightCol,
                borderColor: borderTint);
        }

        private static void DrawOfferRfpBrief(
            MsrConsoleContext ctx,
            MsrContractOffer o,
            Action<string> onOfferAccepted)
        {
            MsrNetworkSnapshot localSnap = ctx.Snapshot;
            bool hasAnyCluster = (localSnap != null && localSnap.Groups.Count > 0);
            if (!hasAnyCluster)
            {
                for (int i = 0; i < ctx.LinkedSites.Count; i++)
                {
                    if (ctx.LinkedSites[i].IsUp && ctx.LinkedSites[i].Snapshot != null && ctx.LinkedSites[i].Snapshot.Groups.Count > 0)
                    {
                        hasAnyCluster = true;
                        break;
                    }
                }
            }

            string modeTag = o.Mode == MsrWorkloadMode.SlaContinuous ? "SLA" : "BATCH";
            string sizeFull = MsrContractGenerator.GetContractSizeFull(o.Size);
            string pathShort = MsrContractGenerator.GetPathShortName(o.Path);
            float spotMkt = MsrGlobalMarketEngine.GetPathMarketMultiplier(o.Path);
            float repYield = MsrGlobalMarketEngine.GetLiveReputationYieldMultiplier(o.Path);
            float effMult = spotMkt * repYield;
            int baseOfferPay = Math.Max(1, Mathf.RoundToInt(o.PayoutPerCycle * MsrDifficultyProfile.EffectivePayoutMult));
            int dispOfferPay = Math.Max(1, Mathf.RoundToInt(o.PayoutPerCycle * MsrDifficultyProfile.EffectivePayoutMult * effMult));
            MsrHypervisorEngine.ComputeOfferBreachPenalty(o, out int oFine, out int oRepLoss);
            MsrVmAggregateSpec startAgg = MsrContractGenerator.ComputeOfferAggregate(o, o.StartVms);
            string calWaveTag = MsrCalendarAndMarketMath.FormatCalendarWaveTag(o.Path, MsrGlobalMarketEngine.WorldCalendarSeconds);

            // =================================================================
            // 1. CLIENT RFP HEADER + FACTION & BIDDING WINDOW
            // =================================================================
            // Row 1: bidding-window state + title. Row 2: quiet metadata tags that wrap.
            string winTxt;
            MsrTone winTone;
            if (o.IsClearanceTrial || o.TotalWindowSec <= 1f)
            {
                winTxt = o.IsFreshTender ? "NEW" : null;
                winTone = MsrTone.Ok;
            }
            else if (o.IsExpiringSoon)
            {
                winTxt = $"EXPIRING {MsrTenderBoardService.FormatCountdown(o.RemainingWindowSec)}";
                winTone = MsrTone.Warn;
            }
            else
            {
                winTxt = $"OPEN {MsrTenderBoardService.FormatCountdown(o.RemainingWindowSec)}";
                winTone = o.IsFreshTender ? MsrTone.Ok : MsrTone.Neutral;
            }
            MsrKit.EntityTitle(o.Title, winTxt, winTone);
            if (winTxt != null && ImGui.IsItemHovered())
                MsrImGuiWidgets.SetHoverHint(o.IsExpiringSoon
                    ? "Bidding window closing soon — after 0:00 this client awards the tender elsewhere."
                    : "Time remaining to accept this tender before it rotates off the market.", o.IsExpiringSoon ? MsrHintTone.Warn : MsrHintTone.Info, "TENDER");

            ImGui.Dummy(new Vector2(0f, 2f));
            MsrKit.BeginTagRow();
            MsrFactionDef fDef = MsrFactionBadge.ResolveDef(o.Faction, o.ClientName, o.Path);
            MsrKit.RowTag(fDef.ShortTag, fDef.AccentColor);
            if (ImGui.IsItemHovered())
                MsrImGuiWidgets.SetHoverHint($"{fDef.DisplayName} — {fDef.Tagline}. {fDef.LoreSummary}", MsrHintTone.Info, fDef.ShortTag);
            if (o.IsStoryArc && o.StoryStage > 0)
            {
                int storyTotal = Math.Max(o.StoryStage, MsrStoryArcService.GetTotalCount(MsrFactionCatalog.ResolveFaction(o.Faction, o.ClientName, o.Path)));
                MsrKit.RowTag($"Story {o.StoryStage}/{storyTotal}", MsrFactionBadge.StoryGold);
                if (ImGui.IsItemHovered())
                    MsrImGuiWidgets.SetHoverHint($"Faction Story Arc Chapter {o.StoryStage} of {storyTotal}. Completing it advances the faction's storyline.", MsrHintTone.Info, "STORY");
            }
            MsrKit.RowTag($"T{o.Tier}", MsrImGuiStyle.GetTierVec(o.Tier));
            MsrKit.RowTag(modeTag);
            MsrKit.RowTag(sizeFull);
            if (o.Mode == MsrWorkloadMode.SlaContinuous)
                MsrKit.RowTag($"{o.TermDays}d · {MsrCalendarAndMarketMath.FormatCadenceLabel(o.BillingCadence)}");
            MsrKit.RowTag(pathShort);
            (string archTxt, Vector4 archCol, string archTip) = MsrConsoleFormatters.GetArchetypeBadge(o.Archetype);
            MsrKit.RowTag(archTxt, o.Archetype == MsrWorkloadArchetype.LatencyCritical ? archCol : MsrImGuiStyle.TextSecondary);
            if (ImGui.IsItemHovered())
                MsrImGuiWidgets.SetHoverHint(archTip, MsrHintTone.Info, archTxt);
            (string diurTxt, _, string diurTip) = MsrConsoleFormatters.GetDiurnalBadge(o.DiurnalProfile);
            MsrKit.RowTag(diurTxt);
            if (ImGui.IsItemHovered())
                MsrImGuiWidgets.SetHoverHint(diurTip, MsrHintTone.Info, diurTxt);
            if (o.IsFreshTender && winTxt != null && !winTxt.Equals("NEW"))
                MsrKit.RowTag("New", MsrTone.Ok, "Freshly posted tender.");
            MsrKit.RowText(o.ClientName, MsrImGuiStyle.TextMuted);
            MsrKit.EndTagRow();

            ImGui.Spacing();

            // 1B. FACTION LORE & MISSION DOSSIER BRIEF
            MsrFactionBadge.DrawFactionDossierCard(
                $"OfferDossier_{o.OfferId}",
                o.Faction, o.ClientName, o.Path, o.StoryBrief, o.IsStoryArc, o.StoryStage);

            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();

            // =================================================================
            // 2. 4-CARD FINANCIAL & TERM KPI STRIP
            // =================================================================
            float yieldPct = (repYield - 1f) * 100f;
            string payVal = o.Mode == MsrWorkloadMode.SlaContinuous ? $"+{dispOfferPay:N0} Cr/hr" : $"{dispOfferPay:N0} Cr";
            string paySub = o.Mode == MsrWorkloadMode.SlaContinuous
                ? $"Lock {spotMkt:F2}x · +{yieldPct:F0}% yield (base +{baseOfferPay:N0})"
                : $"Spot {spotMkt:F2}x · +{yieldPct:F0}% yield (+{o.ReputationReward} Rep)";
            Vector4 rateAcc = spotMkt >= 1.15f ? MsrImGuiStyle.StatusOk
                            : spotMkt <= 0.88f ? MsrImGuiStyle.StatusErr
                            : MsrImGuiStyle.AccentOrange;

            string termVal, termSub;
            if (o.Mode == MsrWorkloadMode.SlaContinuous)
            {
                int estTermBonus = MsrCalendarAndMarketMath.ComputeTermCompletionBonus(
                    o.PayoutPerCycle, o.TermDays, spotMkt, repYield, MsrDifficultyProfile.EffectivePayoutMult, 100f);
                termVal = $"{o.TermDays} Days · {MsrCalendarAndMarketMath.FormatCadenceLabel(o.BillingCadence)}";
                termSub = $"+15% maturity ~+{estTermBonus:N0} Cr · Image {o.InitialDownloadGb:F1} GB";
            }
            else
            {
                termVal = $"Deadline {MsrConsoleFormatters.FormatTimeShort(o.BatchDeadlineSeconds)}";
                termSub = $"DL {o.InitialDownloadGb:F1} GB · Upload {o.UploadResultGb:F1} GB";
            }

            string vmShort = o.MaxVms > o.MinVms ? $"{o.StartVms} ({o.MinVms}–{o.MaxVms}) VM" : $"{o.StartVms} VM";
            string fleetVal = $"{vmShort} · {MsrHardwareSpecs.FormatStorageTb(o.StartTotalStorageTb)}";
            string fleetSub = $"{startAgg.StorageIoGbps:F1} GB/s I/O · {calWaveTag}";

            string riskVal, riskSub;
            if (o.Mode == MsrWorkloadMode.SlaContinuous)
            {
                MsrCalendarAndMarketMath.ComputeEarlyTerminationPenalty(
                    o.PayoutPerCycle, o.ReputationReward, o.TermSeconds, o.TermSeconds,
                    spotMkt, MsrDifficultyProfile.EffectivePayoutMult,
                    o.IsDedicatedGroup, o.StrictZeroThrottle, o.RequiresBlackBoxL2,
                    out int maxBuyoutCr, out _);
                riskVal = $"Break -{maxBuyoutCr:N0} Cr";
                riskSub = $"Breach -{oFine:N0} Cr / -{oRepLoss} Rep · +{o.ReputationReward} Rep";
            }
            else
            {
                riskVal = $"Miss -{oFine:N0} Cr";
                riskSub = $"-{oRepLoss} Rep on miss · 20s free cancel";
            }

            MsrImGuiWidgets.KpiStrip(
                new MsrKpiItem("CONTRACT RATE", payVal, paySub, rateAcc),
                new MsrKpiItem("TERM & TRANSFER", termVal, termSub, o.Mode == MsrWorkloadMode.SlaContinuous ? MsrImGuiStyle.AccentCyan : MsrImGuiStyle.UnitCompute),
                new MsrKpiItem("VM FLEET & SAN", fleetVal, fleetSub, MsrImGuiStyle.UnitStorage),
                new MsrKpiItem("BREAK / BREACH RISK", riskVal, riskSub, MsrImGuiStyle.StatusWarn));

            ImGui.Spacing();

            // =================================================================
            // 3. ONBOARDING LAUNCH BAR (NEUTRAL — OPENS BLANK DEPLOY MODAL)
            // =================================================================
            MsrImGuiWidgets.FramedCard(
                $"OfferOnboardBar_{o.OfferId}",
                MsrImGuiStyle.CardBg,
                MsrImGuiStyle.Border,
                MsrImGuiStyle.AccentOrange,
                4f,
                padR =>
                {
                    if (!hasAnyCluster)
                    {
                        const string mkClusLbl = "Open MSR-VE ->##DealMkClus";
                        float mkW = MsrImGuiWidgets.MeasureButtonWidth(mkClusLbl) + 4f;
                        MsrImGuiWidgets.Badge("NO CLUSTERS", MsrImGuiStyle.StatusWarn);
                        ImGui.SameLine();
                        MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextPrimary,
                            "Create an MSR-VE Cluster before onboarding off-world clients.",
                            Mathf.Max(120f, ImGui.GetContentRegionAvail().x - mkW - padR - 14f));
                        ImGui.SameLine();
                        MsrImGuiWidgets.AlignRight(mkW + padR, minGap: 8f);
                        if (MsrImGuiWidgets.Button(mkClusLbl, MsrImGuiStyle.ToneOrange))
                            ctx.SwitchTab(MsrConsoleTabId.MsrVe);
                        return;
                    }

                    string openBtnLbl = $"Onboard Client... ->##DealLaunch_{o.OfferId}";
                    float openW = MsrImGuiWidgets.MeasureButtonWidth(openBtnLbl) + 4f;
                    string gpuSummary = startAgg.GpuCores > 0 ? $" · {startAgg.GpuCores} vGPU" : string.Empty;
                    string specLine = $"{o.StartVms} VM(s) · {startAgg.CpuCores} vCPU · {MsrHardwareSpecs.FormatCapacityGb(startAgg.RamGb)}{gpuSummary} · {MsrHardwareSpecs.FormatStorageTb(o.StartTotalStorageTb)} SAN · {startAgg.WanGbps:F1}G WAN";

                    MsrImGuiWidgets.Badge("PROVISIONING", MsrImGuiStyle.AccentCyan);
                    ImGui.SameLine();
                    MsrImGuiWidgets.TextEllipsis(
                        MsrImGuiStyle.TextPrimary,
                        specLine,
                        Mathf.Max(120f, ImGui.GetContentRegionAvail().x - openW - padR - 14f));

                    ImGui.SameLine();
                    MsrImGuiWidgets.AlignRight(openW + padR, minGap: 8f);
                    if (MsrImGuiWidgets.Button(openBtnLbl, MsrImGuiStyle.ToneOrange))
                        ctx.ContractDeployPopup.Open(o, onOfferAccepted);
                });

            ImGui.Spacing();

            // Market Boom / Slump advisory callout
            if (spotMkt >= 1.15f || spotMkt <= 0.88f)
            {
                bool isBoom = spotMkt >= 1.15f;
                Vector4 calloutCol = isBoom ? MsrImGuiStyle.StatusOk : MsrImGuiStyle.StatusWarn;
                string calloutBadge = isBoom ? $"SECTOR BOOM {spotMkt:F2}x" : $"MARKET SLUMP {spotMkt:F2}x";
                string calloutMsg = o.Mode == MsrWorkloadMode.SlaContinuous
                    ? (isBoom
                        ? $"Signing now permanently locks {spotMkt:F2}x market pricing for the full {o.TermDays}-day fixed term (+15% maturity bonus)."
                        : o.TermDays <= 10
                            ? $"Spot rate is depressed ({spotMkt:F2}x), making this {o.TermDays}d short bridge useful filler until a boom returns."
                            : $"Note: {o.TermDays}-day term locks in a depressed {spotMkt:F2}x market rate.")
                    : (isBoom
                        ? $"Batch payout reflects strong {spotMkt:F2}x sector demand."
                        : $"Spot sector rate is depressed ({spotMkt:F2}x) during current market slump.");

                MsrImGuiWidgets.FramedCard(
                    $"OfferMarketCallout_{o.OfferId}",
                    MsrImGuiStyle.CardBg,
                    calloutCol,
                    calloutCol,
                    4f,
                    padR =>
                    {
                        MsrImGuiWidgets.Badge(calloutBadge, calloutCol);
                        ImGui.SameLine();
                        MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextPrimary, calloutMsg, Mathf.Max(120f, ImGui.GetContentRegionAvail().x - padR));
                    });
                ImGui.Spacing();
            }

            // =================================================================
            // 3B. BATCH CAMPAIGN SPECIFICATION (RAW RFP TERMS, NO ETA SPOILER)
            // =================================================================
            if (o.Mode == MsrWorkloadMode.BatchJob)
            {
                MsrBatchDeadlineBreakdown bdb = MsrComputePhysics.ComputeBatchDeadlineBreakdown(
                    o.Tier, o.MinWanTier, o.InitialDownloadGb, o.BatchComputeWorkUnits,
                    o.UploadResultGb, startAgg.StorageIoGbps, o.BatchDeadlineMargin);

                MsrImGuiWidgets.FramedCard(
                    $"OfferBatchBreakdown_{o.OfferId}",
                    MsrImGuiStyle.CardBg,
                    MsrImGuiStyle.Border,
                    MsrImGuiStyle.UnitCompute,
                    4f,
                    padR =>
                    {
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.UnitCompute, "BATCH CAMPAIGN SPECIFICATION");
                        ImGui.SameLine();
                        if (o.BatchForbidInterruptions)
                        {
                            MsrImGuiWidgets.Badge("STRICT NO-INTERRUPT", MsrImGuiStyle.StatusErr);
                            if (ImGui.IsItemHovered())
                                MsrImGuiWidgets.SetHoverHint("Continuous soak campaign: any sustained fault (>2.0s after 3.0s grace) corrupts the run!", MsrHintTone.Warn, "SOAK");
                        }
                        else
                        {
                            MsrImGuiWidgets.Badge("20% SAN CHECKPOINTS", MsrImGuiStyle.AccentCyan);
                            if (ImGui.IsItemHovered())
                                MsrImGuiWidgets.SetHoverHint("Saves 20% checkpoints to Cluster SAN (6s I/O burst); faults roll back to last saved checkpoint.", MsrHintTone.Info, "CKPT");
                        }
                        ImGui.SameLine();
                        MsrImGuiWidgets.Badge("EXPRESS +20%", MsrImGuiStyle.StatusOk);
                        if (ImGui.IsItemHovered())
                            MsrImGuiWidgets.SetHoverHint("Finish with >= 20% of deadline remaining for +20% Cr and +25% Reputation!", MsrHintTone.Info, "BONUS");

                        MsrImGuiWidgets.TextEllipsis(
                            MsrImGuiStyle.TextPrimary,
                            $"Deadline {MsrConsoleFormatters.FormatTimeShort(o.BatchDeadlineSeconds)}  ·  Download {o.InitialDownloadGb:F1} GB  ·  Compute {o.BatchComputeWorkUnits:N0} WU (Ref T{o.Tier} / T{bdb.RefWanTier} {bdb.RefWanGbps:F0}G)  ·  Upload {o.UploadResultGb:F1} GB",
                            Mathf.Max(120f, ImGui.GetContentRegionAvail().x - padR));
                    });
                ImGui.Spacing();
            }

            // =================================================================
            // 4. NEUTRAL CLIENT TECHNICAL SPECIFICATION TABLE
            // =================================================================
            MsrContractCompatChecklist.DrawClientRfpSpecsTable(o, startAgg);

            ImGui.Spacing();

            // =================================================================
            // 5. STARTING VM FLEET BLUEPRINT & CONTRACT CLAUSES
            // =================================================================
            DrawVmBlueprintAndTerms(o, oFine, oRepLoss);
        }

        private static void DrawVmBlueprintAndTerms(MsrContractOffer o, int breachFine, int breachRep)
        {
            MsrImGuiWidgets.BadgedSectionHeader(
                $"STARTING VM FLEET BLUEPRINT ({o.StartVms} VMs)",
                MsrContractGenerator.FormatOfferVmClassMix(o),
                o.IsDedicatedGroup ? "AUTONOMOUS" : (o.MaxVms > o.MinVms ? "SCALABLE" : "FIXED"),
                o.IsDedicatedGroup ? MsrImGuiStyle.GetTierVec(4) : MsrImGuiStyle.AccentCyan,
                "Each VM runs inside a single physical Compute Server's RAM, GPU, and vCPU allocation.",
                MsrImGuiStyle.TextPrimary);
            ImGui.Spacing();

            MsrVmTableView.DrawOfferVmBlueprintTable($"##OfferVmBpTbl_{o.OfferId}", o);

            ImGui.Spacing();

            if (o.IsDedicatedGroup)
            {
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.AccentCyan,
                    $"Lease Terms: Exclusive Private Cloud Cluster · Tenant dynamically scales {o.MinVms}–{o.MaxVms} VMs & {MsrHardwareSpecs.FormatStorageTb(o.MinTotalStorageTb)}–{MsrHardwareSpecs.FormatStorageTb(o.MaxTotalStorageTb)} SAN.");
                if (o.RequiresBlackBoxL2)
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.StatusWarn, "Air-Gap Clause: R&D compute is locked out of this Cluster while leased.");
            }
            else if (o.MaxVms > o.MinVms)
            {
                MsrVmSpec sw = MsrContractGenerator.GetPrimaryScaleWorkerSpec(o);
                string swGpu = sw.GpuCores > 0 ? $", {sw.GpuCores} vGPU ({sw.GpuVramGb}G VRAM)" : string.Empty;
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary,
                    $"Scaling Step (+1 [{MsrContractGenerator.GetVmClassTag(sw.Class)}]): {sw.CpuCores} vCPU, {MsrHardwareSpecs.FormatCapacityGb(sw.RamGb)} RAM{swGpu}, +{MsrHardwareSpecs.FormatStorageTb(sw.StorageTb)} SAN.");
            }

            if (o.StrictZeroThrottle)
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.StatusWarn, "Zero-Throttle SLA: Thermal throttling or CPU contention triggers immediate SLA decay.");

            if (o.Mode == MsrWorkloadMode.SlaContinuous)
            {
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.AccentCyan,
                    $"Fixed Term: {o.TermDays} Days · {MsrCalendarAndMarketMath.FormatCadenceLabel(o.BillingCadence)} Statements (+5% clean dividend at >=95% uptime) · +15% Maturity Bonus at >=80% SLA.");
            }
            MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted,
                $"Breach / Miss Penalty: -{breachFine:N0} Cr fine & -{breachRep} Sector Rep · Initial 20s free cancel grace window.");
        }

        private int CompareOffers(MsrContractOffer a, MsrContractOffer b)
        {
            switch (_sortMode)
            {
                case OfferSortMode.StoryFirst:
                {
                    int st = b.IsStoryArc.CompareTo(a.IsStoryArc);
                    if (st != 0) return st;
                    int tier = a.Tier.CompareTo(b.Tier);
                    if (tier != 0) return tier;
                    int payA = Mathf.RoundToInt(a.PayoutPerCycle * MsrGlobalMarketEngine.GetOfferEffectiveRateMultiplier(a));
                    int payB = Mathf.RoundToInt(b.PayoutPerCycle * MsrGlobalMarketEngine.GetOfferEffectiveRateMultiplier(b));
                    int pay = payB.CompareTo(payA);
                    if (pay != 0) return pay;
                    break;
                }
                case OfferSortMode.ExpiringSoon:
                {
                    float ra = a.TotalWindowSec > 1f ? a.RemainingWindowSec : float.MaxValue;
                    float rb = b.TotalWindowSec > 1f ? b.RemainingWindowSec : float.MaxValue;
                    int remCmp = ra.CompareTo(rb);
                    if (remCmp != 0) return remCmp;
                    break;
                }
                case OfferSortMode.HighestPayout:
                {
                    int payA = Mathf.RoundToInt(a.PayoutPerCycle * MsrGlobalMarketEngine.GetOfferEffectiveRateMultiplier(a));
                    int payB = Mathf.RoundToInt(b.PayoutPerCycle * MsrGlobalMarketEngine.GetOfferEffectiveRateMultiplier(b));
                    int pay = payB.CompareTo(payA);
                    if (pay != 0) return pay;
                    break;
                }
                case OfferSortMode.BestMarketLockIn:
                {
                    float ma = MsrGlobalMarketEngine.GetPathMarketMultiplier(a.Path);
                    float mb = MsrGlobalMarketEngine.GetPathMarketMultiplier(b.Path);
                    int mktCmp = mb.CompareTo(ma);
                    if (mktCmp != 0) return mktCmp;
                    break;
                }
                case OfferSortMode.ShortestBridgeTerm:
                {
                    int ta = a.Mode == MsrWorkloadMode.SlaContinuous ? a.TermDays : 999;
                    int tb = b.Mode == MsrWorkloadMode.SlaContinuous ? b.TermDays : 999;
                    int termCmp = ta.CompareTo(tb);
                    if (termCmp != 0) return termCmp;
                    break;
                }
                case OfferSortMode.LongestBoomLockIn:
                {
                    float sa = a.Mode == MsrWorkloadMode.SlaContinuous
                        ? a.TermDays * Math.Max(0.5f, MsrGlobalMarketEngine.GetPathMarketMultiplier(a.Path))
                        : 0f;
                    float sb = b.Mode == MsrWorkloadMode.SlaContinuous
                        ? b.TermDays * Math.Max(0.5f, MsrGlobalMarketEngine.GetPathMarketMultiplier(b.Path))
                        : 0f;
                    int lockCmp = sb.CompareTo(sa);
                    if (lockCmp != 0) return lockCmp;
                    break;
                }
                case OfferSortMode.Scale:
                {
                    int sz = b.Size.CompareTo(a.Size);
                    if (sz != 0) return sz;
                    int vms = b.StartVms.CompareTo(a.StartVms);
                    if (vms != 0) return vms;
                    int pay = b.PayoutPerCycle.CompareTo(a.PayoutPerCycle);
                    if (pay != 0) return pay;
                    break;
                }
                default: // Tier (ascending T1 -> T4, then payout descending)
                {
                    int tier = a.Tier.CompareTo(b.Tier);
                    if (tier != 0) return tier;
                    int payA = Mathf.RoundToInt(a.PayoutPerCycle * MsrGlobalMarketEngine.GetOfferEffectiveRateMultiplier(a));
                    int payB = Mathf.RoundToInt(b.PayoutPerCycle * MsrGlobalMarketEngine.GetOfferEffectiveRateMultiplier(b));
                    int pay = payB.CompareTo(payA);
                    if (pay != 0) return pay;
                    break;
                }
            }
            return a.OfferId.CompareTo(b.OfferId);
        }
    }
}
