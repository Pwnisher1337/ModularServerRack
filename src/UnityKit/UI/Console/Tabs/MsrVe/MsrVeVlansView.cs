using System;
using System.Collections.Generic;
using ImGuiNET;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Cluster -> VLANs &amp; SDN inspector inside Tab 3 (MSR-VE): displays VLAN 1 - Default and custom
    /// VLANs with Routing Policy, Tenancy Mode, WAN QoS Cap slider &amp; presets, and live WAN usage.
    /// </summary>
    internal sealed class MsrVeVlansView
    {
        private int _selectedVlanId = 1;
        private string _editName = "Default";
        private MsrVlanRoutingMode _editRouting = MsrVlanRoutingMode.PublicWan;
        private MsrVlanTenancyMode _editTenancy = MsrVlanTenancyMode.SharedMultiTenant;
        private int _editQosPct = 100;
        private string _loadedClusterKey = string.Empty;
        private int _loadedVlanId;

        private bool _addingNew;
        private int _newVlanId = 10;
        private string _newVlanName = "Workload-VLAN";
        private MsrVlanRoutingMode _newRouting = MsrVlanRoutingMode.FirewallPin;
        private MsrVlanTenancyMode _newTenancy = MsrVlanTenancyMode.SharedMultiTenant;
        private int _newQosPct = 60;

        public void Reset()
        {
            _selectedVlanId = 1;
            _loadedClusterKey = string.Empty;
            _loadedVlanId = 0;
            _addingNew = false;
        }

        public void ResetEditState()
        {
            _addingNew = false;
        }

        public void Draw(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot snap,
            MsrRack12U anchorRack,
            MsrGroupSnapshot grp,
            ref MsrTimedBanner feedback)
        {
            if (snap == null || grp == null) return;

            MsrVeClusterConfig cfg = MsrHypervisorEngine.FindClusterConfig(snap.ScopeId, grp.GroupName);
            List<MsrVlanConfig> vlans = cfg != null ? cfg.Vlans : null;
            int vlanCount = vlans != null ? vlans.Count : 1;

            MsrImGuiWidgets.BadgedSectionHeader(
                $"CLUSTER VLANs & SDN ({vlanCount} / {MsrVeClusterConfig.MaxVlansPerCluster})",
                "Virtual network isolation, Black-Box enclave routing, and per-VLAN WAN QoS caps",
                cfg != null && vlanCount > 1 ? "SEGMENTED" : "DEFAULT VLAN 1",
                MsrImGuiStyle.AccentCyan,
                null,
                MsrImGuiStyle.AccentCyan);
            ImGui.Spacing();

            List<MsrActiveContract> siteContracts = MsrHypervisorEngine.GetContractsForSnapshot(snap);
            if (!ctx.ViewOnly && vlanCount < MsrVeClusterConfig.MaxVlansPerCluster)
            {
                if (MsrImGuiWidgets.Button(_addingNew ? "Cancel New VLAN##VlNewCanc" : "+ Add Custom VLAN##VlAddNew",
                        _addingNew ? MsrImGuiStyle.ToneDark : MsrImGuiStyle.ToneOk))
                {
                    _addingNew = !_addingNew;
                    if (_addingNew)
                    {
                        _newVlanId = cfg != null ? cfg.SuggestNextVlanId() : 10;
                        _newVlanName = $"vlan-{_newVlanId}";
                        _newRouting = MsrVlanRoutingMode.PublicWan;
                        _newTenancy = MsrVlanTenancyMode.SharedMultiTenant;
                        _newQosPct = 60;
                    }
                }
                ImGui.Spacing();
            }

            if (_addingNew && !ctx.ViewOnly)
            {
                DrawNewVlanCard(ctx, anchorRack, grp, ref feedback);
                ImGui.Spacing();
            }

            DrawVlansTable(ctx, snap, anchorRack, grp, vlans, siteContracts, ref feedback);
            ImGui.Spacing();

            MsrVlanConfig selectedVlan = cfg != null ? cfg.FindVlan(_selectedVlanId) : null;
            if (selectedVlan == null && vlans != null && vlans.Count > 0)
            {
                selectedVlan = vlans[0];
                _selectedVlanId = selectedVlan.VlanId;
            }
            if (selectedVlan == null)
                selectedVlan = MsrVlanConfig.CreateDefault();

            SyncEditBuffer(snap.ScopeId, grp.GroupName, selectedVlan);
            DrawSelectedVlanEditor(ctx, anchorRack, grp, selectedVlan, siteContracts, snap, ref feedback);
        }

        private void DrawNewVlanCard(
            MsrConsoleContext ctx,
            MsrRack12U anchorRack,
            MsrGroupSnapshot grp,
            ref MsrTimedBanner feedback)
        {
            MsrTimedBanner localFeedback = feedback;
            MsrImGuiWidgets.FramedCard(
                "AddCustomVlanCard",
                MsrImGuiStyle.CardBg,
                MsrImGuiStyle.StatusOk,
                MsrImGuiStyle.StatusOk,
                4f,
                padR =>
                {
                    MsrImGuiWidgets.Badge("NEW CUSTOM VLAN", MsrImGuiStyle.StatusOk);
                    ImGui.SameLine();
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, $"Range 2..4094 on '{grp.GroupName}'");
                    ImGui.Spacing();

                    ImGui.SetNextItemWidth(110f);
                    if (ImGui.InputInt("VLAN ID##NewVlId", ref _newVlanId, 10, 50))
                        _newVlanId = Math.Max(2, Math.Min(4094, _newVlanId));
                    ImGui.SameLine();
                    ImGui.SetNextItemWidth(190f);
                    ImGui.InputText("Name##NewVlName", ref _newVlanName, 24);

                    ImGui.Spacing();
                    DrawRoutingCombo("##NewVlRoute", ref _newRouting);
                    ImGui.SameLine();
                    DrawTenancyCombo("##NewVlTenancy", ref _newTenancy);

                    ImGui.Spacing();
                    ImGui.SetNextItemWidth(240f);
                    ImGui.SliderInt("WAN QoS Cap %##NewVlQos", ref _newQosPct, 10, 100);
                    _newQosPct = MsrVlanConfig.ClampWanQosPct(_newQosPct);

                    ImGui.Spacing();
                    if (ctx.ControlButton("Create VLAN##NewVlSave", MsrImGuiStyle.ToneOk))
                    {
                        int vid = Math.Max(2, Math.Min(4094, _newVlanId));
                        ctx.Motherboard.SendUpsertClusterVlan(anchorRack, grp.GroupName, vid, _newVlanName, _newRouting, _newTenancy, _newQosPct);
                        _selectedVlanId = vid;
                        _addingNew = false;
                        _loadedVlanId = 0;
                        localFeedback.Show($"Saved VLAN {vid} on '{grp.GroupName}'.", 4.0f, MsrImGuiStyle.StatusOk);
                        ctx.RequestRefresh();
                    }
                });
            feedback = localFeedback;
        }

        private void DrawVlansTable(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot snap,
            MsrRack12U anchorRack,
            MsrGroupSnapshot grp,
            List<MsrVlanConfig> vlans,
            List<MsrActiveContract> siteContracts,
            ref MsrTimedBanner feedback)
        {
            ImGuiStylePtr st = ImGui.GetStyle();
            float idW = Mathf.Max(84f, MsrImGuiWidgets.MeasureBadgeWidth("VLAN 4094") + st.CellPadding.x * 2f);
            float qosW = Mathf.Max(78f, ImGui.CalcTextSize("100% WAN").x + st.CellPadding.x * 2f + 8f);
            float actW = MsrImGuiWidgets.MeasureButtonWidth("Edit") + MsrImGuiWidgets.MeasureButtonWidth("Delete") + st.ItemSpacing.x + st.CellPadding.x * 2f + 12f;

            ImGuiTableFlags flags = ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg |
                                    ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.PadOuterX;
            if (ImGui.BeginTable($"##MsrVeVlansTbl_{grp.GroupName}", 6, flags))
            {
                ImGui.TableSetupColumn("VLAN", ImGuiTableColumnFlags.WidthFixed, idW);
                ImGui.TableSetupColumn("Name", ImGuiTableColumnFlags.WidthStretch, 0.9f);
                ImGui.TableSetupColumn("Routing & Security", ImGuiTableColumnFlags.WidthStretch, 1.05f);
                ImGui.TableSetupColumn("Tenancy", ImGuiTableColumnFlags.WidthStretch, 0.95f);
                ImGui.TableSetupColumn("WAN QoS", ImGuiTableColumnFlags.WidthFixed, qosW);
                ImGui.TableSetupColumn("Contracts / Actions", ImGuiTableColumnFlags.WidthFixed, actW + 70f);
                ImGui.TableHeadersRow();

                int count = vlans != null ? vlans.Count : 1;
                float rowH = Mathf.Ceil(MsrImGuiWidgets.FrameHeight + 10f);

                for (int i = 0; i < count; i++)
                {
                    MsrVlanConfig v = vlans != null ? vlans[i] : MsrVlanConfig.CreateDefault();
                    int conCount = CountContractsOnVlan(siteContracts, grp.GroupName, v.VlanId, out float liveWanGbps);

                    ImGui.PushID(v.VlanId);
                    ImGui.TableNextRow(ImGuiTableRowFlags.None, rowH);

                    ImGui.TableSetColumnIndex(0);
                    MsrImGuiWidgets.Badge($"VLAN {v.VlanId}", _selectedVlanId == v.VlanId ? MsrImGuiStyle.AccentOrange : MsrImGuiStyle.AccentCyan);

                    ImGui.TableSetColumnIndex(1);
                    MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextPrimary, v.Name);

                    ImGui.TableSetColumnIndex(2);
                    MsrImGuiWidgets.TextEllipsis(GetRoutingColor(v.RoutingMode), FormatRoutingShort(v.RoutingMode));

                    ImGui.TableSetColumnIndex(3);
                    MsrImGuiWidgets.TextEllipsis(
                        v.TenancyMode == MsrVlanTenancyMode.SingleClientIsolated ? MsrImGuiStyle.GetTierVec(4) : MsrImGuiStyle.TextSecondary,
                        v.TenancyMode == MsrVlanTenancyMode.SingleClientIsolated ? "Isolated (1 Client)" : "Shared Multi-Tenant");

                    ImGui.TableSetColumnIndex(4);
                    MsrImGuiWidgets.TextColored(v.WanQosCapPct < 100 ? MsrImGuiStyle.AccentOrange : MsrImGuiStyle.TextSecondary,
                        v.RoutingMode == MsrVlanRoutingMode.InternalSanOnly ? "0% (LAN)" : $"{v.WanQosCapPct}% WAN");

                    ImGui.TableSetColumnIndex(5);
                    MsrImGuiWidgets.TextColored(conCount > 0 ? MsrImGuiStyle.TextPrimary : MsrImGuiStyle.TextMuted,
                        conCount > 0 ? $"{conCount} ({liveWanGbps:F1}G)" : "0 Con");
                    ImGui.SameLine();
                    if (MsrImGuiWidgets.Button($"Edit##vlEd_{v.VlanId}", _selectedVlanId == v.VlanId ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.TonePrimary))
                    {
                        _selectedVlanId = v.VlanId;
                        _loadedVlanId = 0;
                    }
                    if (v.VlanId > 1 && conCount == 0 && !ctx.ViewOnly)
                    {
                        ImGui.SameLine();
                        if (ctx.ControlButton($"Del##vlDel_{v.VlanId}", MsrImGuiStyle.ToneDanger))
                        {
                            ctx.Motherboard.SendDeleteClusterVlan(anchorRack, grp.GroupName, v.VlanId);
                            if (_selectedVlanId == v.VlanId) _selectedVlanId = 1;
                            _loadedVlanId = 0;
                            feedback.Show($"Deleted VLAN {v.VlanId}.", 3.5f);
                            ctx.RequestRefresh();
                        }
                    }

                    ImGui.PopID();
                }

                ImGui.EndTable();
            }
        }

        private void DrawSelectedVlanEditor(
            MsrConsoleContext ctx,
            MsrRack12U anchorRack,
            MsrGroupSnapshot grp,
            MsrVlanConfig vlan,
            List<MsrActiveContract> siteContracts,
            MsrNetworkSnapshot snap,
            ref MsrTimedBanner feedback)
        {
            int activeContractsOnVlan = CountContractsOnVlan(siteContracts, grp.GroupName, vlan.VlanId, out float liveWanGbps);
            bool dirty = !string.Equals(_editName ?? "", vlan.Name ?? "", StringComparison.Ordinal) ||
                         _editRouting != vlan.RoutingMode ||
                         _editTenancy != vlan.TenancyMode ||
                         _editQosPct != vlan.WanQosCapPct;
            MsrTimedBanner localFeedback = feedback;

            MsrImGuiWidgets.FramedCard(
                $"VlanEditorCard_{vlan.VlanId}",
                MsrImGuiStyle.CardBg,
                dirty ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.Border,
                MsrImGuiStyle.AccentCyan,
                4f,
                padR =>
                {
                    MsrImGuiWidgets.Badge($"EDITING VLAN {vlan.VlanId}", MsrImGuiStyle.AccentCyan);
                    ImGui.SameLine();
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary,
                        vlan.IsDefault ? "Default untagged VLAN (cannot be deleted)" : "Custom 802.1Q VLAN segment");

                    ImGui.Spacing();
                    if (!vlan.IsDefault)
                    {
                        ImGui.SetNextItemWidth(240f);
                        ImGui.InputText("VLAN Name##EdVlName", ref _editName, 24);
                    }
                    else
                    {
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "Name: Default");
                    }

                    ImGui.Spacing();
                    DrawRoutingCombo("##EdVlRoute", ref _editRouting);
                    ImGui.SameLine();
                    DrawTenancyCombo("##EdVlTenancy", ref _editTenancy);

                    if (_editTenancy == MsrVlanTenancyMode.SingleClientIsolated && activeContractsOnVlan > 1)
                    {
                        ImGui.Spacing();
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.StatusErr,
                            $"Cannot switch to Isolated: {activeContractsOnVlan} active contracts currently share this VLAN.");
                    }

                    ImGui.Spacing();
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, "WAN QoS Bandwidth Cap (10% - 100% of site WAN Uplinks):");
                    int[] presets = { 25, 40, 60, 80, 100 };
                    for (int p = 0; p < presets.Length; p++)
                    {
                        if (p > 0) ImGui.SameLine();
                        if (MsrImGuiWidgets.Button($"{presets[p]}%##vlQosP_{presets[p]}", _editQosPct == presets[p] ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.ToneDark))
                            _editQosPct = presets[p];
                    }
                    ImGui.SameLine();
                    ImGui.SetNextItemWidth(160f);
                    if (ImGui.SliderInt("##EdVlQosSlider", ref _editQosPct, 10, 100))
                        _editQosPct = MsrVlanConfig.ClampWanQosPct(_editQosPct);

                    float siteWan = snap.TotalWanBandwidthGbps;
                    float capGbps = siteWan * (_editQosPct / 100f);
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted,
                        $"Live VLAN WAN usage: {liveWanGbps:F1} Gbps  ·  QoS ceiling: {MsrHardwareSpecs.FormatBandwidthGbps(capGbps)} of {MsrHardwareSpecs.FormatBandwidthGbps(siteWan)}");

                    ImGui.Spacing();
                    bool invalidIso = _editTenancy == MsrVlanTenancyMode.SingleClientIsolated && activeContractsOnVlan > 1;
                    if (MsrImGuiWidgets.ControlButton(dirty ? "Save VLAN Policy##EdVlSave" : "Apply VLAN Policy##EdVlSave",
                            dirty ? MsrImGuiStyle.ToneOk : MsrImGuiStyle.TonePrimary,
                            disabled: ctx.ViewOnly || invalidIso))
                    {
                        ctx.Motherboard.SendUpsertClusterVlan(
                            anchorRack, grp.GroupName, vlan.VlanId, _editName, _editRouting, _editTenancy, _editQosPct);
                        localFeedback.Show($"Saved VLAN {vlan.VlanId} policy on '{grp.GroupName}'.", 4.0f, MsrImGuiStyle.StatusOk);
                        ctx.RequestRefresh();
                    }
                    if (dirty)
                    {
                        ImGui.SameLine();
                        if (MsrImGuiWidgets.Button("Revert##EdVlRev", MsrImGuiStyle.ToneDark))
                            _loadedVlanId = 0;
                    }
                });
            feedback = localFeedback;
        }

        private void SyncEditBuffer(long scopeId, string clusterName, MsrVlanConfig vlan)
        {
            string key = $"{scopeId}:{clusterName}";
            if (string.Equals(_loadedClusterKey, key, StringComparison.OrdinalIgnoreCase) && _loadedVlanId == vlan.VlanId)
                return;

            _loadedClusterKey = key;
            _loadedVlanId = vlan.VlanId;
            _editName = vlan.Name ?? (vlan.IsDefault ? "Default" : $"vlan-{vlan.VlanId}");
            _editRouting = vlan.RoutingMode;
            _editTenancy = vlan.TenancyMode;
            _editQosPct = vlan.WanQosCapPct;
        }

        private static int CountContractsOnVlan(
            List<MsrActiveContract> siteContracts, string clusterName, int vlanId, out float liveWanGbps)
        {
            int count = 0;
            liveWanGbps = 0f;
            int cleanId = vlanId <= 1 ? 1 : vlanId;
            if (siteContracts == null) return 0;

            for (int i = 0; i < siteContracts.Count; i++)
            {
                MsrActiveContract c = siteContracts[i];
                if (!string.Equals(c.GroupName, clusterName, StringComparison.OrdinalIgnoreCase)) continue;
                int cVlan = c.VlanId <= 1 ? 1 : c.VlanId;
                if (cVlan == cleanId)
                {
                    count++;
                    liveWanGbps += c.TotalLiveWanGbps;
                }
            }
            return count;
        }

        private static void DrawRoutingCombo(string id, ref MsrVlanRoutingMode mode)
        {
            if (MsrImGuiWidgets.BeginAutoCombo(id, $"Routing: {FormatRoutingShort(mode)}", minWidth: 215f))
            {
                MsrVlanRoutingMode[] modes =
                {
                    MsrVlanRoutingMode.PublicWan,
                    MsrVlanRoutingMode.FirewallPin,
                    MsrVlanRoutingMode.AirGapEnclave,
                    MsrVlanRoutingMode.InternalSanOnly
                };
                for (int i = 0; i < modes.Length; i++)
                {
                    if (ImGui.Selectable($"{FormatRoutingShort(modes[i])}##rt_{i}", mode == modes[i]))
                        mode = modes[i];
                }
                ImGui.EndCombo();
            }
        }

        private static void DrawTenancyCombo(string id, ref MsrVlanTenancyMode tenancy)
        {
            string prev = tenancy == MsrVlanTenancyMode.SingleClientIsolated
                ? "Tenancy: Single-Client Isolated"
                : "Tenancy: Shared Multi-Tenant";
            if (MsrImGuiWidgets.BeginAutoCombo(id, prev, minWidth: 215f))
            {
                if (ImGui.Selectable("Shared Multi-Tenant (multiple contracts)##tn_0", tenancy == MsrVlanTenancyMode.SharedMultiTenant))
                    tenancy = MsrVlanTenancyMode.SharedMultiTenant;
                if (ImGui.Selectable("Single-Client Isolated (Dedicated / Black-Box)##tn_1", tenancy == MsrVlanTenancyMode.SingleClientIsolated))
                    tenancy = MsrVlanTenancyMode.SingleClientIsolated;
                ImGui.EndCombo();
            }
        }

        public static string FormatRoutingShort(MsrVlanRoutingMode mode)
        {
            switch (mode)
            {
                case MsrVlanRoutingMode.FirewallPin:     return "Firewall PIN Gated";
                case MsrVlanRoutingMode.AirGapEnclave:   return "Air-Gap Enclave (L2)";
                case MsrVlanRoutingMode.InternalSanOnly: return "Internal SAN Only (No WAN)";
                default:                                 return "Public WAN";
            }
        }

        private static Vector4 GetRoutingColor(MsrVlanRoutingMode mode)
        {
            switch (mode)
            {
                case MsrVlanRoutingMode.AirGapEnclave:   return MsrImGuiStyle.StatusOk;
                case MsrVlanRoutingMode.FirewallPin:     return MsrImGuiStyle.AccentCyan;
                case MsrVlanRoutingMode.InternalSanOnly: return MsrImGuiStyle.StatusWarn;
                default:                                 return MsrImGuiStyle.TextPrimary;
            }
        }
    }
}
