using ImGuiNET;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Live 5-Step First-Boot Commissioning Checklist rendered on Overview for fresh worlds
    /// (and available on-demand via the "? Guide" toggle after graduation/dismissal).
    /// </summary>
    internal sealed class MsrOverviewCommissioningView
    {
        private readonly MsrCommissioningStep[] _steps = new MsrCommissioningStep[5];

        public void Draw(MsrConsoleContext ctx, MsrNetworkLiveSummary live, ref bool forceShowLocal)
        {
            MsrNetworkSnapshot snap = ctx.Snapshot;
            if (snap == null) return;

            int done = MsrOnboardingAdvisor.EvaluateCommissioning(snap, live, _steps);
            bool allDone = done >= 5;
            Vector4 cardAccent = allDone ? MsrImGuiStyle.StatusOk : MsrImGuiStyle.AccentCyan;
            bool localOnlyHide = forceShowLocal && (MsrHypervisorContext.OnboardingDismissed || MsrOnboardingAdvisor.HasWorldGraduated());

            bool dismissClicked = false;
            bool finishClicked = false;

            MsrImGuiWidgets.FramedCard(
                "OvCommissionGuideCard",
                MsrImGuiStyle.CardBg,
                cardAccent,
                cardAccent,
                4f,
                padR =>
                {
                    string hdrBadge = allDone
                        ? "COMMISSIONING COMPLETE (5 / 5)"
                        : $"COMMISSIONING GUIDE · {done} / 5";
                    MsrImGuiWidgets.Badge(hdrBadge, cardAccent);
                    ImGui.SameLine();

                    string hideLbl = localOnlyHide
                        ? "Hide Guide##OvGuideHideLocal"
                        : allDone
                            ? "Finish & Hide Guide##OvGuideFinish"
                            : "Dismiss Guide##OvGuideDismiss";
                    float hideW = MsrImGuiWidgets.MeasureButtonWidth(hideLbl) + padR;

                    string subTxt = allDone
                        ? "Starter datacenter online — earn your first Credits to permanently retire this guide."
                        : "Complete these 5 steps to bring your first datacenter cluster online.";
                    MsrImGuiWidgets.TextEllipsis(
                        MsrImGuiStyle.TextSecondary,
                        subTxt,
                        Mathf.Max(120f, ImGui.GetContentRegionAvail().x - hideW - 14f));

                    ImGui.SameLine();
                    MsrImGuiWidgets.AlignRight(hideW, minGap: 8f);
                    if (localOnlyHide)
                    {
                        if (MsrImGuiWidgets.Button(hideLbl, MsrImGuiStyle.ToneDark))
                            dismissClicked = true;
                    }
                    else if (ctx.ControlButton(hideLbl, allDone ? MsrImGuiStyle.ToneOk : MsrImGuiStyle.ToneDark))
                    {
                        finishClicked = true;
                    }

                    ImGui.Spacing();
                    MsrImGuiWidgets.UsageBar(
                        done / 5f,
                        $"{done} / 5 Commissioning Steps Complete",
                        cardAccent,
                        height: Mathf.Ceil(MsrImGuiWidgets.LineHeight + 4f));
                });

            if (dismissClicked)
            {
                forceShowLocal = false;
            }
            else if (finishClicked)
            {
                forceShowLocal = false;
                ctx.Motherboard?.SendSetOnboardingDismissed(true);
                ctx.RequestRefresh();
            }

            ImGui.Spacing();

            // Render 5-step checklist strictly OUTSIDE FramedCard (never nest BeginTable inside FramedCard!)
            ImGuiStylePtr st = ImGui.GetStyle();
            float sp = st.ItemSpacing.x;
            float badgeColW = Mathf.Max(82f, MsrImGuiWidgets.MeasureBadgeWidth("STEP 5") + st.CellPadding.x * 2f + 6f);

            float maxActionW = MsrImGuiWidgets.MeasureButtonWidth("Auto-Create Starter Cluster");
            for (int i = 0; i < _steps.Length; i++)
            {
                MsrCommissioningStep s = _steps[i];
                if (s.IsComplete || string.IsNullOrEmpty(s.PrimaryLabel)) continue;
                float w = MsrImGuiWidgets.MeasureButtonWidth(s.PrimaryLabel);
                if (!string.IsNullOrEmpty(s.SecondaryLabel))
                    w += sp + MsrImGuiWidgets.MeasureButtonWidth(s.SecondaryLabel);
                if (w > maxActionW) maxActionW = w;
            }
            float actionColW = maxActionW + st.CellPadding.x * 2f + 6f;

            ImGuiTableFlags tblFlags = ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.BordersOuter | ImGuiTableFlags.RowBg |
                                       ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.PadOuterX;
            if (ImGui.BeginTable("##OvCommissionTbl", 4, tblFlags))
            {
                ImGui.TableSetupColumn("Step", ImGuiTableColumnFlags.WidthFixed, badgeColW);
                ImGui.TableSetupColumn("Milestone", ImGuiTableColumnFlags.WidthStretch, 1.05f);
                ImGui.TableSetupColumn("Live Status / Hint", ImGuiTableColumnFlags.WidthStretch, 1.65f);
                ImGui.TableSetupColumn("Action", ImGuiTableColumnFlags.WidthFixed, actionColW);

                float rowH = Mathf.Ceil(MsrImGuiWidgets.FrameHeight + 6f);
                int firstIncomplete = -1;
                for (int i = 0; i < _steps.Length; i++)
                {
                    if (!_steps[i].IsComplete)
                    {
                        firstIncomplete = i;
                        break;
                    }
                }

                for (int i = 0; i < _steps.Length; i++)
                {
                    MsrCommissioningStep step = _steps[i];
                    bool isNext = !step.IsComplete && i == firstIncomplete;

                    ImGui.PushID(step.StepNumber);
                    ImGui.TableNextRow(ImGuiTableRowFlags.None, rowH);

                    ImGui.TableSetColumnIndex(0);
                    string bTxt = step.IsComplete ? "DONE" : $"STEP {step.StepNumber}";
                    Vector4 bCol = step.IsComplete ? MsrImGuiStyle.StatusOk
                                 : isNext ? MsrImGuiStyle.AccentOrange
                                 : MsrImGuiStyle.TextMuted;
                    MsrImGuiWidgets.Badge(bTxt, bCol);

                    ImGui.TableSetColumnIndex(1);
                    Vector4 titleCol = step.IsComplete ? MsrImGuiStyle.TextSecondary
                                     : isNext ? MsrImGuiStyle.TextPrimary
                                     : MsrImGuiStyle.TextSecondary;
                    MsrImGuiWidgets.TextEllipsis(titleCol, step.Title);

                    ImGui.TableSetColumnIndex(2);
                    Vector4 hintCol = step.IsComplete ? MsrImGuiStyle.StatusOk
                                    : isNext ? MsrImGuiStyle.StatusWarn
                                    : MsrImGuiStyle.TextMuted;
                    MsrImGuiWidgets.TextEllipsis(hintCol, step.StatusHint);

                    ImGui.TableSetColumnIndex(3);
                    if (!step.IsComplete && !string.IsNullOrEmpty(step.PrimaryLabel) && step.OnPrimary != null)
                    {
                        MsrButtonTone tone = step.PrimaryEmphasized ? MsrImGuiStyle.ToneOrange
                                           : isNext ? MsrImGuiStyle.TonePrimary
                                           : MsrImGuiStyle.ToneDark;
                        bool clicked = step.PrimaryRequiresControl
                            ? ctx.ControlButton($"{step.PrimaryLabel}##cm1_{step.StepNumber}", tone)
                            : MsrImGuiWidgets.Button($"{step.PrimaryLabel}##cm1_{step.StepNumber}", tone);
                        if (clicked)
                            step.OnPrimary(ctx);

                        if (!string.IsNullOrEmpty(step.SecondaryLabel) && step.OnSecondary != null)
                        {
                            ImGui.SameLine();
                            if (MsrImGuiWidgets.Button($"{step.SecondaryLabel}##cm2_{step.StepNumber}", MsrImGuiStyle.ToneDark))
                                step.OnSecondary(ctx);
                        }
                    }
                    else if (step.IsComplete)
                    {
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.StatusOk, "Complete");
                    }
                    else
                    {
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "—");
                    }

                    ImGui.PopID();
                }

                ImGui.EndTable();
            }
        }
    }
}
