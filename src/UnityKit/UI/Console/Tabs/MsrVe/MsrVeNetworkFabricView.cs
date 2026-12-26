using System;
using System.Collections.Generic;
using ImGuiNET;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Enterprise Switching &amp; WAN Edge sub-tab inside <see cref="MsrVeSiteSecurityView"/>:
    ///   - Layer 2: Per-Tier WAN Edge Router vs Satellite Dish cumulative waterfall &amp; 1U WAN Router inventory
    ///   - Layer 4: 2U Spine-Leaf Core Switch backbone (Bypass / Required / SPOF / Dual-Spine HA, backplane Gbps &amp; trunks)
    ///   - Layer 5: 1U Access Switches &amp; Managed Server Port Attachment Matrix (Same-Rack Priority, Pinning &amp; Dual-Homed HA)
    /// </summary>
    internal sealed class MsrVeNetworkFabricView
    {
        private readonly struct ApplianceRow
        {
            public readonly MsrRackSnapshot Rack;
            public readonly MsrUnitSnapshot Unit;
            public ApplianceRow(MsrRackSnapshot rack, MsrUnitSnapshot unit) { Rack = rack; Unit = unit; }
        }

        private readonly List<ApplianceRow> _wanRouters = new List<ApplianceRow>(8);
        private readonly List<ApplianceRow> _coreSwitches = new List<ApplianceRow>(8);
        private readonly List<ApplianceRow> _accessSwitches = new List<ApplianceRow>(16);
        private readonly List<ApplianceRow> _managedServers = new List<ApplianceRow>(64);
        private readonly Dictionary<long, string> _switchLabelByRefId = new Dictionary<long, string>(16);

        public void Draw(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot snap,
            MsrRack12U anchorRack,
            ref MsrTimedBanner feedback)
        {
            if (snap == null) return;

            CollectAppliancesAndServers(snap);
            MsrSiteEnterpriseFabric fab = snap.LiveEnterpriseFabric;
            MsrSiteNetworkConfig siteCfg = MsrHypervisorEngine.FindSiteNetworkConfig(snap.ScopeId);

            // =================================================================
            // 1. LAYER 2 — PER-TIER WAN EDGE ROUTERS & DISH WATERFALL
            // =================================================================
            DrawTieredWanSection(ctx, snap, fab);
            ImGui.Spacing();

            // =================================================================
            // 2. LAYER 4 — SPINE-LEAF CORE SWITCH BACKBONE (2U CORE SWITCHES)
            // =================================================================
            DrawCoreBackboneSection(ctx, snap, fab);
            ImGui.Spacing();

            // =================================================================
            // 3. LAYER 5 — ACCESS SWITCHES & SERVER PORT PINNING / DUAL-HOMED HA
            // =================================================================
            DrawAccessSwitchesSection(ctx, snap, fab);
            ImGui.Spacing();
            DrawServerAttachmentMatrix(ctx, snap, anchorRack, fab, siteCfg, ref feedback);
        }

        private void CollectAppliancesAndServers(MsrNetworkSnapshot snap)
        {
            _wanRouters.Clear();
            _coreSwitches.Clear();
            _accessSwitches.Clear();
            _managedServers.Clear();
            _switchLabelByRefId.Clear();

            for (int r = 0; r < snap.Racks.Count; r++)
            {
                MsrRackSnapshot rk = snap.Racks[r];
                for (int u = 0; u < rk.Units.Count; u++)
                {
                    MsrUnitSnapshot un = rk.Units[u];
                    switch (un.Kind)
                    {
                        case MsrUnitKind.WanRouter1U:
                            _wanRouters.Add(new ApplianceRow(rk, un));
                            break;
                        case MsrUnitKind.CoreSwitch2U:
                            _coreSwitches.Add(new ApplianceRow(rk, un));
                            break;
                        case MsrUnitKind.AccessSwitch1U:
                        case MsrUnitKind.Network1U:
                            if (un.Kind == MsrUnitKind.AccessSwitch1U || un.LanCount > 0)
                            {
                                _accessSwitches.Add(new ApplianceRow(rk, un));
                                _switchLabelByRefId[un.ReferenceId] = $"{un.DisplayName} ({rk.DisplayName})";
                            }
                            break;
                        case MsrUnitKind.Compute1U:
                        case MsrUnitKind.Compute2U:
                        case MsrUnitKind.Storage2U:
                            _managedServers.Add(new ApplianceRow(rk, un));
                            break;
                    }
                }
            }
        }

        private void DrawTieredWanSection(MsrConsoleContext ctx, MsrNetworkSnapshot snap, MsrSiteEnterpriseFabric fab)
        {
            MsrTieredWanResult tw = fab != null && fab.TieredWan.TotalCardGbps > 0.001f
                ? fab.TieredWan
                : snap.SatelliteSummary.TieredWan;

            bool enforced = MsrConfig.SatelliteDishMode == MsrSatelliteDishMode.Enforced && !snap.SatelliteSummary.IsLegacyNoDishGrace;
            string badgeTxt = tw.BestEffectiveTier > 0
                ? $"EFF T{tw.BestEffectiveTier} · {MsrHardwareSpecs.FormatBandwidthGbps(tw.TotalEffectiveGbps)}"
                : "NO WAN UPLINK";
            Vector4 badgeCol = tw.TotalEffectiveGbps > 0.01f ? MsrImGuiStyle.StatusOk : MsrImGuiStyle.StatusWarn;

            MsrImGuiWidgets.BadgedSectionHeader(
                "LAYER 2 — PER-TIER WAN EDGE ROUTERS & DISH WATERFALL",
                "Each WAN tier ceiling is capped by >= tier WAN cards matched against >= tier locked Satellite Dishes",
                badgeTxt,
                badgeCol,
                null,
                MsrImGuiStyle.UnitNetwork,
                helpCtx: ctx,
                helpTopic: MsrGuideTopicId.NetLanWanBridge);
            ImGui.Spacing();

            // 4-Tier Cumulative Ceiling Matrix (T4 -> T1)
            float tierColW = Mathf.Max(195f, MsrImGuiWidgets.MeasureBadgeWidth("T4") + ImGui.CalcTextSize("40 ms (Base)").x + 32f);
            ImGuiTableFlags tblFlags = ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.BordersOuter | ImGuiTableFlags.RowBg |
                                       ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.PadOuterX;
            if (ImGui.BeginTable("##VeTieredWanWaterfallTbl", 5, tblFlags))
            {
                ImGui.TableSetupColumn("Latency Class", ImGuiTableColumnFlags.WidthFixed, tierColW);
                ImGui.TableSetupColumn("Installed WAN Cards", ImGuiTableColumnFlags.WidthStretch, 0.9f);
                ImGui.TableSetupColumn("Locked Satellite Dishes", ImGuiTableColumnFlags.WidthStretch, 0.9f);
                ImGui.TableSetupColumn("Effective >= Tier Cap", ImGuiTableColumnFlags.WidthStretch, 1.0f);
                ImGui.TableSetupColumn("Bottleneck / Role", ImGuiTableColumnFlags.WidthStretch, 1.25f);
                MsrKit.TableHeaders();

                float rH = Mathf.Ceil(MsrImGuiWidgets.LineHeight + 9f);
                DrawWanTierRow(4, "T4 · 2 ms (LEO)", tw.CardGbpsT4, tw.DishGbpsT4, tw.EffectiveAtLeastT4, enforced, rH);
                DrawWanTierRow(3, "T3 · 8 ms (IGSO)", tw.CardGbpsT3, tw.DishGbpsT3, tw.EffectiveAtLeastT3, enforced, rH);
                DrawWanTierRow(2, "T2 · 20 ms (GEO)", tw.CardGbpsT2, tw.DishGbpsT2, tw.EffectiveAtLeastT2, enforced, rH);
                DrawWanTierRow(1, "T1 · 40 ms (Base)", tw.CardGbpsT1, tw.DishGbpsT1, tw.EffectiveAtLeastT1, enforced, rH);

                ImGui.EndTable();
            }

            if (_wanRouters.Count > 0)
            {
                ImGui.Spacing();
                DrawSimpleApplianceTable("##VeWanRoutersTbl", _wanRouters, ctx, kind: MsrUnitKind.WanRouter1U, fab: fab);
            }
        }

        private static void DrawWanTierRow(
            int tier, string label, float cardGbps, float dishGbps, float effAtLeastGbps, bool enforced, float rH)
        {
            ImGui.TableNextRow(ImGuiTableRowFlags.None, rH);

            ImGui.TableSetColumnIndex(0);
            MsrImGuiWidgets.Badge($"T{tier}", MsrImGuiStyle.GetTierVec(tier));
            ImGui.SameLine(0f, 5f);
            MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextPrimary, label.Substring(5));

            ImGui.TableSetColumnIndex(1);
            MsrImGuiWidgets.TextEllipsis(
                cardGbps > 0.01f ? MsrImGuiStyle.TextPrimary : MsrImGuiStyle.TextMuted,
                cardGbps > 0.01f ? MsrHardwareSpecs.FormatBandwidthGbps(cardGbps) : "—");

            ImGui.TableSetColumnIndex(2);
            if (!enforced)
                MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextMuted, "Bypass / Legacy");
            else
                MsrImGuiWidgets.TextEllipsis(
                    dishGbps > 0.01f ? MsrImGuiStyle.AccentCyan : MsrImGuiStyle.TextMuted,
                    dishGbps > 0.01f ? MsrHardwareSpecs.FormatBandwidthGbps(dishGbps) : "—");

            ImGui.TableSetColumnIndex(3);
            Vector4 effCol = effAtLeastGbps > 0.01f ? MsrImGuiStyle.StatusOk : MsrImGuiStyle.TextMuted;
            MsrImGuiWidgets.TextEllipsis(effCol, effAtLeastGbps > 0.01f ? MsrHardwareSpecs.FormatBandwidthGbps(effAtLeastGbps) : "0.0 Gbps");

            ImGui.TableSetColumnIndex(4);
            string note;
            Vector4 noteCol = MsrImGuiStyle.TextSecondary;
            if (!enforced)
            {
                note = effAtLeastGbps > 0.01f ? "Direct WAN card ceiling (dish enforcement off/grace)" : "Install WAN Uplink card";
            }
            else if (effAtLeastGbps <= 0.01f)
            {
                if (cardGbps > 0.01f && dishGbps <= 0.01f) { note = "Dish-limited — lock a >= T" + tier + " orbital relay"; noteCol = MsrImGuiStyle.StatusWarn; }
                else if (dishGbps > 0.01f && cardGbps <= 0.01f) { note = "Card-limited — install T" + tier + " WAN module"; noteCol = MsrImGuiStyle.StatusWarn; }
                else { note = "Unused tier"; noteCol = MsrImGuiStyle.TextMuted; }
            }
            else
            {
                note = tier == 4 ? "T4 HFT / Low-Jitter LEO eligible"
                     : tier == 3 ? "T3 IGSO / Lagrange low-latency eligible"
                     : tier == 2 ? "T2 GEO / Lagrange commercial eligible"
                     : "All T1–T4 cumulative site WAN pool";
            }
            MsrImGuiWidgets.TextEllipsis(noteCol, note);
        }

        private void DrawCoreBackboneSection(MsrConsoleContext ctx, MsrNetworkSnapshot snap, MsrSiteEnterpriseFabric fab)
        {
            MsrCoreFabricSummary core = fab != null ? fab.Core : default;
            (string stBadge, Vector4 stCol) = FormatCoreStatus(core);

            MsrImGuiWidgets.BadgedSectionHeader(
                $"LAYER 4 — SPINE-LEAF CORE BACKBONE ({_coreSwitches.Count} Core Switch{(_coreSwitches.Count == 1 ? "" : "es")})",
                "Connects multiple Access Switches, 4U Blade Enclosures & Firewalls; Active/Active dual-spine HA across racks",
                stBadge,
                stCol,
                null,
                MsrImGuiStyle.AccentCyan,
                helpCtx: ctx,
                helpTopic: MsrGuideTopicId.NetLanWanBridge);
            ImGui.Spacing();

            if (core.CoreRequiredMissing)
            {
                MsrImGuiWidgets.InfoBox(
                    "VeCoreReqFaultBox",
                    "2U Core Switch Required for Multi-Switch / Blade Scale-Out",
                    "This datacenter has 2+ Access Switches, 2+ Firewalls, or a 4U Blade Enclosure paired with Access Switches. " +
                    "Mount a 2U Core Switch (Research: Network T2) with LAN Trunk Modules to bring the cross-rack spine online.",
                    MsrImGuiStyle.StatusErr,
                    badgeText: "CORE REQUIRED");
            }
            else if (core.StarterDirectLinkBypass)
            {
                MsrImGuiWidgets.InfoBox(
                    "VeCoreBypassBox",
                    "Starter Direct-Link Bypass Active (0 Core Switches Needed)",
                    "Single-Access-Switch sites and legacy 1U Starter Network Chassis wings route directly without a 2U Core Switch. " +
                    "Add a 2U Core Switch once you expand to 2+ Access Switches, 2+ Firewalls, or 4U Blade Enclosures.",
                    MsrImGuiStyle.AccentCyan,
                    badgeText: "BYPASS");
            }
            else
            {
                MsrImGuiWidgets.FramedCard(
                    "VeCoreSummaryCard",
                    MsrImGuiStyle.CardBg,
                    MsrImGuiStyle.Border,
                    stCol,
                    4f,
                    padR =>
                    {
                        float availW = Mathf.Max(200f, ImGui.GetContentRegionAvail().x - padR);
                        float utilPct = core.BackplaneUtilization01 * 100f;
                        string latStr = core.FabricLatencyMs > 0.1f ? $"  ·  +{core.FabricLatencyMs:F1} ms fabric delay" : "  ·  0.0 ms delay";
                        string trunkMode = core.DualSpineTrunksActive ? "Dual-Spine HA (2x trunks)" : "Single-Path Trunks";
                        string haDomain = core.CoreHaActive
                            ? $"HA Active ({core.DistinctCoreRacks} Racks · {Math.Max(1, core.DistinctCorePowerFeeds)} Feed{(core.DistinctCorePowerFeeds == 1 ? "" : "s")})"
                            : (core.CoreSpof ? "SPOF — add 2nd Core in another Rack for 0s failover" : "Same-rack Cores (split across 2 racks for HA)");

                        MsrImGuiWidgets.UsageBar(
                            core.BackplaneUtilization01,
                            $"Backplane: {core.LiveBackplaneTrafficGbps:F1} / {MsrHardwareSpecs.FormatBandwidthGbps(core.TotalBackplaneGbps)} ({utilPct:F0}%){latStr}",
                            stCol,
                            height: 0f,
                            rightInset: padR);
                        ImGui.Spacing();
                        MsrImGuiWidgets.TextEllipsis(
                            MsrImGuiStyle.TextSecondary,
                            $"Trunk Ports: {core.UsedTrunkPorts} / {core.TotalTrunkPorts} ({trunkMode})   ·   {haDomain}",
                            availW);
                    });
            }

            if (_coreSwitches.Count > 0)
            {
                ImGui.Spacing();
                DrawSimpleApplianceTable("##VeCoreSwitchesTbl", _coreSwitches, ctx, kind: MsrUnitKind.CoreSwitch2U, fab: fab);
            }
        }

        private void DrawAccessSwitchesSection(MsrConsoleContext ctx, MsrNetworkSnapshot snap, MsrSiteEnterpriseFabric fab)
        {
            MsrAccessFabricSummary acc = fab != null ? fab.Access : default;
            (string accBadge, Vector4 accCol) = FormatStageBadge(acc.Health,
                acc.TotalServerPorts > 0 ? $"{acc.UsedServerPorts}/{acc.TotalServerPorts} PORTS" : "NO ACCESS");

            MsrImGuiWidgets.BadgedSectionHeader(
                $"LAYER 5 — ACCESS SWITCHES ({_accessSwitches.Count})",
                "Same-rack servers auto-plug locally (0 Core load); EoR fallback & optional Dual-Homed HA",
                accBadge,
                accCol,
                null,
                MsrImGuiStyle.UnitNetwork,
                helpCtx: ctx,
                helpTopic: MsrGuideTopicId.NetLanWanBridge);
            ImGui.Spacing();

            if (_accessSwitches.Count == 0)
            {
                MsrImGuiWidgets.InfoBox(
                    "VeNoAccessBox",
                    "No Access Switches or LAN Modules Installed",
                    "Mount a 1U Access Switch (or 1U Starter Network Chassis) with a LAN Switch Module (T1–T4) so your Compute and Storage servers can connect.",
                    MsrImGuiStyle.StatusErr,
                    badgeText: "NO SWITCH");
                return;
            }

            DrawSimpleApplianceTable("##VeAccessSwitchesTbl", _accessSwitches, ctx, kind: MsrUnitKind.AccessSwitch1U, fab: fab);
        }

        private void DrawSimpleApplianceTable(
            string id, List<ApplianceRow> rows, MsrConsoleContext ctx, MsrUnitKind kind, MsrSiteEnterpriseFabric fab)
        {
            ImGuiStylePtr st = ImGui.GetStyle();
            float actW = MsrImGuiWidgets.MeasureButtonWidth("Inspect") + MsrImGuiWidgets.MeasureButtonWidth("Locate") + st.ItemSpacing.x + st.CellPadding.x * 2f + 12f;
            float stW = Mathf.Max(88f, MsrImGuiWidgets.MeasureBadgeWidth("SATURATED") + st.CellPadding.x * 2f + 6f);

            ImGuiTableFlags flags = ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.BordersOuter | ImGuiTableFlags.RowBg |
                                    ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.PadOuterX;
            if (!ImGui.BeginTable(id, 5, flags)) return;

            ImGui.TableSetupColumn("Appliance", ImGuiTableColumnFlags.WidthStretch, 1.15f);
            ImGui.TableSetupColumn("Rack & Feed", ImGuiTableColumnFlags.WidthStretch, 0.85f);
            ImGui.TableSetupColumn(
                kind == MsrUnitKind.WanRouter1U ? "WAN Uplinks"
                : kind == MsrUnitKind.CoreSwitch2U ? "Trunks & Backplane"
                : "Ports & Uplink Load",
                ImGuiTableColumnFlags.WidthStretch, 1.25f);
            ImGui.TableSetupColumn("Status", ImGuiTableColumnFlags.WidthFixed, stW);
            ImGui.TableSetupColumn("Actions", ImGuiTableColumnFlags.WidthFixed, actW);
            MsrKit.TableHeaders();

            float rH = Mathf.Ceil(MsrImGuiWidgets.FrameHeight + 8f);
            for (int i = 0; i < rows.Count; i++)
            {
                MsrRackSnapshot rk = rows[i].Rack;
                MsrUnitSnapshot un = rows[i].Unit;
                bool online = rk.IsOnline && !rk.IsHalted;
                string feed = un.PowerFeedIndex > 0 ? $"PWR-{(char)('A' + Math.Min(25, un.PowerFeedIndex - 1))}" : "UNWIRED";

                ImGui.PushID($"{id}_{un.ReferenceId}");
                ImGui.TableNextRow(ImGuiTableRowFlags.None, rH);

                ImGui.TableSetColumnIndex(0);
                string typeTag = un.Kind == MsrUnitKind.Network1U ? " [Starter]" : string.Empty;
                MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextPrimary, $"{un.DisplayName}{typeTag}");

                ImGui.TableSetColumnIndex(1);
                MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextSecondary, $"{rk.DisplayName} ({MsrConsoleFormatters.FormatUnitURange(un)}) · {feed}");

                ImGui.TableSetColumnIndex(2);
                string capStr;
                Vector4 capCol = MsrImGuiStyle.TextPrimary;
                string badge = online ? "ONLINE" : "OFFLINE";
                Vector4 badgeCol = online ? MsrImGuiStyle.StatusOk : MsrImGuiStyle.TextMuted;

                if (kind == MsrUnitKind.WanRouter1U)
                {
                    capStr = un.WanCount > 0
                        ? $"{un.WanCount}/{un.TotalSlots} WAN · {MsrHardwareSpecs.FormatBandwidthGbps(un.Specs.WanBandwidthGbps)} (Best T{un.Specs.BestWanTier})"
                        : "Empty (0/2 WAN bays)";
                    if (un.WanCount == 0) { badge = "EMPTY"; badgeCol = MsrImGuiStyle.StatusWarn; }
                }
                else if (kind == MsrUnitKind.CoreSwitch2U)
                {
                    int trunks = 0;
                    float bp = 0f;
                    if (fab != null)
                    {
                        for (int c = 0; c < fab.CoreSwitchCount; c++)
                        {
                            if (fab.CoreSwitches[c].UnitRefId == un.ReferenceId)
                            {
                                trunks = fab.CoreSwitches[c].TrunkPorts;
                                bp = fab.CoreSwitches[c].BackplaneGbps;
                                break;
                            }
                        }
                    }
                    if (trunks == 0 && un.Specs.CoreBackplaneGbps > 0.01f)
                    {
                        trunks = un.Specs.CoreTrunkPorts;
                        bp = un.Specs.CoreBackplaneGbps;
                    }
                    capStr = trunks > 0
                        ? $"{trunks} Trunks · {MsrHardwareSpecs.FormatBandwidthGbps(bp)} backplane ({un.LanCount}/{un.TotalSlots} bays)"
                        : $"Empty (0/{un.TotalSlots} LAN Trunk bays)";
                    if (trunks == 0) { badge = "EMPTY"; badgeCol = MsrImGuiStyle.StatusWarn; }
                }
                else
                {
                    int swIdx = -1;
                    bool foundNode = fab != null && fab.AccessSwitchIndexByRefId.TryGetValue(un.ReferenceId, out swIdx) && swIdx >= 0 && swIdx < fab.AccessSwitchCount;
                    if (foundNode)
                    {
                        MsrAccessSwitchNode sw = fab.AccessSwitches[swIdx];
                        string latTag = sw.UplinkLatencyMs > 0.1f ? $" (+{sw.UplinkLatencyMs:F1} ms)" : string.Empty;
                        capStr = $"{sw.AssignedPorts}/{sw.TotalPorts} ports · {sw.LiveUplinkTrafficGbps:F1}/{sw.UplinkGbps:F0}G{latTag}";
                        if (sw.OversubscribedPorts > 0 || sw.IsUplinkSaturated)
                        {
                            badge = sw.OversubscribedPorts > 0 ? "OVERSUB" : "SATURATED";
                            badgeCol = MsrImGuiStyle.StatusErr;
                            capCol = MsrImGuiStyle.StatusWarn;
                        }
                        else if (sw.UplinkLatencyMs > 0.5f)
                        {
                            badge = "HIGH LOAD";
                            badgeCol = MsrImGuiStyle.StatusWarn;
                        }
                    }
                    else
                    {
                        capStr = $"{un.Specs.LanMaxServers} ports · {MsrHardwareSpecs.FormatBandwidthGbps(un.Specs.LanFabricGbps)} ({un.LanCount}/{un.TotalSlots} bays)";
                        if (un.Specs.LanMaxServers == 0) { badge = "EMPTY"; badgeCol = MsrImGuiStyle.StatusWarn; }
                    }
                }
                MsrImGuiWidgets.TextEllipsis(capCol, capStr);

                ImGui.TableSetColumnIndex(3);
                if (!online)
                {
                    (string rSt, Vector4 rCol) = MsrConsoleFormatters.GetRackStatus(rk);
                    MsrImGuiWidgets.Badge(rSt, rCol);
                }
                else
                {
                    MsrImGuiWidgets.Badge(badge, badgeCol);
                }

                ImGui.TableSetColumnIndex(4);
                if (MsrImGuiWidgets.Button("Inspect##AppInsp", MsrImGuiStyle.ToneDark))
                    ctx.InspectRack(rk.ReferenceId, un.ReferenceId);
                ImGui.SameLine();
                MsrLocateButton.DrawUnitButton("AppLoc", rk, un);

                ImGui.PopID();
            }

            ImGui.EndTable();
        }

        private void DrawServerAttachmentMatrix(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot snap,
            MsrRack12U anchorRack,
            MsrSiteEnterpriseFabric fab,
            MsrSiteNetworkConfig siteCfg,
            ref MsrTimedBanner feedback)
        {
            int sameRackCnt = fab != null ? fab.Access.SameRackAttachedServers : 0;
            int haCnt = fab != null ? fab.Access.DualHomedActiveCount : 0;
            string hdrRight = fab != null
                ? $"{fab.Access.AttachedServers}/{_managedServers.Count} attached · {sameRackCnt} same-rack · {haCnt} Dual-Homed HA"
                : $"{_managedServers.Count} managed servers";

            MsrImGuiWidgets.SectionHeader(
                $"SERVER PORT ATTACHMENT, PINNING & DUAL-HOMED HA ({_managedServers.Count})",
                hdrRight,
                MsrImGuiStyle.AccentCyan);
            ImGui.Spacing();

            if (_managedServers.Count == 0)
            {
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "No 1U/2U Compute or 2U Storage Servers mounted on this site.");
                if (snap.BladeEnclosures > 0)
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, $"{snap.BladeEnclosures} 4U Blade Enclosure(s) trunk directly to Core Switches (0 Access ports consumed).");
                return;
            }

            ImGuiStylePtr st = ImGui.GetStyle();
            float pathW = Mathf.Max(110f, MsrImGuiWidgets.MeasureBadgeWidth("HA DEGRADED") + st.CellPadding.x * 2f + 10f);
            float pinW = 190f;
            float haW = 108f;

            ImGuiTableFlags flags = ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.BordersOuter | ImGuiTableFlags.RowBg |
                                    ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.PadOuterX;
            if (ImGui.BeginTable("##VeServerAccessMatrixTbl", 5, flags))
            {
                ImGui.TableSetupColumn("Server & Rack", ImGuiTableColumnFlags.WidthStretch, 1.15f);
                ImGui.TableSetupColumn("Active Switch Link", ImGuiTableColumnFlags.WidthStretch, 1.10f);
                ImGui.TableSetupColumn("Locality / HA", ImGuiTableColumnFlags.WidthFixed, pathW);
                ImGui.TableSetupColumn("Switch Pinning", ImGuiTableColumnFlags.WidthFixed, pinW);
                ImGui.TableSetupColumn("Dual-Homed", ImGuiTableColumnFlags.WidthFixed, haW);
                MsrKit.TableHeaders();

                float rH = Mathf.Ceil(MsrImGuiWidgets.FrameHeight + 8f);
                for (int i = 0; i < _managedServers.Count; i++)
                {
                    MsrRackSnapshot rk = _managedServers[i].Rack;
                    MsrUnitSnapshot un = _managedServers[i].Unit;

                    MsrServerAccessAssignment asn = default;
                    bool hasAsn = fab != null && fab.TryGetServerAssignment(un.ReferenceId, out asn);
                    long curPin = siteCfg != null ? siteCfg.GetServerAccessPin(un.ReferenceId) : 0L;
                    bool curDual = siteCfg != null && siteCfg.IsServerDualHomed(un.ReferenceId);

                    ImGui.PushID($"srvmat_{un.ReferenceId}");
                    ImGui.TableNextRow(ImGuiTableRowFlags.None, rH);

                    // Col 0: Server & Rack
                    ImGui.TableSetColumnIndex(0);
                    string cls = un.Kind == MsrUnitKind.Storage2U ? "SAN" : (un.Kind == MsrUnitKind.Compute1U ? "1U" : "2U");
                    string grpTag = !string.IsNullOrEmpty(un.GroupName) ? $" · {un.GroupName}" : string.Empty;
                    MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextPrimary, $"[{cls}] {un.DisplayName} ({rk.DisplayName}{grpTag})");

                    // Col 1: Active Switch Link
                    ImGui.TableSetColumnIndex(1);
                    if (!hasAsn || !asn.HasConnectivity)
                    {
                        MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.StatusErr, "Unattached (no online Access Switch)");
                    }
                    else
                    {
                        string primName = _switchLabelByRefId.TryGetValue(asn.PrimarySwitchRefId, out string pn) ? pn : $"SW #{asn.PrimarySwitchRefId}";
                        if (asn.IsDualHomedActive && asn.SecondarySwitchRefId != 0L)
                        {
                            string secName = _switchLabelByRefId.TryGetValue(asn.SecondarySwitchRefId, out string sn) ? sn : $"SW #{asn.SecondarySwitchRefId}";
                            MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.StatusOk, $"{primName} + {secName}");
                        }
                        else
                        {
                            MsrImGuiWidgets.TextEllipsis(asn.IsPortOversubscribed ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.TextSecondary, primName);
                        }
                    }

                    // Col 2: Locality / HA Badge
                    ImGui.TableSetColumnIndex(2);
                    if (!hasAsn || !asn.HasConnectivity)
                        MsrImGuiWidgets.Badge("OFFLINE", MsrImGuiStyle.StatusErr);
                    else if (asn.IsPortOversubscribed)
                        MsrImGuiWidgets.Badge("OVERSUB", MsrImGuiStyle.StatusErr);
                    else if (asn.IsDualHomedActive)
                        MsrImGuiWidgets.Badge("HA ACTIVE", MsrImGuiStyle.StatusOk);
                    else if (asn.IsDualHomedDegraded)
                        MsrImGuiWidgets.Badge("HA DEGRADED", MsrImGuiStyle.StatusWarn);
                    else if (asn.IsSameRackSwitch)
                        MsrImGuiWidgets.Badge("SAME-RACK", MsrImGuiStyle.StatusOk);
                    else
                        MsrImGuiWidgets.Badge("EoR LINK", MsrImGuiStyle.AccentCyan);

                    // Col 3: Pinning Combo
                    ImGui.TableSetColumnIndex(3);
                    string pinPrev = curPin == 0L
                        ? "Auto (Same-Rack)"
                        : (_switchLabelByRefId.TryGetValue(curPin, out string curLbl) ? curLbl : $"Pinned #{curPin}");
                    ImGui.SetNextItemWidth(pinW - 10f);
                    if (ImGui.BeginCombo("##PinSwCombo", pinPrev))
                    {
                        if (ImGui.Selectable("Auto (Same-Rack Priority)##PinAuto", curPin == 0L))
                            ApplyAccessConfig(ctx, snap, anchorRack, un, 0L, curDual, ref feedback);

                        for (int s = 0; s < _accessSwitches.Count; s++)
                        {
                            MsrRackSnapshot swRk = _accessSwitches[s].Rack;
                            MsrUnitSnapshot swUn = _accessSwitches[s].Unit;
                            string optLbl = $"{swUn.DisplayName} ({swRk.DisplayName}){(swRk.ReferenceId == rk.ReferenceId ? " [Same Rack]" : "")}##pin_{swUn.ReferenceId}";
                            if (ImGui.Selectable(optLbl, curPin == swUn.ReferenceId))
                                ApplyAccessConfig(ctx, snap, anchorRack, un, swUn.ReferenceId, curDual, ref feedback);
                        }
                        ImGui.EndCombo();
                    }

                    // Col 4: Dual-Homed HA Checkbox
                    ImGui.TableSetColumnIndex(4);
                    bool dualVal = curDual;
                    if (ctx.ViewOnly) ImGui.BeginDisabled();
                    if (ImGui.Checkbox("2-Port HA##DualHaChk", ref dualVal))
                        ApplyAccessConfig(ctx, snap, anchorRack, un, curPin, dualVal, ref feedback);
                    if (ctx.ViewOnly) ImGui.EndDisabled();
                    if (ImGui.IsItemHovered())
                        MsrImGuiWidgets.SetHoverHint("Claim a 2nd port on a separate Access Switch (preferring a different rack/power feed) for 0s switch-failure survival.", MsrHintTone.Info, "DUAL-HOMED HA");

                    ImGui.PopID();
                }

                ImGui.EndTable();
            }

            if (snap.BladeEnclosures > 0)
            {
                ImGui.Spacing();
                MsrImGuiWidgets.TextColored(
                    MsrImGuiStyle.TextSecondary,
                    $"Note: {snap.BladeEnclosures} 4U Blade Enclosure(s) use their internal midplane switch and trunk directly to Core Switches (0 Access ports consumed).");
            }
        }

        private static void ApplyAccessConfig(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot snap,
            MsrRack12U anchorRack,
            MsrUnitSnapshot unit,
            long pinnedSwitchId,
            bool dualHomed,
            ref MsrTimedBanner feedback)
        {
            if (ctx.ViewOnly || unit == null) return;
            if (ctx.Motherboard != null && !MsrUiRuntime.IsPreviewMode)
            {
                ctx.Motherboard.SendSetServerAccessConfig(anchorRack, unit.ReferenceId, pinnedSwitchId, dualHomed);
            }
            else
            {
                MsrHypervisorEngine.SetServerAccessSwitchPin(snap.ScopeId, unit.ReferenceId, pinnedSwitchId);
                MsrHypervisorEngine.SetServerDualHomedHa(snap.ScopeId, unit.ReferenceId, dualHomed);
                ctx.GuardPreviewMutation("Update Access Switch Pin / Dual-Homed HA");
            }
            feedback.Show(
                $"Updated {unit.DisplayName}: {(pinnedSwitchId == 0L ? "Auto-Plug" : "Pinned Switch")} · Dual-Homed {(dualHomed ? "ON" : "OFF")}.",
                3.5f,
                MsrImGuiStyle.StatusOk);
            ctx.RequestRefresh();
        }

        public static (string text, Vector4 color) FormatCoreStatus(MsrCoreFabricSummary core)
        {
            if (core.CoreRequiredMissing) return ("CORE REQUIRED", MsrImGuiStyle.StatusErr);
            if (core.TrunkShortfall) return ("TRUNK SHORT", MsrImGuiStyle.StatusErr);
            if (core.StarterDirectLinkBypass) return ("BYPASS (0 CORE)", MsrImGuiStyle.AccentCyan);
            if (core.BackplaneSaturated) return ("SATURATED", MsrImGuiStyle.StatusErr);
            if (core.FabricLatencyMs > 0.5f) return ($"+{core.FabricLatencyMs:F0}ms LOAD", MsrImGuiStyle.StatusWarn);
            if (core.CoreSpof) return ("SINGLE CORE SPOF", MsrImGuiStyle.StatusWarn);
            if (core.CoreHaActive) return ("DUAL-SPINE HA", MsrImGuiStyle.StatusOk);
            return core.OnlineCoreSwitches > 0 ? ("ONLINE", MsrImGuiStyle.StatusOk) : ("NONE", MsrImGuiStyle.TextMuted);
        }

        public static (string text, Vector4 color) FormatStageBadge(MsrPipelineStageHealth health, string healthyLabel)
        {
            switch (health)
            {
                case MsrPipelineStageHealth.Fault:     return ("FAULT", MsrImGuiStyle.StatusErr);
                case MsrPipelineStageHealth.Saturated: return ("SATURATED", MsrImGuiStyle.StatusErr);
                case MsrPipelineStageHealth.Degraded:  return ("DEGRADED", MsrImGuiStyle.StatusWarn);
                case MsrPipelineStageHealth.SpofWarn:  return ("SPOF / STARTER", MsrImGuiStyle.StatusWarn);
                case MsrPipelineStageHealth.Healthy:   return (healthyLabel, MsrImGuiStyle.StatusOk);
                default:                               return ("BYPASS", MsrImGuiStyle.AccentCyan);
            }
        }

        public static Vector4 GetStageColor(MsrPipelineStageHealth health)
        {
            switch (health)
            {
                case MsrPipelineStageHealth.Fault:     return MsrImGuiStyle.StatusErr;
                case MsrPipelineStageHealth.Saturated: return MsrImGuiStyle.StatusErr;
                case MsrPipelineStageHealth.Degraded:  return MsrImGuiStyle.StatusWarn;
                case MsrPipelineStageHealth.SpofWarn:  return MsrImGuiStyle.AccentOrange;
                case MsrPipelineStageHealth.Healthy:   return MsrImGuiStyle.StatusOk;
                default:                               return MsrImGuiStyle.AccentCyan;
            }
        }
    }
}
