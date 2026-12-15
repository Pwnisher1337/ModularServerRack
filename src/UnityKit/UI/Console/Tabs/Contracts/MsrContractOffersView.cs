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
            Tier = 2,
            Scale = 3
        }

        private readonly struct OfferFitKey : IEquatable<OfferFitKey>
        {
            public readonly int OfferId;
            public readonly string GroupName;

            public OfferFitKey(int offerId, string groupName)
            {
                OfferId = offerId;
                GroupName = groupName ?? string.Empty;
            }

            public bool Equals(OfferFitKey other)
            {
                return OfferId == other.OfferId &&
                       string.Equals(GroupName, other.GroupName, StringComparison.OrdinalIgnoreCase);
            }

            public override bool Equals(object obj) => obj is OfferFitKey other && Equals(other);

            public override int GetHashCode()
            {
                unchecked
                {
                    return (OfferId * 397) ^ StringComparer.OrdinalIgnoreCase.GetHashCode(GroupName);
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
            public string BestGroupName;
        }

        private int _offerPathFilter = -1;
        private int _offerTierFilter;
        private int _offerSizeFilter = -1;
        private bool _readyOnlyFilter;
        private OfferSortMode _sortMode = OfferSortMode.ReadyFirst;
        private int _selectedOfferId;

        private readonly Dictionary<int, string> _offerTargetGroupChoice = new Dictionary<int, string>();
        private readonly Dictionary<OfferFitKey, CachedOfferFit> _offerFitCache = new Dictionary<OfferFitKey, CachedOfferFit>();
        private readonly List<OfferListRow> _filteredRows = new List<OfferListRow>();
        private readonly List<MsrChecklistRow> _compatChecklistRows = new List<MsrChecklistRow>();
        private MsrNetworkSnapshot _cachedFitSnapshot;
        private int _cachedFitStateRev = -1;
        private int _cachedFitUnlockedCnt = -1;

        public void Reset()
        {
            _offerFitCache.Clear();
            _cachedFitSnapshot = null;
            _cachedFitStateRev = -1;
            _cachedFitUnlockedCnt = -1;
            _selectedOfferId = 0;
        }

        public void Draw(MsrConsoleContext ctx, ref MsrTimedBanner feedback, Action onOfferAccepted)
        {
            MsrNetworkSnapshot snap = ctx.Snapshot;
            if (snap == null) return;

            if (snap.Groups.Count == 0)
            {
                MsrImGuiWidgets.InfoBox(
                    "NeedGroupForOffers",
                    "Create a Server Group before accepting Contracts",
                    "Contracts deploy VMs onto a Server Group (pooled Compute + Storage). Browse offers below to inspect their requirements, then create your first Group in the Groups tab.",
                    MsrImGuiStyle.StatusWarn,
                    badgeText: "NO GROUPS",
                    drawFooter: () =>
                    {
                        if (MsrImGuiWidgets.Button("Go to Groups Tab##OffersToGroups", MsrImGuiStyle.ToneOrange))
                            ctx.SwitchTab(MsrConsoleTabId.Groups);
                    });
                ImGui.Spacing();
            }

            // Build filtered + sorted offer rows first so the toolbar can display accurate counts
            _filteredRows.Clear();
            int totalOffers = MsrHypervisorEngine.AvailableOffers.Count;
            int totalReadyOffers = 0;

            for (int i = 0; i < totalOffers; i++)
            {
                MsrContractOffer o = MsrHypervisorEngine.AvailableOffers[i];
                bool fitsAny = FindBestFittingGroup(snap, o, out string bestGrp);
                if (fitsAny) totalReadyOffers++;

                if (_offerPathFilter >= 0 && (int)o.Path != _offerPathFilter) continue;
                if (_offerTierFilter > 0 && o.Tier != _offerTierFilter) continue;
                if (_offerSizeFilter >= 0 && (int)o.Size != _offerSizeFilter) continue;
                if (_readyOnlyFilter && !fitsAny) continue;

                _filteredRows.Add(new OfferListRow
                {
                    Offer = o,
                    FitsAnyGroup = fitsAny,
                    BestGroupName = bestGrp
                });
            }

            _filteredRows.Sort(CompareOfferRows);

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
                    if (DrawOfferListCard(row, isSel))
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

            // Sort Combo
            ImGui.SameLine();
            string[] sortLabels = { "Ready First", "Highest Payout", "Tier", "Scale / Size" };
            string sortPrev = $"Sort: {sortLabels[(int)_sortMode]}";
            if (MsrImGuiWidgets.BeginAutoCombo("##OfferSortCombo", sortPrev, minWidth: 138f))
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
                MsrImGuiWidgets.ShowTooltip("Show only offers that currently fit on at least one of your Server Groups.");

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

        private static bool DrawOfferListCard(OfferListRow row, bool selected)
        {
            MsrContractOffer o = row.Offer;
            Vector4 dotCol = row.FitsAnyGroup
                ? MsrImGuiStyle.StatusOk
                : (o.IsDedicatedGroup ? MsrImGuiStyle.GetTierVec(4) : MsrImGuiStyle.GetTierVec(o.Tier));

            string rightTag = row.FitsAnyGroup ? "READY"
                            : o.IsDedicatedGroup ? "DEDICATED"
                            : "LOCKED";
            Vector4 rightCol = row.FitsAnyGroup ? MsrImGuiStyle.StatusOk
                             : o.IsDedicatedGroup ? MsrImGuiStyle.GetTierVec(4)
                             : MsrImGuiStyle.TextMuted;

            int dispPay = Math.Max(1, Mathf.RoundToInt(o.PayoutPerCycle * MsrConfig.ContractPayoutMultiplier));
            string payPart = o.Mode == MsrWorkloadMode.SlaContinuous ? $"+{dispPay:N0}/hr" : $"{dispPay:N0} Cr";
            string sizeShort = MsrContractGenerator.GetContractSizeShort(o.Size);
            (string diurTxt, _, _) = MsrConsoleFormatters.GetDiurnalBadge(o.DiurnalProfile);
            string pathShort = MsrContractGenerator.GetPathShortName(o.Path);
            string vmPart = o.MaxVms > o.MinVms ? $"{o.StartVms}–{o.MaxVms} VM" : $"{o.StartVms} VM";
            string sub = $"T{o.Tier} {sizeShort} · {diurTxt}  ·  {pathShort}  ·  {payPart}  ·  {vmPart}";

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
                    $"{o.Title} — {o.ClientName}\n{(row.FitsAnyGroup ? $"Ready on Group: {row.BestGroupName}" : "Click to view compatibility checklist")}"),
                borderColor: readyBorder);
        }

        private void DrawOfferDealSheet(
            MsrConsoleContext ctx,
            OfferListRow row,
            ref MsrTimedBanner feedback,
            Action onOfferAccepted)
        {
            MsrNetworkSnapshot snap = ctx.Snapshot;
            MsrContractOffer o = row.Offer;

            // Resolve sticky target group selection for this offer
            if (!_offerTargetGroupChoice.TryGetValue(o.OfferId, out string selGrp) || ctx.FindGroup(selGrp) == null)
            {
                selGrp = row.FitsAnyGroup ? row.BestGroupName : (snap.Groups.Count > 0 ? snap.Groups[0].GroupName : string.Empty);
                _offerTargetGroupChoice[o.OfferId] = selGrp;
            }

            string rejectReason = string.Empty;
            bool canAccept = !string.IsNullOrEmpty(selGrp) && CheckOfferFitCached(snap, o, selGrp, out rejectReason);
            if (string.IsNullOrEmpty(selGrp))
                rejectReason = "Create a Server Group first";

            string modeTag = o.Mode == MsrWorkloadMode.SlaContinuous ? "SLA" : "BATCH";
            string sizeFull = MsrContractGenerator.GetContractSizeFull(o.Size);
            string pathShort = MsrContractGenerator.GetPathShortName(o.Path);
            int dispOfferPay = Math.Max(1, Mathf.RoundToInt(o.PayoutPerCycle * MsrConfig.ContractPayoutMultiplier));
            MsrHypervisorEngine.ComputeOfferBreachPenalty(o, out int oFine, out int oRepLoss);
            MsrVmAggregateSpec startAgg = MsrContractGenerator.ComputeOfferAggregate(o, o.StartVms);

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
            MsrImGuiWidgets.Badge(pathShort, MsrImGuiStyle.TextSecondary);
            ImGui.SameLine();
            MsrConsoleFormatters.DrawDiurnalBadge(o.DiurnalProfile);
            ImGui.SameLine();
            MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextSecondary, $"—  {o.ClientName}");

            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();

            // =================================================================
            // 2. 4-CARD FINANCIAL & SCALE KPI STRIP
            // =================================================================
            string payVal = o.Mode == MsrWorkloadMode.SlaContinuous ? $"+{dispOfferPay:N0} Cr/hr" : $"{dispOfferPay:N0} Cr";
            string paySub = o.Mode == MsrWorkloadMode.SlaContinuous
                ? $"+{o.ReputationReward} Rep · Fine -{oFine:N0} Cr"
                : $"+{o.ReputationReward} Rep · Deadline {MsrConsoleFormatters.FormatTimeShort(o.BatchDeadlineSeconds)}";

            string vmVal = o.MaxVms > o.MinVms ? $"{o.StartVms} VMs ({o.MinVms}–{o.MaxVms})" : $"{o.StartVms} VMs";
            string vmSub = o.IsDedicatedGroup
                ? "Autonomous tenant scaling"
                : (o.MaxVms > o.MinVms ? "Dynamic client scaling" : "Fixed fleet size");

            float minTb = o.MinTotalStorageTb;
            float maxTb = o.MaxTotalStorageTb;
            string sanVal = maxTb > minTb + 0.5f
                ? $"{MsrHardwareSpecs.FormatStorageTb(o.StartTotalStorageTb)} ({MsrHardwareSpecs.FormatStorageTb(minTb)}–{MsrHardwareSpecs.FormatStorageTb(maxTb)})"
                : MsrHardwareSpecs.FormatStorageTb(o.StartTotalStorageTb);
            string sanSub = $"Start I/O {startAgg.StorageIoGbps:F1} GB/s";

            float wanGBps = snap.TotalWanBandwidthGbps / 8f;
            string dlSub = wanGBps > 0.001f
                ? $"ETA ~{MsrConsoleFormatters.FormatTimeShort(o.InitialDownloadGb / wanGBps)} ({snap.TotalWanBandwidthGbps:F0}G WAN)"
                : "No WAN Uplink installed!";

            MsrImGuiWidgets.KpiStrip(
                new MsrKpiItem("PAYOUT & RISK", payVal, paySub, MsrImGuiStyle.AccentOrange),
                new MsrKpiItem("VM FLEET SCALE", vmVal, vmSub, MsrImGuiStyle.UnitCompute),
                new MsrKpiItem("SAN STORAGE", sanVal, sanSub, MsrImGuiStyle.UnitStorage),
                new MsrKpiItem("INITIAL DOWNLOAD", $"{o.InitialDownloadGb:F1} GB", dlSub, wanGBps > 0.001f ? MsrImGuiStyle.AccentCyan : MsrImGuiStyle.StatusErr));

            ImGui.Spacing();

            // =================================================================
            // 3. TARGET GROUP DEPLOYMENT BAR (FRAMED CARD)
            // =================================================================
            Vector4 deployAccent = canAccept ? MsrImGuiStyle.StatusOk : MsrImGuiStyle.StatusWarn;
            MsrTimedBanner localFeedback = feedback;
            bool acceptedNow = false;

            MsrImGuiWidgets.FramedCard(
                $"OfferDeployBar_{o.OfferId}",
                MsrImGuiStyle.CardBg,
                deployAccent,
                deployAccent,
                4.5f,
                padR =>
                {
                    if (snap.Groups.Count == 0)
                    {
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.StatusWarn, "No Server Groups available on this network.");
                        ImGui.SameLine();
                        if (MsrImGuiWidgets.Button("Create Group##DealNoGrpBtn", MsrImGuiStyle.ToneOrange))
                            ctx.SwitchTab(MsrConsoleTabId.Groups);
                        return;
                    }

                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, "Target Group:");
                    ImGui.SameLine();

                    string grpPrev = string.IsNullOrEmpty(selGrp) ? "Select Group..." : selGrp;
                    if (MsrGroupPicker.DrawAnnotatedGroupCombo(
                            snap,
                            $"##DealGrpCombo_{o.OfferId}",
                            grpPrev,
                            selGrp,
                            evaluateGroup: g =>
                            {
                                bool fits = CheckOfferFitCached(snap, o, g.GroupName, out string r);
                                return (fits, fits ? $"{g.GroupName}  (READY)" : $"{g.GroupName}  [{r}]");
                            },
                            out string chosenGrp,
                            disableNonReady: false,
                            minWidth: 180f,
                            maxWidth: 340f))
                    {
                        selGrp = chosenGrp;
                        _offerTargetGroupChoice[o.OfferId] = chosenGrp;
                        canAccept = CheckOfferFitCached(snap, o, chosenGrp, out rejectReason);
                    }

                    ImGui.SameLine();

                    if (canAccept)
                    {
                        if (ctx.ControlButton($"Accept & Download ({o.InitialDownloadGb:F1} GB)##acc_{o.OfferId}", MsrImGuiStyle.ToneOk))
                        {
                            ctx.Motherboard.SendAcceptContract(ctx.GetAnchorRackForGroupOps(), o.OfferId, selGrp);
                            localFeedback.Show($"Accepted '{o.Title}' onto '{selGrp}' — downloading over WAN!", 5.0f, MsrImGuiStyle.StatusOk);
                            acceptedNow = true;
                            ctx.RequestRefresh();
                        }
                    }
                    else
                    {
                        MsrImGuiWidgets.TextEllipsis(
                            MsrImGuiStyle.StatusWarn,
                            $"Blocked: {rejectReason}",
                            Mathf.Max(120f, ImGui.GetContentRegionAvail().x - padR));
                    }
                });

            feedback = localFeedback;
            if (acceptedNow)
            {
                onOfferAccepted?.Invoke();
                return;
            }

            ImGui.Spacing();

            // =================================================================
            // 4. LIVE COMPATIBILITY CHECKLIST (MIRRORS CanGroupFit 1:1)
            // =================================================================
            DrawCompatibilityChecklist(ctx, o, selGrp, startAgg, canAccept, rejectReason);

            ImGui.Spacing();

            // =================================================================
            // 5. STARTING VM FLEET BLUEPRINT & CONTRACT TERMS
            // =================================================================
            DrawVmBlueprintAndTerms(o, oFine, oRepLoss);
        }

        private void DrawCompatibilityChecklist(
            MsrConsoleContext ctx,
            MsrContractOffer o,
            string targetGroupName,
            MsrVmAggregateSpec startAgg,
            bool overallCanAccept,
            string overallRejectReason)
        {
            MsrNetworkSnapshot snap = ctx.Snapshot;
            MsrGroupSnapshot grp = ctx.FindGroup(targetGroupName);
            long scopeId = MsrHypervisorEngine.GetNetworkScopeId(snap);
            int ovcCap = grp != null ? MsrHypervisorEngine.GetGroupOvercommitRatio(scopeId, grp.GroupName) : MsrHypervisorEngine.DefaultOvercommitRatio;
            MsrGroupAllocation used = grp != null ? MsrHypervisorEngine.ComputeGroupAllocation(snap, grp.GroupName) : default;
            float netWanUsed = MsrHypervisorEngine.ComputeNetworkCommittedWanGbps(snap);

            string hdrRight = grp != null ? $"vs Group '{grp.GroupName}' ({ovcCap}:1)" : "Network Checks Only";
            MsrImGuiWidgets.BadgedSectionHeader(
                "LIVE COMPATIBILITY CHECKLIST",
                hdrRight,
                overallCanAccept ? "ALL PASS" : "BLOCKED",
                overallCanAccept ? MsrImGuiStyle.StatusOk : MsrImGuiStyle.StatusWarn,
                "Live hardware, security, exclusivity, and per-host placement checks against the selected Target Group.",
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
                // 1. Group Exclusivity check
                MsrActiveContract existingDed = MsrHypervisorEngine.FindDedicatedContractForGroup(snap, grp.GroupName);
                int activeInGroup = CountActiveContractsInGroup(snap, grp.GroupName);
                if (existingDed != null)
                {
                    AddCheck(false, "BLOCKED", "Group Access", "Available Group", $"Locked by '{existingDed.Title}'");
                }
                else if (o.IsDedicatedGroup)
                {
                    bool exclusiveOk = activeInGroup == 0;
                    AddCheck(exclusiveOk, exclusiveOk ? "OK" : "BUSY", "Exclusive Lease", "Empty Group (0 active)",
                        exclusiveOk ? "Empty & ready for exclusive lease" : $"{activeInGroup} active contract(s) in group");
                }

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
                    if (o.MinGroupGpuTflops > 0.01f || o.MinGroupGpuVramGb > 0)
                    {
                        bool ok = grp.OnlineGpuTflops >= o.MinGroupGpuTflops - 0.05f && grp.OnlineGpuVramGb >= o.MinGroupGpuVramGb;
                        AddCheck(ok, ok ? "OK" : "SHORT", "Floor: GPU / VRAM",
                            $"{o.MinGroupGpuTflops:F0} TF · {o.MinGroupGpuVramGb} GB",
                            $"{grp.OnlineGpuTflops:F0} TF · {grp.OnlineGpuVramGb} GB online");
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

                    if (startAgg.GpuTflops > 0.01f || startAgg.GpuVramGb > 0)
                    {
                        float freeTf = Math.Max(0f, grp.OnlineGpuTflops - used.CommittedGpuTflops);
                        int freeVram = Math.Max(0, grp.OnlineGpuVramGb - used.CommittedGpuVramGb);
                        bool gpuOk = used.CommittedGpuTflops + startAgg.GpuTflops <= grp.OnlineGpuTflops + 0.05f &&
                                     used.CommittedGpuVramGb + startAgg.GpuVramGb <= grp.OnlineGpuVramGb;
                        AddCheck(gpuOk, gpuOk ? "OK" : "SHORT", "GPU & VRAM",
                            $"{startAgg.GpuTflops:F0} TF · {startAgg.GpuVramGb} GB",
                            $"{freeTf:F0} TF · {freeVram} GB free");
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
                actualHeader: "Target Group / Network",
                widestBadgeHint: "BLOCKED");

            // Helpful contextual shortcut when Security policy or Group config is the blocker
            if (!overallCanAccept && grp != null)
            {
                bool secIssue = (o.RequiresBlackBoxL2 && snap.SecurityLevel != MsrSecurityLevel.HardenedBlackBox) ||
                                (o.RequiresPinFirewall && !(snap.HasFirewall && snap.HasPin && snap.PrimaryFirewallRackOnline));
                if (secIssue)
                {
                    ImGui.Spacing();
                    if (MsrImGuiWidgets.Button("Open Security Tab to Configure Firewall##DealJumpSec", MsrImGuiStyle.TonePrimary))
                        ctx.OpenSecurity();
                }
                else
                {
                    ImGui.Spacing();
                    if (MsrImGuiWidgets.Button($"Inspect Group '{grp.GroupName}'##DealJumpGrp", MsrImGuiStyle.ToneDark))
                        ctx.OpenGroup(grp.GroupName);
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
                string swGpu = sw.GpuTflops > 0.01f ? $", {sw.GpuTflops:F0} TF ({sw.GpuVramGb}G VRAM)" : string.Empty;
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary,
                    $"Scaling Step (+1 [{MsrContractGenerator.GetVmClassTag(sw.Class)}]): {sw.CpuCores} vCPU, {MsrHardwareSpecs.FormatCapacityGb(sw.RamGb)} RAM{swGpu}, +{MsrHardwareSpecs.FormatStorageTb(sw.StorageTb)} SAN.");
            }

            if (o.StrictZeroThrottle)
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.StatusWarn, "Zero-Throttle SLA: Thermal throttling or CPU contention triggers immediate SLA decay.");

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

        private bool FindBestFittingGroup(MsrNetworkSnapshot snap, MsrContractOffer offer, out string groupName)
        {
            groupName = string.Empty;
            if (snap == null || offer == null || snap.Groups.Count == 0) return false;
            for (int g = 0; g < snap.Groups.Count; g++)
            {
                string gn = snap.Groups[g].GroupName;
                if (CheckOfferFitCached(snap, offer, gn, out _))
                {
                    groupName = gn;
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
                    int pay = b.Offer.PayoutPerCycle.CompareTo(a.Offer.PayoutPerCycle);
                    if (pay != 0) return pay;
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
                    int pay = b.Offer.PayoutPerCycle.CompareTo(a.Offer.PayoutPerCycle);
                    if (pay != 0) return pay;
                    break;
                }
            }
            return a.Offer.OfferId.CompareTo(b.Offer.OfferId);
        }

        private bool CheckOfferFitCached(MsrNetworkSnapshot snap, MsrContractOffer offer, string groupName, out string reason)
        {
            int stateRev = MsrHypervisorEngine.StateRevision;
            int unlockedCnt = MsrResearchEngine.CountUnlockedNodes();
            if (!ReferenceEquals(_cachedFitSnapshot, snap) ||
                _cachedFitStateRev != stateRev ||
                _cachedFitUnlockedCnt != unlockedCnt)
            {
                _offerFitCache.Clear();
                _cachedFitSnapshot = snap;
                _cachedFitStateRev = stateRev;
                _cachedFitUnlockedCnt = unlockedCnt;
            }

            var key = new OfferFitKey(offer != null ? offer.OfferId : 0, groupName);
            if (_offerFitCache.TryGetValue(key, out CachedOfferFit cached))
            {
                reason = cached.Reason;
                return cached.Fits;
            }

            bool fits = MsrHypervisorEngine.CanAcceptOffer(snap, offer, groupName, out reason);
            _offerFitCache[key] = new CachedOfferFit(fits, reason);
            return fits;
        }
    }
}
