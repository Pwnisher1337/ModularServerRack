using System;
using System.Collections.Generic;
using ImGuiNET;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Sub-tab 1 of RESEARCH: Left (~62%) scrollable horizontal ImDrawList 4-Track/17-Node Tech Tree
    /// with orthogonal/stepped prerequisite pipes + Right (~38%) Lab Inspector Drawer with Seed Grant
    /// Funding Tiers, Clean Certification gauge, Live Lab Fleet + Queued VM diagnostics, and Scale-Out Advisor.
    /// </summary>
    internal sealed class MsrResearchTreeView
    {
        private readonly struct GraphPlacement
        {
            public readonly MsrResearchNodeId Id;
            public readonly int Row; // 0=Silicon, 1=Chassis, 2=SAN, 3=Fabric, 4=Firmware
            public readonly int Col; // 0=T2 Base, 1=T2 Spec, 2=T3 Heavy, 3=T4 Flagship

            public GraphPlacement(MsrResearchNodeId id, int row, int col)
            {
                Id = id;
                Row = row;
                Col = col;
            }
        }

        private static readonly GraphPlacement[] GraphNodes =
        {
            // Row 0: Track 1 - Silicon (CPU / GPU / T3 / T4)
            new GraphPlacement(MsrResearchNodeId.SiliconCpuT2,  0, 0),
            new GraphPlacement(MsrResearchNodeId.SiliconGpuT2,  0, 1),
            new GraphPlacement(MsrResearchNodeId.SiliconT3,     0, 2),
            new GraphPlacement(MsrResearchNodeId.SiliconT4,     0, 3),

            // Row 1: Track 2 - Chassis & Blades (+ dashed T4+ Reserved slot at Row 1, Col 3)
            new GraphPlacement(MsrResearchNodeId.BladesT2,      1, 0),
            new GraphPlacement(MsrResearchNodeId.BladeGpuT2,    1, 1),
            new GraphPlacement(MsrResearchNodeId.BladeHeavyT3,  1, 2),

            // Row 2: Track 3A - Enterprise SAN Storage
            new GraphPlacement(MsrResearchNodeId.StorageT2,     2, 0),
            new GraphPlacement(MsrResearchNodeId.StorageT3,     2, 2),
            new GraphPlacement(MsrResearchNodeId.StorageT4,     2, 3),

            // Row 3: Track 3B - LAN & WAN Carrier Fabric
            new GraphPlacement(MsrResearchNodeId.NetworkT2,     3, 0),
            new GraphPlacement(MsrResearchNodeId.NetworkT3,     3, 2),
            new GraphPlacement(MsrResearchNodeId.NetworkT4,     3, 3),

            // Row 4: Track 4A - MSR-VE Hypervisor Firmware
            new GraphPlacement(MsrResearchNodeId.AutoDrs,            4, 0),
            new GraphPlacement(MsrResearchNodeId.SanDedupT2,         4, 1),
            new GraphPlacement(MsrResearchNodeId.SchedTuningT3,      4, 2),
            new GraphPlacement(MsrResearchNodeId.TunnelCompT4,       4, 3),

            // Row 5: Track 4B - Host-Level Storage HA Firmware (+ dashed Cross-Site DR ghost at Row 5, Col 3)
            new GraphPlacement(MsrResearchNodeId.ZfsReplicationT2,   5, 1),
            new GraphPlacement(MsrResearchNodeId.HaDistributedSanT3, 5, 2),
        };

        private static readonly string[] RowTitles =
        {
            "1. SILICON",
            "2. CHASSIS",
            "3A. SAN",
            "3B. FABRIC",
            "4A. HYPERVISOR",
            "4B. STORAGE HA"
        };

        private static readonly string[] RowSubtitles =
        {
            "CPU / GPU / RAM",
            "4U & Blades",
            "Enterprise SSD",
            "LAN & WAN",
            "Permanent ROI",
            "Replication & RF=2/3"
        };

        private static readonly string[] ColHeaders =
        {
            "T2 · ENTRY",
            "T2 · SPECIALIZED",
            "T3 · ENTERPRISE",
            "T4 · FLAGSHIP"
        };

        private readonly struct EndgameSpecTeaser
        {
            public readonly string Code;
            public readonly string ShortTitle;
            public readonly string FullTitle;
            public readonly string Tagline;
            public readonly string CardHardwareLine;
            public readonly string Device1;
            public readonly string Device2;
            public readonly string CoreLoop;
            public readonly string EngineeringChallenge;
            public readonly string PrereqHint;
            public readonly Vector4 Accent;

            public EndgameSpecTeaser(
                string code,
                string shortTitle,
                string fullTitle,
                string tagline,
                string cardHardwareLine,
                string device1,
                string device2,
                string coreLoop,
                string engineeringChallenge,
                string prereqHint,
                Vector4 accent)
            {
                Code = code;
                ShortTitle = shortTitle;
                FullTitle = fullTitle;
                Tagline = tagline;
                CardHardwareLine = cardHardwareLine;
                Device1 = device1;
                Device2 = device2;
                CoreLoop = coreLoop;
                EngineeringChallenge = engineeringChallenge;
                PrereqHint = prereqHint;
                Accent = accent;
            }
        }

        private static readonly EndgameSpecTeaser[] EndgameTeasers =
        {
            new EndgameSpecTeaser(
                "PATH 1",
                "Frontier LLM",
                "Frontier LLM Provider",
                "AI Tensor Clusters + Full-Stack Model Publishing",
                "4U Tensor · Optical SW",
                "4U AI Tensor Server + 8x Tensor Accelerator Cards (~2.5-3.5 kW heavy-cable heat sink)",
                "1U Optical Fabric Switch (ultra-high-bandwidth east-west gradient sync)",
                "Run a 6-stage solar-system AI pipeline: scrape off-world feeds, curate & tokenize shards, execute sustained 100% pre-training with live loss graphs, post-train, publish benchmarked Model Cards, and host live inference against competing rivals.",
                "Heavy-cable power delivery, high-pressure cooling loops, and multi-rack Optical Fabric sync.",
                "Planned Unlock: T4 Flagship Silicon + T4 Carrier Fabric",
                MsrImGuiStyle.GetTierVec(4)),

            new EndgameSpecTeaser(
                "PATH 2",
                "Crypto Coin",
                "Crypto Coin Network",
                "Bare-Metal ASIC Power-to-Credits Furnace",
                "2U ASIC · IC10 PDU",
                "2U ASIC Hash-Miner + Hot-Swap ASIC Hash-Boards (roaring blowers, ~100% heat soak)",
                "1U Smart IC10 PDU (exposes live 0-100% rack power-throttle pin for eclipse shedding)",
                "Convert surplus base electricity and cooling headroom directly into volatile solar-system coin as global difficulty climbs — hold reserves or liquidate on market spikes.",
                "Continuous bare-metal thermal dissipation paired with IC10 Smart PDU power automation.",
                "Planned Unlock: T4 Flagship Silicon + Industrial Power Grid",
                MsrImGuiStyle.AccentOrange),

            new EndgameSpecTeaser(
                "PATH 3",
                "Petabyte Vault",
                "Petabyte Archival Vault",
                "Extreme Cold-Storage Density & Zero Data Loss",
                "4U JBOD · Holo-Crystal",
                "4U 24-Bay JBOD Storage Array (3x density of a 2U Storage Server at minimal wattage/TB)",
                "Optical Holo-Crystal Archival Cartridges (250-500 TB whisper-quiet long-term media)",
                "Operate massive solar-system preservation vaults with automated integrity scrub cycles, redundant backup storage pools, and strict zero-outage power & live-pull guarantees.",
                "Multi-petabyte storage topology, backup redundancy overhead, and bulletproof uptime.",
                "Planned Unlock: T4 Enterprise SAN + SAN Deduplication",
                MsrImGuiStyle.StatusOk),

            new EndgameSpecTeaser(
                "PATH 4",
                "Blade Frontends",
                "Hyperscale Blade Frontends",
                "High-Concurrency Blade H2 Platform Halls",
                "1U Load Bal · Blade M1",
                "1U Hardware Load Balancer (distributes massive concurrent traffic across Blade halls)",
                "Blade M1 Shared Cache Blade (slides into 4U Enclosures to cut sibling Blade H2 p95 latency)",
                "Host your own solar-system web, commerce, and colony platforms on dense 4U Blade H2 (2C/16R) halls — grow active users through ultra-low p95 latency and ride DAY/NIGHT surges.",
                "Enclosure-wide cache placement, load-balanced multi-rack Blade halls, and sub-15 ms p95 latency.",
                "Planned Unlock: Heavy Blade H2 (T3) + Low-Jitter Kernel",
                MsrImGuiStyle.AccentCyan)
        };

        private MsrResearchNodeId _selectedNodeId = MsrResearchNodeId.None;
        private int _selectedTeaserIndex = -1;
        private MsrResearchFundingTier _pendingFundingTier = MsrResearchFundingTier.Standard;
        private bool _expandSweepVms;
        private MsrInlineConfirmState _confirmCancel;
        private readonly List<MsrHypervisorEngine.MsrRdVmEntry> _nodeVmsBuf = new List<MsrHypervisorEngine.MsrRdVmEntry>(16);
        private readonly List<MsrHypervisorEngine.MsrRdVmEntry> _sweepVmsBuf = new List<MsrHypervisorEngine.MsrRdVmEntry>(32);
        private readonly HashSet<long> _sweepHostsBuf = new HashSet<long>();
        private readonly List<MsrChecklistRow> _readinessRows = new List<MsrChecklistRow>(8);
        private readonly List<MsrResearchNode> _activeBuf = new List<MsrResearchNode>(2);
        private readonly List<MsrZpoolOptionInfo> _zpoolScratch = new List<MsrZpoolOptionInfo>(8);

        public void Reset()
        {
            _selectedNodeId = MsrResearchNodeId.None;
            _selectedTeaserIndex = -1;
            _pendingFundingTier = MsrResearchFundingTier.Standard;
            _expandSweepVms = false;
            _confirmCancel.Clear();
        }

        public void Draw(MsrConsoleContext ctx, ref MsrTimedBanner feedback)
        {
            _confirmCancel.TickExpiry();
            EnsureValidSelection();

            MsrResearchNode selected = MsrResearchEngine.GetNode(_selectedNodeId) ?? MsrResearchEngine.GetNode(MsrResearchNodeId.SiliconCpuT2);
            if (selected != null && selected.Phase != MsrResearchPhase.Idle)
                _pendingFundingTier = selected.FundingTier;

            float availW = ImGui.GetContentRegionAvail().x;
            float availH = ImGui.GetContentRegionAvail().y;

            if (availW >= 900f)
            {
                float leftW = Mathf.Floor(availW * 0.63f);

                if (ImGui.BeginChild("##RdTreeGraphPane", new Vector2(leftW, 0f), true, ImGuiWindowFlags.HorizontalScrollbar))
                {
                    try
                    {
                        DrawHorizontalTechTreeCanvas(ctx, selected);
                    }
                    finally
                    {
                        ImGui.EndChild();
                    }
                }
                else
                {
                    ImGui.EndChild();
                }

                ImGui.SameLine();

                if (ImGui.BeginChild("##RdTreeInspectorPane", Vector2.zero, true))
                {
                    try
                    {
                        if (_selectedTeaserIndex >= 0 && _selectedTeaserIndex < EndgameTeasers.Length)
                            DrawEndgameTeaserInspector(_selectedTeaserIndex);
                        else
                            DrawLabInspectorDrawer(ctx, selected, ref feedback);
                    }
                    finally
                    {
                        ImGui.EndChild();
                    }
                }
                else
                {
                    ImGui.EndChild();
                }
            }
            else
            {
                // Narrow screen fallback: stacked graph above + inspector below
                float graphH = Mathf.Max(340f, Mathf.Floor(availH * 0.48f));
                if (ImGui.BeginChild("##RdTreeGraphPane", new Vector2(0f, graphH), true, ImGuiWindowFlags.HorizontalScrollbar))
                {
                    try
                    {
                        DrawHorizontalTechTreeCanvas(ctx, selected);
                    }
                    finally
                    {
                        ImGui.EndChild();
                    }
                }
                else
                {
                    ImGui.EndChild();
                }

                ImGui.Spacing();

                if (ImGui.BeginChild("##RdTreeInspectorPane", Vector2.zero, true))
                {
                    try
                    {
                        if (_selectedTeaserIndex >= 0 && _selectedTeaserIndex < EndgameTeasers.Length)
                            DrawEndgameTeaserInspector(_selectedTeaserIndex);
                        else
                            DrawLabInspectorDrawer(ctx, selected, ref feedback);
                    }
                    finally
                    {
                        ImGui.EndChild();
                    }
                }
                else
                {
                    ImGui.EndChild();
                }
            }
        }

        private void EnsureValidSelection()
        {
            if (_selectedNodeId != MsrResearchNodeId.None && MsrResearchEngine.GetNode(_selectedNodeId) != null)
                return;

            MsrResearchNode active = MsrResearchEngine.GetActiveNode();
            if (active != null)
            {
                _selectedNodeId = active.Id;
                return;
            }

            for (int i = 0; i < MsrResearchEngine.Nodes.Length; i++)
            {
                if (!MsrResearchEngine.Nodes[i].Unlocked && MsrResearchEngine.Nodes[i].Phase != MsrResearchPhase.Idle)
                {
                    _selectedNodeId = MsrResearchEngine.Nodes[i].Id;
                    return;
                }
            }

            for (int i = 0; i < MsrResearchEngine.Nodes.Length; i++)
            {
                if (!MsrResearchEngine.Nodes[i].Unlocked && MsrResearchEngine.CanStartNode(MsrResearchEngine.Nodes[i].Id, out _))
                {
                    _selectedNodeId = MsrResearchEngine.Nodes[i].Id;
                    return;
                }
            }

            _selectedNodeId = MsrResearchNodeId.SiliconCpuT2;
        }

        private void DrawHorizontalTechTreeCanvas(MsrConsoleContext ctx, MsrResearchNode selected)
        {
            MsrImGuiWidgets.SectionHeader(
                "4-TRACK HARDWARE & FIRMWARE TECH TREE",
                MsrResearchEngine.HasParallelLabSlot ? "2 Concurrent Labs Unlocked (HW + SW)" : "1 Active Lab Slot · Low-Jitter Kernel unlocks 2nd",
                MsrImGuiStyle.AccentOrange);
            ImGui.Spacing();

            Vector2 origin = ImGui.GetCursorScreenPos();
            ImDrawListPtr dl = ImGui.GetWindowDrawList();
            float lineH = MsrImGuiWidgets.LineHeight;

            float headerH = Mathf.Ceil(lineH + 10f);
            float laneLblH = Mathf.Ceil(lineH + 4f);
            const float colGap = 20f;
            const float rowGap = 16f;
            const float padSide = 6f;
            const float padBottom = 14f;

            float availW = ImGui.GetContentRegionAvail().x;
            float measuredMinW = ImGui.CalcTextSize("800M · 88.0k Cr").x + 24f;
            for (int c = 0; c < ColHeaders.Length; c++)
                measuredMinW = Mathf.Max(measuredMinW, ImGui.CalcTextSize(ColHeaders[c]).x + 18f);
            float minCardW = Mathf.Max(200f, Mathf.Ceil(measuredMinW));

            float fitCardW = Mathf.Floor((availW - padSide * 2f - 3f * colGap) / 4f);
            float cardW = Mathf.Max(minCardW, Mathf.Min(340f, fitCardW));
            float cardH = Mathf.Max(98f, Mathf.Ceil(8f + (lineH + 4f) + 6f + lineH + 8f + 5f + 8f + lineH + 8f));
            float rowPitch = laneLblH + cardH + rowGap;

            float gridStartX = origin.x + padSide;
            float gridTopY = origin.y + headerH + 6f;

            float teaserGapTop = Mathf.Ceil(lineH + 16f);
            float teaserH = Mathf.Max(82f, Mathf.Ceil(8f + (lineH + 4f) + 6f + lineH + 6f + lineH + 10f));
            float mainRowsEndY = gridTopY + RowTitles.Length * rowPitch - rowGap;
            float teaserY = mainRowsEndY + teaserGapTop;

            float canvasW = padSide * 2f + 4f * cardW + 3f * colGap;
            float canvasH = (teaserY - origin.y) + teaserH + padBottom;

            // Column header cap bars & subtle vertical tier lanes (spanning the 5 active tech tracks)
            for (int c = 0; c < 4; c++)
            {
                float cx = gridStartX + c * (cardW + colGap);
                Vector4 tCol = MsrImGuiStyle.GetTierVec(c <= 1 ? 2 : (c == 2 ? 3 : 4));
                dl.AddRectFilled(
                    new Vector2(cx - 4f, origin.y),
                    new Vector2(cx + cardW + 4f, origin.y + headerH),
                    MsrImGuiStyle.WithAlpha(tCol, 0.11f), 5f);
                dl.AddRectFilled(
                    new Vector2(cx - 4f, origin.y + headerH),
                    new Vector2(cx + cardW + 4f, mainRowsEndY + 4f),
                    MsrImGuiStyle.WithAlpha(tCol, 0.030f), 5f);
                float capTextY = origin.y + Mathf.Floor((headerH - lineH) * 0.5f);
                dl.AddText(
                    new Vector2(cx + 6f, capTextY),
                    MsrImGuiStyle.ToU32(tCol),
                    MsrImGuiWidgets.TruncateToWidth(ColHeaders[c], cardW - 10f));
            }

            // Pass 1: Draw Prerequisite Connector Pipes UNDER track headers & node cards
            for (int i = 0; i < GraphNodes.Length; i++)
            {
                GraphPlacement dst = GraphNodes[i];
                MsrResearchNode dstNode = MsrResearchEngine.GetNode(dst.Id);
                if (dstNode == null) continue;

                DrawPrereqPipe(dl, gridStartX, gridTopY, laneLblH, cardW, cardH, colGap, rowPitch, rowGap, dstNode.Prerequisite, dst, isSecondary: false);
                if (dstNode.Prerequisite2 != MsrResearchNodeId.None)
                    DrawPrereqPipe(dl, gridStartX, gridTopY, laneLblH, cardW, cardH, colGap, rowPitch, rowGap, dstNode.Prerequisite2, dst, isSecondary: true);
            }

            // Inline horizontal track lane headers (0 horizontal overhead so all 4 columns fit on 1080p!)
            for (int r = 0; r < RowTitles.Length; r++)
            {
                float rowY = gridTopY + r * rowPitch;
                Vector4 laneCol = GetRowAccent(r);
                string titleTxt = RowTitles[r];
                // Keep Row 1 label compact so Col 0's vertical pipe (Silicon -> Chassis) passes cleanly to its right!
                string subTxt = r == 1 ? string.Empty : (" · " + RowSubtitles[r]);
                float titleW = ImGui.CalcTextSize(titleTxt).x;
                float subW = subTxt.Length > 0 ? ImGui.CalcTextSize(subTxt).x : 0f;
                float chipEndX = gridStartX + 10f + titleW + subW + 8f;

                // Subtle opaque backing behind the label chip so any cross-row vertical pipe routes cleanly under it.
                dl.AddRectFilled(
                    new Vector2(gridStartX - 2f, rowY - 1f),
                    new Vector2(chipEndX, rowY + lineH + 1f),
                    MsrImGuiStyle.WithAlpha(MsrImGuiStyle.ChildBg, 0.94f), 4f);
                dl.AddRectFilled(
                    new Vector2(gridStartX, rowY + 3f),
                    new Vector2(gridStartX + 4f, rowY + lineH - 2f),
                    MsrImGuiStyle.ToU32(laneCol), 2f);
                dl.AddText(new Vector2(gridStartX + 10f, rowY), MsrImGuiStyle.ToU32(laneCol), titleTxt);
                if (subTxt.Length > 0)
                    dl.AddText(new Vector2(gridStartX + 10f + titleW, rowY), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextMuted), subTxt);

                float ruleX0 = chipEndX + 4f;
                float ruleX1 = gridStartX + 4f * cardW + 3f * colGap;
                if (ruleX1 > ruleX0 + 12f)
                {
                    float ruleY = rowY + Mathf.Floor(lineH * 0.5f);
                    dl.AddLine(
                        new Vector2(ruleX0, ruleY),
                        new Vector2(ruleX1, ruleY),
                        MsrImGuiStyle.WithAlpha(laneCol, 0.26f), 1f);
                }
            }

            // Pass 2: Draw Interactive Node Cards
            for (int i = 0; i < GraphNodes.Length; i++)
            {
                GraphPlacement pl = GraphNodes[i];
                MsrResearchNode node = MsrResearchEngine.GetNode(pl.Id);
                if (node == null) continue;

                Vector2 cardPos = GetCardPos(gridStartX, gridTopY, laneLblH, cardW, colGap, rowPitch, pl.Row, pl.Col);
                DrawNodeCard(dl, node, cardPos, new Vector2(cardW, cardH), _selectedTeaserIndex < 0 && selected != null && selected.Id == node.Id);
            }

            // Dashed Ghost Box for T4+ Chassis Reserved (Row 1, Col 3)
            Vector2 ghostPos = GetCardPos(gridStartX, gridTopY, laneLblH, cardW, colGap, rowPitch, 1, 3);
            DrawReservedGhostCard(dl, ghostPos, new Vector2(cardW, cardH));

            // Dashed Ghost Box for Future Cross-Site Tunnel DR Replication (Row 5, Col 3)
            Vector2 drGhostPos = GetCardPos(gridStartX, gridTopY, laneLblH, cardW, colGap, rowPitch, 5, 3);
            DrawCrossSiteDrGhostCard(dl, drGhostPos, new Vector2(cardW, cardH));

            // Pass 3: Upcoming Endgame Specialization Paths Teaser Track (Row 5)
            DrawEndgameTeaserTrack(dl, gridStartX, teaserY, cardW, teaserH, colGap, canvasW);

            // Reserve full scrolling canvas bounds for Dear ImGui cleanly
            ImGui.SetCursorScreenPos(new Vector2(origin.x, origin.y + canvasH));
            ImGui.Dummy(new Vector2(canvasW, 2f));
        }

        private static Vector2 GetCardPos(
            float gridStartX, float gridTopY, float laneLblH, float cardW, float colGap, float rowPitch, int row, int col)
        {
            return new Vector2(
                gridStartX + col * (cardW + colGap),
                gridTopY + row * rowPitch + laneLblH);
        }

        private static bool TryFindGraphPlacement(MsrResearchNodeId id, out GraphPlacement found)
        {
            for (int i = 0; i < GraphNodes.Length; i++)
            {
                if (GraphNodes[i].Id == id)
                {
                    found = GraphNodes[i];
                    return true;
                }
            }
            found = default;
            return false;
        }

        private static void DrawPrereqPipe(
            ImDrawListPtr dl,
            float gridStartX, float gridTopY, float laneLblH, float cardW, float cardH, float colGap, float rowPitch, float rowGap,
            MsrResearchNodeId srcId,
            GraphPlacement dst,
            bool isSecondary)
        {
            if (srcId == MsrResearchNodeId.None || !TryFindGraphPlacement(srcId, out GraphPlacement src))
                return;

            MsrResearchNode srcNode = MsrResearchEngine.GetNode(srcId);
            MsrResearchNode dstNode = MsrResearchEngine.GetNode(dst.Id);
            bool satisfied = srcNode != null && srcNode.Unlocked;
            bool dstActive = dstNode != null && (MsrResearchEngine.IsNodeActive(dstNode.Id) || dstNode.Unlocked);

            Vector4 pipeVec = satisfied
                ? (dstActive ? MsrImGuiStyle.StatusOk : MsrImGuiStyle.AccentCyan)
                : MsrImGuiStyle.Border;
            float alpha = satisfied ? (dstActive ? 0.92f : 0.78f) : 0.55f;
            float thickness = satisfied ? 2.4f : 1.6f;
            uint col = MsrImGuiStyle.WithAlpha(pipeVec, alpha);

            Vector2 sPos = GetCardPos(gridStartX, gridTopY, laneLblH, cardW, colGap, rowPitch, src.Row, src.Col);
            Vector2 dPos = GetCardPos(gridStartX, gridTopY, laneLblH, cardW, colGap, rowPitch, dst.Row, dst.Col);

            // Case A: Vertical cross-track pipe in same column
            //   - Adjacent rows (SiliconCpuT2 -> BladesT2, SiliconGpuT2 -> BladeGpuT2, SiliconT3 -> BladeHeavyT3,
            //     SanDedupT2 -> ZfsReplicationT2): clean straight drop.
            //   - Multi-row skip (e.g. StorageT3 -> HaDistributedSanT3): route around intermediate cards via
            //     the inter-column gutter so the pipe never cuts through NetworkT3 / SchedTuningT3.
            if (src.Col == dst.Col && src.Row < dst.Row)
            {
                if (dst.Row - src.Row > 1)
                {
                    bool routeLeft = src.Col > 0;
                    float gutterX = routeLeft
                        ? (sPos.x - colGap * 0.34f)
                        : (sPos.x + cardW + colGap * 0.34f);
                    float exitX = routeLeft ? (sPos.x + cardW * 0.14f) : (sPos.x + cardW * 0.86f);
                    float dropY = sPos.y + cardH + rowGap * 0.45f;
                    float enterY = dPos.y + cardH * 0.28f;
                    float enterX = routeLeft ? dPos.x : (dPos.x + cardW);

                    Vector2 p0 = new Vector2(exitX, sPos.y + cardH);
                    Vector2 p1 = new Vector2(exitX, dropY);
                    Vector2 p2 = new Vector2(gutterX, dropY);
                    Vector2 p3 = new Vector2(gutterX, enterY);
                    Vector2 p4 = new Vector2(enterX, enterY);

                    dl.AddCircleFilled(p0, 2.6f, col, 8);
                    dl.AddLine(p0, p1, col, thickness);
                    dl.AddLine(p1, p2, col, thickness);
                    dl.AddLine(p2, p3, col, thickness);
                    dl.AddLine(p3, p4, col, thickness);
                    if (routeLeft)
                        DrawArrowHeadRight(dl, p4, col);
                    else
                        dl.AddTriangleFilled(p4, new Vector2(p4.x + 6f, p4.y - 3.5f), new Vector2(p4.x + 6f, p4.y + 3.5f), col);
                    return;
                }

                float vx = sPos.x + cardW * (src.Col == 0 ? 0.80f : 0.50f);
                Vector2 a = new Vector2(vx, sPos.y + cardH);
                Vector2 b = new Vector2(vx, dPos.y);
                dl.AddCircleFilled(a, 2.6f, col, 8);
                dl.AddLine(a, b, col, thickness);
                DrawArrowHeadDown(dl, b, col);
                return;
            }

            // Case B: Horizontal same-row pipe (direct or skipping intermediate empty column)
            if (src.Row == dst.Row && src.Col < dst.Col)
            {
                // BladesT2 -> BladeHeavyT3 crosses behind BladeGpuT2 unless routed cleanly along lower card gutter!
                if (src.Row == 1 && dst.Col - src.Col > 1)
                {
                    Vector2 p0 = new Vector2(sPos.x + cardW * 0.72f, sPos.y + cardH);
                    float gutterY = sPos.y + cardH + rowGap * 0.50f;
                    Vector2 p1 = new Vector2(p0.x, gutterY);
                    Vector2 p2 = new Vector2(dPos.x + cardW * 0.25f, gutterY);
                    Vector2 p3 = new Vector2(p2.x, dPos.y + cardH);
                    dl.AddCircleFilled(p0, 2.6f, col, 8);
                    dl.AddLine(p0, p1, col, thickness);
                    dl.AddLine(p1, p2, col, thickness);
                    dl.AddLine(p2, p3, col, thickness);
                    DrawArrowHeadUp(dl, p3, col);
                    return;
                }

                float yOffset = isSecondary ? cardH * 0.62f : cardH * 0.50f;
                Vector2 start = new Vector2(sPos.x + cardW, sPos.y + yOffset);
                Vector2 end = new Vector2(dPos.x, dPos.y + yOffset);
                dl.AddCircleFilled(start, 2.6f, col, 8);
                dl.AddLine(start, end, col, thickness);
                DrawArrowHeadRight(dl, end, col);
                return;
            }

            // General stepped orthogonal pipe (e.g. StorageT2 -> ZfsReplicationT2):
            // Offset vertical exit cleanly away from the 0.50f same-row horizontal trunk.
            float exitYFrac = dst.Row > src.Row ? 0.78f : (dst.Row < src.Row ? 0.22f : 0.50f);
            float midX = dst.Col == src.Col + 1
                ? (sPos.x + cardW + colGap * 0.42f)
                : ((sPos.x + cardW + dPos.x) * 0.5f);
            Vector2 q0 = new Vector2(sPos.x + cardW, sPos.y + cardH * exitYFrac);
            Vector2 q1 = new Vector2(midX, q0.y);
            Vector2 q2 = new Vector2(midX, dPos.y + cardH * 0.5f);
            Vector2 q3 = new Vector2(dPos.x, q2.y);
            dl.AddCircleFilled(q0, 2.6f, col, 8);
            dl.AddLine(q0, q1, col, thickness);
            dl.AddLine(q1, q2, col, thickness);
            dl.AddLine(q2, q3, col, thickness);
            DrawArrowHeadRight(dl, q3, col);
        }

        private static void DrawArrowHeadRight(ImDrawListPtr dl, Vector2 tip, uint col)
        {
            dl.AddTriangleFilled(
                tip,
                new Vector2(tip.x - 6f, tip.y - 3.5f),
                new Vector2(tip.x - 6f, tip.y + 3.5f),
                col);
        }

        private static void DrawArrowHeadDown(ImDrawListPtr dl, Vector2 tip, uint col)
        {
            dl.AddTriangleFilled(
                tip,
                new Vector2(tip.x - 3.5f, tip.y - 6f),
                new Vector2(tip.x + 3.5f, tip.y - 6f),
                col);
        }

        private static void DrawArrowHeadUp(ImDrawListPtr dl, Vector2 tip, uint col)
        {
            dl.AddTriangleFilled(
                tip,
                new Vector2(tip.x - 3.5f, tip.y + 6f),
                new Vector2(tip.x + 3.5f, tip.y + 6f),
                col);
        }

        private void DrawNodeCard(ImDrawListPtr dl, MsrResearchNode node, Vector2 pos, Vector2 size, bool isSelected)
        {
            ImGui.SetCursorScreenPos(pos);
            bool clicked = ImGui.InvisibleButton($"##RdGraphCard_{(int)node.Id}", size);
            bool hovered = ImGui.IsItemHovered();

            if (clicked)
            {
                if (_selectedNodeId != node.Id)
                    _expandSweepVms = false;
                _selectedNodeId = node.Id;
                _selectedTeaserIndex = -1;
                _confirmCancel.Clear();
                if (node.Phase != MsrResearchPhase.Idle)
                    _pendingFundingTier = node.FundingTier;
            }

            MsrResearchProgressView.GetNodeStatus(
                node, out _, out _, out Vector4 stAccent, out bool isActive, out bool isVerifying,
                out bool isPaused, out bool canStart, out string lockReason);

            bool isDimmedLocked = !canStart && !isActive && !isPaused && !isVerifying && !node.Unlocked;
            Vector4 bg = isSelected ? MsrImGuiStyle.CardSelectedBg
                       : hovered ? MsrImGuiStyle.CardHoverBg
                       : isDimmedLocked ? MsrImGuiStyle.ChildBg
                       : MsrImGuiStyle.CardBg;
            Vector4 brd = isSelected ? MsrImGuiStyle.AccentOrange
                        : isActive ? stAccent
                        : node.Unlocked ? MsrImGuiStyle.StatusOk
                        : hovered ? MsrImGuiStyle.AccentCyan
                        : MsrImGuiStyle.BorderSubtle;

            Vector2 max = pos + size;
            if (isSelected)
            {
                dl.AddRect(
                    pos - new Vector2(2f, 2f),
                    max + new Vector2(2f, 2f),
                    MsrImGuiStyle.WithAlpha(MsrImGuiStyle.AccentOrange, 0.35f), 7f, 1.5f);
            }
            dl.AddRectFilled(pos, max, MsrImGuiStyle.ToU32(bg), 6f);
            dl.AddRect(pos, max, MsrImGuiStyle.ToU32(brd), 6f, isSelected || isActive ? 2.0f : 1.0f);

            // Left stripe (accent by state)
            dl.AddRectFilled(
                new Vector2(pos.x + 1f, pos.y + 6f),
                new Vector2(pos.x + 5f, max.y - 6f),
                MsrImGuiStyle.ToU32(stAccent), 2f);

            float x = pos.x + 11f;
            float y = pos.y + 8f;
            float innerW = size.x - 19f;
            float lineH = MsrImGuiWidgets.LineHeight;

            // Top Row: Tier / Type badge + mini-pill State tag
            string tierTxt = node.IsSoftwareNode ? $"FW T{node.TargetTier}" : $"T{node.TargetTier}";
            Vector4 tierCol = node.IsSoftwareNode ? MsrImGuiStyle.AccentCyan : MsrImGuiStyle.GetTierVec(node.TargetTier);
            dl.AddText(new Vector2(x, y + 1f), MsrImGuiStyle.ToU32(tierCol), tierTxt);

            string tagTxt = node.Unlocked ? "CERTIFIED"
                          : isVerifying ? $"LAB {node.VerifyFraction * 100f:F0}%"
                          : isActive ? (node.IsStorageStalled ? "SAN FULL" : $"{node.OverallFraction * 100f:F0}%")
                          : isPaused ? $"PAUSED {node.OverallFraction * 100f:F0}%"
                          : canStart ? "READY"
                          : "LOCKED";
            Vector2 tagSize = ImGui.CalcTextSize(tagTxt);
            const float pillPadX = 6f;
            float pillW = tagSize.x + pillPadX * 2f;
            float pillH = lineH + 4f;
            Vector2 pillMin = new Vector2(pos.x + size.x - pillW - 8f, y - 1f);
            Vector2 pillMax = pillMin + new Vector2(pillW, pillH);
            dl.AddRectFilled(pillMin, pillMax, MsrImGuiStyle.WithAlpha(stAccent, 0.16f), 3f);
            dl.AddRect(pillMin, pillMax, MsrImGuiStyle.WithAlpha(stAccent, 0.50f), 3f, 1f);
            dl.AddText(new Vector2(pillMin.x + pillPadX, pillMin.y + 2f), MsrImGuiStyle.ToU32(stAccent), tagTxt);
            y += lineH + 10f;

            // Short title (Bold for unlocked/ready/active cards, clipped cleanly to card width)
            string label = MsrImGuiWidgets.TruncateToWidth(node.ShortLabel, innerW);
            bool boldTitle = canStart || isActive || isPaused || isVerifying || node.Unlocked || isSelected;
            Vector4 titleCol = boldTitle ? MsrImGuiStyle.TextPrimary : MsrImGuiStyle.TextSecondary;
            if (boldTitle && MsrImGuiFonts.TryGetFont(MsrFontKind.Bold, label, out ImFontPtr boldFont, out float boldPx))
                dl.AddText(boldFont, boldPx, new Vector2(x, y), MsrImGuiStyle.ToU32(titleCol), label);
            else
                dl.AddText(new Vector2(x, y), MsrImGuiStyle.ToU32(titleCol), label);
            y += lineH + 8f;

            // Progress Bar inside Card
            const float barH = 5f;
            float frac = node.Unlocked ? 1f : node.OverallFraction;
            dl.AddRectFilled(
                new Vector2(x, y),
                new Vector2(x + innerW, y + barH),
                MsrImGuiStyle.WithAlpha(MsrImGuiStyle.Border, 0.35f), 2.5f);
            if (frac > 0.005f)
            {
                dl.AddRectFilled(
                    new Vector2(x, y),
                    new Vector2(x + Mathf.Max(5f, innerW * Mathf.Clamp01(frac)), y + barH),
                    MsrImGuiStyle.ToU32(stAccent), 2.5f);
            }
            else if (canStart)
            {
                dl.AddRectFilled(
                    new Vector2(x, y),
                    new Vector2(x + 18f, y + barH),
                    MsrImGuiStyle.WithAlpha(stAccent, 0.45f), 2.5f);
            }
            y += barH + 8f;

            // Footer: Live Fleet / RP or compact RP + Seed Grant (never truncated mid-number)
            int grantCr = node.PaidGrantCredits > 0
                ? node.PaidGrantCredits
                : MsrResearchEngine.ComputeGrantCost(node, _pendingFundingTier);
            string footTxt;
            Vector4 footCol;
            if (isActive && node.Phase == MsrResearchPhase.Computing && node.LiveRpPerSec > 0.01f)
            {
                footTxt = $"{node.CoreFleetRunning + node.SweepWorkerCount} VM · {node.LiveRpPerSec * MsrDifficultyProfile.EffectiveResearchSpeedMult:F0} RP/s";
                footCol = MsrImGuiStyle.AccentCyan;
            }
            else if (node.Unlocked)
            {
                footTxt = node.IsSoftwareNode ? "Firmware Active" : "Blueprints Live";
                footCol = MsrImGuiStyle.StatusOk;
            }
            else
            {
                string rpShort = FormatCompactRp(node.RequiredRp);
                footTxt = grantCr > 0 ? $"{rpShort} · {grantCr:N0} Cr" : $"{rpShort} · Free";
                if (grantCr > 0 && ImGui.CalcTextSize(footTxt).x > innerW)
                    footTxt = $"{rpShort} · {FormatCompactGrant(grantCr)}";
                footCol = canStart || isPaused ? MsrImGuiStyle.TextSecondary : MsrImGuiStyle.TextMuted;
            }
            dl.AddText(new Vector2(x, y), MsrImGuiStyle.ToU32(footCol), MsrImGuiWidgets.TruncateToWidth(footTxt, innerW));

            if (hovered)
            {
                MsrImGuiWidgets.SetHoverHint(
                    $"{node.Title}: {node.UnlocksSummary}",
                    node.Unlocked || isActive ? MsrHintTone.Metric : MsrHintTone.Info,
                    tierTxt);
            }
        }

        private static string FormatCompactRp(double rp)
        {
            if (rp >= 1_000_000_000.0)
                return $"{rp / 1_000_000_000.0:0.##}B";
            if (rp >= 1_000_000.0)
                return $"{rp / 1_000_000.0:0.#}M";
            if (rp >= 1_000.0)
                return $"{rp / 1_000.0:0.#}k";
            return $"{rp:0}";
        }

        private static string FormatCompactGrant(int cr)
        {
            if (cr >= 10_000)
                return $"{cr / 1000f:0.#}k Cr";
            return $"{cr:N0} Cr";
        }

        private void DrawReservedGhostCard(ImDrawListPtr dl, Vector2 pos, Vector2 size)
        {
            ImGui.SetCursorScreenPos(pos);
            bool clicked = ImGui.InvisibleButton("##RdT4ChassisGhost", size);
            bool hovered = ImGui.IsItemHovered();
            if (clicked)
                _selectedTeaserIndex = 0;
            if (hovered)
                MsrImGuiWidgets.SetHoverHint("Post-T4 Endgame Chassis (4U Tensor, 2U ASIC, 4U JBOD, Blade M1) — click to preview Specialization Paths below.", MsrHintTone.Info, "ENDGAME");

            Vector2 max = pos + size;
            dl.AddRectFilled(pos, max, MsrImGuiStyle.WithAlpha(hovered ? MsrImGuiStyle.CardHoverBg : MsrImGuiStyle.ChildBg, hovered ? 0.60f : 0.35f), 6f);
            DrawDashedRect(dl, pos, max, MsrImGuiStyle.WithAlpha(hovered ? MsrImGuiStyle.GetTierVec(4) : MsrImGuiStyle.TextMuted, hovered ? 0.78f : 0.45f), 7f, 5f, 1.2f);

            float lineH = MsrImGuiWidgets.LineHeight;
            float maxTextW = size.x - 20f;
            float blockH = lineH * 3f + 12f;
            float y = pos.y + Mathf.Max(10f, (size.y - blockH) * 0.5f);

            string l1 = MsrImGuiWidgets.TruncateToWidth("T4+ CHASSIS", maxTextW);
            string l2 = MsrImGuiWidgets.TruncateToWidth("Endgame Enclosures", maxTextW);
            string l3 = MsrImGuiWidgets.TruncateToWidth("(Preview Below)", maxTextW);

            dl.AddText(new Vector2(pos.x + (size.x - ImGui.CalcTextSize(l1).x) * 0.5f, y), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextMuted), l1);
            dl.AddText(new Vector2(pos.x + (size.x - ImGui.CalcTextSize(l2).x) * 0.5f, y + lineH + 5f), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextSecondary), l2);
            dl.AddText(new Vector2(pos.x + (size.x - ImGui.CalcTextSize(l3).x) * 0.5f, y + lineH * 2f + 11f), MsrImGuiStyle.WithAlpha(MsrImGuiStyle.GetTierVec(4), 0.85f), l3);
        }

        private void DrawCrossSiteDrGhostCard(ImDrawListPtr dl, Vector2 pos, Vector2 size)
        {
            ImGui.SetCursorScreenPos(pos);
            ImGui.InvisibleButton("##RdT4CrossSiteDrGhost", size);
            bool hovered = ImGui.IsItemHovered();
            if (hovered)
                MsrImGuiWidgets.SetHoverHint("Planned T4 Firmware: Cross-Site Firewall Tunnel DR Replication — replicate zpools asynchronously across remote Sites.", MsrHintTone.Info, "COMING SOON");

            Vector2 max = pos + size;
            dl.AddRectFilled(pos, max, MsrImGuiStyle.WithAlpha(hovered ? MsrImGuiStyle.CardHoverBg : MsrImGuiStyle.ChildBg, hovered ? 0.60f : 0.35f), 6f);
            DrawDashedRect(dl, pos, max, MsrImGuiStyle.WithAlpha(hovered ? MsrImGuiStyle.AccentCyan : MsrImGuiStyle.TextMuted, hovered ? 0.78f : 0.45f), 7f, 5f, 1.2f);

            float lineH = MsrImGuiWidgets.LineHeight;
            float maxTextW = size.x - 20f;
            float blockH = lineH * 3f + 12f;
            float y = pos.y + Mathf.Max(10f, (size.y - blockH) * 0.5f);

            string l1 = MsrImGuiWidgets.TruncateToWidth("FW T4 · PLANNED", maxTextW);
            string l2 = MsrImGuiWidgets.TruncateToWidth("Cross-Site Tunnel DR", maxTextW);
            string l3 = MsrImGuiWidgets.TruncateToWidth("(Future Expansion)", maxTextW);

            dl.AddText(new Vector2(pos.x + (size.x - ImGui.CalcTextSize(l1).x) * 0.5f, y), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextMuted), l1);
            dl.AddText(new Vector2(pos.x + (size.x - ImGui.CalcTextSize(l2).x) * 0.5f, y + lineH + 5f), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextSecondary), l2);
            dl.AddText(new Vector2(pos.x + (size.x - ImGui.CalcTextSize(l3).x) * 0.5f, y + lineH * 2f + 11f), MsrImGuiStyle.WithAlpha(MsrImGuiStyle.AccentCyan, 0.85f), l3);
        }

        private void DrawEndgameTeaserTrack(
            ImDrawListPtr dl,
            float gridStartX,
            float teaserY,
            float cardW,
            float teaserH,
            float colGap,
            float canvasW)
        {
            float lineH = MsrImGuiWidgets.LineHeight;
            Vector4 endgameAccent = MsrImGuiStyle.GetTierVec(4);

            // Inline horizontal section header cleanly above the teaser row (no 24px descender overlap!)
            float divY = teaserY - lineH - 6f;
            const string capTitle = "5. ENDGAME SPECIALIZATIONS";
            const string capSub = " · Coming Soon (click to preview)";
            float titleW = ImGui.CalcTextSize(capTitle).x;
            float subW = ImGui.CalcTextSize(capSub).x;
            dl.AddRectFilled(
                new Vector2(gridStartX, divY + 3f),
                new Vector2(gridStartX + 4f, divY + lineH - 2f),
                MsrImGuiStyle.ToU32(endgameAccent), 2f);
            dl.AddText(new Vector2(gridStartX + 10f, divY), MsrImGuiStyle.ToU32(endgameAccent), capTitle);
            dl.AddText(new Vector2(gridStartX + 10f + titleW, divY), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextMuted), capSub);

            float lineStartX = gridStartX + 10f + titleW + subW + 10f;
            float lineEndX = gridStartX + 4f * cardW + 3f * colGap;
            if (lineEndX > lineStartX + 16f)
            {
                DrawDashedSegment(
                    dl,
                    new Vector2(lineStartX, divY + lineH * 0.5f),
                    new Vector2(lineEndX, divY + lineH * 0.5f),
                    MsrImGuiStyle.WithAlpha(endgameAccent, 0.35f),
                    6f, 4f, 1f);
            }

            // 4 Interactive Dashed Specialization Teaser Cards aligned cleanly under Col 0..3
            for (int i = 0; i < EndgameTeasers.Length; i++)
            {
                EndgameSpecTeaser t = EndgameTeasers[i];
                Vector2 pos = new Vector2(gridStartX + i * (cardW + colGap), teaserY);
                Vector2 size = new Vector2(cardW, teaserH);
                Vector2 max = pos + size;

                ImGui.SetCursorScreenPos(pos);
                bool clicked = ImGui.InvisibleButton($"##RdEndgameSpec_{i}", size);
                bool hovered = ImGui.IsItemHovered();
                bool isSel = _selectedTeaserIndex == i;

                if (clicked)
                    _selectedTeaserIndex = isSel ? -1 : i;
                if (hovered)
                    MsrImGuiWidgets.SetHoverHint($"Upcoming Endgame Specialization: {t.FullTitle} ({t.CardHardwareLine}) — click to preview.", MsrHintTone.Info, "COMING SOON");

                Vector4 bg = isSel ? MsrImGuiStyle.CardSelectedBg
                           : hovered ? MsrImGuiStyle.CardHoverBg
                           : new Vector4(MsrImGuiStyle.ChildBg.x, MsrImGuiStyle.ChildBg.y, MsrImGuiStyle.ChildBg.z, 0.84f);
                dl.AddRectFilled(pos, max, MsrImGuiStyle.ToU32(bg), 6f);
                if (isSel)
                {
                    dl.AddRect(pos - new Vector2(2f, 2f), max + new Vector2(2f, 2f), MsrImGuiStyle.WithAlpha(t.Accent, 0.35f), 7f, 1.5f);
                    dl.AddRect(pos, max, MsrImGuiStyle.ToU32(t.Accent), 6f, 2.0f);
                }
                else
                {
                    DrawDashedRect(dl, pos, max, MsrImGuiStyle.WithAlpha(hovered ? t.Accent : MsrImGuiStyle.Border, hovered ? 0.85f : 0.65f), 7f, 4f, 1.2f);
                }

                // Left accent stripe
                dl.AddRectFilled(
                    new Vector2(pos.x + 1f, pos.y + 6f),
                    new Vector2(pos.x + 5f, max.y - 6f),
                    MsrImGuiStyle.WithAlpha(t.Accent, isSel || hovered ? 1.0f : 0.72f), 2f);

                float x = pos.x + 11f;
                float y = pos.y + 8f;
                float innerW = size.x - 19f;

                // Row 1: Path code + SOON mini pill
                const string soonTxt = "SOON";
                float soonW = ImGui.CalcTextSize(soonTxt).x + 10f;
                float pillH = lineH + 2f;
                Vector2 pMin = new Vector2(max.x - 8f - soonW, y - 1f);
                Vector2 pMax = new Vector2(max.x - 8f, y - 1f + pillH);
                dl.AddRectFilled(pMin, pMax, MsrImGuiStyle.WithAlpha(t.Accent, 0.14f), 3f);
                dl.AddRect(pMin, pMax, MsrImGuiStyle.WithAlpha(t.Accent, 0.55f), 3f, 1f);
                dl.AddText(new Vector2(pMin.x + 5f, y), MsrImGuiStyle.ToU32(t.Accent), soonTxt);

                dl.AddText(new Vector2(x, y), MsrImGuiStyle.ToU32(t.Accent), MsrImGuiWidgets.TruncateToWidth(t.Code, Mathf.Max(30f, innerW - soonW - 6f)));
                y += lineH + 6f;

                // Row 2: Short Title (Bold)
                string fittedTitle = MsrImGuiWidgets.TruncateToWidth(t.ShortTitle, innerW);
                if (MsrImGuiFonts.TryGetFont(MsrFontKind.Bold, fittedTitle, out ImFontPtr boldFont, out float boldPx))
                    dl.AddText(boldFont, boldPx, new Vector2(x, y), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextPrimary), fittedTitle);
                else
                    dl.AddText(new Vector2(x, y), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextPrimary), fittedTitle);
                y += lineH + 6f;

                // Row 3: Signature Hardware Tease
                dl.AddText(new Vector2(x, y), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextMuted), MsrImGuiWidgets.TruncateToWidth(t.CardHardwareLine, innerW));
            }
        }

        private void DrawEndgameTeaserInspector(int index)
        {
            EndgameSpecTeaser t = EndgameTeasers[index];

            MsrImGuiWidgets.BadgedSectionHeader(
                $"ENDGAME SPECIALIZATION · {t.Code}",
                "Post-Tier 4 Self-Hosted Platform",
                "COMING SOON",
                t.Accent,
                null,
                t.Accent);
            ImGui.Spacing();

            if (MsrImGuiWidgets.Button("<- Back to Tech Tree Node##RdBackSpec", MsrImGuiStyle.ToneDark))
                _selectedTeaserIndex = -1;
            ImGui.Spacing();

            MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextPrimary, t.FullTitle);
            MsrImGuiWidgets.TextColored(t.Accent, t.Tagline);
            ImGui.Spacing();

            MsrImGuiWidgets.FramedCard(
                $"RdEndgamePreviewCard_{index}",
                MsrImGuiStyle.CardBg,
                t.Accent,
                t.Accent,
                4f,
                padR =>
                {
                    float w = Mathf.Max(160f, ImGui.GetContentRegionAvail().x - padR);
                    MsrImGuiWidgets.Badge("IN DEVELOPMENT", t.Accent);
                    ImGui.SameLine();
                    MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextSecondary, "Future Milestone G — Tab 7: Platforms", Mathf.Max(80f, w - 120f));
                    ImGui.Spacing();

                    ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + w);
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextPrimary, t.CoreLoop);
                    ImGui.PopTextWrapPos();
                    ImGui.Spacing();

                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, t.PrereqHint);
                });

            ImGui.Spacing();

            MsrImGuiWidgets.SectionHeader("SIGNATURE STATIONEERS HARDWARE (2 DEVICES)", "Planned unlocks for this path", t.Accent);
            ImGui.Spacing();

            MsrImGuiWidgets.FramedCard(
                $"RdEndgameDevicesCard_{index}",
                MsrImGuiStyle.CardBg,
                MsrImGuiStyle.Border,
                MsrImGuiStyle.AccentCyan,
                3.5f,
                padR =>
                {
                    float w = Mathf.Max(160f, ImGui.GetContentRegionAvail().x - padR);
                    ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + w);
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.AccentCyan, "1. " + t.Device1);
                    ImGui.Spacing();
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.AccentCyan, "2. " + t.Device2);
                    ImGui.PopTextWrapPos();
                });

            ImGui.Spacing();

            MsrImGuiWidgets.SectionHeader("ENGINEERING CHALLENGE", "What this wing tests in your base", MsrImGuiStyle.AccentOrange);
            ImGui.Spacing();

            float wrapW = Mathf.Max(160f, ImGui.GetContentRegionAvail().x - 8f);
            ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + wrapW);
            MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, t.EngineeringChallenge);
            ImGui.PopTextWrapPos();

            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();

            // Quick switcher pills for all 4 upcoming specializations
            MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "Preview other upcoming paths:");
            for (int i = 0; i < EndgameTeasers.Length; i++)
            {
                if (i > 0) ImGui.SameLine();
                if (MsrNav.FilterChip($"{EndgameTeasers[i].ShortTitle}##RdSpecSw_{i}", i == index))
                {
                    _selectedTeaserIndex = i;
                }
            }
        }

        private static void DrawDashedRect(ImDrawListPtr dl, Vector2 min, Vector2 max, uint col, float dashLen, float gapLen, float thickness)
        {
            DrawDashedSegment(dl, new Vector2(min.x + 4f, min.y), new Vector2(max.x - 4f, min.y), col, dashLen, gapLen, thickness);
            DrawDashedSegment(dl, new Vector2(min.x + 4f, max.y), new Vector2(max.x - 4f, max.y), col, dashLen, gapLen, thickness);
            DrawDashedSegment(dl, new Vector2(min.x, min.y + 4f), new Vector2(min.x, max.y - 4f), col, dashLen, gapLen, thickness);
            DrawDashedSegment(dl, new Vector2(max.x, min.y + 4f), new Vector2(max.x, max.y - 4f), col, dashLen, gapLen, thickness);
        }

        private static void DrawDashedSegment(ImDrawListPtr dl, Vector2 a, Vector2 b, uint col, float dashLen, float gapLen, float thickness)
        {
            Vector2 delta = b - a;
            float len = delta.magnitude;
            if (len < 1f) return;
            Vector2 dir = delta / len;
            float pos = 0f;
            while (pos < len)
            {
                float end = Mathf.Min(len, pos + dashLen);
                dl.AddLine(a + dir * pos, a + dir * end, col, thickness);
                pos += dashLen + gapLen;
            }
        }

        private void DrawLabInspectorDrawer(MsrConsoleContext ctx, MsrResearchNode node, ref MsrTimedBanner feedback)
        {
            if (node == null) return;

            float speedMult = MsrDifficultyProfile.EffectiveResearchSpeedMult;
            float nodeRpPerSec = (node.LiveRpPerSec > 0.001f ? node.LiveRpPerSec : MsrResearchEngine.TotalWorldRpPerSec) * speedMult;
            float totalRdPoolTb = MsrResearchEngine.TotalWorldRdFreeStorageTb;
            Vector4 branchCol = MsrResearchProgressView.GetBranchAccent(node.Branch);

            MsrResearchProgressView.GetNodeStatus(
                node,
                out string stBadge,
                out _,
                out Vector4 stCol,
                out bool isActive,
                out bool isVerifying,
                out bool isPaused,
                out bool canStart,
                out string lockReason);

            // 1. Header: Bold EntityTitle + smooth status pill + compact tag row (Branch, Tier, clickable Prereqs)
            MsrKit.EntityTitle(node.Title, stBadge, stCol);

            MsrKit.BeginTagRow();
            MsrKit.RowTag($"T{node.TargetTier} {(node.IsSoftwareNode ? "Firmware" : "Hardware")}",
                node.IsSoftwareNode ? MsrImGuiStyle.AccentCyan : MsrImGuiStyle.GetTierVec(node.TargetTier));
            MsrKit.RowTag(MsrResearchProgressView.GetBranchTitle(node.Branch), branchCol);
            DrawPrereqTags(node);
            MsrKit.EndTagRow();

            ImGui.Spacing();

            // Unlocks Callout + Fleet/Alloys properties (clean sibling of Trading Commissioning inspector)
            MsrKit.Callout(
                $"RdUnlock_{(int)node.Id}",
                node.Unlocked ? MsrTone.Ok : MsrTone.Info,
                node.IsSoftwareNode ? "Permanent Firmware ROI" : "Hardware Blueprints",
                node.UnlocksSummary);

            ImGui.Spacing();
            if (MsrKit.BeginProps($"##RdMetaProps_{(int)node.Id}", pairs: 1))
            {
                MsrKit.Prop("Lab Fleet", node.LabProfileSummary);
                if (!node.IsSoftwareNode)
                    MsrKit.Prop("Alloys", node.AlloyHint, MsrImGuiStyle.TextSecondary);
                MsrKit.EndProps();
            }
            ImGui.Spacing();

            // 2. Seed Grant Funding Tier & Action Controls Card
            MsrTimedBanner localFeedback = feedback;
            bool minLabOk = MsrResearchEngine.CheckHasMinimalLabOnline(out string minLabReason);

            MsrImGuiWidgets.FramedCard(
                $"RdActionCard_{(int)node.Id}",
                MsrImGuiStyle.CardBg,
                MsrImGuiStyle.Border,
                stCol,
                4f,
                padR =>
                {
                    if (node.Unlocked)
                    {
                        MsrImGuiWidgets.Badge("CERTIFIED & ACTIVE", MsrImGuiStyle.StatusOk);
                        ImGui.SameLine();
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.StatusOk,
                            node.IsSoftwareNode
                                ? "Permanent Firmware ROI active across all clusters."
                                : "Blueprints unlocked in all Electronics Printers.");
                        if (node.PaidGrantCredits > 0)
                        {
                            MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted,
                                $"Certified on {MsrResearchEngine.GetFundingTierShort(node.FundingTier)} Grant · Clean Score {node.CleanScaleScore * 100f:F0}%");
                        }
                        return;
                    }

                    if (isVerifying)
                    {
                        MsrImGuiWidgets.Badge("4. ORBITAL VERIFICATION", MsrImGuiStyle.StatusOk);
                        ImGui.SameLine();
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, "R&D Lab racks freed! Clean Certification finalizing.");
                        DrawCleanCertGauge(node);
                        return;
                    }

                    // Minimal Lab Gate Check
                    if (!minLabOk)
                    {
                        MsrImGuiWidgets.Badge("NO MINIMAL LAB", MsrImGuiStyle.StatusWarn);
                        ImGui.SameLine();
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.StatusWarn, minLabReason);
                        if (MsrImGuiWidgets.Button("Configure R&D Lab Clusters ->##RdInspFixLab", MsrImGuiStyle.TonePrimary))
                            ctx.ResearchSubTab = MsrResearchSubTab.Clusters;
                        ImGui.Spacing();
                    }

                    // Funding Tier Picker (Idle selection OR Mid-project Upgrade)
                    DrawFundingTierControls(ctx, node, ref localFeedback);
                    if (minLabOk && !ctx.ViewOnly)
                    {
                        ImGui.Spacing();
                        DrawLabStoragePoolPickers(ctx, padR, ref localFeedback);
                    }
                    ImGui.Spacing();

                    // Start / Pause / Cancel Confirm Buttons
                    bool isCancelable = MsrResearchEngine.CanCancelNode(node.Id);
                    if (isCancelable && _confirmCancel.IsPending((int)node.Id))
                    {
                        int refundCr = (node.Phase < MsrResearchPhase.Uploading && node.PaidGrantCredits > 0) ? node.PaidGrantCredits / 2 : 0;
                        if (ctx.ControlButton($"Confirm Wipe & Cancel##rdcw_{(int)node.Id}", MsrImGuiStyle.ToneDanger))
                        {
                            string title = node.Title;
                            _confirmCancel.Clear();
                            ctx.Motherboard.SendCancelResearch(node.Id);
                            localFeedback.Show(
                                refundCr > 0 ? $"Cancelled '{title}' (+{refundCr:N0} Cr 50% Grant refund)." : $"Cancelled '{title}'.",
                                5.5f, MsrImGuiStyle.StatusWarn);
                        }
                        ImGui.SameLine();
                        if (ctx.ControlButton($"Keep##rdk_{(int)node.Id}", MsrImGuiStyle.ToneDark))
                            _confirmCancel.Clear();
                        ImGui.SameLine();
                        MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.StatusErr,
                            refundCr > 0 ? $"Wipes progress & refunds +{refundCr:N0} Cr (50%)" : "Wipes progress & frees SAN",
                            Mathf.Max(90f, ImGui.GetContentRegionAvail().x - padR));
                    }
                    else if (isActive)
                    {
                        if (ctx.ControlButton($"Pause Project##rdp_{(int)node.Id}", MsrImGuiStyle.ToneDark))
                        {
                            _confirmCancel.Clear();
                            ctx.Motherboard.SendSelectResearch(node.Id, pauseOnly: true);
                            localFeedback.Show($"Paused '{node.Title}' — Grant & SAN dataset preserved.", 4f, MsrImGuiStyle.StatusWarn);
                        }
                        if (isCancelable)
                        {
                            ImGui.SameLine();
                            if (ctx.ControlButton($"Cancel##rdc_{(int)node.Id}", MsrImGuiStyle.ToneDanger))
                                _confirmCancel.Arm((int)node.Id, 6f);
                        }
                    }
                    else if (canStart)
                    {
                        MsrResearchFundingTier sendTier = node.Phase == MsrResearchPhase.Idle ? _pendingFundingTier : node.FundingTier;
                        int grantCost = (node.Phase == MsrResearchPhase.Idle && !MsrUiRuntime.IsCreative)
                            ? MsrResearchEngine.ComputeGrantCost(node, sendTier)
                            : 0;
                        bool canAfford = grantCost <= 0 || MsrHypervisorContext.AccountCredits >= grantCost;

                        string btnLbl = node.Phase != MsrResearchPhase.Idle
                            ? $"Resume Project##rds_{(int)node.Id}"
                            : (grantCost > 0 ? $"Start Research (-{grantCost:N0} Cr)##rds_{(int)node.Id}" : $"Start Research (Free)##rds_{(int)node.Id}");

                        bool blockedStart = !minLabOk || !canAfford;
                        if (ctx.ControlButton(btnLbl, MsrImGuiStyle.ToneOrange, blockedStart) && !blockedStart)
                        {
                            _confirmCancel.Clear();
                            ctx.Motherboard.SendSelectResearch(node.Id, sendTier);
                            localFeedback.Show($"Started '{node.Title}' ({MsrResearchEngine.GetFundingTierShort(sendTier)}).", 4f, MsrImGuiStyle.StatusOk);
                        }

                        if (!canAfford)
                        {
                            ImGui.SameLine();
                            MsrImGuiWidgets.TextColored(MsrImGuiStyle.StatusErr, $"Need {grantCost:N0} Cr");
                        }

                        if (isCancelable)
                        {
                            ImGui.SameLine();
                            if (ctx.ControlButton($"Cancel##rdc_{(int)node.Id}", MsrImGuiStyle.ToneDanger))
                                _confirmCancel.Arm((int)node.Id, 6f);
                        }

                        // Slot replacement / concurrency hint
                        _activeBuf.Clear();
                        MsrResearchEngine.FillActiveNodes(_activeBuf);
                        if (_activeBuf.Count > 0 && minLabOk)
                        {
                            bool sameSlotActive = node.IsSoftwareNode
                                ? (MsrResearchEngine.ActiveSwNodeId != MsrResearchNodeId.None && MsrResearchEngine.ActiveSwNodeId != node.Id)
                                : (MsrResearchEngine.ActiveHwNodeId != MsrResearchNodeId.None && MsrResearchEngine.ActiveHwNodeId != node.Id);
                            string slotHint = MsrResearchEngine.HasParallelLabSlot
                                ? (sameSlotActive ? "Dual Lab Slot: replaces same-track active project (progress kept)." : "Dual Lab Slot: runs CONCURRENTLY with active slot!")
                                : "Starting pauses current active project (progress & Grant kept).";
                            MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, slotHint);
                        }
                    }
                    else
                    {
                        MsrImGuiWidgets.Badge("PREREQUISITE LOCKED", MsrImGuiStyle.StatusOff);
                        ImGui.SameLine();
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.StatusWarn, lockReason);
                    }
                });
            feedback = localFeedback;
            ImGui.Spacing();

            // 3. 4-Phase Pipeline Stepper + Live Phase/SAN Meters + Clean Cert Meter
            MsrKit.SectionLabel("4-PHASE R&D PIPELINE", "Ingest · Lab · Upload · Verify");
            MsrResearchProgressView.DrawFourPhaseStepper($"rdstep_{(int)node.Id}", node, speedMult);

            if (isActive || isPaused || isVerifying)
            {
                ImGui.Spacing();
                MsrResearchProgressView.DrawNodePhaseBar(node, nodeRpPerSec, speedMult, compact: false);
                if (!isVerifying && (node.HoldsSanData || isActive))
                {
                    ImGui.Dummy(new Vector2(0f, 2f));
                    MsrResearchProgressView.DrawSanAccumulationBar(node, totalRdPoolTb);
                }
                if (!node.Unlocked && node.Phase >= MsrResearchPhase.Computing)
                {
                    ImGui.Dummy(new Vector2(0f, 2f));
                    DrawCleanCertGauge(node);
                }
            }

            ImGui.Spacing();

            // 4. Live Lab Fleet & Scale-Out Advisor
            DrawLiveLabFleetAndAdvisor(ctx, node, isActive);

            ImGui.Spacing();

            // 5. Compact Requirements Table
            DrawRequirementsSummary(node, speedMult, nodeRpPerSec, totalRdPoolTb);

            // 6. Active Orbital Lab Verifications
            DrawLabVerificationsSection(node, speedMult);
        }

        private void DrawPrereqTags(MsrResearchNode node)
        {
            if (node.Prerequisite == MsrResearchNodeId.None)
            {
                MsrKit.RowTag("Root T2", MsrTone.Ok, "No prerequisite research needed.");
                return;
            }

            DrawSinglePrereqTag(node.Prerequisite);
            if (node.Prerequisite2 != MsrResearchNodeId.None)
                DrawSinglePrereqTag(node.Prerequisite2);
        }

        private void DrawSinglePrereqTag(MsrResearchNodeId pid)
        {
            MsrResearchNode p = MsrResearchEngine.GetNode(pid);
            bool ok = p != null && p.Unlocked;
            string lbl = p != null ? $"Prereq: {p.ShortLabel}" : $"Prereq: {pid}";
            if (MsrKit.RowTag(lbl, ok ? MsrTone.Ok : MsrTone.Warn, "Click to jump to prerequisite node.", clickable: true))
            {
                _selectedNodeId = pid;
                _selectedTeaserIndex = -1;
            }
        }

        private void DrawFundingTierControls(MsrConsoleContext ctx, MsrResearchNode node, ref MsrTimedBanner feedback)
        {
            bool isIdle = node.Phase == MsrResearchPhase.Idle;
            MsrResearchFundingTier curTier = isIdle ? _pendingFundingTier : node.FundingTier;

            MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary,
                isIdle
                    ? "Optional Grant Boost (Standard is Free):"
                    : (node.PaidGrantCredits > 0
                        ? $"Grant Funding: {MsrResearchEngine.GetFundingTierShort(node.FundingTier)} ({node.PaidGrantCredits:N0} Cr paid)"
                        : $"Grant Funding: {MsrResearchEngine.GetFundingTierShort(node.FundingTier)} (Free)"));

            float fundRowRight = ImGui.GetCursorScreenPos().x + ImGui.GetContentRegionAvail().x;
            for (int t = 0; t <= 2; t++)
            {
                var tier = (MsrResearchFundingTier)t;

                int tierCost = MsrResearchEngine.ComputeGrantCost(node, tier);
                bool selectedTier = curTier == tier;
                string costTxt = tierCost > 0 ? $"{tierCost:N0} Cr" : "Free";
                string lbl = t == 0 ? $"Standard ({costTxt})##RdFund0"
                           : t == 1 ? $"Funded ({costTxt})##RdFund1"
                           : $"Accel ({costTxt})##RdFund2";

                // Flow layout: continue on this line only if the next control fits (it overflowed the panel at 720p)
                if (t > 0)
                {
                    float nextW;
                    if (isIdle)
                        nextW = MsrImGuiWidgets.MeasureButtonWidth(lbl);
                    else if (tier > node.FundingTier)
                        nextW = MsrImGuiWidgets.MeasureButtonWidth($"Upgrade {MsrResearchEngine.GetFundingTierShort(tier)} (+{Math.Max(0, tierCost - node.PaidGrantCredits):N0} Cr)");
                    else
                        nextW = MsrImGuiWidgets.MeasureBadgeWidth($"{MsrResearchEngine.GetFundingTierShort(tier)} ACTIVE");
                    ImGui.SameLine();
                    if (ImGui.GetCursorScreenPos().x + nextW > fundRowRight)
                        ImGui.NewLine();
                }

                if (isIdle)
                {
                    if (MsrImGuiWidgets.Button(lbl, selectedTier ? MsrImGuiStyle.TonePrimary : MsrImGuiStyle.ToneDark))
                        _pendingFundingTier = tier;
                }
                else if (tier > node.FundingTier)
                {
                    int delta = Math.Max(0, tierCost - node.PaidGrantCredits);
                    bool canAfford = MsrUiRuntime.IsCreative || MsrHypervisorContext.AccountCredits >= delta;
                    string upLbl = $"Upgrade {MsrResearchEngine.GetFundingTierShort(tier)} (+{delta:N0} Cr)##RdUp_{t}";
                    if (ctx.ControlButton(upLbl, MsrImGuiStyle.TonePrimary, !canAfford) && canAfford)
                    {
                        ctx.Motherboard.SendUpgradeResearchFunding(node.Id, tier);
                        feedback.Show($"Upgraded '{node.Title}' to {MsrResearchEngine.GetFundingTierShort(tier)} (-{delta:N0} Cr).", 4f, MsrImGuiStyle.AccentCyan);
                    }
                }
                else
                {
                    MsrImGuiWidgets.Badge(selectedTier ? $"{MsrResearchEngine.GetFundingTierShort(tier)} ACTIVE" : MsrResearchEngine.GetFundingTierShort(tier),
                        selectedTier ? MsrImGuiStyle.AccentCyan : MsrImGuiStyle.TextMuted);
                }

                if (ImGui.IsItemHovered())
                {
                    string grantHint = tierCost > 0 ? $"Grant {tierCost:N0} Cr" : "Free (0 Cr)";
                    MsrImGuiWidgets.SetHoverHint($"{MsrResearchEngine.GetFundingTierLabel(tier)} · {grantHint} · SAN {MsrHardwareSpecs.FormatStorageTb(node.RequiredStorageTb * MsrResearchEngine.GetSanMultiplier(tier))} · Verify {MsrConsoleFormatters.FormatTimeShort(node.VerificationSeconds * MsrResearchEngine.GetVerifyTimeMultiplier(tier))}", MsrHintTone.Metric, "GRANT");
                }
            }

            if (isIdle)
            {
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.AccentCyan,
                    $"Tier Effect: {MsrResearchEngine.GetFundingTierLabel(curTier)} · SAN {MsrHardwareSpecs.FormatStorageTb(node.RequiredStorageTb * MsrResearchEngine.GetSanMultiplier(curTier))}");
            }
        }

        private void DrawLabStoragePoolPickers(MsrConsoleContext ctx, float padR, ref MsrTimedBanner feedback)
        {
            MsrNetworkSnapshot localSnap = ctx?.Snapshot;
            if (localSnap == null) return;

            int labCount = 0;
            for (int i = 0; i < localSnap.Groups.Count; i++)
                if (localSnap.Groups[i].Role == MsrClusterRole.ResearchLab && localSnap.Groups[i].StorageCount > 0) labCount++;
            for (int s = 0; s < ctx.LinkedSites.Count; s++)
            {
                MsrLinkedSiteSnapshot ls = ctx.LinkedSites[s];
                if (ls?.Snapshot == null || !ls.IsUp) continue;
                for (int i = 0; i < ls.Snapshot.Groups.Count; i++)
                    if (ls.Snapshot.Groups[i].Role == MsrClusterRole.ResearchLab && ls.Snapshot.Groups[i].StorageCount > 0) labCount++;
            }
            if (labCount == 0) return;

            float availW = Mathf.Max(140f, ImGui.GetContentRegionAvail().x - padR);
            int idx = 0;
            for (int i = 0; i < localSnap.Groups.Count; i++)
            {
                MsrGroupSnapshot g = localSnap.Groups[i];
                if (g.Role == MsrClusterRole.ResearchLab && g.StorageCount > 0)
                    DrawOneLabPoolRow(ctx, localSnap, g, string.Empty, idx++, labCount, availW, padR, ref feedback);
            }
            for (int s = 0; s < ctx.LinkedSites.Count; s++)
            {
                MsrLinkedSiteSnapshot ls = ctx.LinkedSites[s];
                if (ls?.Snapshot == null || !ls.IsUp) continue;
                string pfx = $"{ls.SiteName} · ";
                for (int i = 0; i < ls.Snapshot.Groups.Count; i++)
                {
                    MsrGroupSnapshot g = ls.Snapshot.Groups[i];
                    if (g.Role == MsrClusterRole.ResearchLab && g.StorageCount > 0)
                        DrawOneLabPoolRow(ctx, ls.Snapshot, g, pfx, idx++, labCount, availW, padR, ref feedback);
                }
            }
        }

        private void DrawOneLabPoolRow(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot siteSnap,
            MsrGroupSnapshot grp,
            string sitePrefix,
            int ord,
            int labCount,
            float availW,
            float padR,
            ref MsrTimedBanner feedback)
        {
            string lbl = labCount == 1
                ? $"Lab zpool ({grp.GroupName}):"
                : $"Lab '{sitePrefix}{grp.GroupName}' zpool:";
            float lblW = ImGui.CalcTextSize(lbl).x;
            MsrKit.CellAlignText();
            MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, lbl);
            if (availW - lblW > 155f)
                ImGui.SameLine(0f, 6f);

            string rdPoolPref = MsrHypervisorEngine.GetGroupRdStoragePool(siteSnap.ScopeId, grp.GroupName);
            float comboBudget = Mathf.Max(130f, ImGui.GetContentRegionAvail().x - padR);
            if (MsrZpoolPicker.DrawZpoolCombo(
                    $"##RdStartZpool_{siteSnap.ScopeId}_{ord}",
                    siteSnap,
                    grp,
                    ref rdPoolPref,
                    _zpoolScratch,
                    minWidth: Mathf.Min(185f, comboBudget),
                    maxWidth: Mathf.Min(320f, comboBudget)))
            {
                MsrRack12U anchor = ctx.GetAnchorRackForSnapshot(siteSnap);
                MsrZpoolPicker.DispatchRdPoolChange(ctx, siteSnap, anchor, grp.GroupName, rdPoolPref, ref feedback);
            }
            if (ImGui.IsItemHovered())
                MsrImGuiWidgets.SetHoverHint($"Choose which OpenZFS Pool (zpool) in R&D Lab '{grp.GroupName}' stores the scratch dataset for Research projects.", MsrHintTone.Info, "ZPOOL");
        }

        private static void DrawCleanCertGauge(MsrResearchNode node)
        {
            float score = node.CleanScaleScore;
            int rebate = node.PaidGrantCredits > 0 ? Math.Max(25, Mathf.RoundToInt(node.PaidGrantCredits * 0.20f)) : 0;
            bool cleanPass = score >= 0.75f;
            string val = cleanPass
                ? (rebate > 0 ? $"{score * 100f:F0}% PASS · +{rebate:N0} Cr + XP" : $"{score * 100f:F0}% PASS · Standing XP bonus")
                : (rebate > 0 ? $"{score * 100f:F0}% (need >= 75% for rebate + XP)" : $"{score * 100f:F0}% (need >= 75% for XP bonus)");
            MsrKit.Meter(
                "Clean Cert",
                score,
                val,
                cleanPass ? MsrTone.Ok : MsrTone.Warn,
                hint: cleanPass
                    ? (rebate > 0
                        ? $"Clean Certification: {score * 100f:F0}% (PASS >= 75%) · Bonus +{rebate:N0} Cr & Standing XP on completion."
                        : $"Clean Certification: {score * 100f:F0}% (PASS >= 75%) · Bonus Standing XP on completion.")
                    : (rebate > 0
                        ? $"Clean Certification: {score * 100f:F0}% — Keep lab hosts low-delay (>= 75% clean) for +20% Grant Rebate & Standing XP."
                        : $"Clean Certification: {score * 100f:F0}% — Keep lab hosts low-delay (>= 75% clean) for bonus Standing XP."));
        }

        private void DrawLiveLabFleetAndAdvisor(MsrConsoleContext ctx, MsrResearchNode node, bool isActive)
        {
            _nodeVmsBuf.Clear();
            _sweepVmsBuf.Clear();
            _sweepHostsBuf.Clear();
            for (int i = 0; i < MsrHypervisorContext.ActiveRdVms.Count; i++)
            {
                var e = MsrHypervisorContext.ActiveRdVms[i];
                if (e?.Vm == null || e.NodeId != node.Id) continue;
                if (e.IsSweepWorker)
                {
                    _sweepVmsBuf.Add(e);
                    if (e.Vm.HostComputeRefId != 0L)
                        _sweepHostsBuf.Add(e.Vm.HostComputeRefId);
                }
                else
                {
                    _nodeVmsBuf.Add(e);
                }
            }

            int coreCount = _nodeVmsBuf.Count;
            int sweepCount = _sweepVmsBuf.Count;
            int runCount = coreCount + sweepCount;
            int qCount = node.QueuedVms.Count;

            MsrImGuiWidgets.BadgedSectionHeader(
                "LIVE R&D LAB FLEET",
                node.Phase == MsrResearchPhase.Computing
                    ? $"Stage {(node.ComputeStageIndex == 0 ? "A Model" : node.ComputeStageIndex == 1 ? "B Sweep" : "C Validate")} · Core {node.CoreFleetRunning}/{node.CoreFleetTotal} · Sweep +{node.SweepWorkerCount}"
                    : "VMs spawn when project runs Computing / Transfer",
                runCount > 0 ? $"{runCount} RUNNING" : (qCount > 0 ? $"{qCount} QUEUED" : "STANDBY"),
                runCount > 0 ? (qCount > 0 ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.UnitCompute) : (qCount > 0 ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.TextMuted),
                null,
                MsrImGuiStyle.UnitCompute);
            ImGui.Spacing();

            // Advisor Note
            if (!string.IsNullOrEmpty(node.ScaleOutAdvice))
            {
                bool hasIssue = node.QueuedVms.Count > 0 || node.ContendedVmCount > 0 ||
                                node.AvgLabHostDelayMs >= 18f || node.ClockCappedVmCount > 0;
                MsrKit.Callout(
                    $"RdScaleAdv_{(int)node.Id}",
                    hasIssue ? MsrTone.Warn : MsrTone.Ok,
                    hasIssue ? "Scale-Out Advisor — Bottleneck Detected" : "Scale-Out Advisor — Fleet Healthy",
                    node.ScaleOutAdvice);
                ImGui.Spacing();
            }

            if (runCount > 0)
            {
                for (int i = 0; i < coreCount; i++)
                {
                    DrawSingleLabVmRow(_nodeVmsBuf[i]);
                }

                if (sweepCount > 0)
                {
                    int totalVcpu = 0;
                    int totalRam = 0;
                    int totalGpu = 0;
                    float delaySum = 0f;
                    float totalRp = 0f;
                    int swCtrls = 0;
                    int swDbs = 0;
                    int swWorkers = 0;
                    bool anySwContended = false;
                    bool anySwCapped = false;
                    bool allSwDraining = true;
                    float spdMult = MsrDifficultyProfile.EffectiveResearchSpeedMult;

                    for (int i = 0; i < sweepCount; i++)
                    {
                        var e = _sweepVmsBuf[i];
                        MsrVmInstance svm = e.Vm;
                        totalVcpu += svm.CpuCores;
                        totalRam += svm.RamGb;
                        totalGpu += svm.GpuCores;
                        delaySum += svm.EffectiveDelayMs;
                        totalRp += e.HostRpPerSec * spdMult;
                        if (e.SlotKey != null && e.SlotKey.StartsWith("extc", StringComparison.OrdinalIgnoreCase)) swCtrls++;
                        else if (e.SlotKey != null && e.SlotKey.StartsWith("extd", StringComparison.OrdinalIgnoreCase)) swDbs++;
                        else swWorkers++;
                        if (svm.Status != MsrVmStatus.ShuttingDown) allSwDraining = false;
                        if (svm.Status != MsrVmStatus.ShuttingDown && (svm.ContentionPct >= 15f || svm.EffectiveDelayMs > 20f)) anySwContended = true;
                        if (svm.IsCpuClockCapped || svm.IsGpuClockCapped) anySwCapped = true;
                    }

                    float avgDelay = delaySum / sweepCount;
                    Vector4 swBadgeCol = (anySwCapped || anySwContended) ? MsrImGuiStyle.StatusWarn
                                       : allSwDraining ? MsrImGuiStyle.TextMuted
                                       : MsrImGuiStyle.UnitCompute;
                    string gpuSummary = totalGpu > 0 ? $" · {totalGpu} GPU" : string.Empty;
                    bool hasCoupledTiers = swCtrls > 0 || swDbs > 0;
                    string podBadge = hasCoupledTiers ? "PODS" : "SWEEP";
                    string podCounts = hasCoupledTiers
                        ? $"+{swCtrls} Ctrl · +{swDbs} DB · +{swWorkers} Sweep"
                        : $"{swWorkers}x Sweep";
                    string swSummary = $"{podCounts} ({_sweepHostsBuf.Count} host(s) · {totalVcpu}c · {MsrHardwareSpecs.FormatCapacityGb(totalRam)}{gpuSummary} · {avgDelay:F0}ms avg · +{totalRp:F1} RP/s)";
                    string togLbl = _expandSweepVms
                        ? $"Hide##RdSwpTog_{(int)node.Id}"
                        : $"Show {sweepCount}##RdSwpTog_{(int)node.Id}";
                    float togW = MsrImGuiWidgets.MeasureButtonWidth(togLbl) + 4f;

                    MsrImGuiWidgets.Badge(podBadge, swBadgeCol);
                    ImGui.SameLine();
                    MsrImGuiWidgets.TextEllipsis(
                        swBadgeCol == MsrImGuiStyle.StatusWarn ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.TextPrimary,
                        swSummary,
                        Mathf.Max(80f, ImGui.GetContentRegionAvail().x - togW - 10f));
                    ImGui.SameLine();
                    MsrImGuiWidgets.AlignRight(togW, minGap: 6f);
                    if (MsrImGuiWidgets.Button(togLbl, MsrImGuiStyle.ToneDark))
                        _expandSweepVms = !_expandSweepVms;

                    if (_expandSweepVms)
                    {
                        for (int i = 0; i < sweepCount; i++)
                            DrawSingleLabVmRow(_sweepVmsBuf[i], indentPx: 14f);
                    }
                }
            }
            else if (isActive && qCount == 0)
            {
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "Phase transfer active (WAN <-> SAN) or waiting for next compute tick.");
            }

            if (qCount > 0)
            {
                ImGui.Spacing();
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.StatusWarn, $"Queued Fleet VMs ({qCount} awaiting host capacity):");
                for (int q = 0; q < qCount; q++)
                {
                    MsrResearchQueuedVm qv = node.QueuedVms[q];
                    MsrImGuiWidgets.Badge("QUEUED", MsrImGuiStyle.StatusErr);
                    ImGui.SameLine();
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextPrimary, qv.Name);
                    ImGui.SameLine();
                    string gpu = qv.GpuCores > 0 ? $"/{qv.GpuCores}g" : string.Empty;
                    MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.StatusWarn, $"{qv.CpuCores}c/{qv.RamGb}G{gpu} — {qv.MissingReason}");
                }
            }

            // Quick cross-tab navigation into Lab Cluster (MSR-VE) or Lab VMs (Monitoring)
            string firstLabGroup = FindAnyLabGroupName(out long labScopeId);
            if (!string.IsNullOrEmpty(firstLabGroup) || runCount > 0)
            {
                ImGui.Spacing();
                if (!string.IsNullOrEmpty(firstLabGroup))
                {
                    if (MsrImGuiWidgets.Button($"Open Lab Cluster '{firstLabGroup}' in MSR-VE ->##RdJumpVe", MsrImGuiStyle.ToneDark))
                        ctx.OpenCluster(firstLabGroup, MsrVeNodeKind.ClusterRoot, labScopeId);
                    ImGui.SameLine();
                }
                if (MsrImGuiWidgets.Button("Inspect in Monitoring ->##RdJumpMon", MsrImGuiStyle.ToneDark))
                    ctx.OpenMonitoringVms(MsrVmTriageFilter.All, firstLabGroup);
            }
        }

        private static void DrawSingleLabVmRow(MsrHypervisorEngine.MsrRdVmEntry e, float indentPx = 0f)
        {
            if (e?.Vm == null) return;
            MsrVmInstance vm = e.Vm;
            bool isDraining = vm.Status == MsrVmStatus.ShuttingDown;
            bool isContended = !isDraining && (vm.ContentionPct >= 15f || vm.EffectiveDelayMs > 20f);
            Vector4 vCol = isDraining ? MsrImGuiStyle.TextMuted
                         : (e.IsClockBottlenecked || isContended) ? MsrImGuiStyle.StatusWarn
                         : MsrImGuiStyle.UnitCompute;
            string roleTag = isDraining ? "DRAIN"
                           : e.IsTransferWorker ? "XFER"
                           : !e.IsSweepWorker ? "CORE"
                           : (e.SlotKey != null && e.SlotKey.StartsWith("extc", StringComparison.OrdinalIgnoreCase)) ? "POD-CTL"
                           : (e.SlotKey != null && e.SlotKey.StartsWith("extd", StringComparison.OrdinalIgnoreCase)) ? "POD-DB"
                           : "SWEEP";
            string contStr = isContended && vm.ContentionPct >= 15f ? " [CONTENDED]" : string.Empty;
            string capStr = vm.IsCpuClockCapped || vm.IsGpuClockCapped ? " [CLOCK CAP]" : string.Empty;
            string specStr = vm.GpuCores > 0
                ? $"{vm.CpuCores}c · {vm.RamGb}G · {vm.GpuCores} GPU · {vm.HostComputeName} ({vm.EffectiveDelayMs:F0}ms){contStr}{capStr}"
                : $"{vm.CpuCores}c · {vm.RamGb}G · {vm.HostComputeName} ({vm.EffectiveDelayMs:F0}ms){contStr}{capStr}";

            if (indentPx > 0f)
            {
                ImGui.Dummy(new Vector2(indentPx, 0f));
                ImGui.SameLine(0f, 0f);
            }
            MsrKit.Tag(roleTag, vCol);
            ImGui.SameLine();
            MsrImGuiWidgets.TextColored(isDraining ? MsrImGuiStyle.TextMuted : MsrImGuiStyle.TextPrimary, vm.Name);
            ImGui.SameLine();
            MsrImGuiWidgets.TextEllipsis(isDraining ? MsrImGuiStyle.TextMuted : MsrImGuiStyle.TextSecondary, specStr);
        }

        private static string FindAnyLabGroupName(out long scopeId)
        {
            foreach (var kv in MsrResearchEngine.GroupTelemetry)
            {
                if (kv.Value.RdEnabled && !string.IsNullOrEmpty(kv.Value.GroupName))
                {
                    scopeId = kv.Value.ScopeId;
                    return kv.Value.GroupName;
                }
            }
            foreach (var kv in MsrHypervisorContext.ClusterConfigs)
            {
                if (kv.Value != null && kv.Value.Role == MsrClusterRole.ResearchLab &&
                    MsrHypervisorContext.TryParseScopedGroupKey(kv.Key, out long ks, out string gn))
                {
                    scopeId = ks;
                    return gn;
                }
            }
            scopeId = 0L;
            return string.Empty;
        }

        private void DrawRequirementsSummary(MsrResearchNode node, float speedMult, float nodeRpPerSec, float totalRdPoolTb)
        {
            MsrImGuiWidgets.SectionHeader("SPECIFICATIONS & LIVE WORLD LAB CAPACITY", null, MsrImGuiStyle.AccentCyan);
            ImGui.Spacing();

            _readinessRows.Clear();

            float rdWanGBps = MsrResearchEngine.TotalWorldRdWanGBps * speedMult;
            float rdIoGBps = MsrResearchEngine.TotalWorldRdStorageIoGBps;
            float effXfer = Mathf.Min(rdWanGBps, rdIoGBps);

            bool wanDone = node.Unlocked || node.Phase > MsrResearchPhase.Downloading;
            bool wanOk = wanDone || effXfer > 0.001f;
            _readinessRows.Add(MsrChecklistRow.Create(
                wanOk, wanDone ? "DONE" : (wanOk ? "OK" : "NO WAN"),
                "1. WAN Ingest", $"{node.DownloadDatasetGb:F0} GB",
                wanDone ? "Completed" : (effXfer > 0.001f ? $"Lab WAN {rdWanGBps:F2} GB/s ({MsrResearchEngine.LabWanCapPct}% cap)" : "Waiting for excess Lab WAN + SAN")));

            bool rpDone = node.Unlocked || node.Phase > MsrResearchPhase.Computing;
            bool rpOk = rpDone || nodeRpPerSec > 0.01f;
            _readinessRows.Add(MsrChecklistRow.Create(
                rpOk, rpDone ? "DONE" : (rpOk ? "OK" : "0 RP/s"),
                "2. Lab Compute", MsrResearchEngine.FormatRp(node.RequiredRp),
                rpDone ? "Completed" : (nodeRpPerSec > 0.01f ? $"{nodeRpPerSec:F1} RP/s · ETA {MsrConsoleFormatters.FormatResearchEta(node.RemainingRp, nodeRpPerSec)}" : "Start project in an R&D Lab cluster")));

            float remSan = Mathf.Max(0f, node.EffectiveStorageTb - node.AccumulatedStorageTb);
            bool sanDone = node.Unlocked || node.Phase >= MsrResearchPhase.Uploading;
            bool sanOk = sanDone || totalRdPoolTb >= remSan - 0.01f;
            _readinessRows.Add(MsrChecklistRow.Create(
                sanOk, sanDone ? "DONE" : (sanOk ? "OK" : "SHORT"),
                "2. Peak SAN", MsrHardwareSpecs.FormatStorageTb(node.EffectiveStorageTb),
                sanDone ? "Purged" : (sanOk ? $"{MsrHardwareSpecs.FormatStorageTb(totalRdPoolTb)} free in Lab SAN" : $"Short {MsrHardwareSpecs.FormatStorageTb(remSan - totalRdPoolTb)}"),
                failActualColor: MsrImGuiStyle.StatusErr));

            float verifyScaled = speedMult > 0.01f ? node.EffectiveVerifySeconds / speedMult : node.EffectiveVerifySeconds;
            _readinessRows.Add(MsrChecklistRow.Create(
                node.Unlocked || wanOk, node.Unlocked ? "DONE" : "READY",
                "3–4. Upload & Verify", $"{node.UploadTelemetryGb:F0} GB · {MsrConsoleFormatters.FormatTimeShort(verifyScaled)}",
                node.Unlocked ? "Certified" : $"Lab Telemetry Upload + Orbital Cert"));

            MsrImGuiWidgets.StatusChecklistTable(
                "##RdSpecTbl",
                _readinessRows,
                requirementHeader: "Phase",
                neededHeader: "Target",
                actualHeader: "World Lab Status",
                widestBadgeHint: "SHORT");
        }

        private void DrawLabVerificationsSection(MsrResearchNode selected, float speedMult)
        {
            bool any = false;
            for (int i = 0; i < MsrResearchEngine.Nodes.Length; i++)
            {
                if (!MsrResearchEngine.Nodes[i].Unlocked && MsrResearchEngine.Nodes[i].Phase == MsrResearchPhase.Verifying)
                {
                    any = true;
                    break;
                }
            }
            if (!any) return;

            ImGui.Spacing();
            MsrImGuiWidgets.SectionHeader("ACTIVE ORBITAL VERIFICATIONS", null, MsrImGuiStyle.StatusOk);
            ImGui.Spacing();

            for (int i = 0; i < MsrResearchEngine.Nodes.Length; i++)
            {
                MsrResearchNode vn = MsrResearchEngine.Nodes[i];
                if (vn.Unlocked || vn.Phase != MsrResearchPhase.Verifying) continue;

                MsrImGuiWidgets.FramedCard(
                    $"LabVer_{(int)vn.Id}",
                    MsrImGuiStyle.CardBg,
                    MsrImGuiStyle.Border,
                    MsrImGuiStyle.StatusOk,
                    3.5f,
                    padR =>
                    {
                        bool isSel = selected != null && selected.Id == vn.Id;
                        MsrImGuiWidgets.Badge("4. VERIFYING", MsrImGuiStyle.StatusOk);
                        ImGui.SameLine();
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextPrimary, vn.Title);
                        if (!isSel)
                        {
                            const string btnLbl = "Inspect##RdVerInsp";
                            float btnW = MsrImGuiWidgets.MeasureButtonWidth(btnLbl);
                            ImGui.SameLine();
                            MsrImGuiWidgets.AlignRight(btnW + padR, minGap: 6f);
                            if (MsrImGuiWidgets.Button($"{btnLbl}_{(int)vn.Id}", MsrImGuiStyle.ToneDark))
                                _selectedNodeId = vn.Id;
                        }
                        ImGui.Spacing();
                        MsrResearchProgressView.DrawNodePhaseBar(vn, 0f, speedMult, compact: true);
                    });
                ImGui.Spacing();
            }
        }

        private static string BuildPrereqSummary(MsrResearchNode node)
        {
            if (node.Prerequisite == MsrResearchNodeId.None) return "Root Tier 2";
            MsrResearchNode p1 = MsrResearchEngine.GetNode(node.Prerequisite);
            string s = p1 != null ? $"Prereq: {p1.ShortLabel}" : $"Prereq: {node.Prerequisite}";
            if (node.Prerequisite2 != MsrResearchNodeId.None)
            {
                MsrResearchNode p2 = MsrResearchEngine.GetNode(node.Prerequisite2);
                s += p2 != null ? $" + {p2.ShortLabel}" : $" + {node.Prerequisite2}";
            }
            return s;
        }

        private static Vector4 GetRowAccent(int row)
        {
            switch (row)
            {
                case 0:  return MsrImGuiStyle.UnitCompute;
                case 1:  return MsrImGuiStyle.AccentOrange;
                case 2:  return MsrImGuiStyle.UnitStorage;
                case 3:  return MsrImGuiStyle.UnitNetwork;
                case 4:  return MsrImGuiStyle.AccentCyan;
                case 5:  return MsrImGuiStyle.UnitStorage;
                default: return MsrImGuiStyle.AccentCyan;
            }
        }
    }
}
