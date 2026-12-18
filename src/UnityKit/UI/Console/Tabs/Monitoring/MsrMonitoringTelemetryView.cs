using System;
using System.Collections.Generic;
using ImGuiNET;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Monitoring Sub-Tab 3: Telemetry &amp; Capacity.
    /// Houses inline rolling 60-second telemetry plots, whole-network Resource Pool bars,
    /// the Per-Cluster Compute/Delay/SAN summary matrix, and 8 Hosting Paths readiness.
    /// </summary>
    internal sealed class MsrMonitoringTelemetryView
    {
        private readonly List<MsrNetworkSnapshot> _singleSnapBuf = new List<MsrNetworkSnapshot>(1);
        private MsrTelemetryChartCategory _chartCategory = MsrTelemetryChartCategory.All;

        public void Reset()
        {
            _chartCategory = MsrTelemetryChartCategory.All;
        }

        public void Draw(
            MsrConsoleContext ctx,
            List<MsrActiveContract> contracts,
            List<MsrHypervisorEngine.MsrRdVmEntry> rdVms)
        {
            Draw(ctx, null, contracts, rdVms);
        }

        public void Draw(
            MsrConsoleContext ctx,
            IReadOnlyList<MsrNetworkSnapshot> snaps,
            List<MsrActiveContract> contracts,
            List<MsrHypervisorEngine.MsrRdVmEntry> rdVms)
        {
            MsrNetworkSnapshot snap = ctx?.Snapshot;
            if (snap == null) return;

            IReadOnlyList<MsrNetworkSnapshot> scopeSnaps;
            if (snaps != null && snaps.Count > 0)
            {
                scopeSnaps = snaps;
            }
            else
            {
                _singleSnapBuf.Clear();
                _singleSnapBuf.Add(snap);
                scopeSnaps = _singleSnapBuf;
            }

            // =================================================================
            // 1. ROLLING 60-SECOND NOC TELEMETRY CHARTS
            // =================================================================
            MsrTelemetryChartsView.DrawCategoryBarAndCharts(
                snap,
                ctx.Telemetry,
                ref _chartCategory,
                "MonTel",
                allModePlotHeight: 126f,
                filteredPlotHeight: 165f,
                drawTrailingToolbarControls: () =>
                {
                    float sp = ImGui.GetStyle().ItemSpacing.x;
                    string popLbl = ctx.TelemetryPopup.IsOpen ? "Close Pop-Out##MonTelPop" : "Pop Out Monitor##MonTelPop";
                    float rightW = MsrImGuiWidgets.MeasureButtonWidth(popLbl) + MsrImGuiWidgets.MeasureButtonWidth("Clear History") + sp;
                    MsrImGuiWidgets.AlignRight(rightW, minGap: 8f);
                    if (MsrImGuiWidgets.Button("Clear History##MonTelClr", MsrImGuiStyle.ToneDark))
                        ctx.Telemetry.Clear();
                    ImGui.SameLine();
                    if (MsrImGuiWidgets.Button(popLbl, ctx.TelemetryPopup.IsOpen ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.TonePrimary))
                        ctx.TelemetryPopup.Toggle();
                },
                wrapPlotsInChild: false);

            ImGui.Spacing();
            ImGui.Spacing();

            // =================================================================
            // 2. WHOLE-NETWORK HARDWARE & RESOURCE POOL BARS
            // =================================================================
            List<MsrActiveContract> localContracts = scopeSnaps.Count > 1 ? MsrHypervisorEngine.GetContractsForSnapshot(snap) : contracts;
            List<MsrHypervisorEngine.MsrRdVmEntry> localRdVms = scopeSnaps.Count > 1 ? MsrHypervisorEngine.GetRdVmsForSnapshot(snap) : rdVms;

            MsrNetworkLiveSummary live = ctx.Telemetry.SampleCount > 0
                ? ctx.Telemetry.Latest
                : MsrTelemetrySampler.ComputeSummary(snap, localContracts, localRdVms);

            int usedContractVcpu = 0;
            if (localContracts != null)
            {
                for (int i = 0; i < localContracts.Count; i++)
                    usedContractVcpu += localContracts[i].TotalCpuCores;
            }
            float netVcpuRatio = snap.TotalCpuCores > 0 ? (float)usedContractVcpu / snap.TotalCpuCores : 0f;

            string vmSummary = localRdVms != null && localRdVms.Count > 0
                ? $"{live.RunningVms}/{live.TotalVms} Contract + {localRdVms.Count} R&D VMs"
                : $"{live.RunningVms}/{live.TotalVms} VMs";
            string hdrScope = scopeSnaps.Count > 1 ? $"LIVE LOCAL HARDWARE & UTILIZATION ({snap.NetworkName})" : "LIVE NETWORK HARDWARE & UTILIZATION";
            MsrImGuiWidgets.SectionHeader(
                hdrScope,
                $"{vmSummary} · Active {MsrHardwareSpecs.FormatPower(snap.TotalWatts)} / Peak {MsrHardwareSpecs.FormatPower(snap.TotalPeakWatts)}");
            ImGui.Spacing();

            MsrResourcePoolBars.DrawWholeNetworkPoolTable(
                "##MonPoolTable",
                snap,
                live.LiveCpuMhz,
                live.DemandCpuMhz,
                live.CpuContention,
                usedContractVcpu,
                netVcpuRatio,
                live.UsedRamGb,
                live.UsedGpuCores,
                live.UsedGpuVram,
                live.UsedSanTb,
                live.UsedSanIo,
                live.UsedWanGbps,
                live.LiveRamGb,
                live.LiveGpuMhz,
                live.LiveSanTb,
                live.LiveSanIo,
                live.LiveWanGbps,
                live.AnySanFull,
                live.AnySanHigh,
                live.LiveLanGbps);

            // =================================================================
            // 3. PER-CLUSTER COMPUTE, DELAY & SAN MATRIX
            // =================================================================
            bool anyGroups = false;
            for (int si = 0; si < scopeSnaps.Count; si++)
            {
                if (scopeSnaps[si] != null && scopeSnaps[si].Groups.Count > 0) { anyGroups = true; break; }
            }

            if (anyGroups)
            {
                bool multiSite = scopeSnaps.Count > 1;
                ImGui.Spacing();
                MsrImGuiWidgets.SectionHeader("MSR-VE CLUSTERS — DELAY & CAPACITY BREAKDOWN",
                    "Click a Cluster to inspect in MSR-VE or click VMs to triage in All VMs", MsrImGuiStyle.AccentCyan);
                ImGui.Spacing();

                ImGuiTableFlags grpFlags = ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.BordersOuter | ImGuiTableFlags.RowBg |
                                           ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.PadOuterX;
                if (ImGui.BeginTable("##MonGroupMatrix", 7, grpFlags))
                {
                    ImGui.TableSetupColumn("MSR-VE Cluster", ImGuiTableColumnFlags.WidthStretch, 1.05f);
                    ImGui.TableSetupColumn("Compute Hosts", ImGuiTableColumnFlags.WidthStretch, 0.85f);
                    ImGui.TableSetupColumn("VMs", ImGuiTableColumnFlags.WidthStretch, 0.72f);
                    ImGui.TableSetupColumn("CPU Demand / Pool", ImGuiTableColumnFlags.WidthStretch, 1.15f);
                    ImGui.TableSetupColumn("GPU Demand / Pool", ImGuiTableColumnFlags.WidthStretch, 1.15f);
                    ImGui.TableSetupColumn("Worst Host Delay", ImGuiTableColumnFlags.WidthStretch, 0.90f);
                    ImGui.TableSetupColumn("SAN I/O & Pool", ImGuiTableColumnFlags.WidthStretch, 1.25f);
                    MsrKit.TableHeaders();

                    float rowH = Mathf.Ceil(MsrImGuiWidgets.LineHeight + 10f);
                    for (int si = 0; si < scopeSnaps.Count; si++)
                    {
                        MsrNetworkSnapshot sSnap = scopeSnaps[si];
                        if (sSnap == null) continue;
                        long sScopeId = MsrHypervisorEngine.GetNetworkScopeId(sSnap);
                        string siteTag = multiSite && !string.IsNullOrEmpty(sSnap.NetworkName) ? $"[{sSnap.NetworkName}] " : string.Empty;

                        for (int g = 0; g < sSnap.Groups.Count; g++)
                        {
                            MsrGroupSnapshot grp = sSnap.Groups[g];
                            MsrGroupAllocation alloc = MsrHypervisorEngine.ComputeGroupAllocation(sSnap, grp.GroupName);
                            float sanDelay = Math.Max(alloc.GroupSanIoDelayMs, MsrHypervisorEngine.GetGroupSanIoDelayMs(sScopeId, grp.GroupName));
                            float worstHostDelay = Math.Max(alloc.WorstHostCpuDelayMs, alloc.WorstHostGpuDelayMs);

                            ImGui.PushID($"mc_{sScopeId}_{g}");
                            ImGui.TableNextRow(ImGuiTableRowFlags.None, rowH);

                            // Col 0: Clickable Cluster link
                            ImGui.TableSetColumnIndex(0);
                            MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.AccentOrange, $"{siteTag}{grp.GroupName}");
                            if (ImGui.IsItemHovered())
                            {
                                Vector2 min = ImGui.GetItemRectMin();
                                Vector2 max = ImGui.GetItemRectMax();
                                ImGui.GetWindowDrawList().AddLine(
                                    new Vector2(min.x, max.y), new Vector2(max.x, max.y),
                                    MsrImGuiStyle.WithAlpha(MsrImGuiStyle.AccentOrange, 0.85f), 1f);
                                if (ImGui.IsItemClicked())
                                    ctx.OpenCluster(grp.GroupName, MsrVeNodeKind.ClusterRoot, sScopeId);
                            }

                            // Col 1: Compute Hosts
                            ImGui.TableSetColumnIndex(1);
                            Vector4 hcCol = grp.OnlineComputeCount == 0 && grp.ComputeCount > 0 ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.TextPrimary;
                            MsrImGuiWidgets.TextColored(hcCol, $"{grp.OnlineComputeCount}/{grp.ComputeCount} ({grp.OnlineCpuCores}c)");

                            // Col 2: Clickable VMs count -> jumps to All VMs filtered to cluster
                            ImGui.TableSetColumnIndex(2);
                            string vmLbl = alloc.RdVmCount > 0 ? $"{alloc.TotalVmCount} (+{alloc.RdVmCount})" : $"{alloc.TotalVmCount}";
                            MsrImGuiWidgets.TextColored(MsrImGuiStyle.UnitCompute, vmLbl);
                            if (ImGui.IsItemHovered())
                            {
                                Vector2 min = ImGui.GetItemRectMin();
                                Vector2 max = ImGui.GetItemRectMax();
                                ImGui.GetWindowDrawList().AddLine(
                                    new Vector2(min.x, max.y), new Vector2(max.x, max.y),
                                    MsrImGuiStyle.WithAlpha(MsrImGuiStyle.UnitCompute, 0.85f), 1f);
                                if (ImGui.IsItemClicked())
                                    ctx.OpenMonitoring(MsrMonitoringSubTab.AllVms, grp.GroupName);
                            }

                            // Col 3: CPU Demand / Pool
                            ImGui.TableSetColumnIndex(3);
                            MsrImGuiWidgets.TextEllipsis(
                                alloc.HasCpuContention ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.TextSecondary,
                                $"{MsrHardwareSpecs.FormatCpuFreqMhz(alloc.TotalDemandCpuMhz)} / {MsrHardwareSpecs.FormatCpuFreqMhz(grp.OnlineCpuMhz)}");

                            // Col 4: GPU Demand / Pool
                            ImGui.TableSetColumnIndex(4);
                            if (grp.OnlineGpuCores > 0 || alloc.TotalDemandGpuMhz > 1f)
                            {
                                MsrImGuiWidgets.TextEllipsis(
                                    alloc.HasGpuContention ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.TextSecondary,
                                    $"{MsrHardwareSpecs.FormatCpuFreqMhz(alloc.TotalDemandGpuMhz)} / {MsrHardwareSpecs.FormatCpuFreqMhz(grp.OnlineGpuMhz)}");
                            }
                            else
                            {
                                MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "—");
                            }

                            // Col 5: Worst Host Delay
                            ImGui.TableSetColumnIndex(5);
                            Vector4 hdCol = worstHostDelay > 25f ? MsrImGuiStyle.StatusErr
                                          : worstHostDelay > 12f ? MsrImGuiStyle.StatusWarn
                                          : MsrImGuiStyle.StatusOk;
                            MsrImGuiWidgets.TextColored(hdCol, $"{worstHostDelay:F0} ms");

                            // Col 6: SAN I/O & Thin Pool
                            ImGui.TableSetColumnIndex(6);
                            Vector4 sanCol = alloc.IsSanFull ? MsrImGuiStyle.StatusErr
                                           : (alloc.IsSanHigh || sanDelay >= 10f) ? MsrImGuiStyle.StatusWarn
                                           : MsrImGuiStyle.TextSecondary;
                            MsrImGuiWidgets.TextEllipsis(sanCol,
                                $"{alloc.LiveStorageIoGbps:F1}/{grp.OnlineStorageThroughputGbps:F1} G/s (+{sanDelay:F0}ms) · {MsrHardwareSpecs.FormatStorageTb(alloc.LiveTotalStorageTb)}/{MsrHardwareSpecs.FormatStorageTb(grp.OnlineStorageTb)}");

                            ImGui.PopID();
                        }
                    }
                    ImGui.EndTable();
                }
            }

            // =================================================================
            // 4. 8 HOSTING PATHS — WHOLE-NETWORK READINESS
            // =================================================================
            ImGui.Spacing();
            MsrImGuiWidgets.SectionHeader("8 HOSTING PATHS — WHOLE-NETWORK READINESS", "Per-cluster readiness in MSR-VE tab", MsrImGuiStyle.AccentOrange);
            ImGui.Spacing();

            List<MsrHostingPathReadiness> networkPaths = MsrServerGroups.EvaluateHostingPaths(
                snap.TotalCpuCores,
                snap.TotalRamGb,
                snap.TotalGpuCores,
                snap.TotalGpuVramGb,
                snap.TotalStorageTb,
                snap.TotalStorageThroughputGbps,
                snap.TotalLanMaxServers,
                snap.LanCapacityShortfall,
                snap.TotalWanBandwidthGbps,
                snap.BestWanTier,
                snap.HasFirewall && snap.HasPin && snap.PrimaryFirewallRackOnline,
                snap.SecurityLevel,
                snap.IsBridgedAirGapBroken);

            MsrHostingPathsTable.Draw("##MonHostingPathsTable", networkPaths);
        }
    }
}
