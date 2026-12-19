using System;
using ImGuiNET;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Editable policy state shared between the live Cluster <c>Policies</c> sub-tab and the
    /// guided <c>Create Cluster</c> setup modal.
    /// </summary>
    internal struct MsrClusterPolicyDraft
    {
        public int ColorIndex;
        public MsrClusterRole Role;
        public MsrClusterHaPolicy HaPolicy;
        public MsrClusterDrsMode DrsMode;
        public int OvercommitRatio;
        public MsrPlacementPolicy PlacementPolicy;
        public float SanThinRatio;

        public static MsrClusterPolicyDraft CreateDefault(bool autoDrsUnlocked)
        {
            return new MsrClusterPolicyDraft
            {
                ColorIndex = -1,
                Role = MsrClusterRole.Production,
                HaPolicy = MsrClusterHaPolicy.AutoQuorum,
                DrsMode = autoDrsUnlocked ? MsrClusterDrsMode.AutoLatencyAware : MsrClusterDrsMode.Manual,
                OvercommitRatio = MsrHypervisorEngine.DefaultOvercommitRatio,
                PlacementPolicy = MsrHypervisorEngine.DefaultPlacementPolicy,
                SanThinRatio = MsrHypervisorEngine.DefaultSanThinRatio
            };
        }

        public void ApplyRecommended(bool autoDrsUnlocked)
        {
            HaPolicy = MsrClusterHaPolicy.AutoQuorum;
            DrsMode = autoDrsUnlocked ? MsrClusterDrsMode.AutoLatencyAware : MsrClusterDrsMode.Manual;
            OvercommitRatio = 2;
            PlacementPolicy = MsrPlacementPolicy.Balanced;
            SanThinRatio = 1.0f;
        }

        public void ApplyDedicated(bool autoDrsUnlocked)
        {
            HaPolicy = MsrClusterHaPolicy.AutoQuorum;
            DrsMode = autoDrsUnlocked ? MsrClusterDrsMode.AutoLatencyAware : MsrClusterDrsMode.Manual;
            OvercommitRatio = 1;
            PlacementPolicy = MsrPlacementPolicy.Balanced;
            SanThinRatio = 1.0f;
        }

        public void ApplyHighDensity(bool autoDrsUnlocked)
        {
            HaPolicy = MsrClusterHaPolicy.AutoQuorum;
            DrsMode = autoDrsUnlocked ? MsrClusterDrsMode.AutoLatencyAware : MsrClusterDrsMode.Manual;
            OvercommitRatio = 4;
            PlacementPolicy = MsrPlacementPolicy.Consolidated;
            SanThinRatio = 1.5f;
        }
    }

    internal readonly struct MsrSegmentedChoice<T>
    {
        public readonly string Label;
        public readonly T Value;
        public readonly string Hint;
        public readonly bool Warn;

        public MsrSegmentedChoice(string label, T value, string hint = null, bool warn = false)
        {
            Label = label;
            Value = value;
            Hint = hint;
            Warn = warn;
        }
    }

    /// <summary>
    /// Reusable Cluster Policy Editor component powering both <see cref="MsrVeClusterPoliciesView"/>
    /// and <see cref="MsrClusterCreatePopup"/>. Uses calm 2-column setting rows and 1-click segmented
    /// controls instead of stacked dropdown walls or hidden "Advanced" toggles.
    /// </summary>
    internal static class MsrClusterPolicyEditor
    {
        private static readonly MsrSegmentedChoice<MsrClusterHaPolicy>[] HaChoices =
        {
            new MsrSegmentedChoice<MsrClusterHaPolicy>("Auto 3-Node Quorum", MsrClusterHaPolicy.AutoQuorum,
                "Automatically fails VMs over to surviving hosts when >= 3 nodes maintain quorum."),
            new MsrSegmentedChoice<MsrClusterHaPolicy>("Disabled", MsrClusterHaPolicy.Disabled,
                "No automatic failover — downed host VMs stay offline until manually recovered.", warn: true)
        };

        private static readonly MsrSegmentedChoice<MsrClusterDrsMode>[] DrsChoices =
        {
            new MsrSegmentedChoice<MsrClusterDrsMode>("Auto-DRS (15s)", MsrClusterDrsMode.AutoLatencyAware,
                "Periodically rebalances troubled VMs across equal-or-faster clock-tier hosts (15 s anti-thrash)."),
            new MsrSegmentedChoice<MsrClusterDrsMode>("Manual", MsrClusterDrsMode.Manual,
                "VMs stay on their assigned hosts until you migrate or rebalance manually.")
        };

        private static readonly MsrSegmentedChoice<int>[] OvercommitChoices =
        {
            new MsrSegmentedChoice<int>("1:1 Ded",   1, "Zero CPU overcommit — strict 1:1 dedicated physical cores."),
            new MsrSegmentedChoice<int>("2:1 Rec",   2, "Recommended 2:1 vCPU:pCPU balance for mixed workloads."),
            new MsrSegmentedChoice<int>("4:1 Dense", 4, "High-density 4:1 overcommit — watch CPU delay under heavy peaks.", warn: true),
            new MsrSegmentedChoice<int>("6:1 Max",   6, "Extreme 6:1 overcommit — severe contention risk on busy hosts.", warn: true)
        };

        private static readonly MsrSegmentedChoice<MsrPlacementPolicy>[] PackingChoices =
        {
            new MsrSegmentedChoice<MsrPlacementPolicy>("Balanced", MsrPlacementPolicy.Balanced,
                "Spreads VMs evenly across online hosts to minimize contention and thermals."),
            new MsrSegmentedChoice<MsrPlacementPolicy>("Consolidated", MsrPlacementPolicy.Consolidated,
                "Packs VMs tightly up to ~80% per host to leave spare hosts cooler/idle.")
        };

        private static readonly MsrSegmentedChoice<float>[] SanThinChoices =
        {
            new MsrSegmentedChoice<float>("1:1 Thick", 1.0f, "Strict physical SAN reservation — zero thin-pool risk."),
            new MsrSegmentedChoice<float>("1.5:1",     1.5f, "Moderate 1.5x virtual SAN over-provisioning."),
            new MsrSegmentedChoice<float>("2:1",       2.0f, "Aggressive 2x thin SAN — monitor live utilization.", warn: true),
            new MsrSegmentedChoice<float>("3:1",       3.0f, "Maximum 3x thin SAN — pool stall risk if VMs expand.", warn: true)
        };

        /// <summary>
        /// Draws a clean 2-column enterprise setting row: label + muted subtitle on the left,
        /// right-aligned control strip on the right.
        /// </summary>
        public static void DrawSettingRow(
            string title,
            string description,
            float availW,
            float controlWidth,
            Action drawControl,
            bool dividerBelow = true)
        {
            float startX = ImGui.GetCursorPosX();
            float startY = ImGui.GetCursorPosY();
            float lh = MsrImGuiWidgets.LineHeight;
            float ctrlH = ImGui.GetFrameHeight();

            float ctrlReserve = Mathf.Min(controlWidth, availW * 0.62f);
            float labelBudget = Mathf.Max(140f, availW - ctrlReserve - 16f);

            // Center single-line title or align 2-line title+description cleanly against the control height
            bool hasDesc = !string.IsNullOrEmpty(description);
            float textBlockH = hasDesc ? (lh * 2f + 2f) : lh;
            float rowH = Mathf.Max(ctrlH, textBlockH);

            float txtOffsetY = Mathf.Floor((rowH - textBlockH) * 0.5f);
            float ctrlOffsetY = Mathf.Floor((rowH - ctrlH) * 0.5f);

            ImGui.SetCursorPos(new Vector2(startX, startY + txtOffsetY));
            MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextPrimary, title, labelBudget);
            if (hasDesc)
            {
                ImGui.SetCursorPos(new Vector2(startX, startY + txtOffsetY + lh + 2f));
                MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextMuted, description, labelBudget);
            }

            float ctrlX = startX + Mathf.Max(labelBudget + 12f, availW - controlWidth);
            ImGui.SetCursorPos(new Vector2(ctrlX, startY + ctrlOffsetY));
            drawControl?.Invoke();

            ImGui.SetCursorPos(new Vector2(startX, startY + rowH + 4f));
            if (dividerBelow)
            {
                Vector2 p = ImGui.GetCursorScreenPos();
                ImGui.GetWindowDrawList().AddLine(
                    p,
                    new Vector2(p.x + availW, p.y),
                    MsrImGuiStyle.WithAlpha(MsrImGuiStyle.BorderSubtle, 0.55f),
                    1f);
                ImGui.Dummy(new Vector2(0f, 3f));
            }
        }

        public static float MeasureSegmented<T>(MsrSegmentedChoice<T>[] choices)
        {
            if (choices == null || choices.Length == 0) return 0f;
            float total = 0f;
            for (int i = 0; i < choices.Length; i++)
            {
                if (i > 0) total += 4f;
                total += MsrImGuiWidgets.MeasureButtonWidth(choices[i].Label);
            }
            return total;
        }

        public static bool DrawSegmented<T>(
            string id,
            MsrSegmentedChoice<T>[] choices,
            T current,
            bool readOnly,
            out T next,
            Func<T, T, bool> equals = null)
        {
            next = current;
            if (choices == null || choices.Length == 0) return false;
            bool changed = false;

            ImGui.PushID(id);
            for (int i = 0; i < choices.Length; i++)
            {
                if (i > 0) ImGui.SameLine(0f, 4f);
                MsrSegmentedChoice<T> c = choices[i];
                bool isCur = equals != null ? equals(current, c.Value) : Equals(current, c.Value);
                MsrButtonTone tone = isCur
                    ? (c.Warn ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.TonePrimary)
                    : MsrImGuiStyle.ToneDark;

                bool clicked = readOnly
                    ? false
                    : MsrImGuiWidgets.Button($"{c.Label}##seg_{i}", tone);
                if (readOnly)
                {
                    ImGui.BeginDisabled(true);
                    MsrImGuiWidgets.Button($"{c.Label}##seg_{i}", tone);
                    ImGui.EndDisabled();
                }

                if (!string.IsNullOrEmpty(c.Hint) && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                    MsrImGuiWidgets.SetHoverHint(c.Hint, c.Warn ? MsrHintTone.Warn : MsrHintTone.Info, "POLICY");

                if (clicked && !isCur)
                {
                    next = c.Value;
                    changed = true;
                }
            }
            ImGui.PopID();
            return changed;
        }

        /// <summary>
        /// Draws a compact 1-row inline 16-color swatch picker (+ Default/Auto reset chip) for UI-only cluster colors.
        /// </summary>
        public static bool DrawInlineColorStrip(string id, int currentColorIndex, bool readOnly, out int pickedColorIndex)
        {
            pickedColorIndex = currentColorIndex;
            bool changed = false;

            float swatchSz = ImGui.GetFrameHeight();
            const float gap = 4f;
            float defW = MsrImGuiWidgets.MeasureButtonWidth("Auto");

            ImGui.PushID(id);
            bool isAuto = !MsrPaintColors.IsValid(currentColorIndex);
            if (readOnly) ImGui.BeginDisabled(true);
            if (MsrImGuiWidgets.Button("Auto##ColAuto", isAuto ? MsrImGuiStyle.TonePrimary : MsrImGuiStyle.ToneDark, minWidth: defW))
            {
                if (!isAuto)
                {
                    pickedColorIndex = -1;
                    changed = true;
                }
            }
            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                MsrImGuiWidgets.SetHoverHint("Default automatic cluster accent color.", MsrHintTone.Info, "COLOR");

            ImDrawListPtr dl = ImGui.GetWindowDrawList();
            for (int i = 0; i < MsrPaintColors.Count; i++)
            {
                // Subtle spacer separating the 12 Standard colors from the 4 Metallic swatches
                ImGui.SameLine(0f, i == MsrPaintColors.FirstMetallicIndex ? gap + 6f : gap);

                if (i == MsrPaintColors.FirstMetallicIndex)
                {
                    Vector2 sepP = ImGui.GetCursorScreenPos();
                    dl.AddLine(
                        new Vector2(sepP.x - 4f, sepP.y + 3f),
                        new Vector2(sepP.x - 4f, sepP.y + swatchSz - 3f),
                        MsrImGuiStyle.WithAlpha(MsrImGuiStyle.Border, 0.75f),
                        1f);
                }

                Vector2 pos = ImGui.GetCursorScreenPos();
                ImGui.PushID(i);
                bool clicked = ImGui.InvisibleButton("##SwCell", new Vector2(swatchSz, swatchSz));
                bool hovered = ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled);
                ImGui.PopID();

                Vector2 pad = new Vector2(2f, 2f);
                MsrPaintColors.DrawSwatchChip(dl, pos + pad, pos + new Vector2(swatchSz, swatchSz) - pad, i, 3f);

                bool sel = currentColorIndex == i;
                if (sel)
                    dl.AddRect(pos, pos + new Vector2(swatchSz, swatchSz), MsrImGuiStyle.ToU32(MsrImGuiStyle.AccentOrange), 4f, 2f);
                else if (hovered && !readOnly)
                    dl.AddRect(pos, pos + new Vector2(swatchSz, swatchSz), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextPrimary), 4f, 1.5f);

                if (hovered)
                    MsrImGuiWidgets.SetHoverHint(
                        $"Cluster UI Color: {MsrPaintColors.GetDisplayName(i)} (UI accent only — does not paint 3D hardware)",
                        MsrHintTone.Info,
                        MsrPaintColors.IsMetallic(i) ? "METALLIC" : "COLOR");

                if (!readOnly && clicked && !sel)
                {
                    pickedColorIndex = i;
                    changed = true;
                }
            }

            if (readOnly) ImGui.EndDisabled();
            ImGui.PopID();
            return changed;
        }

        /// <summary>
        /// Draws two side-by-side selectable Cluster Role cards (Production vs R&amp;D Lab).
        /// </summary>
        public static bool DrawRoleCards(
            string id,
            MsrClusterRole currentRole,
            bool rdLocked,
            int blockingContracts,
            bool readOnly,
            float availW,
            out MsrClusterRole nextRole)
        {
            nextRole = currentRole;
            bool changed = false;

            const float gap = 10f;
            float cardW = Mathf.Max(160f, Mathf.Floor((availW - gap) * 0.5f));
            float lh = MsrImGuiWidgets.LineHeight;
            float cardH = Mathf.Ceil(lh * 2f + 18f);

            ImGui.PushID(id);
            bool prodSel = currentRole != MsrClusterRole.ResearchLab;
            bool labSel = currentRole == MsrClusterRole.ResearchLab;

            if (DrawRoleCard(
                    "##RoleProd",
                    "Production Cluster",
                    "Hosts client SLA, Batch & Dedicated contracts with HA/DRS.",
                    MsrImGuiStyle.UnitCompute,
                    selected: prodSel,
                    disabled: readOnly,
                    cardW, cardH) && !prodSel)
            {
                nextRole = MsrClusterRole.Production;
                changed = true;
            }

            ImGui.SameLine(0f, gap);

            string labSub = rdLocked
                ? $"Locked in Production ({blockingContracts} active/migrating contract(s))."
                : "Dedicated to living Hardware & Software R&D workers (contracts disabled).";
            if (DrawRoleCard(
                    "##RoleLab",
                    "R&D Research Lab",
                    labSub,
                    MsrImGuiStyle.AccentCyan,
                    selected: labSel,
                    disabled: readOnly || (!labSel && rdLocked),
                    cardW, cardH) && !labSel)
            {
                nextRole = MsrClusterRole.ResearchLab;
                changed = true;
            }
            if (!labSel && rdLocked && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                MsrImGuiWidgets.SetHoverHint($"Evacuate or finish {blockingContracts} contract(s) before switching this cluster to R&D Lab.", MsrHintTone.Warn, "LOCK");

            ImGui.PopID();
            return changed;
        }

        private static bool DrawRoleCard(
            string id,
            string title,
            string subtitle,
            Vector4 accent,
            bool selected,
            bool disabled,
            float w,
            float h)
        {
            Vector2 pos = ImGui.GetCursorScreenPos();
            Vector2 max = pos + new Vector2(w, h);
            if (disabled) ImGui.BeginDisabled(true);
            bool clicked = ImGui.InvisibleButton(id, new Vector2(w, h));
            bool hovered = ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled);
            if (disabled) ImGui.EndDisabled();

            ImDrawListPtr dl = ImGui.GetWindowDrawList();
            Vector4 bg = selected ? MsrImGuiStyle.CardSelectedBg
                       : (hovered && !disabled) ? MsrImGuiStyle.CardHoverBg
                       : MsrImGuiStyle.CardBg;
            Vector4 bdr = selected ? accent
                        : (hovered && !disabled) ? MsrImGuiStyle.Border
                        : MsrImGuiStyle.BorderSubtle;

            dl.AddRectFilled(pos, max, MsrImGuiStyle.ToU32(bg), 5f);
            dl.AddRect(pos, max, MsrImGuiStyle.ToU32(bdr), 5f, selected ? 1.8f : 1f);
            if (selected)
                dl.AddRectFilled(pos + new Vector2(1f, 5f), new Vector2(pos.x + 4.5f, max.y - 5f), MsrImGuiStyle.ToU32(accent), 2f);

            float lh = MsrImGuiWidgets.LineHeight;
            float tx = pos.x + 12f;
            float ty = pos.y + 8f;

            string badge = selected ? "ACTIVE" : (disabled ? "LOCKED" : string.Empty);
            float badgeW = string.IsNullOrEmpty(badge) ? 0f : (ImGui.CalcTextSize(badge).x + 14f);
            Vector4 titleCol = selected ? accent : (disabled ? MsrImGuiStyle.TextMuted : MsrImGuiStyle.TextPrimary);
            dl.AddText(new Vector2(tx, ty), MsrImGuiStyle.ToU32(titleCol),
                MsrImGuiWidgets.TruncateToWidth(title, Mathf.Max(60f, w - 22f - badgeW)));

            if (!string.IsNullOrEmpty(badge))
            {
                Vector4 bc = selected ? accent : MsrImGuiStyle.StatusWarn;
                float bx = max.x - badgeW - 8f;
                dl.AddRectFilled(new Vector2(bx, ty - 1f), new Vector2(max.x - 8f, ty + lh + 1f), MsrImGuiStyle.WithAlpha(bc, 0.16f), 3f);
                dl.AddText(new Vector2(bx + 6f, ty), MsrImGuiStyle.ToU32(bc), badge);
            }

            dl.AddText(new Vector2(tx, ty + lh + 4f), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextMuted),
                MsrImGuiWidgets.TruncateToWidth(subtitle, Mathf.Max(60f, w - 22f)));

            return !disabled && clicked;
        }

        /// <summary>
        /// Draws the unified HA Quorum, Auto-DRS, vCPU Overcommit, Host Packing, and SAN Provisioning rows.
        /// Returns true if any field on <paramref name="draft"/> changed.
        /// </summary>
        public static bool DrawPolicyRows(
            string id,
            ref MsrClusterPolicyDraft draft,
            bool readOnly,
            bool drsUnlocked,
            float availW,
            string haHintOverride = null,
            Action onJumpResearchAutoDrs = null,
            int dedicatedMaxOvercommit = 0)
        {
            bool anyChanged = false;
            ImGui.PushID(id);

            // 1. HA Failover Policy
            float haW = MeasureSegmented(HaChoices);
            MsrClusterHaPolicy curHa = draft.HaPolicy;
            MsrClusterHaPolicy newHa = curHa;
            bool haCh = false;
            DrawSettingRow(
                "High Availability (HA)",
                haHintOverride ?? "Automatic failover requires >= 3 Compute hosts maintaining quorum.",
                availW, haW,
                () => { haCh = DrawSegmented("ha", HaChoices, curHa, readOnly, out newHa); });
            if (haCh) { draft.HaPolicy = newHa; anyChanged = true; }

            // 2. Auto-DRS Balancing
            if (drsUnlocked)
            {
                float drsW = MeasureSegmented(DrsChoices);
                MsrClusterDrsMode curDrs = draft.DrsMode;
                MsrClusterDrsMode newDrs = curDrs;
                bool drsCh = false;
                DrawSettingRow(
                    "Auto-DRS Balancing",
                    "Automatic clock-tier-aware VM rebalancing every 15 s under load.",
                    availW, drsW,
                    () => { drsCh = DrawSegmented("drs", DrsChoices, curDrs, readOnly, out newDrs); });
                if (drsCh) { draft.DrsMode = newDrs; anyChanged = true; }
            }
            else
            {
                string lockTxt = "Locked · T2 Auto-DRS";
                float jumpW = onJumpResearchAutoDrs != null ? (MsrImGuiWidgets.MeasureButtonWidth("Research ->") + 8f) : 0f;
                float drsLockW = MsrKit.MeasureTag(lockTxt) + jumpW;
                DrawSettingRow(
                    "Auto-DRS Balancing",
                    "Manual placement until Tier-2 Auto-DRS is researched in the Tech Tree.",
                    availW, drsLockW,
                    () =>
                    {
                        MsrKit.CellAlignToFrame(MsrKit.PillHeight);
                        MsrKit.Tag(lockTxt, MsrTone.Warn);
                        if (onJumpResearchAutoDrs != null)
                        {
                            ImGui.SameLine(0f, 8f);
                            if (MsrImGuiWidgets.Button("Research ->##JumpAutoDrsPol", MsrImGuiStyle.ToneOrange))
                                onJumpResearchAutoDrs();
                        }
                    });
            }

            // 3. vCPU Overcommit Cap (single unified segmented row — no duplicate basic/advanced dropdowns!)
            float ovcW = MeasureSegmented(OvercommitChoices);
            int curOvc = MsrHypervisorEngine.NormalizeOvercommitRatio(draft.OvercommitRatio);
            int newOvc = curOvc;
            bool ovcCh = false;
            string ovcDesc = dedicatedMaxOvercommit > 0 && curOvc > dedicatedMaxOvercommit
                ? $"FLOOR VIOLATION: Active Dedicated Lease requires <= {dedicatedMaxOvercommit}:1!"
                : "Maximum virtual-to-physical CPU ratio (1:1 Dedicated up to 6:1 High-Density).";
            DrawSettingRow(
                "vCPU Overcommit",
                ovcDesc,
                availW, ovcW,
                () => { ovcCh = DrawSegmented("ovc", OvercommitChoices, curOvc, readOnly, out newOvc); });
            if (ovcCh) { draft.OvercommitRatio = newOvc; anyChanged = true; }

            // 4. Host Packing Strategy
            float packW = MeasureSegmented(PackingChoices);
            MsrPlacementPolicy curPack = draft.PlacementPolicy;
            MsrPlacementPolicy newPack = curPack;
            bool packCh = false;
            DrawSettingRow(
                "Host Packing",
                "Controls whether new VMs spread evenly or consolidate onto fewer hosts.",
                availW, packW,
                () => { packCh = DrawSegmented("pack", PackingChoices, curPack, readOnly, out newPack); });
            if (packCh) { draft.PlacementPolicy = newPack; anyChanged = true; }

            // 5. SAN Thin Provisioning
            float sanW = MeasureSegmented(SanThinChoices);
            float curSan = MsrHypervisorEngine.NormalizeSanThinRatio(draft.SanThinRatio);
            float newSan = curSan;
            bool sanCh = false;
            DrawSettingRow(
                "SAN Provisioning",
                "Allows virtual SAN allocations beyond physical SSD capacity (watch live fill).",
                availW, sanW,
                () =>
                {
                    sanCh = DrawSegmented("san", SanThinChoices, curSan, readOnly, out newSan,
                        equals: (a, b) => Mathf.Abs(a - b) < 0.08f);
                },
                dividerBelow: false);
            if (sanCh) { draft.SanThinRatio = newSan; anyChanged = true; }

            ImGui.PopID();
            return anyChanged;
        }
    }
}
