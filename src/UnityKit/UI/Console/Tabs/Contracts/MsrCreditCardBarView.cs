using System;
using System.Collections.Generic;
using Assets.Scripts.Inventory;
using ImGuiNET;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Slim single-row Credit Card payout bar (for normal balances) that expands into a
    /// prominent SLA Debt settlement banner whenever Datacenter AccountCredits &lt; 0.
    /// </summary>
    internal sealed class MsrCreditCardBarView
    {
        private long _selectedCreditCardId;

        public void Reset()
        {
            _selectedCreditCardId = 0L;
        }

        public void Draw(MsrConsoleContext ctx, ref MsrTimedBanner feedback)
        {
            long availCredits = MsrHypervisorEngine.AccountCredits;
            List<MsrCarriedCreditCard> cards = MsrCreditCardPayout.ScanCarriedCards(InventoryManager.ParentHuman);

            if (availCredits < 0L)
            {
                DrawDebtBanner(ctx, -availCredits, cards, ref feedback);
                return;
            }

            DrawCompactPayoutStrip(ctx, availCredits, cards, ref feedback);
        }

        private void DrawDebtBanner(
            MsrConsoleContext ctx,
            long debtOwed,
            List<MsrCarriedCreditCard> cards,
            ref MsrTimedBanner feedback)
        {
            long totalCardBal = MsrCreditCardPayout.ComputeTotalBalance(cards);
            MsrCarriedCreditCard debtCard = PickBestDebtCard(cards);

            string debtBody =
                $"You owe {debtOwed:N0} Cr in unpaid SLA breach damages. Incoming contract payouts automatically pay down this debt — or settle it in full now from a carried Credit Card.";
            MsrTimedBanner localFeedback = feedback;

            MsrImGuiWidgets.InfoBox(
                "CreditCardPayoutBarDebt",
                $"Outstanding SLA Breach Debt   —   Account Balance: {-debtOwed:N0} Cr",
                debtBody,
                MsrImGuiStyle.StatusErr,
                badgeText: "SLA DEBT",
                drawFooter: () =>
                {
                    if (cards.Count == 0)
                    {
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted,
                            $"Carry a Credit Card with at least {debtOwed:N0} Cr to settle your SLA debt in full.");
                        return;
                    }

                    if (cards.Count > 1)
                    {
                        string comboPrev = MsrCreditCardPayout.FormatCardOption(debtCard);
                        if (MsrImGuiWidgets.BeginAutoCombo("##DebtCreditCardPicker", comboPrev, minWidth: 260f, maxWidth: 460f))
                        {
                            for (int i = 0; i < cards.Count; i++)
                            {
                                MsrCarriedCreditCard c = cards[i];
                                bool isCur = c.ReferenceId == debtCard.ReferenceId;
                                if (ImGui.Selectable($"{MsrCreditCardPayout.FormatCardOption(c)}##dcc_{c.ReferenceId}", isCur))
                                {
                                    _selectedCreditCardId = c.ReferenceId;
                                    debtCard = c;
                                }
                            }
                            ImGui.EndCombo();
                        }
                        ImGui.SameLine();
                    }

                    if (debtCard != null && debtCard.CurrentCredits >= debtOwed)
                    {
                        string payLbl = cards.Count == 1
                            ? $"Pay Full Debt ({debtOwed:N0} Cr)##cc_paydebt"
                            : $"Pay Full Debt from Card ({debtOwed:N0} Cr)##cc_paydebt";
                        if (ctx.ControlButton(payLbl, MsrImGuiStyle.ToneOk))
                        {
                            ctx.Motherboard.SendPayDebtFromCards(new[] { debtCard.ReferenceId });
                            localFeedback.Show($"Paid {debtOwed:N0} Cr SLA debt in full from {debtCard.LocationLabel} ({debtCard.CardLabel}).", 5.0f, MsrImGuiStyle.StatusOk);
                            ctx.RequestRefresh();
                        }
                    }
                    else if (cards.Count > 1 && totalCardBal >= debtOwed)
                    {
                        if (ctx.ControlButton($"Pay Full Debt Across {cards.Count} Cards ({debtOwed:N0} Cr)##cc_paydebt_all", MsrImGuiStyle.ToneOrange))
                        {
                            var orderedIds = new List<long>(cards.Count);
                            if (debtCard != null && debtCard.CurrentCredits > 0) orderedIds.Add(debtCard.ReferenceId);
                            for (int i = 0; i < cards.Count; i++)
                            {
                                if (cards[i].CurrentCredits > 0 && (debtCard == null || cards[i].ReferenceId != debtCard.ReferenceId))
                                    orderedIds.Add(cards[i].ReferenceId);
                            }

                            if (orderedIds.Count > 0)
                            {
                                ctx.Motherboard.SendPayDebtFromCards(orderedIds.ToArray());
                                localFeedback.Show($"Paid {debtOwed:N0} Cr SLA debt in full across {orderedIds.Count} carried Credit Cards.", 5.0f, MsrImGuiStyle.StatusOk);
                                ctx.RequestRefresh();
                            }
                        }
                    }
                    else
                    {
                        long shortBy = debtOwed - totalCardBal;
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.StatusWarn,
                            $"Carried Credit Card balance: {totalCardBal:N0} / {debtOwed:N0} Cr (need +{shortBy:N0} Cr more to pay debt in full).");
                    }
                });

            feedback = localFeedback;
        }

        private void DrawCompactPayoutStrip(
            MsrConsoleContext ctx,
            long availCredits,
            List<MsrCarriedCreditCard> cards,
            ref MsrTimedBanner feedback)
        {
            if (cards.Count == 0)
            {
                MsrImGuiWidgets.FramedCard(
                    "CreditCardStripEmpty",
                    MsrImGuiStyle.CardBg,
                    MsrImGuiStyle.BorderSubtle,
                    MsrImGuiStyle.TextMuted,
                    4f,
                    padR =>
                    {
                        MsrImGuiWidgets.Badge("NO CARD", MsrImGuiStyle.TextMuted);
                        ImGui.SameLine();
                        MsrImGuiWidgets.TextEllipsis(
                            MsrImGuiStyle.TextSecondary,
                            $"Carry a Credit Card (Hands, Uniform, Suit, Belt, or Backpack) to withdraw Datacenter Credits ({availCredits:N0} Cr banked · 100k Cr cap/card).",
                            Mathf.Max(120f, ImGui.GetContentRegionAvail().x - padR));
                    });
                return;
            }

            long totalFreeRoom = MsrCreditCardPayout.ComputeTotalFreeRoom(cards);
            MsrCarriedCreditCard selected = PickBestPayoutCard(cards, totalFreeRoom);

            string badgeTxt = cards.Count == 1
                ? (selected.IsFull ? "CARD FULL" : "CREDIT CARD")
                : (totalFreeRoom <= 0 ? "ALL FULL" : $"{cards.Count} CARDS");
            Vector4 accent = totalFreeRoom <= 0 ? MsrImGuiStyle.StatusWarn
                           : availCredits > 0L ? MsrImGuiStyle.StatusOk
                           : MsrImGuiStyle.AccentCyan;

            MsrTimedBanner localFeedback = feedback;

            MsrImGuiWidgets.FramedCard(
                "CreditCardStrip",
                MsrImGuiStyle.CardBg,
                MsrImGuiStyle.Border,
                accent,
                4f,
                padR =>
                {
                    float sp = ImGui.GetStyle().ItemSpacing.x;
                    long maxToSelected = Math.Min(availCredits, (long)selected.FreeRoom);
                    long maxToAll = Math.Min(availCredits, totalFreeRoom);

                    bool show1k = maxToSelected > 1000L;
                    bool show10k = maxToSelected > 10000L;
                    bool showMax = maxToSelected > 0L;
                    bool showFillAll = cards.Count > 1 && maxToAll > 0L && maxToAll > maxToSelected;

                    string maxLbl = cards.Count == 1
                        ? $"Withdraw Max ({maxToSelected:N0} Cr)##cc_max"
                        : $"Withdraw ({maxToSelected:N0} Cr)##cc_max";
                    string fillAllLbl = $"Fill All ({maxToAll:N0} Cr)##cc_fillall";

                    float rightW = 0f;
                    if (show1k) rightW += MsrImGuiWidgets.MeasureButtonWidth("+1k##cc_1k") + sp;
                    if (show10k) rightW += MsrImGuiWidgets.MeasureButtonWidth("+10k##cc_10k") + sp;
                    if (showMax) rightW += MsrImGuiWidgets.MeasureButtonWidth(maxLbl);
                    if (showFillAll) rightW += (showMax ? sp : 0f) + MsrImGuiWidgets.MeasureButtonWidth(fillAllLbl);

                    string emptyActionMsg = null;
                    if (!showMax && !showFillAll)
                    {
                        emptyActionMsg = availCredits <= 0L
                            ? "Earn Credits from Contracts to withdraw"
                            : "All cards full (100k max)";
                        rightW = ImGui.CalcTextSize(emptyActionMsg).x + 6f;
                    }

                    MsrImGuiWidgets.Badge(badgeTxt, accent);
                    ImGui.SameLine();

                    float leftAvail = Mathf.Max(120f, ImGui.GetContentRegionAvail().x - rightW - padR - 14f);
                    if (cards.Count > 1)
                    {
                        string comboPrev = MsrCreditCardPayout.FormatCardOption(selected);
                        float comboW = Mathf.Clamp(MsrImGuiWidgets.MeasureComboWidth(comboPrev, 220f, 360f), 140f, leftAvail);
                        ImGui.SetNextItemWidth(comboW);
                        if (ImGui.BeginCombo("##CreditCardPicker", comboPrev))
                        {
                            for (int i = 0; i < cards.Count; i++)
                            {
                                MsrCarriedCreditCard c = cards[i];
                                bool isCur = c.ReferenceId == selected.ReferenceId;
                                if (ImGui.Selectable($"{MsrCreditCardPayout.FormatCardOption(c)}##cc_{c.ReferenceId}", isCur))
                                {
                                    _selectedCreditCardId = c.ReferenceId;
                                    selected = c;
                                }
                            }
                            ImGui.EndCombo();
                        }
                    }
                    else
                    {
                        string cardSummary = $"{selected.LocationLabel}  ·  {selected.CurrentCredits:N0} / {MsrCreditCardPayout.MaxCardCurrency:N0} Cr  ({selected.FreeRoom:N0} free)";
                        MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextPrimary, cardSummary, leftAvail);
                    }

                    ImGui.SameLine();
                    MsrImGuiWidgets.AlignRight(rightW + padR, minGap: 10f);

                    if (show1k)
                    {
                        if (ctx.ControlButton("+1k##cc_1k", MsrImGuiStyle.TonePrimary))
                        {
                            ctx.Motherboard.SendWithdrawToCards(1000L, new[] { selected.ReferenceId });
                            localFeedback.Show($"Paid out 1,000 Cr -> {selected.LocationLabel} ({selected.CardLabel}).", 5.0f, MsrImGuiStyle.StatusOk);
                            ctx.RequestRefresh();
                        }
                        if (ImGui.IsItemHovered())
                            MsrImGuiWidgets.ShowTooltip("Withdraw 1,000 Cr to selected Credit Card.");
                        ImGui.SameLine();
                    }

                    if (show10k)
                    {
                        if (ctx.ControlButton("+10k##cc_10k", MsrImGuiStyle.TonePrimary))
                        {
                            ctx.Motherboard.SendWithdrawToCards(10000L, new[] { selected.ReferenceId });
                            localFeedback.Show($"Paid out 10,000 Cr -> {selected.LocationLabel} ({selected.CardLabel}).", 5.0f, MsrImGuiStyle.StatusOk);
                            ctx.RequestRefresh();
                        }
                        if (ImGui.IsItemHovered())
                            MsrImGuiWidgets.ShowTooltip("Withdraw 10,000 Cr to selected Credit Card.");
                        ImGui.SameLine();
                    }

                    if (showMax)
                    {
                        if (ctx.ControlButton(maxLbl, MsrImGuiStyle.ToneOk))
                        {
                            ctx.Motherboard.SendWithdrawToCards(maxToSelected, new[] { selected.ReferenceId });
                            localFeedback.Show($"Paid out {maxToSelected:N0} Cr -> {selected.LocationLabel} ({selected.CardLabel}).", 5.0f, MsrImGuiStyle.StatusOk);
                            ctx.RequestRefresh();
                        }
                    }

                    if (showFillAll)
                    {
                        if (showMax) ImGui.SameLine();
                        if (ctx.ControlButton(fillAllLbl, MsrImGuiStyle.ToneOrange))
                        {
                            var orderedIds = new List<long>(cards.Count);
                            if (!selected.IsFull) orderedIds.Add(selected.ReferenceId);
                            for (int i = 0; i < cards.Count; i++)
                            {
                                if (!cards[i].IsFull && cards[i].ReferenceId != selected.ReferenceId)
                                    orderedIds.Add(cards[i].ReferenceId);
                            }

                            if (orderedIds.Count > 0)
                            {
                                ctx.Motherboard.SendWithdrawToCards(maxToAll, orderedIds.ToArray());
                                localFeedback.Show($"Spilled {maxToAll:N0} Cr across carried Credit Cards.", 5.0f, MsrImGuiStyle.StatusOk);
                                ctx.RequestRefresh();
                            }
                        }
                        if (ImGui.IsItemHovered())
                            MsrImGuiWidgets.ShowTooltip($"Spill up to {maxToAll:N0} Cr across all {cards.Count} carried Credit Cards (Hands -> Uniform -> Suit -> Belt -> Backpack).");
                    }

                    if (emptyActionMsg != null)
                    {
                        MsrImGuiWidgets.TextColored(
                            availCredits <= 0L ? MsrImGuiStyle.TextMuted : MsrImGuiStyle.StatusWarn,
                            emptyActionMsg);
                    }
                });

            feedback = localFeedback;
        }

        private MsrCarriedCreditCard PickBestDebtCard(List<MsrCarriedCreditCard> cards)
        {
            MsrCarriedCreditCard best = null;
            for (int i = 0; i < cards.Count; i++)
            {
                if (cards[i].ReferenceId == _selectedCreditCardId)
                {
                    best = cards[i];
                    break;
                }
            }
            if (best == null && cards.Count > 0)
            {
                best = cards[0];
                for (int i = 1; i < cards.Count; i++)
                {
                    if (cards[i].CurrentCredits > best.CurrentCredits)
                        best = cards[i];
                }
                _selectedCreditCardId = best.ReferenceId;
            }
            return best;
        }

        private MsrCarriedCreditCard PickBestPayoutCard(List<MsrCarriedCreditCard> cards, long totalFreeRoom)
        {
            MsrCarriedCreditCard selected = null;
            for (int i = 0; i < cards.Count; i++)
            {
                if (cards[i].ReferenceId == _selectedCreditCardId)
                {
                    selected = cards[i];
                    break;
                }
            }
            if (selected == null || (selected.IsFull && totalFreeRoom > 0L))
            {
                selected = cards[0];
                for (int i = 0; i < cards.Count; i++)
                {
                    if (!cards[i].IsFull)
                    {
                        selected = cards[i];
                        break;
                    }
                }
                _selectedCreditCardId = selected.ReferenceId;
            }
            return selected;
        }
    }
}
