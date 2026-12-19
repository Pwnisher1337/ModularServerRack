using System;
using System.Collections.Generic;
using ImGuiNET;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    internal enum MsrHeatmapColorMode
    {
        OverallHealth = 0,
        DelayMs = 1,
        ComputeLoad = 2,
        RackTemp = 3
    }

    internal struct MsrHostHeatmapTile
    {
        public MsrRackSnapshot Rack;
        public MsrUnitSnapshot Unit;
        public long RackRefId;
        public long UnitRefId;
        public long SiteScopeId;
        public string SiteNetworkId;
        public string ShortTitle;
        public string RackSlotTag;
        public string MetricsLine;
        public string MiniPill;
        public string LocateLabel;
        public float CpuLoadPct;
        public float GpuLoadPct;
        public float MaxDelayMs;
        public float RackTempC;
        public int VmCount;
        public int PinnedVmCount;
        public int ClockCappedVmCount;
        public MsrHostMaintenanceState MaintenanceState;
        public float DrainProgress01;
        public bool HasNoisyNeighbor;
        public bool HasDegradedVm;
        public bool IsRackFaultedOrOffline;
        public byte OverallSeverity; // 0 = Idle, 1 = Healthy Active, 2 = Advisory/Warm, 3 = Warning, 4 = Critical
    }

    /// <summary>
    /// Row-virtualized, <see cref="ImDrawListPtr"/>-rendered Interactive Physical Host Heatmap Grid
    /// across all 1U/2U Compute Servers, individual seated 4U Compute Blades, and optional 2U Storage nodes.
    /// Zero per-frame string formatting — all tile strings are pre-formatted on snapshot refresh.
    /// </summary>
    internal sealed class MsrHostHeatmapView
    {
        private const string UnassignedFilterKey = "__UNASSIGNED__";
        private const float MinTileW = 186f;
        private const float TileH = 58f;
        private const float GapX = 6f;
        private const float GapY = 6f;

        private readonly List<MsrHostHeatmapTile> _allTiles = new List<MsrHostHeatmapTile>(64);
        private readonly List<int> _filteredIndices = new List<int>(64);
        private readonly Dictionary<int, MsrActiveContract> _vmToContract = new Dictionary<int, MsrActiveContract>(128);
        private readonly List<MsrNetworkSnapshot> _singleSnapBuf = new List<MsrNetworkSnapshot>(1);
        private readonly List<string> _uniqueGroups = new List<string>(16);

        private string _groupFilter = string.Empty;
        private MsrHeatmapColorMode _colorMode = MsrHeatmapColorMode.OverallHealth;
        private bool _issuesOnly;
        private bool _includeStorage;
        private bool _dirty = true;
        private long _contextMenuUnitRefId;
        private int _lastScopeCount;

        public void Reset()
        {
            _allTiles.Clear();
            _filteredIndices.Clear();
            _vmToContract.Clear();
            _uniqueGroups.Clear();
            _groupFilter = string.Empty;
            _colorMode = MsrHeatmapColorMode.OverallHealth;
            _issuesOnly = false;
            _includeStorage = false;
            _dirty = true;
            _contextMenuUnitRefId = 0L;
            _lastScopeCount = 0;
        }

        public void MarkDirty() => _dirty = true;

        public void Draw(MsrConsoleContext ctx) => Draw(ctx, null);

        public void Draw(MsrConsoleContext ctx, IReadOnlyList<MsrNetworkSnapshot> snaps)
        {
            MsrNetworkSnapshot primary = ctx?.Snapshot;
            if (primary == null) return;

            IReadOnlyList<MsrNetworkSnapshot> scopeSnaps;
            if (snaps != null && snaps.Count > 0)
            {
                scopeSnaps = snaps;
            }
            else
            {
                _singleSnapBuf.Clear();
                _singleSnapBuf.Add(primary);
                scopeSnaps = _singleSnapBuf;
            }

            if (_lastScopeCount != scopeSnaps.Count)
                _dirty = true;

            if (_dirty)
            {
                _lastScopeCount = scopeSnaps.Count;
                RebuildTiles(scopeSnaps);
            }

            DrawToolbar();
            ImGui.Spacing();

            if (_filteredIndices.Count == 0)
            {
                MsrImGuiWidgets.TextColored(
                    MsrImGuiStyle.TextMuted,
                    _issuesOnly ? "No hosts with active issues match the current filter." : "No servers match the current Heatmap filter.");
                return;
            }

            float availW = Mathf.Max(220f, ImGui.GetContentRegionAvail().x);
            int cols = Mathf.Clamp(Mathf.FloorToInt((availW + GapX) / (MinTileW + GapX)), 2, 8);
            int rowCount = (_filteredIndices.Count + cols - 1) / cols;

            float inspectorH = Mathf.Ceil(MsrImGuiWidgets.LineHeight * 2f + 20f);
            float scrollH = Mathf.Max(110f, ImGui.GetContentRegionAvail().y - inspectorH - 6f);
            int hoveredTileIdx = -1;

            if (ImGui.BeginChild("##HostHeatmapGridScroll", new Vector2(0f, scrollH), false))
            {
                ImGui.PushStyleVar(ImGuiStyleVar.CellPadding, new Vector2(GapX * 0.5f, GapY * 0.5f));
                bool tblOpen = ImGui.BeginTable("##HostHeatmapGrid", cols, ImGuiTableFlags.SizingStretchSame);
                ImGui.PopStyleVar();

                if (tblOpen)
                {
                    using (var clipper = MsrListClipper.Begin(rowCount, TileH + GapY))
                    {
                        while (clipper.Step())
                        {
                            for (int r = clipper.DisplayStart; r < clipper.DisplayEnd; r++)
                            {
                                ImGui.TableNextRow(ImGuiTableRowFlags.None, TileH + GapY);
                                int baseIdx = r * cols;
                                for (int c = 0; c < cols; c++)
                                {
                                    ImGui.TableSetColumnIndex(c);
                                    int fi = baseIdx + c;
                                    if (fi < _filteredIndices.Count)
                                    {
                                        int tileIdx = _filteredIndices[fi];
                                        if (DrawTile(ctx, _allTiles[tileIdx], tileIdx))
                                            hoveredTileIdx = tileIdx;
                                    }
                                }
                            }
                        }
                    }
                    ImGui.EndTable();
                }

                DrawContextPopup(ctx);
            }
            ImGui.EndChild();

            ImGui.Spacing();
            DrawFixedInspectorStrip(hoveredTileIdx, inspectorH);
        }

        private void DrawToolbar()
        {
            string hdrSub = $"{_filteredIndices.Count} / {_allTiles.Count} host(s) · Left-click: Inspect · Shift+Click: 3D Locate · Right-click: Actions";
            MsrImGuiWidgets.SectionHeader("PHYSICAL HOST HEATMAP", hdrSub, MsrImGuiStyle.AccentCyan);
            ImGui.Spacing();

            string fPrev = string.IsNullOrEmpty(_groupFilter)
                ? "Cluster: All"
                : string.Equals(_groupFilter, UnassignedFilterKey, StringComparison.Ordinal)
                    ? "Cluster: Unassigned"
                    : $"Cluster: {_groupFilter}";
            if (MsrImGuiWidgets.BeginAutoCombo("##HmGrpCombo", fPrev, minWidth: 150f, maxWidth: 260f))
            {
                if (ImGui.Selectable("All Clusters##hm_g_all", string.IsNullOrEmpty(_groupFilter)))
                {
                    _groupFilter = string.Empty;
                    ApplyFilter();
                }
                for (int g = 0; g < _uniqueGroups.Count; g++)
                {
                    string gn = _uniqueGroups[g];
                    if (ImGui.Selectable($"{gn}##hm_g_{g}", string.Equals(_groupFilter, gn, StringComparison.OrdinalIgnoreCase)))
                    {
                        _groupFilter = gn;
                        ApplyFilter();
                    }
                }
                if (ImGui.Selectable("(Unassigned)##hm_g_un", string.Equals(_groupFilter, UnassignedFilterKey, StringComparison.Ordinal)))
                {
                    _groupFilter = UnassignedFilterKey;
                    ApplyFilter();
                }
                ImGui.EndCombo();
            }

            ImGui.SameLine();
            if (MsrNav.FilterChip("Overall##hm_c0", _colorMode == MsrHeatmapColorMode.OverallHealth))
                _colorMode = MsrHeatmapColorMode.OverallHealth;
            ImGui.SameLine(0f, 4f);
            if (MsrNav.FilterChip("Delay ms##hm_c1", _colorMode == MsrHeatmapColorMode.DelayMs))
                _colorMode = MsrHeatmapColorMode.DelayMs;
            ImGui.SameLine(0f, 4f);
            if (MsrNav.FilterChip("Load %##hm_c2", _colorMode == MsrHeatmapColorMode.ComputeLoad))
                _colorMode = MsrHeatmapColorMode.ComputeLoad;
            ImGui.SameLine(0f, 4f);
            if (MsrNav.FilterChip("Temp °C##hm_c3", _colorMode == MsrHeatmapColorMode.RackTemp))
                _colorMode = MsrHeatmapColorMode.RackTemp;

            float sp = ImGui.GetStyle().ItemSpacing.x;
            const string issLbl = "Issues Only##hm_iss";
            const string sanLbl = "Include SAN##hm_san";
            float rightW = MsrNav.MeasureFilterChip(issLbl) + MsrNav.MeasureFilterChip(sanLbl) + sp;
            ImGui.SameLine();
            MsrImGuiWidgets.AlignRight(rightW, minGap: 8f);
            if (MsrNav.FilterChip(issLbl, _issuesOnly))
            {
                _issuesOnly = !_issuesOnly;
                ApplyFilter();
            }
            ImGui.SameLine();
            if (MsrNav.FilterChip(sanLbl, _includeStorage))
            {
                _includeStorage = !_includeStorage;
                _dirty = true;
            }
        }

        private bool DrawTile(MsrConsoleContext ctx, in MsrHostHeatmapTile tile, int tileIdx)
        {
            float w = Mathf.Max(80f, ImGui.GetContentRegionAvail().x);
            Vector2 pos = ImGui.GetCursorScreenPos();
            Vector2 max = pos + new Vector2(w, TileH);

            ImGui.PushID(tileIdx);
            bool clicked = ImGui.InvisibleButton("##hmTile", new Vector2(w, TileH));
            bool hovered = ImGui.IsItemHovered();
            bool rightClicked = hovered && ImGui.IsMouseClicked(ImGuiMouseButton.Right);
            ImGui.PopID();

            Vector4 heatCol = EvaluateTileHeatColor(tile);
            bool locating = MsrLocateBeacon.IsTargetUnit(tile.UnitRefId);
            // Tint scales with severity so healthy hosts stay neutral and faults still pop in a 50-rack grid
            float fillAlpha = (tile.OverallSeverity >= 3 ? 0.13f : tile.OverallSeverity >= 2 ? 0.08f : 0.03f) + (hovered ? 0.10f : 0f);
            Vector4 fillCol = new Vector4(
                Mathf.Lerp(MsrImGuiStyle.CardBg.x, heatCol.x, fillAlpha),
                Mathf.Lerp(MsrImGuiStyle.CardBg.y, heatCol.y, fillAlpha),
                Mathf.Lerp(MsrImGuiStyle.CardBg.z, heatCol.z, fillAlpha),
                1.0f);
            Vector4 borderCol = locating
                ? (MsrLocateBeacon.IsBlinkPhaseOn ? MsrImGuiStyle.AccentCyan : MsrImGuiStyle.AccentOrange)
                : (hovered ? heatCol : MsrImGuiStyle.Border);

            ImDrawListPtr dl = ImGui.GetWindowDrawList();
            dl.AddRectFilled(pos, max, MsrImGuiStyle.ToU32(fillCol), 5f);
            dl.AddRect(pos, max, MsrImGuiStyle.ToU32(borderCol), 5f, locating ? 2f : 1f);
            dl.AddRectFilled(pos + new Vector2(1f, 5f), pos + new Vector2(4.5f, TileH - 5f), MsrImGuiStyle.ToU32(heatCol), 2f);

            float lineH = MsrImGuiWidgets.LineHeight;
            float pillW = !string.IsNullOrEmpty(tile.MiniPill) ? (ImGui.CalcTextSize(tile.MiniPill).x + 8f) : 0f;
            float titleBudget = Mathf.Max(30f, w - pillW - 18f);

            dl.AddText(
                pos + new Vector2(10f, 5f),
                MsrImGuiStyle.ToU32(tile.IsRackFaultedOrOffline ? MsrImGuiStyle.TextSecondary : MsrImGuiStyle.TextPrimary),
                MsrImGuiWidgets.TruncateToWidth(tile.ShortTitle, titleBudget));

            if (pillW > 0f)
            {
                dl.AddText(
                    new Vector2(max.x - pillW + 2f, pos.y + 5f),
                    MsrImGuiStyle.ToU32(heatCol),
                    tile.MiniPill);
            }

            dl.AddText(
                pos + new Vector2(10f, 6f + lineH + 1f),
                MsrImGuiStyle.ToU32(MsrImGuiStyle.TextMuted),
                MsrImGuiWidgets.TruncateToWidth(tile.RackSlotTag, w - 16f));

            dl.AddText(
                pos + new Vector2(10f, 8f + lineH * 2f + 1f),
                MsrImGuiStyle.ToU32(tile.OverallSeverity >= 3 ? heatCol : MsrImGuiStyle.TextSecondary),
                MsrImGuiWidgets.TruncateToWidth(tile.MetricsLine, w - 16f));

            if (clicked)
            {
                if (ImGui.GetIO().KeyShift)
                {
                    if (locating) MsrLocateBeacon.Stop();
                    else MsrLocateBeacon.StartLocateUnit(tile.RackRefId, tile.UnitRefId, tile.LocateLabel);
                }
                else
                {
                    ctx.InspectRack(tile.RackRefId, tile.UnitRefId);
                }
            }

            if (rightClicked)
            {
                _contextMenuUnitRefId = tile.UnitRefId;
                ImGui.OpenPopup("##HeatmapTileMenu");
            }

            return hovered && MsrUiRuntime.CursorVisible;
        }

        private void DrawFixedInspectorStrip(int hoveredTileIdx, float stripH)
        {
            float w = Mathf.Max(220f, ImGui.GetContentRegionAvail().x);
            Vector2 pos = ImGui.GetCursorScreenPos();
            Vector2 max = pos + new Vector2(w, stripH);
            ImDrawListPtr dl = ImGui.GetWindowDrawList();
            float lineH = MsrImGuiWidgets.LineHeight;

            if (hoveredTileIdx < 0 || hoveredTileIdx >= _allTiles.Count)
            {
                dl.AddRectFilled(pos, max, MsrImGuiStyle.ToU32(MsrImGuiStyle.ChildBg), 5f);
                dl.AddRect(pos, max, MsrImGuiStyle.ToU32(MsrImGuiStyle.BorderSubtle), 5f, 1f);
                dl.AddRectFilled(pos + new Vector2(1f, 5f), pos + new Vector2(4f, stripH - 5f), MsrImGuiStyle.ToU32(MsrImGuiStyle.Border), 2f);
                dl.AddText(pos + new Vector2(12f, 7f), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextSecondary),
                    MsrImGuiWidgets.TruncateToWidth("HOST INSPECTOR  —  Hover any host tile above to inspect silicon, delay, temperature & running VMs", w - 24f));
                dl.AddText(pos + new Vector2(12f, 10f + lineH), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextMuted),
                    MsrImGuiWidgets.TruncateToWidth("Left-click: Open in Hardware  ·  Shift+Click: 3D Locate Beacon  ·  Right-click: Triage & Maintenance Menu", w - 24f));
                ImGui.Dummy(new Vector2(w, stripH));
                return;
            }

            MsrHostHeatmapTile tile = _allTiles[hoveredTileIdx];
            MsrUnitSnapshot u = tile.Unit;
            MsrRackSnapshot rk = tile.Rack;
            if (u == null || rk == null)
            {
                ImGui.Dummy(new Vector2(w, stripH));
                return;
            }

            Vector4 heatCol = EvaluateTileHeatColor(tile);
            dl.AddRectFilled(pos, max, MsrImGuiStyle.ToU32(MsrImGuiStyle.CardBg), 5f);
            dl.AddRect(pos, max, MsrImGuiStyle.ToU32(MsrImGuiStyle.Border), 5f, 1f);
            dl.AddRectFilled(pos + new Vector2(1f, 5f), pos + new Vector2(4.5f, stripH - 5f), MsrImGuiStyle.ToU32(heatCol), 2f);

            string sitePrefix = !string.IsNullOrEmpty(tile.SiteNetworkId) ? $"{tile.SiteNetworkId} · " : string.Empty;
            string grpName = string.IsNullOrEmpty(u.GroupName) ? "Unassigned" : u.GroupName;
            string maintTxt = u.IsDraining
                ? $"  ·  DRAINING {u.MaintenanceDrainProgress01 * 100f:F0}%"
                : (u.IsInMaintenance ? "  ·  MAINTENANCE" : string.Empty);

            string line1 = $"{u.DisplayName} ({MsrConsoleFormatters.FormatUnitURange(u)} · {sitePrefix}{rk.DisplayName})   ·   Cluster: {grpName}   ·   {tile.RackTempC:F1}°C · Scale {rk.PerformanceScale * 100f:F0}%{maintTxt}";

            string line2;
            if (u.IsCompute)
            {
                string gpuPart = u.Specs.GpuCores > 0
                    ? $" · {u.Specs.GpuCores} pGPU {u.Specs.AvgGpuClockGhz:F2}GHz ({u.Specs.GpuVramGb}G)"
                    : string.Empty;
                string queuePart = $"Delay CPU {u.HostCpuDelayMs:F0}ms / GPU {u.HostGpuDelayMs:F0}ms · Pin {tile.PinnedVmCount} · Cap {tile.ClockCappedVmCount}";
                MsrHostVmStats hs = MsrConsoleFormatters.GetHostVmStats(u.ReferenceId);
                string vmList = "0 VMs (Idle)";
                if (hs.HostedVms != null && hs.HostedVms.Count > 0)
                {
                    int showN = Math.Min(3, hs.HostedVms.Count);
                    var names = new string[showN];
                    for (int i = 0; i < showN; i++)
                        names[i] = $"{hs.HostedVms[i].Name} ({hs.HostedVms[i].EffectiveDelayMs:F0}ms)";
                    string more = hs.HostedVms.Count > showN ? $" +{hs.HostedVms.Count - showN}" : string.Empty;
                    vmList = $"{hs.HostedVms.Count} VMs: {string.Join(", ", names)}{more}";
                }
                line2 = $"{u.Specs.CpuCores} pCPU {u.Specs.AvgCpuClockGhz:F2}GHz · {MsrHardwareSpecs.FormatCapacityGb(u.Specs.RamGb)}{gpuPart}   |   {queuePart}   |   {vmList}";
            }
            else
            {
                line2 = $"SAN Storage: {MsrHardwareSpecs.FormatStorageTb(u.Specs.StorageTb)} · {u.Specs.StorageThroughputGbps:F1} GB/s ({MsrConsoleFormatters.FormatStorageSsdStatus(u)})";
            }

            dl.AddText(pos + new Vector2(12f, 7f), MsrImGuiStyle.ToU32(heatCol), MsrImGuiWidgets.TruncateToWidth(line1, w - 24f));
            dl.AddText(pos + new Vector2(12f, 10f + lineH), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextPrimary), MsrImGuiWidgets.TruncateToWidth(line2, w - 24f));
            ImGui.Dummy(new Vector2(w, stripH));
        }

        private void DrawContextPopup(MsrConsoleContext ctx)
        {
            if (!ImGui.BeginPopup("##HeatmapTileMenu")) return;

            int foundIdx = -1;
            for (int i = 0; i < _allTiles.Count; i++)
            {
                if (_allTiles[i].UnitRefId == _contextMenuUnitRefId)
                {
                    foundIdx = i;
                    break;
                }
            }

            if (foundIdx < 0)
            {
                ImGui.CloseCurrentPopup();
                ImGui.EndPopup();
                return;
            }

            MsrHostHeatmapTile tile = _allTiles[foundIdx];
            bool locating = MsrLocateBeacon.IsTargetUnit(tile.UnitRefId);

            MsrImGuiWidgets.TextColored(MsrImGuiStyle.AccentCyan, tile.ShortTitle);
            ImGui.Separator();

            if (ImGui.Selectable(locating ? "Stop Locating in 3D##hm_m_loc" : "Locate in 3D (UID Beacon)##hm_m_loc"))
            {
                if (locating) MsrLocateBeacon.Stop();
                else MsrLocateBeacon.StartLocateUnit(tile.RackRefId, tile.UnitRefId, tile.LocateLabel);
            }

            if (tile.Unit != null && tile.Unit.IsCompute &&
                ImGui.Selectable($"Filter Hosted VMs in All VMs ({tile.VmCount})##hm_m_vms"))
            {
                ctx.OpenMonitoringForHost(tile.UnitRefId, tile.Unit.GroupName);
            }

            if (ImGui.Selectable("Inspect Hardware & Bays##hm_m_insp"))
                ctx.InspectRack(tile.RackRefId, tile.UnitRefId);

            if (tile.Unit != null && !string.IsNullOrEmpty(tile.Unit.GroupName) &&
                ImGui.Selectable($"Open Cluster '{tile.Unit.GroupName}'##hm_m_grp"))
            {
                ctx.OpenCluster(tile.Unit.GroupName, MsrVeNodeKind.ClusterRoot, tile.SiteScopeId);
            }

            if (tile.Unit != null && tile.Unit.IsCompute && !ctx.ViewOnly)
            {
                MsrNetworkSnapshot tileSnap = ctx.GetSiteSnapshot(tile.SiteScopeId, allowPaused: false) ?? ctx.Snapshot;
                MsrRack12U anchorRack = tile.Rack?.RackRef ?? ctx.GetAnchorRackForSnapshot(tileSnap);
                int custVms = Math.Max(tile.Unit.HostedLiveCustVms, MsrHypervisorEngine.GetHostedLiveCustVms(tile.UnitRefId));

                ImGui.Separator();
                if (!tile.Unit.IsDraining && !tile.Unit.IsInMaintenance && custVms > 0 &&
                    ImGui.Selectable($"Migrate VMs Off Host ({custVms})...##hm_m_mig"))
                {
                    ctx.HostMigratePopup.Open(tileSnap, tile.Rack, tile.Unit);
                }

                if (tile.PinnedVmCount > 0 &&
                    ImGui.Selectable($"Unpin All VMs on Host ({tile.PinnedVmCount})##hm_m_unpin"))
                {
                    if (!ctx.GuardPreviewMutation($"Unpin all on {tile.ShortTitle}"))
                    {
                        ctx.Motherboard.SendUnpinHostVms(anchorRack, tile.UnitRefId);
                        ctx.RequestRefresh();
                    }
                }

                if (tile.Unit.IsDraining || tile.Unit.IsInMaintenance)
                {
                    string mLbl = tile.Unit.IsDraining ? "Cancel Maintenance Drain##hm_m_maint" : "Exit Maintenance Mode##hm_m_maint";
                    if (ImGui.Selectable(mLbl) && !ctx.GuardPreviewMutation(mLbl))
                    {
                        ctx.Motherboard.SendSetHostMaintenance(anchorRack, tile.UnitRefId, enter: false);
                        ctx.RequestRefresh();
                    }
                }
                else
                {
                    if (ImGui.Selectable("Enter Maintenance Mode (Drain)##hm_m_maint") && !ctx.GuardPreviewMutation("Enter Maintenance"))
                    {
                        ctx.Motherboard.SendSetHostMaintenance(anchorRack, tile.UnitRefId, enter: true);
                        ctx.RequestRefresh();
                    }
                }
            }

            ImGui.EndPopup();
        }

        private Vector4 EvaluateTileHeatColor(in MsrHostHeatmapTile tile)
        {
            if (tile.IsRackFaultedOrOffline) return MsrImGuiStyle.StatusErr;

            switch (_colorMode)
            {
                case MsrHeatmapColorMode.DelayMs:
                    return tile.MaxDelayMs > 30f ? MsrImGuiStyle.StatusErr
                         : tile.MaxDelayMs > 15f ? MsrImGuiStyle.StatusWarn
                         : tile.MaxDelayMs > 5f ? MsrImGuiStyle.AccentCyan
                         : MsrImGuiStyle.StatusOk;

                case MsrHeatmapColorMode.ComputeLoad:
                    float maxLoad = Math.Max(tile.CpuLoadPct, tile.GpuLoadPct);
                    return maxLoad > 95f ? MsrImGuiStyle.StatusErr
                         : maxLoad >= 85f ? MsrImGuiStyle.StatusWarn
                         : maxLoad >= 50f ? MsrImGuiStyle.AccentCyan
                         : MsrImGuiStyle.StatusOk;

                case MsrHeatmapColorMode.RackTemp:
                    return tile.RackTempC >= MsrRackThermalState.ThrottleTempC ? MsrImGuiStyle.StatusErr
                         : tile.RackTempC >= 53f ? MsrImGuiStyle.AccentOrange
                         : tile.RackTempC >= 42f ? MsrImGuiStyle.StatusWarn
                         : MsrImGuiStyle.StatusOk;

                default:
                    if (tile.OverallSeverity >= 4) return MsrImGuiStyle.StatusErr;
                    if (tile.MaintenanceState == MsrHostMaintenanceState.InMaintenance) return MsrImGuiStyle.StatusWarn;
                    if (tile.MaintenanceState == MsrHostMaintenanceState.Draining) return MsrImGuiStyle.AccentCyan;
                    if (tile.OverallSeverity == 3) return MsrImGuiStyle.StatusWarn;
                    if (tile.OverallSeverity == 2) return MsrImGuiStyle.AccentOrange;
                    return tile.OverallSeverity == 1 ? MsrImGuiStyle.AccentCyan : MsrImGuiStyle.StatusOk;
            }
        }

        private void RebuildTiles(IReadOnlyList<MsrNetworkSnapshot> snaps)
        {
            _dirty = false;
            _allTiles.Clear();
            _vmToContract.Clear();
            _uniqueGroups.Clear();

            bool multiSite = snaps.Count > 1;
            for (int si = 0; si < snaps.Count; si++)
            {
                MsrNetworkSnapshot snap = snaps[si];
                if (snap == null) continue;

                for (int gi = 0; gi < snap.Groups.Count; gi++)
                {
                    string gn = snap.Groups[gi].GroupName;
                    if (string.IsNullOrEmpty(gn)) continue;
                    bool dup = false;
                    for (int k = 0; k < _uniqueGroups.Count; k++)
                    {
                        if (string.Equals(_uniqueGroups[k], gn, StringComparison.OrdinalIgnoreCase)) { dup = true; break; }
                    }
                    if (!dup) _uniqueGroups.Add(gn);
                }

                List<MsrActiveContract> contracts = MsrHypervisorEngine.GetContractsForSnapshot(snap);
                for (int ci = 0; ci < contracts.Count; ci++)
                {
                    MsrActiveContract con = contracts[ci];
                    for (int vi = 0; vi < con.Vms.Count; vi++)
                        _vmToContract[con.Vms[vi].VmId] = con;
                }

                string siteId = snap.NetworkName ?? string.Empty;
                for (int ri = 0; ri < snap.Racks.Count; ri++)
                {
                    MsrRackSnapshot rack = snap.Racks[ri];
                    for (int ui = 0; ui < rack.Units.Count; ui++)
                    {
                        MsrUnitSnapshot u = rack.Units[ui];
                        if (u.Kind == MsrUnitKind.BladeChassis4U && u.Blades != null)
                        {
                            for (int bi = 0; bi < u.Blades.Length; bi++)
                            {
                                if (u.Blades[bi] != null && u.Blades[bi].IsCompute)
                                    _allTiles.Add(BuildTile(snap, rack, u.Blades[bi], siteId, multiSite));
                            }
                        }
                        else if (u.IsCompute || (_includeStorage && u.Kind == MsrUnitKind.Storage2U))
                        {
                            _allTiles.Add(BuildTile(snap, rack, u, siteId, multiSite));
                        }
                    }
                }
            }

            ApplyFilter();
        }

        private MsrHostHeatmapTile BuildTile(MsrNetworkSnapshot snap, MsrRackSnapshot rack, MsrUnitSnapshot unit, string siteId, bool multiSite)
        {
            long scopeId = snap != null ? snap.ScopeId : 0L;
            bool offlineOrFault = !rack.IsOnline || rack.IsHalted;
            string posStr = MsrConsoleFormatters.FormatUnitURange(unit, "-");
            string grpShort = string.IsNullOrEmpty(unit.GroupName) ? "Unassigned" : unit.GroupName;
            string shortTitle = unit.Kind == MsrUnitKind.BladeCompute && unit.BladeBayIndex >= 0
                ? $"B{unit.BladeBayIndex + 1} · {unit.DisplayName}"
                : unit.DisplayName;
            string rackSlotTag = multiSite && !string.IsNullOrEmpty(siteId)
                ? $"{siteId} · {rack.DisplayName} · {posStr} · {grpShort}"
                : $"{rack.DisplayName} · {posStr} · {grpShort}";
            string locateLabel = $"{unit.DisplayName} ({MsrConsoleFormatters.FormatUnitURange(unit)} on {rack.DisplayName})";

            if (!unit.IsCompute)
            {
                byte sanSev = offlineOrFault ? (byte)4
                            : unit.FailedDriveCount > 0 ? (byte)4
                            : unit.WarnDriveCount > 0 ? (byte)3
                            : (rack.ChassisTempC >= 60f ? (byte)3 : (rack.ChassisTempC >= 53f ? (byte)2 : (byte)1));
                string sanPill = offlineOrFault ? "OFF"
                               : unit.FailedDriveCount > 0 ? "SSD FAIL"
                               : unit.WarnDriveCount > 0 ? "SSD WARN"
                               : unit.IsInMaintenance ? "MAINT"
                               : unit.IsDraining ? "DRAIN"
                               : $"{MsrHardwareSpecs.FormatStorageTb(unit.Specs.StorageTb)}";
                string sanStatus = MsrConsoleFormatters.FormatStorageSsdStatus(unit);
                return new MsrHostHeatmapTile
                {
                    Rack = rack,
                    Unit = unit,
                    RackRefId = rack.ReferenceId,
                    UnitRefId = unit.ReferenceId,
                    SiteScopeId = scopeId,
                    SiteNetworkId = siteId,
                    ShortTitle = shortTitle,
                    RackSlotTag = rackSlotTag,
                    MetricsLine = offlineOrFault
                        ? "OFFLINE"
                        : unit.IsInMaintenance
                            ? $"MAINTENANCE · {sanStatus}"
                            : $"{rack.ChassisTempC:F0}°C · {sanStatus} · {unit.Specs.StorageThroughputGbps:F1}G/s",
                    MiniPill = sanPill,
                    LocateLabel = locateLabel,
                    RackTempC = rack.ChassisTempC,
                    MaintenanceState = unit.MaintenanceState,
                    DrainProgress01 = unit.MaintenanceDrainProgress01,
                    IsRackFaultedOrOffline = offlineOrFault,
                    OverallSeverity = sanSev
                };
            }

            MsrHostVmStats hs = MsrConsoleFormatters.GetHostVmStats(unit.ReferenceId);
            float cpuLoad = unit.Specs.CpuMhz > 1f ? Mathf.Clamp01(hs.LiveCpuMhz / unit.Specs.CpuMhz) * 100f : 0f;
            float gpuLoad = unit.Specs.GpuMhz > 1f ? Mathf.Clamp01(hs.LiveGpuMhz / unit.Specs.GpuMhz) * 100f : 0f;
            float maxDelay = Math.Max(hs.HostCpuDelayMs, hs.HostGpuDelayMs);

            int pinned = 0;
            int capped = 0;
            bool hasBatch = hs.UnitLoad >= 0.85f;
            bool hasNoisy = false;
            bool critVictim = false;
            if (hs.HostedVms != null)
            {
                for (int vi = 0; vi < hs.HostedVms.Count; vi++)
                {
                    MsrVmInstance vm = hs.HostedVms[vi];
                    if (vm.IsHostPinned) pinned++;
                    if (vm.IsCpuClockCapped || vm.IsGpuClockCapped) capped++;
                    if (vm.VmId > 0 && _vmToContract.TryGetValue(vm.VmId, out MsrActiveContract hc))
                    {
                        if (hc.Archetype == MsrWorkloadArchetype.ThroughputBatch) hasBatch = true;
                        if (MsrBottleneckCollector.IsVmDelayBreaching(hc.Archetype, vm.EffectiveDelayMs))
                            critVictim = true;
                    }
                }
                hasNoisy = hasBatch && critVictim;
            }

            byte sev;
            if (offlineOrFault || hs.AnyDegradedVm || maxDelay > 30f || (hasNoisy && maxDelay > 15f))
                sev = 4;
            else if (rack.ThermalStatus == MsrThermalStatus.Throttling || maxDelay >= 15f || capped > 0 || critVictim)
                sev = 3;
            else if (rack.ChassisTempC >= 53f || Math.Max(cpuLoad, gpuLoad) >= 85f)
                sev = 2;
            else if (hs.VmCount > 0)
                sev = 1;
            else
                sev = 0;

            if (!offlineOrFault && (unit.IsDraining || unit.IsInMaintenance) && sev < 2)
                sev = 2;

            string miniPill = offlineOrFault ? "OFF"
                            : unit.IsDraining ? $"DRAIN {unit.MaintenanceDrainProgress01 * 100f:F0}%"
                            : unit.IsInMaintenance ? "MAINT"
                            : rack.ThermalStatus == MsrThermalStatus.Throttling ? "THR"
                            : capped > 0 ? "CAP"
                            : pinned > 0 ? $"PIN·{hs.VmCount}"
                            : $"{hs.VmCount} VM";

            float dispLoad = Math.Max(cpuLoad, gpuLoad);
            string metrics = offlineOrFault
                ? $"OFFLINE · {rack.ChassisTempC:F0}°C"
                : unit.IsInMaintenance
                    ? $"MAINTENANCE · {rack.ChassisTempC:F0}°C"
                    : $"{rack.ChassisTempC:F0}°C · {dispLoad:F0}% · {maxDelay:F0}ms";

            return new MsrHostHeatmapTile
            {
                Rack = rack,
                Unit = unit,
                RackRefId = rack.ReferenceId,
                UnitRefId = unit.ReferenceId,
                SiteScopeId = scopeId,
                SiteNetworkId = siteId,
                ShortTitle = shortTitle,
                RackSlotTag = rackSlotTag,
                MetricsLine = metrics,
                MiniPill = miniPill,
                LocateLabel = locateLabel,
                CpuLoadPct = cpuLoad,
                GpuLoadPct = gpuLoad,
                MaxDelayMs = maxDelay,
                RackTempC = rack.ChassisTempC,
                VmCount = hs.VmCount,
                PinnedVmCount = pinned,
                ClockCappedVmCount = capped,
                MaintenanceState = unit.MaintenanceState,
                DrainProgress01 = unit.MaintenanceDrainProgress01,
                HasNoisyNeighbor = hasNoisy,
                HasDegradedVm = hs.AnyDegradedVm,
                IsRackFaultedOrOffline = offlineOrFault,
                OverallSeverity = sev
            };
        }

        private void ApplyFilter()
        {
            _filteredIndices.Clear();
            bool filterUnassigned = string.Equals(_groupFilter, UnassignedFilterKey, StringComparison.Ordinal);
            bool hasGrp = !string.IsNullOrEmpty(_groupFilter);

            for (int i = 0; i < _allTiles.Count; i++)
            {
                MsrHostHeatmapTile t = _allTiles[i];
                if (_issuesOnly && t.OverallSeverity < 2 && !t.IsRackFaultedOrOffline)
                    continue;

                if (hasGrp)
                {
                    if (filterUnassigned)
                    {
                        if (!string.IsNullOrEmpty(t.Unit?.GroupName)) continue;
                    }
                    else if (!string.Equals(t.Unit?.GroupName, _groupFilter, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                }

                _filteredIndices.Add(i);
            }
        }
    }
}
