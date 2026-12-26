using System;
using System.Collections.Generic;
using ImGuiNET;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// 3-Step Contract Onboarding &amp; Provisioning Workbench hosted inside <see cref="MsrContractDeployPopup"/>:
    /// <list type="number">
    ///   <item><b>Step 1 — Target Infrastructure:</b> Starts BLANK; operator chooses Target Cluster &amp; Site VLAN (with an inline <c>+ New VLAN</c> designer) and inspects raw Client Spec vs Selected Target telemetry.</item>
    ///   <item><b>Step 2 — VM Host Placement:</b> Displays raw host specs &amp; post-placement free headroom (slots start unassigned for 2+ host clusters; opt-in <c>Auto-Fill (DRS)</c> button when researched).</item>
    ///   <item><b>Step 3 — Sign at Your Own Risk:</b> Blocks only structural impossibilities (missing cluster, R&amp;D Lab, Exclusive lock, or occupied Isolated VLAN) and deploys live.</item>
    /// </list>
    /// </summary>
    internal sealed class MsrDeploymentMatrixView
    {
        private sealed class OfferDeployChoice
        {
            public long ScopeId;
            public string ClusterName = string.Empty;
            public int VlanId; // 0 = unselected
            public string StoragePoolName = string.Empty; // "" = Auto zpool
            public long DedicatedFirewallRefId; // 0 = Auto first idle Dedicated FW
        }

        private sealed class RoleGroupRow
        {
            public string Role = string.Empty;
            public MsrVmClass Class;
            public int CpuCores;
            public int RamGb;
            public int GpuCores;
            public int GpuVramGb;
            public readonly List<int> SlotIndices = new List<int>(8);
        }

        private sealed class HostOptionInfo
        {
            public long UnitRefId;
            public long RackRefId;
            public string ShortLabel = string.Empty;
            public string RichOptionLabel = string.Empty;
            public int MaxVcpu;
            public int BaseFreeVcpu;
            public int CapRam;
            public int BaseFreeRam;
            public int MaxVgpu;
            public int BaseFreeVgpu;
            public int BaseFreeVram;
            public float AvgCpuGhz;
            public float AvgGpuGhz;
            public float DelayMs;
            public int LiveCustVmCount;
            public string WorkloadTags = string.Empty;
        }

        private struct SiteClusterOption
        {
            public MsrNetworkSnapshot Snap;
            public MsrGroupSnapshot Group;
            public string SiteLabel;
            public bool IsRemote;
        }

        private readonly Dictionary<int, OfferDeployChoice> _choices = new Dictionary<int, OfferDeployChoice>();
        private readonly Dictionary<int, long> _slotHosts = new Dictionary<int, long>();
        private readonly Dictionary<int, bool> _slotPins = new Dictionary<int, bool>();

        private readonly List<MsrVmSpec> _specBuf = new List<MsrVmSpec>(24);
        private readonly List<RoleGroupRow> _roleRows = new List<RoleGroupRow>(12);
        private readonly List<HostOptionInfo> _eligibleHosts = new List<HostOptionInfo>(32);
        private readonly List<SiteClusterOption> _siteClusters = new List<SiteClusterOption>(16);
        private readonly List<MsrContractCompatChecklist.SpecComparisonRow> _telemetryRows = new List<MsrContractCompatChecklist.SpecComparisonRow>(8);
        private readonly List<MsrZpoolOptionInfo> _zpoolScratch = new List<MsrZpoolOptionInfo>(8);

        private readonly Dictionary<long, int> _pendingAddCpu = new Dictionary<long, int>();
        private readonly Dictionary<long, int> _pendingAddRam = new Dictionary<long, int>();
        private readonly Dictionary<long, int> _pendingAddGpu = new Dictionary<long, int>();
        private readonly Dictionary<long, int> _pendingAddVram = new Dictionary<long, int>();

        private readonly MsrInlineVlanCreator _vlanCreator = new MsrInlineVlanCreator();
        private bool _creatingVlan;

        private int _matrixOfferId;
        private long _matrixScopeId;
        private string _matrixCluster = string.Empty;
        private int _matrixHostSig;
        private bool _expandIndividualVms;

        private int _cachedHostRev = -1;
        private long _cachedHostScopeId;
        private string _cachedHostCluster = string.Empty;

        public void ClearChoice(int offerId)
        {
            if (offerId != 0)
                _choices.Remove(offerId);
            _creatingVlan = false;
            _slotHosts.Clear();
            _slotPins.Clear();
            _matrixOfferId = 0;
            _matrixScopeId = 0L;
            _matrixCluster = string.Empty;
            _matrixHostSig = 0;
            _expandIndividualVms = false;
        }

        public void SeedChoice(int offerId, long scopeId, string clusterName, int vlanId, bool openNewVlan = false)
        {
            if (offerId == 0) return;
            _choices[offerId] = new OfferDeployChoice
            {
                ScopeId = scopeId,
                ClusterName = clusterName ?? string.Empty,
                VlanId = vlanId > 0 ? vlanId : 0
            };
            _creatingVlan = openNewVlan;
            if (openNewVlan)
            {
                MsrSiteNetworkConfig siteCfg = MsrHypervisorEngine.FindSiteNetworkConfig(scopeId);
                _vlanCreator.PrepareNew(siteCfg, MsrVlanRoutingMode.FirewallPin, MsrVlanTenancyMode.SingleClientIsolated, 80, "vlan");
            }
            _slotHosts.Clear();
            _slotPins.Clear();
            _matrixOfferId = 0;
        }

        public void Reset()
        {
            _choices.Clear();
            _slotHosts.Clear();
            _slotPins.Clear();
            _specBuf.Clear();
            _roleRows.Clear();
            _eligibleHosts.Clear();
            _siteClusters.Clear();
            _telemetryRows.Clear();
            _zpoolScratch.Clear();
            _creatingVlan = false;
            _matrixOfferId = 0;
            _matrixScopeId = 0L;
            _matrixCluster = string.Empty;
            _matrixHostSig = 0;
            _expandIndividualVms = false;
            _cachedHostRev = -1;
            _cachedHostScopeId = 0L;
            _cachedHostCluster = string.Empty;
        }

        public bool DrawOnboardingWorkbench(
            MsrConsoleContext ctx,
            MsrContractOffer o,
            ref MsrTimedBanner feedback,
            out bool deployedNow)
        {
            deployedNow = false;
            if (ctx == null || ctx.Snapshot == null || o == null) return false;

            OfferDeployChoice ch = GetOrCreateChoice(ctx, o);
            MsrNetworkSnapshot targetSnap = ResolveSiteSnapshot(ctx, ch);
            CollectSiteClusterOptions(ctx);

            // Validate selected cluster & VLAN still exist on target site
            MsrGroupSnapshot targetGrp = !string.IsNullOrEmpty(ch.ClusterName)
                ? MsrConsoleContext.FindGroup(targetSnap, ch.ClusterName)
                : null;
            if (targetGrp == null)
                ch.ClusterName = string.Empty;

            if (ch.VlanId > 1)
            {
                MsrSiteNetworkConfig siteCfgCheck = MsrHypervisorEngine.FindSiteNetworkConfig(targetSnap.ScopeId);
                if (siteCfgCheck == null || siteCfgCheck.FindVlan(ch.VlanId) == null)
                    ch.VlanId = 0;
            }

            string targetCluster = ch.ClusterName;
            int targetVlanId = ch.VlanId;
            MsrVmAggregateSpec startAgg = MsrContractGenerator.ComputeOfferAggregate(o, o.StartVms);

            BuildOfferSpecsAndRoles(o);
            EnsureHostCache(o, targetSnap, targetGrp);

            int assignedSlots = 0;
            bool autoDrsUnlocked = MsrResearchEngine.IsUnlocked(MsrResearchNodeId.AutoDrs);
            if (!o.IsDedicatedGroup && _eligibleHosts.Count >= 1)
                RecomputePendingHostUsage(out assignedSlots);

            bool hasCluster = targetGrp != null;
            bool hasVlan = targetVlanId > 0;
            string structReason = string.Empty;
            bool structOk = hasCluster && hasVlan &&
                            MsrHypervisorEngine.CanAcceptOfferStructural(
                                targetSnap, o, targetCluster, targetVlanId, out structReason, ch.DedicatedFirewallRefId);

            bool needsManualPlacement = hasCluster && !o.IsDedicatedGroup && _eligibleHosts.Count >= 2;
            bool allSlotsAssigned = !needsManualPlacement || assignedSlots >= _specBuf.Count;
            bool canDeployNow = structOk && allSlotsAssigned;

            string pendingStepHint;
            if (!hasCluster)
                pendingStepHint = "Step 1: Select a Target Cluster";
            else if (!hasVlan)
                pendingStepHint = "Step 1: Select or create a Site VLAN";
            else if (!structOk)
                pendingStepHint = structReason;
            else if (!allSlotsAssigned)
                pendingStepHint = $"Step 2: Assign VM hosts ({assignedSlots}/{_specBuf.Count} assigned)";
            else
                pendingStepHint = string.Empty;

            bool shouldClose = false;
            MsrTimedBanner localFeedback = feedback;
            bool localDeployed = false;

            // =================================================================
            // 0. TOP CONTRACT SUMMARY STRIP
            // =================================================================
            DrawContractSummaryStrip(o, startAgg, hasCluster, hasVlan, needsManualPlacement, assignedSlots, canDeployNow);
            ImGui.Spacing();

            // =================================================================
            // 1 & 2. SCROLLABLE WORKBENCH BODY (STEP 1 TARGET + INLINE NEW VLAN + STEP 2 MATRIX)
            // =================================================================
            float footerReserve = 74f + MsrImGuiWidgets.LineHeight + 16f;
            float bodyAvailH = Mathf.Max(150f, ImGui.GetContentRegionAvail().y - footerReserve);
            if (ImGui.BeginChild("##ContractDeployBodyScroll", new Vector2(0f, bodyAvailH), false))
            {
                DrawTargetInfrastructureCard(
                    ctx, o, targetSnap, targetGrp, ch, startAgg, ref localFeedback, ref shouldClose);

                ImGui.Spacing();

                if (targetGrp != null)
                {
                    DrawHostAssignmentMatrix(o, targetSnap, targetGrp, autoDrsUnlocked, assignedSlots);
                }
                else
                {
                    MsrImGuiWidgets.InfoBox(
                        "DeployPickClusterBox",
                        "Step 2 — VM Host Placement",
                        "Select a Target Cluster in Step 1 above to inspect its Compute Hosts and assign the client's VMs.",
                        MsrImGuiStyle.TextSecondary,
                        badgeText: "WAITING FOR STEP 1");
                }
            }
            ImGui.EndChild();

            ImGui.Spacing();

            // =================================================================
            // 3. STEP 3 — SIGN AT YOUR OWN RISK DEPLOY FOOTER
            // =================================================================
            Vector4 footAccent = canDeployNow ? MsrImGuiStyle.AccentOrange : MsrImGuiStyle.Border;
            MsrImGuiWidgets.FramedCard(
                $"DeployFooter_{o.OfferId}",
                MsrImGuiStyle.CardBg,
                footAccent,
                canDeployNow ? MsrImGuiStyle.AccentOrange : MsrImGuiStyle.TextMuted,
                4f,
                padR =>
                {
                    float sp = ImGui.GetStyle().ItemSpacing.x;
                    string cancelLbl = "Cancel##DeployCancelBtn";
                    string accLbl = o.IsClearanceTrial
                        ? $"Deploy Qualification Trial ({o.InitialDownloadGb:F1} GB)##DeployAcc_{o.OfferId}"
                        : $"Accept & Deploy ({o.InitialDownloadGb:F1} GB)##DeployAcc_{o.OfferId}";
                    float cancelW = MsrImGuiWidgets.MeasureButtonWidth(cancelLbl);
                    float accW = MsrImGuiWidgets.MeasureButtonWidth(accLbl);
                    float btnsW = cancelW + sp + accW + 4f;
                    float leftBudget = Mathf.Max(140f, ImGui.GetContentRegionAvail().x - btnsW - padR - 12f);

                    if (canDeployNow)
                    {
                        MsrVlanConfig selVlan = MsrHypervisorEngine.GetSiteVlan(targetSnap.ScopeId, targetVlanId);
                        string siteTag = ctx.HasUpLinkedSites ? $"{targetSnap.NetworkName} · " : string.Empty;
                        string vlanTag = $"VLAN {selVlan.VlanId} ({selVlan.Name})";
                        string poolTag = !string.IsNullOrEmpty(ch.StoragePoolName)
                            ? $" · {MsrStorageArrayMath.FormatPreferredPoolDisplayName(ch.StoragePoolName)}"
                            : string.Empty;
                        string gpuTxt = startAgg.GpuCores > 0 ? $", {startAgg.GpuCores} vGPU" : string.Empty;
                        string summary = $"Deploy {o.StartVms} VM(s) -> {siteTag}{targetCluster}{poolTag} · {vlanTag}  ·  {startAgg.CpuCores} vCPU, {MsrHardwareSpecs.FormatCapacityGb(startAgg.RamGb)}{gpuTxt}, {MsrHardwareSpecs.FormatStorageTb(o.StartTotalStorageTb)} ZVOL";
                        MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextPrimary, summary, leftBudget);
                    }
                    else
                    {
                        MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextSecondary, pendingStepHint, leftBudget);
                    }

                    ImGui.SameLine();
                    MsrImGuiWidgets.AlignRight(btnsW + padR, minGap: 8f);

                    if (MsrImGuiWidgets.Button(cancelLbl, MsrImGuiStyle.ToneDark))
                        shouldClose = true;

                    ImGui.SameLine();
                    if (canDeployNow)
                    {
                        if (ctx.ControlButton(accLbl, MsrImGuiStyle.ToneOrange))
                        {
                            MsrRack12U anchor = ctx.GetAnchorRackForSnapshot(targetSnap);
                            Dictionary<int, long> sendHosts = _eligibleHosts.Count >= 1 && !o.IsDedicatedGroup ? _slotHosts : null;
                            Dictionary<int, bool> sendPins = _eligibleHosts.Count >= 1 && !o.IsDedicatedGroup ? _slotPins : null;
                            if (ctx.Motherboard != null && !MsrUiRuntime.IsPreviewMode)
                            {
                                ctx.Motherboard.SendAcceptContract(
                                    anchor, o.OfferId, targetCluster, targetVlanId, autoCreateIsolatedVlan: false,
                                    sendHosts, sendPins, ch.StoragePoolName, ch.DedicatedFirewallRefId);
                            }
                            else
                            {
                                MsrHypervisorEngine.AcceptOffer(
                                    targetSnap, o.OfferId, targetCluster, targetVlanId, autoCreateIsolatedVlan: false,
                                    sendHosts, sendPins, out _, ch.StoragePoolName, ch.DedicatedFirewallRefId);
                            }
                            string remoteNote = targetSnap.ScopeId != ctx.Snapshot.ScopeId ? $" on {targetSnap.NetworkName}" : string.Empty;
                            string zpoolNote = !string.IsNullOrEmpty(ch.StoragePoolName)
                                ? $" · {MsrStorageArrayMath.FormatPreferredPoolDisplayName(ch.StoragePoolName)}"
                                : string.Empty;
                            localFeedback.Show($"Accepted '{o.Title}' onto '{targetCluster}'{remoteNote} (VLAN {targetVlanId}{zpoolNote}) — downloading!", 5.0f, MsrImGuiStyle.StatusOk);
                            localDeployed = true;
                            shouldClose = true;
                            ctx.RequestRefresh();
                        }
                    }
                    else
                    {
                        MsrImGuiWidgets.ControlButton(accLbl, MsrImGuiStyle.ToneDark, disabled: true);
                        if (ImGui.IsItemHovered() && !string.IsNullOrEmpty(pendingStepHint))
                            MsrImGuiWidgets.SetHoverHint(pendingStepHint, MsrHintTone.Info, "STEP");
                    }
                });

            // 1-line docked modal hint bar
            ImGui.Spacing();
            ImGui.Separator();
            float hintW = Mathf.Max(180f, ImGui.GetContentRegionAvail().x - 24f);
            if (!MsrImGuiWidgets.DrawHoverHintLine(hintW))
            {
                MsrImGuiWidgets.TextEllipsis(
                    MsrImGuiStyle.TextMuted,
                    "Step 1: Pick Target Cluster, Site VLAN & Storage zpool  ·  Step 2: Assign Compute Hosts  ·  Step 3: Accept & Deploy",
                    hintW);
            }

            feedback = localFeedback;
            deployedNow = localDeployed;
            return shouldClose;
        }

        private void DrawContractSummaryStrip(
            MsrContractOffer o,
            MsrVmAggregateSpec startAgg,
            bool hasCluster,
            bool hasVlan,
            bool needsManualPlacement,
            int assignedSlots,
            bool canDeployNow)
        {
            float spotMkt = MsrGlobalMarketEngine.GetPathMarketMultiplier(o.Path);
            float repYield = MsrGlobalMarketEngine.GetLiveReputationYieldMultiplier(o.Path);
            int dispPay = Math.Max(1, Mathf.RoundToInt(o.PayoutPerCycle * MsrDifficultyProfile.EffectivePayoutMult * spotMkt * repYield));
            MsrTradingRouteDef clearanceRoute = o.IsClearanceTrial ? MsrTradingCatalog.FindRoute(o.ClearanceRouteId) : null;
            string payTxt = o.IsClearanceTrial
                ? $"Reward: {(clearanceRoute != null ? clearanceRoute.RouteTitle : o.ClientName)} Trade Clearance"
                : (o.Mode == MsrWorkloadMode.SlaContinuous ? $"+{dispPay:N0} Cr/hr" : $"{dispPay:N0} Cr");
            string termTxt = o.Mode == MsrWorkloadMode.SlaContinuous
                ? (o.IsClearanceTrial ? $"{o.TermDays}d Qualification SLA" : $"{o.TermDays}d {MsrCalendarAndMarketMath.FormatCadenceLabel(o.BillingCadence)}")
                : $"Batch · {MsrConsoleFormatters.FormatTimeShort(o.BatchDeadlineSeconds)} deadline";

            string stepBadge = canDeployNow ? (o.IsClearanceTrial ? "READY TO COMMISSION" : "READY TO SIGN")
                             : !hasCluster ? "STEP 1: CLUSTER"
                             : !hasVlan ? "STEP 1: VLAN"
                             : needsManualPlacement ? $"STEP 2: {assignedSlots}/{_specBuf.Count} VMs"
                             : "CONFIGURE";
            Vector4 stepCol = canDeployNow ? (o.IsClearanceTrial ? MsrImGuiStyle.AccentCyan : MsrImGuiStyle.AccentOrange) : MsrImGuiStyle.AccentCyan;

            MsrImGuiWidgets.FramedCard(
                $"DeploySummary_{o.OfferId}",
                MsrImGuiStyle.CardBg,
                MsrImGuiStyle.Border,
                o.IsClearanceTrial ? MsrImGuiStyle.AccentCyan : (o.IsDedicatedGroup ? MsrImGuiStyle.GetTierVec(4) : MsrImGuiStyle.AccentOrange),
                4f,
                padR =>
                {
                    float badgeW = MsrImGuiWidgets.MeasureBadgeWidth(stepBadge) + 4f;
                    if (o.IsClearanceTrial)
                    {
                        MsrImGuiWidgets.Badge("CLEARANCE", MsrImGuiStyle.AccentCyan);
                        ImGui.SameLine(0f, 5f);
                    }
                    MsrImGuiWidgets.Badge(o.Mode == MsrWorkloadMode.SlaContinuous ? "SLA" : "BATCH",
                        o.Mode == MsrWorkloadMode.SlaContinuous ? MsrImGuiStyle.AccentOrange : MsrImGuiStyle.UnitCompute);
                    ImGui.SameLine(0f, 5f);
                    MsrImGuiWidgets.Badge($"T{o.Tier}", MsrImGuiStyle.GetTierVec(o.Tier));
                    ImGui.SameLine(0f, 5f);
                    MsrImGuiWidgets.Badge(MsrContractGenerator.GetContractSizeShort(o.Size),
                        o.IsDedicatedGroup ? MsrImGuiStyle.GetTierVec(4) : MsrImGuiStyle.AccentCyan);
                    ImGui.SameLine(0f, 5f);
                    (string archTxt, Vector4 archCol, string archTip) = MsrConsoleFormatters.GetArchetypeBadge(o.Archetype);
                    MsrImGuiWidgets.Badge(archTxt, archCol);
                    if (ImGui.IsItemHovered())
                        MsrImGuiWidgets.SetHoverHint(archTip, MsrHintTone.Info, archTxt);
                    ImGui.SameLine(0f, 5f);
                    MsrConsoleFormatters.DrawDiurnalBadge(o.DiurnalProfile);
                    ImGui.SameLine(0f, 8f);

                    float titleBudget = Mathf.Max(120f, ImGui.GetContentRegionAvail().x - badgeW - padR - 12f);
                    MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextPrimary, $"{o.Title}  —  {o.ClientName}", titleBudget);

                    ImGui.SameLine();
                    MsrImGuiWidgets.AlignRight(badgeW + padR, minGap: 8f);
                    MsrImGuiWidgets.Badge(stepBadge, stepCol);

                    string gpuPart = startAgg.GpuCores > 0 ? $" · {startAgg.GpuCores} vGPU ({startAgg.GpuVramGb}G)" : string.Empty;
                    string vmPart = o.MaxVms > o.MinVms ? $"{o.StartVms} ({o.MinVms}–{o.MaxVms}) VMs" : $"{o.StartVms} VMs";
                    string rateSuffix = o.IsClearanceTrial ? $" ({termTxt})" : $" ({termTxt} · Spot {spotMkt:F2}x)";
                    string line2 = $"{payTxt}{rateSuffix}   ·   {vmPart}: {startAgg.CpuCores} vCPU · {MsrHardwareSpecs.FormatCapacityGb(startAgg.RamGb)}{gpuPart} · {MsrHardwareSpecs.FormatStorageTb(o.StartTotalStorageTb)} SAN ({startAgg.StorageIoGbps:F1} GB/s)   ·   Image {o.InitialDownloadGb:F1} GB";
                    MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextSecondary, line2, Mathf.Max(160f, ImGui.GetContentRegionAvail().x - padR));
                });
        }

        private void DrawTargetInfrastructureCard(
            MsrConsoleContext ctx,
            MsrContractOffer o,
            MsrNetworkSnapshot targetSnap,
            MsrGroupSnapshot targetGrp,
            OfferDeployChoice ch,
            MsrVmAggregateSpec startAgg,
            ref MsrTimedBanner feedback,
            ref bool shouldClose)
        {
            bool localClose = shouldClose;
            MsrTimedBanner localFeedback = feedback;
            MsrSiteNetworkConfig siteCfg = MsrHypervisorEngine.FindSiteNetworkConfig(targetSnap.ScopeId);
            int vlanCount = siteCfg != null && siteCfg.Vlans.Count > 0 ? siteCfg.Vlans.Count : 1;

            MsrImGuiWidgets.FramedCard(
                $"DeployTargetStep1_{o.OfferId}",
                MsrImGuiStyle.CardBg,
                MsrImGuiStyle.Border,
                MsrImGuiStyle.AccentCyan,
                4f,
                padR =>
                {
                    if (_siteClusters.Count == 0)
                    {
                        MsrImGuiWidgets.Badge("STEP 1", MsrImGuiStyle.StatusWarn);
                        ImGui.SameLine();
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.StatusWarn, "No MSR-VE Clusters available on this Site or paired UP Sites.");
                        ImGui.SameLine();
                        if (MsrImGuiWidgets.Button("Create Cluster in MSR-VE##PopNoClusBtn", MsrImGuiStyle.ToneOrange))
                        {
                            localClose = true;
                            ctx.SwitchTab(MsrConsoleTabId.MsrVe);
                        }
                        return;
                    }

                    float cardRightEdge = ImGui.GetCursorScreenPos().x + ImGui.GetContentRegionAvail().x - padR;

                    // Row 1: Cluster Picker + Site VLAN Picker + Inline "+ New VLAN" button + Storage zpool Picker
                    MsrImGuiWidgets.Badge("STEP 1 · TARGET", MsrImGuiStyle.AccentCyan);
                    ImGui.SameLine(0f, 8f);
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, ctx.HasUpLinkedSites ? "Site & Cluster:" : "Cluster:");
                    ImGui.SameLine(0f, 6f);

                    string sitePrefix = ctx.HasUpLinkedSites ? $"{targetSnap.NetworkName} · " : string.Empty;
                    string clusPrev = targetGrp == null ? "— Select Target Cluster —" : $"{sitePrefix}{targetGrp.GroupName}";
                    if (MsrImGuiWidgets.BeginAutoCombo($"##PopClusCombo_{o.OfferId}", clusPrev, minWidth: 210f, maxWidth: 340f))
                    {
                        for (int i = 0; i < _siteClusters.Count; i++)
                        {
                            SiteClusterOption opt = _siteClusters[i];
                            bool isSel = targetGrp != null &&
                                         opt.Snap.ScopeId == targetSnap.ScopeId &&
                                         string.Equals(opt.Group.GroupName, targetGrp.GroupName, StringComparison.OrdinalIgnoreCase);

                            bool isLab = opt.Group.Role == MsrClusterRole.ResearchLab;
                            MsrActiveContract dedLease = MsrHypervisorEngine.FindDedicatedContractForGroup(opt.Snap, opt.Group.GroupName);
                            int activeInOpt = MsrContractCompatChecklist.CountActiveContractsInGroup(opt.Snap, opt.Group.GroupName);
                            bool busyForDedicated = o.IsDedicatedGroup && activeInOpt > 0;
                            bool disabled = isLab || dedLease != null || busyForDedicated;

                            string detailTag;
                            if (isLab)
                                detailTag = "  [R&D Lab — unavailable]";
                            else if (dedLease != null)
                                detailTag = $"  [Leased by '{dedLease.Title}']";
                            else if (busyForDedicated)
                                detailTag = $"  [{activeInOpt} active — Dedicated needs empty cluster]";
                            else
                            {
                                MsrGroupAllocation alloc = MsrHypervisorEngine.ComputeGroupAllocation(opt.Snap, opt.Group.GroupName);
                                int ovc = MsrHypervisorEngine.GetGroupOvercommitRatio(opt.Snap.ScopeId, opt.Group.GroupName);
                                int freeV = Math.Max(0, opt.Group.OnlineCpuCores * ovc - alloc.CommittedCpuCores);
                                int freeR = Math.Max(0, opt.Group.OnlineRamGb - alloc.CommittedRamGb);
                                string gpuS = opt.Group.OnlineGpuCores > 0 ? $" · {opt.Group.OnlineGpuCores}g" : string.Empty;
                                detailTag = $"  ·  {opt.Group.OnlineActiveComputeHosts}H · {freeV}v · {MsrHardwareSpecs.FormatCapacityGb(freeR)}{gpuS} · {MsrHardwareSpecs.FormatStorageTb(opt.Group.OnlineStorageTb)} SAN · {opt.Group.AvgCpuClockGhz:F1} GHz";
                            }

                            string prefix = ctx.HasUpLinkedSites ? $"[{opt.SiteLabel}] " : string.Empty;
                            string itemLabel = $"{prefix}{opt.Group.GroupName}{detailTag}##pdcl_{i}_{opt.Snap.ScopeId}";
                            if (ImGui.Selectable(itemLabel, isSel, disabled ? ImGuiSelectableFlags.Disabled : ImGuiSelectableFlags.None))
                            {
                                bool siteChanged = ch.ScopeId != opt.Snap.ScopeId;
                                bool clusChanged = siteChanged || !string.Equals(ch.ClusterName, opt.Group.GroupName, StringComparison.OrdinalIgnoreCase);
                                ch.ScopeId = opt.Snap.ScopeId;
                                ch.ClusterName = opt.Group.GroupName;
                                if (clusChanged)
                                    ch.StoragePoolName = string.Empty;
                                if (siteChanged)
                                {
                                    ch.VlanId = 0;
                                    ch.DedicatedFirewallRefId = 0L;
                                    _creatingVlan = false;
                                }
                            }
                        }
                        ImGui.EndCombo();
                    }

                    ImGui.SameLine(0f, 10f);
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, "Site VLAN:");
                    ImGui.SameLine(0f, 6f);
                    DrawSiteVlanCombo(o, targetSnap, siteCfg, ch);

                    MsrSiteTunnelService.ComputeSiteFirewallLimits(targetSnap, out int maxDeployVlans, out _);
                    if (!ctx.ViewOnly && vlanCount < maxDeployVlans)
                    {
                        string newVlanLbl = _creatingVlan ? "Close##DeployCloseVlan" : "+ New VLAN##DeployNewVlan";
                        float newVlanW = MsrImGuiWidgets.MeasureButtonWidth(newVlanLbl);
                        if (cardRightEdge - (ImGui.GetItemRectMax().x + 6f) >= newVlanW)
                            ImGui.SameLine(0f, 6f);
                        else
                            ImGui.Spacing();

                        if (MsrImGuiWidgets.Button(newVlanLbl, _creatingVlan ? MsrImGuiStyle.ToneDark : MsrImGuiStyle.ToneOk))
                        {
                            _creatingVlan = !_creatingVlan;
                            if (_creatingVlan)
                            {
                                MsrVlanRoutingMode sugRoute = o.RequiresBlackBoxL2 ? MsrVlanRoutingMode.AirGapEnclave
                                                            : o.RequiresPinFirewall ? MsrVlanRoutingMode.FirewallPin
                                                            : MsrVlanRoutingMode.PublicWan;
                                MsrVlanTenancyMode sugTen = (o.IsDedicatedGroup || o.RequiresBlackBoxL2)
                                    ? MsrVlanTenancyMode.SingleClientIsolated
                                    : MsrVlanTenancyMode.SharedMultiTenant;
                                _vlanCreator.PrepareNew(siteCfg, sugRoute, sugTen, 100, "vlan");
                            }
                        }
                        if (ImGui.IsItemHovered())
                            MsrImGuiWidgets.SetHoverHint("Create a new Site-wide 802.1Q VLAN right here without leaving onboarding.", MsrHintTone.Info, "VLAN");
                    }

                    if (targetGrp != null)
                    {
                        float zpoolNeedW = ImGui.CalcTextSize("zpool:").x + 6f + 270f;
                        if (cardRightEdge - (ImGui.GetItemRectMax().x + 10f) >= zpoolNeedW)
                            ImGui.SameLine(0f, 10f);
                        else
                            ImGui.Spacing();

                        MsrKit.CellAlignText();
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, "zpool:");
                        ImGui.SameLine(0f, 6f);
                        MsrZpoolPicker.DrawZpoolCombo(
                            $"##DealZpoolCombo_{o.OfferId}",
                            targetSnap,
                            targetGrp,
                            ref ch.StoragePoolName,
                            _zpoolScratch,
                            minWidth: 185f,
                            maxWidth: 320f);
                        if (ImGui.IsItemHovered())
                            MsrImGuiWidgets.SetHoverHint($"Select which OpenZFS Pool (zpool) within '{targetGrp.GroupName}' will host this workload's ZVOL dataset.", MsrHintTone.Info, "ZPOOL");
                    }

                    if (targetGrp != null && o.RequiresDedicatedFirewall)
                    {
                        float fwNeedW = ImGui.CalcTextSize("Dedicated FW:").x + 6f + 260f;
                        if (cardRightEdge - (ImGui.GetItemRectMax().x + 10f) >= fwNeedW)
                            ImGui.SameLine(0f, 10f);
                        else
                            ImGui.Spacing();

                        MsrKit.CellAlignText();
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.GetTierVec(4), "Dedicated FW:");
                        ImGui.SameLine(0f, 6f);
                        DrawDedicatedFirewallCombo(o, targetSnap, ch);
                        if (ImGui.IsItemHovered())
                            MsrImGuiWidgets.SetHoverHint(
                                "VIP / Black-Box / Dedicated-Group contracts bind 1:1 to a Dedicated 1U Firewall Appliance enclave (isolated L2 air-gap without disabling Shared site Wireless).",
                                MsrHintTone.Info, "DEDICATED ENCLAVE");
                    }

                    // Neutral Side-by-Side Spec vs Selected Target Telemetry Table
                    if (targetGrp != null)
                    {
                        ImGui.Spacing();
                        MsrContractCompatChecklist.DrawNeutralTargetTelemetryTable(
                            targetSnap, o, targetGrp, ch.VlanId, startAgg, _telemetryRows, ch.StoragePoolName, ch.DedicatedFirewallRefId);

                        bool selPoolStripe = MsrZpoolPicker.TryFindSelectedPool(_zpoolScratch, ch.StoragePoolName, out MsrZpoolOptionInfo selP)
                            ? selP.IsStripeOnly && selP.TotalVdevs > 0
                            : targetGrp.HasUnprotectedJbodOnly;
                        if (selPoolStripe)
                        {
                            ImGui.Spacing();
                            MsrImGuiWidgets.Badge("UNPROTECTED STRIPE RISK", MsrImGuiStyle.StatusWarn);
                            ImGui.SameLine(0f, 8f);
                            MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextSecondary,
                                "0-parity Stripe zpool — single SSD failure loses ZVOL blocks (35% WAN resync).");
                        }
                    }
                });

            // Inline "+ New VLAN" creator rendered as a sibling FramedCard directly below Step 1
            // (never nested inside Step 1's FramedCard, since Dear ImGui's ChannelsSplit cannot nest)
            if (_creatingVlan && !ctx.ViewOnly)
            {
                ImGui.Spacing();
                MsrRack12U anchor = ctx.GetAnchorRackForSnapshot(targetSnap);
                if (_vlanCreator.DrawCard(ctx, targetSnap, anchor, $"Deploy_{o.OfferId}", ref localFeedback, out int createdVlanId, out bool cancelled))
                {
                    ch.VlanId = createdVlanId;
                    _creatingVlan = false;
                }
                else if (cancelled)
                {
                    _creatingVlan = false;
                }
            }

            feedback = localFeedback;
            shouldClose = localClose;
        }

        private static void DrawDedicatedFirewallCombo(
            MsrContractOffer o,
            MsrNetworkSnapshot targetSnap,
            OfferDeployChoice ch)
        {
            MsrSiteEnterpriseFabric fab = targetSnap.LiveEnterpriseFabric;
            int idleDedicated = 0;
            string selectedLabel = null;

            for (int r = 0; r < targetSnap.Racks.Count; r++)
            {
                MsrRackSnapshot rk = targetSnap.Racks[r];
                bool rackOnline = rk.IsOnline && !rk.IsHalted;
                for (int u = 0; u < rk.Units.Count; u++)
                {
                    MsrUnitSnapshot un = rk.Units[u];
                    if (un.Kind != MsrUnitKind.FirewallAppliance1U) continue;

                    MsrFirewallAppliance app = un.UnitRef as MsrFirewallAppliance;
                    MsrFirewallNode node = default;
                    bool hasNode = fab != null && fab.TryGetFirewallNode(un.ReferenceId, out node);
                    bool isDed = app != null ? app.IsDedicated : (hasNode && node.IsDedicated);
                    int boundId = app != null ? app.BoundContractId : (hasNode ? node.BoundContractId : 0);
                    bool hasMod = app != null ? app.HasAnyInstalledFirewallModule : (un.FirewallCount > 0 || (hasNode && node.HasInstalledModule));
                    bool isIdleOk = rackOnline && hasMod && isDed && boundId <= 0;
                    if (isIdleOk) idleDedicated++;

                    if (ch.DedicatedFirewallRefId == un.ReferenceId)
                    {
                        if (!isIdleOk)
                            ch.DedicatedFirewallRefId = 0L;
                        else
                        {
                            bool l2 = app != null ? (app.HasPin && !app.WirelessEnabled) : (hasNode && node.IsHardenedL2);
                            float cap = hasNode ? node.InspectedGbps : un.Specs.FirewallInspectedGbps;
                            selectedLabel = $"{un.DisplayName} ({cap:F0}G · {(l2 ? "L2 OK" : "PIN/WiFi")})";
                        }
                    }
                }
            }

            string preview = !string.IsNullOrEmpty(selectedLabel)
                ? selectedLabel
                : (idleDedicated > 0
                    ? $"Auto (First Idle Dedicated · {idleDedicated} ready)"
                    : "None Idle (Mount & switch 1U FW to Dedicated)");

            if (MsrImGuiWidgets.BeginAutoCombo($"##DealDedFwCombo_{o.OfferId}", preview, minWidth: 215f, maxWidth: 340f))
            {
                if (ImGui.Selectable($"Auto (First Idle Dedicated FW · {idleDedicated} available)##dedfw_auto", ch.DedicatedFirewallRefId == 0L))
                    ch.DedicatedFirewallRefId = 0L;

                int countShown = 0;
                for (int r = 0; r < targetSnap.Racks.Count; r++)
                {
                    MsrRackSnapshot rk = targetSnap.Racks[r];
                    bool rackOnline = rk.IsOnline && !rk.IsHalted;
                    for (int u = 0; u < rk.Units.Count; u++)
                    {
                        MsrUnitSnapshot un = rk.Units[u];
                        if (un.Kind != MsrUnitKind.FirewallAppliance1U) continue;
                        countShown++;

                        MsrFirewallAppliance app = un.UnitRef as MsrFirewallAppliance;
                        MsrFirewallNode node = default;
                        bool hasNode = fab != null && fab.TryGetFirewallNode(un.ReferenceId, out node);
                        bool isDed = app != null ? app.IsDedicated : (hasNode && node.IsDedicated);
                        int boundId = app != null ? app.BoundContractId : (hasNode ? node.BoundContractId : 0);
                        bool hasMod = app != null ? app.HasAnyInstalledFirewallModule : (un.FirewallCount > 0 || (hasNode && node.HasInstalledModule));
                        bool hasPin = app != null ? app.HasPin : (hasNode && node.HasPin);
                        bool wifiOn = app != null ? app.WirelessEnabled : (hasNode && node.WirelessEnabled);
                        float cap = hasNode ? node.InspectedGbps : un.Specs.FirewallInspectedGbps;

                        bool selectable = rackOnline && hasMod && isDed && boundId <= 0;
                        string statusTag;
                        if (!rackOnline) statusTag = "  [Rack Offline]";
                        else if (!hasMod) statusTag = "  [Empty — install FW module]";
                        else if (!isDed) statusTag = "  [Shared mode — switch to Dedicated in SDN]";
                        else if (boundId > 0)
                        {
                            MsrActiveContract bc = MsrHypervisorContext.FindActiveContract(boundId);
                            statusTag = bc != null ? $"  [Bound -> {bc.Title}]" : $"  [Bound #{boundId}]";
                        }
                        else
                        {
                            string l2Txt = (hasPin && !wifiOn) ? "L2 HARDENED" : (hasPin ? "PIN ON · WiFi ON" : "NO PIN");
                            statusTag = $"  ·  {cap:F0}G · {l2Txt}";
                        }

                        string lbl = $"{un.DisplayName} ({rk.DisplayName}){statusTag}##dedfw_{un.ReferenceId}";
                        if (ImGui.Selectable(lbl, ch.DedicatedFirewallRefId == un.ReferenceId, selectable ? ImGuiSelectableFlags.None : ImGuiSelectableFlags.Disabled))
                            ch.DedicatedFirewallRefId = un.ReferenceId;
                    }
                }

                if (countShown == 0)
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "No 1U Firewall Appliances installed on this site.");

                ImGui.EndCombo();
            }
        }

        private static void DrawSiteVlanCombo(
            MsrContractOffer o,
            MsrNetworkSnapshot targetSnap,
            MsrSiteNetworkConfig siteCfg,
            OfferDeployChoice ch)
        {
            string vlanPrev;
            if (ch.VlanId <= 0)
            {
                vlanPrev = "— Select Site VLAN —";
            }
            else
            {
                MsrVlanConfig curVlan = siteCfg != null ? siteCfg.GetVlan(ch.VlanId) : MsrVlanConfig.CreateDefault();
                vlanPrev = $"VLAN {curVlan.VlanId} ({curVlan.Name})";
            }

            if (MsrImGuiWidgets.BeginAutoCombo($"##DealVlanCombo_{o.OfferId}", vlanPrev, minWidth: 185f, maxWidth: 285f))
            {
                List<MsrVlanConfig> vlans = siteCfg != null && siteCfg.Vlans.Count > 0 ? siteCfg.Vlans : null;
                int count = vlans != null ? vlans.Count : 1;

                for (int i = 0; i < count; i++)
                {
                    MsrVlanConfig v = vlans != null ? vlans[i] : MsrVlanConfig.CreateDefault();
                    if (v == null) continue;

                    MsrActiveContract occ = null;
                    bool occupiedIso = v.TenancyMode == MsrVlanTenancyMode.SingleClientIsolated &&
                                       MsrGroupAdmissionService.TryFindSiteVlanOccupant(targetSnap, targetSnap.ScopeId, v.VlanId, 0, out occ);
                    string isoTag = v.TenancyMode == MsrVlanTenancyMode.SingleClientIsolated ? "Isolated" : "Shared";
                    string routeTag = MsrVeVlansView.FormatRoutingCompact(v.RoutingMode);
                    string qosTag = v.RoutingMode == MsrVlanRoutingMode.InternalSanOnly ? "0% WAN" : $"{v.WanQosCapPct}% WAN";
                    string occSuffix = occupiedIso ? $"  [Occupied: {occ.Title}]" : string.Empty;
                    string optLbl = $"VLAN {v.VlanId} · {v.Name}  [{routeTag} · {isoTag} · {qosTag}]{occSuffix}##dv_{v.VlanId}";

                    bool selected = ch.VlanId == v.VlanId;
                    if (ImGui.Selectable(optLbl, selected, occupiedIso ? ImGuiSelectableFlags.Disabled : ImGuiSelectableFlags.None))
                        ch.VlanId = v.VlanId;
                }

                ImGui.EndCombo();
            }
        }

        private void DrawHostAssignmentMatrix(
            MsrContractOffer o,
            MsrNetworkSnapshot targetSnap,
            MsrGroupSnapshot targetGrp,
            bool autoDrsUnlocked,
            int assignedSlots)
        {
            if (o.IsDedicatedGroup)
            {
                MsrImGuiWidgets.Badge("STEP 2 · AUTONOMOUS DEDICATED", MsrImGuiStyle.GetTierVec(4));
                ImGui.SameLine();
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary,
                    $"Dedicated client autonomously schedules and scales all VMs across Cluster '{targetGrp.GroupName}'.");
                return;
            }

            if (_eligibleHosts.Count == 0)
            {
                MsrImGuiWidgets.Badge("STEP 2 · 0 ACTIVE HOSTS", MsrImGuiStyle.TextSecondary);
                ImGui.SameLine();
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary,
                    $"No online Active compute hosts currently in '{targetGrp.GroupName}' — deployed VMs will wait offline until hosts come online.");
                return;
            }

            if (_eligibleHosts.Count == 1)
            {
                HostOptionInfo sole = _eligibleHosts[0];
                MsrImGuiWidgets.Badge("STEP 2 · SINGLE HOST", MsrImGuiStyle.AccentCyan);
                ImGui.SameLine();
                MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextSecondary,
                    $"All {_specBuf.Count} VM(s) bound to '{sole.ShortLabel}' · {sole.BaseFreeVcpu}v / {MsrHardwareSpecs.FormatCapacityGb(sole.BaseFreeRam)} free · {sole.AvgCpuGhz:F2} GHz · {sole.DelayMs:F0} ms{sole.WorkloadTags}");
                return;
            }

            // 2+ Active Compute Hosts -> Interactive Placement Matrix (starts blank; opt-in Auto-Fill if DRS unlocked)
            float sp = ImGui.GetStyle().ItemSpacing.x;
            string expandLbl = _expandIndividualVms
                ? $"Group by Role ({_roleRows.Count})##dm_exp"
                : $"Expand Individual VMs ({_specBuf.Count})##dm_exp";
            string autoLbl = "Auto-Fill (DRS)##dm_autofill";
            string clearLbl = "Clear##dm_clear";

            float rightW = MsrImGuiWidgets.MeasureButtonWidth(expandLbl);
            if (assignedSlots > 0) rightW += MsrImGuiWidgets.MeasureButtonWidth(clearLbl) + sp;
            if (autoDrsUnlocked) rightW += MsrImGuiWidgets.MeasureButtonWidth(autoLbl) + sp;

            string hdrBadge = $"STEP 2 · VM PLACEMENT ({assignedSlots}/{_specBuf.Count})";
            Vector4 hdrBadgeCol = assignedSlots >= _specBuf.Count ? MsrImGuiStyle.StatusOk : MsrImGuiStyle.AccentCyan;

            MsrImGuiWidgets.Badge(hdrBadge, hdrBadgeCol);
            ImGui.SameLine();
            MsrImGuiWidgets.TextEllipsis(
                MsrImGuiStyle.TextSecondary,
                autoDrsUnlocked
                    ? "Assign hosts manually or click Auto-Fill (DRS)"
                    : "Assign each role (or expand individual VMs) to a Compute Host",
                Mathf.Max(140f, ImGui.GetContentRegionAvail().x - rightW - 14f));

            ImGui.SameLine();
            MsrImGuiWidgets.AlignRight(rightW, minGap: 8f);
            if (autoDrsUnlocked)
            {
                if (MsrImGuiWidgets.Button(autoLbl, MsrImGuiStyle.TonePrimary))
                    ApplyAutoDrsFill(targetSnap, targetGrp, o);
                ImGui.SameLine();
            }
            if (assignedSlots > 0)
            {
                if (MsrImGuiWidgets.Button(clearLbl, MsrImGuiStyle.ToneDark))
                {
                    _slotHosts.Clear();
                    _slotPins.Clear();
                }
                ImGui.SameLine();
            }
            if (MsrImGuiWidgets.Button(expandLbl, MsrImGuiStyle.ToneDark))
                _expandIndividualVms = !_expandIndividualVms;

            ImGui.Spacing();

            ImGuiStylePtr st = ImGui.GetStyle();
            float pinColW = Mathf.Max(52f, ImGui.CalcTextSize("Pin").x + st.CellPadding.x * 2f + 16f);
            float specColW = Mathf.Max(148f, ImGui.CalcTextSize("99v · 999G · 99g (99G)").x + st.CellPadding.x * 2f + 6f);
            ImGuiTableFlags tblFlags = ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.BordersOuter | ImGuiTableFlags.RowBg |
                                       ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.PadOuterX;

            if (ImGui.BeginTable($"##OfferDeployMatrix_{o.OfferId}", 5, tblFlags))
            {
                ImGui.TableSetupColumn(_expandIndividualVms ? "VM Instance" : "Workload Role", ImGuiTableColumnFlags.WidthStretch, 0.80f);
                ImGui.TableSetupColumn("Per-Slot Spec", ImGuiTableColumnFlags.WidthFixed, specColW);
                ImGui.TableSetupColumn("Target Compute Host", ImGuiTableColumnFlags.WidthStretch, 1.25f);
                ImGui.TableSetupColumn("Host Live Telemetry", ImGuiTableColumnFlags.WidthStretch, 1.45f);
                ImGui.TableSetupColumn("Pin", ImGuiTableColumnFlags.WidthFixed, pinColW);
                MsrKit.TableHeaders();

                float rH = Mathf.Ceil(MsrImGuiWidgets.FrameHeight + 8f);
                if (_expandIndividualVms)
                {
                    for (int s = 0; s < _specBuf.Count; s++)
                        DrawSingleSlotRow(s, _specBuf[s], rH);
                }
                else
                {
                    for (int r = 0; r < _roleRows.Count; r++)
                        DrawRoleGroupRow(r, _roleRows[r], rH);
                }
                ImGui.EndTable();
            }
        }

        private void DrawSingleSlotRow(int slotIdx, in MsrVmSpec spec, float rowH)
        {
            ImGui.PushID($"dms_{slotIdx}");
            ImGui.TableNextRow(ImGuiTableRowFlags.None, rowH);

            ImGui.TableSetColumnIndex(0);
            string tag = MsrContractGenerator.GetVmClassTag(spec.Class);
            MsrImGuiWidgets.Badge(tag, MsrConsoleFormatters.GetVmClassColor(spec.Class));
            ImGui.SameLine(0f, 5f);
            MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextPrimary, $"{spec.Role}-{slotIdx + 1:00}");

            ImGui.TableSetColumnIndex(1);
            DrawSpecCell(spec, slotCount: 1);

            ImGui.TableSetColumnIndex(2);
            _slotHosts.TryGetValue(slotIdx, out long curHostId);
            HostOptionInfo selHost = FindHostOption(curHostId);
            string hostPrev = selHost != null ? selHost.ShortLabel : "— Select Host —";

            ImGui.SetNextItemWidth(-1f);
            if (ImGui.BeginCombo("##hSel", hostPrev))
            {
                if (ImGui.Selectable("(Unassigned)##hNone", curHostId == 0L))
                    _slotHosts.Remove(slotIdx);

                for (int h = 0; h < _eligibleHosts.Count; h++)
                {
                    HostOptionInfo opt = _eligibleHosts[h];
                    if (ImGui.Selectable($"{opt.RichOptionLabel}##ho_{opt.UnitRefId}", opt.UnitRefId == curHostId))
                        _slotHosts[slotIdx] = opt.UnitRefId;
                }
                ImGui.EndCombo();
            }

            ImGui.TableSetColumnIndex(3);
            FormatRawHostTelemetry(spec, selHost, out Vector4 telCol, out string telTxt);
            MsrImGuiWidgets.TextEllipsis(telCol, telTxt);

            ImGui.TableSetColumnIndex(4);
            bool pin = _slotPins.TryGetValue(slotIdx, out bool p) && p;
            if (ImGui.Checkbox("##pin", ref pin))
                _slotPins[slotIdx] = pin;

            ImGui.PopID();
        }

        private void DrawRoleGroupRow(int roleIdx, RoleGroupRow row, float rowH)
        {
            if (row.SlotIndices.Count == 0) return;
            MsrVmSpec rep = _specBuf[row.SlotIndices[0]];

            ImGui.PushID($"dmr_{roleIdx}");
            ImGui.TableNextRow(ImGuiTableRowFlags.None, rowH);

            ImGui.TableSetColumnIndex(0);
            string tag = MsrContractGenerator.GetVmClassTag(row.Class);
            MsrImGuiWidgets.Badge(tag, MsrConsoleFormatters.GetVmClassColor(row.Class));
            ImGui.SameLine(0f, 5f);
            MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextPrimary, $"{row.Role} (x{row.SlotIndices.Count})");

            ImGui.TableSetColumnIndex(1);
            DrawSpecCell(rep, row.SlotIndices.Count);

            ImGui.TableSetColumnIndex(2);
            long firstHost = _slotHosts.TryGetValue(row.SlotIndices[0], out long h0) ? h0 : 0L;
            bool mixedHosts = false;
            bool allPinned = true;
            for (int k = 0; k < row.SlotIndices.Count; k++)
            {
                int si = row.SlotIndices[k];
                long hk = _slotHosts.TryGetValue(si, out long hv) ? hv : 0L;
                if (hk != firstHost) mixedHosts = true;
                if (!(_slotPins.TryGetValue(si, out bool pk) && pk)) allPinned = false;
            }

            HostOptionInfo commonHost = !mixedHosts ? FindHostOption(firstHost) : null;
            string hostPrev = mixedHosts
                ? "(Split across hosts)"
                : (commonHost != null ? commonHost.ShortLabel : "— Select Host —");

            ImGui.SetNextItemWidth(-1f);
            if (ImGui.BeginCombo("##hrSel", hostPrev))
            {
                if (ImGui.Selectable("(Unassigned)##hrNone", !mixedHosts && firstHost == 0L))
                {
                    for (int k = 0; k < row.SlotIndices.Count; k++)
                        _slotHosts.Remove(row.SlotIndices[k]);
                }

                for (int h = 0; h < _eligibleHosts.Count; h++)
                {
                    HostOptionInfo opt = _eligibleHosts[h];
                    bool isSel = !mixedHosts && opt.UnitRefId == firstHost;
                    if (ImGui.Selectable($"{opt.RichOptionLabel}##hro_{opt.UnitRefId}", isSel))
                    {
                        for (int k = 0; k < row.SlotIndices.Count; k++)
                            _slotHosts[row.SlotIndices[k]] = opt.UnitRefId;
                    }
                }
                ImGui.EndCombo();
            }

            ImGui.TableSetColumnIndex(3);
            if (mixedHosts)
            {
                int assignedInRole = 0;
                for (int k = 0; k < row.SlotIndices.Count; k++)
                {
                    if (_slotHosts.TryGetValue(row.SlotIndices[k], out long hk) && hk != 0L)
                        assignedInRole++;
                }
                MsrImGuiWidgets.TextEllipsis(
                    assignedInRole < row.SlotIndices.Count ? MsrImGuiStyle.TextMuted : MsrImGuiStyle.TextSecondary,
                    $"Split across hosts ({assignedInRole}/{row.SlotIndices.Count} assigned — Expand VMs to inspect)");
            }
            else
            {
                FormatRawHostTelemetry(rep, commonHost, out Vector4 telCol, out string telTxt);
                MsrImGuiWidgets.TextEllipsis(telCol, telTxt);
            }

            ImGui.TableSetColumnIndex(4);
            if (ImGui.Checkbox("##pinR", ref allPinned))
            {
                for (int k = 0; k < row.SlotIndices.Count; k++)
                    _slotPins[row.SlotIndices[k]] = allPinned;
            }

            ImGui.PopID();
        }

        private static void DrawSpecCell(in MsrVmSpec spec, int slotCount)
        {
            string gpu = spec.GpuCores > 0 ? $" · {spec.GpuCores}g({spec.GpuVramGb}G)" : string.Empty;
            string prefix = slotCount > 1 ? "ea " : string.Empty;
            MsrImGuiWidgets.TextEllipsis(
                MsrImGuiStyle.TextSecondary,
                $"{prefix}{spec.CpuCores}v · {spec.RamGb}G{gpu}");
        }

        private void FormatRawHostTelemetry(
            in MsrVmSpec slotSpec,
            HostOptionInfo host,
            out Vector4 color,
            out string text)
        {
            if (host == null)
            {
                color = MsrImGuiStyle.TextMuted;
                text = "Unassigned";
                return;
            }

            _pendingAddCpu.TryGetValue(host.UnitRefId, out int addCpu);
            _pendingAddRam.TryGetValue(host.UnitRefId, out int addRam);
            _pendingAddGpu.TryGetValue(host.UnitRefId, out int addGpu);
            _pendingAddVram.TryGetValue(host.UnitRefId, out int addVram);

            int remVcpu = host.BaseFreeVcpu - addCpu;
            int remRam = host.BaseFreeRam - addRam;
            int remVgpu = host.BaseFreeVgpu - addGpu;
            int remVram = host.BaseFreeVram - addVram;

            bool negative = remVcpu < 0 || remRam < 0 || (slotSpec.GpuCores > 0 && (remVgpu < 0 || remVram < 0));
            string gpuPart = slotSpec.GpuCores > 0
                ? $" · GPU {host.AvgGpuGhz:F1}GHz ({remVgpu}g/{remVram}G)"
                : string.Empty;

            color = negative ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.TextSecondary;
            text = $"{host.AvgCpuGhz:F2} GHz · {host.DelayMs:F0} ms{host.WorkloadTags}  ·  Post: {remVcpu}v / {remRam}G{gpuPart}";
        }

        private OfferDeployChoice GetOrCreateChoice(MsrConsoleContext ctx, MsrContractOffer offer)
        {
            if (!_choices.TryGetValue(offer.OfferId, out OfferDeployChoice ch))
            {
                ch = new OfferDeployChoice
                {
                    ScopeId = ctx.Snapshot.ScopeId,
                    ClusterName = string.Empty,
                    VlanId = 0
                };
                _choices[offer.OfferId] = ch;
            }
            return ch;
        }

        private static MsrNetworkSnapshot ResolveSiteSnapshot(MsrConsoleContext ctx, OfferDeployChoice ch)
        {
            if (ch.ScopeId == 0L || ch.ScopeId == ctx.Snapshot.ScopeId)
            {
                ch.ScopeId = ctx.Snapshot.ScopeId;
                return ctx.Snapshot;
            }
            for (int i = 0; i < ctx.LinkedSites.Count; i++)
            {
                MsrLinkedSiteSnapshot ls = ctx.LinkedSites[i];
                if (ls.IsUp && ls.Snapshot != null && ls.ScopeId == ch.ScopeId)
                    return ls.Snapshot;
            }
            ch.ScopeId = ctx.Snapshot.ScopeId;
            ch.ClusterName = string.Empty;
            ch.VlanId = 0;
            return ctx.Snapshot;
        }

        private void CollectSiteClusterOptions(MsrConsoleContext ctx)
        {
            _siteClusters.Clear();
            MsrNetworkSnapshot localSnap = ctx.Snapshot;
            if (localSnap != null)
            {
                for (int g = 0; g < localSnap.Groups.Count; g++)
                {
                    _siteClusters.Add(new SiteClusterOption
                    {
                        Snap = localSnap,
                        Group = localSnap.Groups[g],
                        SiteLabel = localSnap.NetworkName,
                        IsRemote = false
                    });
                }
            }

            for (int i = 0; i < ctx.LinkedSites.Count; i++)
            {
                MsrLinkedSiteSnapshot ls = ctx.LinkedSites[i];
                if (!ls.IsUp || ls.Snapshot == null) continue;
                for (int g = 0; g < ls.Snapshot.Groups.Count; g++)
                {
                    _siteClusters.Add(new SiteClusterOption
                    {
                        Snap = ls.Snapshot,
                        Group = ls.Snapshot.Groups[g],
                        SiteLabel = ls.SiteName,
                        IsRemote = true
                    });
                }
            }
        }

        private void BuildOfferSpecsAndRoles(MsrContractOffer o)
        {
            _specBuf.Clear();
            for (int s = 0; s < o.StartVms; s++)
            {
                _specBuf.Add(MsrContractGenerator.ComputeVmSpecForSlot(
                    o.Path, o.Title, s, o.StartVms,
                    o.VmCpuCores, o.VmRamGb, o.VmGpuCores, o.VmGpuVramGb,
                    o.VmStorageTb, o.VmStorageIoGbps, o.VmWanGbps));
            }

            _roleRows.Clear();
            for (int s = 0; s < _specBuf.Count; s++)
            {
                MsrVmSpec sp = _specBuf[s];
                RoleGroupRow match = null;
                for (int r = 0; r < _roleRows.Count; r++)
                {
                    RoleGroupRow cand = _roleRows[r];
                    if (cand.Class == sp.Class &&
                        cand.CpuCores == sp.CpuCores &&
                        cand.RamGb == sp.RamGb &&
                        cand.GpuCores == sp.GpuCores &&
                        cand.GpuVramGb == sp.GpuVramGb &&
                        string.Equals(cand.Role, sp.Role, StringComparison.OrdinalIgnoreCase))
                    {
                        match = cand;
                        break;
                    }
                }
                if (match == null)
                {
                    match = new RoleGroupRow
                    {
                        Role = sp.Role,
                        Class = sp.Class,
                        CpuCores = sp.CpuCores,
                        RamGb = sp.RamGb,
                        GpuCores = sp.GpuCores,
                        GpuVramGb = sp.GpuVramGb
                    };
                    _roleRows.Add(match);
                }
                match.SlotIndices.Add(s);
            }
        }

        private void EnsureHostCache(
            MsrContractOffer o,
            MsrNetworkSnapshot targetSnap,
            MsrGroupSnapshot targetGrp)
        {
            int stateRev = MsrHypervisorEngine.StateRevision;
            string clusName = targetGrp != null ? targetGrp.GroupName : string.Empty;
            if (_cachedHostRev != stateRev ||
                _cachedHostScopeId != targetSnap.ScopeId ||
                !string.Equals(_cachedHostCluster, clusName, StringComparison.OrdinalIgnoreCase))
            {
                RebuildEligibleHosts(targetSnap, targetGrp);
                _cachedHostRev = stateRev;
                _cachedHostScopeId = targetSnap.ScopeId;
                _cachedHostCluster = clusName;
            }

            int hostSig = 17;
            for (int i = 0; i < _eligibleHosts.Count; i++)
                hostSig = unchecked(hostSig * 31 + _eligibleHosts[i].UnitRefId.GetHashCode());

            bool contextChanged = _matrixOfferId != o.OfferId ||
                                  _matrixScopeId != targetSnap.ScopeId ||
                                  !string.Equals(_matrixCluster, clusName, StringComparison.OrdinalIgnoreCase) ||
                                  _matrixHostSig != hostSig;

            if (contextChanged)
            {
                _matrixOfferId = o.OfferId;
                _matrixScopeId = targetSnap.ScopeId;
                _matrixCluster = clusName;
                _matrixHostSig = hostSig;

                _slotHosts.Clear();
                _slotPins.Clear();

                // Auto-bind ONLY when there is literally 1 compute host (no choice to make).
                // For 2+ hosts, slots start blank so the operator chooses hosts or clicks Auto-Fill (DRS).
                if (!o.IsDedicatedGroup && targetGrp != null && _eligibleHosts.Count == 1)
                {
                    long soleId = _eligibleHosts[0].UnitRefId;
                    for (int s = 0; s < _specBuf.Count; s++)
                        _slotHosts[s] = soleId;
                }
            }
        }

        private void ApplyAutoDrsFill(MsrNetworkSnapshot targetSnap, MsrGroupSnapshot targetGrp, MsrContractOffer o)
        {
            _slotHosts.Clear();
            Dictionary<int, long> suggested = MsrVmPlacementScheduler.SuggestLatencyAwareInitialHosts(targetSnap, targetGrp, o, _specBuf);
            if (suggested == null) return;
            foreach (var kv in suggested)
                _slotHosts[kv.Key] = kv.Value;
        }

        private void RebuildEligibleHosts(MsrNetworkSnapshot targetSnap, MsrGroupSnapshot targetGrp)
        {
            _eligibleHosts.Clear();
            if (targetSnap == null || targetGrp == null) return;

            int overcommitCap = MsrHypervisorEngine.GetGroupOvercommitRatio(targetSnap.ScopeId, targetGrp.GroupName);
            List<MsrActiveContract> contracts = MsrHypervisorEngine.GetContractsForSnapshot(targetSnap);

            for (int i = 0; i < targetGrp.Members.Count; i++)
            {
                MsrGroupMemberSnapshot m = targetGrp.Members[i];
                if (m.Unit == null || !m.Unit.IsCompute || m.Rack == null || !m.Rack.IsOnline || m.Rack.IsHalted) continue;
                if (m.Unit.MaintenanceState != MsrHostMaintenanceState.Active) continue;

                long hid = m.Unit.ReferenceId;
                int maxVcpu = m.Unit.Specs.CpuCores * overcommitCap;
                int maxVgpu = m.Unit.Specs.GpuCores * overcommitCap;
                int freeVcpu = maxVcpu;
                int freeRam = m.Unit.Specs.RamGb;
                int freeVgpu = maxVgpu;
                int freeVram = m.Unit.Specs.GpuVramGb;
                int liveVms = 0;
                bool hasBatch = false;
                bool hasLat = false;
                bool hasDay = false;
                bool hasNight = false;

                for (int ci = 0; ci < contracts.Count; ci++)
                {
                    MsrActiveContract c = contracts[ci];
                    if (c.Phase == MsrContractPhase.Terminating && !c.IsInOffboardNotice) continue;
                    bool onThisHost = false;
                    for (int vi = 0; vi < c.Vms.Count; vi++)
                    {
                        MsrVmInstance vm = c.Vms[vi];
                        if (vm.Status == MsrVmStatus.ShuttingDown || vm.HostComputeRefId != hid) continue;
                        onThisHost = true;
                        liveVms++;
                        freeVcpu -= vm.CpuCores;
                        freeRam -= vm.RamGb;
                        freeVgpu -= vm.GpuCores;
                        freeVram -= vm.GpuVramGb;
                    }
                    if (onThisHost)
                    {
                        if (c.Archetype == MsrWorkloadArchetype.ThroughputBatch) hasBatch = true;
                        if (c.Archetype == MsrWorkloadArchetype.LatencyCritical) hasLat = true;
                        if (c.DiurnalProfile == MsrDiurnalProfile.DayPeak) hasDay = true;
                        if (c.DiurnalProfile == MsrDiurnalProfile.OffPeak) hasNight = true;
                    }
                }

                string shortLbl = m.Unit.Kind == MsrUnitKind.BladeCompute && m.Unit.BladeBayIndex >= 0
                    ? $"B{m.Unit.BladeBayIndex + 1} · {m.Unit.DisplayName} ({m.Rack.DisplayName})"
                    : $"{m.Unit.DisplayName} ({m.Rack.DisplayName} · {MsrConsoleFormatters.FormatUnitURange(m.Unit)})";
                float delayMs = Math.Max(m.Unit.HostCpuDelayMs, m.Unit.HostGpuDelayMs);

                string tags = string.Empty;
                if (hasBatch) tags += " [BATCH]";
                if (hasLat) tags += " [LAT]";
                if (hasDay) tags += " [DAY]";
                if (hasNight) tags += " [NIGHT]";

                string gpuPart = maxVgpu > 0 ? $" / {freeVgpu}g ({freeVram}G)" : string.Empty;
                string rich = $"{shortLbl}  ·  Free {Math.Max(0, freeVcpu)}v / {Math.Max(0, freeRam)}G{gpuPart}  ·  {m.Unit.Specs.AvgCpuClockGhz:F2} GHz  ·  {delayMs:F0}ms{tags}";

                _eligibleHosts.Add(new HostOptionInfo
                {
                    UnitRefId = hid,
                    RackRefId = m.Rack.ReferenceId,
                    ShortLabel = shortLbl,
                    RichOptionLabel = rich,
                    MaxVcpu = maxVcpu,
                    BaseFreeVcpu = freeVcpu,
                    CapRam = m.Unit.Specs.RamGb,
                    BaseFreeRam = freeRam,
                    MaxVgpu = maxVgpu,
                    BaseFreeVgpu = freeVgpu,
                    BaseFreeVram = freeVram,
                    AvgCpuGhz = m.Unit.Specs.AvgCpuClockGhz,
                    AvgGpuGhz = m.Unit.Specs.AvgGpuClockGhz,
                    DelayMs = delayMs,
                    LiveCustVmCount = liveVms,
                    WorkloadTags = tags
                });
            }
        }

        private HostOptionInfo FindHostOption(long unitRefId)
        {
            if (unitRefId == 0L) return null;
            for (int i = 0; i < _eligibleHosts.Count; i++)
            {
                if (_eligibleHosts[i].UnitRefId == unitRefId)
                    return _eligibleHosts[i];
            }
            return null;
        }

        private void RecomputePendingHostUsage(out int assignedSlots)
        {
            _pendingAddCpu.Clear();
            _pendingAddRam.Clear();
            _pendingAddGpu.Clear();
            _pendingAddVram.Clear();
            assignedSlots = 0;

            for (int s = 0; s < _specBuf.Count; s++)
            {
                if (!_slotHosts.TryGetValue(s, out long hid) || hid == 0L) continue;
                if (FindHostOption(hid) == null) continue;

                assignedSlots++;
                MsrVmSpec sp = _specBuf[s];
                _pendingAddCpu[hid] = (_pendingAddCpu.TryGetValue(hid, out int c) ? c : 0) + sp.CpuCores;
                _pendingAddRam[hid] = (_pendingAddRam.TryGetValue(hid, out int r) ? r : 0) + sp.RamGb;
                _pendingAddGpu[hid] = (_pendingAddGpu.TryGetValue(hid, out int g) ? g : 0) + sp.GpuCores;
                _pendingAddVram[hid] = (_pendingAddVram.TryGetValue(hid, out int v) ? v : 0) + sp.GpuVramGb;
            }
        }
    }
}
