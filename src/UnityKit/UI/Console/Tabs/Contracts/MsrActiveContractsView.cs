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
        private int _selectedContractId;
        private bool _selectNewestOnNextDraw;
        private bool _alertsOnlyFilter;
        private string _searchFilter = string.Empty;
        private MsrInlineConfirmState _confirmCancel;
        private readonly List<MsrActiveContract> _sortedBuffer = new List<MsrActiveContract>();

        public void Reset()
        {
            _selectedContractId = 0;
            _selectNewestOnNextDraw = false;
            _alertsOnlyFilter = false;
            _searchFilter = string.Empty;
            _confirmCancel.Clear();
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
                    "No Active Contracts on this Data Cable network",
                    "Assign your 2U Compute & 2U Storage Servers into a Server Group, install a LAN Switch + WAN Uplink Module, and accept an offer from Available Offers to download and spawn your first VMs.",
                    MsrImGuiStyle.AccentOrange,
                    badgeText: "READY",
                    drawFooter: () =>
                    {
                        if (MsrImGuiWidgets.Button("Browse Available Offers##EmptyToOffers", MsrImGuiStyle.ToneOrange))
                            ctx.ContractsSubTab = MsrContractsSubTab.Offers;
                        ImGui.SameLine();
                        if (MsrImGuiWidgets.Button("Manage Server Groups##EmptyToGroups", MsrImGuiStyle.TonePrimary))
                            ctx.SwitchTab(MsrConsoleTabId.Groups);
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
                        if (MsrImGuiWidgets.Button($"All ({contracts.Count})##ac_all", !_alertsOnlyFilter ? MsrImGuiStyle.TonePrimary : MsrImGuiStyle.ToneDark, minWidth: halfW))
                            _alertsOnlyFilter = false;
                        ImGui.SameLine();
                        if (MsrImGuiWidgets.Button($"Alerts ({alertCount})##ac_alrt", _alertsOnlyFilter ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.ToneDark, minWidth: halfW))
                            _alertsOnlyFilter = true;
                        ImGui.Spacing();
                    }

                    if (contracts.Count >= 5)
                    {
                        MsrImGuiWidgets.SearchInput("ActiveContractSearch", ref _searchFilter, "Filter title, client, group...", width: ImGui.GetContentRegionAvail().x);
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
            for (int i = 0; i < c.Vms.Count; i++)
            {
                if (c.Vms[i].Status == MsrVmStatus.Offline || c.Vms[i].Status == MsrVmStatus.Degraded)
                    return 4;
            }
            if (c.IsInOffboardNotice) return 5;
            if (c.Phase == MsrContractPhase.Migrating || c.Phase == MsrContractPhase.Terminating) return 6;
            if (c.Phase == MsrContractPhase.Downloading || c.Phase == MsrContractPhase.Uploading) return 7;
            return 8;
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
            int dispPay = Math.Max(1, Mathf.RoundToInt(c.CurrentPayoutPerCycle * MsrConfig.ContractPayoutMultiplier));

            string rightTag;
            Vector4 rightCol;
            if (c.PendingOrder != null)
            {
                rightTag = c.PendingOrder.IsScaleUp ? "!SCALE UP" : "!SCALE DN";
                rightCol = c.PendingOrder.IsScaleUp ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.AccentCyan;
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
                        c, MsrConfig.ContractPayoutMultiplier, MsrHypervisorEngine.MarketRateMultiplier);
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
            string stateSnippet = c.Mode == MsrWorkloadMode.SlaContinuous
                ? $"SLA {c.SlaHealth:F0}%"
                : $"Batch {c.BatchFraction * 100f:F0}%";
            string sub = $"T{c.Tier} {sizeShort} · {diurTxt}  ·  {c.GroupName}  ·  {c.RunningVmCount}/{c.Vms.Count} VM  ·  {stateSnippet}";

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

            Vector4? borderTint = (c.PendingOrder != null && !selected) ? (Vector4?)MsrImGuiStyle.StatusWarn : null;

            return MsrImGuiWidgets.SelectableCard(
                $"active_con_{c.ContractId}",
                c.Title,
                sub,
                phCol,
                selected,
                rightTag: rightTag,
                rightTagColor: rightCol,
                drawHoverTooltip: () => MsrImGuiWidgets.ShowTooltip($"{c.Title} — {c.ClientName}\nStatus: {phTxt}\n{c.HealthNote}"),
                borderColor: borderTint,
                progressFrac: barFrac,
                progressColor: barCol);
        }

        private void DrawContractInspector(MsrConsoleContext ctx, MsrActiveContract c, ref MsrTimedBanner feedback)
        {
            MsrNetworkSnapshot snap = ctx.Snapshot;
            (string phTxt, Vector4 phCol) = MsrConsoleFormatters.GetContractPhaseBadge(c);
            string pathShort = MsrContractGenerator.GetPathShortName(c.Path);
            string sizeFull = MsrContractGenerator.GetContractSizeFull(c.Size);
            int dispPayout = Math.Max(1, Mathf.RoundToInt(c.CurrentPayoutPerCycle * MsrConfig.ContractPayoutMultiplier));
            MsrHypervisorEngine.ComputeActiveBreachPenalty(c, out int breachFine, out int breachRep);

            // =================================================================
            // 1. HEADER & ACTION CLUSTER
            // =================================================================
            DrawInspectorHeader(ctx, c, phTxt, phCol, pathShort, sizeFull, breachFine, breachRep, ref feedback);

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
                string healthSub = c.IsDedicatedFloorBreached ? "DEDICATED FLOOR BREACHED!"
                                 : c.IsDeployingInitialCluster ? "Deploying initial cluster (0 Cr/hr until live)"
                                 : c.SlaFaultSeverity == MsrSlaFaultSeverity.SevereFault ? "SEVERE FAULT — 0 Cr/hr · draining SLA"
                                 : c.SlaHealth < MsrHypervisorEngine.SlaPayoutMinHealth ? "Payout paused (< 80% SLA — recovering)"
                                 : c.SlaFaultSeverity == MsrSlaFaultSeverity.MildTrouble ? "Mild trouble (85% floor · partial metered pay)"
                                 : c.IsInOffboardNotice ? $"Notice: {MsrConsoleFormatters.FormatTimeShort(c.OffboardNoticeRemainingSec)} left"
                                 : "Full metered pay active";
                Vector4 healthAcc = c.SlaHealth < 50f || c.IsDedicatedFloorBreached || c.SlaFaultSeverity == MsrSlaFaultSeverity.SevereFault ? MsrImGuiStyle.StatusErr
                                  : c.IsSlaPayoutSuspended || c.SlaFaultSeverity == MsrSlaFaultSeverity.MildTrouble || c.SlaHealth < 95f ? MsrImGuiStyle.StatusWarn
                                  : MsrImGuiStyle.StatusOk;
                kpiHealth = new MsrKpiItem("SLA HEALTH", $"{c.SlaHealth:F0}%", healthSub, healthAcc);
            }
            else
            {
                string batchVal = c.Phase == MsrContractPhase.Uploading ? $"Upload {c.TransferFraction * 100f:F0}%"
                                : c.Phase == MsrContractPhase.Downloading ? $"DL {c.TransferFraction * 100f:F0}%"
                                : $"{c.BatchFraction * 100f:F0}%";
                kpiHealth = new MsrKpiItem("BATCH PROGRESS", batchVal,
                    $"Deadline {MsrConsoleFormatters.FormatTimeShort(c.BatchDeadlineRemainingSec)} left",
                    c.BatchDeadlineRemainingSec < 60f ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.UnitCompute);
            }

            string payVal, paySub;
            Vector4 payAcc;
            if (c.Mode == MsrWorkloadMode.SlaContinuous)
            {
                int livePayInt = MsrMeteredBilling.GetDisplayLiveSlaRateInt(
                    c, MsrConfig.ContractPayoutMultiplier, MsrHypervisorEngine.MarketRateMultiplier);
                payVal = c.Phase == MsrContractPhase.Downloading ? $"+{dispPayout:N0} Cr/hr nom"
                       : c.IsDeployingInitialCluster ? "Booting (0 Cr/hr)"
                       : c.IsSlaPayoutSuspended ? "0 Cr/hr (Paused)"
                       : $"+{livePayInt:N0} Cr/hr live";
                paySub = c.Phase == MsrContractPhase.Downloading
                    ? $"Breach fine -{breachFine:N0} Cr"
                    : $"Nom +{dispPayout:N0}/hr ({bill.UsageIndex:F2}x) · Earned {c.TotalEarnedCredits:N0} Cr";
                payAcc = c.IsSlaPayoutSuspended ? MsrImGuiStyle.StatusErr
                       : c.SlaFaultSeverity == MsrSlaFaultSeverity.MildTrouble ? MsrImGuiStyle.StatusWarn
                       : MsrImGuiStyle.AccentOrange;
            }
            else
            {
                payVal = $"{dispPayout:N0} Cr Reward";
                paySub = $"Miss Fine -{breachFine:N0} Cr / -{breachRep} Rep";
                payAcc = MsrImGuiStyle.AccentOrange;
            }

            string vmSub = c.IsDedicatedGroup
                ? $"Autonomous {c.MinVms}–{c.MaxVms} VMs"
                : c.CanScale
                    ? $"Scalable {c.MinVms}–{c.MaxVms} VMs"
                    : "Fixed fleet size";
            Vector4 vmAcc = c.RunningVmCount < c.ActiveVmCount ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.UnitCompute;

            string fpVal = $"{c.TotalCpuCores} vCPU · {MsrHardwareSpecs.FormatCapacityGb(c.TotalRamGb)}";
            string gpuPart = c.TotalGpuTflops > 0.01f ? $"{c.TotalGpuTflops:F0} TF ({c.TotalGpuVramGb}G) · " : string.Empty;
            string fpSub = $"{gpuPart}{MsrHardwareSpecs.FormatStorageTb(c.TotalStorageTb)} · {c.TotalStorageIoGbps:F1} GB/s · {c.TotalWanGbps:F1}G WAN";

            MsrImGuiWidgets.KpiStrip(
                kpiHealth,
                new MsrKpiItem("REVENUE & RISK", payVal, paySub, payAcc),
                new MsrKpiItem("VM FLEET", $"{c.RunningVmCount} / {c.Vms.Count} Online", vmSub, vmAcc),
                new MsrKpiItem("LIVE FOOTPRINT", fpVal, fpSub, MsrImGuiStyle.AccentCyan));

            ImGui.Spacing();

            // =================================================================
            // 3. LIVE TRANSFER / NOTICE / BATCH PROGRESS BAR (WHEN ACTIVE)
            // =================================================================
            DrawPhaseProgressBar(c);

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
                        MsrImGuiWidgets.Badge(c.IsDedicatedFloorBreached ? "FLOOR FAULT" : "DIAGNOSTIC", diagCol);
                        ImGui.SameLine();
                        MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextPrimary, c.HealthNote, Mathf.Max(120f, ImGui.GetContentRegionAvail().x - padR));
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
                $"VM hostname prefix '{c.VmPrefix}'. Click any physical host server link below to inspect it in Racks & Servers.",
                MsrImGuiStyle.TextPrimary);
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
                MsrVmTableView.DrawContractVmTable(ctx, $"##ContractVmsTbl_{c.ContractId}", c.Vms);
            }
        }

        private void DrawInspectorHeader(
            MsrConsoleContext ctx,
            MsrActiveContract c,
            string phTxt,
            Vector4 phCol,
            string pathShort,
            string sizeFull,
            int breachFine,
            int breachRep,
            ref MsrTimedBanner feedback)
        {
            MsrNetworkSnapshot snap = ctx.Snapshot;
            float sp = ImGui.GetStyle().ItemSpacing.x;

            // Compute right-aligned action cluster width first
            bool isTerminating = c.Phase == MsrContractPhase.Terminating;
            bool isLongTermActive = c.Mode == MsrWorkloadMode.SlaContinuous &&
                                    (c.Phase == MsrContractPhase.Running || c.Phase == MsrContractPhase.Migrating);
            bool isActiveBatch = c.Mode == MsrWorkloadMode.BatchJob &&
                                 (c.Phase == MsrContractPhase.Running ||
                                  c.Phase == MsrContractPhase.Migrating ||
                                  c.Phase == MsrContractPhase.Uploading);
            bool isPaidDownloadCancel = c.Phase == MsrContractPhase.Downloading &&
                                        c.AgeSeconds >= MsrHypervisorEngine.DownloadFreeCancelGraceSec;
            bool requiresConfirm = isTerminating || isActiveBatch || isPaidDownloadCancel;
            int confirmId = c.ContractId * 4 + (isTerminating ? 1 : isActiveBatch ? 2 : 3);

            string cancelLabel = isTerminating ? "Force Cut"
                               : isLongTermActive ? "End Contract"
                               : isActiveBatch ? "Abandon"
                               : "Cancel";

            bool canShowMigrate = c.Phase == MsrContractPhase.Running && !ctx.ViewOnly && snap.Groups.Count > 1;
            float migComboW = canShowMigrate ? MsrImGuiWidgets.MeasureComboWidth("Live Migrate...", minWidth: 170f) : 0f;

            bool showConfirmButtons = requiresConfirm && _confirmCancel.IsPending(confirmId) && !ctx.ViewOnly;
            int penCr = isPaidDownloadCancel ? Math.Max(5, Mathf.RoundToInt(breachFine * 0.25f)) : breachFine;
            int penRep = isPaidDownloadCancel ? Math.Max(5, Mathf.RoundToInt(breachRep * 0.25f)) : breachRep;
            string confLbl = $"Confirm (-{penCr:N0} Cr)##canconf_{c.ContractId}";
            string keepLbl = $"Keep##cankeep_{c.ContractId}";

            float rightW = 0f;
            if (canShowMigrate) rightW += migComboW + sp;
            if (showConfirmButtons)
                rightW += MsrImGuiWidgets.MeasureButtonWidth(confLbl) + sp + MsrImGuiWidgets.MeasureButtonWidth(keepLbl);
            else
                rightW += MsrImGuiWidgets.MeasureButtonWidth($"{cancelLabel}##can_{c.ContractId}");
            rightW += 4f;

            // Row 1: Title + Phase Badge + Right Actions
            float titleBudget = Mathf.Max(120f, ImGui.GetContentRegionAvail().x - rightW - MsrImGuiWidgets.MeasureBadgeWidth(phTxt) - 24f);
            MsrImGuiWidgets.Badge(phTxt, phCol);
            ImGui.SameLine();
            MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextPrimary, c.Title, titleBudget, $"{c.Title} — {c.ClientName}");

            ImGui.SameLine();
            MsrImGuiWidgets.AlignRight(rightW, minGap: 8f);

            if (canShowMigrate)
            {
                float payloadGb = c.ComputeMigrationPayloadGb();
                if (MsrGroupPicker.DrawAnnotatedGroupCombo(
                        snap,
                        $"##MigCombo_{c.ContractId}",
                        "Live Migrate...",
                        selectedGroup: null,
                        evaluateGroup: dst =>
                        {
                            bool canMig = MsrHypervisorEngine.CanMigrateContractTo(snap, c, dst.GroupName, out string mReason);
                            float estSec = EstimateMigrationSeconds(ctx, c.GroupName, dst.GroupName, payloadGb);
                            string label = canMig
                                ? $"{dst.GroupName}  (READY · {payloadGb:F0} GB · ~{MsrConsoleFormatters.FormatTimeShort(estSec)})"
                                : $"{dst.GroupName}  [{mReason}]";
                            return (canMig, label);
                        },
                        out string destGroup,
                        excludeGroup: c.GroupName,
                        disableNonReady: true,
                        minWidth: 170f))
                {
                    ctx.Motherboard.SendMigrateContract(ctx.GetAnchorRackForGroupOps(), c.ContractId, destGroup);
                    feedback.Show($"Started Live Migration of '{c.Title}' -> '{destGroup}'.", 5.0f, MsrImGuiStyle.AccentOrange);
                    ctx.RequestRefresh();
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
                        : isActiveBatch
                            ? $"Abandoned '{c.Title}' — Fine -{penCr:N0} Cr, -{penRep} Rep."
                            : $"Cancelled '{c.Title}' mid-download — Fee -{penCr:N0} Cr, -{penRep} Rep.", 5.0f, MsrImGuiStyle.StatusErr);
                    ctx.RequestRefresh();
                }
                if (ImGui.IsItemHovered())
                    MsrImGuiWidgets.ShowTooltip($"Click to confirm {(isTerminating ? "Force Cut" : isActiveBatch ? "Abandonment" : "mid-download Cancel")}: -{penCr:N0} Cr fine and -{penRep} Rep.");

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
                    if (isTerminating)
                        tip = $"Abruptly cuts offboarding before notice/export finishes!\nPenalty: -{breachFine:N0} Cr fine and -{breachRep} Rep.\nRequires 2-step confirmation.";
                    else if (isLongTermActive)
                    {
                        float noticeSec = MsrHypervisorEngine.ComputeOffboardNoticeSeconds(c.Tier);
                        tip = $"Serves termination notice:\n1. Mandatory Notice Period ({MsrConsoleFormatters.FormatTimeShort(noticeSec)}): VMs stay live and SLA remains active.\n2. Final WAN Data Export ({c.ComputeOffboardPayloadGb():F1} GB).\nFinish with >= 80% SLA for 0 Cr fine.";
                    }
                    else if (isActiveBatch)
                        tip = $"Abandons this active Batch Job before completion.\nPenalty: -{breachFine:N0} Cr fine and -{breachRep} Rep.\nRequires 2-step confirmation.";
                    else
                    {
                        float graceLeft = MsrHypervisorEngine.DownloadFreeCancelGraceSec - c.AgeSeconds;
                        tip = graceLeft > 0.5f
                            ? $"Cancel during initial grace window ({graceLeft:F0}s left): 0 Cr fine, 0 Rep loss."
                            : $"Mid-download cancellation fee (25%): -{penCr:N0} Cr and -{penRep} Rep.\nRequires 2-step confirmation.";
                    }
                    MsrImGuiWidgets.ShowTooltip(tip);
                }
            }

            // Row 2: Tier/Size/Path/Group badges + Client Name (truncated cleanly so badges never clip)
            MsrImGuiWidgets.Badge($"T{c.Tier}", MsrImGuiStyle.GetTierVec(c.Tier));
            ImGui.SameLine();
            MsrImGuiWidgets.Badge(sizeFull, c.IsDedicatedGroup ? MsrImGuiStyle.GetTierVec(4) : MsrImGuiStyle.AccentCyan);
            ImGui.SameLine();
            MsrImGuiWidgets.Badge(pathShort, MsrImGuiStyle.TextSecondary);
            ImGui.SameLine();
            MsrConsoleFormatters.DrawDiurnalBadge(c.DiurnalProfile);
            ImGui.SameLine();

            string groupBadge = c.Phase == MsrContractPhase.Migrating
                ? $"{c.GroupName} -> {c.MigratingToGroup}"
                : (c.IsDedicatedGroup ? $"Exclusive: {c.GroupName}" : $"Group: {c.GroupName}");
            MsrImGuiWidgets.Badge(groupBadge, MsrImGuiStyle.AccentOrange);
            if (ImGui.IsItemHovered())
            {
                MsrImGuiWidgets.ShowTooltip($"Click to inspect Server Group '{c.GroupName}' in the Groups tab.");
                if (ImGui.IsItemClicked())
                    ctx.OpenGroup(c.GroupName);
            }
            ImGui.SameLine();
            MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextSecondary, $"—  {c.ClientName}");
        }

        private static void DrawPhaseProgressBar(MsrActiveContract c)
        {
            if (c.Phase == MsrContractPhase.Downloading)
            {
                string eta = MsrConsoleFormatters.FormatEta(c.TransferTotalGb - c.TransferDoneGb, c.LastTransferRateGBps);
                MsrImGuiWidgets.UsageBar(c.TransferFraction,
                    $"Downloading {c.TransferDoneGb:F1} / {c.TransferTotalGb:F1} GB ({c.TransferFraction * 100f:F0}%) · {c.TransferBottleneck} · ETA {eta}",
                    MsrImGuiStyle.AccentCyan);
                ImGui.Spacing();
            }
            else if (c.Phase == MsrContractPhase.Migrating)
            {
                string eta = MsrConsoleFormatters.FormatEta(c.MigrationTotalGb - c.MigrationDoneGb, c.LastMigrationRateGBps);
                MsrImGuiWidgets.UsageBar(c.MigrationFraction,
                    $"Live Migrating -> {c.MigratingToGroup}: {c.MigrationDoneGb:F1} / {c.MigrationTotalGb:F1} GB ({c.MigrationFraction * 100f:F0}%) · {c.MigrationBottleneck} · ETA {eta}",
                    MsrImGuiStyle.AccentOrange);
                ImGui.Spacing();
            }
            else if (c.Phase == MsrContractPhase.Uploading)
            {
                string eta = MsrConsoleFormatters.FormatEta(c.TransferTotalGb - c.TransferDoneGb, c.LastTransferRateGBps);
                MsrImGuiWidgets.UsageBar(c.TransferFraction,
                    $"Uploading Results {c.TransferDoneGb:F1} / {c.TransferTotalGb:F1} GB ({c.TransferFraction * 100f:F0}%) · {c.TransferBottleneck} · ETA {eta}",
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
                MsrImGuiWidgets.UsageBar(c.BatchFraction,
                    $"Batch Compute {c.BatchFraction * 100f:F0}% · Deadline {MsrConsoleFormatters.FormatTimeShort(c.BatchDeadlineRemainingSec)} remaining",
                    MsrImGuiStyle.UnitCompute);
                ImGui.Spacing();
            }
        }

        private static void DrawPendingChangeOrderBanner(MsrConsoleContext ctx, MsrActiveContract c, ref MsrTimedBanner feedback)
        {
            MsrChangeOrder ord = c.PendingOrder;
            if (ord == null) return;

            MsrNetworkSnapshot snap = ctx.Snapshot;
            Vector4 accent = ord.IsScaleUp ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.AccentCyan;
            int dispDeltaPay = Mathf.RoundToInt(ord.DeltaPayoutPerCycle * MsrConfig.ContractPayoutMultiplier);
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
                        if (ImGui.IsItemHovered())
                            MsrImGuiWidgets.ShowTooltip("Immediately drains the unneeded VMs/SAN instead of waiting for the 10-minute notice window.");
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
                        if (ImGui.IsItemHovered())
                            MsrImGuiWidgets.ShowTooltip("Dismisses this expansion request with no penalty. A new scaling request may arrive later.");

                        if (!canApprove)
                        {
                            ImGui.SameLine();
                            MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.StatusWarn, $"Blocked: {blockReason}", Mathf.Max(100f, ImGui.GetContentRegionAvail().x - padR));
                        }
                    }
                });
            feedback = localFeedback;
        }

        private static void DrawPolicyAndQuickControlsRow(MsrConsoleContext ctx, MsrActiveContract c, ref MsrTimedBanner feedback)
        {
            if (c.IsDedicatedGroup && c.Phase != MsrContractPhase.Terminating)
            {
                MsrImGuiWidgets.Badge("AUTONOMOUS", MsrImGuiStyle.AccentCyan);
                if (ImGui.IsItemHovered())
                    MsrImGuiWidgets.ShowTooltip("Dedicated Private Cloud tenant — dynamically spawns/drains VMs and scales SAN inside your leased Group floor automatically.");

                if (c.RequiresBlackBoxL2)
                {
                    ImGui.SameLine();
                    MsrImGuiWidgets.Badge("R&D LOCKED", MsrImGuiStyle.StatusWarn);
                    if (ImGui.IsItemHovered())
                        MsrImGuiWidgets.ShowTooltip("Air-gapped Black-Box defense lease prevents background R&D workloads on this Group.");
                }
                ImGui.SameLine();
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, "Tenant dynamically manages VMs & SAN inside leased floor.");
            }
            else if (c.CanScale && c.Phase != MsrContractPhase.Terminating)
            {
                bool aa = c.AutoApproveScaling;
                if (ImGui.Checkbox($"Auto-Approve Scaling##aa_{c.ContractId}", ref aa) && !ctx.ViewOnly)
                {
                    ctx.Motherboard.SendSetAutoApprove(c.ContractId, aa);
                    feedback.Show(aa ? $"Auto-Approve enabled for '{c.Title}'." : $"Auto-Approve disabled for '{c.Title}'.", 5.0f);
                }
                if (ImGui.IsItemHovered())
                    MsrImGuiWidgets.ShowTooltip("Automatically approves incoming Scale-Up requests when your Server Group has free headroom.");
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

            string openGrpLbl = $"Inspect Group '{c.GroupName}'##OpenGrp_{c.ContractId}";
            float btnW = MsrImGuiWidgets.MeasureButtonWidth(openGrpLbl) + 4f;
            ImGui.SameLine();
            MsrImGuiWidgets.AlignRight(btnW, minGap: 8f);
            if (MsrImGuiWidgets.Button(openGrpLbl, MsrImGuiStyle.ToneDark))
                ctx.OpenGroup(c.GroupName);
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
            string billTip =
                "Hybrid Metered SLA Formula: 20% Fixed Reserved + 80% UsageIndex (clamped 0.25x–1.30x).\n" +
                $"Nominal Rate: +{bill.DisplayNominalCrHr:F0} Cr/hr · Market {bill.MarketRateMultiplier:F2}x · SLA Factor {bill.SlaFactor * 100f:F0}%\n" +
                $"Live UsageIndex: {bill.UsageIndex:F2}x (raw {bill.RawUsageIndex:F2}x)\n" +
                $"Current 60s Window Avg ({c.CycleTimerSeconds:F0}/60s): {cycleAvgUsage:F2}x usage · {cyclePayPct:F0}% effective SLA\n" +
                (c.IsDedicatedGroup
                    ? "Dedicated Lease: baselines use your contracted midpoint VM fleet & SAN so auto-scaling lifts pay during bursts."
                    : "Shared SLA: baselines scale with active VMs and diurnal expectation (0.85x mean for DAY/NIGHT).");

            MsrImGuiWidgets.BadgedSectionHeader(
                "LIVE METERED BILLING (20% RESERVED + 80% USAGE)",
                $"Nom +{bill.DisplayNominalCrHr:F0} Cr/hr  ·  SLA {bill.SlaFactor * 100f:F0}%  ·  Cycle {c.CycleTimerSeconds:F0}/60s",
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
            ImGuiTableFlags tblFlags = ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg |
                                       ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.PadOuterX;

            if (ImGui.BeginTable($"##MeteredBillTbl_{c.ContractId}", 4, tblFlags))
            {
                ImGui.TableSetupColumn("Billing Line", ImGuiTableColumnFlags.WidthStretch, 0.95f);
                ImGui.TableSetupColumn("Formula / Share", ImGuiTableColumnFlags.WidthFixed, shareColW);
                ImGui.TableSetupColumn("Live vs Expected Baseline", ImGuiTableColumnFlags.WidthStretch, 1.75f);
                ImGui.TableSetupColumn("Live Rate", ImGuiTableColumnFlags.WidthFixed, rateColW);
                ImGui.TableHeadersRow();

                float rH = Mathf.Ceil(MsrImGuiWidgets.LineHeight + 10f);

                void AddBillRow(string label, Vector4 lblCol, string shareTxt, string detailTxt, string detailTip, float valCrHr, Vector4 rateCol)
                {
                    ImGui.TableNextRow(ImGuiTableRowFlags.None, rH);
                    ImGui.TableSetColumnIndex(0);
                    MsrImGuiWidgets.TextColored(lblCol, label);
                    ImGui.TableSetColumnIndex(1);
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, shareTxt);
                    ImGui.TableSetColumnIndex(2);
                    string fullTip = string.IsNullOrEmpty(detailTip) ? null : $"{detailTxt}\n{detailTip}";
                    string fitted = MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextSecondary, detailTxt, tooltipWhenTruncated: fullTip);
                    if (fitted == detailTxt && !string.IsNullOrEmpty(fullTip) && ImGui.IsItemHovered())
                        MsrImGuiWidgets.ShowTooltip(fullTip);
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
                    string gpuDetail = $"{bill.ActualGpuTflops:F1} / {bill.ExpectedGpuTflops:F1} TF ({bill.GpuRatio:F2}x)";
                    AddBillRow(
                        "GPU Accelerators",
                        MsrImGuiStyle.AccentOrange,
                        $"80% x {bill.NormGpuWeight * 100f:F0}%",
                        gpuDetail,
                        $"Live delivered GPU TFLOPS vs expected baseline ({bill.GpuRatio:F2}x)",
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
                AddBillRow(
                    "Total Live Rate",
                    MsrImGuiStyle.TextPrimary,
                    $"SLA {bill.SlaFactor * 100f:F0}%",
                    $"Usage {bill.UsageIndex:F2}x{clampNote} · Cycle avg {cycleAvgUsage:F2}x{cycleSlaNote} · Market {bill.MarketRateMultiplier:F2}x",
                    null,
                    totalTenths,
                    bill.SlaFactor <= 0f ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.StatusOk);

                ImGui.EndTable();
            }
        }

        private static float EstimateMigrationSeconds(MsrConsoleContext ctx, string srcGroup, string dstGroup, float payloadGb)
        {
            MsrGroupSnapshot src = ctx.FindGroup(srcGroup);
            MsrGroupSnapshot dst = ctx.FindGroup(dstGroup);
            float lanGBps = ctx.Snapshot.TotalLanFabricGbps / 8f;
            float srcSan = src != null ? src.OnlineStorageThroughputGbps : 0f;
            float dstSan = dst != null ? dst.OnlineStorageThroughputGbps : 0f;
            float rate = Mathf.Min(lanGBps, Mathf.Min(srcSan, dstSan));
            return rate > 0.01f ? payloadGb / rate : 0f;
        }
    }
}
