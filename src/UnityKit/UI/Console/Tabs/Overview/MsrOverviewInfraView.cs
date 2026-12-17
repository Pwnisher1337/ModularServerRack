using System;
using System.Collections.Generic;
using ImGuiNET;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Overview Left Column (~58% width): slim composer for Federated Site/Tunnel pills,
    /// the 2-column <see cref="MsrClusterCard"/> grid, and compact fault-first
    /// <see cref="MsrRackSummaryCard.DrawCompactPill"/> hardware links.
    /// </summary>
    internal sealed class MsrOverviewInfraView
    {
        private readonly struct OverviewClusterEntry
        {
            public readonly MsrNetworkSnapshot SiteSnap;
            public readonly MsrGroupSnapshot Group;
            public readonly string SiteLabel;
            public readonly bool IsRemote;

            public OverviewClusterEntry(MsrNetworkSnapshot siteSnap, MsrGroupSnapshot group, string siteLabel, bool isRemote)
            {
                SiteSnap = siteSnap;
                Group = group;
                SiteLabel = siteLabel;
                IsRemote = isRemote;
            }
        }

        private const int MaxRackPills = 12;

        private string _clusterFilter = string.Empty;
        private bool _rackFaultsOnly;
        private readonly List<OverviewClusterEntry> _clusters = new List<OverviewClusterEntry>(16);
        private readonly List<MsrRackSnapshot> _sortedRacks = new List<MsrRackSnapshot>(32);

        public void Reset()
        {
            _clusterFilter = string.Empty;
            _rackFaultsOnly = false;
            _clusters.Clear();
            _sortedRacks.Clear();
        }

        public void ClearConfirmations() { }

        public bool TryHandleEscape() => false;

        public void Draw(MsrConsoleContext ctx)
        {
            MsrNetworkSnapshot localSnap = ctx?.Snapshot;
            if (localSnap == null) return;

            CollectFederatedClusters(ctx, localSnap);

            // 1. MSR-VE Sites & Clusters header
            int totalSites = 1 + CountUpLinkedSites(ctx);
            string openVeLbl = "Open MSR-VE ->##OvOpenVe";
            float openVeW = MsrImGuiWidgets.MeasureButtonWidth(openVeLbl);
            string hdrTitle = $"MSR-VE INFRASTRUCTURE ({_clusters.Count} CLUSTER{(_clusters.Count == 1 ? "" : "S")})";
            string hdrSub = totalSites > 1 ? $"{totalSites} federated sites · click any cluster" : "Click any cluster to inspect";

            MsrImGuiWidgets.TextColored(MsrImGuiStyle.AccentOrange, hdrTitle);
            float subBudget = ImGui.GetContentRegionAvail().x - ImGui.CalcTextSize(hdrTitle).x - openVeW - 22f;
            if (subBudget >= 70f)
            {
                ImGui.SameLine(0f, 8f);
                MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextMuted, hdrSub, subBudget);
            }
            ImGui.SameLine();
            MsrImGuiWidgets.AlignRight(openVeW + 2f, minGap: 8f);
            if (MsrImGuiWidgets.Button(openVeLbl, MsrImGuiStyle.ToneDark))
                ctx.SwitchTab(MsrConsoleTabId.MsrVe);

            ImGui.Spacing();

            // 2. Site / Tunnel / Unassigned strip
            DrawSiteAndTunnelStrip(ctx, localSnap);
            ImGui.Spacing();

            // 3. 2-column MSR-VE Cluster cards grid (via shared MsrClusterCard component)
            DrawClusterCardsGrid(ctx);

            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();

            // 4. Compact fault-first Rack Health strip (via shared MsrRackSummaryCard.DrawCompactPill)
            DrawCompactRackHealthStrip(ctx, localSnap);
        }

        private void CollectFederatedClusters(MsrConsoleContext ctx, MsrNetworkSnapshot localSnap)
        {
            _clusters.Clear();
            string localName = MsrVeExplorerTreeView.FormatSiteDisplayName(localSnap, "Local");
            for (int i = 0; i < localSnap.Groups.Count; i++)
                _clusters.Add(new OverviewClusterEntry(localSnap, localSnap.Groups[i], localName, isRemote: false));

            for (int s = 0; s < ctx.LinkedSites.Count; s++)
            {
                MsrLinkedSiteSnapshot ls = ctx.LinkedSites[s];
                if (ls == null || !ls.IsUp || ls.Snapshot == null) continue;
                string siteName = !string.IsNullOrEmpty(ls.SiteName)
                    ? ls.SiteName
                    : MsrVeExplorerTreeView.FormatSiteDisplayName(ls.Snapshot, "Remote");
                for (int i = 0; i < ls.Snapshot.Groups.Count; i++)
                    _clusters.Add(new OverviewClusterEntry(ls.Snapshot, ls.Snapshot.Groups[i], siteName, isRemote: true));
            }
        }

        private static int CountUpLinkedSites(MsrConsoleContext ctx)
        {
            int count = 0;
            for (int i = 0; i < ctx.LinkedSites.Count; i++)
                if (ctx.LinkedSites[i] != null && ctx.LinkedSites[i].IsUp && ctx.LinkedSites[i].Snapshot != null)
                    count++;
            return count;
        }

        private static void DrawSiteAndTunnelStrip(MsrConsoleContext ctx, MsrNetworkSnapshot localSnap)
        {
            ImDrawListPtr dl = ImGui.GetWindowDrawList();
            float availW = Mathf.Max(260f, ImGui.GetContentRegionAvail().x);
            float cardH = Mathf.Ceil(MsrImGuiWidgets.LineHeight + 16f);

            string localLabel = MsrVeExplorerTreeView.FormatSiteDisplayName(localSnap, localSnap.NetworkName);
            string secShort = localSnap.SecurityLevel == MsrSecurityLevel.HardenedBlackBox ? "L2 HARDENED"
                            : localSnap.IsBridgedAirGapBroken ? "BRIDGED FAULT"
                            : (localSnap.HasFirewall && localSnap.PrimaryFirewallRackOnline && localSnap.HasPin) ? "L1 PIN"
                            : localSnap.HasFirewall ? "FW OPEN"
                            : "AIR-GAPPED";
            Vector4 secCol = localSnap.SecurityLevel == MsrSecurityLevel.HardenedBlackBox ? MsrImGuiStyle.StatusOk
                           : localSnap.IsBridgedAirGapBroken ? MsrImGuiStyle.StatusErr
                           : (localSnap.HasFirewall && localSnap.HasPin) ? MsrImGuiStyle.AccentCyan
                           : MsrImGuiStyle.StatusWarn;

            string wanTxt = localSnap.TotalWanBandwidthGbps > 0.01f
                ? $"{localSnap.TotalWanBandwidthGbps:F0}G WAN"
                : "No WAN";
            string localMeta = $"{secShort} · {wanTxt} · {localSnap.OnlineRacks}/{localSnap.TotalRacks}R";

            bool hasTunnels = ctx.LinkedSites.Count > 0;
            bool hasUnassigned = localSnap.UnassignedGroup.MemberCount > 0;

            float sdnBtnW = MsrImGuiWidgets.MeasureButtonWidth("SDN");
            float unassW = hasUnassigned ? MsrImGuiWidgets.MeasureButtonWidth($"{localSnap.UnassignedGroup.MemberCount} Unassigned ->") + 8f : 0f;
            const float pillGap = 6f;

            float localW = hasTunnels
                ? Mathf.Max(220f, Mathf.Min(availW * 0.48f, ImGui.CalcTextSize($"{localLabel}  {localMeta}").x + 36f))
                : Mathf.Max(200f, availW - sdnBtnW - unassW - (hasUnassigned ? pillGap * 2f : pillGap));

            if (DrawSitePill(dl, "OvSiteLocal", localLabel, localMeta, secCol, isLocal: true, localW, cardH))
                ctx.OpenCluster(string.Empty, MsrVeNodeKind.SiteRoot, localSnap.ScopeId);

            float rowUsed = localW;
            const int maxInline = 2;
            for (int i = 0; i < ctx.LinkedSites.Count && i < maxInline; i++)
            {
                MsrLinkedSiteSnapshot ls = ctx.LinkedSites[i];
                if (ls == null) continue;
                bool isUp = ls.IsUp;
                Vector4 tCol = ls.TunnelStatus == MsrTunnelStatus.UpHardenedL2 ? MsrImGuiStyle.StatusOk
                             : isUp ? MsrImGuiStyle.AccentCyan
                             : MsrImGuiStyle.StatusWarn;
                string remName = !string.IsNullOrEmpty(ls.SiteName) ? ls.SiteName : "Remote Site";
                float linkBw = (isUp && ls.Snapshot != null)
                    ? Mathf.Min(localSnap.TotalWanBandwidthGbps, ls.Snapshot.TotalWanBandwidthGbps)
                    : 0f;
                string remMeta = isUp
                    ? $"TUNNEL · {linkBw:F0}G · {(ls.Snapshot != null ? $"{ls.Snapshot.OnlineRacks}/{ls.Snapshot.TotalRacks}R" : "UP")}"
                    : "TUNNEL PAUSED";
                float remW = Mathf.Clamp(ImGui.CalcTextSize($"{remName}  {remMeta}").x + 36f, 175f, availW * 0.44f);

                if (rowUsed + pillGap + remW <= availW - sdnBtnW - pillGap)
                {
                    ImGui.SameLine(0f, pillGap);
                    rowUsed += pillGap + remW;
                }
                else
                {
                    rowUsed = remW;
                }

                if (DrawSitePill(dl, $"OvSiteRem_{i}", remName, remMeta, tCol, isLocal: false, remW, cardH))
                {
                    if (isUp && ls.Snapshot != null)
                        ctx.OpenCluster(string.Empty, MsrVeNodeKind.SiteRoot, ls.ScopeId);
                    else
                        ctx.OpenSiteSecurity(localSnap.ScopeId, focusTunnels: true);
                }
                if (!isUp && !string.IsNullOrEmpty(ls.TunnelReason) && ImGui.IsItemHovered())
                    MsrImGuiWidgets.SetHoverHint($"{remName}: {ls.TunnelReason}", MsrHintTone.Warn, "TUNNEL");
            }

            float actionsW = sdnBtnW + (hasUnassigned ? unassW : 0f);
            if (rowUsed + pillGap + actionsW <= availW + 2f)
            {
                ImGui.SameLine();
                MsrImGuiWidgets.AlignRight(actionsW + 2f, minGap: pillGap);
            }

            if (hasUnassigned)
            {
                if (MsrImGuiWidgets.Button($"{localSnap.UnassignedGroup.MemberCount} Unassigned ->##OvUnass", MsrImGuiStyle.ToneOrange, fixedHeight: cardH))
                    ctx.OpenCluster(string.Empty, MsrVeNodeKind.SiteUnassigned, localSnap.ScopeId);
                ImGui.SameLine(0f, pillGap);
            }
            if (MsrImGuiWidgets.Button("SDN##OvSdnJump", MsrImGuiStyle.ToneDark, minWidth: sdnBtnW, fixedHeight: cardH))
                ctx.OpenSiteSecurity(localSnap.ScopeId, focusTunnels: false);
        }

        private static bool DrawSitePill(
            ImDrawListPtr dl, string id, string name, string meta, Vector4 accent, bool isLocal, float width, float height)
        {
            Vector2 pMin = ImGui.GetCursorScreenPos();
            Vector2 pMax = new Vector2(pMin.x + width, pMin.y + height);

            bool clicked = ImGui.InvisibleButton($"##{id}", new Vector2(width, height));
            bool hovered = ImGui.IsItemHovered();

            Vector4 bg = hovered ? MsrImGuiStyle.CardHoverBg : MsrImGuiStyle.CardBg;
            Vector4 border = hovered ? accent : MsrImGuiStyle.BorderSubtle;
            dl.AddRectFilled(pMin, pMax, MsrImGuiStyle.ToU32(bg), 4f);
            dl.AddRectFilled(pMin, new Vector2(pMin.x + 3f, pMax.y), MsrImGuiStyle.ToU32(accent), 4f);
            dl.AddRect(pMin, pMax, MsrImGuiStyle.ToU32(border), 4f, ImDrawFlags.None, 1f);

            float textY = pMin.y + (height - MsrImGuiWidgets.LineHeight) * 0.5f;
            float dotX = pMin.x + 12f;
            dl.AddCircleFilled(new Vector2(dotX, pMin.y + height * 0.5f), 3.5f, MsrImGuiStyle.ToU32(accent));

            float nameX = dotX + 9f;
            float metaW = ImGui.CalcTextSize(meta).x;
            float nameBudget = Mathf.Max(48f, width - (nameX - pMin.x) - metaW - 18f);
            string fittedName = MsrImGuiWidgets.TruncateToWidth(name, nameBudget);
            dl.AddText(new Vector2(nameX, textY), MsrImGuiStyle.ToU32(isLocal ? MsrImGuiStyle.TextPrimary : MsrImGuiStyle.AccentCyan), fittedName);

            float metaX = Mathf.Max(nameX + ImGui.CalcTextSize(fittedName).x + 8f, pMax.x - metaW - 9f);
            float metaBudget = Mathf.Max(32f, pMax.x - metaX - 6f);
            dl.AddText(new Vector2(metaX, textY), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextSecondary), MsrImGuiWidgets.TruncateToWidth(meta, metaBudget));

            return clicked;
        }

        private void DrawClusterCardsGrid(MsrConsoleContext ctx)
        {
            if (_clusters.Count == 0)
            {
                MsrImGuiWidgets.InfoBox(
                    "OvNoClustersBox",
                    "No MSR-VE Clusters configured yet",
                    "Group your Compute & Storage Servers into MSR-VE clusters to host Client Contracts, enable 3-node HA Quorum failover, or dedicate an R&D Lab.",
                    MsrImGuiStyle.AccentCyan,
                    badgeText: "GETTING STARTED",
                    drawFooter: () =>
                    {
                        if (MsrImGuiWidgets.Button("Create First Cluster in MSR-VE ->##OvMkCluster", MsrImGuiStyle.ToneOrange))
                            ctx.SwitchTab(MsrConsoleTabId.MsrVe);
                    });
                return;
            }

            if (_clusters.Count > 6)
            {
                MsrImGuiWidgets.SearchInput("OvClusterFilter", ref _clusterFilter, "Filter clusters or sites...", width: 230f);
                ImGui.Spacing();
            }
            else
            {
                _clusterFilter = string.Empty;
            }

            float availW = Mathf.Max(260f, ImGui.GetContentRegionAvail().x);
            int cols = availW >= 540f ? 2 : 1;
            const float gapX = 8f;
            const float gapY = 8f;
            float cardW = cols == 2 ? Mathf.Floor((availW - gapX) * 0.5f) : availW;
            float cardH = MsrClusterCard.MeasureCardHeight();

            int rendered = 0;
            for (int i = 0; i < _clusters.Count; i++)
            {
                OverviewClusterEntry entry = _clusters[i];
                if (!ClusterMatchesFilter(entry)) continue;

                if (cols == 2 && (rendered % 2) == 1)
                    ImGui.SameLine(0f, gapX);
                else if (rendered > 0)
                    ImGui.Dummy(new Vector2(0f, gapY - ImGui.GetStyle().ItemSpacing.y));

                if (MsrClusterCard.Draw(entry.SiteSnap, entry.Group, entry.SiteLabel, entry.IsRemote, i, cardW, cardH))
                    ctx.OpenCluster(entry.Group.GroupName, MsrVeNodeKind.ClusterRoot, entry.SiteSnap.ScopeId);

                rendered++;
            }

            if (rendered == 0)
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, $"No clusters match '{_clusterFilter}'.");
        }

        private bool ClusterMatchesFilter(OverviewClusterEntry e)
        {
            if (string.IsNullOrWhiteSpace(_clusterFilter)) return true;
            string q = _clusterFilter.Trim();
            return (e.Group.GroupName != null && e.Group.GroupName.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) ||
                   (e.SiteLabel != null && e.SiteLabel.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        private void DrawCompactRackHealthStrip(MsrConsoleContext ctx, MsrNetworkSnapshot snap)
        {
            int faultRacks = 0;
            _sortedRacks.Clear();
            for (int i = 0; i < snap.Racks.Count; i++)
            {
                MsrRackSnapshot r = snap.Racks[i];
                if (MsrConsoleFormatters.IsRackFaulted(r)) faultRacks++;
                _sortedRacks.Add(r);
            }
            if (faultRacks == 0) _rackFaultsOnly = false;

            _sortedRacks.Sort((a, b) =>
            {
                bool fa = MsrConsoleFormatters.IsRackFaulted(a);
                bool fb = MsrConsoleFormatters.IsRackFaulted(b);
                if (fa != fb) return fa ? -1 : 1;
                return string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase);
            });

            string hwBtnLbl = "Hardware ->##OvHwJump";
            float sp = ImGui.GetStyle().ItemSpacing.x;
            float faultW = faultRacks > 0 ? MsrImGuiWidgets.MeasureButtonWidth($"Faults ({faultRacks})##OvRkFlt") + sp : 0f;
            float rightW = faultW + MsrImGuiWidgets.MeasureButtonWidth(hwBtnLbl) + 2f;

            string rkHdr = $"RACK HEALTH ({snap.OnlineRacks}/{snap.TotalRacks} Online)";
            string rkSub = $"{snap.UsedU}/{snap.TotalU} U · Max {snap.MaxRackTempC:F1}°C · click to inspect";
            MsrImGuiWidgets.TextColored(faultRacks > 0 ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.TextSecondary, rkHdr);
            float rkSubBudget = ImGui.GetContentRegionAvail().x - ImGui.CalcTextSize(rkHdr).x - rightW - 22f;
            if (rkSubBudget >= 60f)
            {
                ImGui.SameLine(0f, 8f);
                MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextMuted, rkSub, rkSubBudget);
            }

            ImGui.SameLine();
            MsrImGuiWidgets.AlignRight(rightW, minGap: 8f);
            if (faultRacks > 0)
            {
                if (MsrImGuiWidgets.Button($"Faults ({faultRacks})##OvRkFlt", _rackFaultsOnly ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.ToneDark))
                    _rackFaultsOnly = !_rackFaultsOnly;
                ImGui.SameLine();
            }
            if (MsrImGuiWidgets.Button(hwBtnLbl, MsrImGuiStyle.ToneDark))
                ctx.SwitchTab(MsrConsoleTabId.Hardware);

            ImGui.Spacing();

            if (_sortedRacks.Count == 0)
            {
                ctx.DrawNoRacksNotice();
                return;
            }

            float availW = Mathf.Max(260f, ImGui.GetContentRegionAvail().x);
            const float gapX = 6f;
            const float gapY = 6f;
            int cols = availW >= 720f ? 4 : (availW >= 500f ? 3 : 2);
            float pillW = Mathf.Floor((availW - gapX * (cols - 1)) / cols);
            float pillH = MsrRackSummaryCard.MeasureCompactPillHeight();

            ImDrawListPtr dl = ImGui.GetWindowDrawList();
            int shown = 0;
            int totalMatching = 0;
            for (int i = 0; i < _sortedRacks.Count; i++)
                if (!_rackFaultsOnly || MsrConsoleFormatters.IsRackFaulted(_sortedRacks[i]))
                    totalMatching++;

            int cap = totalMatching > MaxRackPills ? MaxRackPills - 1 : totalMatching;

            for (int i = 0; i < _sortedRacks.Count && shown < cap; i++)
            {
                MsrRackSnapshot rack = _sortedRacks[i];
                if (_rackFaultsOnly && !MsrConsoleFormatters.IsRackFaulted(rack)) continue;

                if ((shown % cols) != 0)
                    ImGui.SameLine(0f, gapX);
                else if (shown > 0)
                    ImGui.Dummy(new Vector2(0f, gapY - ImGui.GetStyle().ItemSpacing.y));

                if (MsrRackSummaryCard.DrawCompactPill(dl, rack, i, pillW, pillH))
                    ctx.InspectRack(rack.ReferenceId);

                shown++;
            }

            if (totalMatching > MaxRackPills)
            {
                int rem = totalMatching - cap;
                if ((shown % cols) != 0)
                    ImGui.SameLine(0f, gapX);
                if (MsrImGuiWidgets.Button($"+{rem} more racks ->##OvMoreRacks", MsrImGuiStyle.ToneDark, minWidth: pillW, fixedHeight: pillH))
                    ctx.SwitchTab(MsrConsoleTabId.Hardware);
            }
        }
    }
}
