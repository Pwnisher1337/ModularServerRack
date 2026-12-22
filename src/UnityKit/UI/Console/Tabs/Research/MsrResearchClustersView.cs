using System;
using System.Collections.Generic;
using ImGuiNET;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Sub-tab 2 of RESEARCH: Federated R&amp;D Lab Cluster manager across Local Site + Tunneled Linked Sites.
    /// Enforces dedicated cluster role separation (Production vs R&amp;D Lab) with 1-click role switches.
    /// </summary>
    internal sealed class MsrResearchClustersView
    {
        private readonly struct FederatedClusterRow
        {
            public readonly MsrNetworkSnapshot SiteSnap;
            public readonly MsrGroupSnapshot Group;
            public readonly string SiteLabel;
            public readonly bool IsLocal;
            public readonly bool IsTunnelUp;
            public readonly MsrRack12U AnchorRack;

            public FederatedClusterRow(
                MsrNetworkSnapshot siteSnap,
                MsrGroupSnapshot group,
                string siteLabel,
                bool isLocal,
                bool isTunnelUp,
                MsrRack12U anchorRack)
            {
                SiteSnap = siteSnap;
                Group = group;
                SiteLabel = siteLabel;
                IsLocal = isLocal;
                IsTunnelUp = isTunnelUp;
                AnchorRack = anchorRack;
            }
        }

        private readonly List<FederatedClusterRow> _rows = new List<FederatedClusterRow>(16);
        private readonly List<MsrZpoolOptionInfo> _zpoolScratch = new List<MsrZpoolOptionInfo>(8);

        public void Reset() => _rows.Clear();

        public void Draw(MsrConsoleContext ctx, ref MsrTimedBanner feedback)
        {
            MsrNetworkSnapshot localSnap = ctx?.Snapshot;
            if (localSnap == null) return;

            CollectFederatedRows(ctx, localSnap);

            float speedMult = MsrDifficultyProfile.EffectiveResearchSpeedMult;
            float worldRpPerSec = MsrResearchEngine.TotalWorldRpPerSec * speedMult;
            float totalRdStoredTb = MsrResearchEngine.GetTotalAccumulatedRdStorageTb();
            float totalRdPoolTb = MsrResearchEngine.TotalWorldRdFreeStorageTb;

            int labClusters = 0;
            for (int i = 0; i < _rows.Count; i++)
                if (_rows[i].Group.Role == MsrClusterRole.ResearchLab) labClusters++;

            MsrImGuiWidgets.BadgedSectionHeader(
                "FEDERATED R&D LAB CLUSTERS",
                $"{labClusters} Lab / {_rows.Count} Cluster(s) · {worldRpPerSec:F1} RP/s · SAN {MsrHardwareSpecs.FormatStorageTb(totalRdStoredTb)} / {MsrHardwareSpecs.FormatStorageTb(totalRdPoolTb)}",
                labClusters > 0 ? $"{labClusters} R&D LAB{(labClusters == 1 ? "" : "S")}" : "NO LAB DESIGNATED",
                labClusters > 0 ? MsrImGuiStyle.AccentCyan : MsrImGuiStyle.StatusWarn,
                null,
                MsrImGuiStyle.AccentOrange,
                helpCtx: ctx,
                helpTopic: MsrGuideTopicId.ResearchLivingLabs);
            ImGui.Spacing();

            // Architecture + Mutual Exclusion Info Box
            string minLabReason;
            bool minLabOk = MsrResearchEngine.CheckHasMinimalLabOnline(out minLabReason);
            if (!minLabOk)
            {
                MsrImGuiWidgets.InfoBox(
                    "RdClustersNeedLabBox",
                    minLabReason,
                    "Dedicate an empty cluster below to R&D Lab with >= 1 online Compute Host, >= 1 Storage Server, and WAN access. R&D Lab clusters reject Contracts and dedicate 100% of their resources to living Lab VM fleets.",
                    MsrImGuiStyle.StatusWarn,
                    "DEDICATED R&D LAB REQUIRED");
                ImGui.Spacing();
            }
            else
            {
                MsrImGuiWidgets.InfoBox(
                    "RdClustersRuleBox",
                    "Production vs R&D Lab Mutual Exclusion (Strict Zero-Rob WAN)",
                    $"Clusters in R&D Lab role host living Core + Sweep VM fleets and are excluded from Production Contracts & Migrations. Any cluster with active or migrating Contracts stays locked in Production until idle. Lab WAN uses up to {MsrResearchEngine.LabWanCapPct}% of excess WAN after Contracts.",
                    MsrImGuiStyle.AccentCyan,
                    "CLUSTER ROLE ISOLATION");
                ImGui.Spacing();
            }

            if (_rows.Count == 0)
            {
                MsrImGuiWidgets.InfoBox(
                    "RdNoGroups",
                    "No MSR-VE Clusters exist yet.",
                    "Open MSR-VE -> create a cluster and assign >= 1 Compute + Storage Server to build an R&D Lab.",
                    MsrImGuiStyle.StatusWarn,
                    "NO CLUSTERS DEFINED");
                ImGui.Spacing();
                if (MsrImGuiWidgets.Button("Open MSR-VE ->##RdNoGrpVe", MsrImGuiStyle.TonePrimary))
                    ctx.OpenGroup(string.Empty);
                return;
            }

            MsrTimedBanner localFeedback = feedback;
            ImGuiStylePtr style = ImGui.GetStyle();
            ImGuiTableFlags flags = MsrKit.DataTableFlags;

            if (ImGui.BeginTable("##RdFedClustersTbl", 6, flags))
            {
                try
                {
                    float roleW = Mathf.Max(110f, MsrKit.MeasureTag("Production") + style.CellPadding.x * 2f);
                    float actW = Mathf.Max(148f, MsrImGuiWidgets.MeasureButtonWidth("Switch to R&D Lab") + style.CellPadding.x * 2f);

                    ImGui.TableSetupColumn("Site · Role", ImGuiTableColumnFlags.WidthFixed, roleW + 58f);
                    ImGui.TableSetupColumn("Cluster", ImGuiTableColumnFlags.WidthStretch, 0.90f);
                    ImGui.TableSetupColumn("Hardware Pool", ImGuiTableColumnFlags.WidthStretch, 1.15f);
                    ImGui.TableSetupColumn("Lab Fleet & Output", ImGuiTableColumnFlags.WidthStretch, 1.25f);
                    ImGui.TableSetupColumn("Status", ImGuiTableColumnFlags.WidthStretch, 1.25f);
                    ImGui.TableSetupColumn("##role", ImGuiTableColumnFlags.WidthFixed, actW);
                    MsrKit.TableHeaders();

                    float rowH = Mathf.Max(MsrImGuiWidgets.FrameHeight + 12f, Mathf.Ceil(MsrImGuiWidgets.LineHeight * 2f + 10f));
                    for (int i = 0; i < _rows.Count; i++)
                    {
                        DrawClusterRow(ctx, _rows[i], i, rowH, speedMult, _zpoolScratch, ref localFeedback);
                    }
                }
                finally
                {
                    ImGui.EndTable();
                }
            }
            feedback = localFeedback;

            ImGui.Spacing();
            if (MsrImGuiWidgets.Button("Back to Tech Tree##RdBackTree", MsrImGuiStyle.ToneDark))
                ctx.ResearchSubTab = MsrResearchSubTab.TechTree;
        }

        private void CollectFederatedRows(MsrConsoleContext ctx, MsrNetworkSnapshot localSnap)
        {
            _rows.Clear();
            string localName = MsrVeExplorerTreeView.FormatSiteDisplayName(localSnap, "Local Site");
            MsrRack12U localAnchor = localSnap.Racks.Count > 0 ? localSnap.Racks[0].RackRef : null;
            for (int i = 0; i < localSnap.Groups.Count; i++)
            {
                _rows.Add(new FederatedClusterRow(localSnap, localSnap.Groups[i], localName, isLocal: true, isTunnelUp: true, localAnchor));
            }

            for (int s = 0; s < ctx.LinkedSites.Count; s++)
            {
                MsrLinkedSiteSnapshot ls = ctx.LinkedSites[s];
                if (ls?.Snapshot == null) continue;
                string siteName = !string.IsNullOrEmpty(ls.SiteName)
                    ? ls.SiteName
                    : MsrVeExplorerTreeView.FormatSiteDisplayName(ls.Snapshot, "Remote Site");
                MsrRack12U remoteAnchor = ls.Snapshot.Racks.Count > 0 ? ls.Snapshot.Racks[0].RackRef : null;
                for (int i = 0; i < ls.Snapshot.Groups.Count; i++)
                {
                    _rows.Add(new FederatedClusterRow(ls.Snapshot, ls.Snapshot.Groups[i], siteName, isLocal: false, isTunnelUp: ls.IsUp, remoteAnchor));
                }
            }
        }

        private static void DrawClusterRow(
            MsrConsoleContext ctx,
            FederatedClusterRow row,
            int index,
            float rowH,
            float speedMult,
            List<MsrZpoolOptionInfo> zpoolScratch,
            ref MsrTimedBanner feedback)
        {
            MsrNetworkSnapshot snap = row.SiteSnap;
            MsrGroupSnapshot grp = row.Group;
            bool isLab = grp.Role == MsrClusterRole.ResearchLab;
            int blockingContracts = MsrHypervisorEngine.CountContractsBlockingResearchRole(snap.ScopeId, grp.GroupName);
            bool hasTel = MsrResearchEngine.TryGetGroupTelemetry(snap.ScopeId, grp.GroupName, out MsrGroupRdTelemetry tel);

            ImGui.PushID($"RdClusRow_{snap.ScopeId}_{index}");
            try
            {
                ImGui.TableNextRow(ImGuiTableRowFlags.None, rowH);

                // Col 0: Site + Role Badge
                ImGui.TableSetColumnIndex(0);
                MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextSecondary, row.SiteLabel);
                if (ImGui.IsItemHovered())
                    MsrImGuiWidgets.SetHoverHint(row.IsLocal ? $"{row.SiteLabel}: this console's local site." : $"{row.SiteLabel}: remote site over a firewall tunnel.", MsrHintTone.Info, "SITE");
                if (isLab)
                    MsrKit.Tag("R&D Lab", MsrImGuiStyle.AccentViolet);
                else
                    MsrKit.Tag("Production", MsrImGuiStyle.TextSecondary);

                // Col 1: Cluster Name (clickable -> MSR-VE) + Contract lock note
                ImGui.TableSetColumnIndex(1);
                if (MsrKit.LinkText(grp.GroupName, MsrImGuiStyle.TextPrimary))
                    ctx.OpenCluster(grp.GroupName, MsrVeNodeKind.ClusterRoot, snap.ScopeId);
                if (ImGui.IsItemHovered())
                    MsrImGuiWidgets.SetHoverHint($"Open cluster '{grp.GroupName}' in MSR-VE.", MsrHintTone.Info, "CLUSTER");
                if (blockingContracts > 0)
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, blockingContracts == 1 ? "1 active contract" : $"{blockingContracts} active contracts");
                else if (isLab)
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "Dedicated to R&D");
                else
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "Idle");

                // Col 2: Hardware Pool (+ Target zpool selector for R&D Labs!)
                ImGui.TableSetColumnIndex(2);
                string gpuPart = grp.OnlineGpuCores > 0 ? $" · {grp.OnlineGpuCores} GPU" : string.Empty;
                MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextSecondary,
                    $"{grp.OnlineActiveComputeHosts}/{grp.TotalRegisteredComputeHosts} Host · {grp.OnlineCpuCores} pCPU{gpuPart}");
                if (isLab && row.IsTunnelUp && !ctx.ViewOnly && grp.OnlineStorageCount > 0)
                {
                    string rdPoolPref = MsrHypervisorEngine.GetGroupRdStoragePool(snap.ScopeId, grp.GroupName);
                    float zpoolAvailW = Mathf.Max(130f, ImGui.GetContentRegionAvail().x - 4f);
                    if (MsrZpoolPicker.DrawZpoolCombo(
                            $"##RdClusZpool_{snap.ScopeId}_{index}",
                            snap,
                            grp,
                            ref rdPoolPref,
                            zpoolScratch,
                            minWidth: Mathf.Min(185f, zpoolAvailW),
                            maxWidth: Mathf.Min(320f, zpoolAvailW)))
                    {
                        MsrZpoolPicker.DispatchRdPoolChange(ctx, snap, row.AnchorRack, grp.GroupName, rdPoolPref, ref feedback);
                    }
                    if (ImGui.IsItemHovered())
                        MsrImGuiWidgets.SetHoverHint($"Select which OpenZFS Pool (zpool) within '{grp.GroupName}' hosts R&D scratch datasets.", MsrHintTone.Info, "ZPOOL");
                }
                else
                {
                    MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextMuted,
                        grp.OnlineStorageCount > 0
                            ? $"ZFS {MsrHardwareSpecs.FormatStorageTb(grp.OnlineStorageTb)} ({grp.OnlineStorageThroughputGbps:F1} GB/s)"
                            : "No 2U Storage VDEV");
                }

                // Col 3: Live Lab Fleet & Output
                ImGui.TableSetColumnIndex(3);
                if (isLab && hasTel)
                {
                    float rp = tel.RpPerSec * speedMult;
                    string vmTxt = tel.QueuedVmCount > 0
                        ? $"{tel.RunningVmCount} Run · {tel.QueuedVmCount} Queued"
                        : $"{tel.RunningVmCount} Lab VM(s)";
                    string outTxt = rp > 0.01f
                        ? $"{rp:F1} RP/s · Delay {tel.AvgDelayMs:F0}ms · Eff {tel.Efficiency * 100f:F0}%"
                        : $"Delay {tel.AvgDelayMs:F0}ms · SAN {MsrHardwareSpecs.FormatStorageTb(tel.ReservedRdStorageTb)}";
                    MsrImGuiWidgets.TextColored(tel.QueuedVmCount > 0 ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.TextPrimary, vmTxt);
                    MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextSecondary, outTxt);
                }
                else if (isLab)
                {
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, "Standby");
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "Ready for a project");
                }
                else
                {
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "—");
                }

                // Col 4: Status Note
                ImGui.TableSetColumnIndex(4);
                if (!row.IsTunnelUp)
                {
                    MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.StatusErr, "WAN Tunnel Down — control unreachable");
                }
                else if (isLab && hasTel && !string.IsNullOrEmpty(tel.StatusNote))
                {
                    Vector4 stCol = tel.QueuedVmCount > 0 || tel.FreeStorageIoGbps <= 0.01f
                        ? MsrImGuiStyle.StatusWarn
                        : (tel.RpPerSec > 0.01f ? MsrImGuiStyle.StatusOk : MsrImGuiStyle.TextSecondary);
                    MsrImGuiWidgets.TextEllipsis(stCol, tel.StatusNote);
                }
                else if (blockingContracts > 0)
                {
                    // Not a fault: just why the role can't change yet (full text in the hint bar)
                    MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextSecondary, "In use by contracts");
                    if (ImGui.IsItemHovered())
                        MsrImGuiWidgets.SetHoverHint($"Evacuate or finish {blockingContracts} contract(s) before converting this cluster to an R&D Lab.", MsrHintTone.Info, "LOCK");
                }
                else
                {
                    MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextMuted,
                        isLab ? "Hosts & SAN dedicated to Research" : "Available to convert to R&D Lab");
                }

                // Col 5: Action
                ImGui.TableSetColumnIndex(5);
                bool canMutate = row.IsTunnelUp && row.AnchorRack != null && (!isLab ? blockingContracts == 0 : true);
                if (isLab)
                {
                    if (ctx.ControlButton($"-> Production##RdToProd_{snap.ScopeId}_{index}", MsrImGuiStyle.ToneDark, !canMutate) && canMutate)
                    {
                        ctx.Motherboard.SendSetGroupRd(row.AnchorRack, grp.GroupName, false);
                        feedback.Show($"Switched '{grp.GroupName}' ({row.SiteLabel}) to Production Role.", 4f, MsrImGuiStyle.TextSecondary);
                    }
                }
                else if (blockingContracts > 0)
                {
                    MsrKit.RowAction($"##RdLock_{snap.ScopeId}_{index}", "-> R&D Lab", MsrTone.Ok, disabled: true);
                    if (ImGui.IsItemHovered())
                        MsrImGuiWidgets.SetHoverHint($"Cannot become R&D Lab while {blockingContracts} Production Contract(s) are assigned or migrating here.", MsrHintTone.Warn, "LOCK");
                }
                else
                {
                    if (ctx.ControlButton($"-> R&D Lab##RdToLab_{snap.ScopeId}_{index}", MsrImGuiStyle.ToneOk, !canMutate) && canMutate)
                    {
                        ctx.Motherboard.SendSetGroupRd(row.AnchorRack, grp.GroupName, true);
                        feedback.Show($"Dedicated '{grp.GroupName}' ({row.SiteLabel}) as an R&D Lab cluster.", 4f, MsrImGuiStyle.AccentCyan);
                    }
                }
            }
            finally
            {
                ImGui.PopID();
            }
        }
    }
}
