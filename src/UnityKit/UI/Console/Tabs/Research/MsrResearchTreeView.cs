using System.Collections.Generic;
using ImGuiNET;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Research Sub-Tab 1: Responsive Master–Detail Tech Tree
    /// (Left: 3-Branch selectable node cards with live progress micro-bars;
    ///  Right: Project Blueprint Deal Sheet, 4-Phase Pipeline Stepper, live progress &amp; SAN bars,
    ///  Stage Readiness checklist, and Active Orbital Lab Verifications).
    /// </summary>
    internal sealed class MsrResearchTreeView
    {
        private static readonly MsrResearchNodeId[] ComputeNodes =
        {
            MsrResearchNodeId.AutoDrs, MsrResearchNodeId.ComputeT2, MsrResearchNodeId.ComputeT3, MsrResearchNodeId.ComputeT4
        };
        private static readonly MsrResearchNodeId[] StorageNodes =
        {
            MsrResearchNodeId.StorageT2, MsrResearchNodeId.StorageT3, MsrResearchNodeId.StorageT4
        };
        private static readonly MsrResearchNodeId[] NetworkNodes =
        {
            MsrResearchNodeId.NetworkT2, MsrResearchNodeId.NetworkT3, MsrResearchNodeId.NetworkT4
        };

        private MsrResearchNodeId _selectedNodeId = MsrResearchNodeId.None;
        private MsrInlineConfirmState _confirmCancel;
        private readonly List<MsrChecklistRow> _readinessRows = new List<MsrChecklistRow>(6);

        public void Reset()
        {
            _selectedNodeId = MsrResearchNodeId.None;
            _confirmCancel.Clear();
        }

        public void ClearConfirmations()
        {
            _confirmCancel.Clear();
        }

        public bool TryHandleEscape()
        {
            if (!_confirmCancel.IsActive) return false;
            _confirmCancel.Clear();
            return true;
        }

        public void Draw(
            MsrConsoleContext ctx,
            MsrResearchNode active,
            float speedMult,
            float worldRpPerSec,
            int verifyingCount,
            float totalRdPoolTb,
            ref MsrTimedBanner feedback)
        {
            _confirmCancel.TickExpiry();
            EnsureValidSelection(active);

            MsrResearchNode selected = MsrResearchEngine.GetNode(_selectedNodeId) ?? MsrResearchEngine.GetNode(MsrResearchNodeId.ComputeT2);

            float availW = ImGui.GetContentRegionAvail().x;
            float gap = ImGui.GetStyle().ItemSpacing.x;
            float leftW = Mathf.Clamp(Mathf.Floor((availW - gap) * 0.42f), 290f, 470f);

            // --- LEFT PANE: 3-BRANCH TECH TREE ---
            if (ImGui.BeginChild("##RdTreeLeftPane", new Vector2(leftW, 0f), true))
            {
                DrawBranchSection(MsrResearchBranch.Compute, "T1: CPU / RAM / GPU", ComputeNodes);
                ImGui.Spacing();
                DrawBranchSection(MsrResearchBranch.Storage, "T1: Enterprise SSD", StorageNodes);
                ImGui.Spacing();
                DrawBranchSection(MsrResearchBranch.Networking, "T1: LAN & WAN", NetworkNodes);
            }
            ImGui.EndChild();

            ImGui.SameLine();

            // --- RIGHT PANE: PROJECT INSPECTOR & PIPELINE ---
            if (ImGui.BeginChild("##RdInspectorRightPane", new Vector2(0f, 0f), true))
            {
                DrawActiveJumpStripIfDifferent(active, selected, worldRpPerSec, speedMult);
                DrawNodeInspector(ctx, selected, speedMult, worldRpPerSec, totalRdPoolTb, ref feedback);

                if (verifyingCount > 0)
                {
                    ImGui.Spacing();
                    DrawLabVerificationsSection(selected, speedMult);
                }
            }
            ImGui.EndChild();
        }

        private void EnsureValidSelection(MsrResearchNode active)
        {
            if (_selectedNodeId != MsrResearchNodeId.None && MsrResearchEngine.GetNode(_selectedNodeId) != null)
                return;

            if (active != null)
            {
                _selectedNodeId = active.Id;
                return;
            }

            // Prefer first verifying node
            for (int i = 0; i < MsrResearchEngine.Nodes.Length; i++)
            {
                MsrResearchNode n = MsrResearchEngine.Nodes[i];
                if (!n.Unlocked && n.Phase == MsrResearchPhase.Verifying)
                {
                    _selectedNodeId = n.Id;
                    return;
                }
            }

            // Else first paused or startable node
            for (int i = 0; i < MsrResearchEngine.Nodes.Length; i++)
            {
                MsrResearchNode n = MsrResearchEngine.Nodes[i];
                if (!n.Unlocked && MsrResearchEngine.CanStartNode(n.Id, out _))
                {
                    _selectedNodeId = n.Id;
                    return;
                }
            }

            _selectedNodeId = MsrResearchNodeId.ComputeT2;
        }

        private void DrawBranchSection(MsrResearchBranch branch, string t1Summary, MsrResearchNodeId[] nodeIds)
        {
            Vector4 branchCol = MsrResearchProgressView.GetBranchAccent(branch);
            int highestTier = MsrResearchEngine.GetHighestUnlockedTier(branch);

            MsrImGuiWidgets.BadgedSectionHeader(
                MsrResearchProgressView.GetBranchTitle(branch),
                t1Summary,
                $"T{highestTier} UNLOCKED",
                highestTier >= 4 ? MsrImGuiStyle.StatusOk : branchCol,
                null,
                branchCol);
            ImGui.Spacing();

            for (int i = 0; i < nodeIds.Length; i++)
            {
                MsrResearchNode node = MsrResearchEngine.GetNode(nodeIds[i]);
                if (node == null) continue;

                MsrResearchProgressView.GetNodeStatus(
                    node,
                    out _, out string compactTag, out Vector4 accent,
                    out bool isActive, out bool isVerifying, out bool isPaused, out bool canStart, out string lockReason);

                bool isSel = _selectedNodeId == node.Id;
                float? barFrac = null;
                Vector4 barCol = accent;
                if (node.Unlocked)
                {
                    barFrac = 1f;
                    barCol = MsrImGuiStyle.StatusOk;
                }
                else if (isVerifying)
                {
                    barFrac = node.VerifyFraction;
                    barCol = MsrImGuiStyle.StatusOk;
                }
                else if (isActive || isPaused)
                {
                    barFrac = node.OverallFraction;
                    barCol = node.IsStorageStalled ? MsrImGuiStyle.StatusErr
                           : isActive ? MsrImGuiStyle.AccentOrange
                           : MsrImGuiStyle.StatusWarn;
                }

                Vector4? borderTint = null;
                if (!isSel)
                {
                    if (isActive && node.IsStorageStalled)
                        borderTint = MsrImGuiStyle.StatusErr;
                    else if (isActive)
                        borderTint = MsrImGuiStyle.AccentOrange;
                    else if (isVerifying)
                        borderTint = new Vector4(MsrImGuiStyle.StatusOk.x, MsrImGuiStyle.StatusOk.y, MsrImGuiStyle.StatusOk.z, 0.50f);
                }

                bool clicked = MsrImGuiWidgets.SelectableCard(
                    $"rdnode_{(int)node.Id}",
                    node.Title,
                    node.UnlocksSummary,
                    accent,
                    selected: isSel,
                    rightTag: compactTag,
                    rightTagColor: canStart || isActive || isVerifying || node.Unlocked || isPaused ? accent : MsrImGuiStyle.TextMuted,
                    borderColor: borderTint,
                    progressFrac: barFrac,
                    progressColor: barCol);

                if (clicked)
                {
                    _selectedNodeId = node.Id;
                    _confirmCancel.Clear();
                }
            }
        }

        private void DrawActiveJumpStripIfDifferent(
            MsrResearchNode active,
            MsrResearchNode selected,
            float worldRpPerSec,
            float speedMult)
        {
            if (active == null || selected == null || active.Id == selected.Id) return;

            Vector4 stripeCol = active.IsStorageStalled ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.AccentOrange;
            MsrImGuiWidgets.FramedCard(
                "RdActiveNoticeCard",
                MsrImGuiStyle.ChildBg,
                MsrImGuiStyle.BorderSubtle,
                stripeCol,
                3.5f,
                padR =>
                {
                    const string btnLbl = "Focus Active ->##RdFocusAct";
                    float btnW = MsrImGuiWidgets.MeasureButtonWidth(btnLbl) + 4f;
                    string tag = active.IsStorageStalled ? "SAN FULL" : MsrResearchEngine.GetPhaseLabel(active.Phase);
                    MsrImGuiWidgets.Badge(tag, stripeCol);
                    ImGui.SameLine();
                    MsrImGuiWidgets.TextEllipsis(
                        MsrImGuiStyle.TextPrimary,
                        $"Active Project: {active.Title}",
                        Mathf.Max(90f, ImGui.GetContentRegionAvail().x - btnW - padR - 12f));
                    ImGui.SameLine();
                    MsrImGuiWidgets.AlignRight(btnW + padR, minGap: 6f);
                    if (MsrImGuiWidgets.Button(btnLbl, MsrImGuiStyle.ToneOrange))
                    {
                        _selectedNodeId = active.Id;
                        _confirmCancel.Clear();
                    }

                    ImGui.Spacing();
                    MsrResearchProgressView.DrawNodePhaseBar(active, worldRpPerSec, speedMult, compact: true);
                });
            ImGui.Spacing();
        }

        private void DrawNodeInspector(
            MsrConsoleContext ctx,
            MsrResearchNode node,
            float speedMult,
            float worldRpPerSec,
            float totalRdPoolTb,
            ref MsrTimedBanner feedback)
        {
            if (node == null) return;

            MsrResearchProgressView.GetNodeStatus(
                node,
                out string statusBadge, out _, out Vector4 accent,
                out bool isActive, out bool isVerifying, out bool isPaused, out bool canStart, out string lockReason);

            bool isCancelable = MsrResearchEngine.CanCancelNode(node.Id);
            Vector4 branchCol = MsrResearchProgressView.GetBranchAccent(node.Branch);
            MsrTimedBanner localFeedback = feedback;

            // 1. Framed Project Header & Controls Card
            MsrImGuiWidgets.FramedCard(
                $"RdInspHdr_{(int)node.Id}",
                MsrImGuiStyle.CardBg,
                MsrImGuiStyle.Border,
                accent,
                4f,
                padR =>
                {
                    float availW = Mathf.Max(140f, ImGui.GetContentRegionAvail().x - padR);
                    string tierTag = node.IsSoftwareNode ? $"T{node.TargetTier} SOFTWARE" : $"TIER {node.TargetTier}";
                    float tierW = MsrImGuiWidgets.MeasureBadgeWidth(tierTag);
                    float stW = MsrImGuiWidgets.MeasureBadgeWidth(statusBadge);

                    MsrImGuiWidgets.Badge(tierTag, node.IsSoftwareNode ? MsrImGuiStyle.AccentCyan : MsrImGuiStyle.GetTierVec(node.TargetTier));
                    ImGui.SameLine();
                    MsrImGuiWidgets.TextEllipsis(
                        MsrImGuiStyle.TextPrimary,
                        node.Title,
                        Mathf.Max(90f, availW - tierW - stW - 24f));
                    ImGui.SameLine();
                    MsrImGuiWidgets.AlignRight(stW + padR, minGap: 6f);
                    MsrImGuiWidgets.Badge(statusBadge, accent);

                    ImGui.Spacing();
                    ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + availW);
                    MsrImGuiWidgets.TextColored(branchCol, node.UnlocksSummary);
                    ImGui.PopTextWrapPos();

                    if (node.IsSoftwareNode)
                    {
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary,
                            "Software Upgrade — Unlocks Auto-DRS (15s scheduler) & latency-aware offer placement across all MSR-VE Consoles");
                    }
                    else
                    {
                        string printerTxt = node.TargetTier >= 3 ? "Electronics Printer Tier Two Mod" : "Standard Electronics Printer";
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, $"Crafting Alloys: {node.AlloyHint}  ·  Printer: {printerTxt}");
                    }

                    if (!string.IsNullOrEmpty(node.PhaseStatusNote) && (isActive || isPaused || isVerifying))
                    {
                        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + availW);
                        MsrImGuiWidgets.TextColored(node.IsStorageStalled ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.AccentCyan, node.PhaseStatusNote);
                        ImGui.PopTextWrapPos();
                    }

                    ImGui.Spacing();

                    // Action Buttons Row
                    if (node.Unlocked)
                    {
                        MsrImGuiWidgets.Badge("CERTIFIED", MsrImGuiStyle.StatusOk);
                        ImGui.SameLine();
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.StatusOk,
                            node.IsSoftwareNode
                                ? "Software upgrade active immediately across all MSR-VE Consoles."
                                : "Blueprints unlocked and live in every Electronics Printer.");
                    }
                    else if (isVerifying)
                    {
                        MsrImGuiWidgets.Badge("INDEPENDENT LAB STAGE", MsrImGuiStyle.StatusOk);
                        ImGui.SameLine();
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, "SAN purged — your R&D racks are free to start another branch now.");
                    }
                    else if (isCancelable && _confirmCancel.IsPending((int)node.Id))
                    {
                        if (ctx.ControlButton($"Confirm Wipe & Free SAN##rdcw_{(int)node.Id}", MsrImGuiStyle.ToneDanger))
                        {
                            float freed = node.AccumulatedStorageTb;
                            string title = node.Title;
                            _confirmCancel.Clear();
                            ctx.Motherboard.SendCancelResearch(node.Id);
                            localFeedback.Show(freed > 0.05f
                                ? $"Cancelled '{title}' — all progress wiped and {MsrHardwareSpecs.FormatStorageTb(freed)} SAN freed."
                                : $"Cancelled '{title}' — all progress wiped.", 6f, MsrImGuiStyle.StatusWarn);
                        }
                        ImGui.SameLine();
                        if (ctx.ControlButton($"Keep##rdk_{(int)node.Id}", MsrImGuiStyle.ToneDark))
                            _confirmCancel.Clear();
                        ImGui.SameLine();
                        MsrImGuiWidgets.TextEllipsis(
                            MsrImGuiStyle.StatusErr,
                            $"Loses all progress & frees {MsrHardwareSpecs.FormatStorageTb(node.AccumulatedStorageTb)} SAN!",
                            Mathf.Max(100f, ImGui.GetContentRegionAvail().x - padR));
                    }
                    else if (isActive)
                    {
                        if (ctx.ControlButton($"Pause Research##rdp_{(int)node.Id}", MsrImGuiStyle.ToneDark))
                        {
                            _confirmCancel.Clear();
                            ctx.Motherboard.SendSelectResearch(MsrResearchNodeId.None);
                        }
                        if (isCancelable)
                        {
                            ImGui.SameLine();
                            if (ctx.ControlButton($"Cancel Research##rdc_{(int)node.Id}", MsrImGuiStyle.ToneDanger))
                                _confirmCancel.Arm((int)node.Id, 6f);
                        }
                        ImGui.SameLine();
                        MsrImGuiWidgets.TextEllipsis(
                            MsrImGuiStyle.TextMuted,
                            node.AccumulatedStorageTb > 0.05f
                                ? $"Pause preserves SAN; Cancel wipes progress & frees {MsrHardwareSpecs.FormatStorageTb(node.AccumulatedStorageTb)}"
                                : "Pause preserves progress; Cancel resets project",
                            Mathf.Max(90f, ImGui.GetContentRegionAvail().x - padR));
                    }
                    else if (canStart)
                    {
                        string startLbl = node.Phase != MsrResearchPhase.Idle
                            ? $"Resume Research##rds_{(int)node.Id}"
                            : $"Start Research##rds_{(int)node.Id}";
                        if (ctx.ControlButton(startLbl, MsrImGuiStyle.ToneOrange))
                        {
                            _confirmCancel.Clear();
                            ctx.Motherboard.SendSelectResearch(node.Id);
                        }
                        if (isCancelable)
                        {
                            ImGui.SameLine();
                            if (ctx.ControlButton($"Cancel & Free SAN##rdc_{(int)node.Id}", MsrImGuiStyle.ToneDanger))
                                _confirmCancel.Arm((int)node.Id, 6f);
                        }
                    }
                    else
                    {
                        MsrImGuiWidgets.Badge("LOCKED", MsrImGuiStyle.StatusOff);
                        ImGui.SameLine();
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.StatusWarn, lockReason);
                    }
                });
            feedback = localFeedback;

            ImGui.Spacing();

            // 2. 4-Phase Pipeline Stepper
            MsrImGuiWidgets.SectionHeader("4-PHASE R&D PIPELINE",
                "Download -> Compute + Accumulating SAN -> Lab Upload -> Orbital Lab Verify", MsrImGuiStyle.AccentOrange);
            ImGui.Spacing();
            MsrResearchProgressView.DrawFourPhaseStepper($"rdstep_{(int)node.Id}", node, speedMult);

            // 3. Live Phase & SAN Bars (when started / active / verifying)
            if (isActive || isPaused || isVerifying)
            {
                ImGui.Spacing();
                MsrResearchProgressView.DrawNodePhaseBar(node, worldRpPerSec, speedMult, compact: false);
                if (!isVerifying && (node.HoldsSanData || isActive))
                    MsrResearchProgressView.DrawSanAccumulationBar(node, totalRdPoolTb);
            }

            ImGui.Spacing();

            // 4. Live Stage Readiness & Requirements Checklist
            DrawReadinessChecklist(ctx, node, speedMult, worldRpPerSec, totalRdPoolTb);
        }

        private void DrawReadinessChecklist(
            MsrConsoleContext ctx,
            MsrResearchNode node,
            float speedMult,
            float worldRpPerSec,
            float totalRdPoolTb)
        {
            MsrImGuiWidgets.SectionHeader("PROJECT REQUIREMENTS & LIVE READINESS",
                "Compared against your current World R&D Compute, SAN Pool & WAN", MsrImGuiStyle.AccentCyan);
            ImGui.Spacing();

            _readinessRows.Clear();

            // 1. Prerequisite
            bool prereqOk = node.Prerequisite == MsrResearchNodeId.None;
            string prereqNeeded = "None (Starter Tier 2)";
            string prereqActual = "Ready to research";
            if (!prereqOk)
            {
                MsrResearchNode pre = MsrResearchEngine.GetNode(node.Prerequisite);
                prereqOk = pre != null && pre.Unlocked;
                prereqNeeded = pre != null ? pre.Title : node.Prerequisite.ToString();
                prereqActual = prereqOk ? "Unlocked & Certified" : "Complete prerequisite first";
            }
            _readinessRows.Add(MsrChecklistRow.Create(prereqOk, prereqOk ? "OK" : "LOCKED", "Prerequisite", prereqNeeded, prereqActual));

            // 2. Phase 1 WAN Download
            float rdWanGBps = MsrResearchEngine.TotalWorldRdWanGBps * speedMult;
            float rdIoGBps = MsrResearchEngine.TotalWorldRdStorageIoGBps;
            float effXfer = Mathf.Min(rdWanGBps, rdIoGBps);
            bool wanOk = node.Unlocked || node.Phase > MsrResearchPhase.Downloading || effXfer > 0.001f;
            string dlActual = node.Unlocked || node.Phase > MsrResearchPhase.Downloading
                ? "Completed"
                : effXfer > 0.001f
                    ? $"WAN {rdWanGBps:F2} GB/s · Est. {MsrConsoleFormatters.FormatEta(node.DownloadDatasetGb - node.DownloadDoneGb, effXfer)}"
                    : "Need R&D Group with WAN + Storage";
            _readinessRows.Add(MsrChecklistRow.Create(
                wanOk,
                node.Unlocked || node.Phase > MsrResearchPhase.Downloading ? "DONE" : (wanOk ? "OK" : "NO WAN"),
                "1. WAN Dataset Ingest",
                $"{node.DownloadDatasetGb:F0} GB",
                dlActual));

            // 3. Phase 2 Compute RP
            bool rpOk = node.Unlocked || node.Phase > MsrResearchPhase.Computing || worldRpPerSec > 0.01f;
            string rpActual = node.Unlocked || node.Phase > MsrResearchPhase.Computing
                ? "Completed"
                : worldRpPerSec > 0.01f
                    ? $"{worldRpPerSec:F1} RP/s ({MsrResearchEngine.ContributingGroupCount} cluster) · ETA {MsrConsoleFormatters.FormatResearchEta(node.RemainingRp, worldRpPerSec)}"
                    : "0 RP/s — Enable R&D on an MSR-VE Cluster";
            _readinessRows.Add(MsrChecklistRow.Create(
                rpOk,
                node.Unlocked || node.Phase > MsrResearchPhase.Computing ? "DONE" : (rpOk ? "OK" : "0 RP/s"),
                "2. R&D Compute Work",
                MsrResearchEngine.FormatRp(node.RequiredRp),
                rpActual));

            // 4. Phase 2 SAN Scratch Space
            float remainingSanNeeded = Mathf.Max(0f, node.RequiredStorageTb - node.AccumulatedStorageTb);
            bool sanOk = node.Unlocked || node.Phase >= MsrResearchPhase.Uploading || totalRdPoolTb >= remainingSanNeeded - 0.01f;
            string sanActual = node.Unlocked || node.Phase >= MsrResearchPhase.Uploading
                ? "Purged / Completed"
                : sanOk
                    ? $"{MsrHardwareSpecs.FormatStorageTb(totalRdPoolTb)} free R&D SAN pool"
                    : $"SHORT by {MsrHardwareSpecs.FormatStorageTb(remainingSanNeeded - totalRdPoolTb)} (Pool: {MsrHardwareSpecs.FormatStorageTb(totalRdPoolTb)})";
            _readinessRows.Add(MsrChecklistRow.Create(
                sanOk,
                node.Unlocked || node.Phase >= MsrResearchPhase.Uploading ? "DONE" : (sanOk ? "OK" : "SHORT"),
                "2. R&D SAN Scratch",
                MsrHardwareSpecs.FormatStorageTb(node.RequiredStorageTb),
                sanActual,
                failActualColor: MsrImGuiStyle.StatusErr));

            // 5. Phase 3 Upload & Phase 4 Lab Verify
            float verifyScaled = speedMult > 0.01f ? node.VerificationSeconds / speedMult : node.VerificationSeconds;
            string ulVerActual = node.Unlocked
                ? (node.IsSoftwareNode ? "Active across all MSR-VE Consoles" : "Certified in Electronics Printers")
                : effXfer > 0.001f
                    ? $"Upload ~{MsrConsoleFormatters.FormatEta(node.UploadTelemetryGb - node.UploadDoneGb, effXfer)} · Lab {MsrConsoleFormatters.FormatTimeShort(verifyScaled)}"
                    : $"Needs WAN/SAN for Upload · Lab {MsrConsoleFormatters.FormatTimeShort(verifyScaled)}";
            _readinessRows.Add(MsrChecklistRow.Create(
                node.Unlocked || wanOk,
                node.Unlocked ? "DONE" : (wanOk ? "OK" : "NO WAN"),
                "3–4. Upload & Lab Verify",
                $"{node.UploadTelemetryGb:F0} GB · {MsrConsoleFormatters.FormatTimeShort(verifyScaled)}",
                ulVerActual));

            // 6. Crafting Alloys & Printer Tier (or Software Deployment)
            if (node.IsSoftwareNode)
            {
                _readinessRows.Add(new MsrChecklistRow(
                    "SOFTWARE",
                    MsrImGuiStyle.AccentCyan,
                    "Deployment",
                    "Hypervisor Firmware",
                    "No hardware crafting — applies immediately on certification",
                    MsrImGuiStyle.TextSecondary));
            }
            else
            {
                string prnBadge = node.TargetTier >= 3 ? "T2 MOD" : "T1 PRN";
                _readinessRows.Add(new MsrChecklistRow(
                    prnBadge,
                    MsrImGuiStyle.GetTierVec(node.TargetTier),
                    "Printer & Alloys",
                    node.AlloyHint,
                    node.TargetTier >= 3 ? "Requires Electronics Printer Tier Two Mod" : "Prints in base Electronics Printer",
                    MsrImGuiStyle.TextSecondary));
            }

            MsrImGuiWidgets.StatusChecklistTable(
                "##RdReadinessTbl",
                _readinessRows,
                requirementHeader: "Stage / Requirement",
                neededHeader: "Needed",
                actualHeader: "Current World R&D Capacity",
                widestBadgeHint: "LOCKED");

            if (!node.Unlocked && (MsrResearchEngine.ContributingGroupCount == 0 || !sanOk))
            {
                ImGui.Spacing();
                if (MsrImGuiWidgets.Button("Configure R&D Clusters ->##RdJumpClus", MsrImGuiStyle.TonePrimary))
                    ctx.ResearchSubTab = MsrResearchSubTab.Clusters;
            }
        }

        private void DrawLabVerificationsSection(MsrResearchNode selected, float speedMult)
        {
            MsrImGuiWidgets.SectionHeader("ORBITAL LAB VERIFICATION QUEUE",
                "Independent off-world certification — runs in parallel with active research", MsrImGuiStyle.StatusOk);
            ImGui.Spacing();

            for (int i = 0; i < MsrResearchEngine.Nodes.Length; i++)
            {
                MsrResearchNode vn = MsrResearchEngine.Nodes[i];
                if (vn.Unlocked || vn.Phase != MsrResearchPhase.Verifying) continue;

                MsrImGuiWidgets.FramedCard(
                    $"LabVerifyCard_{(int)vn.Id}",
                    MsrImGuiStyle.CardBg,
                    MsrImGuiStyle.Border,
                    MsrImGuiStyle.StatusOk,
                    3.5f,
                    padR =>
                    {
                        bool isSel = selected != null && selected.Id == vn.Id;
                        const string btnLbl = "Inspect##LabInsp";
                        float btnW = !isSel ? (MsrImGuiWidgets.MeasureButtonWidth(btnLbl) + 4f) : 0f;

                        MsrImGuiWidgets.Badge("4. LAB VERIFYING", MsrImGuiStyle.StatusOk);
                        ImGui.SameLine();
                        MsrImGuiWidgets.TextEllipsis(
                            MsrImGuiStyle.TextPrimary,
                            vn.Title,
                            Mathf.Max(90f, ImGui.GetContentRegionAvail().x - btnW - padR - 12f));

                        if (!isSel)
                        {
                            ImGui.SameLine();
                            MsrImGuiWidgets.AlignRight(btnW + padR, minGap: 6f);
                            if (MsrImGuiWidgets.Button($"{btnLbl}_{(int)vn.Id}", MsrImGuiStyle.ToneDark))
                                _selectedNodeId = vn.Id;
                        }

                        ImGui.Spacing();
                        MsrResearchProgressView.DrawNodePhaseBar(vn, 0f, speedMult, compact: false);
                    });
                ImGui.Spacing();
            }
        }
    }
}
