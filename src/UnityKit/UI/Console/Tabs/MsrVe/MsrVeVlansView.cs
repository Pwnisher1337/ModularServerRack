using System;
using System.Collections.Generic;
using ImGuiNET;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Reusable inline Site VLAN creation card shared by <see cref="MsrVeVlansView"/> (Site Network &amp; SDN)
    /// and <see cref="MsrDeploymentMatrixView"/> (inline "+ New VLAN" inside the Contract Onboarding modal).
    /// </summary>
    internal sealed class MsrInlineVlanCreator
    {
        private int _vlanId = 10;
        private string _name = "vlan-10";
        private MsrVlanRoutingMode _routing = MsrVlanRoutingMode.PublicWan;
        private MsrVlanTenancyMode _tenancy = MsrVlanTenancyMode.SharedMultiTenant;
        private int _qosPct = 100;

        public void PrepareNew(
            MsrSiteNetworkConfig siteCfg,
            MsrVlanRoutingMode initialRouting = MsrVlanRoutingMode.PublicWan,
            MsrVlanTenancyMode initialTenancy = MsrVlanTenancyMode.SharedMultiTenant,
            int initialQosPct = 100,
            string suggestedPrefix = "vlan")
        {
            _vlanId = siteCfg != null ? siteCfg.SuggestNextVlanId() : 10;
            _name = $"{suggestedPrefix}-{_vlanId}";
            _routing = initialRouting;
            _tenancy = initialTenancy;
            _qosPct = MsrVlanConfig.ClampWanQosPct(initialQosPct);
        }

        public bool DrawCard(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot snap,
            MsrRack12U anchorRack,
            string idSuffix,
            ref MsrTimedBanner feedback,
            out int createdVlanId,
            out bool cancelled)
        {
            createdVlanId = 0;
            cancelled = false;
            if (snap == null) return false;

            MsrSiteNetworkConfig siteCfg = MsrHypervisorEngine.FindSiteNetworkConfig(snap.ScopeId);
            bool idExists = siteCfg != null && siteCfg.FindVlan(_vlanId) != null;
            MsrTimedBanner localFeedback = feedback;
            int outCreated = 0;
            bool outCancelled = false;

            MsrImGuiWidgets.FramedCard(
                $"InlineNewVlanCard_{idSuffix}",
                MsrImGuiStyle.CardBg,
                MsrImGuiStyle.StatusOk,
                MsrImGuiStyle.StatusOk,
                3.5f,
                padR =>
                {
                    float availW = Mathf.Max(200f, ImGui.GetContentRegionAvail().x - padR);
                    MsrImGuiWidgets.Badge("NEW SITE VLAN", MsrImGuiStyle.StatusOk);
                    ImGui.SameLine();
                    MsrImGuiWidgets.TextEllipsis(
                        MsrImGuiStyle.TextSecondary,
                        $"802.1Q segment on '{snap.NetworkName}' (shared across all clusters on this site)",
                        Mathf.Max(100f, availW - MsrImGuiWidgets.MeasureBadgeWidth("NEW SITE VLAN") - 10f));
                    ImGui.Spacing();

                    ImGui.SetNextItemWidth(105f);
                    if (ImGui.InputInt($"VLAN ID##NewVlId_{idSuffix}", ref _vlanId, 10, 50))
                        _vlanId = Math.Max(2, Math.Min(4094, _vlanId));
                    ImGui.SameLine();
                    ImGui.SetNextItemWidth(Mathf.Min(195f, Mathf.Max(110f, availW - 210f)));
                    ImGui.InputText($"Name##NewVlName_{idSuffix}", ref _name, 24);

                    ImGui.Spacing();
                    MsrVeVlansView.DrawRoutingCombo($"##NewVlRoute_{idSuffix}", ref _routing);
                    if (availW >= 470f)
                        ImGui.SameLine();
                    MsrVeVlansView.DrawTenancyCombo($"##NewVlTen_{idSuffix}", ref _tenancy);

                    ImGui.Spacing();
                    if (_routing == MsrVlanRoutingMode.InternalSanOnly)
                    {
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "WAN QoS Cap: 0% (Internal LAN / SAN only — no external WAN traffic)");
                    }
                    else
                    {
                        ImGui.SetNextItemWidth(Mathf.Min(210f, availW * 0.45f));
                        if (ImGui.SliderInt($"WAN QoS Cap %##NewVlQos_{idSuffix}", ref _qosPct, 10, 100))
                            _qosPct = MsrVlanConfig.ClampWanQosPct(_qosPct);
                        ImGui.SameLine();
                        float capGbps = snap.TotalWanBandwidthGbps * (_qosPct / 100f);
                        MsrImGuiWidgets.TextColored(
                            MsrImGuiStyle.TextSecondary,
                            snap.TotalWanBandwidthGbps > 0.01f
                                ? $"= {MsrHardwareSpecs.FormatBandwidthGbps(capGbps)} / {MsrHardwareSpecs.FormatBandwidthGbps(snap.TotalWanBandwidthGbps)}"
                                : "No WAN Uplinks online");
                    }

                    if (idExists)
                    {
                        ImGui.Spacing();
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.StatusWarn, $"VLAN {_vlanId} already exists on this site — pick another ID or update it below.");
                    }

                    ImGui.Spacing();
                    if (ctx.ControlButton(idExists ? $"Update VLAN {_vlanId}##NewVlSave_{idSuffix}" : $"Create VLAN {_vlanId}##NewVlSave_{idSuffix}", MsrImGuiStyle.ToneOk))
                    {
                        int vid = Math.Max(2, Math.Min(4094, _vlanId));
                        ctx.Motherboard.SendUpsertSiteVlan(anchorRack, vid, _name, _routing, _tenancy, _qosPct);
                        outCreated = vid;
                        localFeedback.Show($"Saved Site VLAN {vid} ('{_name}').", 4.0f, MsrImGuiStyle.StatusOk);
                        ctx.RequestRefresh();
                    }
                    ImGui.SameLine();
                    if (MsrImGuiWidgets.Button($"Cancel##NewVlCanc_{idSuffix}", MsrImGuiStyle.ToneDark))
                        outCancelled = true;
                });

            feedback = localFeedback;
            createdVlanId = outCreated;
            cancelled = outCancelled;
            return outCreated > 0;
        }
    }

    /// <summary>
    /// Site-wide VLANs &amp; Traffic Lanes inspector inside Tab 3 (MSR-VE -> Site Network &amp; SDN).
    /// Visualizes the full site packet path (LAN Switch Ports &amp; East-West Fabric -> Stacked WAN Pipe QoS Lanes
    /// -> Site-wide 802.1Q VLANs) and lets operators create, edit, and QoS-shape VLANs shared across all clusters on the site.
    /// </summary>
    internal sealed class MsrVeVlansView
    {
        private static readonly Vector4[] VlanPalette =
        {
            new Vector4(0.30f, 0.72f, 0.96f, 1.00f), // VLAN 1 / Default (Cool Cyan-Blue)
            new Vector4(0.95f, 0.56f, 0.20f, 1.00f), // Amber-Orange
            new Vector4(0.28f, 0.84f, 0.56f, 1.00f), // Emerald
            new Vector4(0.72f, 0.52f, 0.96f, 1.00f), // Violet
            new Vector4(0.96f, 0.76f, 0.24f, 1.00f), // Gold
            new Vector4(0.26f, 0.84f, 0.86f, 1.00f), // Teal
        };

        private int _selectedVlanId = 1;
        private string _editName = "Default";
        private MsrVlanRoutingMode _editRouting = MsrVlanRoutingMode.PublicWan;
        private MsrVlanTenancyMode _editTenancy = MsrVlanTenancyMode.SharedMultiTenant;
        private int _editQosPct = 100;
        private long _loadedScopeId;
        private int _loadedVlanId;

        private bool _addingNew;
        private readonly MsrInlineVlanCreator _creator = new MsrInlineVlanCreator();

        private struct VlanUsageSlice
        {
            public int VlanId;
            public string Name;
            public float LiveWanGbps;
            public int QosCapPct;
            public bool IsCapped;
            public Vector4 Color;
        }

        private readonly List<VlanUsageSlice> _wanSlices = new List<VlanUsageSlice>(16);
        private readonly MsrTableColumn[] _vlanCols = new MsrTableColumn[7];

        public void Reset()
        {
            _selectedVlanId = 1;
            _loadedScopeId = 0L;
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
            ref MsrTimedBanner feedback)
        {
            if (snap == null) return;

            MsrSiteNetworkConfig siteCfg = MsrHypervisorEngine.FindSiteNetworkConfig(snap.ScopeId);
            List<MsrVlanConfig> vlans = siteCfg != null ? siteCfg.Vlans : null;
            int vlanCount = vlans != null && vlans.Count > 0 ? vlans.Count : 1;
            List<MsrActiveContract> siteContracts = MsrHypervisorEngine.GetContractsForSnapshot(snap);

            // 1. Visual Packet-Path Fabric: LAN Switch Ports + East-West Fabric + Stacked WAN Pipe
            DrawSiteFabricAndWanCard(snap, vlans, siteContracts);
            ImGui.Spacing();

            // 2. Site VLANs Header + Create Button
            MsrSiteTunnelService.ComputeSiteFirewallLimits(snap, out int maxSiteVlans, out _);
            MsrImGuiWidgets.BadgedSectionHeader(
                $"SITE VLANs & WAN QOS LANES ({vlanCount} / {maxSiteVlans})",
                "Site-wide 802.1Q segments shared across all clusters — isolate tenants & cap bulk traffic to protect SLA pipes",
                vlanCount >= maxSiteVlans ? "AT FW LIMIT" : (vlanCount > 1 ? "SEGMENTED" : "DEFAULT VLAN 1"),
                vlanCount >= maxSiteVlans ? MsrImGuiStyle.StatusWarn : (vlanCount > 1 ? MsrImGuiStyle.AccentCyan : MsrImGuiStyle.TextSecondary),
                null,
                MsrImGuiStyle.AccentCyan,
                helpCtx: ctx,
                helpTopic: MsrGuideTopicId.NetVlansAndQos);
            ImGui.Spacing();

            if (!ctx.ViewOnly && vlanCount < maxSiteVlans)
            {
                if (MsrImGuiWidgets.Button(_addingNew ? "Cancel New VLAN##VlNewCanc" : "+ Add Site VLAN##VlAddNew",
                        _addingNew ? MsrImGuiStyle.ToneDark : MsrImGuiStyle.ToneOk))
                {
                    _addingNew = !_addingNew;
                    if (_addingNew)
                        _creator.PrepareNew(siteCfg, MsrVlanRoutingMode.PublicWan, MsrVlanTenancyMode.SharedMultiTenant, 60);
                }
                ImGui.Spacing();
            }

            if (_addingNew && !ctx.ViewOnly)
            {
                if (_creator.DrawCard(ctx, snap, anchorRack, "SiteSdn", ref feedback, out int createdId, out bool cancelled))
                {
                    _selectedVlanId = createdId;
                    _loadedVlanId = 0;
                    _addingNew = false;
                }
                else if (cancelled)
                {
                    _addingNew = false;
                }
                ImGui.Spacing();
            }

            // 3. Site VLANs Table
            DrawVlansTable(ctx, snap, anchorRack, vlans, siteContracts, ref feedback);
            ImGui.Spacing();

            // 4. Selected VLAN Policy Editor
            MsrVlanConfig selectedVlan = siteCfg != null ? siteCfg.FindVlan(_selectedVlanId) : null;
            if (selectedVlan == null && vlans != null && vlans.Count > 0)
            {
                selectedVlan = vlans[0];
                _selectedVlanId = selectedVlan.VlanId;
            }
            if (selectedVlan == null)
                selectedVlan = MsrVlanConfig.CreateDefault();

            SyncEditBuffer(snap.ScopeId, selectedVlan);
            DrawSelectedVlanEditor(ctx, anchorRack, selectedVlan, siteContracts, snap, ref feedback);
        }

        private void DrawSiteFabricAndWanCard(
            MsrNetworkSnapshot snap,
            List<MsrVlanConfig> vlans,
            List<MsrActiveContract> siteContracts)
        {
            _wanSlices.Clear();
            float totalLiveWan = 0f;
            float siteWanCap = snap.TotalWanBandwidthGbps;
            int count = vlans != null && vlans.Count > 0 ? vlans.Count : 1;

            for (int i = 0; i < count; i++)
            {
                MsrVlanConfig v = vlans != null && vlans.Count > 0 ? vlans[i] : MsrVlanConfig.CreateDefault();
                CountContractsOnSiteVlan(siteContracts, v.VlanId, out float liveWan, out _);
                totalLiveWan += liveWan;

                if (liveWan > 0.005f)
                {
                    float capGbps = v.RoutingMode == MsrVlanRoutingMode.InternalSanOnly
                        ? 0f
                        : siteWanCap * (v.WanQosCapPct / 100f);
                    bool isCapped = v.WanQosCapPct < 100 && siteWanCap > 0.01f && liveWan >= capGbps * 0.96f;
                    _wanSlices.Add(new VlanUsageSlice
                    {
                        VlanId = v.VlanId,
                        Name = v.Name ?? $"VLAN {v.VlanId}",
                        LiveWanGbps = liveWan,
                        QosCapPct = v.WanQosCapPct,
                        IsCapped = isCapped,
                        Color = GetVlanBarColor(v, i)
                    });
                }
            }

            bool lanFault = snap.TotalLanMaxServers == 0 || snap.LanCapacityShortfall;
            bool wanFault = siteWanCap < 0.01f || (siteWanCap > 0.01f && totalLiveWan >= siteWanCap * 0.98f);
            Vector4 stripeCol = (lanFault || wanFault) ? MsrImGuiStyle.StatusErr
                              : (siteWanCap > 0.01f && totalLiveWan >= siteWanCap * 0.80f) ? MsrImGuiStyle.StatusWarn
                              : MsrImGuiStyle.AccentCyan;

            MsrImGuiWidgets.FramedCard(
                $"SiteFabricWanCard_{snap.ScopeId}",
                MsrImGuiStyle.CardBg,
                MsrImGuiStyle.Border,
                stripeCol,
                4f,
                padR =>
                {
                    float availW = Mathf.Max(260f, ImGui.GetContentRegionAvail().x - padR);
                    // Row 1: LAN Switch Ports + East-West Fabric (2 equal columns)
                    float lanFrac = snap.TotalLanMaxServers > 0
                        ? Mathf.Clamp01(snap.ManagedLanPorts / (float)snap.TotalLanMaxServers)
                        : (snap.ManagedLanPorts > 0 ? 1f : 0f);
                    Vector4 lanCol = snap.TotalLanMaxServers == 0 ? MsrImGuiStyle.StatusErr
                                   : snap.LanCapacityShortfall ? MsrImGuiStyle.StatusErr
                                   : lanFrac >= 0.85f ? MsrImGuiStyle.StatusWarn
                                   : MsrImGuiStyle.AccentCyan;
                    string lanLabel = snap.TotalLanMaxServers == 0
                        ? $"NO LAN SWITCH ({snap.ManagedLanPorts} ports needed)"
                        : snap.LanCapacityShortfall
                            ? $"{snap.ManagedLanPorts} / {snap.TotalLanMaxServers} ports (SHORTFALL!)"
                            : $"{snap.ManagedLanPorts} / {snap.TotalLanMaxServers} ports ({snap.TotalLanModules} LAN mod{(snap.TotalLanModules == 1 ? "" : "s")})";

                    float ewFrac = snap.TotalLanFabricGbps > 0.01f ? Mathf.Clamp01(snap.TotalStorageThroughputGbps / Mathf.Max(1f, snap.TotalLanFabricGbps)) : 0f;
                    string ewLabel = snap.TotalLanFabricGbps > 0.01f
                        ? $"{MsrHardwareSpecs.FormatBandwidthGbps(snap.TotalLanFabricGbps)} backplane · SAN peak {MsrHardwareSpecs.FormatBandwidthGbps(snap.TotalStorageThroughputGbps)}"
                        : "0 Gbps (Install LAN Switch Module)";

                    if (ImGui.BeginTable("##SiteLanFabricBars", 2, ImGuiTableFlags.SizingStretchSame))
                    {
                        ImGui.TableNextRow();
                        ImGui.TableSetColumnIndex(0);
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, "LAN SWITCH PORTS (Server & Blade Access)");
                        MsrImGuiWidgets.UsageBar(lanFrac, lanLabel, lanCol);
                        if (ImGui.IsItemHovered())
                        {
                            MsrImGuiWidgets.SetHoverHint(
                                "Every Compute Server (1 port), Storage Server (1 port), and 4U Blade Enclosure (2 ports per 4 seated blades) needs a LAN Switch port in a 1U Network Chassis.",
                                MsrHintTone.Info,
                                "LAN");
                        }

                        ImGui.TableSetColumnIndex(1);
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, "EAST-WEST LAN FABRIC (SAN & vMotion)");
                        MsrImGuiWidgets.UsageBar(ewFrac, ewLabel, snap.TotalLanFabricGbps > 0.01f ? MsrImGuiStyle.UnitNetwork : MsrImGuiStyle.StatusErr);
                        if (ImGui.IsItemHovered())
                        {
                            MsrImGuiWidgets.SetHoverHint(
                                "East-West LAN fabric carries Storage SAN I/O and intra-site live migrations without touching external WAN Uplinks.",
                                MsrHintTone.Info,
                                "FABRIC");
                        }
                        ImGui.EndTable();
                    }

                    ImGui.Spacing();
                    ImGui.Separator();
                    ImGui.Spacing();

                    // Row 2: Stacked Site WAN Pipe Breakdown by VLAN
                    string wanRight = siteWanCap > 0.01f
                        ? $"{totalLiveWan:F1} / {MsrHardwareSpecs.FormatBandwidthGbps(siteWanCap)}  ·  {snap.TotalWanModules} WAN mod{(snap.TotalWanModules == 1 ? "" : "s")}  ·  {snap.BestWanLatencyMs} ms ping"
                        : "NO ONLINE WAN UPLINKS";
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextPrimary, "SITE WAN PIPE BY VLAN");
                    ImGui.SameLine();
                    float wrW = ImGui.CalcTextSize(wanRight).x;
                    MsrImGuiWidgets.AlignRight(wrW + padR, minGap: 8f);
                    MsrImGuiWidgets.TextColored(wanFault ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.AccentCyan, wanRight);

                    DrawStackedWanBar(availW, siteWanCap, totalLiveWan, _wanSlices);

                    // Compact per-VLAN legend beneath stacked bar
                    if (_wanSlices.Count == 0)
                    {
                        MsrImGuiWidgets.TextColored(
                            MsrImGuiStyle.TextMuted,
                            siteWanCap > 0.01f
                                ? $"Idle — full {MsrHardwareSpecs.FormatBandwidthGbps(siteWanCap)} available across all Site VLANs."
                                : "Install a WAN Uplink Module in a 1U Network Chassis to enable external client traffic & transfers.");
                    }
                    else
                    {
                        float cursorX = 0f;
                        for (int i = 0; i < _wanSlices.Count; i++)
                        {
                            VlanUsageSlice sl = _wanSlices[i];
                            string itemTxt = sl.IsCapped
                                ? $"VLAN {sl.VlanId} {sl.LiveWanGbps:F1}G [CAP {sl.QosCapPct}%]"
                                : $"VLAN {sl.VlanId} {sl.LiveWanGbps:F1}G ({sl.QosCapPct}%)";
                            float itemW = 14f + ImGui.CalcTextSize(itemTxt).x + 14f;
                            if (i > 0 && cursorX + itemW <= availW)
                            {
                                ImGui.SameLine(0f, 12f);
                                cursorX += itemW;
                            }
                            else
                            {
                                cursorX = itemW;
                            }
                            DrawLegendSwatch(sl.Color, itemTxt, sl.IsCapped ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.TextSecondary);
                        }

                        float freeWan = Mathf.Max(0f, siteWanCap - totalLiveWan);
                        string freeTxt = $"Free {freeWan:F1}G";
                        float freeW = 14f + ImGui.CalcTextSize(freeTxt).x + 10f;
                        if (cursorX + freeW <= availW)
                            ImGui.SameLine(0f, 12f);
                        DrawLegendSwatch(MsrImGuiStyle.TextMuted, freeTxt, MsrImGuiStyle.TextMuted);
                    }
                });
        }

        private static void DrawStackedWanBar(
            float width,
            float siteWanCap,
            float totalLiveWan,
            List<VlanUsageSlice> slices)
        {
            const float barH = 18f;
            Vector2 pMin = ImGui.GetCursorScreenPos();
            Vector2 pMax = new Vector2(pMin.x + width, pMin.y + barH);
            ImGui.InvisibleButton("##SiteWanStackedBar", new Vector2(width, barH));

            if (ImGui.IsItemHovered())
            {
                MsrImGuiWidgets.SetHoverHint(
                    "Site WAN Uplinks are shared by all VLANs. Lowering a bulk/batch VLAN's QoS Cap % prevents downloads or burst traffic from starving priority SLA VLANs.",
                    MsrHintTone.Info,
                    "WAN QOS");
            }

            ImDrawListPtr dl = ImGui.GetWindowDrawList();
            dl.AddRectFilled(pMin, pMax, MsrImGuiStyle.ToU32(MsrImGuiStyle.ChildBg), 4f);

            if (siteWanCap > 0.01f && slices.Count > 0)
            {
                float denom = Mathf.Max(siteWanCap, totalLiveWan);
                float x = pMin.x + 1f;
                float usableW = Mathf.Max(1f, width - 2f);

                for (int i = 0; i < slices.Count; i++)
                {
                    VlanUsageSlice sl = slices[i];
                    float frac = Mathf.Clamp01(sl.LiveWanGbps / denom);
                    float segW = Mathf.Max(4f, usableW * frac);
                    float segEnd = Mathf.Min(pMax.x - 1f, x + segW);
                    if (segEnd <= x) break;

                    dl.AddRectFilled(
                        new Vector2(x, pMin.y + 1f),
                        new Vector2(segEnd, pMax.y - 1f),
                        MsrImGuiStyle.WithAlpha(sl.Color, 0.82f),
                        i == 0 ? 3f : 0f);

                    if (segEnd - x >= 44f)
                    {
                        string segLbl = $"V{sl.VlanId} {sl.LiveWanGbps:F1}G";
                        Vector2 sz = ImGui.CalcTextSize(segLbl);
                        if (sz.x <= (segEnd - x - 6f))
                        {
                            dl.AddText(
                                new Vector2(x + (segEnd - x - sz.x) * 0.5f, pMin.y + (barH - sz.y) * 0.5f),
                                MsrImGuiStyle.ToU32(MsrImGuiStyle.ChildBg),
                                segLbl);
                        }
                    }

                    x = segEnd + 1f;
                }
            }

            Vector4 borderCol = siteWanCap < 0.01f ? MsrImGuiStyle.StatusErr
                              : totalLiveWan >= siteWanCap * 0.98f ? MsrImGuiStyle.StatusErr
                              : MsrImGuiStyle.Border;
            dl.AddRect(pMin, pMax, MsrImGuiStyle.ToU32(borderCol), 4f, ImDrawFlags.None, 1f);
        }

        private static void DrawLegendSwatch(Vector4 swatchCol, string label, Vector4 textCol)
        {
            float lh = MsrImGuiWidgets.LineHeight;
            Vector2 p = ImGui.GetCursorScreenPos();
            ImDrawListPtr dl = ImGui.GetWindowDrawList();
            dl.AddRectFilled(
                new Vector2(p.x, p.y + (lh - 8f) * 0.5f),
                new Vector2(p.x + 8f, p.y + (lh + 8f) * 0.5f),
                MsrImGuiStyle.ToU32(swatchCol),
                2f);
            float txtW = ImGui.CalcTextSize(label).x;
            dl.AddText(new Vector2(p.x + 12f, p.y), MsrImGuiStyle.ToU32(textCol), label);
            ImGui.Dummy(new Vector2(12f + txtW, lh));
        }

        private static readonly Dictionary<int, string> _vlanLabels = new Dictionary<int, string>(16);

        private static string VlanLabel(int vlanId)
        {
            if (!_vlanLabels.TryGetValue(vlanId, out string s))
            {
                s = "VLAN " + vlanId;
                _vlanLabels[vlanId] = s;
            }
            return s;
        }

        private void DrawVlansTable(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot snap,
            MsrRack12U anchorRack,
            List<MsrVlanConfig> vlans,
            List<MsrActiveContract> siteContracts,
            ref MsrTimedBanner feedback)
        {
            ImGuiStylePtr st = ImGui.GetStyle();
            float idW = Mathf.Max(70f, MsrKit.MeasureCellStatus("VLAN 4094") + st.CellPadding.x * 2f);
            float conW = ImGui.CalcTextSize("Contracts").x + st.CellPadding.x * 2f + 4f;
            float actW = MsrKit.MeasureRowActionsWidth("Edit", "Delete") + st.CellPadding.x * 2f + 6f;

            _vlanCols[0] = MsrTableColumn.Fixed("VLAN", idW);
            _vlanCols[1] = MsrTableColumn.Stretch("Name", 1.0f);
            _vlanCols[2] = MsrTableColumn.Stretch("Routing", 1.0f);
            _vlanCols[3] = MsrTableColumn.Stretch("Tenancy", 0.7f);
            _vlanCols[4] = MsrTableColumn.Stretch("Live WAN", 1.3f);
            _vlanCols[5] = MsrTableColumn.Fixed("Contracts", conW);
            _vlanCols[6] = MsrTableColumn.Actions(actW, "##actions");

            if (MsrKit.BeginDataTable($"##MsrSiteVlansTbl_{snap.ScopeId}", _vlanCols))
            {
                int count = vlans != null && vlans.Count > 0 ? vlans.Count : 1;
                int pendingDeleteVlanId = 0;

                for (int i = 0; i < count; i++)
                {
                    MsrVlanConfig v;
                    if (vlans != null && vlans.Count > 0)
                    {
                        if (i >= vlans.Count) break;
                        v = vlans[i];
                    }
                    else
                    {
                        v = MsrVlanConfig.CreateDefault();
                    }
                    int conCount = CountContractsOnSiteVlan(siteContracts, v.VlanId, out float liveWanGbps, out string clusterNote);
                    float capGbps = v.RoutingMode == MsrVlanRoutingMode.InternalSanOnly
                        ? 0f
                        : snap.TotalWanBandwidthGbps * (v.WanQosCapPct / 100f);

                    bool isSel = _selectedVlanId == v.VlanId;
                    MsrKit.DataRow(v.VlanId, selected: isSel);

                    // VLAN id with its traffic-bar colour as the dot, so rows match the bars above
                    ImGui.TableNextColumn();
                    Vector4 vlanCol = GetVlanBarColor(v, i);
                    ImGui.GetWindowDrawList().AddCircleFilled(
                        ImGui.GetCursorScreenPos() + new Vector2(4.5f, MsrImGuiWidgets.LineHeight * 0.5f), 3.5f, MsrImGuiStyle.ToU32(vlanCol), 10);
                    ImGui.SetCursorPosX(ImGui.GetCursorPosX() + 13f);
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextPrimary, VlanLabel(v.VlanId));

                    MsrKit.CellText(v.Name, MsrImGuiStyle.TextPrimary);
                    MsrKit.CellText(
                        FormatRoutingShort(v.RoutingMode),
                        v.RoutingMode == MsrVlanRoutingMode.InternalSanOnly ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.TextSecondary);
                    MsrKit.CellText(
                        v.TenancyMode == MsrVlanTenancyMode.SingleClientIsolated ? "Isolated · 1 client" : "Shared",
                        v.TenancyMode == MsrVlanTenancyMode.SingleClientIsolated ? MsrImGuiStyle.TextPrimary : MsrImGuiStyle.TextSecondary);

                    // Live WAN against this VLAN's QoS cap (the cap % itself is in the editor and the hint)
                    bool atCap = v.WanQosCapPct < 100 && capGbps > 0.01f && liveWanGbps >= capGbps * 0.96f;
                    if (v.RoutingMode == MsrVlanRoutingMode.InternalSanOnly)
                        MsrKit.CellMuted("LAN only");
                    else if (liveWanGbps > 0.005f && capGbps > 0.01f)
                        MsrKit.CellMeterCol(liveWanGbps / capGbps, $"{liveWanGbps:F1} / {capGbps:F1} Gbps", atCap ? MsrTone.Warn : MsrTone.Info,
                            atCap ? $"VLAN {v.VlanId} is at its WAN QoS cap ({v.WanQosCapPct}%): transfers on it are throttled."
                                  : $"VLAN {v.VlanId}: {liveWanGbps:F2} Gbps live of {capGbps:F1} Gbps ({v.WanQosCapPct}% WAN QoS cap).");
                    else
                        MsrKit.CellMuted("Idle", $"VLAN {v.VlanId}: idle · WAN QoS cap {v.WanQosCapPct}% ({capGbps:F1} Gbps).", "VLAN");

                    MsrKit.CellText(
                        conCount > 0 ? $"{conCount}" : "—",
                        conCount > 0 ? MsrImGuiStyle.TextPrimary : MsrImGuiStyle.TextMuted,
                        conCount > 0 && !string.IsNullOrEmpty(clusterNote) ? $"VLAN {v.VlanId} hosts {conCount} active contract(s) across {clusterNote}." : null,
                        "VLAN");

                    bool canDelete = v.VlanId > 1 && conCount == 0 && !ctx.ViewOnly;
                    int act = MsrKit.CellActions(
                        "##vlAct",
                        MsrAction.Ghost("##vlEd", "Edit", MsrTone.Brand, active: isSel),
                        MsrAction.Danger("##vlDel", "Delete",
                            hint: $"Delete Site VLAN {v.VlanId} (no contracts use it).",
                            hintTag: "VLAN",
                            hidden: !canDelete));
                    if (act == 0)
                    {
                        _selectedVlanId = v.VlanId;
                        _loadedVlanId = 0;
                    }
                    else if (act == 1 && !ctx.GuardPreviewMutation($"Delete VLAN {v.VlanId}"))
                    {
                        pendingDeleteVlanId = v.VlanId;
                    }

                    MsrKit.EndDataRow();
                }

                MsrKit.EndDataTable();

                // Defer deletion until after iterating the live siteCfg.Vlans list so singleplayer/host
                // synchronous removal never mutates the list mid-loop or shifts remaining row indices.
                if (pendingDeleteVlanId > 1)
                {
                    ctx.Motherboard.SendDeleteSiteVlan(anchorRack, pendingDeleteVlanId);
                    if (_selectedVlanId == pendingDeleteVlanId) _selectedVlanId = 1;
                    _loadedVlanId = 0;
                    feedback.Show($"Deleted Site VLAN {pendingDeleteVlanId}.", 3.5f);
                    ctx.RequestRefresh();
                }
            }
        }

        private void DrawSelectedVlanEditor(
            MsrConsoleContext ctx,
            MsrRack12U anchorRack,
            MsrVlanConfig vlan,
            List<MsrActiveContract> siteContracts,
            MsrNetworkSnapshot snap,
            ref MsrTimedBanner feedback)
        {
            int activeContractsOnVlan = CountContractsOnSiteVlan(siteContracts, vlan.VlanId, out float liveWanGbps, out _);
            bool dirty = !string.Equals(_editName ?? "", vlan.Name ?? "", StringComparison.Ordinal) ||
                         _editRouting != vlan.RoutingMode ||
                         _editTenancy != vlan.TenancyMode ||
                         _editQosPct != vlan.WanQosCapPct;
            MsrTimedBanner localFeedback = feedback;

            MsrImGuiWidgets.FramedCard(
                $"VlanEditorCard_{snap.ScopeId}_{vlan.VlanId}",
                MsrImGuiStyle.CardBg,
                dirty ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.Border,
                MsrImGuiStyle.AccentCyan,
                4f,
                padR =>
                {
                    MsrImGuiWidgets.Badge($"EDITING SITE VLAN {vlan.VlanId}", MsrImGuiStyle.AccentCyan);
                    ImGui.SameLine();
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary,
                        vlan.IsDefault ? "Default untagged Site VLAN (cannot be deleted)" : "Custom Site 802.1Q VLAN segment");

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
                            $"Cannot switch to Isolated: {activeContractsOnVlan} active contracts on this site currently share VLAN {vlan.VlanId}.");
                    }

                    ImGui.Spacing();
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, "WAN QoS Bandwidth Cap (10% - 100% of site WAN Uplinks):");
                    int[] presets = { 25, 40, 60, 80, 100 };
                    for (int p = 0; p < presets.Length; p++)
                    {
                        if (p > 0) ImGui.SameLine();
                        if (MsrNav.FilterChip($"{presets[p]}%##vlQosP_{presets[p]}", _editQosPct == presets[p]))
                            _editQosPct = presets[p];
                    }
                    ImGui.SameLine();
                    ImGui.SetNextItemWidth(160f);
                    if (ImGui.SliderInt("##EdVlQosSlider", ref _editQosPct, 10, 100))
                        _editQosPct = MsrVlanConfig.ClampWanQosPct(_editQosPct);

                    float siteWan = snap.TotalWanBandwidthGbps;
                    float capGbps = _editRouting == MsrVlanRoutingMode.InternalSanOnly ? 0f : siteWan * (_editQosPct / 100f);
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted,
                        $"Live VLAN WAN draw: {liveWanGbps:F1} Gbps  ·  QoS ceiling: {MsrHardwareSpecs.FormatBandwidthGbps(capGbps)} of {MsrHardwareSpecs.FormatBandwidthGbps(siteWan)}");

                    ImGui.Spacing();
                    bool invalidIso = _editTenancy == MsrVlanTenancyMode.SingleClientIsolated && activeContractsOnVlan > 1;
                    if (ctx.ControlButton(dirty ? "Save VLAN Policy##EdVlSave" : "Apply VLAN Policy##EdVlSave",
                            dirty ? MsrImGuiStyle.ToneOk : MsrImGuiStyle.TonePrimary,
                            disabled: invalidIso))
                    {
                        ctx.Motherboard.SendUpsertSiteVlan(
                            anchorRack, vlan.VlanId, _editName, _editRouting, _editTenancy, _editQosPct);
                        localFeedback.Show($"Saved Site VLAN {vlan.VlanId} policy.", 4.0f, MsrImGuiStyle.StatusOk);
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

        private void SyncEditBuffer(long scopeId, MsrVlanConfig vlan)
        {
            if (_loadedScopeId == scopeId && _loadedVlanId == vlan.VlanId)
                return;

            _loadedScopeId = scopeId;
            _loadedVlanId = vlan.VlanId;
            _editName = vlan.Name ?? (vlan.IsDefault ? "Default" : $"vlan-{vlan.VlanId}");
            _editRouting = vlan.RoutingMode;
            _editTenancy = vlan.TenancyMode;
            _editQosPct = vlan.WanQosCapPct;
        }

        public static int CountContractsOnSiteVlan(
            List<MsrActiveContract> siteContracts,
            int vlanId,
            out float liveWanGbps,
            out string clusterSummary)
        {
            int count = 0;
            liveWanGbps = 0f;
            clusterSummary = string.Empty;
            string firstCluster = null;
            bool multipleClusters = false;

            int cleanId = vlanId <= 1 ? 1 : vlanId;
            if (siteContracts == null) return 0;

            for (int i = 0; i < siteContracts.Count; i++)
            {
                MsrActiveContract c = siteContracts[i];
                int cVlan = c.VlanId <= 1 ? 1 : c.VlanId;
                if (cVlan != cleanId) continue;

                count++;
                liveWanGbps += c.TotalLiveWanGbps;
                if (c.Phase == MsrContractPhase.Downloading || c.Phase == MsrContractPhase.Uploading ||
                    (c.Phase == MsrContractPhase.Terminating && !c.IsInOffboardNotice))
                {
                    liveWanGbps += Math.Max(0f, c.LastTransferRateGBps) * 8f;
                }

                if (!string.IsNullOrEmpty(c.GroupName))
                {
                    if (firstCluster == null) firstCluster = c.GroupName;
                    else if (!string.Equals(firstCluster, c.GroupName, StringComparison.OrdinalIgnoreCase))
                        multipleClusters = true;
                }
            }

            if (firstCluster != null)
                clusterSummary = multipleClusters ? $"{firstCluster}+" : firstCluster;
            return count;
        }

        public static void DrawRoutingCombo(string id, ref MsrVlanRoutingMode mode)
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

        public static void DrawTenancyCombo(string id, ref MsrVlanTenancyMode tenancy)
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

        public static string FormatRoutingCompact(MsrVlanRoutingMode mode)
        {
            switch (mode)
            {
                case MsrVlanRoutingMode.FirewallPin:     return "PIN";
                case MsrVlanRoutingMode.AirGapEnclave:   return "Air-Gap L2";
                case MsrVlanRoutingMode.InternalSanOnly: return "LAN Only";
                default:                                 return "Public";
            }
        }

        public static Vector4 GetRoutingColor(MsrVlanRoutingMode mode)
        {
            switch (mode)
            {
                case MsrVlanRoutingMode.AirGapEnclave:   return MsrImGuiStyle.StatusOk;
                case MsrVlanRoutingMode.FirewallPin:     return MsrImGuiStyle.AccentCyan;
                case MsrVlanRoutingMode.InternalSanOnly: return MsrImGuiStyle.StatusWarn;
                default:                                 return MsrImGuiStyle.TextPrimary;
            }
        }

        private static Vector4 GetVlanBarColor(MsrVlanConfig v, int index)
        {
            if (v.VlanId <= 1) return VlanPalette[0];
            if (v.TenancyMode == MsrVlanTenancyMode.SingleClientIsolated) return MsrImGuiStyle.GetTierVec(4);
            if (v.RoutingMode == MsrVlanRoutingMode.AirGapEnclave) return MsrImGuiStyle.StatusOk;
            return VlanPalette[1 + (Math.Abs(index) % (VlanPalette.Length - 1))];
        }
    }
}
