using ImGuiNET;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Tab 7: Modular 4-Phase Server R&amp;D Tech Tree &amp; Cluster Allocation Console
    /// (5-card KPI Strip + Tech Tree Master-Detail view + R&amp;D Clusters sub-tab).
    /// </summary>
    internal sealed class MsrResearchTab : IMsrConsoleTab
    {
        private readonly MsrResearchTreeView _treeView = new MsrResearchTreeView();
        private readonly MsrResearchClustersView _clustersView = new MsrResearchClustersView();
        private MsrTimedBanner _feedback;

        public MsrConsoleTabId Id => MsrConsoleTabId.Research;

        public bool IsVisible(MsrConsoleContext ctx) => true;

        public string GetTabLabel(MsrConsoleContext ctx)
        {
            MsrResearchNode actRes = MsrResearchEngine.GetActiveNode();
            int unlockedCnt = MsrResearchEngine.CountUnlockedNodes();
            int verifyingCnt = MsrResearchEngine.CountVerifyingNodes();

            if (actRes != null)
                return actRes.IsStorageStalled ? "Research (SAN!)" : $"Research ({actRes.OverallFraction * 100f:F0}%)";
            if (verifyingCnt > 0)
                return $"Research (Lab {verifyingCnt})";
            if (unlockedCnt > 0)
                return $"Research ({unlockedCnt}/{MsrResearchEngine.Nodes.Length})";
            return "Research";
        }

        public void OnComputerChanged(MsrConsoleContext ctx)
        {
            _treeView.Reset();
            _feedback.Clear();
        }

        public void OnSnapshotRefreshed(MsrConsoleContext ctx) { }

        public void OnViewOnlyEnforced(MsrConsoleContext ctx)
        {
            _treeView.ClearConfirmations();
        }

        public bool TryHandleEscape(MsrConsoleContext ctx)
        {
            return _treeView.TryHandleEscape();
        }

        public void OnClose(MsrConsoleContext ctx)
        {
            _treeView.ClearConfirmations();
        }

        public void Draw(MsrConsoleContext ctx)
        {
            MsrNetworkSnapshot snap = ctx.Snapshot;
            if (snap == null) return;

            MsrResearchNode active = MsrResearchEngine.GetActiveNode();
            float speedMult = MsrConfig.ResearchSpeedMultiplier;
            float worldRpPerSec = MsrResearchEngine.TotalWorldRpPerSec * speedMult;
            int unlockedCount = MsrResearchEngine.CountUnlockedNodes();
            int verifyingCount = MsrResearchEngine.CountVerifyingNodes();
            float totalRdStoredTb = MsrResearchEngine.GetTotalAccumulatedRdStorageTb();
            float totalRdPoolTb = MsrResearchEngine.TotalWorldRdFreeStorageTb;

            // 1. Orbital Lab Certified Banner + Timed Action Feedback
            if (!string.IsNullOrEmpty(MsrResearchEngine.LastUnlockBanner) &&
                Time.unscaledTime < MsrResearchEngine.LastUnlockBannerExpireTime)
            {
                MsrImGuiWidgets.InfoBox(
                    "RdUnlockBanner",
                    MsrResearchEngine.LastUnlockBanner,
                    "New blueprints are immediately available in all Electronics Printers!",
                    MsrImGuiStyle.StatusOk,
                    badgeText: "LAB CERTIFIED");
                ImGui.Spacing();
            }

            _feedback.Draw(spacingAfter: true);

            // 2. Top 5-Card Research KPI Strip
            DrawKpiStrip(active, speedMult, worldRpPerSec, unlockedCount, verifyingCount, totalRdStoredTb, totalRdPoolTb);
            ImGui.Spacing();

            // 3. Compact Sub-Tab Bar + Right-Aligned Pacing Badge & Creative Controls
            DrawSubTabAndToolbar(ctx, snap, unlockedCount, speedMult);
            ImGui.Spacing();

            // 4. Sub-Tab Content
            if (ctx.ResearchSubTab == MsrResearchSubTab.Clusters)
            {
                _clustersView.Draw(ctx, speedMult, worldRpPerSec, totalRdStoredTb, totalRdPoolTb, ref _feedback);
            }
            else
            {
                _treeView.Draw(ctx, active, speedMult, worldRpPerSec, verifyingCount, totalRdPoolTb, ref _feedback);
            }
        }

        private static void DrawKpiStrip(
            MsrResearchNode active,
            float speedMult,
            float worldRpPerSec,
            int unlockedCount,
            int verifyingCount,
            float totalRdStoredTb,
            float totalRdPoolTb)
        {
            string phaseVal = active != null
                ? (active.IsStorageStalled ? "SAN FULL!" : MsrResearchEngine.GetPhaseLabel(active.Phase))
                : (verifyingCount > 0 ? $"{verifyingCount} Verifying" : "Idle");
            string phaseSub = active != null ? active.Title : "Select a Tier 2–4 project below";
            Vector4 phaseAccent = (active != null && active.IsStorageStalled) ? MsrImGuiStyle.StatusErr
                                : active != null ? MsrImGuiStyle.AccentOrange
                                : verifyingCount > 0 ? MsrImGuiStyle.StatusOk
                                : MsrImGuiStyle.TextMuted;

            string techSub = $"Compute T{MsrResearchEngine.GetHighestUnlockedTier(MsrResearchBranch.Compute)} · SAN T{MsrResearchEngine.GetHighestUnlockedTier(MsrResearchBranch.Storage)} · Net T{MsrResearchEngine.GetHighestUnlockedTier(MsrResearchBranch.Networking)}";
            string computeSub = Mathf.Abs(speedMult - 1.0f) > 0.005f
                ? $"Speed {speedMult:0.##}x · {MsrResearchEngine.ContributingGroupCount} R&D cluster(s)"
                : $"{MsrResearchEngine.ContributingGroupCount} R&D cluster(s) across all rooms";

            MsrImGuiWidgets.KpiStrip(
                new MsrKpiItem("ACTIVE PIPELINE", phaseVal, phaseSub, phaseAccent),
                new MsrKpiItem("WORLD R&D COMPUTE", $"{worldRpPerSec:F1} RP/s",
                    computeSub, MsrImGuiStyle.UnitCompute),
                new MsrKpiItem("R&D SAN DATASET", $"{MsrHardwareSpecs.FormatStorageTb(totalRdStoredTb)} / {MsrHardwareSpecs.FormatStorageTb(totalRdPoolTb)}",
                    (active != null && active.IsStorageStalled) ? "SAN FULL — Add Storage Servers!" : "Accumulates during Compute; purged on Upload",
                    (active != null && active.IsStorageStalled) ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.UnitStorage),
                new MsrKpiItem("R&D WAN & SAN I/O", $"WAN {MsrResearchEngine.TotalWorldRdWanGBps * speedMult:F2} GB/s",
                    $"SAN I/O {MsrResearchEngine.TotalWorldRdStorageIoGBps:F1} GB/s (DL & Lab Upload)", MsrImGuiStyle.AccentCyan),
                new MsrKpiItem("TECH UNLOCKED", $"{unlockedCount} / {MsrResearchEngine.Nodes.Length}", techSub, MsrImGuiStyle.StatusOk));
        }

        private void DrawSubTabAndToolbar(MsrConsoleContext ctx, MsrNetworkSnapshot snap, int unlockedCount, float speedMult)
        {
            int enabledOnNet = 0;
            long scopeId = MsrHypervisorEngine.GetNetworkScopeId(snap);
            for (int i = 0; i < snap.Groups.Count; i++)
            {
                string gn = snap.Groups[i].GroupName;
                if (MsrResearchEngine.IsGroupRdEnabled(scopeId, gn) &&
                    !MsrHypervisorEngine.IsGroupBlackBoxDedicatedLocked(snap, gn))
                {
                    enabledOnNet++;
                }
            }

            string treeLbl = $"Tech Tree ({unlockedCount}/{MsrResearchEngine.Nodes.Length})##RdSubTree";
            string clusLbl = snap.Groups.Count > 0
                ? $"R&D Clusters ({enabledOnNet}/{snap.Groups.Count} ON)##RdSubClus"
                : "R&D Clusters (0)##RdSubClus";

            if (MsrImGuiWidgets.Button(treeLbl, ctx.ResearchSubTab == MsrResearchSubTab.TechTree ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.ToneDark))
                ctx.ResearchSubTab = MsrResearchSubTab.TechTree;
            ImGui.SameLine();

            MsrButtonTone clusTone = ctx.ResearchSubTab == MsrResearchSubTab.Clusters
                ? MsrImGuiStyle.ToneOrange
                : (MsrResearchEngine.ContributingGroupCount == 0 && snap.Groups.Count > 0 ? MsrImGuiStyle.TonePrimary : MsrImGuiStyle.ToneDark);
            if (MsrImGuiWidgets.Button(clusLbl, clusTone))
                ctx.ResearchSubTab = MsrResearchSubTab.Clusters;

            // Right side: Pacing badge (with config instructions tooltip) + Creative Mode buttons
            bool showCreative = WorldManager.IsCreative() && !ctx.ViewOnly;
            bool customSpeed = Mathf.Abs(speedMult - 1.0f) > 0.005f;
            string paceBadge = $"PACING {speedMult:0.##}x";
            float sp = ImGui.GetStyle().ItemSpacing.x;
            float rightW = MsrImGuiWidgets.MeasureBadgeWidth(paceBadge);
            if (showCreative)
            {
                rightW += sp + MsrImGuiWidgets.MeasureButtonWidth("Unlock All T2–T4##CrUnlAll")
                        + sp + MsrImGuiWidgets.MeasureButtonWidth("Reset T1##CrResAll");
            }

            if (ImGui.GetContentRegionAvail().x >= rightW + 16f)
            {
                ImGui.SameLine();
                MsrImGuiWidgets.AlignRight(rightW, minGap: 8f);
            }
            else
            {
                ImGui.Spacing();
            }

            MsrImGuiWidgets.Badge(paceBadge, customSpeed ? MsrImGuiStyle.AccentCyan : MsrImGuiStyle.TextSecondary);
            if (ImGui.IsItemHovered())
            {
                MsrImGuiWidgets.ShowTooltip(
                    "Default 1.0x R&D is calibrated for late-game multi-rack datacenters (~2+ Storage Racks of SAN + multi-rack Compute).\n" +
                    "Solo or casual players can adjust ResearchSpeedMultiplier (0.1x–100x) anytime in StationeersLaunchPad Mod Config or BepInEx/config/com.modularserverrack.cfg.");
            }

            if (showCreative)
            {
                ImGui.SameLine();
                if (ctx.ControlButton("Unlock All T2–T4##CrUnlAll", MsrImGuiStyle.ToneOk))
                {
                    ctx.Motherboard.SendCreativeSetResearch(unlockAll: true);
                    _feedback.Show("Creative Mode: Unlocked all T2–T4 blueprints in all Electronics Printers.", 4.5f, MsrImGuiStyle.StatusOk);
                }
                ImGui.SameLine();
                if (ctx.ControlButton("Reset T1##CrResAll", MsrImGuiStyle.ToneDanger))
                {
                    ctx.Motherboard.SendCreativeSetResearch(unlockAll: false);
                    _feedback.Show("Creative Mode: Reset R&D Tech Tree back to Tier 1 only.", 4.5f, MsrImGuiStyle.StatusWarn);
                }
            }
        }
    }
}
