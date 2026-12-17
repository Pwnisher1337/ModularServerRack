using System;
using System.Collections.Generic;
using ImGuiNET;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Offer Deal Sheet Deployment Matrix:
    /// Row 1 selects Target (Site, Cluster), displays SAN Pool, selects Target VLAN
    /// (including [+ Auto-Create Isolated VLAN]), and triggers Accept &amp; Deploy.
    /// Row 2 renders the Initial VM Host Assignment Matrix (1-host auto-bind, Dedicated
    /// autonomous notice, manual role/VM host assignment pre-Auto-DRS with physics hints,
    /// or latency-aware auto-fill post-Auto-DRS).
    /// </summary>
    internal sealed class MsrDeploymentMatrixView
    {
        private sealed class OfferDeployChoice
        {
            public long ScopeId;
            public string ClusterName = string.Empty;
            public int VlanId = 1;
            public bool AutoCreateIsoVlan;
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
            public bool HasBatch;
            public bool HasLatCrit;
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

        private readonly Dictionary<long, int> _pendingAddCpu = new Dictionary<long, int>();
        private readonly Dictionary<long, int> _pendingAddRam = new Dictionary<long, int>();
        private readonly Dictionary<long, int> _pendingAddGpu = new Dictionary<long, int>();
        private readonly Dictionary<long, int> _pendingAddVram = new Dictionary<long, int>();
        private readonly Dictionary<long, int> _pendingAddVms = new Dictionary<long, int>();

        private int _matrixOfferId;
        private long _matrixScopeId;
        private string _matrixCluster = string.Empty;
        private bool _matrixAutoDrsUnlocked;
        private int _matrixHostSig;
        private bool _expandIndividualVms;

        private int _cachedHostRev = -1;
        private long _cachedHostScopeId;
        private string _cachedHostCluster = string.Empty;

        private readonly List<MsrChecklistRow> _preflightRows = new List<MsrChecklistRow>(12);
        private readonly List<MsrChecklistRow> _preflightFails = new List<MsrChecklistRow>(8);

        public void SeedChoice(int offerId, long scopeId, string clusterName, int vlanId, bool autoIso)
        {
            if (offerId <= 0) return;
            _choices[offerId] = new OfferDeployChoice
            {
                ScopeId = scopeId,
                ClusterName = clusterName ?? string.Empty,
                VlanId = vlanId <= 1 ? 1 : vlanId,
                AutoCreateIsoVlan = autoIso
            };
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
            _matrixOfferId = 0;
            _matrixScopeId = 0L;
            _matrixCluster = string.Empty;
            _matrixAutoDrsUnlocked = false;
            _matrixHostSig = 0;
            _expandIndividualVms = false;
            _cachedHostRev = -1;
            _cachedHostScopeId = 0L;
            _cachedHostCluster = string.Empty;
        }

        public static bool FindBestVlanForCluster(
            MsrNetworkSnapshot snap,
            MsrContractOffer offer,
            string clusterName,
            out int vlanId,
            out bool autoCreateIsoVlan)
        {
            vlanId = 1;
            autoCreateIsoVlan = false;
            if (snap == null || offer == null || string.IsNullOrEmpty(clusterName))
                return false;

            bool usesWan = OfferUsesExternalWan(offer);
            bool needIso = offer.IsDedicatedGroup || offer.RequiresBlackBoxL2;
            MsrVeClusterConfig cfg = MsrHypervisorEngine.FindClusterConfig(snap.ScopeId, clusterName);

            if (!needIso)
            {
                if (MsrGroupAdmissionService.CanContractUseVlan(
                        snap, clusterName, 1, false,
                        offer.RequiresPinFirewall, offer.RequiresBlackBoxL2, offer.IsDedicatedGroup,
                        usesWan, 0, out _))
                {
                    vlanId = 1;
                    return true;
                }
            }

            if (cfg != null)
            {
                for (int i = 0; i < cfg.Vlans.Count; i++)
                {
                    MsrVlanConfig v = cfg.Vlans[i];
                    if (v == null) continue;
                    if (needIso && v.TenancyMode != MsrVlanTenancyMode.SingleClientIsolated) continue;
                    if (MsrGroupAdmissionService.CanContractUseVlan(
                            snap, clusterName, v.VlanId, false,
                            offer.RequiresPinFirewall, offer.RequiresBlackBoxL2, offer.IsDedicatedGroup,
                            usesWan, 0, out _))
                    {
                        vlanId = v.VlanId;
                        return true;
                    }
                }
            }

            if (needIso && MsrGroupAdmissionService.CanContractUseVlan(
                    snap, clusterName, 1, true,
                    offer.RequiresPinFirewall, offer.RequiresBlackBoxL2, offer.IsDedicatedGroup,
                    usesWan, 0, out _))
            {
                vlanId = 1;
                autoCreateIsoVlan = true;
                return true;
            }

            if (needIso)
                autoCreateIsoVlan = true;
            return false;
        }

        public void ResolveSelection(
            MsrConsoleContext ctx,
            MsrContractOffer offer,
            long fallbackScopeId,
            string fallbackCluster,
            int fallbackVlanId,
            bool fallbackAutoIso,
            out MsrNetworkSnapshot targetSnap,
            out string targetCluster,
            out int targetVlanId,
            out bool autoCreateIsoVlan)
        {
            targetSnap = ctx?.Snapshot;
            targetCluster = string.Empty;
            targetVlanId = 1;
            autoCreateIsoVlan = false;
            if (ctx == null || ctx.Snapshot == null || offer == null) return;

            if (!_choices.TryGetValue(offer.OfferId, out OfferDeployChoice ch))
            {
                ch = new OfferDeployChoice
                {
                    ScopeId = fallbackScopeId != 0L ? fallbackScopeId : ctx.Snapshot.ScopeId,
                    ClusterName = fallbackCluster ?? string.Empty,
                    VlanId = fallbackVlanId <= 1 ? 1 : fallbackVlanId,
                    AutoCreateIsoVlan = fallbackAutoIso
                };
                _choices[offer.OfferId] = ch;
            }

            // Validate selected site is still local or UP linked site
            MsrNetworkSnapshot resolvedSnap = null;
            if (ch.ScopeId == 0L || ch.ScopeId == ctx.Snapshot.ScopeId)
            {
                resolvedSnap = ctx.Snapshot;
                ch.ScopeId = ctx.Snapshot.ScopeId;
            }
            else
            {
                for (int i = 0; i < ctx.LinkedSites.Count; i++)
                {
                    MsrLinkedSiteSnapshot ls = ctx.LinkedSites[i];
                    if (ls.IsUp && ls.Snapshot != null && ls.ScopeId == ch.ScopeId)
                    {
                        resolvedSnap = ls.Snapshot;
                        break;
                    }
                }
            }

            if (resolvedSnap == null)
            {
                resolvedSnap = (fallbackScopeId != 0L ? ctx.GetSiteSnapshot(fallbackScopeId) : null) ?? ctx.Snapshot;
                ch.ScopeId = resolvedSnap.ScopeId;
                ch.ClusterName = string.Empty;
            }

            if (string.IsNullOrEmpty(ch.ClusterName) || MsrConsoleContext.FindGroup(resolvedSnap, ch.ClusterName) == null)
            {
                if (!string.IsNullOrEmpty(fallbackCluster) && MsrConsoleContext.FindGroup(resolvedSnap, fallbackCluster) != null)
                {
                    ch.ClusterName = fallbackCluster;
                }
                else
                {
                    string picked = string.Empty;
                    for (int g = 0; g < resolvedSnap.Groups.Count; g++)
                    {
                        if (resolvedSnap.Groups[g].Role != MsrClusterRole.ResearchLab)
                        {
                            picked = resolvedSnap.Groups[g].GroupName;
                            break;
                        }
                    }
                    ch.ClusterName = !string.IsNullOrEmpty(picked)
                        ? picked
                        : (resolvedSnap.Groups.Count > 0 ? resolvedSnap.Groups[0].GroupName : string.Empty);
                }

                if (!string.IsNullOrEmpty(ch.ClusterName))
                {
                    FindBestVlanForCluster(resolvedSnap, offer, ch.ClusterName, out int bv, out bool bIso);
                    ch.VlanId = bv;
                    ch.AutoCreateIsoVlan = bIso;
                }
            }

            // Ensure chosen VLAN still exists on cluster (fallback to Auto-Create or VLAN 1)
            if (!ch.AutoCreateIsoVlan && ch.VlanId > 1 && !string.IsNullOrEmpty(ch.ClusterName))
            {
                MsrVeClusterConfig cfg = MsrHypervisorEngine.FindClusterConfig(resolvedSnap.ScopeId, ch.ClusterName);
                if (cfg == null || cfg.FindVlan(ch.VlanId) == null)
                {
                    FindBestVlanForCluster(resolvedSnap, offer, ch.ClusterName, out int bv, out bool bIso);
                    ch.VlanId = bv;
                    ch.AutoCreateIsoVlan = bIso;
                }
            }

            targetSnap = resolvedSnap;
            targetCluster = ch.ClusterName;
            targetVlanId = ch.VlanId;
            autoCreateIsoVlan = ch.AutoCreateIsoVlan;
        }

        /// <summary>
        /// Renders the full 3-step Contract Onboarding &amp; Provisioning Workbench inside <see cref="MsrContractDeployPopup"/>.
        /// Returns true if the modal should close (either deployed, cancelled, or navigated away to fix a blocker).
        /// </summary>
        public bool DrawOnboardingWorkbench(
            MsrConsoleContext ctx,
            MsrContractOffer o,
            long fallbackScopeId,
            string fallbackCluster,
            int fallbackVlanId,
            bool fallbackAutoIso,
            ref MsrTimedBanner feedback,
            out bool deployedNow)
        {
            deployedNow = false;
            if (ctx == null || ctx.Snapshot == null || o == null) return false;

            ResolveSelection(
                ctx, o, fallbackScopeId, fallbackCluster, fallbackVlanId, fallbackAutoIso,
                out MsrNetworkSnapshot targetSnap, out string targetCluster, out int targetVlanId, out bool autoCreateIsoVlan);
            if (targetSnap == null) targetSnap = ctx.Snapshot;

            CollectSiteClusterOptions(ctx);
            MsrGroupSnapshot targetGrp = MsrConsoleContext.FindGroup(targetSnap, targetCluster);
            MsrVmAggregateSpec startAgg = MsrContractGenerator.ComputeOfferAggregate(o, o.StartVms);

            string rejectReason = string.Empty;
            bool canAccept = !string.IsNullOrEmpty(targetCluster) &&
                             MsrHypervisorEngine.CanAcceptOffer(targetSnap, o, targetCluster, targetVlanId, autoCreateIsoVlan, out rejectReason);
            if (string.IsNullOrEmpty(targetCluster))
                rejectReason = "Create an MSR-VE Cluster first";

            BuildOfferSpecsAndRoles(o);
            EnsureHostCacheAndAutoFill(ctx, o, targetSnap, targetGrp);

            int assignedSlots = 0;
            bool hasCapacityOverflow = false;
            bool autoDrsUnlocked = MsrResearchEngine.IsUnlocked(MsrResearchNodeId.AutoDrs);
            if (!o.IsDedicatedGroup && _eligibleHosts.Count >= 1)
                RecomputePendingHostUsage(out assignedSlots, out hasCapacityOverflow);

            bool needsManualPlacement = !o.IsDedicatedGroup && _eligibleHosts.Count >= 2 && !autoDrsUnlocked;
            bool allSlotsAssigned = assignedSlots >= _specBuf.Count;
            bool canDeployNow = canAccept &&
                                !hasCapacityOverflow &&
                                (o.IsDedicatedGroup || _eligibleHosts.Count <= 1 || allSlotsAssigned);

            string deployBlocker = !canAccept
                ? rejectReason
                : hasCapacityOverflow
                    ? "Resolve red host capacity overflow in Step 2 below"
                    : (needsManualPlacement && !allSlotsAssigned)
                        ? $"Assign all {_specBuf.Count} VM slots ({assignedSlots}/{_specBuf.Count} assigned) in Step 2 below"
                        : string.Empty;

            bool shouldClose = false;
            MsrTimedBanner localFeedback = feedback;
            bool localDeployed = false;

            // =================================================================
            // 0. TOP CONTRACT SUMMARY STRIP
            // =================================================================
            DrawContractSummaryStrip(o, targetSnap, startAgg, canDeployNow, needsManualPlacement, assignedSlots);
            ImGui.Spacing();

            // =================================================================
            // 1. STEP 1 — TARGET SITE, CLUSTER, VLAN & PRE-FLIGHT CHECKS
            // =================================================================
            DrawTargetInfrastructureCard(
                ctx, o, targetSnap, targetGrp, targetCluster, targetVlanId, autoCreateIsoVlan,
                startAgg, canAccept, ref shouldClose);

            ImGui.Spacing();
            MsrContractCompatChecklist.DrawCompactPreflightStrip(
                ctx, targetSnap, o, targetCluster, targetVlanId, autoCreateIsoVlan,
                startAgg, canAccept, rejectReason, _preflightRows, _preflightFails,
                onNavigatedAway: () => shouldClose = true);

            ImGui.Spacing();

            // =================================================================
            // 2. STEP 2 — SCROLLABLE INITIAL VM HOST PLACEMENT MATRIX
            // =================================================================
            float footerReserve = 76f + MsrImGuiWidgets.LineHeight + 16f;
            float matrixAvailH = Mathf.Max(130f, ImGui.GetContentRegionAvail().y - footerReserve);
            if (ImGui.BeginChild("##ContractDeployMatrixScroll", new Vector2(0f, matrixAvailH), false))
            {
                if (targetGrp != null)
                {
                    DrawHostAssignmentMatrix(ctx, o, targetSnap, targetGrp, autoDrsUnlocked, assignedSlots);
                }
                else
                {
                    MsrImGuiWidgets.InfoBox(
                        "DeployNoClusterBox",
                        "No Target MSR-VE Cluster Selected",
                        "Create an MSR-VE Cluster with online Compute & SAN Storage hardware to configure VM placement.",
                        MsrImGuiStyle.StatusWarn);
                }
            }
            ImGui.EndChild();

            ImGui.Spacing();

            // =================================================================
            // 3. STEP 3 — LIVE IMPACT FOOTER & ACCEPT ACTION
            // =================================================================
            Vector4 footAccent = canDeployNow ? MsrImGuiStyle.StatusOk : MsrImGuiStyle.StatusWarn;
            float wanGBps = targetSnap.TotalWanBandwidthGbps / 8f;
            string etaShort = wanGBps > 0.001f ? MsrConsoleFormatters.FormatEta(o.InitialDownloadGb, wanGBps) : "No WAN";

            MsrImGuiWidgets.FramedCard(
                $"DeployFooter_{o.OfferId}",
                MsrImGuiStyle.CardBg,
                footAccent,
                footAccent,
                4f,
                padR =>
                {
                    float sp = ImGui.GetStyle().ItemSpacing.x;
                    string cancelLbl = "Cancel##DeployCancelBtn";
                    string accLbl = $"Accept & Deploy ({o.InitialDownloadGb:F1} GB)##DeployAcc_{o.OfferId}";
                    float cancelW = MsrImGuiWidgets.MeasureButtonWidth(cancelLbl);
                    float accW = MsrImGuiWidgets.MeasureButtonWidth(accLbl);
                    float btnsW = cancelW + sp + accW + 4f;
                    float leftBudget = Mathf.Max(140f, ImGui.GetContentRegionAvail().x - btnsW - padR - 12f);

                    if (canDeployNow)
                    {
                        string siteTag = ctx.HasUpLinkedSites ? $"{targetSnap.NetworkName} · " : string.Empty;
                        string vlanTag = autoCreateIsoVlan ? "Auto-Isolated VLAN" : $"VLAN {targetVlanId}";
                        string gpuTxt = startAgg.GpuCores > 0 ? $", {startAgg.GpuCores} vGPU" : string.Empty;
                        string summary = $"Deploy {o.StartVms} VM(s) -> {siteTag}{targetCluster} ({vlanTag})  ·  +{startAgg.CpuCores} vCPU, {MsrHardwareSpecs.FormatCapacityGb(startAgg.RamGb)}{gpuTxt}, {MsrHardwareSpecs.FormatStorageTb(o.StartTotalStorageTb)} SAN  ·  DL ~{etaShort}";
                        MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextPrimary, summary, leftBudget);
                    }
                    else
                    {
                        MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.StatusWarn, $"Blocked: {deployBlocker}", leftBudget);
                    }

                    ImGui.SameLine();
                    MsrImGuiWidgets.AlignRight(btnsW + padR, minGap: 8f);

                    if (MsrImGuiWidgets.Button(cancelLbl, MsrImGuiStyle.ToneDark))
                        shouldClose = true;

                    ImGui.SameLine();
                    if (canDeployNow)
                    {
                        if (ctx.ControlButton(accLbl, MsrImGuiStyle.ToneOk))
                        {
                            MsrRack12U anchor = ctx.GetAnchorRackForSnapshot(targetSnap);
                            ctx.Motherboard.SendAcceptContract(
                                anchor, o.OfferId, targetCluster, targetVlanId, autoCreateIsoVlan,
                                _eligibleHosts.Count >= 1 && !o.IsDedicatedGroup ? _slotHosts : null,
                                _eligibleHosts.Count >= 1 && !o.IsDedicatedGroup ? _slotPins : null);
                            string remoteNote = targetSnap.ScopeId != ctx.Snapshot.ScopeId ? $" on {targetSnap.NetworkName}" : string.Empty;
                            string vlanNote = autoCreateIsoVlan ? " (Auto-Isolated VLAN)" : $" (VLAN {targetVlanId})";
                            localFeedback.Show($"Accepted '{o.Title}' onto '{targetCluster}'{remoteNote}{vlanNote} — downloading!", 5.0f, MsrImGuiStyle.StatusOk);
                            localDeployed = true;
                            shouldClose = true;
                            ctx.RequestRefresh();
                        }
                    }
                    else
                    {
                        MsrImGuiWidgets.ControlButton(accLbl, MsrImGuiStyle.ToneDark, disabled: true);
                        if (ImGui.IsItemHovered() && !string.IsNullOrEmpty(deployBlocker))
                            MsrImGuiWidgets.SetHoverHint($"Blocked: {deployBlocker}", MsrHintTone.Warn, "BLOCKED");
                    }
                });

            // 1-line docked modal hint bar (matches MsrHardwareAssignPopup)
            ImGui.Spacing();
            ImGui.Separator();
            float hintW = Mathf.Max(180f, ImGui.GetContentRegionAvail().x - 24f);
            if (!MsrImGuiWidgets.DrawHoverHintLine(hintW))
            {
                MsrImGuiWidgets.TextEllipsis(
                    MsrImGuiStyle.TextMuted,
                    "Step 1: Choose Target Site, Cluster & VLAN  ·  Step 2: Review or customize VM host placement  ·  Step 3: Accept & Deploy",
                    hintW);
            }

            feedback = localFeedback;
            deployedNow = localDeployed;
            return shouldClose;
        }

        private void DrawContractSummaryStrip(
            MsrContractOffer o,
            MsrNetworkSnapshot targetSnap,
            MsrVmAggregateSpec startAgg,
            bool canDeployNow,
            bool needsManualPlacement,
            int assignedSlots)
        {
            float spotMkt = MsrGlobalMarketEngine.GetPathMarketMultiplier(o.Path);
            float repYield = MsrGlobalMarketEngine.GetLiveReputationYieldMultiplier(o.Path);
            int dispPay = Math.Max(1, Mathf.RoundToInt(o.PayoutPerCycle * MsrConfig.ContractPayoutMultiplier * spotMkt * repYield));
            string payTxt = o.Mode == MsrWorkloadMode.SlaContinuous ? $"+{dispPay:N0} Cr/hr" : $"{dispPay:N0} Cr";
            string termTxt = o.Mode == MsrWorkloadMode.SlaContinuous
                ? $"{o.TermDays}d {MsrCalendarAndMarketMath.FormatCadenceLabel(o.BillingCadence)}"
                : $"Batch · {MsrConsoleFormatters.FormatTimeShort(o.BatchDeadlineSeconds)} deadline";
            float wanGBps = targetSnap != null ? targetSnap.TotalWanBandwidthGbps / 8f : 0f;
            string etaShort = wanGBps > 0.001f ? MsrConsoleFormatters.FormatEta(o.InitialDownloadGb, wanGBps) : "No WAN";

            string readyBadge = canDeployNow ? "READY TO DEPLOY"
                              : (needsManualPlacement && assignedSlots < _specBuf.Count) ? $"ASSIGN VMs ({assignedSlots}/{_specBuf.Count})"
                              : "BLOCKED";
            Vector4 readyCol = canDeployNow ? MsrImGuiStyle.StatusOk
                             : (needsManualPlacement && assignedSlots < _specBuf.Count) ? MsrImGuiStyle.StatusWarn
                             : MsrImGuiStyle.StatusErr;

            MsrImGuiWidgets.FramedCard(
                $"DeploySummary_{o.OfferId}",
                MsrImGuiStyle.CardBg,
                MsrImGuiStyle.Border,
                o.IsDedicatedGroup ? MsrImGuiStyle.GetTierVec(4) : MsrImGuiStyle.AccentOrange,
                4f,
                padR =>
                {
                    float badgeW = MsrImGuiWidgets.MeasureBadgeWidth(readyBadge) + 4f;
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
                    MsrImGuiWidgets.Badge(readyBadge, readyCol);

                    string gpuPart = startAgg.GpuCores > 0 ? $" · {startAgg.GpuCores} vGPU ({startAgg.GpuVramGb}G)" : string.Empty;
                    string vmPart = o.MaxVms > o.MinVms ? $"{o.StartVms} ({o.MinVms}–{o.MaxVms}) VMs" : $"{o.StartVms} VMs";
                    string line2 = $"{payTxt} ({termTxt} · Spot {spotMkt:F2}x)   ·   {vmPart}: {startAgg.CpuCores} vCPU · {MsrHardwareSpecs.FormatCapacityGb(startAgg.RamGb)}{gpuPart} · {MsrHardwareSpecs.FormatStorageTb(o.StartTotalStorageTb)} SAN ({startAgg.StorageIoGbps:F1} GB/s)   ·   DL {o.InitialDownloadGb:F1} GB (~{etaShort})";
                    MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextSecondary, line2, Mathf.Max(160f, ImGui.GetContentRegionAvail().x - padR));
                });
        }

        private void DrawTargetInfrastructureCard(
            MsrConsoleContext ctx,
            MsrContractOffer o,
            MsrNetworkSnapshot targetSnap,
            MsrGroupSnapshot targetGrp,
            string targetCluster,
            int targetVlanId,
            bool autoCreateIsoVlan,
            MsrVmAggregateSpec startAgg,
            bool canAccept,
            ref bool shouldClose)
        {
            bool localClose = shouldClose;
            Vector4 cardAccent = canAccept ? MsrImGuiStyle.AccentCyan : MsrImGuiStyle.StatusWarn;

            MsrImGuiWidgets.FramedCard(
                $"DeployTargetStep1_{o.OfferId}",
                MsrImGuiStyle.CardBg,
                MsrImGuiStyle.Border,
                cardAccent,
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

                    MsrImGuiWidgets.Badge("STEP 1 · TARGET", cardAccent);
                    ImGui.SameLine(0f, 8f);
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, ctx.HasUpLinkedSites ? "Site & Cluster:" : "Cluster:");
                    ImGui.SameLine(0f, 6f);

                    string sitePrefix = ctx.HasUpLinkedSites ? $"{targetSnap.NetworkName} · " : string.Empty;
                    string clusPrev = string.IsNullOrEmpty(targetCluster) ? "Select Cluster..." : $"{sitePrefix}{targetCluster}";
                    if (MsrImGuiWidgets.BeginAutoCombo($"##PopClusCombo_{o.OfferId}", clusPrev, minWidth: 185f, maxWidth: 340f))
                    {
                        for (int i = 0; i < _siteClusters.Count; i++)
                        {
                            SiteClusterOption opt = _siteClusters[i];
                            bool isSel = opt.Snap.ScopeId == targetSnap.ScopeId &&
                                         string.Equals(opt.Group.GroupName, targetCluster, StringComparison.OrdinalIgnoreCase);

                            FindBestVlanForCluster(opt.Snap, o, opt.Group.GroupName, out int optVlan, out bool optAutoIso);
                            string statusTag;
                            if (opt.Group.Role == MsrClusterRole.ResearchLab)
                                statusTag = "  [R&D LAB]";
                            else if (MsrHypervisorEngine.CanAcceptOffer(opt.Snap, o, opt.Group.GroupName, optVlan, optAutoIso, out string reason))
                                statusTag = "  (READY)";
                            else
                                statusTag = $"  [{reason}]";

                            string prefix = ctx.HasUpLinkedSites ? $"[{opt.SiteLabel}] " : string.Empty;
                            string itemLabel = $"{prefix}{opt.Group.GroupName}{statusTag}##pdcl_{i}_{opt.Snap.ScopeId}";
                            if (ImGui.Selectable(itemLabel, isSel))
                                SetOfferTargetCluster(o, opt.Snap.ScopeId, opt.Group.GroupName, optVlan, optAutoIso);
                        }
                        ImGui.EndCombo();
                    }

                    ImGui.SameLine(0f, 10f);
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, "VLAN:");
                    ImGui.SameLine(0f, 6f);
                    DrawVlanSelectorCombo(o, targetSnap, targetCluster, targetVlanId, autoCreateIsoVlan);

                    if (targetGrp != null)
                    {
                        ImGui.SameLine(0f, 10f);
                        MsrGroupAllocation alloc = MsrHypervisorEngine.ComputeGroupAllocation(targetSnap, targetGrp.GroupName);
                        int ovc = MsrHypervisorEngine.GetGroupOvercommitRatio(targetSnap.ScopeId, targetGrp.GroupName);
                        int freeVcpu = Math.Max(0, targetGrp.OnlineCpuCores * ovc - alloc.CommittedCpuCores);
                        int freeRam = Math.Max(0, targetGrp.OnlineRamGb - alloc.CommittedRamGb);
                        string poolSummary = $"Free: {freeVcpu}v · {MsrHardwareSpecs.FormatCapacityGb(freeRam)} · SAN {MsrHardwareSpecs.FormatStorageTb(targetGrp.OnlineStorageTb)} ({targetGrp.OnlineStorageThroughputGbps:F0} GB/s)";
                        MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextSecondary, poolSummary, Mathf.Max(80f, ImGui.GetContentRegionAvail().x - padR));
                    }

                    // Live Batch ETA readout right inside Step 1 for Batch offers
                    if (o.Mode == MsrWorkloadMode.BatchJob && targetGrp != null)
                    {
                        MsrBatchDeadlineBreakdown bdb = MsrComputePhysics.ComputeBatchDeadlineBreakdown(
                            o.Tier, o.MinWanTier, o.InitialDownloadGb, o.BatchComputeWorkUnits,
                            o.UploadResultGb, startAgg.StorageIoGbps, o.BatchDeadlineMargin);
                        float estEtaSec = MsrComputePhysics.EstimateBatchEtaOnCluster(
                            o.Tier, o.InitialDownloadGb, 0f, o.BatchComputeWorkUnits, 0f, o.UploadResultGb, 0f,
                            MsrContractPhase.Downloading, targetGrp.OnlineCpuCores, targetGrp.OnlineGpuCores,
                            targetGrp.AvgCpuClockGhz, targetGrp.AvgGpuClockGhz, 0f,
                            targetSnap.TotalWanBandwidthGbps, targetSnap.TotalLanFabricGbps, targetGrp.OnlineStorageThroughputGbps);

                        bool fitsDeadline = estEtaSec <= o.BatchDeadlineSeconds;
                        bool fitsExpress = estEtaSec <= o.BatchDeadlineSeconds * 0.80f;
                        Vector4 etaCol = !fitsDeadline ? MsrImGuiStyle.StatusErr : (fitsExpress ? MsrImGuiStyle.StatusOk : MsrImGuiStyle.StatusWarn);
                        string verdict = fitsExpress ? "Express +20% achievable"
                                       : fitsDeadline ? "Fits deadline (tight margin)"
                                       : "ETA EXCEEDS DEADLINE — pick faster silicon/WAN!";
                        string batchLine = $"Batch Est. on '{targetGrp.GroupName}': {MsrConsoleFormatters.FormatTimeShort(estEtaSec)} vs {MsrConsoleFormatters.FormatTimeShort(o.BatchDeadlineSeconds)} Deadline ({verdict})  ·  DL {MsrConsoleFormatters.FormatTimeShort(bdb.MinWanIngestSec)} + Compute {MsrConsoleFormatters.FormatTimeShort(bdb.IdealComputeSec)} + Upload {MsrConsoleFormatters.FormatTimeShort(bdb.MinWanUploadSec)}";
                        MsrImGuiWidgets.TextEllipsis(etaCol, batchLine, Mathf.Max(140f, ImGui.GetContentRegionAvail().x - padR));
                    }
                });

            shouldClose = localClose;
        }

        private void DrawVlanSelectorCombo(
            MsrContractOffer o,
            MsrNetworkSnapshot targetSnap,
            string targetCluster,
            int targetVlanId,
            bool autoCreateIsoVlan)
        {
            MsrVeClusterConfig cfg = !string.IsNullOrEmpty(targetCluster)
                ? MsrHypervisorEngine.FindClusterConfig(targetSnap.ScopeId, targetCluster)
                : null;
            MsrVlanConfig curVlan = cfg != null ? cfg.GetVlan(targetVlanId) : MsrVlanConfig.CreateDefault();
            bool atMaxVlans = cfg != null && cfg.Vlans.Count >= MsrVeClusterConfig.MaxVlansPerCluster;
            bool usesWan = OfferUsesExternalWan(o);

            string vlanPrev = autoCreateIsoVlan
                ? "+ Auto-Create Isolated"
                : $"VLAN {curVlan.VlanId} ({curVlan.Name})";

            if (MsrImGuiWidgets.BeginAutoCombo($"##DealVlanCombo_{o.OfferId}", vlanPrev, minWidth: 165f, maxWidth: 270f))
            {
                if (cfg != null)
                {
                    for (int i = 0; i < cfg.Vlans.Count; i++)
                    {
                        MsrVlanConfig v = cfg.Vlans[i];
                        if (v == null) continue;
                        bool vOk = MsrGroupAdmissionService.CanContractUseVlan(
                            targetSnap, targetCluster, v.VlanId, false,
                            o.RequiresPinFirewall, o.RequiresBlackBoxL2, o.IsDedicatedGroup,
                            usesWan, 0, out string vReason);
                        string isoTag = v.TenancyMode == MsrVlanTenancyMode.SingleClientIsolated ? "ISO" : "SHR";
                        string qosTag = v.WanQosCapPct < 100 ? $" · QoS {v.WanQosCapPct}%" : string.Empty;
                        string statusSuffix = vOk ? string.Empty : $" [{vReason}]";
                        string optLbl = $"VLAN {v.VlanId} · {v.Name} [{isoTag} · {MsrVeVlansView.FormatRoutingShort(v.RoutingMode)}{qosTag}]{statusSuffix}##dv_{v.VlanId}";

                        bool selected = !autoCreateIsoVlan && v.VlanId == targetVlanId;
                        if (ImGui.Selectable(optLbl, selected))
                            SetOfferVlan(o.OfferId, v.VlanId, false);
                    }
                }
                else
                {
                    bool selected = !autoCreateIsoVlan && targetVlanId <= 1;
                    if (ImGui.Selectable("VLAN 1 · Default [SHR · Public WAN]##dv_def", selected))
                        SetOfferVlan(o.OfferId, 1, false);
                }

                ImGui.Separator();
                string autoLbl = atMaxVlans
                    ? $"+ Auto-Create Isolated VLAN [Max {MsrVeClusterConfig.MaxVlansPerCluster} reached]##dv_auto"
                    : "+ Auto-Create Isolated VLAN (Single-Tenant)##dv_auto";
                if (ImGui.Selectable(autoLbl, autoCreateIsoVlan, atMaxVlans ? ImGuiSelectableFlags.Disabled : ImGuiSelectableFlags.None))
                    SetOfferVlan(o.OfferId, 1, true);

                ImGui.EndCombo();
            }
        }

        private void DrawHostAssignmentMatrix(
            MsrConsoleContext ctx,
            MsrContractOffer o,
            MsrNetworkSnapshot targetSnap,
            MsrGroupSnapshot targetGrp,
            bool autoDrsUnlocked,
            int assignedSlots)
        {
            if (o.IsDedicatedGroup)
            {
                MsrImGuiWidgets.Badge("PLACEMENT: AUTONOMOUS DEDICATED", MsrImGuiStyle.GetTierVec(4));
                ImGui.SameLine();
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary,
                    $"Dedicated tenant dynamically manages all VMs across Cluster '{targetGrp.GroupName}'.");
                return;
            }

            if (_eligibleHosts.Count == 0)
            {
                MsrImGuiWidgets.Badge("PLACEMENT: NO ACTIVE COMPUTE", MsrImGuiStyle.StatusErr);
                ImGui.SameLine();
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.StatusWarn,
                    $"No online Active compute hosts found in '{targetGrp.GroupName}'.");
                return;
            }

            if (_eligibleHosts.Count == 1)
            {
                HostOptionInfo sole = _eligibleHosts[0];
                MsrImGuiWidgets.Badge("AUTO-BOUND (1 HOST)", MsrImGuiStyle.AccentCyan);
                ImGui.SameLine();
                MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextSecondary,
                    $"All {_specBuf.Count} VM(s) auto-bound to '{sole.ShortLabel}' ({sole.BaseFreeVcpu}v / {MsrHardwareSpecs.FormatCapacityGb(sole.BaseFreeRam)} free · {sole.AvgCpuGhz:F2} GHz).");
                return;
            }

            // 2+ Active Compute Hosts -> Interactive Placement Matrix
            float sp = ImGui.GetStyle().ItemSpacing.x;
            string expandLbl = _expandIndividualVms
                ? $"Group by Role ({_roleRows.Count})##dm_exp"
                : $"Expand Individual VMs ({_specBuf.Count})##dm_exp";
            string autoLbl = "Re-Auto-Fill (Auto-DRS)##dm_autofill";
            float rightW = MsrImGuiWidgets.MeasureButtonWidth(expandLbl) + (autoDrsUnlocked ? (MsrImGuiWidgets.MeasureButtonWidth(autoLbl) + sp) : 0f);

            string hdrBadge = autoDrsUnlocked ? "STEP 2 · AUTO-DRS" : $"STEP 2 · MANUAL ({assignedSlots}/{_specBuf.Count})";
            Vector4 hdrBadgeCol = autoDrsUnlocked ? MsrImGuiStyle.AccentCyan
                                : (assignedSlots >= _specBuf.Count ? MsrImGuiStyle.StatusOk : MsrImGuiStyle.StatusWarn);

            MsrImGuiWidgets.Badge(hdrBadge, hdrBadgeCol);
            ImGui.SameLine();
            MsrImGuiWidgets.TextEllipsis(
                MsrImGuiStyle.TextPrimary,
                autoDrsUnlocked
                    ? "VM Placement — Auto-DRS pre-filled (override or Pin any slot)"
                    : "VM Placement — Assign hosts for each role (or unlock Auto-DRS)",
                Mathf.Max(140f, ImGui.GetContentRegionAvail().x - rightW - 14f));

            ImGui.SameLine();
            MsrImGuiWidgets.AlignRight(rightW, minGap: 8f);
            if (autoDrsUnlocked)
            {
                if (MsrImGuiWidgets.Button(autoLbl, MsrImGuiStyle.TonePrimary))
                    ApplyAutoDrsFill(targetSnap, targetGrp, o);
                ImGui.SameLine();
            }
            if (MsrImGuiWidgets.Button(expandLbl, MsrImGuiStyle.ToneDark))
                _expandIndividualVms = !_expandIndividualVms;

            ImGui.Spacing();

            // 5-column matrix table (rendered directly outside FramedCard)
            ImGuiStylePtr st = ImGui.GetStyle();
            float pinColW = Mathf.Max(52f, ImGui.CalcTextSize("Pin").x + st.CellPadding.x * 2f + 16f);
            float specColW = Mathf.Max(148f, ImGui.CalcTextSize("99v · 999G · 99g (99G)").x + st.CellPadding.x * 2f + 6f);
            ImGuiTableFlags tblFlags = ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg |
                                       ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.PadOuterX;

            if (ImGui.BeginTable($"##OfferDeployMatrix_{o.OfferId}", 5, tblFlags))
            {
                ImGui.TableSetupColumn(_expandIndividualVms ? "VM Instance" : "Workload Role", ImGuiTableColumnFlags.WidthStretch, 0.80f);
                ImGui.TableSetupColumn("Per-Slot Spec", ImGuiTableColumnFlags.WidthFixed, specColW);
                ImGui.TableSetupColumn("Target Compute Host", ImGuiTableColumnFlags.WidthStretch, 1.25f);
                ImGui.TableSetupColumn("Placement Physics Check", ImGuiTableColumnFlags.WidthStretch, 1.45f);
                ImGui.TableSetupColumn("Pin", ImGuiTableColumnFlags.WidthFixed, pinColW);
                ImGui.TableHeadersRow();

                float rH = Mathf.Ceil(MsrImGuiWidgets.FrameHeight + 8f);
                if (_expandIndividualVms)
                {
                    for (int s = 0; s < _specBuf.Count; s++)
                    {
                        DrawSingleSlotRow(o, s, _specBuf[s], rH);
                    }
                }
                else
                {
                    for (int r = 0; r < _roleRows.Count; r++)
                    {
                        DrawRoleGroupRow(o, r, _roleRows[r], rH);
                    }
                }
                ImGui.EndTable();
            }

            if (!autoDrsUnlocked)
            {
                ImGui.Spacing();
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted,
                    "Tip: Unlock 'MSR-VE Auto-DRS & Latency Scheduler' (Compute T2 Software) in Research to auto-fill optimal latency-aware hosts.");
            }
        }

        private void DrawSingleSlotRow(MsrContractOffer o, int slotIdx, in MsrVmSpec spec, float rowH)
        {
            ImGui.PushID($"dms_{slotIdx}");
            ImGui.TableNextRow(ImGuiTableRowFlags.None, rowH);

            // Col 0: VM Instance Name
            ImGui.TableSetColumnIndex(0);
            string tag = MsrContractGenerator.GetVmClassTag(spec.Class);
            MsrImGuiWidgets.Badge(tag, MsrConsoleFormatters.GetVmClassColor(spec.Class));
            ImGui.SameLine(0f, 5f);
            MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextPrimary, $"{spec.Role}-{slotIdx + 1:00}");

            // Col 1: Spec
            ImGui.TableSetColumnIndex(1);
            DrawSpecCell(spec, slotCount: 1);

            // Col 2: Host Combo
            ImGui.TableSetColumnIndex(2);
            _slotHosts.TryGetValue(slotIdx, out long curHostId);
            HostOptionInfo selHost = FindHostOption(curHostId);
            string hostPrev = selHost != null ? selHost.ShortLabel : "Select Host...";

            ImGui.SetNextItemWidth(-1f);
            if (ImGui.BeginCombo("##hSel", hostPrev))
            {
                if (ImGui.Selectable("(Unassigned)##hNone", curHostId == 0L))
                    _slotHosts.Remove(slotIdx);

                for (int h = 0; h < _eligibleHosts.Count; h++)
                {
                    HostOptionInfo opt = _eligibleHosts[h];
                    bool isSel = opt.UnitRefId == curHostId;
                    if (ImGui.Selectable($"{opt.RichOptionLabel}##ho_{opt.UnitRefId}", isSel))
                        _slotHosts[slotIdx] = opt.UnitRefId;
                }
                ImGui.EndCombo();
            }

            // Col 3: Live Hint
            ImGui.TableSetColumnIndex(3);
            EvaluatePlacementHint(o, spec, groupSlotCount: 1, selHost, out Vector4 hintCol, out string hintTxt);
            MsrImGuiWidgets.TextEllipsis(hintCol, hintTxt, tooltipWhenTruncated: hintTxt);

            // Col 4: Pin
            ImGui.TableSetColumnIndex(4);
            bool pin = _slotPins.TryGetValue(slotIdx, out bool p) && p;
            if (ImGui.Checkbox("##pin", ref pin))
                _slotPins[slotIdx] = pin;

            ImGui.PopID();
        }

        private void DrawRoleGroupRow(MsrContractOffer o, int roleIdx, RoleGroupRow row, float rowH)
        {
            if (row.SlotIndices.Count == 0) return;
            MsrVmSpec rep = _specBuf[row.SlotIndices[0]];

            ImGui.PushID($"dmr_{roleIdx}");
            ImGui.TableNextRow(ImGuiTableRowFlags.None, rowH);

            // Col 0: Role + Count
            ImGui.TableSetColumnIndex(0);
            string tag = MsrContractGenerator.GetVmClassTag(row.Class);
            MsrImGuiWidgets.Badge(tag, MsrConsoleFormatters.GetVmClassColor(row.Class));
            ImGui.SameLine(0f, 5f);
            MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextPrimary, $"{row.Role} (x{row.SlotIndices.Count})");

            // Col 1: Per-slot spec
            ImGui.TableSetColumnIndex(1);
            DrawSpecCell(rep, row.SlotIndices.Count);

            // Col 2: Host Combo (detect mixed hosts when Auto-DRS or expanded split exists)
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
                : (commonHost != null ? commonHost.ShortLabel : "Select Host...");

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

            // Col 3: Placement Check
            ImGui.TableSetColumnIndex(3);
            if (mixedHosts)
            {
                int unass = 0;
                bool anySplitErr = false;
                bool anySplitWarn = false;
                for (int k = 0; k < row.SlotIndices.Count; k++)
                {
                    int si = row.SlotIndices[k];
                    long hk = _slotHosts.TryGetValue(si, out long hv) ? hv : 0L;
                    if (hk == 0L) { unass++; continue; }
                    EvaluatePlacementHint(o, _specBuf[si], 1, FindHostOption(hk), out Vector4 cCol, out _);
                    if (cCol == MsrImGuiStyle.StatusErr) anySplitErr = true;
                    else if (cCol == MsrImGuiStyle.StatusWarn) anySplitWarn = true;
                }
                if (unass > 0)
                    MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.StatusWarn, $"{row.SlotIndices.Count - unass}/{row.SlotIndices.Count} assigned (Expand to edit)");
                else if (anySplitErr)
                    MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.StatusErr, "Capacity overflow on split hosts — click Expand");
                else if (anySplitWarn)
                    MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.StatusWarn, "Split across hosts (Clock-Cap / Co-hosted warning)");
                else
                    MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.StatusOk, "OK · Optimally split across hosts");
            }
            else
            {
                EvaluatePlacementHint(o, rep, row.SlotIndices.Count, commonHost, out Vector4 hintCol, out string hintTxt);
                MsrImGuiWidgets.TextEllipsis(hintCol, hintTxt, tooltipWhenTruncated: hintTxt);
            }

            // Col 4: Pin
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

        private void EvaluatePlacementHint(
            MsrContractOffer o,
            in MsrVmSpec slotSpec,
            int groupSlotCount,
            HostOptionInfo host,
            out Vector4 color,
            out string text)
        {
            if (host == null)
            {
                color = MsrImGuiStyle.StatusWarn;
                text = "Select Host (required)";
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

            if (remVcpu < 0 || remRam < 0 || remVgpu < 0 || remVram < 0)
            {
                color = MsrImGuiStyle.StatusErr;
                if (remRam < 0)
                    text = groupSlotCount > 1
                        ? $"Exceeds host RAM ({-remRam}GB short) — Expand VMs to split"
                        : $"Exceeds host 1:1 RAM ({-remRam}GB short)";
                else if (remVcpu < 0)
                    text = groupSlotCount > 1
                        ? $"Exceeds host vCPU ({-remVcpu}v short) — Expand VMs to split"
                        : $"Exceeds host vCPU cap ({-remVcpu}v short)";
                else
                    text = groupSlotCount > 1
                        ? "Exceeds host vGPU/VRAM — Expand VMs to split"
                        : "Exceeds host vGPU/VRAM capacity";
                return;
            }

            MsrWorkloadArchetype offerArch = MsrComputePhysics.ResolveWorkloadArchetype(o.Path, o.Mode, o.StrictZeroThrottle);
            float refCpuGhz = MsrComputePhysics.GetRefCpuClockGhz(o.Tier);
            float refGpuGhz = MsrComputePhysics.GetRefGpuClockGhz(o.Tier);

            if (host.AvgCpuGhz < refCpuGhz - 0.05f || (slotSpec.GpuCores > 0 && host.AvgGpuGhz < refGpuGhz - 0.05f))
            {
                color = MsrImGuiStyle.StatusWarn;
                text = $"Clock-Cap Risk ({host.AvgCpuGhz:F2} vs {refCpuGhz:F2} GHz T{o.Tier})";
                return;
            }

            if ((offerArch == MsrWorkloadArchetype.LatencyCritical && host.HasBatch) ||
                (offerArch == MsrWorkloadArchetype.ThroughputBatch && host.HasLatCrit))
            {
                color = MsrImGuiStyle.StatusWarn;
                text = "Noisy-Neighbor Risk (mixed Batch + LAT)";
                return;
            }

            if (host.DelayMs >= 15f)
            {
                color = MsrImGuiStyle.StatusWarn;
                text = $"High host queue ({host.DelayMs:F0} ms ready delay)";
                return;
            }

            color = MsrImGuiStyle.StatusOk;
            text = "OK · Clean silicon & latency fit";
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

        private void EnsureHostCacheAndAutoFill(
            MsrConsoleContext ctx,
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

            bool autoDrsUnlocked = MsrResearchEngine.IsUnlocked(MsrResearchNodeId.AutoDrs);
            bool contextChanged = _matrixOfferId != o.OfferId ||
                                  _matrixScopeId != targetSnap.ScopeId ||
                                  !string.Equals(_matrixCluster, clusName, StringComparison.OrdinalIgnoreCase) ||
                                  _matrixHostSig != hostSig;
            bool drsJustUnlocked = autoDrsUnlocked && !_matrixAutoDrsUnlocked &&
                                   !string.IsNullOrEmpty(clusName) && _eligibleHosts.Count >= 2;

            if (contextChanged || drsJustUnlocked)
            {
                _matrixOfferId = o.OfferId;
                _matrixScopeId = targetSnap.ScopeId;
                _matrixCluster = clusName;
                _matrixHostSig = hostSig;
                _matrixAutoDrsUnlocked = autoDrsUnlocked;

                _slotHosts.Clear();
                _slotPins.Clear();

                if (!o.IsDedicatedGroup && targetGrp != null)
                {
                    if (_eligibleHosts.Count == 1)
                    {
                        long soleId = _eligibleHosts[0].UnitRefId;
                        for (int s = 0; s < _specBuf.Count; s++)
                            _slotHosts[s] = soleId;
                    }
                    else if (_eligibleHosts.Count >= 2 && autoDrsUnlocked)
                    {
                        ApplyAutoDrsFill(targetSnap, targetGrp, o);
                    }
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
                    HasBatch = hasBatch,
                    HasLatCrit = hasLat,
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

        private void RecomputePendingHostUsage(out int assignedSlots, out bool hasOverflow)
        {
            _pendingAddCpu.Clear();
            _pendingAddRam.Clear();
            _pendingAddGpu.Clear();
            _pendingAddVram.Clear();
            _pendingAddVms.Clear();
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
                _pendingAddVms[hid] = (_pendingAddVms.TryGetValue(hid, out int n) ? n : 0) + 1;
            }

            hasOverflow = false;
            for (int i = 0; i < _eligibleHosts.Count; i++)
            {
                HostOptionInfo h = _eligibleHosts[i];
                _pendingAddCpu.TryGetValue(h.UnitRefId, out int ac);
                _pendingAddRam.TryGetValue(h.UnitRefId, out int ar);
                _pendingAddGpu.TryGetValue(h.UnitRefId, out int ag);
                _pendingAddVram.TryGetValue(h.UnitRefId, out int av);
                if (ac > h.BaseFreeVcpu || ar > h.BaseFreeRam || ag > h.BaseFreeVgpu || av > h.BaseFreeVram)
                {
                    hasOverflow = true;
                    break;
                }
            }
        }

        private void SetOfferTargetCluster(MsrContractOffer o, long scopeId, string clusterName, int vlanId, bool autoIso)
        {
            if (!_choices.TryGetValue(o.OfferId, out OfferDeployChoice ch))
            {
                ch = new OfferDeployChoice();
                _choices[o.OfferId] = ch;
            }
            ch.ScopeId = scopeId;
            ch.ClusterName = clusterName ?? string.Empty;
            ch.VlanId = vlanId <= 1 ? 1 : vlanId;
            ch.AutoCreateIsoVlan = autoIso;
        }

        private void SetOfferVlan(int offerId, int vlanId, bool autoIso)
        {
            if (_choices.TryGetValue(offerId, out OfferDeployChoice ch))
            {
                ch.VlanId = vlanId <= 1 ? 1 : vlanId;
                ch.AutoCreateIsoVlan = autoIso;
            }
        }

        private static bool OfferUsesExternalWan(MsrContractOffer o) =>
            o != null && (o.StartWanGbps > 0.01f || o.InitialDownloadGb > 0.01f || o.UploadResultGb > 0.01f);
    }
}
