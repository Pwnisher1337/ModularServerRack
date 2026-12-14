using System;
using System.Collections.Generic;
using ImGuiNET;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Tab 2: Responsive 3-pane Racks &amp; Servers view (Rack List + 12U Elevation + Hardware/VM Inspector).
    /// </summary>
    internal sealed class MsrRacksTab : IMsrConsoleTab
    {
        private bool _racksListGrouped = true;
        private string _rackSearch = string.Empty;
        private bool _faultsOnly;
        private readonly HashSet<string> _collapsedRackGroups = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly MsrInlineRenameState _renameState = new MsrInlineRenameState();
        private readonly MsrRackElevationView _elevationView = new MsrRackElevationView();
        private readonly MsrUnitInspectorView _inspectorView = new MsrUnitInspectorView();

        public MsrConsoleTabId Id => MsrConsoleTabId.RacksAndServers;

        public string GetTabLabel(MsrConsoleContext ctx) => "Racks & Servers";

        public void OnComputerChanged(MsrConsoleContext ctx)
        {
            _rackSearch = string.Empty;
            _faultsOnly = false;
            _renameState.Cancel();
            _inspectorView.Reset();
        }

        public void OnSnapshotRefreshed(MsrConsoleContext ctx) { }

        public void OnViewOnlyEnforced(MsrConsoleContext ctx)
        {
            _renameState.Cancel();
            _inspectorView.ClearConfirmations();
        }

        public bool TryHandleEscape(MsrConsoleContext ctx)
        {
            if (_renameState.IsActive)
            {
                _renameState.Cancel();
                return true;
            }
            return _inspectorView.TryHandleEscape();
        }

        public void OnClose(MsrConsoleContext ctx)
        {
            _renameState.Cancel();
            _inspectorView.ClearConfirmations();
        }

        public void Draw(MsrConsoleContext ctx)
        {
            MsrNetworkSnapshot snap = ctx.Snapshot;
            if (snap == null) return;

            if (snap.Racks.Count == 0)
            {
                ctx.DrawNoRacksNotice();
                return;
            }

            MsrRackSnapshot selRack = ctx.FindRack(ctx.SelectedRackId) ?? snap.Racks[0];
            MsrUnitSnapshot selUnit = MsrConsoleContext.FindUnit(selRack, ctx.SelectedUnitId);

            float totalAvailW = ImGui.GetContentRegionAvail().x;
            float minRackW = Mathf.Ceil(ImGui.CalcTextSize("CUST-Storage-01  -34°C").x + 68f);
            float minElevW = Mathf.Ceil(ImGui.CalcTextSize("U12  2U Compute Server  14/14").x + 92f);
            float maxCombinedLeft = Mathf.Max(460f, Mathf.Floor(totalAvailW * 0.54f));

            float rackListW  = Mathf.Clamp(Mathf.Floor(totalAvailW * 0.20f), minRackW, Mathf.Max(minRackW + 80f, Mathf.Floor(totalAvailW * 0.24f)));
            float elevationW = Mathf.Clamp(Mathf.Floor(totalAvailW * 0.25f), minElevW, Mathf.Max(minElevW + 100f, Mathf.Floor(totalAvailW * 0.30f)));
            if (rackListW + elevationW > maxCombinedLeft)
            {
                float scale = maxCombinedLeft / (rackListW + elevationW);
                rackListW = Mathf.Floor(rackListW * scale);
                elevationW = Mathf.Floor(elevationW * scale);
            }

            // --- PANE 1: Rack Selector List (Grouped by default on Left, Flat on Right) ---
            if (ImGui.BeginChild("##RackListPane", new Vector2(rackListW, 0f), true))
            {
                int faultRacks = 0;
                for (int i = 0; i < snap.Racks.Count; i++)
                    if (MsrConsoleFormatters.IsRackFaulted(snap.Racks[i])) faultRacks++;
                if (faultRacks == 0) _faultsOnly = false;

                string hdrHint = faultRacks > 0
                    ? $"{faultRacks} Fault{(faultRacks == 1 ? "" : "s")}"
                    : (_racksListGrouped ? "By Group" : "All");
                MsrImGuiWidgets.SectionHeader($"RACKS ({snap.Racks.Count})", hdrHint,
                    faultRacks > 0 ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.TextSecondary);
                ImGui.Spacing();

                float sp = ImGui.GetStyle().ItemSpacing.x;
                float btnRowAvail = ImGui.GetContentRegionAvail().x;
                if (faultRacks > 0)
                {
                    float thirdW = Mathf.Max(52f, Mathf.Floor((btnRowAvail - sp * 2f) / 3f));
                    if (MsrImGuiWidgets.Button("Grouped##RackViewGrouped", _racksListGrouped && !_faultsOnly ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.ToneDark, minWidth: thirdW))
                    {
                        _racksListGrouped = true;
                        _faultsOnly = false;
                    }
                    ImGui.SameLine();
                    if (MsrImGuiWidgets.Button("Flat##RackViewFlat", !_racksListGrouped && !_faultsOnly ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.ToneDark, minWidth: thirdW))
                    {
                        _racksListGrouped = false;
                        _faultsOnly = false;
                    }
                    ImGui.SameLine();
                    if (MsrImGuiWidgets.Button($"Faults ({faultRacks})##RackViewFaults", _faultsOnly ? MsrImGuiStyle.ToneDanger : MsrImGuiStyle.ToneDark, minWidth: thirdW))
                        _faultsOnly = !_faultsOnly;
                }
                else
                {
                    float halfBtnW = Mathf.Max(60f, Mathf.Floor((btnRowAvail - sp) * 0.5f));
                    if (MsrImGuiWidgets.Button("Grouped##RackViewGrouped", _racksListGrouped ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.ToneDark, minWidth: halfBtnW))
                        _racksListGrouped = true;
                    ImGui.SameLine();
                    if (MsrImGuiWidgets.Button("Flat##RackViewFlat", !_racksListGrouped ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.ToneDark, minWidth: halfBtnW))
                        _racksListGrouped = false;
                }

                if (snap.Racks.Count >= 5)
                {
                    ImGui.Spacing();
                    MsrImGuiWidgets.SearchInput("RacksPaneSearch", ref _rackSearch, "Filter rack or group...", width: ImGui.GetContentRegionAvail().x);
                }

                ImGui.Spacing();

                if (!_racksListGrouped || _faultsOnly)
                {
                    int shown = 0;
                    for (int i = 0; i < snap.Racks.Count; i++)
                    {
                        MsrRackSnapshot r = snap.Racks[i];
                        if (_faultsOnly && !MsrConsoleFormatters.IsRackFaulted(r)) continue;
                        if (!MsrConsoleFormatters.RackMatchesFilter(r, _rackSearch)) continue;
                        shown++;
                        DrawRackListCard(ctx, r, ref selRack, ref selUnit, hideGroupInRow2: false);
                    }
                    if (shown == 0)
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "No racks match filter.");
                }
                else
                {
                    DrawGroupedRackList(ctx, ref selRack, ref selUnit);
                }
            }
            ImGui.EndChild();

            ImGui.SameLine();

            // --- PANE 2: Interactive Vector 12U Front Rack Elevation Diagram ---
            if (ImGui.BeginChild("##ElevationPane", new Vector2(elevationW, 0f), true))
            {
                _elevationView.Draw(ctx, selRack, ref selUnit);
            }
            ImGui.EndChild();

            ImGui.SameLine();

            // --- PANE 3: Live Rack Controls + Selected Server Hardware Inspector ---
            if (ImGui.BeginChild("##InspectorPane", Vector2.zero, true))
            {
                _inspectorView.Draw(ctx, selRack, selUnit, _renameState);
            }
            ImGui.EndChild();
        }

        private void DrawRackListCard(
            MsrConsoleContext ctx,
            MsrRackSnapshot r,
            ref MsrRackSnapshot selRack,
            ref MsrUnitSnapshot selUnit,
            bool hideGroupInRow2)
        {
            bool isSel = r.ReferenceId == selRack.ReferenceId;
            if (MsrRackSummaryCard.Draw(ctx.Snapshot, r, selected: isSel, hideGroupInRow2: hideGroupInRow2))
            {
                ctx.InspectRack(r.ReferenceId);
                _inspectorView.ClearConfirmations();
                selRack = ctx.FindRack(ctx.SelectedRackId) ?? r;
                selUnit = MsrConsoleContext.FindUnit(selRack, ctx.SelectedUnitId);
            }
        }

        private void DrawGroupedRackList(MsrConsoleContext ctx, ref MsrRackSnapshot selRack, ref MsrUnitSnapshot selUnit)
        {
            MsrNetworkSnapshot snap = ctx.Snapshot;
            var namedBuckets = new Dictionary<string, List<MsrRackSnapshot>>(StringComparer.OrdinalIgnoreCase);
            var mixedRacks = new List<MsrRackSnapshot>();
            var networkRacks = new List<MsrRackSnapshot>();
            var unassignedRacks = new List<MsrRackSnapshot>();

            for (int i = 0; i < snap.Racks.Count; i++)
            {
                MsrRackSnapshot r = snap.Racks[i];
                if (!MsrConsoleFormatters.RackMatchesFilter(r, _rackSearch)) continue;
                int groupable = MsrConsoleFormatters.CountGroupableServers(r);
                if (groupable == 0)
                {
                    if (r.Specs.NetworkChassisCount > 0) networkRacks.Add(r);
                    else unassignedRacks.Add(r);
                    continue;
                }

                string state = MsrConsoleFormatters.DescribeRackGroupState(r);
                if (state == "UNASSIGNED")
                    unassignedRacks.Add(r);
                else if (state == "MIXED GROUPS")
                    mixedRacks.Add(r);
                else
                {
                    if (!namedBuckets.TryGetValue(state, out List<MsrRackSnapshot> list))
                    {
                        list = new List<MsrRackSnapshot>();
                        namedBuckets[state] = list;
                    }
                    list.Add(r);
                }
            }

            var emitted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int g = 0; g < snap.Groups.Count; g++)
            {
                string gName = snap.Groups[g].GroupName;
                if (namedBuckets.TryGetValue(gName, out List<MsrRackSnapshot> list) && list.Count > 0)
                {
                    emitted.Add(gName);
                    bool isDed = MsrHypervisorEngine.FindDedicatedContractForGroup(snap, gName) != null;
                    string bTitle = isDed ? $"{gName} [DED]" : gName;
                    Vector4 bCol = isDed ? MsrImGuiStyle.GetTierVec(4) : MsrImGuiStyle.AccentOrange;
                    DrawRackGroupBucket(ctx, $"GRP:{gName}", bTitle, list, bCol, ref selRack, ref selUnit, hideGroupInRow2: true);
                }
            }
            foreach (KeyValuePair<string, List<MsrRackSnapshot>> kv in namedBuckets)
            {
                if (!emitted.Contains(kv.Key) && kv.Value.Count > 0)
                    DrawRackGroupBucket(ctx, $"GRP:{kv.Key}", kv.Key, kv.Value, MsrImGuiStyle.AccentOrange, ref selRack, ref selUnit, hideGroupInRow2: true);
            }

            if (mixedRacks.Count > 0)
                DrawRackGroupBucket(ctx, "__MIXED__", "Mixed Groups", mixedRacks, MsrImGuiStyle.StatusWarn, ref selRack, ref selUnit, hideGroupInRow2: true);

            if (networkRacks.Count > 0)
                DrawRackGroupBucket(ctx, "__NETWORK__", "Network / Shared", networkRacks, MsrImGuiStyle.UnitNetwork, ref selRack, ref selUnit, hideGroupInRow2: true);

            if (unassignedRacks.Count > 0)
                DrawRackGroupBucket(ctx, "__UNASSIGNED__", "Unassigned", unassignedRacks, MsrImGuiStyle.TextSecondary, ref selRack, ref selUnit, hideGroupInRow2: true);
        }

        private void DrawRackGroupBucket(
            MsrConsoleContext ctx,
            string bucketKey,
            string title,
            List<MsrRackSnapshot> racks,
            Vector4 accent,
            ref MsrRackSnapshot selRack,
            ref MsrUnitSnapshot selUnit,
            bool hideGroupInRow2)
        {
            float totalWatts = 0f;
            bool containsSel = false;
            for (int i = 0; i < racks.Count; i++)
            {
                totalWatts += racks[i].Watts;
                if (selRack != null && racks[i].ReferenceId == selRack.ReferenceId)
                    containsSel = true;
            }

            bool isCollapsed = _collapsedRackGroups.Contains(bucketKey);
            bool expanded = MsrImGuiWidgets.CollapsibleGroupHeader(
                $"rkbkt_{bucketKey}",
                title,
                $"{racks.Count} · {MsrHardwareSpecs.FormatPower(totalWatts)}",
                accent,
                ref isCollapsed,
                highlightWhenCollapsed: containsSel);

            if (isCollapsed) _collapsedRackGroups.Add(bucketKey);
            else _collapsedRackGroups.Remove(bucketKey);

            if (expanded)
            {
                for (int i = 0; i < racks.Count; i++)
                    DrawRackListCard(ctx, racks[i], ref selRack, ref selUnit, hideGroupInRow2);
                ImGui.Spacing();
            }
        }
    }
}
