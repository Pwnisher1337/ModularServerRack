using System;
using System.Collections.Generic;
using ImGuiNET;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Contracts Sub-Tab 2: Master–Detail Available Offers ("Deal Sheet") view.
    /// Features a compact single-row filter/sort toolbar, scrollable left offer list with live
    /// readiness indicators, and a right Deal Sheet with 4-card financial KPIs, Target Group
    /// admission controls, a live row-by-row compatibility checklist, and VM fleet blueprint.
    /// </summary>
    internal sealed class MsrContractOffersView
    {
        private enum OfferSortMode
        {
            ReadyFirst = 0,
            HighestPayout = 1,
            BestMarketLockIn = 2,
            ShortestBridgeTerm = 3,
            LongestBoomLockIn = 4,
            Tier = 5,
            Scale = 6
        }

        private readonly struct OfferFitKey : IEquatable<OfferFitKey>
        {
            public readonly int OfferId;
            public readonly long ScopeId;
            public readonly string GroupName;
            public readonly int VlanId;
            public readonly bool AutoIso;

            public OfferFitKey(int offerId, long scopeId, string groupName, int vlanId, bool autoIso)
            {
                OfferId = offerId;
                ScopeId = scopeId;
                GroupName = groupName ?? string.Empty;
                VlanId = vlanId;
                AutoIso = autoIso;
            }

            public bool Equals(OfferFitKey other)
            {
                return OfferId == other.OfferId &&
                       ScopeId == other.ScopeId &&
                       VlanId == other.VlanId &&
                       AutoIso == other.AutoIso &&
                       string.Equals(GroupName, other.GroupName, StringComparison.OrdinalIgnoreCase);
            }

            public override bool Equals(object obj) => obj is OfferFitKey other && Equals(other);

            public override int GetHashCode()
            {
                unchecked
                {
                    int h = OfferId;
                    h = (h * 397) ^ ScopeId.GetHashCode();
                    h = (h * 397) ^ VlanId;
                    h = (h * 397) ^ (AutoIso ? 1 : 0);
                    h = (h * 397) ^ StringComparer.OrdinalIgnoreCase.GetHashCode(GroupName);
                    return h;
                }
            }
        }

        private readonly struct CachedOfferFit
        {
            public readonly bool Fits;
            public readonly string Reason;

            public CachedOfferFit(bool fits, string reason)
            {
                Fits = fits;
                Reason = reason;
            }
        }

        private struct OfferListRow
        {
            public MsrContractOffer Offer;
            public bool FitsAnyGroup;
            public long BestScopeId;
            public string BestSiteName;
            public string BestGroupName;
            public int BestVlanId;
            public bool BestAutoIso;
        }

        private int _offerPathFilter = -1;
        private int _offerTierFilter;
        private int _offerSizeFilter = -1;
        private bool _readyOnlyFilter;
        private bool _showAdvancedFiltersLocal;
        private OfferSortMode _sortMode = OfferSortMode.ReadyFirst;
        private int _selectedOfferId;

        private readonly MsrDeploymentMatrixView _deployMatrix = new MsrDeploymentMatrixView();
        private readonly Dictionary<OfferFitKey, CachedOfferFit> _offerFitCache = new Dictionary<OfferFitKey, CachedOfferFit>();
        private readonly List<OfferListRow> _filteredRows = new List<OfferListRow>();
        private readonly List<MsrChecklistRow> _compatChecklistRows = new List<MsrChecklistRow>();
        private MsrNetworkSnapshot _cachedFitPrimarySnap;
        private int _cachedFitStateRev = -1;
        private int _cachedFitUnlockedCnt = -1;
        private int _cachedFitLinkedSig;

        public void Reset()
        {
            _offerFitCache.Clear();
            _deployMatrix.Reset();
            _cachedFitPrimarySnap = null;
            _cachedFitStateRev = -1;
            _cachedFitUnlockedCnt = -1;
            _cachedFitLinkedSig = 0;
            _selectedOfferId = 0;
            _showAdvancedFiltersLocal = false;
        }

        public void SelectPathFilter(MsrHostingPathKind path)
        {
            _offerPathFilter = (int)path;
            _offerTierFilter = 0;
            _offerSizeFilter = -1;
            _readyOnlyFilter = false;
            _showAdvancedFiltersLocal = true;
        }

        public void Draw(MsrConsoleContext ctx, ref MsrTimedBanner feedback, Action onOfferAccepted)
        {
            MsrNetworkSnapshot snap = ctx.Snapshot;
            if (snap == null) return;

            EnsureOfferFitCacheFresh(ctx);

            // Build filtered + sorted offer rows first so top guidance & toolbar have exact counts
            _filteredRows.Clear();
            int totalOffers = MsrHypervisorEngine.AvailableOffers.Count;
            int totalReadyOffers = 0;

            for (int i = 0; i < totalOffers; i++)
            {
                MsrContractOffer o = MsrHypervisorEngine.AvailableOffers[i];
                bool fitsAny = FindBestFittingGroup(ctx, o, out long bestScope, out string bestSite, out string bestGrp, out int bestVlan, out bool bestAutoIso);
                if (fitsAny) totalReadyOffers++;

                if (_offerPathFilter >= 0 && (int)o.Path != _offerPathFilter) continue;
                if (_offerTierFilter > 0 && o.Tier != _offerTierFilter) continue;
                if (_offerSizeFilter >= 0 && (int)o.Size != _offerSizeFilter) continue;
                if (_readyOnlyFilter && !fitsAny) continue;

                _filteredRows.Add(new OfferListRow
                {
                    Offer = o,
                    FitsAnyGroup = fitsAny,
                    BestScopeId = bestScope,
                    BestSiteName = bestSite,
                    BestGroupName = bestGrp,
                    BestVlanId = bestVlan,
                    BestAutoIso = bestAutoIso
                });
            }

            _filteredRows.Sort(CompareOfferRows);

            bool muteLockedWall = false;
            if (totalReadyOffers == 0)
            {
                MsrOfferBlockerDiagnosis diag = MsrOnboardingAdvisor.DiagnoseOffersZeroReady(snap);
                muteLockedWall = diag.IsSetupBlocker;
                MsrTimedBanner localDiagFeedback = feedback;

                MsrImGuiWidgets.InfoBox(
                    "OffersZeroReadyBox",
                    diag.Headline,
                    diag.Detail,
                    diag.Accent,
                    badgeText: diag.Badge,
                    drawFooter: () =>
                    {
                        if (!string.IsNullOrEmpty(diag.PrimaryLabel) && diag.OnPrimary != null)
                        {
                            MsrButtonTone tone = diag.PrimaryEmphasized ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.TonePrimary;
                            bool clicked = diag.PrimaryRequiresControl
                                ? ctx.ControlButton($"{diag.PrimaryLabel}##OffDiagPri", tone)
                                : MsrImGuiWidgets.Button($"{diag.PrimaryLabel}##OffDiagPri", tone);
                            if (clicked)
                            {
                                diag.OnPrimary(ctx);
                                if (!string.IsNullOrEmpty(diag.FeedbackMessage))
                                    localDiagFeedback.Show(diag.FeedbackMessage, 5.0f, MsrImGuiStyle.StatusOk);
                            }
                        }

                        if (!string.IsNullOrEmpty(diag.SecondaryLabel) && diag.OnSecondary != null)
                        {
                            ImGui.SameLine();
                            if (MsrImGuiWidgets.Button($"{diag.SecondaryLabel}##OffDiagSec", MsrImGuiStyle.ToneDark))
                                diag.OnSecondary(ctx);
                        }
                    });
                feedback = localDiagFeedback;
                ImGui.Spacing();
            }

            // =================================================================
            // COMPACT SINGLE-ROW FILTER & SORT TOOLBAR
            // =================================================================
            DrawFilterToolbar(ctx, totalReadyOffers, ref feedback);
            ImGui.Spacing();

            if (_filteredRows.Count == 0)
            {
                MsrTimedBanner localEmptyFeedback = feedback;
                MsrImGuiWidgets.InfoBox(
                    "NoMatchingOffersBox",
                    "No offers match the active filters",
                    "Reset your Path / Tier / Size / Ready-Only filters or click Refresh Offers to pull a fresh batch of off-world client proposals.",
                    MsrImGuiStyle.TextSecondary,
                    badgeText: "EMPTY",
                    drawFooter: () =>
                    {
                        if (MsrImGuiWidgets.Button("Reset Filters##ResetOffFlt", MsrImGuiStyle.TonePrimary))
                        {
                            _offerPathFilter = -1;
                            _offerTierFilter = 0;
                            _offerSizeFilter = -1;
                            _readyOnlyFilter = false;
                        }
                        ImGui.SameLine();
                        if (ctx.ControlButton("Refresh Offers##EmptyRefOff", MsrImGuiStyle.ToneDark))
                        {
                            ctx.Motherboard.SendRefreshOffers();
                            localEmptyFeedback.Show("Refreshed available client contract offers.", 5.0f);
                        }
                    });
                feedback = localEmptyFeedback;
                return;
            }

            // Keep selection sticky by OfferId
            OfferListRow selectedRow = _filteredRows[0];
            bool foundSel = false;
            for (int i = 0; i < _filteredRows.Count; i++)
            {
                if (_filteredRows[i].Offer.OfferId == _selectedOfferId)
                {
                    selectedRow = _filteredRows[i];
                    foundSel = true;
                    break;
                }
            }
            if (!foundSel)
                _selectedOfferId = selectedRow.Offer.OfferId;

            float totalAvailW = ImGui.GetContentRegionAvail().x;
            float minLeftW = Mathf.Ceil(ImGui.CalcTextSize("T4 DED · AI Training · +999 Cr/hr · 24 VMs").x + 48f);
            float maxLeftW = Mathf.Max(minLeftW + 40f, Mathf.Floor(totalAvailW * 0.42f));
            float leftW = Mathf.Clamp(Mathf.Floor(totalAvailW * 0.39f), minLeftW, maxLeftW);
            float hardCapLeftW = Mathf.Max(320f, Mathf.Floor(totalAvailW * 0.44f));
            if (leftW > hardCapLeftW) leftW = hardCapLeftW;

            // --- PANE 1: Scrollable Offer List ---
            if (ImGui.BeginChild("##OffersListPane", new Vector2(leftW, 0f), true))
            {
                string rightHint = totalReadyOffers > 0
                    ? $"{totalReadyOffers} Ready"
                    : muteLockedWall
                        ? "Setup step above unlocks T1"
                        : $"{MsrContractCatalog.All.Length} catalog";
                MsrImGuiWidgets.SectionHeader(
                    $"OFFERS ({_filteredRows.Count}/{totalOffers})",
                    rightHint,
                    totalReadyOffers > 0 ? MsrImGuiStyle.StatusOk : MsrImGuiStyle.AccentOrange);
                ImGui.Spacing();

                for (int i = 0; i < _filteredRows.Count; i++)
                {
                    OfferListRow row = _filteredRows[i];
                    bool isSel = row.Offer.OfferId == selectedRow.Offer.OfferId;
                    if (DrawOfferListCard(row, isSel, muteLockedWall))
                    {
                        _selectedOfferId = row.Offer.OfferId;
                        selectedRow = row;
                    }
                }
            }
            ImGui.EndChild();

            ImGui.SameLine();

            // --- PANE 2: Selected Offer Deal Sheet ---
            if (ImGui.BeginChild("##OfferDealSheetPane", Vector2.zero, true))
            {
                DrawOfferDealSheet(ctx, selectedRow, ref feedback, onOfferAccepted);
            }
            ImGui.EndChild();
        }

        private void DrawFilterToolbar(
            MsrConsoleContext ctx,
            int readyCount,
            ref MsrTimedBanner feedback)
        {
            float sp = ImGui.GetStyle().ItemSpacing.x;
            bool compactStage1 = MsrProgressionTracker.EvaluateStage(ctx.Snapshot) == MsrProgressionStage.ClosetSetup &&
                                 MsrProgressionTracker.GetHighestUnlockedTier() == 1 &&
                                 !_showAdvancedFiltersLocal &&
                                 _offerPathFilter < 0 &&
                                 _offerTierFilter == 0 &&
                                 _offerSizeFilter < 0;

            if (!compactStage1)
            {
                // Path Combo (auto-sized to exact font metrics)
                string pathPrev = _offerPathFilter < 0
                    ? "Path: All"
                    : $"Path: {MsrContractGenerator.GetPathShortName((MsrHostingPathKind)_offerPathFilter)}";
                if (MsrImGuiWidgets.BeginAutoCombo("##OfferPathCombo", pathPrev, minWidth: 145f))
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

                // Tier Combo
                ImGui.SameLine();
                string tierPrev = _offerTierFilter == 0 ? "Tier: All" : $"Tier: T{_offerTierFilter}";
                if (MsrImGuiWidgets.BeginAutoCombo("##OfferTierCombo", tierPrev, minWidth: 96f))
                {
                    if (ImGui.Selectable("All Tiers##ot_0", _offerTierFilter == 0))
                        _offerTierFilter = 0;
                    for (int t = 1; t <= 4; t++)
                    {
                        if (ImGui.Selectable($"Tier {t} (T{t})##ot_{t}", _offerTierFilter == t))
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
                if (MsrImGuiWidgets.BeginAutoCombo("##OfferSizeCombo", sizePrev, minWidth: 118f))
                {
                    for (int si = 0; si < sizeComboLabels.Length; si++)
                    {
                        if (ImGui.Selectable($"{sizeComboLabels[si]}##os_{si}", _offerSizeFilter == sizeVals[si]))
                            _offerSizeFilter = sizeVals[si];
                    }
                    ImGui.EndCombo();
                }

                ImGui.SameLine();
            }

            // Sort Combo
            string[] sortLabels =
            {
                "Ready First",
                "Effective Payout",
                "Best Market Lock",
                "Shortest Bridge Term",
                "Longest Boom Lock",
                "Tier",
                "Scale / Size"
            };
            string sortPrev = $"Sort: {sortLabels[(int)_sortMode]}";
            if (MsrImGuiWidgets.BeginAutoCombo("##OfferSortCombo", sortPrev, minWidth: 158f))
            {
                for (int s = 0; s < sortLabels.Length; s++)
                {
                    if (ImGui.Selectable($"{sortLabels[s]}##osort_{s}", (int)_sortMode == s))
                        _sortMode = (OfferSortMode)s;
                }
                ImGui.EndCombo();
            }

            // Ready Only Checkbox
            ImGui.SameLine();
            ImGui.Checkbox($"Ready ({readyCount})##OfferReadyOnly", ref _readyOnlyFilter);
            if (ImGui.IsItemHovered())
                MsrImGuiWidgets.ShowTooltip("Show only offers that currently fit on at least one of your MSR-VE Clusters.");

            if (compactStage1)
            {
                ImGui.SameLine();
                if (MsrImGuiWidgets.Button("Filters...##OfferShowAdvFlt", MsrImGuiStyle.ToneDark))
                    _showAdvancedFiltersLocal = true;
                if (ImGui.IsItemHovered())
                    MsrImGuiWidgets.ShowTooltip("Show Hosting Path, Tier, and Scale filter dropdowns.");
            }

            // Reset link if any filter is active
            bool anyFilter = _offerPathFilter >= 0 || _offerTierFilter > 0 || _offerSizeFilter >= 0 || _readyOnlyFilter;
            float refreshW = MsrImGuiWidgets.MeasureButtonWidth("Refresh Offers##RefOffersBtn");
            float resetW = anyFilter ? MsrImGuiWidgets.MeasureButtonWidth("Reset##RstOffTop") + sp : 0f;
            float rightW = refreshW + resetW + 4f;

            ImGui.SameLine();
            MsrImGuiWidgets.AlignRight(rightW, minGap: 8f);
            if (anyFilter)
            {
                if (MsrImGuiWidgets.Button("Reset##RstOffTop", MsrImGuiStyle.ToneDark))
                {
                    _offerPathFilter = -1;
                    _offerTierFilter = 0;
                    _offerSizeFilter = -1;
                    _readyOnlyFilter = false;
                }
                ImGui.SameLine();
            }
            if (ctx.ControlButton("Refresh Offers##RefOffersBtn", MsrImGuiStyle.ToneDark))
            {
                ctx.Motherboard.SendRefreshOffers();
                feedback.Show("Refreshed available client contract offers.", 5.0f);
            }
        }

        private static bool DrawOfferListCard(OfferListRow row, bool selected, bool muteLockedWall)
        {
            MsrContractOffer o = row.Offer;
            Vector4 dotCol = row.FitsAnyGroup
                ? MsrImGuiStyle.StatusOk
                : (o.IsDedicatedGroup ? MsrImGuiStyle.GetTierVec(4) : MsrImGuiStyle.GetTierVec(o.Tier));

            string rightTag = row.FitsAnyGroup ? "READY"
                            : o.IsDedicatedGroup ? "DEDICATED"
                            : (muteLockedWall ? $"T{o.Tier}" : "LOCKED");
            Vector4 rightCol = row.FitsAnyGroup ? MsrImGuiStyle.StatusOk
                             : o.IsDedicatedGroup ? MsrImGuiStyle.GetTierVec(4)
                             : MsrImGuiStyle.TextMuted;

            float pathMkt = MsrGlobalMarketEngine.GetPathMarketMultiplier(o.Path);
            float effMult = MsrGlobalMarketEngine.GetOfferEffectiveRateMultiplier(o);
            int dispPay = Math.Max(1, Mathf.RoundToInt(o.PayoutPerCycle * MsrConfig.ContractPayoutMultiplier * effMult));
            string payPart = o.Mode == MsrWorkloadMode.SlaContinuous ? $"+{dispPay:N0}/hr" : $"{dispPay:N0} Cr";
            string sizeShort = MsrContractGenerator.GetContractSizeShort(o.Size);
            string termPart = o.Mode == MsrWorkloadMode.SlaContinuous
                ? $"{o.TermDays}d @{pathMkt:F2}x"
                : $"Batch @{pathMkt:F2}x";
            (string diurTxt, _, _) = MsrConsoleFormatters.GetDiurnalBadge(o.DiurnalProfile);
            string pathShort = MsrContractGenerator.GetPathShortName(o.Path);
            string vmPart = o.MaxVms > o.MinVms ? $"{o.StartVms}–{o.MaxVms} VM" : $"{o.StartVms} VM";
            string archShort = MsrComputePhysics.GetArchetypeShortTag(o.Archetype);
            string sub = $"T{o.Tier} {sizeShort} · {termPart} · {pathShort} · {payPart} · {vmPart}";

            Vector4? readyBorder = row.FitsAnyGroup
                ? (Vector4?)new Vector4(MsrImGuiStyle.StatusOk.x, MsrImGuiStyle.StatusOk.y, MsrImGuiStyle.StatusOk.z, 0.55f)
                : null;

            return MsrImGuiWidgets.SelectableCard(
                $"offer_row_{o.OfferId}",
                o.Title,
                sub,
                dotCol,
                selected,
                rightTag: rightTag,
                rightTagColor: rightCol,
                drawHoverTooltip: () => MsrImGuiWidgets.ShowTooltip(
                    $"{o.Title} — {o.ClientName}\n{archShort} · {diurTxt} · Spot Market {pathMkt:F2}x · Eff {effMult:F2}x\n{(row.FitsAnyGroup ? $"Ready on Cluster: {(string.IsNullOrEmpty(row.BestSiteName) ? row.BestGroupName : $"{row.BestSiteName} · {row.BestGroupName}")}" : "Click to view compatibility checklist")}"),
                borderColor: readyBorder);
        }

        private void DrawOfferDealSheet(
            MsrConsoleContext ctx,
            OfferListRow row,
            ref MsrTimedBanner feedback,
            Action onOfferAccepted)
        {
            MsrContractOffer o = row.Offer;

            _deployMatrix.ResolveSelection(
                ctx, o, row.BestScopeId, row.BestGroupName, row.BestVlanId, row.BestAutoIso,
                out MsrNetworkSnapshot targetSnap, out string selGrp, out int selVlanId, out bool autoIsoVlan);
            if (targetSnap == null) targetSnap = ctx.Snapshot;

            string rejectReason = string.Empty;
            bool canAccept = !string.IsNullOrEmpty(selGrp) && CheckOfferFitCached(targetSnap, o, selGrp, selVlanId, autoIsoVlan, out rejectReason);
            if (string.IsNullOrEmpty(selGrp))
                rejectReason = "Create an MSR-VE Cluster first";

            string modeTag = o.Mode == MsrWorkloadMode.SlaContinuous ? "SLA" : "BATCH";
            string sizeFull = MsrContractGenerator.GetContractSizeFull(o.Size);
            string pathShort = MsrContractGenerator.GetPathShortName(o.Path);
            float spotMkt = MsrGlobalMarketEngine.GetPathMarketMultiplier(o.Path);
            float repYield = MsrGlobalMarketEngine.GetLiveReputationYieldMultiplier(o.Path);
            float effMult = spotMkt * repYield;
            int baseOfferPay = Math.Max(1, Mathf.RoundToInt(o.PayoutPerCycle * MsrConfig.ContractPayoutMultiplier));
            int dispOfferPay = Math.Max(1, Mathf.RoundToInt(o.PayoutPerCycle * MsrConfig.ContractPayoutMultiplier * effMult));
            MsrHypervisorEngine.ComputeOfferBreachPenalty(o, out int oFine, out int oRepLoss);
            MsrVmAggregateSpec startAgg = MsrContractGenerator.ComputeOfferAggregate(o, o.StartVms);
            string calWaveTag = MsrCalendarAndMarketMath.FormatCalendarWaveTag(o.Path, MsrGlobalMarketEngine.WorldCalendarSeconds);

            // =================================================================
            // 1. DEAL SHEET HEADER
            // =================================================================
            MsrImGuiWidgets.Badge(canAccept ? "READY" : (o.IsDedicatedGroup ? "DEDICATED" : "LOCKED"),
                canAccept ? MsrImGuiStyle.StatusOk : (o.IsDedicatedGroup ? MsrImGuiStyle.GetTierVec(4) : MsrImGuiStyle.StatusWarn));
            ImGui.SameLine();
            MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextPrimary, o.Title, Mathf.Max(120f, ImGui.GetContentRegionAvail().x));

            MsrImGuiWidgets.Badge(modeTag, o.Mode == MsrWorkloadMode.SlaContinuous ? MsrImGuiStyle.AccentOrange : MsrImGuiStyle.UnitCompute);
            ImGui.SameLine();
            MsrImGuiWidgets.Badge($"T{o.Tier}", MsrImGuiStyle.GetTierVec(o.Tier));
            ImGui.SameLine();
            MsrImGuiWidgets.Badge(sizeFull, o.IsDedicatedGroup ? MsrImGuiStyle.GetTierVec(4) : MsrImGuiStyle.AccentCyan);
            ImGui.SameLine();
            if (o.Mode == MsrWorkloadMode.SlaContinuous)
            {
                MsrImGuiWidgets.Badge($"{o.TermDays}D · {MsrCalendarAndMarketMath.FormatCadenceLabel(o.BillingCadence).ToUpperInvariant()}", MsrImGuiStyle.AccentCyan);
                ImGui.SameLine();
            }
            MsrImGuiWidgets.Badge(pathShort, MsrImGuiStyle.TextSecondary);
            ImGui.SameLine();
            (string archTxt, Vector4 archCol, string archTip) = MsrConsoleFormatters.GetArchetypeBadge(o.Archetype);
            MsrImGuiWidgets.Badge(archTxt, archCol);
            if (ImGui.IsItemHovered())
                MsrImGuiWidgets.ShowTooltip(archTip);
            ImGui.SameLine();
            MsrConsoleFormatters.DrawDiurnalBadge(o.DiurnalProfile);
            ImGui.SameLine();
            MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextSecondary, $"—  {o.ClientName}");

            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();

            // =================================================================
            // 2. 4-CARD FINANCIAL & TERM KPI STRIP
            // =================================================================
            float yieldPct = (repYield - 1f) * 100f;
            float wanGBps = targetSnap.TotalWanBandwidthGbps / 8f;
            string etaShort = wanGBps > 0.001f ? MsrConsoleFormatters.FormatTimeShort(o.InitialDownloadGb / wanGBps) : "NO WAN";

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
                    o.PayoutPerCycle, o.TermDays, spotMkt, repYield, MsrConfig.ContractPayoutMultiplier, 100f);
                termVal = $"{o.TermDays} Days · {MsrCalendarAndMarketMath.FormatCadenceLabel(o.BillingCadence)}";
                termSub = $"+15% maturity ~+{estTermBonus:N0} Cr · DL ~{etaShort}";
            }
            else
            {
                termVal = $"Deadline {MsrConsoleFormatters.FormatTimeShort(o.BatchDeadlineSeconds)}";
                termSub = $"DL {o.InitialDownloadGb:F1} GB (~{etaShort} @ {targetSnap.TotalWanBandwidthGbps:F0}G)";
            }

            string vmShort = o.MaxVms > o.MinVms ? $"{o.StartVms} ({o.MinVms}–{o.MaxVms}) VM" : $"{o.StartVms} VM";
            string fleetVal = $"{vmShort} · {MsrHardwareSpecs.FormatStorageTb(o.StartTotalStorageTb)}";
            string fleetSub = $"{startAgg.StorageIoGbps:F1} GB/s I/O · {calWaveTag}";

            string riskVal, riskSub;
            if (o.Mode == MsrWorkloadMode.SlaContinuous)
            {
                MsrCalendarAndMarketMath.ComputeEarlyTerminationPenalty(
                    o.PayoutPerCycle, o.ReputationReward, o.TermSeconds, o.TermSeconds,
                    spotMkt, MsrConfig.ContractPayoutMultiplier,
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
                new MsrKpiItem("LOCKED RATE", payVal, paySub, rateAcc),
                new MsrKpiItem("CONTRACT TERM", termVal, termSub, o.Mode == MsrWorkloadMode.SlaContinuous ? MsrImGuiStyle.AccentCyan : MsrImGuiStyle.UnitCompute),
                new MsrKpiItem("VM FLEET & SAN", fleetVal, fleetSub, MsrImGuiStyle.UnitStorage),
                new MsrKpiItem("BREAK / BREACH RISK", riskVal, riskSub, wanGBps > 0.001f ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.StatusErr));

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
                            : $"Warning: {o.TermDays}-day term will lock in a depressed {spotMkt:F2}x market rate. Consider a short bridge term instead.")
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
            // 3. MSR-VE DEPLOYMENT MATRIX (SITE / CLUSTER / VLAN / VM PLACEMENT)
            // =================================================================
            _deployMatrix.Draw(
                ctx, o, targetSnap, selGrp, selVlanId, autoIsoVlan,
                canAccept, rejectReason,
                evalClusterFitLabel: (evSnap, evOffer, evGrp, evVlan, evAutoIso) =>
                {
                    MsrGroupSnapshot evGs = MsrConsoleContext.FindGroup(evSnap, evGrp);
                    if (evGs != null && evGs.Role == MsrClusterRole.ResearchLab)
                        return "  [R&D LAB]";
                    bool f = CheckOfferFitCached(evSnap, evOffer, evGrp, evVlan, evAutoIso, out string r);
                    return f ? "  (READY)" : $"  [{r}]";
                },
                ref feedback,
                out bool acceptedNow);

            if (acceptedNow)
            {
                onOfferAccepted?.Invoke();
                return;
            }

            ImGui.Spacing();

            // =================================================================
            // 3B. BATCH CAMPAIGN & DEADLINE BREAKDOWN (BATCH OFFERS ONLY)
            // =================================================================
            if (o.Mode == MsrWorkloadMode.BatchJob)
            {
                MsrBatchDeadlineBreakdown bdb = MsrComputePhysics.ComputeBatchDeadlineBreakdown(
                    o.Tier, o.MinWanTier, o.InitialDownloadGb, o.BatchComputeWorkUnits,
                    o.UploadResultGb, startAgg.StorageIoGbps, o.BatchDeadlineMargin);
                MsrGroupSnapshot estGrp = MsrConsoleContext.FindGroup(targetSnap, selGrp);
                float estEtaSec = estGrp != null
                    ? MsrComputePhysics.EstimateBatchEtaOnCluster(
                        o.Tier, o.InitialDownloadGb, 0f, o.BatchComputeWorkUnits, 0f, o.UploadResultGb, 0f,
                        MsrContractPhase.Downloading, estGrp.OnlineCpuCores, estGrp.OnlineGpuCores,
                        estGrp.AvgCpuClockGhz, estGrp.AvgGpuClockGhz, 0f,
                        targetSnap.TotalWanBandwidthGbps, targetSnap.TotalLanFabricGbps, estGrp.OnlineStorageThroughputGbps)
                    : bdb.IdealTotalSec;

                MsrImGuiWidgets.FramedCard(
                    $"OfferBatchBreakdown_{o.OfferId}",
                    MsrImGuiStyle.CardBg,
                    MsrImGuiStyle.AccentCyan,
                    MsrImGuiStyle.AccentCyan,
                    4f,
                    padR =>
                    {
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.AccentCyan, "BATCH CAMPAIGN & DEADLINE BREAKDOWN");
                        ImGui.SameLine();
                        if (o.BatchForbidInterruptions)
                        {
                            MsrImGuiWidgets.Badge("STRICT NO-INTERRUPT", MsrImGuiStyle.StatusErr);
                            if (ImGui.IsItemHovered())
                                MsrImGuiWidgets.ShowTooltip("Continuous soak campaign: any sustained fault (>2.0s after 3.0s grace) corrupts the run!");
                        }
                        else
                        {
                            MsrImGuiWidgets.Badge("20% SAN CHECKPOINTS", MsrImGuiStyle.AccentCyan);
                            if (ImGui.IsItemHovered())
                                MsrImGuiWidgets.ShowTooltip("Saves 20% checkpoints to Group SAN (6s I/O burst); faults roll back to last saved checkpoint.");
                        }
                        ImGui.SameLine();
                        MsrImGuiWidgets.Badge("EXPRESS +20%", MsrImGuiStyle.StatusOk);
                        if (ImGui.IsItemHovered())
                            MsrImGuiWidgets.ShowTooltip("Finish with >= 20% of deadline remaining for +20% Cr and +25% Reputation!");

                        MsrImGuiWidgets.TextEllipsis(
                            MsrImGuiStyle.TextPrimary,
                            $"Deadline {MsrConsoleFormatters.FormatTimeShort(o.BatchDeadlineSeconds)} ({bdb.DeadlineMargin:F2}x)  =  DL {MsrConsoleFormatters.FormatTimeShort(bdb.MinWanIngestSec)} (T{bdb.RefWanTier} ref {bdb.RefWanGbps:F0}G) + Compute {MsrConsoleFormatters.FormatTimeShort(bdb.IdealComputeSec)} + Upload {MsrConsoleFormatters.FormatTimeShort(bdb.MinWanUploadSec)}",
                            Mathf.Max(120f, ImGui.GetContentRegionAvail().x - padR));

                        if (estGrp != null)
                        {
                            bool fitsDeadline = estEtaSec <= o.BatchDeadlineSeconds;
                            bool fitsExpress = estEtaSec <= o.BatchDeadlineSeconds * 0.80f;
                            Vector4 etaCol = !fitsDeadline ? MsrImGuiStyle.StatusErr : (fitsExpress ? MsrImGuiStyle.StatusOk : MsrImGuiStyle.StatusWarn);
                            string etaVerdict = fitsExpress ? "Express +20% achievable"
                                              : fitsDeadline ? "Fits deadline (tight margin)"
                                              : "ETA EXCEEDS DEADLINE — add faster silicon or WAN!";
                            MsrImGuiWidgets.TextEllipsis(
                                etaCol,
                                $"Live Est. on '{estGrp.GroupName}': {MsrConsoleFormatters.FormatTimeShort(estEtaSec)}  ({etaVerdict})",
                                Mathf.Max(120f, ImGui.GetContentRegionAvail().x - padR));
                        }
                    });
                ImGui.Spacing();
            }

            // =================================================================
            // 4. LIVE COMPATIBILITY CHECKLIST (MIRRORS CanGroupFit 1:1)
            // =================================================================
            DrawCompatibilityChecklist(ctx, targetSnap, o, selGrp, selVlanId, autoIsoVlan, startAgg, canAccept, rejectReason);

            ImGui.Spacing();

            // =================================================================
            // 5. STARTING VM FLEET BLUEPRINT & CONTRACT TERMS
            // =================================================================
            DrawVmBlueprintAndTerms(o, oFine, oRepLoss);
        }

        private void DrawCompatibilityChecklist(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot snap,
            MsrContractOffer o,
            string targetGroupName,
            int targetVlanId,
            bool autoCreateIsoVlan,
            MsrVmAggregateSpec startAgg,
            bool overallCanAccept,
            string overallRejectReason)
        {
            if (snap == null) snap = ctx.Snapshot;
            MsrGroupSnapshot grp = MsrConsoleContext.FindGroup(snap, targetGroupName);
            long scopeId = MsrHypervisorEngine.GetNetworkScopeId(snap);
            int ovcCap = grp != null ? MsrHypervisorEngine.GetGroupOvercommitRatio(scopeId, grp.GroupName) : MsrHypervisorEngine.DefaultOvercommitRatio;
            MsrGroupAllocation used = grp != null ? MsrHypervisorEngine.ComputeGroupAllocation(snap, grp.GroupName) : default;
            float netWanUsed = MsrHypervisorEngine.ComputeNetworkCommittedWanGbps(snap);

            string hdrRight = grp != null ? $"vs Cluster '{grp.GroupName}' ({ovcCap}:1)" : "Network Checks Only";
            MsrImGuiWidgets.BadgedSectionHeader(
                "LIVE COMPATIBILITY CHECKLIST",
                hdrRight,
                overallCanAccept ? "ALL PASS" : "BLOCKED",
                overallCanAccept ? MsrImGuiStyle.StatusOk : MsrImGuiStyle.StatusWarn,
                "Live hardware, VLAN, security, exclusivity, and per-host placement checks against the selected Target Cluster.",
                MsrImGuiStyle.TextPrimary);
            ImGui.Spacing();

            _compatChecklistRows.Clear();
            bool anyIndividualFail = false;

            void AddCheck(bool ok, string badge, string req, string need, string avail)
            {
                if (!ok) anyIndividualFail = true;
                _compatChecklistRows.Add(MsrChecklistRow.Create(ok, badge, req, need, avail));
            }

            if (grp != null)
            {
                // 0. Cluster Role check (Production vs R&D Lab)
                if (grp.Role == MsrClusterRole.ResearchLab)
                {
                    AddCheck(false, "R&D LAB", "Cluster Role", "Production Cluster",
                        $"Cluster '{grp.GroupName}' is dedicated to R&D Lab — switch role in Research or pick a Production cluster.");
                }

                // 1. Cluster Exclusivity check
                MsrActiveContract existingDed = MsrHypervisorEngine.FindDedicatedContractForGroup(snap, grp.GroupName);
                int activeInGroup = CountActiveContractsInGroup(snap, grp.GroupName);
                if (existingDed != null)
                {
                    AddCheck(false, "BLOCKED", "Cluster Access", "Available Cluster", $"Locked by '{existingDed.Title}'");
                }
                else if (o.IsDedicatedGroup)
                {
                    bool exclusiveOk = activeInGroup == 0;
                    AddCheck(exclusiveOk, exclusiveOk ? "OK" : "BUSY", "Exclusive Lease", "Empty Cluster (0 active)",
                        exclusiveOk ? "Empty & ready for exclusive lease" : $"{activeInGroup} active contract(s) in cluster");
                }

                // 1B. VLAN Tenancy & Routing Check
                bool usesWan = o.StartWanGbps > 0.01f || o.InitialDownloadGb > 0.01f || o.UploadResultGb > 0.01f;
                bool vlanOk = MsrGroupAdmissionService.CanContractUseVlan(
                    snap, grp.GroupName, targetVlanId, autoCreateIsoVlan,
                    o.RequiresPinFirewall, o.RequiresBlackBoxL2, o.IsDedicatedGroup,
                    usesWan, 0, out string vlanReason);
                string vlanNeed = (o.IsDedicatedGroup || o.RequiresBlackBoxL2) ? "Single-Client Isolated VLAN" : "Compatible VLAN";
                string vlanHave = autoCreateIsoVlan
                    ? "+ Auto-Create Isolated VLAN"
                    : (vlanOk ? $"VLAN {targetVlanId} OK" : vlanReason);
                AddCheck(vlanOk, vlanOk ? "OK" : "VLAN", "VLAN Segment", vlanNeed, vlanHave);

                // 2. Dedicated Floor Specs vs Shared Offer Headroom Checks
                if (o.IsDedicatedGroup)
                {
                    if (o.MinGroupComputeHosts > 0)
                    {
                        bool ok = grp.OnlineComputeCount >= o.MinGroupComputeHosts;
                        AddCheck(ok, ok ? "OK" : "SHORT", "Floor: Compute Hosts", $"{o.MinGroupComputeHosts} online", $"{grp.OnlineComputeCount} online");
                    }
                    if (o.MinGroupCpuCores > 0)
                    {
                        bool ok = grp.OnlineCpuCores >= o.MinGroupCpuCores;
                        AddCheck(ok, ok ? "OK" : "SHORT", "Floor: Physical CPU", $"{o.MinGroupCpuCores} pCPU", $"{grp.OnlineCpuCores} pCPU online");
                    }
                    if (o.MinGroupRamGb > 0)
                    {
                        bool ok = grp.OnlineRamGb >= o.MinGroupRamGb;
                        AddCheck(ok, ok ? "OK" : "SHORT", "Floor: ECC RAM", MsrHardwareSpecs.FormatCapacityGb(o.MinGroupRamGb), MsrHardwareSpecs.FormatCapacityGb(grp.OnlineRamGb) + " online");
                    }
                    if (o.MinGroupGpuCores > 0 || o.MinGroupGpuVramGb > 0)
                    {
                        bool ok = grp.OnlineGpuCores >= o.MinGroupGpuCores && grp.OnlineGpuVramGb >= o.MinGroupGpuVramGb;
                        AddCheck(ok, ok ? "OK" : "SHORT", "Floor: GPU / VRAM",
                            $"{o.MinGroupGpuCores} pGPU · {o.MinGroupGpuVramGb} GB",
                            $"{grp.OnlineGpuCores} pGPU · {grp.OnlineGpuVramGb} GB online");
                    }
                    if (o.MinGroupStorageTb > 0.01f || o.MinGroupStorageIoGbps > 0.01f || o.StartTotalStorageTb > 0.01f)
                    {
                        float sanThin = MsrHypervisorEngine.GetGroupSanThinRatio(scopeId, grp.GroupName);
                        float virtualSanCapTb = grp.OnlineStorageTb * sanThin;
                        bool floorTbOk = grp.OnlineStorageTb >= o.MinGroupStorageTb - 0.05f;
                        bool floorIoOk = grp.OnlineStorageThroughputGbps >= o.MinGroupStorageIoGbps - 0.05f;
                        bool quotaOk = used.CommittedStorageTb + o.StartTotalStorageTb <= virtualSanCapTb + 0.05f &&
                                       used.CommittedStorageIoGbps + startAgg.StorageIoGbps <= grp.OnlineStorageThroughputGbps + 0.05f;
                        bool ok = grp.OnlineStorageCount > 0 && !used.IsSanFull && floorTbOk && floorIoOk && quotaOk;
                        string badge = ok ? "OK" : (used.IsSanFull ? "FULL" : "SHORT");
                        string actualTxt = grp.OnlineStorageCount <= 0
                            ? "No online Storage Server"
                            : used.IsSanFull
                                ? "100% SAN FULL — add SSDs or free space"
                                : (!quotaOk && used.RdStorageTb > 0.01f)
                                    ? $"{MsrHardwareSpecs.FormatStorageTb(grp.OnlineStorageTb)} ({MsrHardwareSpecs.FormatStorageTb(used.RdStorageTb)} R&D held)"
                                    : $"{MsrHardwareSpecs.FormatStorageTb(grp.OnlineStorageTb)} · {grp.OnlineStorageThroughputGbps:F1} GB/s";
                        AddCheck(ok, badge, "Floor: SAN & I/O",
                            $"{MsrHardwareSpecs.FormatStorageTb(Math.Max(o.MinGroupStorageTb, o.StartTotalStorageTb))} · {Math.Max(o.MinGroupStorageIoGbps, startAgg.StorageIoGbps):F1} GB/s",
                            actualTxt);
                    }
                    if (o.MaxGroupOvercommitRatio > 0)
                    {
                        bool ok = ovcCap <= o.MaxGroupOvercommitRatio;
                        AddCheck(ok, ok ? "OK" : "CAP", "Floor: Max vCPU Cap", $"<= {o.MaxGroupOvercommitRatio}:1", $"Group set to {ovcCap}:1");
                    }
                }
                else
                {
                    int maxVcpu = grp.OnlineCpuCores * ovcCap;
                    int freeVcpu = Math.Max(0, maxVcpu - used.CommittedCpuCores);
                    bool cpuOk = grp.OnlineComputeCount > 0 && (used.CommittedCpuCores + startAgg.CpuCores <= maxVcpu);
                    AddCheck(cpuOk, cpuOk ? "OK" : "SHORT", "vCPU Headroom",
                        $"{startAgg.CpuCores} vCPU",
                        grp.OnlineComputeCount > 0 ? $"{freeVcpu} free / {maxVcpu} vCPU ({ovcCap}:1)" : "No online Compute Server");

                    int freeRam = Math.Max(0, grp.OnlineRamGb - used.CommittedRamGb);
                    bool ramOk = used.CommittedRamGb + startAgg.RamGb <= grp.OnlineRamGb;
                    AddCheck(ramOk, ramOk ? "OK" : "SHORT", "ECC Memory (1:1)",
                        MsrHardwareSpecs.FormatCapacityGb(startAgg.RamGb),
                        $"{MsrHardwareSpecs.FormatCapacityGb(freeRam)} free / {MsrHardwareSpecs.FormatCapacityGb(grp.OnlineRamGb)}");

                    if (startAgg.GpuCores > 0 || startAgg.GpuVramGb > 0)
                    {
                        int maxVgpu = grp.OnlineGpuCores * ovcCap;
                        int freeVgpu = Math.Max(0, maxVgpu - used.CommittedGpuCores);
                        int freeVram = Math.Max(0, grp.OnlineGpuVramGb - used.CommittedGpuVramGb);
                        bool gpuOk = grp.OnlineComputeCount > 0 &&
                                     used.CommittedGpuCores + startAgg.GpuCores <= maxVgpu &&
                                     used.CommittedGpuVramGb + startAgg.GpuVramGb <= grp.OnlineGpuVramGb;
                        AddCheck(gpuOk, gpuOk ? "OK" : "SHORT", "vGPU & VRAM",
                            $"{startAgg.GpuCores} vGPU · {startAgg.GpuVramGb} GB",
                            $"{freeVgpu}/{maxVgpu} vGPU ({ovcCap}:1) · {freeVram} GB free");
                    }

                    float sanThin = MsrHypervisorEngine.GetGroupSanThinRatio(scopeId, grp.GroupName);
                    float virtualSanCapTb = grp.OnlineStorageTb * sanThin;
                    float freeTb = Math.Max(0f, virtualSanCapTb - used.CommittedStorageTb);
                    float freeIo = Math.Max(0f, grp.OnlineStorageThroughputGbps - used.CommittedStorageIoGbps);
                    bool sanOk = grp.OnlineStorageCount > 0 &&
                                 !used.IsSanFull &&
                                 used.CommittedStorageTb + o.StartTotalStorageTb <= virtualSanCapTb + 0.05f &&
                                 used.CommittedStorageIoGbps + startAgg.StorageIoGbps <= grp.OnlineStorageThroughputGbps + 0.05f;
                    string thinTag = sanThin > 1.01f ? $" ({MsrHypervisorEngine.FormatSanThinRatioShort(sanThin)})" : string.Empty;
                    string sanAvailTxt = grp.OnlineStorageCount <= 0
                        ? "No online Storage Server"
                        : used.IsSanFull
                            ? "100% SAN FULL — add SSDs or free space"
                            : $"{MsrHardwareSpecs.FormatStorageTb(freeTb)} · {freeIo:F1} GB/s free{thinTag}";
                    AddCheck(sanOk, sanOk ? "OK" : (used.IsSanFull ? "FULL" : "SHORT"), "SAN Capacity & I/O",
                        $"{MsrHardwareSpecs.FormatStorageTb(o.StartTotalStorageTb)} · {startAgg.StorageIoGbps:F1} GB/s",
                        sanAvailTxt);
                }
            }

            // 3. Shared Network Fabric Checks
            bool lanOk = snap.TotalLanMaxServers > 0 && !snap.LanCapacityShortfall;
            AddCheck(lanOk, lanOk ? "OK" : "SHORT", "LAN Switch Fabric",
                "Non-oversubscribed LAN",
                snap.TotalLanMaxServers > 0
                    ? $"{snap.ManagedServers} / {snap.TotalLanMaxServers} servers ({MsrHardwareSpecs.FormatBandwidthGbps(snap.TotalLanFabricGbps)})"
                    : "Install a LAN Switch Module");

            float freeWan = Math.Max(0f, snap.TotalWanBandwidthGbps - netWanUsed);
            bool wanTierOk = o.MinWanTier <= 1 || snap.BestWanTier >= o.MinWanTier;
            bool wanBwOk = snap.TotalWanBandwidthGbps > 0.01f && (netWanUsed + startAgg.WanGbps <= snap.TotalWanBandwidthGbps + 0.05f);
            bool wanOk = wanTierOk && wanBwOk;
            string wanNeedStr = o.MinWanTier >= 2
                ? $"{startAgg.WanGbps:F1} Gbps · T{o.MinWanTier}+ (<={MsrHardwareSpecs.GetWan(o.MinWanTier).LatencyMs}ms)"
                : $"{startAgg.WanGbps:F1} Gbps WAN";
            string wanHaveStr = snap.TotalWanBandwidthGbps > 0.01f
                ? $"{freeWan:F1} / {snap.TotalWanBandwidthGbps:F1} Gbps free (T{snap.BestWanTier} · {snap.BestWanLatencyMs}ms)"
                : "No WAN Uplink installed";
            AddCheck(wanOk, wanOk ? "OK" : "SHORT", "WAN Uplink & Latency", wanNeedStr, wanHaveStr);

            // 4. Firewall Security Gate (when required)
            if (o.RequiresBlackBoxL2 || o.RequiresPinFirewall)
            {
                bool secOk = o.RequiresBlackBoxL2
                    ? snap.SecurityLevel == MsrSecurityLevel.HardenedBlackBox
                    : (snap.HasFirewall && snap.HasPin && snap.PrimaryFirewallRackOnline);
                string secNeed = o.RequiresBlackBoxL2 ? "PIN ON + Wireless OFF" : "Firewall PIN ON";
                string secBadge = secOk ? "OK" : "POLICY";
                string secHave;
                if (!snap.HasFirewall || !snap.PrimaryFirewallRackOnline)
                {
                    secHave = "No powered Firewall Module";
                }
                else if (o.RequiresBlackBoxL2 && snap.IsBridgedAirGapBroken)
                {
                    secBadge = "BRIDGED";
                    secHave = "Air-gap broken (bridged wireless/unsecured firewall)";
                }
                else
                {
                    secHave = $"PIN {(snap.HasPin ? "ON" : "OFF")} · Wireless {(snap.WirelessEnabled ? "ON" : "OFF")}";
                }
                AddCheck(secOk, secBadge, "Firewall Security", secNeed, secHave);
            }

            // 5. Final Strict Per-Host Bin-Packing Verification (100% parity with CanAcceptOffer)
            if (grp != null && !overallCanAccept && !anyIndividualFail && !string.IsNullOrEmpty(overallRejectReason))
                AddCheck(false, "PACKING", "Single-Host Fit", "Each VM fits 1 server", overallRejectReason);

            MsrImGuiWidgets.StatusChecklistTable(
                $"##OfferCompatTbl_{o.OfferId}",
                _compatChecklistRows,
                requirementHeader: "Requirement",
                neededHeader: "Needed",
                actualHeader: "Target Cluster / Network",
                widestBadgeHint: "BLOCKED");

            // Helpful contextual shortcut when Security policy or Cluster config is the blocker
            if (!overallCanAccept && grp != null)
            {
                bool secIssue = (o.RequiresBlackBoxL2 && snap.SecurityLevel != MsrSecurityLevel.HardenedBlackBox) ||
                                (o.RequiresPinFirewall && !(snap.HasFirewall && snap.HasPin && snap.PrimaryFirewallRackOnline));
                if (secIssue)
                {
                    ImGui.Spacing();
                    if (MsrImGuiWidgets.Button("Open Site Security in MSR-VE##DealJumpSec", MsrImGuiStyle.TonePrimary))
                        ctx.OpenSiteSecurity(snap.ScopeId);
                }
                else
                {
                    ImGui.Spacing();
                    if (MsrImGuiWidgets.Button($"Inspect Cluster '{grp.GroupName}'##DealJumpGrp", MsrImGuiStyle.ToneDark))
                        ctx.OpenCluster(grp.GroupName, MsrVeNodeKind.ClusterRoot, snap.ScopeId);
                }
            }
        }

        private static void DrawVmBlueprintAndTerms(MsrContractOffer o, int breachFine, int breachRep)
        {
            MsrImGuiWidgets.BadgedSectionHeader(
                $"STARTING VM FLEET BLUEPRINT ({o.StartVms} VMs)",
                MsrContractGenerator.FormatOfferVmClassMix(o),
                o.IsDedicatedGroup ? "AUTONOMOUS" : (o.MaxVms > o.MinVms ? "SCALABLE" : "FIXED"),
                o.IsDedicatedGroup ? MsrImGuiStyle.GetTierVec(4) : MsrImGuiStyle.AccentCyan,
                "Each VM must fit inside a single physical Compute Server's RAM, GPU, and overcommit-scaled vCPU limits.",
                MsrImGuiStyle.TextPrimary);
            ImGui.Spacing();

            MsrVmTableView.DrawOfferVmBlueprintTable($"##OfferVmBpTbl_{o.OfferId}", o);

            ImGui.Spacing();

            // Contract Terms & Special Clauses
            if (o.IsDedicatedGroup)
            {
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.AccentCyan,
                    $"Lease Terms: Exclusive Private Cloud Group · Tenant dynamically scales {o.MinVms}–{o.MaxVms} VMs & {MsrHardwareSpecs.FormatStorageTb(o.MinTotalStorageTb)}–{MsrHardwareSpecs.FormatStorageTb(o.MaxTotalStorageTb)} SAN.");
                if (o.RequiresBlackBoxL2)
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.StatusWarn, "Air-Gap Clause: R&D compute is locked out of this Group while leased.");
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

        private static int CountActiveContractsInGroup(MsrNetworkSnapshot snap, string groupName)
        {
            List<MsrActiveContract> list = MsrHypervisorEngine.GetContractsForSnapshot(snap);
            int count = 0;
            for (int i = 0; i < list.Count; i++)
            {
                MsrActiveContract c = list[i];
                if (c.Phase == MsrContractPhase.Terminating && !c.IsInOffboardNotice) continue;
                bool inGrp = string.Equals(c.GroupName, groupName, StringComparison.OrdinalIgnoreCase);
                bool migIn = c.Phase == MsrContractPhase.Migrating && string.Equals(c.MigratingToGroup, groupName, StringComparison.OrdinalIgnoreCase);
                if (inGrp || migIn) count++;
            }
            return count;
        }

        private bool FindBestFittingGroup(
            MsrConsoleContext ctx,
            MsrContractOffer offer,
            out long bestScopeId,
            out string bestSiteName,
            out string groupName,
            out int bestVlanId,
            out bool bestAutoIso)
        {
            bestScopeId = 0L;
            bestSiteName = string.Empty;
            groupName = string.Empty;
            bestVlanId = 1;
            bestAutoIso = false;
            if (ctx == null || ctx.Snapshot == null || offer == null) return false;

            if (TryFindFittingGroupInSnapshot(ctx.Snapshot, offer, out groupName, out bestVlanId, out bestAutoIso))
            {
                bestScopeId = ctx.Snapshot.ScopeId;
                bestSiteName = ctx.Snapshot.NetworkName;
                return true;
            }

            for (int i = 0; i < ctx.LinkedSites.Count; i++)
            {
                MsrLinkedSiteSnapshot ls = ctx.LinkedSites[i];
                if (!ls.IsUp || ls.Snapshot == null) continue;
                if (TryFindFittingGroupInSnapshot(ls.Snapshot, offer, out groupName, out bestVlanId, out bestAutoIso))
                {
                    bestScopeId = ls.ScopeId;
                    bestSiteName = ls.SiteName;
                    return true;
                }
            }

            return false;
        }

        private bool TryFindFittingGroupInSnapshot(
            MsrNetworkSnapshot snap,
            MsrContractOffer offer,
            out string groupName,
            out int vlanId,
            out bool autoIso)
        {
            groupName = string.Empty;
            vlanId = 1;
            autoIso = false;
            if (snap == null || offer == null || snap.Groups.Count == 0) return false;
            for (int g = 0; g < snap.Groups.Count; g++)
            {
                if (snap.Groups[g].Role == MsrClusterRole.ResearchLab) continue;
                string gn = snap.Groups[g].GroupName;
                MsrDeploymentMatrixView.FindBestVlanForCluster(snap, offer, gn, out int vid, out bool aIso);
                if (CheckOfferFitCached(snap, offer, gn, vid, aIso, out _))
                {
                    groupName = gn;
                    vlanId = vid;
                    autoIso = aIso;
                    return true;
                }
            }
            return false;
        }

        private int CompareOfferRows(OfferListRow a, OfferListRow b)
        {
            switch (_sortMode)
            {
                case OfferSortMode.HighestPayout:
                {
                    int payA = Mathf.RoundToInt(a.Offer.PayoutPerCycle * MsrGlobalMarketEngine.GetOfferEffectiveRateMultiplier(a.Offer));
                    int payB = Mathf.RoundToInt(b.Offer.PayoutPerCycle * MsrGlobalMarketEngine.GetOfferEffectiveRateMultiplier(b.Offer));
                    int pay = payB.CompareTo(payA);
                    if (pay != 0) return pay;
                    break;
                }
                case OfferSortMode.BestMarketLockIn:
                {
                    float ma = MsrGlobalMarketEngine.GetPathMarketMultiplier(a.Offer.Path);
                    float mb = MsrGlobalMarketEngine.GetPathMarketMultiplier(b.Offer.Path);
                    int mktCmp = mb.CompareTo(ma);
                    if (mktCmp != 0) return mktCmp;
                    int ready = b.FitsAnyGroup.CompareTo(a.FitsAnyGroup);
                    if (ready != 0) return ready;
                    break;
                }
                case OfferSortMode.ShortestBridgeTerm:
                {
                    int ta = a.Offer.Mode == MsrWorkloadMode.SlaContinuous ? a.Offer.TermDays : 999;
                    int tb = b.Offer.Mode == MsrWorkloadMode.SlaContinuous ? b.Offer.TermDays : 999;
                    int termCmp = ta.CompareTo(tb);
                    if (termCmp != 0) return termCmp;
                    int ready = b.FitsAnyGroup.CompareTo(a.FitsAnyGroup);
                    if (ready != 0) return ready;
                    break;
                }
                case OfferSortMode.LongestBoomLockIn:
                {
                    float sa = a.Offer.Mode == MsrWorkloadMode.SlaContinuous
                        ? a.Offer.TermDays * Math.Max(0.5f, MsrGlobalMarketEngine.GetPathMarketMultiplier(a.Offer.Path))
                        : 0f;
                    float sb = b.Offer.Mode == MsrWorkloadMode.SlaContinuous
                        ? b.Offer.TermDays * Math.Max(0.5f, MsrGlobalMarketEngine.GetPathMarketMultiplier(b.Offer.Path))
                        : 0f;
                    int lockCmp = sb.CompareTo(sa);
                    if (lockCmp != 0) return lockCmp;
                    int ready = b.FitsAnyGroup.CompareTo(a.FitsAnyGroup);
                    if (ready != 0) return ready;
                    break;
                }
                case OfferSortMode.Tier:
                {
                    int tier = b.Offer.Tier.CompareTo(a.Offer.Tier);
                    if (tier != 0) return tier;
                    int ready = b.FitsAnyGroup.CompareTo(a.FitsAnyGroup);
                    if (ready != 0) return ready;
                    int pay = b.Offer.PayoutPerCycle.CompareTo(a.Offer.PayoutPerCycle);
                    if (pay != 0) return pay;
                    break;
                }
                case OfferSortMode.Scale:
                {
                    int sz = b.Offer.Size.CompareTo(a.Offer.Size);
                    if (sz != 0) return sz;
                    int vms = b.Offer.StartVms.CompareTo(a.Offer.StartVms);
                    if (vms != 0) return vms;
                    int pay = b.Offer.PayoutPerCycle.CompareTo(a.Offer.PayoutPerCycle);
                    if (pay != 0) return pay;
                    break;
                }
                default: // ReadyFirst
                {
                    int ready = b.FitsAnyGroup.CompareTo(a.FitsAnyGroup);
                    if (ready != 0) return ready;
                    int tier = b.Offer.Tier.CompareTo(a.Offer.Tier);
                    if (tier != 0) return tier;
                    int payA = Mathf.RoundToInt(a.Offer.PayoutPerCycle * MsrGlobalMarketEngine.GetOfferEffectiveRateMultiplier(a.Offer));
                    int payB = Mathf.RoundToInt(b.Offer.PayoutPerCycle * MsrGlobalMarketEngine.GetOfferEffectiveRateMultiplier(b.Offer));
                    int pay = payB.CompareTo(payA);
                    if (pay != 0) return pay;
                    break;
                }
            }
            return a.Offer.OfferId.CompareTo(b.Offer.OfferId);
        }

        private void EnsureOfferFitCacheFresh(MsrConsoleContext ctx)
        {
            int stateRev = MsrHypervisorEngine.StateRevision;
            int unlockedCnt = MsrResearchEngine.CountUnlockedNodes();
            int linkedSig = 17;
            for (int i = 0; i < ctx.LinkedSites.Count; i++)
            {
                MsrLinkedSiteSnapshot ls = ctx.LinkedSites[i];
                linkedSig = unchecked(linkedSig * 31 + ls.ScopeId.GetHashCode());
                linkedSig = unchecked(linkedSig * 31 + (int)ls.TunnelStatus);
                linkedSig = unchecked(linkedSig * 31 + (ls.Snapshot != null ? ls.Snapshot.Groups.Count : 0));
            }

            if (!ReferenceEquals(_cachedFitPrimarySnap, ctx.Snapshot) ||
                _cachedFitStateRev != stateRev ||
                _cachedFitUnlockedCnt != unlockedCnt ||
                _cachedFitLinkedSig != linkedSig)
            {
                _offerFitCache.Clear();
                _cachedFitPrimarySnap = ctx.Snapshot;
                _cachedFitStateRev = stateRev;
                _cachedFitUnlockedCnt = unlockedCnt;
                _cachedFitLinkedSig = linkedSig;
            }
        }

        private bool CheckOfferFitCached(
            MsrNetworkSnapshot snap,
            MsrContractOffer offer,
            string groupName,
            int vlanId,
            bool autoCreateIsoVlan,
            out string reason)
        {
            if (snap == null || offer == null)
            {
                reason = "Offer unavailable";
                return false;
            }

            var key = new OfferFitKey(offer.OfferId, snap.ScopeId, groupName, vlanId, autoCreateIsoVlan);
            if (_offerFitCache.TryGetValue(key, out CachedOfferFit cached))
            {
                reason = cached.Reason;
                return cached.Fits;
            }

            bool fits = MsrHypervisorEngine.CanAcceptOffer(snap, offer, groupName, vlanId, autoCreateIsoVlan, out reason);
            _offerFitCache[key] = new CachedOfferFit(fits, reason);
            return fits;
        }
    }
}
