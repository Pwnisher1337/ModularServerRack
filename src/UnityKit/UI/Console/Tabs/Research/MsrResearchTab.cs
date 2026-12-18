using System;
using System.Collections.Generic;
using ImGuiNET;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Tab 6 (RESEARCH &amp; LIVING R&amp;D LAB): Top NOC telemetry header + Lab WAN Cap selector,
    /// legacy migration notice / Lab Certified banners, and sub-tabs for the horizontal node-graph
    /// Tech Tree and federated R&amp;D Lab Clusters.
    /// </summary>
    internal sealed class MsrResearchTab : IMsrConsoleTab
    {
        private readonly MsrResearchTreeView _treeView = new MsrResearchTreeView();
        private readonly MsrResearchClustersView _clustersView = new MsrResearchClustersView();
        private readonly List<MsrResearchNode> _activeNodesBuf = new List<MsrResearchNode>(2);
        private MsrTimedBanner _feedback;

        public MsrConsoleTabId Id => MsrConsoleTabId.Research;

        public bool IsVisible(MsrConsoleContext ctx) => true;

        public string GetTabLabel(MsrConsoleContext ctx)
        {
            int unlockedCnt = MsrResearchEngine.CountUnlockedNodes();
            int totalNodes = MsrResearchEngine.Nodes.Length;
            int verifyingCnt = MsrResearchEngine.CountVerifyingNodes();
            _activeNodesBuf.Clear();
            MsrResearchEngine.FillActiveNodes(_activeNodesBuf);

            if (_activeNodesBuf.Count > 0)
            {
                // Tab badge shows one thing: what needs attention, else live progress.
                // Unlocked count lives in the Research KPI row ("TECH UNLOCKED").
                MsrResearchNode primary = _activeNodesBuf[0];
                if (MsrResearchEngine.AnyActiveStorageStalled())
                    return "Research (!SAN FULL)";
                return _activeNodesBuf.Count > 1
                    ? "Research (2 active)"
                    : $"Research ({primary.OverallFraction * 100f:F0}%)";
            }
            if (verifyingCnt > 0)
                return $"Research (lab {verifyingCnt})";
            return $"Research ({unlockedCnt}/{totalNodes})";
        }

        public void OnComputerChanged(MsrConsoleContext ctx)
        {
            _feedback.Clear();
            _treeView.Reset();
            _clustersView.Reset();
        }

        public void OnSnapshotRefreshed(MsrConsoleContext ctx) { }

        public void OnViewOnlyEnforced(MsrConsoleContext ctx) => _feedback.Clear();

        public bool TryHandleEscape(MsrConsoleContext ctx) => false;

        public void OnClose(MsrConsoleContext ctx) => _feedback.Clear();

        public void Draw(MsrConsoleContext ctx)
        {
            MsrNetworkSnapshot snap = ctx?.Snapshot;
            if (snap == null) return;

            // Legacy V6 -> V7 R&D Cluster migration notice (dismissible)
            if (!string.IsNullOrEmpty(MsrHypervisorContext.LegacyRdMigrationNotice))
            {
                MsrImGuiWidgets.FramedCard(
                    "RdMigrationBanner",
                    MsrImGuiStyle.CardBg,
                    MsrImGuiStyle.StatusWarn,
                    MsrImGuiStyle.StatusWarn,
                    4f,
                    padR =>
                    {
                        const string disLbl = "Dismiss##RdMigDismiss";
                        float btnW = MsrImGuiWidgets.MeasureButtonWidth(disLbl) + 4f;
                        MsrImGuiWidgets.Badge("V7 LAB MIGRATION", MsrImGuiStyle.StatusWarn);
                        ImGui.SameLine();
                        MsrImGuiWidgets.TextEllipsis(
                            MsrImGuiStyle.TextPrimary,
                            MsrHypervisorContext.LegacyRdMigrationNotice,
                            Mathf.Max(140f, ImGui.GetContentRegionAvail().x - btnW - padR - 14f));
                        ImGui.SameLine();
                        MsrImGuiWidgets.AlignRight(btnW + padR, minGap: 6f);
                        if (MsrImGuiWidgets.Button(disLbl, MsrImGuiStyle.ToneDark))
                            MsrHypervisorContext.LegacyRdMigrationNotice = string.Empty;
                    });
                ImGui.Spacing();
            }

            // Recent Certification / Clean Rebate banner
            if (!string.IsNullOrEmpty(MsrResearchEngine.LastUnlockBanner) &&
                MsrUiRuntime.UnscaledTime < MsrResearchEngine.LastUnlockBannerExpireTime)
            {
                MsrImGuiWidgets.FramedCard(
                    "RdUnlockBanner",
                    MsrImGuiStyle.CardBg,
                    MsrImGuiStyle.StatusOk,
                    MsrImGuiStyle.StatusOk,
                    4f,
                    padR =>
                    {
                        MsrImGuiWidgets.Badge("LAB CERTIFIED", MsrImGuiStyle.StatusOk);
                        ImGui.SameLine();
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.StatusOk, MsrResearchEngine.LastUnlockBanner);
                    });
                ImGui.Spacing();
            }

            float speedMult = MsrDifficultyProfile.EffectiveResearchSpeedMult;
            float worldRpPerSec = MsrResearchEngine.TotalWorldRpPerSec * speedMult;
            int unlockedCount = MsrResearchEngine.CountUnlockedNodes();
            int totalNodes = MsrResearchEngine.Nodes.Length;
            int verifyingCount = MsrResearchEngine.CountVerifyingNodes();
            float totalRdStoredTb = MsrResearchEngine.GetTotalAccumulatedRdStorageTb();
            float totalRdPoolTb = MsrResearchEngine.TotalWorldRdFreeStorageTb;
            float totalRdWanGBps = MsrResearchEngine.TotalWorldRdWanGBps * speedMult;

            _activeNodesBuf.Clear();
            MsrResearchEngine.FillActiveNodes(_activeNodesBuf);

            // Federated R&D Lab vs Total Cluster counters
            int labClusters = 0;
            int totalClusters = 0;
            CountFederatedClusters(ctx, ref labClusters, ref totalClusters);

            string activeVal;
            string activeSub;
            Vector4 activeAccent;
            if (_activeNodesBuf.Count == 1)
            {
                MsrResearchNode a = _activeNodesBuf[0];
                activeVal = a.IsStorageStalled ? "SAN FULL!" : MsrResearchEngine.GetPhaseLabel(a.Phase);
                activeSub = $"{a.ShortLabel} · {a.PhaseStatusNote}";
                activeAccent = a.IsStorageStalled ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.AccentOrange;
            }
            else if (_activeNodesBuf.Count > 1)
            {
                bool stalled = MsrResearchEngine.AnyActiveStorageStalled();
                activeVal = stalled ? "2 LABS (SAN!)" : "2 PARALLEL LABS";
                activeSub = $"{_activeNodesBuf[0].ShortLabel} ({_activeNodesBuf[0].OverallFraction * 100f:F0}%) + {_activeNodesBuf[1].ShortLabel} ({_activeNodesBuf[1].OverallFraction * 100f:F0}%)";
                activeAccent = stalled ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.AccentCyan;
            }
            else if (verifyingCount > 0)
            {
                activeVal = $"VERIFYING ({verifyingCount})";
                activeSub = "Orbital Lab open — start a project!";
                activeAccent = MsrImGuiStyle.StatusOk;
            }
            else
            {
                activeVal = "IDLE";
                activeSub = labClusters > 0
                    ? "Select a project below to begin"
                    : "Dedicate an R&D Lab cluster first";
                activeAccent = labClusters > 0 ? MsrImGuiStyle.TextMuted : MsrImGuiStyle.StatusWarn;
            }

            int runVms = MsrResearchEngine.TotalLabRunningVms;
            int qVms = MsrResearchEngine.TotalLabQueuedVms;
            int totVms = runVms + qVms;
            string vmSub = totVms > 0
                ? $"{runVms}/{totVms} VMs running · {MsrResearchEngine.ContributingGroupCount} Lab"
                : $"{MsrResearchEngine.ContributingGroupCount} active Lab(s) · {labClusters}/{totalClusters} designated";

            string sanWanVal = $"{MsrHardwareSpecs.FormatStorageTb(totalRdStoredTb)} / {MsrHardwareSpecs.FormatStorageTb(totalRdPoolTb)} · {totalRdWanGBps:F1} GB/s";
            string sanWanSub = totalRdPoolTb > 0.01f
                ? $"SAN I/O {MsrResearchEngine.TotalWorldRdStorageIoGBps:F1} GB/s · WAN Cap {MsrResearchEngine.LabWanCapPct}% free"
                : $"No free SAN in Lab · WAN Cap {MsrResearchEngine.LabWanCapPct}% free";

            string techSub = $"Sil T{MsrResearchEngine.GetHighestUnlockedTier(MsrResearchBranch.Silicon)} · Chs T{MsrResearchEngine.GetHighestUnlockedTier(MsrResearchBranch.Chassis)} · SAN T{MsrResearchEngine.GetHighestUnlockedStorageTier()} · Net T{MsrResearchEngine.GetHighestUnlockedNetworkTier()}";

            MsrImGuiWidgets.KpiStrip(
                new MsrKpiItem("ACTIVE R&D LAB", activeVal, activeSub, activeAccent),
                new MsrKpiItem("LAB OUTPUT", $"{worldRpPerSec:F1} RP/s", vmSub,
                    worldRpPerSec > 0.01f ? MsrImGuiStyle.UnitCompute : (qVms > 0 ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.TextMuted)),
                new MsrKpiItem("R&D SAN & WAN", sanWanVal, sanWanSub,
                    MsrResearchEngine.AnyActiveStorageStalled() ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.UnitStorage),
                new MsrKpiItem("TECH UNLOCKED", $"{unlockedCount} / {totalNodes}", techSub, MsrImGuiStyle.StatusOk));

            ImGui.Spacing();

            // Sub-Tab Switcher + Account Credits + Lab WAN Cap inline control + Creative Actions
            string treeLbl = $"Tech Tree ({unlockedCount}/{totalNodes})##RdSubTree";
            MsrNav.SubTabsBegin("##RdSubTabs");
            if (MsrNav.SubTab(treeLbl, ctx.ResearchSubTab == MsrResearchSubTab.TechTree))
                ctx.ResearchSubTab = MsrResearchSubTab.TechTree;

            ImGui.SameLine();
            string clusLbl = labClusters == 0 && totalClusters > 0
                ? $"R&D Lab Clusters ({labClusters}/{totalClusters}) [!no lab]##RdSubClusters"
                : $"R&D Lab Clusters ({labClusters}/{totalClusters})##RdSubClusters";
            if (MsrNav.SubTab(clusLbl, ctx.ResearchSubTab == MsrResearchSubTab.Clusters))
                ctx.ResearchSubTab = MsrResearchSubTab.Clusters;
            MsrNav.SubTabsEnd();

            // Inline Lab WAN Cap control & Credits display
            ImGui.SameLine();
            ImGui.Dummy(new Vector2(8f, 0f));
            ImGui.SameLine();
            MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "Credits:");
            ImGui.SameLine();
            MsrImGuiWidgets.TextColored(MsrImGuiStyle.StatusOk, $"{MsrHypervisorContext.AccountCredits:N0} Cr");

            ImGui.SameLine();
            ImGui.Dummy(new Vector2(8f, 0f));
            ImGui.SameLine();
            MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "Lab WAN Cap:");
            ImGui.SameLine();
            bool canDecWan = MsrResearchEngine.LabWanCapPct > MsrResearchEngine.MinLabWanCapPct;
            if (ctx.ControlButton("-##RdWanDec", MsrImGuiStyle.ToneDark, !canDecWan) && canDecWan)
            {
                int next = Math.Max(MsrResearchEngine.MinLabWanCapPct, MsrResearchEngine.LabWanCapPct - 5);
                ctx.Motherboard.SendSetLabWanCap(next);
                _feedback.Show($"R&D Lab WAN cap set to {next}% of truly free WAN.", 3.5f, MsrImGuiStyle.AccentCyan);
            }
            ImGui.SameLine();
            MsrImGuiWidgets.Badge($"{MsrResearchEngine.LabWanCapPct}%", MsrImGuiStyle.AccentCyan);
            if (ImGui.IsItemHovered())
                MsrImGuiWidgets.SetHoverHint($"Strict Zero-Rob WAN: Labs use at most {MsrResearchEngine.LabWanCapPct}% of excess WAN after Contracts & Migrations (10%–75%).", MsrHintTone.Info, "WAN CAP");
            ImGui.SameLine();
            bool canIncWan = MsrResearchEngine.LabWanCapPct < MsrResearchEngine.MaxLabWanCapPct;
            if (ctx.ControlButton("+##RdWanInc", MsrImGuiStyle.ToneDark, !canIncWan) && canIncWan)
            {
                int next = Math.Min(MsrResearchEngine.MaxLabWanCapPct, MsrResearchEngine.LabWanCapPct + 5);
                ctx.Motherboard.SendSetLabWanCap(next);
                _feedback.Show($"R&D Lab WAN cap set to {next}% of truly free WAN.", 3.5f, MsrImGuiStyle.AccentCyan);
            }

            if (Math.Abs(speedMult - 1.0f) > 0.01f)
            {
                ImGui.SameLine();
                MsrImGuiWidgets.Badge($"PACING {speedMult:0.##}x", MsrImGuiStyle.AccentOrange);
            }

            if (MsrUiRuntime.IsCreative)
            {
                bool allDone = unlockedCount >= totalNodes;
                string crLbl = allDone ? "Creative: Reset to T1##RdCrReset" : "Creative: Unlock All Tech##RdCrUnlock";
                float crW = MsrImGuiWidgets.MeasureButtonWidth(crLbl);
                ImGui.SameLine();
                MsrImGuiWidgets.AlignRight(crW, minGap: 10f);
                if (ctx.ControlButton(crLbl, allDone ? MsrImGuiStyle.ToneDanger : MsrImGuiStyle.ToneOk))
                {
                    ctx.Motherboard.SendCreativeSetResearch(!allDone);
                    _feedback.Show(!allDone ? "Creative: Unlocked all Tech!" : "Creative: Reset Research to Tier 1.", 4f, MsrImGuiStyle.StatusOk);
                }
            }

            _feedback.Draw(spacingBefore: true, ellipsis: true);
            ImGui.Separator();
            ImGui.Spacing();

            if (ctx.ResearchSubTab == MsrResearchSubTab.Clusters)
                _clustersView.Draw(ctx, ref _feedback);
            else
                _treeView.Draw(ctx, ref _feedback);
        }

        private static void CountFederatedClusters(MsrConsoleContext ctx, ref int labCount, ref int totalCount)
        {
            if (ctx?.Snapshot != null)
            {
                for (int i = 0; i < ctx.Snapshot.Groups.Count; i++)
                {
                    totalCount++;
                    if (ctx.Snapshot.Groups[i].Role == MsrClusterRole.ResearchLab)
                        labCount++;
                }
            }
            if (ctx != null)
            {
                for (int s = 0; s < ctx.LinkedSites.Count; s++)
                {
                    MsrLinkedSiteSnapshot ls = ctx.LinkedSites[s];
                    if (ls == null || !ls.IsUp || ls.Snapshot == null) continue;
                    for (int i = 0; i < ls.Snapshot.Groups.Count; i++)
                    {
                        totalCount++;
                        if (ls.Snapshot.Groups[i].Role == MsrClusterRole.ResearchLab)
                            labCount++;
                    }
                }
            }
        }
    }
}
