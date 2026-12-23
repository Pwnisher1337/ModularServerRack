using System;
using System.Collections.Generic;
using ImGuiNET;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Contracts Sub-Tab 1: Master–Detail Active Contracts management view.
    /// Left pane lists active contracts sorted by urgency with live status dots &amp; micro SLA/progress bars;
    /// right pane displays the selected Contract Inspector, live Dedicated Floor telemetry, pending
    /// Change Orders, Live Migration, offboarding controls, and the always-visible Hosted VMs table.
    /// </summary>
    internal sealed class MsrActiveContractsView
    {
        private struct MigTargetOption
        {
            public MsrNetworkSnapshot Snap;
            public MsrGroupSnapshot Group;
            public string SiteName;
        }

        private int _selectedContractId;
        private bool _selectNewestOnNextDraw;
        private bool _alertsOnlyFilter;
        private string _searchFilter = string.Empty;
        private MsrInlineConfirmState _confirmCancel;
        private readonly List<MsrActiveContract> _sortedBuffer = new List<MsrActiveContract>();
        private readonly List<MigTargetOption> _migTargets = new List<MigTargetOption>(16);
        private readonly List<MsrZpoolOptionInfo> _zpoolScratch = new List<MsrZpoolOptionInfo>(8);

        private int _migPopContractId;
        private long _migDestScopeId;
        private string _migDestCluster = string.Empty;
        private int _migDestVlanId = 1;
        private string _migDestPool = string.Empty;

        public void Reset()
        {
            _selectedContractId = 0;
            _selectNewestOnNextDraw = false;
            _alertsOnlyFilter = false;
            _searchFilter = string.Empty;
            _confirmCancel.Clear();
            _migTargets.Clear();
            _zpoolScratch.Clear();
            _migPopContractId = 0;
            _migDestScopeId = 0L;
            _migDestCluster = string.Empty;
            _migDestVlanId = 1;
            _migDestPool = string.Empty;
        }

        public void ClearConfirmations()
        {
            _confirmCancel.Clear();
        }

        public bool TryHandleEscape()
        {
            if (!_confirmCancel.IsActive) return false;
            _confirmCancel.Clear();
            return true;
        }

        public void RequestSelectNewest()
        {
            _selectNewestOnNextDraw = true;
            _alertsOnlyFilter = false;
            _searchFilter = string.Empty;
        }

        public void Draw(MsrConsoleContext ctx, List<MsrActiveContract> contracts, ref MsrTimedBanner feedback)
        {
            _confirmCancel.TickExpiry();

            if (contracts.Count == 0)
            {
                MsrImGuiWidgets.InfoBox(
                    "NoActiveContractsBox",
                    "No Active Contracts on this Site or paired UP Sites",
                    "Assign your 2U Compute & 2U Storage Servers into an MSR-VE Cluster, install a LAN Switch + WAN Uplink Module, and accept an offer from Available Offers to download and spawn your first VMs.",
                    MsrImGuiStyle.AccentOrange,
                    badgeText: "READY",
                    drawFooter: () =>
                    {
                        if (MsrImGuiWidgets.Button("Browse Available Offers##EmptyToOffers", MsrImGuiStyle.ToneOrange))
                            ctx.ContractsSubTab = MsrContractsSubTab.Offers;
                        ImGui.SameLine();
                        if (MsrImGuiWidgets.Button("Manage MSR-VE Clusters##EmptyToGroups", MsrImGuiStyle.TonePrimary))
                            ctx.SwitchTab(MsrConsoleTabId.MsrVe);
                    });
                return;
            }

            // Build priority-sorted list so SLA breaches, floor breaches, pending orders, and degraded contracts float to top.
            _sortedBuffer.Clear();
            int alertCount = 0;
            int newestId = 0;
            for (int i = 0; i < contracts.Count; i++)
            {
                MsrActiveContract c = contracts[i];
                if (c.ContractId > newestId) newestId = c.ContractId;
                if (IsAlertContract(c)) alertCount++;
                _sortedBuffer.Add(c);
            }

            if (alertCount == 0)
                _alertsOnlyFilter = false;

            if (ctx.SelectedContractId > 0)
            {
                _selectedContractId = ctx.SelectedContractId;
                ctx.SelectedContractId = 0;
                _alertsOnlyFilter = false;
                _searchFilter = string.Empty;
            }
            else if (_selectNewestOnNextDraw && newestId > 0)
            {
                _selectedContractId = newestId;
                _selectNewestOnNextDraw = false;
            }

            _sortedBuffer.Sort(CompareContractsByPriority);

            // Resolve visible list & sticky selection
            MsrActiveContract selected = null;
            MsrActiveContract firstVisible = null;
            int visibleCount = 0;
            for (int i = 0; i < _sortedBuffer.Count; i++)
            {
                MsrActiveContract c = _sortedBuffer[i];
                if (!MatchesListFilter(c)) continue;
                visibleCount++;
                if (firstVisible == null) firstVisible = c;
                if (c.ContractId == _selectedContractId)
                    selected = c;
            }

            if (selected == null)
            {
                selected = firstVisible ?? _sortedBuffer[0];
                _selectedContractId = selected.ContractId;
            }

            float totalAvailW = ImGui.GetContentRegionAvail().x;
            float minLeftW = Mathf.Ceil(ImGui.CalcTextSize("T4 DED · Pool-Alpha · 24 VMs · 100%").x + 56f);
            float maxLeftW = Mathf.Max(minLeftW + 40f, Mathf.Floor(totalAvailW * 0.36f));
            float leftW = Mathf.Clamp(Mathf.Floor(totalAvailW * 0.33f), minLeftW, maxLeftW);
            float hardCapLeftW = Mathf.Max(300f, Mathf.Floor(totalAvailW * 0.40f));
            if (leftW > hardCapLeftW) leftW = hardCapLeftW;

            // --- PANE 1: Active Contracts List ---
            if (ImGui.BeginChild("##ActiveContractsListPane", new Vector2(leftW, 0f), true))
            {
                string rightHint = alertCount > 0 ? $"{alertCount} Alert{(alertCount == 1 ? "" : "s")}" : "All Healthy";
                MsrImGuiWidgets.SectionHeader(
                    $"ACTIVE ({contracts.Count})",
                    rightHint,
                    alertCount > 0 ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.AccentOrange);
                ImGui.Spacing();

                if (alertCount > 0 || contracts.Count >= 5)
                {
                    if (alertCount > 0)
                    {
                        float halfW = Mathf.Max(60f, Mathf.Floor((ImGui.GetContentRegionAvail().x - ImGui.GetStyle().ItemSpacing.x) * 0.5f));
                        if (MsrNav.FilterChip($"All ({contracts.Count})##ac_all", !_alertsOnlyFilter, minWidth: halfW))
                            _alertsOnlyFilter = false;
                        ImGui.SameLine();
                        if (MsrNav.FilterChip($"Alerts ({alertCount})##ac_alrt", _alertsOnlyFilter, minWidth: halfW))
                            _alertsOnlyFilter = true;
                        ImGui.Spacing();
                    }

                    if (contracts.Count >= 5)
                    {
                        MsrImGuiWidgets.SearchInput("ActiveContractSearch", ref _searchFilter, "Filter title, client, cluster...", width: ImGui.GetContentRegionAvail().x);
                        ImGui.Spacing();
                    }
                }

                if (visibleCount == 0)
                {
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "No contracts match the current filter.");
                }
                else
                {
                    for (int i = 0; i < _sortedBuffer.Count; i++)
                    {
                        MsrActiveContract c = _sortedBuffer[i];
                        if (!MatchesListFilter(c)) continue;
                        bool isSel = c.ContractId == selected.ContractId;
                        if (DrawActiveContractListCard(c, isSel))
                        {
                            _selectedContractId = c.ContractId;
                            selected = c;
                            _confirmCancel.Clear();
                        }
                    }
                }
            }
            ImGui.EndChild();

            ImGui.SameLine();

            // --- PANE 2: Selected Contract Inspector ---
            if (ImGui.BeginChild("##ActiveContractInspectorPane", Vector2.zero, true))
            {
                DrawContractInspector(ctx, selected, ref feedback);
            }
            ImGui.EndChild();
        }

        private bool MatchesListFilter(MsrActiveContract c)
        {
            if (_alertsOnlyFilter && !IsAlertContract(c)) return false;
            if (string.IsNullOrWhiteSpace(_searchFilter)) return true;
            if (!string.IsNullOrEmpty(c.Title) && c.Title.IndexOf(_searchFilter, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (!string.IsNullOrEmpty(c.ClientName) && c.ClientName.IndexOf(_searchFilter, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (!string.IsNullOrEmpty(c.GroupName) && c.GroupName.IndexOf(_searchFilter, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (!string.IsNullOrEmpty(c.VmPrefix) && c.VmPrefix.IndexOf(_searchFilter, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        private static bool IsAlertContract(MsrActiveContract c)
        {
            if (c == null) return false;
            if (c.PendingOrder != null) return true;
            if (c.RenewalState == MsrRenewalState.OfferPending && c.Phase != MsrContractPhase.Terminating) return true;
            if (c.IsDedicatedFloorBreached) return true;
            if (c.Mode == MsrWorkloadMode.SlaContinuous && c.SlaHealth < MsrHypervisorEngine.SlaPayoutMinHealth) return true;
            if (c.IsInOffboardNotice) return true;
            for (int i = 0; i < c.Vms.Count; i++)
            {
                MsrVmStatus st = c.Vms[i].Status;
                if (st == MsrVmStatus.Offline || st == MsrVmStatus.Degraded)
                    return true;
            }
            return false;
        }

        private static int GetUrgencyRank(MsrActiveContract c)
        {
            if (c.Mode == MsrWorkloadMode.SlaContinuous && c.SlaHealth < 50f) return 0;
            if (c.IsDedicatedFloorBreached) return 1;
            if (c.Mode == MsrWorkloadMode.SlaContinuous && c.SlaHealth < MsrHypervisorEngine.SlaPayoutMinHealth) return 2;
            if (c.PendingOrder != null) return 3;
            if (c.RenewalState == MsrRenewalState.OfferPending && c.Phase != MsrContractPhase.Terminating) return 4;
            for (int i = 0; i < c.Vms.Count; i++)
            {
                if (c.Vms[i].Status == MsrVmStatus.Offline || c.Vms[i].Status == MsrVmStatus.Degraded)
                    return 5;
            }
            if (c.IsInOffboardNotice) return 6;
            if (c.Phase == MsrContractPhase.Migrating || c.Phase == MsrContractPhase.Terminating) return 7;
            if (c.Phase == MsrContractPhase.Downloading || c.Phase == MsrContractPhase.Uploading) return 8;
            return 9;
        }

        private static int CompareContractsByPriority(MsrActiveContract a, MsrActiveContract b)
        {
            int ra = GetUrgencyRank(a);
            int rb = GetUrgencyRank(b);
            if (ra != rb) return ra.CompareTo(rb);
            int payCmp = b.CurrentPayoutPerCycle.CompareTo(a.CurrentPayoutPerCycle);
            if (payCmp != 0) return payCmp;
            return a.ContractId.CompareTo(b.ContractId);
        }

        private static bool DrawActiveContractListCard(MsrActiveContract c, bool selected)
        {
            (string phTxt, Vector4 phCol) = MsrConsoleFormatters.GetContractPhaseBadge(c);
            float contractEffMult = MsrGlobalMarketEngine.GetContractEffectiveRateMultiplier(c);
            int dispPay = Math.Max(1, Mathf.RoundToInt(c.CurrentPayoutPerCycle * MsrDifficultyProfile.EffectivePayoutMult * contractEffMult));

            string rightTag;
            Vector4 rightCol;
            if (c.PendingOrder != null)
            {
                rightTag = c.PendingOrder.IsScaleUp ? "!SCALE UP" : "!SCALE DN";
                rightCol = c.PendingOrder.IsScaleUp ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.AccentCyan;
            }
            else if (c.RenewalState == MsrRenewalState.OfferPending && c.Phase != MsrContractPhase.Terminating)
            {
                rightTag = $"RENEW {MsrCalendarAndMarketMath.FormatDaysShort(c.TermRemainingSeconds)}";
                rightCol = MsrImGuiStyle.AccentOrange;
            }
            else if (c.Phase == MsrContractPhase.Downloading)
            {
                rightTag = $"DL {c.TransferFraction * 100f:F0}%";
                rightCol = MsrImGuiStyle.AccentCyan;
            }
            else if (c.Phase == MsrContractPhase.Migrating)
            {
                rightTag = $"MIG {c.MigrationFraction * 100f:F0}%";
                rightCol = MsrImGuiStyle.AccentOrange;
            }
            else if (c.Phase == MsrContractPhase.Uploading)
            {
                rightTag = $"UP {c.TransferFraction * 100f:F0}%";
                rightCol = MsrImGuiStyle.StatusOk;
            }
            else if (c.IsInOffboardNotice)
            {
                rightTag = $"NOTICE {MsrConsoleFormatters.FormatTimeShort(c.OffboardNoticeRemainingSec)}";
                rightCol = MsrImGuiStyle.StatusWarn;
            }
            else if (c.Phase == MsrContractPhase.Terminating)
            {
                rightTag = $"EXIT {c.TransferFraction * 100f:F0}%";
                rightCol = MsrImGuiStyle.AccentOrange;
            }
            else if (c.IsClearanceTrial)
            {
                rightTag = "CLEARANCE";
                rightCol = MsrImGuiStyle.AccentCyan;
            }
            else if (c.Mode == MsrWorkloadMode.SlaContinuous)
            {
                if (c.IsSlaPayoutSuspended)
                {
                    rightTag = "0 Cr/hr";
                    rightCol = MsrImGuiStyle.StatusErr;
                }
                else
                {
                    int livePay = MsrMeteredBilling.GetDisplayLiveSlaRateInt(
                        c, MsrDifficultyProfile.EffectivePayoutMult, contractEffMult);
                    rightTag = $"+{livePay:N0} Cr/hr";
                    rightCol = c.SlaFaultSeverity == MsrSlaFaultSeverity.MildTrouble
                        ? MsrImGuiStyle.StatusWarn
                        : MsrImGuiStyle.AccentOrange;
                }
            }
            else
            {
                rightTag = $"{dispPay:N0} Cr";
                rightCol = MsrImGuiStyle.UnitCompute;
            }

            string sizeShort = MsrContractGenerator.GetContractSizeShort(c.Size);
            (string diurTxt, _, _) = MsrConsoleFormatters.GetDiurnalBadge(c.DiurnalProfile);
            string stateSnippet;
            if (c.Mode == MsrWorkloadMode.SlaContinuous)
            {
                string termSnippet = c.TermDays > 0
                    ? $" · {MsrCalendarAndMarketMath.FormatDaysShort(c.TermRemainingSeconds)} ({c.LockedMarketRateMultiplier:F2}x)"
                    : string.Empty;
                string renewSnippet = c.RenewalState == MsrRenewalState.WillRenew ? " · RENEW"
                                    : c.RenewalState == MsrRenewalState.WillExpire ? " · EXPIRE"
                                    : string.Empty;
                stateSnippet = $"SLA {c.SlaHealth:F0}%{termSnippet}{renewSnippet}";
            }
            else
            {
                stateSnippet = $"Batch {c.BatchFraction * 100f:F0}%";
            }
            string sub = $"T{c.Tier} {sizeShort} · {diurTxt}  ·  {c.GroupName} · VLAN {c.VlanId}  ·  {c.RunningVmCount}/{c.Vms.Count} VM  ·  {stateSnippet}";

            float barFrac;
            Vector4 barCol;
            if (c.Phase == MsrContractPhase.Downloading || c.Phase == MsrContractPhase.Uploading || (c.Phase == MsrContractPhase.Terminating && !c.IsInOffboardNotice))
            {
                barFrac = c.TransferFraction;
                barCol = c.Phase == MsrContractPhase.Uploading ? MsrImGuiStyle.StatusOk
                       : c.Phase == MsrContractPhase.Downloading ? MsrImGuiStyle.AccentCyan
                       : MsrImGuiStyle.AccentOrange;
            }
            else if (c.Phase == MsrContractPhase.Migrating)
            {
                barFrac = c.MigrationFraction;
                barCol = MsrImGuiStyle.AccentOrange;
            }
            else if (c.IsInOffboardNotice)
            {
                barFrac = c.OffboardNoticeFraction;
                barCol = c.SlaHealth < MsrHypervisorEngine.SlaPayoutMinHealth ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.StatusWarn;
            }
            else if (c.Mode == MsrWorkloadMode.BatchJob)
            {
                barFrac = c.BatchFraction;
                barCol = MsrImGuiStyle.UnitCompute;
            }
            else
            {
                barFrac = Mathf.Clamp01(c.SlaHealth / 100f);
                barCol = c.SlaHealth < 50f ? MsrImGuiStyle.StatusErr
                       : c.SlaHealth < MsrHypervisorEngine.SlaPayoutMinHealth ? MsrImGuiStyle.StatusWarn
                       : phCol;
            }

            Vector4? borderTint = !selected
                ? (c.PendingOrder != null ? (Vector4?)MsrImGuiStyle.StatusWarn
                    : (c.RenewalState == MsrRenewalState.OfferPending && c.Phase != MsrContractPhase.Terminating
                        ? (Vector4?)MsrImGuiStyle.AccentOrange
                        : null))
                : null;

            return MsrImGuiWidgets.SelectableCard(
                $"active_con_{c.ContractId}",
                c.Title,
                sub,
                phCol,
                selected,
                rightTag: rightTag,
                rightTagColor: rightCol,
                borderColor: borderTint,
                progressFrac: barFrac,
                progressColor: barCol);
        }

        private void DrawContractInspector(MsrConsoleContext ctx, MsrActiveContract c, ref MsrTimedBanner feedback)
        {
            MsrNetworkSnapshot contractSnap = FindSnapshotForContract(ctx, c);
            (string phTxt, Vector4 phCol) = MsrConsoleFormatters.GetContractPhaseBadge(c);
            string pathShort = MsrContractGenerator.GetPathShortName(c.Path);
            string sizeFull = MsrContractGenerator.GetContractSizeFull(c.Size);
            int dispPayout = Math.Max(1, Mathf.RoundToInt(c.CurrentPayoutPerCycle * MsrDifficultyProfile.EffectivePayoutMult));
            MsrHypervisorEngine.ComputeActiveBreachPenalty(c, out int breachFine, out int breachRep);

            // =================================================================
            // 1. HEADER & ACTION CLUSTER
            // =================================================================
            DrawInspectorHeader(ctx, contractSnap, c, phTxt, phCol, pathShort, sizeFull, breachFine, breachRep, ref feedback);

            if (c.IsStoryArc || !string.IsNullOrWhiteSpace(c.StoryBrief))
            {
                ImGui.Spacing();
                MsrFactionBadge.DrawFactionDossierCard(
                    $"ActiveStoryCard_{c.ContractId}",
                    c.Faction, c.ClientName, c.Path, c.StoryBrief, c.IsStoryArc, c.StoryStage);
            }

            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();

            // =================================================================
            // 2. 4-CARD KPI STRIP
            // =================================================================
            MsrMeteredBillBreakdown bill = c.Mode == MsrWorkloadMode.SlaContinuous
                ? MsrHypervisorEngine.EvaluateContractBill(c)
                : default;

            MsrKpiItem kpiHealth;
            if (c.Mode == MsrWorkloadMode.SlaContinuous)
            {
                float breachEtaSec = MsrWorkloadSlaEvaluator.EstimateSecondsToBreach(c);
                string etaNote = !float.IsInfinity(breachEtaSec) && breachEtaSec > 0.5f
                    ? $" · Breach ~{MsrConsoleFormatters.FormatTimeShort(breachEtaSec)}"
                    : string.Empty;
                string healthSub = c.IsDedicatedFloorBreached ? $"FLOOR BREACHED!{etaNote}"
                                 : c.IsDeployingInitialCluster ? "Deploying initial cluster (0 Cr/hr)"
                                 : c.SlaFaultSeverity == MsrSlaFaultSeverity.SevereFault ? $"0 Cr/hr{etaNote}"
                                 : c.SlaHealth < MsrHypervisorEngine.SlaPayoutMinHealth ? "Paused (<80% SLA · +30%/m)"
                                 : c.SlaFaultSeverity == MsrSlaFaultSeverity.MildTrouble ? "Mild trouble (85% floor)"
                                 : c.IsInOffboardNotice ? $"Notice: {MsrConsoleFormatters.FormatTimeShort(c.OffboardNoticeRemainingSec)} left"
                                 : "Full metered pay active";
                Vector4 healthAcc = c.SlaHealth < 50f || c.IsDedicatedFloorBreached || c.SlaFaultSeverity == MsrSlaFaultSeverity.SevereFault ? MsrImGuiStyle.StatusErr
                                  : c.IsSlaPayoutSuspended || c.SlaFaultSeverity == MsrSlaFaultSeverity.MildTrouble || c.SlaHealth < 95f ? MsrImGuiStyle.StatusWarn
                                  : MsrImGuiStyle.StatusOk;
                kpiHealth = new MsrKpiItem("SLA HEALTH", $"{c.SlaHealth:F0}%", healthSub, healthAcc);
            }
            else
            {
                bool expElig = c.BatchInitialDeadlineSeconds > 1f &&
                               c.BatchDeadlineRemainingSec >= c.BatchInitialDeadlineSeconds * 0.20f;
                string batchVal = c.Phase == MsrContractPhase.Uploading ? $"Upload {c.TransferFraction * 100f:F0}%"
                                : c.Phase == MsrContractPhase.Downloading ? $"DL {c.TransferFraction * 100f:F0}%"
                                : $"{c.BatchFraction * 100f:F0}%";
                float chkFrac = c.BatchTotalUnits > 0.01f ? c.BatchLastCheckpointUnits / c.BatchTotalUnits : 0f;
                string chkLabel = c.BatchForbidInterruptions
                    ? "STRICT NO-INT"
                    : $"Chk {Mathf.FloorToInt(chkFrac * 100f)}%";
                string expTag = expElig ? " · +20% EXP" : string.Empty;
                kpiHealth = new MsrKpiItem("BATCH PROGRESS", batchVal,
                    $"Left {MsrConsoleFormatters.FormatTimeShort(c.BatchDeadlineRemainingSec)} · {chkLabel}{expTag}",
                    c.BatchDeadlineRemainingSec < 60f ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.UnitCompute);
            }

            float contractEffMult = MsrGlobalMarketEngine.GetContractEffectiveRateMultiplier(c);
            float liveMktMult = MsrGlobalMarketEngine.GetPathMarketMultiplier(c.Path);
            float repYieldMult = MsrGlobalMarketEngine.GetLiveReputationYieldMultiplier(c.Path);
            dispPayout = Math.Max(1, Mathf.RoundToInt(c.CurrentPayoutPerCycle * MsrDifficultyProfile.EffectivePayoutMult * contractEffMult));

            string payVal, paySub;
            Vector4 payAcc;
            if (c.IsClearanceTrial)
            {
                MsrTradingRouteDef cr = MsrTradingCatalog.FindRoute(c.ClearanceRouteId);
                payVal = "Trade Clearance";
                paySub = cr != null
                    ? $"Unlocks: {cr.FactionName} — {cr.RouteTitle} (abort penalty-free)"
                    : "Unlocks permanent Faction Supply Route (abort penalty-free)";
                payAcc = MsrImGuiStyle.AccentCyan;
            }
            else if (c.Mode == MsrWorkloadMode.SlaContinuous)
            {
                int livePayInt = MsrMeteredBilling.GetDisplayLiveSlaRateInt(
                    c, MsrDifficultyProfile.EffectivePayoutMult, contractEffMult);
                payVal = c.Phase == MsrContractPhase.Downloading ? $"+{dispPayout:N0} Cr/hr nom"
                       : c.IsDeployingInitialCluster ? "Booting (0 Cr/hr)"
                       : c.IsSlaPayoutSuspended ? "0 Cr/hr (Paused)"
                       : $"+{livePayInt:N0} Cr/hr live";
                paySub = c.Phase == MsrContractPhase.Downloading
                    ? $"Lock {c.LockedMarketRateMultiplier:F2}x · Breach -{breachFine:N0} Cr"
                    : $"Nom +{dispPayout:N0}/hr ({bill.UsageIndex:F2}x) · Lock {c.LockedMarketRateMultiplier:F2}x · +{(repYieldMult - 1f) * 100f:F0}% Yield";
                payAcc = c.IsSlaPayoutSuspended ? MsrImGuiStyle.StatusErr
                       : c.SlaFaultSeverity == MsrSlaFaultSeverity.MildTrouble ? MsrImGuiStyle.StatusWarn
                       : MsrImGuiStyle.AccentOrange;
            }
            else
            {
                payVal = $"{dispPayout:N0} Cr Reward";
                paySub = $"Spot {liveMktMult:F2}x · +{(repYieldMult - 1f) * 100f:F0}% Yield · Miss -{breachFine:N0} Cr";
                payAcc = MsrImGuiStyle.AccentOrange;
            }

            string vmSub = c.IsDedicatedGroup
                ? $"Autonomous {c.MinVms}–{c.MaxVms} VMs"
                : c.CanScale
                    ? $"Scalable {c.MinVms}–{c.MaxVms} VMs"
                    : "Fixed fleet size";
            Vector4 vmAcc = c.RunningVmCount < c.ActiveVmCount ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.UnitCompute;

            string fpVal = $"{c.TotalCpuCores} vCPU · {MsrHardwareSpecs.FormatCapacityGb(c.TotalRamGb)}";
            string gpuPart = c.TotalGpuCores > 0
                ? $"{c.TotalGpuCores} vGPU ({MsrHardwareSpecs.FormatCpuFreqMhz(c.TotalLiveGpuMhz)} · {c.TotalGpuVramGb}G) · "
                : string.Empty;
            string fpSub = $"{gpuPart}{MsrHardwareSpecs.FormatStorageTb(c.TotalStorageTb)} · {c.TotalStorageIoGbps:F1} GB/s · {c.TotalWanGbps:F1}G WAN";

            Vector4 delayCol = MsrConsoleFormatters.GetDelayColor(c.Archetype, c.WorstVmDelayMs);
            string delayVal = c.RunningVmCount > 0 ? $"{c.WorstVmDelayMs:F0} ms" : "0 ms";
            string delaySub = c.GroupSanIoDelayMs > 0.1f
                ? $"SAN I/O +{c.GroupSanIoDelayMs:F1} ms"
                : MsrComputePhysics.GetArchetypeShortTag(c.Archetype);

            MsrImGuiWidgets.KpiStrip(
                kpiHealth,
                new MsrKpiItem("REVENUE & RISK", payVal, paySub, payAcc),
                new MsrKpiItem("VM FLEET", $"{c.RunningVmCount} / {c.Vms.Count} Online", vmSub, vmAcc),
                new MsrKpiItem("LIVE FOOTPRINT", fpVal, fpSub, MsrImGuiStyle.AccentCyan),
                new MsrKpiItem("SCHED & SAN DELAY", delayVal, delaySub, delayCol));

            ImGui.Spacing();

            // =================================================================
            // 3. LIVE TRANSFER / NOTICE / BATCH PROGRESS BAR (WHEN ACTIVE)
            // =================================================================
            DrawPhaseProgressBar(ctx, contractSnap, c, ref feedback);

            // =================================================================
            // 3B. FIXED-TERM SLA PROGRESS, STATEMENT DIVIDEND & RENEWAL QUOTE
            // =================================================================
            if (c.Mode == MsrWorkloadMode.SlaContinuous && c.TermDays > 0)
            {
                DrawFixedTermProgressCard(c, liveMktMult, repYieldMult);
                ImGui.Spacing();
            }

            if (c.Mode == MsrWorkloadMode.SlaContinuous &&
                c.Phase != MsrContractPhase.Terminating &&
                c.RenewalState != MsrRenewalState.None)
            {
                DrawRenewalOfferBanner(ctx, c, repYieldMult, ref feedback);
                ImGui.Spacing();
            }

            // =================================================================
            // 4. DIAGNOSTIC HEALTH CALLOUT (ONLY WHEN FAULT / RISK / BREACH)
            // =================================================================
            bool showHealthWarn = c.IsDedicatedFloorBreached || c.IsSlaPayoutSuspended ||
                                  (c.Mode == MsrWorkloadMode.SlaContinuous && c.SlaHealth < 98f) ||
                                  (c.Phase == MsrContractPhase.Running && c.RunningVmCount < c.ActiveVmCount);
            if (showHealthWarn && !string.IsNullOrEmpty(c.HealthNote))
            {
                Vector4 diagCol = (c.IsDedicatedFloorBreached || c.SlaHealth < MsrHypervisorEngine.SlaPayoutMinHealth)
                    ? MsrImGuiStyle.StatusErr
                    : MsrImGuiStyle.StatusWarn;
                MsrImGuiWidgets.FramedCard(
                    $"DiagNote_{c.ContractId}",
                    MsrImGuiStyle.CardBg,
                    diagCol,
                    diagCol,
                    4f,
                    padR =>
                    {
                        float diagEtaSec = MsrWorkloadSlaEvaluator.EstimateSecondsToBreach(c);
                        string diagMsg = !float.IsInfinity(diagEtaSec) && diagEtaSec > 0.5f
                            ? $"{c.HealthNote}  (Breach ETA ~{MsrConsoleFormatters.FormatTimeShort(diagEtaSec)})"
                            : c.HealthNote;
                        bool isVlanNote = c.HealthNote.IndexOf("VLAN", StringComparison.OrdinalIgnoreCase) >= 0;
                        bool isSecNote = !isVlanNote && (c.HealthNote.IndexOf("Firewall", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                                         c.HealthNote.IndexOf("PIN", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                                         c.HealthNote.IndexOf("Air-Gap", StringComparison.OrdinalIgnoreCase) >= 0);
                        string jumpLbl = isVlanNote ? "Site VLANs ->##DiagVlanJmp"
                                       : isSecNote ? "Firewall ->##DiagSecJmp"
                                       : null;
                        float jumpW = jumpLbl != null ? (MsrImGuiWidgets.MeasureButtonWidth(jumpLbl) + 12f) : 0f;

                        MsrImGuiWidgets.Badge(c.IsDedicatedFloorBreached ? "FLOOR FAULT" : "DIAGNOSTIC", diagCol);
                        ImGui.SameLine();
                        MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextPrimary, diagMsg, Mathf.Max(120f, ImGui.GetContentRegionAvail().x - padR - jumpW));
                        if (jumpLbl != null)
                        {
                            ImGui.SameLine();
                            MsrImGuiWidgets.AlignRight(jumpW - 4f + padR, minGap: 8f);
                            if (MsrImGuiWidgets.Button(jumpLbl, MsrImGuiStyle.TonePrimary))
                            {
                                long dstScope = contractSnap != null ? contractSnap.ScopeId : (ctx.Snapshot != null ? ctx.Snapshot.ScopeId : 0L);
                                ctx.OpenSiteNetwork(dstScope, isVlanNote ? MsrSiteNetworkSubTab.VlansAndTraffic : MsrSiteNetworkSubTab.FirewallAndSecurity);
                            }
                        }
                    });
                ImGui.Spacing();
            }

            // =================================================================
            // 5. PENDING CHANGE ORDER BANNER (IF ANY)
            // =================================================================
            if (c.PendingOrder != null)
            {
                DrawPendingChangeOrderBanner(ctx, c, ref feedback);
                ImGui.Spacing();
            }

            // =================================================================
            // 6. POLICY & QUICK CONTROLS BAR
            // =================================================================
            DrawPolicyAndQuickControlsRow(ctx, c, ref feedback);
            ImGui.Spacing();

            // =================================================================
            // 6A. HARDWARE FIT SCORECARD & LIVE WORKLOAD ACTIVITY
            // =================================================================
            if (c.Phase == MsrContractPhase.Running || c.Phase == MsrContractPhase.Migrating || c.IsInOffboardNotice)
            {
                DrawContractFitScorecard(ctx, contractSnap, c);
                ImGui.Spacing();
            }

            // =================================================================
            // 6B. LIVE METERED BILLING BREAKDOWN (SLA & DEDICATED ONLY)
            // =================================================================
            if (c.Mode == MsrWorkloadMode.SlaContinuous &&
                (c.Phase == MsrContractPhase.Running || c.Phase == MsrContractPhase.Migrating || c.IsInOffboardNotice))
            {
                DrawLiveMeteredBillingSection(c, bill);
                ImGui.Spacing();
            }

            // =================================================================
            // 7. DEDICATED GROUP FLOOR LIVE MONITOR (DEDICATED LEASES ONLY)
            // =================================================================
            if (c.IsDedicatedGroup)
            {
                MsrDedicatedFloorTable.Draw(ctx, c, "active");
                ImGui.Spacing();
            }

            // =================================================================
            // 8. ALWAYS-VISIBLE HOSTED VMs TABLE
            // =================================================================
            float minTotalTb = c.MinVms * c.VmStorageTb + c.MinExtraStorageTb;
            float maxTotalTb = c.MaxVms * c.VmStorageTb + c.MaxExtraStorageTb;
            string sanSummary = maxTotalTb > minTotalTb + 0.5f
                ? $"SAN {MsrHardwareSpecs.FormatStorageTb(c.TotalStorageTb)} ({MsrHardwareSpecs.FormatStorageTb(minTotalTb)}–{MsrHardwareSpecs.FormatStorageTb(maxTotalTb)})"
                : $"SAN {MsrHardwareSpecs.FormatStorageTb(c.TotalStorageTb)}";
            string compNote = c.LiveExtraStorageIoGbps > 0.01f ? " (Compacting)" : string.Empty;
            MsrImGuiWidgets.BadgedSectionHeader(
                $"HOSTED VIRTUAL MACHINES ({c.Vms.Count})",
                $"{sanSummary}{compNote}  ·  I/O {c.TotalLiveStorageIoGbps:F1}/{c.TotalStorageIoGbps:F1} GB/s  ·  WAN {c.TotalLiveWanGbps:F1}/{c.TotalWanGbps:F1}G  ·  LAN {c.TotalLiveLanGbps:F1}G",
                c.VmPrefix,
                MsrImGuiStyle.UnitCompute,
                $"VM hostname prefix '{c.VmPrefix}'. Click any physical host server link below to inspect it in the Hardware tab.",
                MsrImGuiStyle.TextPrimary,
                helpCtx: ctx,
                helpTopic: c.Mode == MsrWorkloadMode.BatchJob ? MsrGuideTopicId.ContractsBatchJobs : MsrGuideTopicId.ContractsArchetypes);
            ImGui.Spacing();

            if (c.Vms.Count == 0)
            {
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted,
                    c.Phase == MsrContractPhase.Downloading
                        ? "VMs will boot as soon as the initial WAN image download finishes."
                        : "No active VM instances.");
            }
            else
            {
                MsrVmTableView.DrawContractVmTable(ctx, $"##ContractVmsTbl_{c.ContractId}", c.Vms, c);
            }
        }

        private void DrawInspectorHeader(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot contractSnap,
            MsrActiveContract c,
            string phTxt,
            Vector4 phCol,
            string pathShort,
            string sizeFull,
            int breachFine,
            int breachRep,
            ref MsrTimedBanner feedback)
        {
            MsrNetworkSnapshot srcSnap = contractSnap ?? ctx.Snapshot;
            long srcScopeId = srcSnap != null ? srcSnap.ScopeId : 0L;
            float sp = ImGui.GetStyle().ItemSpacing.x;

            // Compute right-aligned action cluster width first
            bool isTerminating = c.Phase == MsrContractPhase.Terminating;
            bool isLongTermActive = !c.IsClearanceTrial &&
                                    c.Mode == MsrWorkloadMode.SlaContinuous &&
                                    (c.Phase == MsrContractPhase.Running || c.Phase == MsrContractPhase.Migrating);
            bool isEarlyTermBreak = isLongTermActive && c.ContractTermSeconds > 1f && !c.EarlyBreakPenaltyApplied;
            bool isActiveBatch = !c.IsClearanceTrial &&
                                 c.Mode == MsrWorkloadMode.BatchJob &&
                                 (c.Phase == MsrContractPhase.Running ||
                                  c.Phase == MsrContractPhase.Migrating ||
                                  c.Phase == MsrContractPhase.Uploading);
            bool isPaidDownloadCancel = !c.IsClearanceTrial &&
                                        c.Phase == MsrContractPhase.Downloading &&
                                        c.AgeSeconds >= MsrHypervisorEngine.DownloadFreeCancelGraceSec;
            bool requiresConfirm = isTerminating || isActiveBatch || isPaidDownloadCancel || isEarlyTermBreak;
            int confirmId = c.ContractId * 5 + (isTerminating ? 1 : isActiveBatch ? 2 : isEarlyTermBreak ? 4 : 3);

            string cancelLabel = c.IsClearanceTrial ? "Abort Trial"
                               : isTerminating ? "Force Cut"
                               : isEarlyTermBreak ? "Break Term"
                               : isLongTermActive ? "End Contract"
                               : isActiveBatch ? "Abandon"
                               : "Cancel";

            CollectMigrationTargets(ctx, srcScopeId, c);
            bool canShowMigrate = c.Phase == MsrContractPhase.Running && !ctx.ViewOnly && _migTargets.Count > 0;
            string migBtnLbl = $"Live Migrate...##MigBtn_{c.ContractId}";
            float migBtnW = canShowMigrate ? MsrImGuiWidgets.MeasureButtonWidth(migBtnLbl) : 0f;

            bool showConfirmButtons = requiresConfirm && _confirmCancel.IsPending(confirmId) && !ctx.ViewOnly;
            int penCr, penRep;
            if (isEarlyTermBreak)
            {
                MsrHypervisorEngine.ComputeEarlyTerminationPenalty(c, out penCr, out penRep);
            }
            else if (isPaidDownloadCancel)
            {
                penCr = Math.Max(5, Mathf.RoundToInt(breachFine * 0.25f));
                penRep = Math.Max(5, Mathf.RoundToInt(breachRep * 0.25f));
            }
            else if (isTerminating && c.EarlyBreakPenaltyApplied)
            {
                penCr = Math.Max(5, Mathf.RoundToInt(breachFine * 0.50f));
                penRep = Math.Max(5, Mathf.RoundToInt(breachRep * 0.50f));
            }
            else
            {
                penCr = breachFine;
                penRep = breachRep;
            }
            string confLbl = $"Confirm (-{penCr:N0} Cr)##canconf_{c.ContractId}";
            string keepLbl = $"Keep##cankeep_{c.ContractId}";

            float rightW = 0f;
            if (canShowMigrate) rightW += migBtnW + sp;
            if (showConfirmButtons)
                rightW += MsrImGuiWidgets.MeasureButtonWidth(confLbl) + sp + MsrImGuiWidgets.MeasureButtonWidth(keepLbl);
            else
                rightW += MsrImGuiWidgets.MeasureButtonWidth($"{cancelLabel}##can_{c.ContractId}");
            rightW += 4f;

            // Row 1: phase pill + title, actions on the right
            MsrKit.EntityTitle(c.Title, phTxt, phCol, rightW);

            ImGui.SameLine();
            MsrImGuiWidgets.AlignRight(rightW, minGap: 8f);

            string migPopId = $"##MigPop_{c.ContractId}";
            if (canShowMigrate)
            {
                if (MsrImGuiWidgets.Button(migBtnLbl, MsrImGuiStyle.TonePrimary))
                {
                    InitMigratePopupForContract(c, srcScopeId);
                    ImGui.OpenPopup(migPopId);
                }
                ImGui.SameLine();
            }

            if (showConfirmButtons)
            {
                if (ctx.ControlButton(confLbl, MsrImGuiStyle.ToneDanger))
                {
                    _confirmCancel.Clear();
                    ctx.Motherboard.SendCancelContract(c.ContractId, forceImmediate: isTerminating);
                    feedback.Show(isTerminating
                        ? $"Force-cut '{c.Title}' — Fine -{penCr:N0} Cr, -{penRep} Rep."
                        : isEarlyTermBreak
                            ? $"Broke fixed term early on '{c.Title}' — Buyout -{penCr:N0} Cr, -{penRep} Rep. Keep SLA >= 80% during offboarding."
                            : isActiveBatch
                                ? $"Abandoned '{c.Title}' — Fine -{penCr:N0} Cr, -{penRep} Rep."
                                : $"Cancelled '{c.Title}' mid-download — Fee -{penCr:N0} Cr, -{penRep} Rep.", 5.5f, isEarlyTermBreak ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.StatusErr);
                    ctx.RequestRefresh();
                }
                if (ImGui.IsItemHovered())
                {
                    string actionVerb = isTerminating ? "Force Cut"
                                      : isEarlyTermBreak ? "Early Term Buyout"
                                      : isActiveBatch ? "Abandonment"
                                      : "mid-download Cancel";
                    MsrImGuiWidgets.SetHoverHint($"Confirm {actionVerb}: -{penCr:N0} Cr fine and -{penRep} Rep.", MsrHintTone.Warn, "PENALTY");
                }

                ImGui.SameLine();
                if (MsrImGuiWidgets.Button(keepLbl, MsrImGuiStyle.ToneDark))
                    _confirmCancel.Clear();
            }
            else
            {
                MsrButtonTone cancelTone = (isTerminating || isActiveBatch) ? MsrImGuiStyle.ToneDanger
                                         : isLongTermActive ? MsrImGuiStyle.ToneOrange
                                         : MsrImGuiStyle.ToneDark;
                if (ctx.ControlButton($"{cancelLabel}##can_{c.ContractId}", cancelTone))
                {
                    if (requiresConfirm)
                    {
                        _confirmCancel.Arm(confirmId);
                    }
                    else
                    {
                        ctx.Motherboard.SendCancelContract(c.ContractId, forceImmediate: false);
                        feedback.Show(isLongTermActive
                            ? $"Served termination notice on '{c.Title}' — keep VMs healthy during notice period before WAN export."
                            : $"Cancelled '{c.Title}' (free grace window).", 5.0f);
                        ctx.RequestRefresh();
                    }
                }
                if (ImGui.IsItemHovered())
                {
                    string tip;
                    MsrHintTone hTone = MsrHintTone.Warn;
                    if (isTerminating)
                    {
                        string surTag = c.EarlyBreakPenaltyApplied ? "50% dirty-cut surcharge" : "Full breach fine";
                        tip = $"Force-cut before export finishes ({surTag}): -{penCr:N0} Cr fine, -{penRep} Rep (2-step confirm).";
                    }
                    else if (isEarlyTermBreak)
                    {
                        float noticeSec = MsrHypervisorEngine.ComputeOffboardNoticeSeconds(c.Tier);
                        tip = $"Early break ({MsrCalendarAndMarketMath.FormatDaysShort(c.TermRemainingSeconds)} left): -{penCr:N0} Cr & -{penRep} Rep buyout + {MsrConsoleFormatters.FormatTimeShort(noticeSec)} notice + {c.ComputeOffboardPayloadGb():F1} GB export.";
                    }
                    else if (isLongTermActive)
                    {
                        float noticeSec = MsrHypervisorEngine.ComputeOffboardNoticeSeconds(c.Tier);
                        hTone = MsrHintTone.Info;
                        tip = $"Termination notice: {MsrConsoleFormatters.FormatTimeShort(noticeSec)} notice + {c.ComputeOffboardPayloadGb():F1} GB WAN export (keep SLA >= 80% for 0 Cr fine).";
                    }
                    else if (isActiveBatch)
                    {
                        tip = $"Abandon active Batch Job: -{penCr:N0} Cr fine and -{penRep} Rep (2-step confirm).";
                    }
                    else
                    {
                        float graceLeft = MsrHypervisorEngine.DownloadFreeCancelGraceSec - c.AgeSeconds;
                        if (graceLeft > 0.5f)
                        {
                            hTone = MsrHintTone.Info;
                            tip = $"Free grace cancel ({graceLeft:F0}s left): 0 Cr fine, 0 Rep loss.";
                        }
                        else
                        {
                            tip = $"Mid-download cancel fee (25%): -{penCr:N0} Cr and -{penRep} Rep (2-step confirm).";
                        }
                    }
                    MsrImGuiWidgets.SetHoverHint(tip, hTone, hTone == MsrHintTone.Warn ? "PENALTY" : "NOTICE");
                }
            }

            if (canShowMigrate)
                DrawLiveMigratePopup(ctx, migPopId, srcSnap, c, ref feedback);

            // Row 2: quiet metadata tags (wrap on narrow panels). Colour only where the value matters:
            // faction identity, tier, a latency-critical workload, and a remote hosting site.
            ImGui.Dummy(new Vector2(0f, 2f));
            MsrKit.BeginTagRow();

            MsrFactionDef fDef = MsrFactionBadge.ResolveDef(c.Faction, c.ClientName, c.Path);
            MsrKit.RowTag(fDef.ShortTag, fDef.AccentColor);
            if (ImGui.IsItemHovered())
                MsrImGuiWidgets.SetHoverHint($"{fDef.DisplayName} — {fDef.Tagline}. {fDef.LoreSummary}", MsrHintTone.Info, fDef.ShortTag);

            if (c.IsStoryArc && c.StoryStage > 0)
            {
                int storyTotal = Math.Max(c.StoryStage, MsrStoryArcService.GetTotalCount(MsrFactionCatalog.ResolveFaction(c.Faction, c.ClientName, c.Path)));
                MsrKit.RowTag($"Story {c.StoryStage}/{storyTotal}", MsrFactionBadge.StoryGold);
                if (ImGui.IsItemHovered())
                    MsrImGuiWidgets.SetHoverHint(
                        $"Faction Story Arc Chapter {c.StoryStage} of {storyTotal}. Completing this contract advances the faction's storyline and unlocks the next chapter.",
                        MsrHintTone.Info, "STORY");
            }

            MsrKit.RowTag(TierTags[Mathf.Clamp(c.Tier, 1, 4) - 1], MsrImGuiStyle.GetTierVec(c.Tier));
            MsrKit.RowTag(sizeFull);
            MsrKit.RowTag(pathShort);

            (string archTxt, Vector4 archCol, string archTip) = MsrConsoleFormatters.GetArchetypeBadge(c.Archetype);
            MsrKit.RowTag(archTxt, c.Archetype == MsrWorkloadArchetype.LatencyCritical ? archCol : MsrImGuiStyle.TextSecondary);
            if (ImGui.IsItemHovered())
                MsrImGuiWidgets.SetHoverHint(archTip, MsrHintTone.Info, archTxt);

            (string diurTxt2, _, string diurTip) = MsrConsoleFormatters.GetDiurnalBadge(c.DiurnalProfile);
            MsrKit.RowTag(diurTxt2);
            if (ImGui.IsItemHovered())
                MsrImGuiWidgets.SetHoverHint(diurTip, MsrHintTone.Info, diurTxt2);

            if (srcSnap != null && ctx.Snapshot != null && srcSnap.ScopeId != ctx.Snapshot.ScopeId)
            {
                MsrKit.RowTag(srcSnap.NetworkName, MsrTone.Info);
                if (ImGui.IsItemHovered())
                    MsrImGuiWidgets.SetHoverHint($"Hosted on linked site '{srcSnap.NetworkName}' (via tunnel).", MsrHintTone.Info, "SITE");
            }

            string groupBadge = c.Phase == MsrContractPhase.Migrating
                ? $"{c.GroupName} -> {c.MigratingToGroup}"
                : (c.IsDedicatedGroup ? $"Exclusive: {c.GroupName}" : c.GroupName);
            if (MsrKit.RowTag(groupBadge, c.Phase == MsrContractPhase.Migrating ? MsrTone.Info : MsrTone.Neutral, clickable: true))
                ctx.OpenCluster(c.GroupName, MsrVeNodeKind.ClusterRoot, srcScopeId);
            if (ImGui.IsItemHovered())
                MsrImGuiWidgets.SetHoverHint(c.IsDedicatedGroup
                    ? "Exclusive (dedicated) cluster for this contract — click to open it in MSR-VE."
                    : "Hosting cluster — click to open it in MSR-VE.", MsrHintTone.Info, "CLUSTER");

            if (MsrKit.RowTag(VlanTag(c.VlanId), MsrTone.Neutral, clickable: true))
                ctx.OpenSiteNetwork(srcScopeId, MsrSiteNetworkSubTab.VlansAndTraffic);
            if (ImGui.IsItemHovered())
            {
                MsrVlanConfig vCfg = MsrHypervisorEngine.GetSiteVlan(srcScopeId, c.VlanId);
                MsrImGuiWidgets.SetHoverHint($"Site VLAN {vCfg.VlanId} ({vCfg.Name}) · {MsrVeVlansView.FormatRoutingShort(vCfg.RoutingMode)} · WAN QoS {vCfg.WanQosCapPct}% — click to open Network & SDN", MsrHintTone.Info, "VLAN");
            }

            MsrKit.RowText(c.ClientName, MsrImGuiStyle.TextMuted);
            MsrKit.EndTagRow();
        }

        private static readonly string[] TierTags = { "T1", "T2", "T3", "T4" };
        private static readonly Dictionary<int, string> _vlanTags = new Dictionary<int, string>(16);

        private static string VlanTag(int vlanId)
        {
            if (!_vlanTags.TryGetValue(vlanId, out string t))
            {
                t = "VLAN " + vlanId;
                _vlanTags[vlanId] = t;
            }
            return t;
        }

        private static void DrawFixedTermProgressCard(MsrActiveContract c, float liveMktMult, float repYieldMult)
        {
            float cadenceDur = MsrCalendarAndMarketMath.GetCadenceDurationSeconds(c.BillingCadence);
            float stmtLeft = Mathf.Max(0f, cadenceDur - c.StatementElapsedSec);
            float stmtUptimePct = c.StatementElapsedSec > 1f
                ? Mathf.Clamp(c.StatementHealthySec / c.StatementElapsedSec * 100f, 0f, 100f)
                : 100f;
            int estDividendCr = MsrCalendarAndMarketMath.ComputeCleanStatementDividend(c.StatementAccruedCr, c.BillingCadence, out int stmtXp);
            int liveBonusCr = MsrHypervisorEngine.ComputeTermCompletionBonus(c);
            int nomBonusCr = MsrCalendarAndMarketMath.ComputeTermCompletionBonus(
                c.CurrentPayoutPerCycle, c.TermDays, c.LockedMarketRateMultiplier,
                repYieldMult, MsrDifficultyProfile.EffectivePayoutMult, 100f);

            float lockDelta = c.LockedMarketRateMultiplier - liveMktMult;
            Vector4 lockCol = lockDelta >= 0.04f ? MsrImGuiStyle.StatusOk
                            : lockDelta <= -0.05f ? MsrImGuiStyle.StatusWarn
                            : MsrImGuiStyle.AccentCyan;
            Vector4 cardBarCol = c.EarlyBreakPenaltyApplied ? MsrImGuiStyle.StatusErr : lockCol;

            MsrImGuiWidgets.FramedCard(
                $"TermCard_{c.ContractId}",
                MsrImGuiStyle.CardBg,
                cardBarCol,
                MsrImGuiStyle.Border,
                4.5f,
                padR =>
                {
                    // Header tags, then one meter for the term, then a 2-column property grid
                    // (was: badge row + three long ellipsised sentences).
                    MsrKit.BeginTagRow();
                    MsrKit.RowTag($"{c.TermDays}-day term", MsrTone.Info);
                    if (c.RenewalsCompleted > 0)
                        MsrKit.RowTag($"Renewed x{c.RenewalsCompleted}", MsrTone.Ok);
                    MsrKit.RowTag(MsrCalendarAndMarketMath.FormatCadenceLabel(c.BillingCadence));
                    MsrKit.RowTag($"Locked {c.LockedMarketRateMultiplier:F2}x", lockCol,
                        "Payout multiplier locked when the contract was signed (compare with today's spot rate below).");
                    MsrKit.EndTagRow();
                    ImGui.Dummy(new Vector2(0f, 2f));

                    float meterW = Mathf.Max(120f, ImGui.GetContentRegionAvail().x - padR);
                    string termVal = $"{MsrCalendarAndMarketMath.FormatDaysShort(c.TermElapsedSeconds)} / {c.TermDays}d · {MsrCalendarAndMarketMath.FormatDaysShort(c.TermRemainingSeconds)} left";
                    MsrKit.Meter("Term progress", c.TermFraction, termVal,
                        c.EarlyBreakPenaltyApplied ? MsrTone.Danger : MsrTone.Info, meterW);
                    ImGui.Dummy(new Vector2(0f, 2f));

                    float yieldPct = (repYieldMult - 1f) * 100f;
                    string stmtLabel = MsrCalendarAndMarketMath.FormatCadenceLabel(c.BillingCadence);
                    bool cleanStmt = stmtUptimePct >= 95f;
                    if (MsrKit.BeginProps($"##termProps_{c.ContractId}", pairs: 2))
                    {
                        MsrKit.Prop("Spot rate", $"{liveMktMult:F2}x", lockDelta >= 0f ? MsrTone.Neutral : MsrTone.Warn,
                            lockDelta >= 0f ? "Your locked rate is at or above today's market." : "Today's market pays more than your locked rate.");
                        MsrKit.Prop("Standing yield", $"+{yieldPct:F0}% ({repYieldMult:F2}x)");
                        MsrKit.Prop("Total earned", $"{c.TotalEarnedCredits:N0} Cr");
                        if (liveBonusCr > 0)
                            MsrKit.Prop("Maturity bonus", $"~+{liveBonusCr:N0} Cr", MsrTone.Ok, "+8% bonus paid when the full term completes.");
                        else if (nomBonusCr > 0)
                            MsrKit.Prop("Maturity bonus", $"+{nomBonusCr:N0} Cr paused", MsrTone.Warn, "Bonus is paused while SLA is below 80%.");
                        else
                            MsrKit.Prop("Maturity bonus", "—");
                        MsrKit.Prop($"Next {stmtLabel.ToLowerInvariant()}", $"in {MsrConsoleFormatters.FormatTimeShort(stmtLeft)}");
                        MsrKit.Prop("Accrued", $"{c.StatementAccruedCr:N0} Cr");
                        MsrKit.Prop("Clean uptime", $"{stmtUptimePct:F0}%", cleanStmt ? MsrTone.Ok : MsrTone.Warn,
                            cleanStmt ? $"At or above 95%: statement dividend +3% (~+{estDividendCr:N0} Cr, +{stmtXp} XP)."
                                      : "Below the 95% dividend threshold for this statement.");
                        MsrKit.Prop("Dividend", cleanStmt ? $"~+{estDividendCr:N0} Cr · +{stmtXp} XP" : "none (below 95%)",
                            cleanStmt ? MsrTone.Ok : MsrTone.Neutral);
                        MsrKit.EndProps();
                    }
                });
        }

        private static void DrawRenewalOfferBanner(MsrConsoleContext ctx, MsrActiveContract c, float repYieldMult, ref MsrTimedBanner feedback)
        {
            float proposedMkt = c.RenewalProposedMarketMult > 0.01f
                ? c.RenewalProposedMarketMult
                : MsrGlobalMarketEngine.GetPathMarketMultiplier(c.Path);
            float proposedEff = MsrCalendarAndMarketMath.CombineRateMultipliers(proposedMkt, repYieldMult);
            int proposedDays = c.RenewalProposedTermDays > 0 ? c.RenewalProposedTermDays : c.TermDays;

            bool isPending = c.RenewalState == MsrRenewalState.OfferPending;
            bool isWillRenew = c.RenewalState == MsrRenewalState.WillRenew;
            Vector4 accent = isPending ? MsrImGuiStyle.AccentOrange
                           : isWillRenew ? MsrImGuiStyle.StatusOk
                           : MsrImGuiStyle.AccentCyan;
            string badge = isPending ? "RENEWAL OFFER"
                         : isWillRenew ? "AUTO-RENEW ARMED"
                         : "WILL EXPIRE CLEANLY";

            MsrTimedBanner localFeedback = feedback;
            MsrImGuiWidgets.FramedCard(
                $"RenewalCard_{c.ContractId}",
                MsrImGuiStyle.CardBg,
                accent,
                accent,
                4.5f,
                padR =>
                {
                    MsrImGuiWidgets.Badge(badge, accent);
                    ImGui.SameLine();
                    string detail = isWillRenew
                        ? $"Matures in {MsrCalendarAndMarketMath.FormatDaysShort(c.TermRemainingSeconds)} (+8% bonus paid), then rolls directly into +{proposedDays}d locked @ {proposedMkt:F2}x ({proposedEff:F2}x eff) with zero transfer downtime."
                        : isPending
                            ? $"Client invites +{proposedDays}d renewal locked at current Spot {proposedMkt:F2}x ({proposedEff:F2}x eff vs {c.LockedMarketRateMultiplier:F2}x now). Matures in {MsrCalendarAndMarketMath.FormatDaysShort(c.TermRemainingSeconds)}."
                            : $"Scheduled to mature cleanly in {MsrCalendarAndMarketMath.FormatDaysShort(c.TermRemainingSeconds)} (+8% bonus paid, 0 early-break penalty) and release cluster resources.";
                    MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextPrimary, detail, Mathf.Max(120f, ImGui.GetContentRegionAvail().x - padR));

                    if (!ctx.ViewOnly)
                    {
                        ImGui.Spacing();
                        if (isPending)
                        {
                            if (ctx.ControlButton($"Renew +{proposedDays}d @ {proposedMkt:F2}x##renYes_{c.ContractId}", MsrImGuiStyle.TonePrimary))
                            {
                                ctx.Motherboard.SendResolveContractRenewal(c.ContractId, renew: true);
                                localFeedback.Show($"Locked renewal for '{c.Title}': +{proposedDays}d @ {proposedMkt:F2}x at maturity.", 4.5f, MsrImGuiStyle.StatusOk);
                                ctx.RequestRefresh();
                            }
                            ImGui.SameLine();
                            if (ctx.ControlButton($"Let Expire Cleanly##renNo_{c.ContractId}", MsrImGuiStyle.ToneDark))
                            {
                                ctx.Motherboard.SendResolveContractRenewal(c.ContractId, renew: false);
                                localFeedback.Show($"'{c.Title}' set to expire cleanly at maturity with 0 penalty.", 4.5f);
                                ctx.RequestRefresh();
                            }
                        }
                        else if (isWillRenew)
                        {
                            if (ctx.ControlButton($"Switch to Expire Cleanly##renNo2_{c.ContractId}", MsrImGuiStyle.ToneDark))
                            {
                                ctx.Motherboard.SendResolveContractRenewal(c.ContractId, renew: false);
                                localFeedback.Show($"Switched '{c.Title}' to expire cleanly at maturity.", 4.5f);
                                ctx.RequestRefresh();
                            }
                        }
                        else
                        {
                            if (ctx.ControlButton($"Switch to Renew +{proposedDays}d @ {proposedMkt:F2}x##renYes2_{c.ContractId}", MsrImGuiStyle.TonePrimary))
                            {
                                ctx.Motherboard.SendResolveContractRenewal(c.ContractId, renew: true);
                                localFeedback.Show($"Armed seamless +{proposedDays}d renewal @ {proposedMkt:F2}x for '{c.Title}'.", 4.5f, MsrImGuiStyle.StatusOk);
                                ctx.RequestRefresh();
                            }
                        }
                    }
                });
            feedback = localFeedback;
        }

        private static void DrawPhaseProgressBar(MsrConsoleContext ctx, MsrNetworkSnapshot contractSnap, MsrActiveContract c, ref MsrTimedBanner feedback)
        {
            long srcScopeId = contractSnap != null ? contractSnap.ScopeId : (ctx?.Snapshot?.ScopeId ?? 0L);

            if (c.Phase == MsrContractPhase.Downloading)
            {
                string eta = MsrConsoleFormatters.FormatEta(c.TransferTotalGb - c.TransferDoneGb, c.LastTransferRateGBps);
                string dlText = c.Mode == MsrWorkloadMode.BatchJob
                    ? $"Downloading {c.TransferDoneGb:F1} / {c.TransferTotalGb:F1} GB ({c.TransferFraction * 100f:F0}%) · {c.TransferBottleneck} · ETA {eta} · Deadline {MsrConsoleFormatters.FormatTimeShort(c.BatchDeadlineRemainingSec)} left"
                    : $"Downloading {c.TransferDoneGb:F1} / {c.TransferTotalGb:F1} GB ({c.TransferFraction * 100f:F0}%) · {c.TransferBottleneck} · ETA {eta}";
                MsrImGuiWidgets.UsageBar(c.TransferFraction, dlText, MsrImGuiStyle.AccentCyan);
                ImGui.Spacing();
            }
            else if (c.Phase == MsrContractPhase.Migrating)
            {
                string eta = MsrConsoleFormatters.FormatEta(c.MigrationTotalGb - c.MigrationDoneGb, c.LastMigrationRateGBps);
                bool crossSite = c.MigratingToScopeId != 0L && c.MigratingToScopeId != srcScopeId;
                MsrNetworkSnapshot dstSnap = crossSite && ctx != null ? ctx.GetSiteSnapshot(c.MigratingToScopeId, allowPaused: true) : null;
                string dstPrefix = crossSite ? $"{(dstSnap != null ? dstSnap.NetworkName : $"Site {c.MigratingToScopeId}")} · " : string.Empty;
                int dstVlan = c.MigratingToVlanId <= 1 ? 1 : c.MigratingToVlanId;

                MsrImGuiWidgets.UsageBar(c.MigrationFraction,
                    $"Live Migrating -> {dstPrefix}{c.MigratingToGroup} (VLAN {dstVlan}): {c.MigrationDoneGb:F1} / {c.MigrationTotalGb:F1} GB ({c.MigrationFraction * 100f:F0}%) · {c.MigrationBottleneck} · ETA {eta}",
                    MsrImGuiStyle.AccentOrange);

                if (ctx != null && !ctx.ViewOnly)
                {
                    if (ctx.ControlButton($"Cancel Migration##canMig_{c.ContractId}", MsrImGuiStyle.ToneDanger))
                    {
                        ctx.Motherboard.SendCancelContractMigration(c.ContractId);
                        feedback.Show($"Cancelled Live Migration for '{c.Title}' — workloads rolled back to '{c.GroupName}'.", 4.5f, MsrImGuiStyle.StatusWarn);
                        ctx.RequestRefresh();
                    }
                    ImGui.SameLine();
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "Aborts shadow copy and restores original cluster seamlessly.");
                }
                ImGui.Spacing();
            }
            else if (c.Phase == MsrContractPhase.Uploading)
            {
                string eta = MsrConsoleFormatters.FormatEta(c.TransferTotalGb - c.TransferDoneGb, c.LastTransferRateGBps);
                MsrImGuiWidgets.UsageBar(c.TransferFraction,
                    $"Uploading Results {c.TransferDoneGb:F1} / {c.TransferTotalGb:F1} GB ({c.TransferFraction * 100f:F0}%) · {c.TransferBottleneck} · ETA {eta} · Deadline {MsrConsoleFormatters.FormatTimeShort(c.BatchDeadlineRemainingSec)} left",
                    MsrImGuiStyle.StatusOk);
                ImGui.Spacing();
            }
            else if (c.IsInOffboardNotice)
            {
                MsrImGuiWidgets.UsageBar(c.OffboardNoticeFraction,
                    $"Mandatory Notice Period: {MsrConsoleFormatters.FormatTimeShort(c.OffboardNoticeRemainingSec)} left before WAN export ({c.TransferTotalGb:F1} GB) · VMs live & SLA active",
                    c.SlaHealth < MsrHypervisorEngine.SlaPayoutMinHealth ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.StatusWarn);
                ImGui.Spacing();
            }
            else if (c.Phase == MsrContractPhase.Terminating)
            {
                string eta = MsrConsoleFormatters.FormatEta(c.TransferTotalGb - c.TransferDoneGb, c.LastTransferRateGBps);
                MsrImGuiWidgets.UsageBar(c.TransferFraction,
                    $"Offboarding Export {c.TransferDoneGb:F1} / {c.TransferTotalGb:F1} GB ({c.TransferFraction * 100f:F0}%) · {c.TransferBottleneck} · ETA {eta} · Timeout {MsrConsoleFormatters.FormatTimeShort(c.BatchDeadlineRemainingSec)}",
                    MsrImGuiStyle.AccentOrange);
                ImGui.Spacing();
            }
            else if (c.Mode == MsrWorkloadMode.BatchJob)
            {
                MsrGroupSnapshot grp = contractSnap != null ? MsrConsoleContext.FindGroup(contractSnap, c.GroupName) : null;
                float estEtaSec = grp != null && contractSnap != null
                    ? MsrComputePhysics.EstimateBatchEtaOnCluster(
                        c.Tier, c.TransferTotalGb, c.TransferDoneGb, c.BatchTotalUnits, c.BatchProgressUnits,
                        c.UploadResultGb, 0f, c.Phase, grp.OnlineCpuCores, grp.OnlineGpuCores,
                        grp.AvgCpuClockGhz, grp.AvgGpuClockGhz, c.LiveBatchSpeedRatio,
                        contractSnap.TotalWanBandwidthGbps, contractSnap.TotalLanFabricGbps, grp.OnlineStorageThroughputGbps)
                    : 0f;
                string etaTxt = estEtaSec > 0.5f ? $" · Total ETA {MsrConsoleFormatters.FormatTimeShort(estEtaSec)}" : string.Empty;
                MsrImGuiWidgets.UsageBar(c.BatchFraction,
                    $"Batch Compute {c.BatchFraction * 100f:F0}% · Speed {c.LiveBatchSpeedRatio:F2}x{etaTxt} · Deadline {MsrConsoleFormatters.FormatTimeShort(c.BatchDeadlineRemainingSec)} left",
                    MsrImGuiStyle.UnitCompute);

                bool expElig = c.BatchInitialDeadlineSeconds > 1f && c.BatchDeadlineRemainingSec >= c.BatchInitialDeadlineSeconds * 0.20f;
                if (c.BatchForbidInterruptions)
                {
                    MsrImGuiWidgets.Badge("STRICT NO-INTERRUPT", MsrImGuiStyle.StatusErr);
                }
                else
                {
                    float chkPct = c.BatchTotalUnits > 0.01f ? (c.BatchLastCheckpointUnits / c.BatchTotalUnits) * 100f : 0f;
                    string chkStr = $"SAN CHECKPOINT: {chkPct:F0}% / 20% steps (20/40/60/80%)";
                    if (c.BatchCheckpointBurstRemainingSec > 0.1f)
                        chkStr += $" · SAVING ({c.BatchCheckpointBurstRemainingSec:F1}s I/O)";
                    MsrImGuiWidgets.Badge(chkStr, MsrImGuiStyle.AccentCyan);
                }
                ImGui.SameLine();
                MsrImGuiWidgets.Badge(
                    expElig ? "EXPRESS +12% ELIGIBLE" : "EXPRESS BONUS MISSED",
                    expElig ? MsrImGuiStyle.StatusOk : MsrImGuiStyle.TextMuted);
                if (estEtaSec > c.BatchDeadlineRemainingSec)
                {
                    ImGui.SameLine();
                    MsrImGuiWidgets.Badge("ETA OVER DEADLINE", MsrImGuiStyle.StatusErr);
                }
                ImGui.Spacing();
            }
        }

        private static void DrawPendingChangeOrderBanner(MsrConsoleContext ctx, MsrActiveContract c, ref MsrTimedBanner feedback)
        {
            MsrChangeOrder ord = c.PendingOrder;
            if (ord == null) return;

            MsrNetworkSnapshot snap = ctx.Snapshot;
            Vector4 accent = ord.IsScaleUp ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.AccentCyan;
            int dispDeltaPay = Mathf.RoundToInt(ord.DeltaPayoutPerCycle * MsrDifficultyProfile.EffectivePayoutMult);
            string deltaSign = dispDeltaPay >= 0 ? "+" : "";
            string ordWindowTxt = ord.IsScaleUp
                ? "No Expiry — Approve when ready"
                : $"Auto-applies in {MsrConsoleFormatters.FormatTimeShort(Math.Max(0f, ord.ExpiresInSeconds))}";

            MsrTimedBanner localFeedback = feedback;
            MsrImGuiWidgets.FramedCard(
                $"PendingOrder_{c.ContractId}",
                MsrImGuiStyle.CardBg,
                accent,
                accent,
                4.5f,
                padR =>
                {
                    MsrImGuiWidgets.Badge(ord.IsScaleUp ? "SCALE-UP REQUEST" : "SCALE-DOWN NOTICE", accent);
                    ImGui.SameLine();
                    MsrImGuiWidgets.TextEllipsis(
                        MsrImGuiStyle.TextPrimary,
                        $"{ord.Reason}   ({deltaSign}{dispDeltaPay:N0} Cr/hr  ·  {ordWindowTxt})",
                        Mathf.Max(120f, ImGui.GetContentRegionAvail().x - padR));

                    ImGui.Spacing();

                    if (ord.IsScaleDown)
                    {
                        if (ctx.ControlButton($"Release Now##app_{c.ContractId}", MsrImGuiStyle.TonePrimary))
                        {
                            ctx.Motherboard.SendResolveChangeOrder(ctx.GetAnchorRackForGroupOps(), c.ContractId, ord.OrderId, approve: true);
                            localFeedback.Show($"Applied scale-down on '{c.Title}' — released unused capacity.", 5.0f, MsrImGuiStyle.AccentCyan);
                            ctx.RequestRefresh();
                        }
                    }
                    else
                    {
                        bool canApprove = MsrHypervisorEngine.CanApproveChangeOrder(snap, c, out string blockReason);
                        if (canApprove)
                        {
                            if (ctx.ControlButton($"Approve Expansion##app_{c.ContractId}", MsrImGuiStyle.ToneOk))
                            {
                                ctx.Motherboard.SendResolveChangeOrder(ctx.GetAnchorRackForGroupOps(), c.ContractId, ord.OrderId, approve: true);
                                localFeedback.Show($"Approved expansion on '{c.Title}'.", 5.0f, MsrImGuiStyle.StatusOk);
                                ctx.RequestRefresh();
                            }
                        }
                        else
                        {
                            MsrImGuiWidgets.ControlButton($"Approve (Insufficient HW)##appdis_{c.ContractId}", MsrImGuiStyle.ToneDark, disabled: true);
                        }

                        ImGui.SameLine();
                        if (ctx.ControlButton($"Decline##dec_{c.ContractId}", MsrImGuiStyle.ToneDark))
                        {
                            ctx.Motherboard.SendResolveChangeOrder(ctx.GetAnchorRackForGroupOps(), c.ContractId, ord.OrderId, approve: false);
                            localFeedback.Show($"Declined expansion on '{c.Title}'.", 5.0f);
                            ctx.RequestRefresh();
                        }

                        if (!canApprove)
                        {
                            ImGui.SameLine();
                            MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.StatusWarn, $"Blocked: {blockReason}", Mathf.Max(100f, ImGui.GetContentRegionAvail().x - padR));
                        }
                    }
                });
            feedback = localFeedback;
        }

        private void DrawPolicyAndQuickControlsRow(MsrConsoleContext ctx, MsrActiveContract c, ref MsrTimedBanner feedback)
        {
            float rowRightEdge = ImGui.GetCursorScreenPos().x + ImGui.GetContentRegionAvail().x;
            if (c.IsDedicatedGroup && c.Phase != MsrContractPhase.Terminating)
            {
                MsrImGuiWidgets.Badge("AUTONOMOUS", MsrImGuiStyle.AccentCyan);
                if (ImGui.IsItemHovered())
                    MsrImGuiWidgets.SetHoverHint("Dedicated Private Cloud tenant — dynamically spawns/drains VMs & scales SAN inside your leased Group floor.", MsrHintTone.Info, "DEDICATED");

                if (c.RequiresBlackBoxL2)
                {
                    ImGui.SameLine();
                    MsrImGuiWidgets.Badge("R&D LOCKED", MsrImGuiStyle.StatusWarn);
                    if (ImGui.IsItemHovered())
                        MsrImGuiWidgets.SetHoverHint("Air-gapped Black-Box defense lease prevents background R&D workloads on this Group.", MsrHintTone.Warn, "LOCK");
                }
                ImGui.SameLine();
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, "Tenant dynamically manages VMs & SAN inside leased floor.");
            }
            else if (c.CanScale && c.Phase != MsrContractPhase.Terminating)
            {
                bool aa = c.AutoApproveScaling;
                if (ImGui.Checkbox($"Auto-Approve Scaling##aa_{c.ContractId}", ref aa) && !ctx.ViewOnly && !ctx.GuardPreviewMutation("Auto-Approve Scaling"))
                {
                    ctx.Motherboard.SendSetAutoApprove(c.ContractId, aa);
                    feedback.Show(aa ? $"Auto-Approve enabled for '{c.Title}'." : $"Auto-Approve disabled for '{c.Title}'.", 5.0f);
                }
            }
            else if (c.StrictZeroThrottle)
            {
                MsrImGuiWidgets.Badge("ZERO THROTTLE", MsrImGuiStyle.StatusWarn);
                ImGui.SameLine();
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, "Any thermal throttling or CPU contention impacts SLA immediately.");
            }
            else
            {
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, $"Status: {c.HealthNote}");
            }

            MsrNetworkSnapshot contractSnap = FindSnapshotForContract(ctx, c);
            long scopeId = contractSnap != null ? contractSnap.ScopeId : (ctx?.Snapshot?.ScopeId ?? 0L);
            string openGrpLbl = $"Inspect Cluster '{c.GroupName}'##OpenGrp_{c.ContractId}";
            float btnW = MsrImGuiWidgets.MeasureButtonWidth(openGrpLbl) + 4f;

            MsrGroupSnapshot curGrp = contractSnap != null ? MsrConsoleContext.FindGroup(contractSnap, c.GroupName) : null;
            bool showInlineZpool = !ctx.ViewOnly && curGrp != null && curGrp.StorageCount > 0 &&
                                   (c.Phase == MsrContractPhase.Running || c.Phase == MsrContractPhase.Downloading);
            if (showInlineZpool)
            {
                float zpoolGroupW = ImGui.CalcTextSize("zpool:").x + 6f + 275f;
                if (rowRightEdge - btnW - 14f - (ImGui.GetItemRectMax().x + 12f) >= zpoolGroupW)
                    ImGui.SameLine(0f, 12f);
                else
                    ImGui.Spacing();

                MsrKit.CellAlignText();
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, "zpool:");
                ImGui.SameLine(0f, 5f);
                string curPref = c.PreferredStoragePool ?? string.Empty;
                if (MsrZpoolPicker.DrawZpoolCombo(
                        $"##ActConZpool_{c.ContractId}",
                        contractSnap,
                        curGrp,
                        ref curPref,
                        _zpoolScratch,
                        minWidth: 185f,
                        maxWidth: 310f))
                {
                    MsrRack12U anchor = ctx.GetAnchorRackForSnapshot(contractSnap);
                    MsrZpoolPicker.DispatchContractPoolChange(ctx, contractSnap, anchor, c, curPref, ref feedback);
                }
                if (ImGui.IsItemHovered())
                    MsrImGuiWidgets.SetHoverHint($"Select or live-migrate which OpenZFS Pool (zpool) inside '{c.GroupName}' hosts '{c.Title}'.", MsrHintTone.Info, "ZPOOL");
            }

            ImGui.SameLine();
            MsrImGuiWidgets.AlignRight(btnW, minGap: 8f);
            if (MsrImGuiWidgets.Button(openGrpLbl, MsrImGuiStyle.ToneDark))
                ctx.OpenCluster(c.GroupName, MsrVeNodeKind.ClusterRoot, scopeId);
        }

        private static void DrawContractFitScorecard(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot contractSnap,
            MsrActiveContract c)
        {
            if (c == null) return;
            long scopeId = contractSnap != null ? contractSnap.ScopeId : (ctx?.Snapshot?.ScopeId ?? 0L);

            bool anyClockCap = false;
            float worstContention = 0f;
            for (int i = 0; i < c.Vms.Count; i++)
            {
                MsrVmInstance vm = c.Vms[i];
                if (vm.IsCpuClockCapped || vm.IsGpuClockCapped) anyClockCap = true;
                if (vm.ContentionPct > worstContention) worstContention = vm.ContentionPct;
            }

            // Inspect backing storage shelf rack temperatures for SSD thermal wear visibility
            string poolDisp = !string.IsNullOrWhiteSpace(c.PreferredStoragePool)
                ? MsrStorageArrayMath.FormatPoolDisplayName(c.PreferredStoragePool)
                : MsrStorageArrayMath.DefaultPoolLabel;
            float worstStorTempC = 20f;
            if (contractSnap != null && c.VolumeExtents != null && c.VolumeExtents.Count > 0)
            {
                for (int ri = 0; ri < contractSnap.Racks.Count; ri++)
                {
                    MsrRackSnapshot rk = contractSnap.Racks[ri];
                    if (rk == null) continue;
                    for (int ui = 0; ui < rk.Units.Count; ui++)
                    {
                        MsrUnitSnapshot u = rk.Units[ui];
                        if (u == null || u.Kind != MsrUnitKind.Storage2U) continue;
                        for (int ei = 0; ei < c.VolumeExtents.Count; ei++)
                        {
                            if (c.VolumeExtents[ei].StorageRefId == u.ReferenceId)
                            {
                                if (string.IsNullOrWhiteSpace(c.PreferredStoragePool) && !string.IsNullOrEmpty(u.ArrayPoolName))
                                    poolDisp = MsrStorageArrayMath.FormatPoolDisplayName(u.ArrayPoolName);
                                if (rk.ChassisTempC > worstStorTempC)
                                    worstStorTempC = rk.ChassisTempC;
                                break;
                            }
                        }
                    }
                }
            }
            float thermalWearMult = MsrDiskWearService.ComputeThermalWearMultiplier(worstStorTempC);

            string activityLabel = MsrWorkloadDirector.GetLiveActivityLabel(c.Path, c.WorkloadPhase);
            string phaseBadge = MsrWorkloadDirector.GetZvolPhaseBadge(c.WorkloadPhase);
            Vector4 phaseCol = c.WorkloadPhase == MsrWorkloadPhase.ReadScan ? MsrImGuiStyle.GetTierVec(4)
                             : c.WorkloadPhase == MsrWorkloadPhase.QuietLull ? MsrImGuiStyle.TextSecondary
                             : MsrImGuiStyle.AccentCyan;

            MsrImGuiWidgets.BadgedSectionHeader(
                "CONTRACT FIT & LIVE WORKLOAD",
                activityLabel,
                phaseBadge,
                phaseCol,
                "Shows what this client's VMs are doing right now, how well your silicon and storage match the workload, and projected renewal standing.",
                MsrImGuiStyle.TextPrimary);
            ImGui.Spacing();

            ImGuiTableFlags tblFlags = ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.BordersOuter | ImGuiTableFlags.RowBg |
                                       ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.PadOuterX;
            if (ImGui.BeginTable($"##ContractFitTbl_{c.ContractId}", 3, tblFlags))
            {
                ImGui.TableSetupColumn("Dimension", ImGuiTableColumnFlags.WidthFixed, 138f);
                ImGui.TableSetupColumn("Live Fit Assessment", ImGuiTableColumnFlags.WidthStretch, 1.0f);
                ImGui.TableSetupColumn("Action", ImGuiTableColumnFlags.WidthFixed, 96f);

                float rH = Mathf.Ceil(MsrImGuiWidgets.LineHeight + 9f);

                // Row 1: Live Activity & R/W Profile
                ImGui.TableNextRow(ImGuiTableRowFlags.None, rH);
                ImGui.TableSetColumnIndex(0);
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, "Live Activity");
                ImGui.TableSetColumnIndex(1);
                MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextPrimary,
                    $"{activityLabel}  ·  SAN R {c.TotalLiveReadGBps:F1} / W {c.TotalLiveWriteGBps:F1} GB/s");
                ImGui.TableSetColumnIndex(2);
                MsrImGuiWidgets.TextColored(phaseCol, phaseBadge);

                // Row 2: Compute Fit
                string compTxt;
                Vector4 compCol;
                bool showCompJump = false;
                if (anyClockCap)
                {
                    compTxt = $"Clock-Capped: host GHz below T{c.Tier} ref (worst +{c.WorstVmDelayMs:F0} ms delay)";
                    compCol = MsrImGuiStyle.StatusWarn;
                    showCompJump = true;
                }
                else if (worstContention >= 10f)
                {
                    compTxt = $"CPU/GPU Overcommit Contention ({worstContention:F0}% ready-wait · +{c.WorstVmDelayMs:F0} ms)";
                    compCol = worstContention >= 25f ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.StatusWarn;
                    showCompJump = true;
                }
                else if (c.WorstVmDelayMs > 12f)
                {
                    compTxt = $"Scheduling Queue Delay (+{c.WorstVmDelayMs:F0} ms)";
                    compCol = MsrImGuiStyle.StatusWarn;
                    showCompJump = true;
                }
                else
                {
                    compTxt = $"T{c.Tier} Silicon Matched · {c.WorstVmDelayMs:F0} ms queue · 0% contention";
                    compCol = MsrImGuiStyle.StatusOk;
                }

                ImGui.TableNextRow(ImGuiTableRowFlags.None, rH);
                ImGui.TableSetColumnIndex(0);
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, "Compute Fit");
                ImGui.TableSetColumnIndex(1);
                MsrImGuiWidgets.TextEllipsis(compCol, compTxt);
                ImGui.TableSetColumnIndex(2);
                if (showCompJump && MsrImGuiWidgets.Button($"Compute ->##FitComp_{c.ContractId}", MsrImGuiStyle.ToneDark))
                    ctx.OpenCluster(c.GroupName, MsrVeNodeKind.ClusterNodes, scopeId);

                // Row 3: Storage & Thermal Wear Fit
                string storTxt;
                Vector4 storCol;
                bool showStorJump = false;
                if (c.WorstVmIoWaitFrac >= 0.02f)
                {
                    storTxt = $"SAN iowait stalling compute (-{c.WorstVmIoWaitFrac * 100f:F0}% · +{c.GroupSanIoDelayMs:F0} ms on '{poolDisp}')";
                    storCol = c.WorstVmIoWaitFrac >= 0.25f ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.StatusWarn;
                    showStorJump = true;
                }
                else if (worstStorTempC >= MsrRackThermalState.WarmTempC)
                {
                    storTxt = $"Warm Storage Rack ({worstStorTempC:F0}°C · {thermalWearMult:F1}x SSD wear on '{poolDisp}')";
                    storCol = worstStorTempC >= MsrRackThermalState.ThrottleTempC ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.StatusWarn;
                    showStorJump = true;
                }
                else
                {
                    storTxt = $"'{poolDisp}' · 0 ms iowait · {thermalWearMult:F1}x wear · {c.VolumeExtents.Count} VDEV{(c.VolumeExtents.Count == 1 ? "" : "s")}";
                    storCol = MsrImGuiStyle.StatusOk;
                }

                ImGui.TableNextRow(ImGuiTableRowFlags.None, rH);
                ImGui.TableSetColumnIndex(0);
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, "Storage & Wear");
                ImGui.TableSetColumnIndex(1);
                MsrImGuiWidgets.TextEllipsis(storCol, storTxt);
                ImGui.TableSetColumnIndex(2);
                if (showStorJump && MsrImGuiWidgets.Button($"Storage ->##FitStor_{c.ContractId}", MsrImGuiStyle.ToneDark))
                    ctx.OpenCluster(c.GroupName, MsrVeNodeKind.ClusterStorage, scopeId);

                // Row 4: Term Standing / Renewal Outlook (SLA) or Batch Deadline Fit
                ImGui.TableNextRow(ImGuiTableRowFlags.None, rH);
                ImGui.TableSetColumnIndex(0);
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary,
                    c.Mode == MsrWorkloadMode.SlaContinuous ? "Term Standing" : "Batch Pace");
                ImGui.TableSetColumnIndex(1);
                if (c.Mode == MsrWorkloadMode.SlaContinuous)
                {
                    float cleanRatio = c.TermCleanRatio;
                    float cleanPct = cleanRatio * 100f;
                    MsrWorkloadDirector.EvaluateRenewalStanding(cleanRatio, 1.0f, out _, out bool churnRisk, out float bonusPct);
                    string standTxt;
                    Vector4 standCol;
                    if (cleanRatio >= 0.95f)
                    {
                        standTxt = $"{cleanPct:F0}% Clean -> Loyalty Renewal (+{bonusPct:F0}% rate) & +20% faster upsells";
                        standCol = MsrImGuiStyle.StatusOk;
                    }
                    else if (cleanRatio >= 0.75f)
                    {
                        standTxt = $"{cleanPct:F0}% Clean -> Standard Spot Renewal (reach 95% for Loyalty bonus)";
                        standCol = MsrImGuiStyle.AccentCyan;
                    }
                    else if (!churnRisk)
                    {
                        standTxt = $"{cleanPct:F0}% Clean -> -10% Discounted Renewal risk & Scale-Up upsells paused";
                        standCol = MsrImGuiStyle.StatusWarn;
                    }
                    else
                    {
                        standTxt = $"{cleanPct:F0}% Clean -> Client Churn risk (client will decline renewal)";
                        standCol = MsrImGuiStyle.StatusErr;
                    }
                    MsrImGuiWidgets.TextEllipsis(standCol, standTxt);
                    ImGui.TableSetColumnIndex(2);
                    MsrImGuiWidgets.TextColored(standCol, $"{cleanPct:F0}%");
                }
                else
                {
                    Vector4 paceCol = c.LiveBatchSpeedRatio >= 0.92f ? MsrImGuiStyle.StatusOk
                                    : c.LiveBatchSpeedRatio >= 0.70f ? MsrImGuiStyle.StatusWarn
                                    : MsrImGuiStyle.StatusErr;
                    MsrImGuiWidgets.TextEllipsis(paceCol,
                        $"Batch Speed {c.LiveBatchSpeedRatio:F2}x · Deadline {MsrConsoleFormatters.FormatTimeShort(c.BatchDeadlineRemainingSec)} remaining");
                    ImGui.TableSetColumnIndex(2);
                    MsrImGuiWidgets.TextColored(paceCol, $"{c.LiveBatchSpeedRatio:F2}x");
                }

                ImGui.EndTable();
            }
        }

        private static void DrawLiveMeteredBillingSection(MsrActiveContract c, MsrMeteredBillBreakdown bill)
        {
            string rightBadge;
            Vector4 badgeCol;
            if (c.IsDeployingInitialCluster)
            {
                rightBadge = "BOOTING";
                badgeCol = MsrImGuiStyle.AccentCyan;
            }
            else if (c.IsSlaPayoutSuspended)
            {
                rightBadge = "0 CR/HR PAUSED";
                badgeCol = MsrImGuiStyle.StatusErr;
            }
            else
            {
                rightBadge = $"{bill.UsageIndex:F2}x USAGE";
                badgeCol = bill.UsageIndex >= 1.02f ? MsrImGuiStyle.StatusOk
                         : bill.UsageIndex < 0.70f ? MsrImGuiStyle.StatusWarn
                         : MsrImGuiStyle.AccentCyan;
            }

            float cycleAvgUsage = c.CyclePayableSeconds > 0.05f
                ? MsrMeteredBilling.ClampUsageIndex(c.CycleUsageIntegral / c.CyclePayableSeconds)
                : bill.UsageIndex;
            float cyclePayPct = c.CycleTimerSeconds > 0.25f
                ? Mathf.Clamp(c.CyclePayableSeconds / c.CycleTimerSeconds * 100f, 0f, 100f)
                : (bill.SlaFactor * 100f);
            float yieldPct = (bill.ReputationYieldMultiplier - 1f) * 100f;
            string billTip =
                "Hybrid Metered SLA Formula: 20% Fixed Reserved + 80% UsageIndex (clamped 0.25x–1.30x).\n" +
                $"Nominal Rate: +{bill.DisplayNominalCrHr:F0} Cr/hr · Locked Market {bill.LockedMarketMultiplier:F2}x · Standing Yield +{yieldPct:F0}% ({bill.ReputationYieldMultiplier:F2}x) = {bill.MarketRateMultiplier:F2}x eff\n" +
                $"SLA Factor {bill.SlaFactor * 100f:F0}% · Client Demand {bill.DemandUsageIndex:F2}x -> Delivered {bill.UsageIndex:F2}x ({bill.DeliveryEfficiency01 * 100f:F0}% eff)\n" +
                (bill.LostCrHrToBottlenecks >= 0.5f ? $"Revenue lost to live bottlenecks (iowait / queue / clock / WAN): -{bill.LostCrHrToBottlenecks:F1} Cr/hr\n" : string.Empty) +
                $"Current 60s Window Avg ({c.CycleTimerSeconds:F0}/60s): {cycleAvgUsage:F2}x usage · {cyclePayPct:F0}% effective SLA\n" +
                (c.IsDedicatedGroup
                    ? "Dedicated Lease: baselines use your contracted midpoint VM fleet & SAN so auto-scaling lifts pay during bursts."
                    : "Shared SLA: baselines scale with active VMs and diurnal expectation (0.85x mean for DAY/NIGHT).");

            string delivSub = bill.LostCrHrToBottlenecks >= 0.5f
                ? $"  ·  Demand {bill.DemandUsageIndex:F2}x -> {bill.UsageIndex:F2}x (-{bill.LostCrHrToBottlenecks:F0} Cr/hr lost)"
                : $"  ·  Demand {bill.DemandUsageIndex:F2}x ({bill.DeliveryEfficiency01 * 100f:F0}% delivered)";

            MsrImGuiWidgets.BadgedSectionHeader(
                "LIVE METERED BILLING (20% RESERVED + 80% USAGE)",
                $"Nom +{bill.DisplayNominalCrHr:F0} Cr/hr  ·  Lock {bill.LockedMarketMultiplier:F2}x  ·  Yield +{yieldPct:F0}%{delivSub}",
                rightBadge,
                badgeCol,
                billTip,
                MsrImGuiStyle.AccentOrange);
            ImGui.Spacing();

            bill.GetDisplayLinesTenths(
                out float lineReserved,
                out float lineCompute,
                out float lineGpu,
                out float lineSan,
                out float lineNetwork,
                out float totalTenths);

            ImGuiStylePtr st = ImGui.GetStyle();
            float shareColW = Mathf.Max(110f, ImGui.CalcTextSize("80% x 100%").x + st.CellPadding.x * 2f + 10f);
            float rateColW = Mathf.Max(105f, ImGui.CalcTextSize("+99,999.9 Cr/hr").x + st.CellPadding.x * 2f + 10f);
            ImGuiTableFlags tblFlags = ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.BordersOuter | ImGuiTableFlags.RowBg |
                                       ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.PadOuterX;

            if (ImGui.BeginTable($"##MeteredBillTbl_{c.ContractId}", 4, tblFlags))
            {
                ImGui.TableSetupColumn("Billing Line", ImGuiTableColumnFlags.WidthStretch, 0.95f);
                ImGui.TableSetupColumn("Formula / Share", ImGuiTableColumnFlags.WidthFixed, shareColW);
                ImGui.TableSetupColumn("Live vs Expected Baseline", ImGuiTableColumnFlags.WidthStretch, 1.75f);
                ImGui.TableSetupColumn("Live Rate", ImGuiTableColumnFlags.WidthFixed, rateColW);
                MsrKit.TableHeaders();

                float rH = Mathf.Ceil(MsrImGuiWidgets.LineHeight + 10f);

                void AddBillRow(string label, Vector4 lblCol, string shareTxt, string detailTxt, string detailTip, float valCrHr, Vector4 rateCol)
                {
                    ImGui.TableNextRow(ImGuiTableRowFlags.None, rH);
                    ImGui.TableSetColumnIndex(0);
                    MsrImGuiWidgets.TextColored(lblCol, label);
                    ImGui.TableSetColumnIndex(1);
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, shareTxt);
                    ImGui.TableSetColumnIndex(2);
                    string fullTip = string.IsNullOrEmpty(detailTip) ? null : $"{detailTxt} · {detailTip}";
                    string fitted = MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextSecondary, detailTxt, tooltipWhenTruncated: fullTip);
                    if (fitted == detailTxt && !string.IsNullOrEmpty(detailTip) && ImGui.IsItemHovered())
                        MsrImGuiWidgets.SetHoverHint(detailTip, MsrHintTone.Metric, "BILL");
                    ImGui.TableSetColumnIndex(3);
                    MsrImGuiWidgets.TextColored(rateCol, valCrHr > 0.001f ? $"+{valCrHr:F1} Cr/hr" : "0.0 Cr/hr");
                }

                Vector4 activeRateCol = bill.SlaFactor <= 0f ? MsrImGuiStyle.StatusErr
                                      : bill.SlaFactor < 0.999f ? MsrImGuiStyle.StatusWarn
                                      : MsrImGuiStyle.AccentOrange;

                AddBillRow(
                    "Reserved Capacity",
                    MsrImGuiStyle.TextPrimary,
                    "20% Fixed",
                    c.IsDedicatedGroup ? "Exclusive Group Lease retainer" : "Active VM & SAN reservation retainer",
                    null,
                    lineReserved,
                    activeRateCol);

                float compSharePct = (bill.NormCpuWeight + bill.NormRamWeight) * 100f;
                string compDetail = $"CPU {MsrHardwareSpecs.FormatCpuFreqMhz(bill.ActualCpuMhz)}/{MsrHardwareSpecs.FormatCpuFreqMhz(bill.ExpectedCpuMhz)} ({bill.CpuRatio:F2}x) · RAM {bill.ActualRamGb:F0}/{bill.ExpectedRamGb:F0} GB ({bill.RamRatio:F2}x)";
                AddBillRow(
                    "Compute (vCPU + vRAM)",
                    MsrImGuiStyle.UnitCompute,
                    $"80% x {compSharePct:F0}%",
                    compDetail,
                    $"vCPU weight {bill.NormCpuWeight * 100f:F0}% ({bill.CpuRatio:F2}x) + vRAM weight {bill.NormRamWeight * 100f:F0}% ({bill.RamRatio:F2}x)",
                    lineCompute,
                    activeRateCol);

                if (bill.HasGpu)
                {
                    string gpuDetail = $"{MsrHardwareSpecs.FormatCpuFreqMhz(bill.ActualGpuMhz)} / {MsrHardwareSpecs.FormatCpuFreqMhz(bill.ExpectedGpuMhz)} ({bill.GpuRatio:F2}x)";
                    AddBillRow(
                        "GPU Accelerators",
                        MsrImGuiStyle.AccentOrange,
                        $"80% x {bill.NormGpuWeight * 100f:F0}%",
                        gpuDetail,
                        $"Live delivered GPU GHz vs expected tier-anchored baseline ({bill.GpuRatio:F2}x)",
                        lineGpu,
                        activeRateCol);
                }

                string sanDetail = $"70% {bill.ActualSanTb:F1}/{bill.ExpectedSanTb:F1} TB + 30% {bill.ActualSanIoGbps:F1}/{bill.ExpectedSanIoGbps:F1} GB/s ({bill.SanRatio:F2}x)";
                AddBillRow(
                    "SAN Storage & I/O",
                    MsrImGuiStyle.UnitStorage,
                    $"80% x {bill.NormSanWeight * 100f:F0}%",
                    sanDetail,
                    $"Internal SAN blend: 70% Stored TB ({bill.ActualSanTb:F2}/{bill.ExpectedSanTb:F2} TB) + 30% Live I/O ({bill.ActualSanIoGbps:F2}/{bill.ExpectedSanIoGbps:F2} GB/s)",
                    lineSan,
                    activeRateCol);

                string netDetail = $"WAN {bill.ActualWanGbps:F2} / {bill.ExpectedWanGbps:F2} Gbps ({bill.WanRatio:F2}x)";
                AddBillRow(
                    "Network (vNIC WAN)",
                    MsrImGuiStyle.UnitNetwork,
                    $"80% x {bill.NormWanWeight * 100f:F0}%",
                    netDetail,
                    $"Live WAN throughput vs expected baseline ({bill.WanRatio:F2}x)",
                    lineNetwork,
                    activeRateCol);

                string clampNote = Math.Abs(bill.UsageIndex - bill.RawUsageIndex) > 0.005f
                    ? $" (clamped from {bill.RawUsageIndex:F2}x)"
                    : string.Empty;
                string cycleSlaNote = cyclePayPct < 99.5f ? $" ({cyclePayPct:F0}% SLA)" : string.Empty;
                string lullNote = (bill.DeliveryEfficiency01 >= 0.99f && bill.UsageIndex < 0.85f) ? " · Client lull (100% delivered)" : string.Empty;
                AddBillRow(
                    "Total Live Rate",
                    MsrImGuiStyle.TextPrimary,
                    $"SLA {bill.SlaFactor * 100f:F0}%",
                    $"Usage {bill.UsageIndex:F2}x{clampNote} · Cycle avg {cycleAvgUsage:F2}x{cycleSlaNote}{lullNote}",
                    null,
                    totalTenths,
                    bill.SlaFactor <= 0f ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.StatusOk);

                if (bill.LostCrHrToBottlenecks >= 0.5f || bill.DeliveryEfficiency01 < 0.985f)
                {
                    ImGui.TableNextRow(ImGuiTableRowFlags.None, rH);
                    ImGui.TableSetColumnIndex(0);
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.StatusWarn, "Bottleneck Loss");
                    ImGui.TableSetColumnIndex(1);
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.StatusWarn, $"{bill.DeliveryEfficiency01 * 100f:F0}% eff");
                    ImGui.TableSetColumnIndex(2);
                    MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.StatusWarn,
                        $"Client demanded {bill.DemandUsageIndex:F2}x vs {bill.UsageIndex:F2}x delivered (iowait / queue / clock / WAN)");
                    ImGui.TableSetColumnIndex(3);
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.StatusErr, $"-{bill.LostCrHrToBottlenecks:F1} Cr/hr");
                }

                ImGui.EndTable();
            }
        }

        private void CollectMigrationTargets(MsrConsoleContext ctx, long srcScopeId, MsrActiveContract c)
        {
            _migTargets.Clear();
            if (ctx?.Snapshot != null)
                AppendMigrationTargetsFromSnapshot(ctx.Snapshot, srcScopeId, c);

            if (ctx != null)
            {
                for (int i = 0; i < ctx.LinkedSites.Count; i++)
                {
                    MsrLinkedSiteSnapshot ls = ctx.LinkedSites[i];
                    if (ls.IsUp && ls.Snapshot != null)
                        AppendMigrationTargetsFromSnapshot(ls.Snapshot, srcScopeId, c);
                }
            }
        }

        private void AppendMigrationTargetsFromSnapshot(MsrNetworkSnapshot snap, long srcScopeId, MsrActiveContract c)
        {
            if (snap == null) return;
            for (int g = 0; g < snap.Groups.Count; g++)
            {
                MsrGroupSnapshot grp = snap.Groups[g];
                // Always include the contract's current cluster too so operators can live re-tag its Site VLAN
                // or jump directly to Site VLAN management without leaving the contract.
                _migTargets.Add(new MigTargetOption
                {
                    Snap = snap,
                    Group = grp,
                    SiteName = snap.NetworkName
                });
            }
        }

        private void InitMigratePopupForContract(MsrActiveContract c, long srcScopeId)
        {
            if (_migTargets.Count == 0) return;

            bool validCurrent = _migPopContractId == c.ContractId;
            if (validCurrent)
            {
                bool found = false;
                for (int i = 0; i < _migTargets.Count; i++)
                {
                    if (_migTargets[i].Snap.ScopeId == _migDestScopeId &&
                        string.Equals(_migTargets[i].Group.GroupName, _migDestCluster, StringComparison.OrdinalIgnoreCase))
                    {
                        found = true;
                        break;
                    }
                }
                if (!found) validCurrent = false;
            }

            if (!validCurrent)
            {
                _migPopContractId = c.ContractId;
                _migDestScopeId = _migTargets[0].Snap.ScopeId;
                _migDestCluster = _migTargets[0].Group.GroupName;
                _migDestVlanId = c.VlanId <= 1 ? 1 : c.VlanId;
                bool initSameCluster = _migDestScopeId == srcScopeId &&
                                       string.Equals(_migDestCluster, c.GroupName, StringComparison.OrdinalIgnoreCase);
                _migDestPool = initSameCluster
                    ? (c.PreferredStoragePool ?? string.Empty)
                    : string.Empty;

                MsrSiteNetworkConfig siteCfg = MsrHypervisorEngine.FindSiteNetworkConfig(_migDestScopeId);
                if (siteCfg == null || siteCfg.FindVlan(_migDestVlanId) == null)
                    _migDestVlanId = 1;
            }
        }

        private void DrawLiveMigratePopup(
            MsrConsoleContext ctx,
            string popId,
            MsrNetworkSnapshot srcSnap,
            MsrActiveContract c,
            ref MsrTimedBanner feedback)
        {
            if (!ImGui.BeginPopup(popId)) return;

            if (_migTargets.Count == 0)
            {
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "No destination clusters or alternate Site VLANs available.");
                ImGui.EndPopup();
                return;
            }

            MigTargetOption selOpt = _migTargets[0];
            for (int i = 0; i < _migTargets.Count; i++)
            {
                if (_migTargets[i].Snap.ScopeId == _migDestScopeId &&
                    string.Equals(_migTargets[i].Group.GroupName, _migDestCluster, StringComparison.OrdinalIgnoreCase))
                {
                    selOpt = _migTargets[i];
                    break;
                }
            }

            MsrNetworkSnapshot dstSnap = selOpt.Snap;
            string dstCluster = selOpt.Group.GroupName;
            float payloadGb = c.ComputeMigrationPayloadGb();
            bool crossSite = srcSnap != null && dstSnap != null && srcSnap.ScopeId != dstSnap.ScopeId;
            bool sameCluster = srcSnap != null && dstSnap != null &&
                               srcSnap.ScopeId == dstSnap.ScopeId &&
                               string.Equals(dstCluster, c.GroupName, StringComparison.OrdinalIgnoreCase);

            MsrImGuiWidgets.TextColored(
                MsrImGuiStyle.AccentOrange,
                sameCluster
                    ? $"LIVE RE-TAG / MIGRATE '{c.Title}'"
                    : $"LIVE MIGRATE '{c.Title}' ({payloadGb:F1} GB)");
            ImGui.Separator();
            ImGui.Spacing();

            // 1. Dest Site & Cluster Combo
            MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, "Destination:");
            ImGui.SameLine();
            string destPrev = sameCluster
                ? $"{dstCluster} (Same Cluster — Re-Tag VLAN)"
                : (ctx.HasUpLinkedSites || crossSite ? $"{selOpt.SiteName} · {dstCluster}" : dstCluster);
            if (MsrImGuiWidgets.BeginAutoCombo("##MigDestClus", destPrev, minWidth: 250f, maxWidth: 380f))
            {
                for (int i = 0; i < _migTargets.Count; i++)
                {
                    MigTargetOption opt = _migTargets[i];
                    bool optSame = srcSnap != null && opt.Snap.ScopeId == srcSnap.ScopeId &&
                                   string.Equals(opt.Group.GroupName, c.GroupName, StringComparison.OrdinalIgnoreCase);
                    string siteTag = ctx.HasUpLinkedSites ? $"[{opt.SiteName}] " : string.Empty;
                    string optLbl;
                    if (optSame)
                    {
                        optLbl = $"{siteTag}{opt.Group.GroupName}  (Same Cluster — Instant VLAN Re-Tag)##mt_{i}";
                    }
                    else
                    {
                        bool canOpt = MsrHypervisorEngine.CanMigrateContractTo(
                            srcSnap, opt.Snap, c, opt.Group.GroupName, _migDestVlanId, autoCreateIsolatedVlan: false, out string optReason);
                        float est = EstimateMigrationSeconds(srcSnap, opt.Snap, c, opt.Group.GroupName, _migDestVlanId);
                        optLbl = canOpt
                            ? $"{siteTag}{opt.Group.GroupName}  (READY · ~{MsrConsoleFormatters.FormatTimeShort(est)})##mt_{i}"
                            : $"{siteTag}{opt.Group.GroupName}  [{optReason}]##mt_{i}";
                    }
                    bool isSel = opt.Snap.ScopeId == dstSnap.ScopeId &&
                                 string.Equals(opt.Group.GroupName, dstCluster, StringComparison.OrdinalIgnoreCase);
                    if (ImGui.Selectable(optLbl, isSel))
                    {
                        _migDestScopeId = opt.Snap.ScopeId;
                        _migDestCluster = opt.Group.GroupName;
                        selOpt = opt;
                        dstSnap = opt.Snap;
                        dstCluster = opt.Group.GroupName;
                        sameCluster = optSame;
                        crossSite = srcSnap != null && dstSnap != null && srcSnap.ScopeId != dstSnap.ScopeId;
                        _migDestPool = optSame ? (c.PreferredStoragePool ?? string.Empty) : string.Empty;
                        MsrSiteNetworkConfig pickedSiteCfg = MsrHypervisorEngine.FindSiteNetworkConfig(dstSnap.ScopeId);
                        if (pickedSiteCfg == null || pickedSiteCfg.FindVlan(_migDestVlanId) == null)
                            _migDestVlanId = 1;
                    }
                }
                ImGui.EndCombo();
            }

            // 2. Dest Site VLAN Combo
            MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, "Site VLAN:");
            ImGui.SameLine();
            MsrSiteNetworkConfig dstSiteCfg = MsrHypervisorEngine.FindSiteNetworkConfig(dstSnap.ScopeId);
            MsrVlanConfig curV = dstSiteCfg != null ? dstSiteCfg.GetVlan(_migDestVlanId) : MsrVlanConfig.CreateDefault();
            string vlanPrev = $"VLAN {curV.VlanId} ({curV.Name})";
            if (MsrImGuiWidgets.BeginAutoCombo("##MigDestVlan", vlanPrev, minWidth: 250f, maxWidth: 380f))
            {
                List<MsrVlanConfig> vlans = dstSiteCfg != null && dstSiteCfg.Vlans.Count > 0 ? dstSiteCfg.Vlans : null;
                int vCount = vlans != null ? vlans.Count : 1;
                for (int vi = 0; vi < vCount; vi++)
                {
                    MsrVlanConfig v = vlans != null ? vlans[vi] : MsrVlanConfig.CreateDefault();
                    if (v == null) continue;
                    string iso = v.TenancyMode == MsrVlanTenancyMode.SingleClientIsolated ? "Isolated" : "Shared";
                    string lbl = $"VLAN {v.VlanId} · {v.Name} [{MsrVeVlansView.FormatRoutingCompact(v.RoutingMode)} · {iso} · {v.WanQosCapPct}% WAN]##mv_{v.VlanId}";
                    if (ImGui.Selectable(lbl, v.VlanId == _migDestVlanId))
                        _migDestVlanId = v.VlanId;
                }
                ImGui.EndCombo();
            }
            ImGui.SameLine();
            if (MsrImGuiWidgets.Button("Manage VLANs ->##MigOpenVlans", MsrImGuiStyle.ToneDark))
            {
                ImGui.CloseCurrentPopup();
                ctx.OpenSiteNetwork(dstSnap.ScopeId, MsrSiteNetworkSubTab.VlansAndTraffic);
                ImGui.EndPopup();
                return;
            }

            // 3. Dest OpenZFS Storage Pool (zpool) Combo
            MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, "Target zpool:");
            ImGui.SameLine();
            MsrZpoolPicker.DrawZpoolCombo(
                "##MigDestZpool",
                dstSnap,
                selOpt.Group,
                ref _migDestPool,
                _zpoolScratch,
                minWidth: 250f,
                maxWidth: 380f);

            // 4. Tunnel / Validation & ETA Summary
            bool ready = MsrHypervisorEngine.CanMigrateContractTo(
                srcSnap, dstSnap, c, dstCluster, _migDestVlanId, autoCreateIsolatedVlan: false, out string blockReason, _migDestPool);
            float estSec = sameCluster ? 0f : EstimateMigrationSeconds(srcSnap, dstSnap, c, dstCluster, _migDestVlanId);
            bool poolChangedInSame = sameCluster &&
                                     !string.Equals(
                                         MsrStorageArrayMath.NormalizePreferredPoolStored(c.PreferredStoragePool),
                                         MsrStorageArrayMath.NormalizePreferredPoolStored(_migDestPool),
                                         StringComparison.OrdinalIgnoreCase);

            ImGui.Spacing();
            if (sameCluster)
            {
                string sameDesc = poolChangedInSame
                    ? $"Instant VLAN {_migDestVlanId} Re-Tag + Live ZVOL Move -> {MsrStorageArrayMath.FormatPreferredPoolDisplayName(_migDestPool)}"
                    : $"Instant Virtual Switch Re-Tag -> Site VLAN {_migDestVlanId} (zero SAN copy or downtime)";
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.AccentCyan, sameDesc);
            }
            else if (crossSite)
            {
                float wanPipeGbps = Math.Min(srcSnap.TotalWanBandwidthGbps, dstSnap.TotalWanBandwidthGbps);
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.AccentCyan,
                    $"Cross-Site Tunnel: {srcSnap.NetworkName} -> {dstSnap.NetworkName} (WAN pipe {wanPipeGbps:F1}G · Est. {MsrConsoleFormatters.FormatTimeShort(estSec)})");
            }
            else
            {
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary,
                    $"Local LAN/ZFS Mirror: Est. {MsrConsoleFormatters.FormatTimeShort(estSec)}");
            }

            if (!ready)
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.StatusErr, $"Blocked: {blockReason}");

            ImGui.Spacing();
            string goLbl = sameCluster
                ? (poolChangedInSame ? "Apply VLAN & zpool##MigGo" : "Apply VLAN Re-Tag##MigGo")
                : "Start Live Migration##MigGo";
            if (ctx.ControlButton(goLbl, MsrImGuiStyle.ToneOrange, !ready))
            {
                MsrRack12U anchor = ctx.GetAnchorRackForSnapshot(srcSnap);
                string poolNote = !string.IsNullOrEmpty(_migDestPool)
                    ? $" · {MsrStorageArrayMath.FormatPreferredPoolDisplayName(_migDestPool)}"
                    : string.Empty;
                if (ctx.Motherboard != null && !MsrUiRuntime.IsPreviewMode)
                {
                    ctx.Motherboard.SendMigrateContract(anchor, c.ContractId, dstSnap.ScopeId, dstCluster, _migDestVlanId, autoCreateIsolatedVlan: false, _migDestPool);
                }
                else
                {
                    MsrHypervisorEngine.StartContractMigration(srcSnap, dstSnap, c.ContractId, dstCluster, _migDestVlanId, autoCreateIsolatedVlan: false, out _, _migDestPool);
                }
                string dstLabel = crossSite ? $"{dstSnap.NetworkName} · {dstCluster}" : dstCluster;
                feedback.Show(
                    sameCluster
                        ? $"Updated '{c.Title}' -> Site VLAN {_migDestVlanId}{poolNote}."
                        : $"Started Live Migration of '{c.Title}' -> '{dstLabel}' (VLAN {_migDestVlanId}{poolNote}).",
                    5.0f, MsrImGuiStyle.AccentOrange);
                ImGui.CloseCurrentPopup();
                ctx.RequestRefresh();
            }
            ImGui.SameLine();
            if (MsrImGuiWidgets.Button("Close##MigClose", MsrImGuiStyle.ToneDark))
                ImGui.CloseCurrentPopup();

            ImGui.EndPopup();
        }

        private static MsrNetworkSnapshot FindSnapshotForContract(MsrConsoleContext ctx, MsrActiveContract c)
        {
            if (ctx == null || c == null) return ctx?.Snapshot;
            if (c.AnchorRackRefId != 0L)
            {
                if (SnapshotContainsRack(ctx.Snapshot, c.AnchorRackRefId))
                    return ctx.Snapshot;
                for (int i = 0; i < ctx.LinkedSites.Count; i++)
                {
                    MsrLinkedSiteSnapshot ls = ctx.LinkedSites[i];
                    if (ls.Snapshot != null && SnapshotContainsRack(ls.Snapshot, c.AnchorRackRefId))
                        return ls.Snapshot;
                }
            }
            return ctx.Snapshot;
        }

        private static bool SnapshotContainsRack(MsrNetworkSnapshot snap, long rackRefId)
        {
            if (snap == null || rackRefId == 0L) return false;
            for (int i = 0; i < snap.Racks.Count; i++)
            {
                if (snap.Racks[i].ReferenceId == rackRefId) return true;
            }
            return false;
        }

        private static float EstimateMigrationSeconds(
            MsrNetworkSnapshot srcSnap,
            MsrNetworkSnapshot dstSnap,
            MsrActiveContract c,
            string dstGroup,
            int dstVlanId)
        {
            if (srcSnap == null || dstSnap == null || c == null) return 0f;
            float payloadGb = c.ComputeMigrationPayloadGb();
            MsrGroupSnapshot src = MsrConsoleContext.FindGroup(srcSnap, c.GroupName);
            MsrGroupSnapshot dst = MsrConsoleContext.FindGroup(dstSnap, dstGroup);
            float srcSan = src != null ? src.OnlineStorageThroughputGbps : 0f;
            float dstSan = dst != null ? dst.OnlineStorageThroughputGbps : 0f;
            float lanGBps = Math.Min(srcSnap.TotalLanFabricGbps, dstSnap.TotalLanFabricGbps) / 8f;

            float rate = Math.Min(lanGBps, Math.Min(srcSan, dstSan));
            if (srcSnap.ScopeId != dstSnap.ScopeId)
            {
                float wanGbps = Math.Min(srcSnap.TotalWanBandwidthGbps, dstSnap.TotalWanBandwidthGbps);
                MsrVlanConfig v = MsrHypervisorEngine.GetSiteVlan(dstSnap.ScopeId, dstVlanId);
                if (v != null && v.WanQosCapPct < 100)
                    wanGbps *= v.WanQosCapPct / 100f;
                rate = Math.Min(rate, wanGbps / 8f);
            }
            return rate > 0.01f ? payloadGb / rate : 0f;
        }
    }
}
