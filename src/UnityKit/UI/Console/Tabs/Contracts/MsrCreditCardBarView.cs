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
        private bool _depositMode;
        private bool _modePinnedByUser;

        public void Reset()
        {
            _selectedCreditCardId = 0L;
            _depositMode = false;
            _modePinnedByUser = false;
        }

        public void Draw(MsrConsoleContext ctx, ref MsrTimedBanner feedback)
        {
            long availCredits = MsrHypervisorEngine.AccountCredits;
            List<MsrCarriedCreditCard> cards = MsrUiRuntime.GetCarriedCreditCards();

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
                        float debtComboMaxW = Mathf.Max(460f, ImGui.GetContentRegionAvail().x * 0.50f);
                        if (MsrImGuiWidgets.BeginAutoCombo("##DebtCreditCardPicker", comboPrev, minWidth: 260f, maxWidth: debtComboMaxW))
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
                            $"Carry a Credit Card (Hands, Uniform, Suit, Belt, or Backpack) to withdraw or deposit Datacenter Credits ({availCredits:N0} Cr banked · 100k Cr cap/card).",
                            Mathf.Max(120f, ImGui.GetContentRegionAvail().x - padR));
                    });
                return;
            }

            long totalFreeRoom = MsrCreditCardPayout.ComputeTotalFreeRoom(cards);
            long totalCardBal = MsrCreditCardPayout.ComputeTotalBalance(cards);
            if (!_modePinnedByUser)
                _depositMode = availCredits <= 0L && totalCardBal > 0L;

            MsrCarriedCreditCard selected = PickBestCard(cards, _depositMode, totalFreeRoom, totalCardBal);

            string badgeTxt = cards.Count == 1
                ? (!_depositMode && selected.IsFull ? "CARD FULL" : "CREDIT CARD")
                : (!_depositMode && totalFreeRoom <= 0 ? "ALL FULL" : $"{cards.Count} CARDS");
            Vector4 accent = _depositMode
                ? (totalCardBal > 0L ? MsrImGuiStyle.AccentOrange : MsrImGuiStyle.TextMuted)
                : (totalFreeRoom <= 0 ? MsrImGuiStyle.StatusWarn
                    : availCredits > 0L ? MsrImGuiStyle.StatusOk
                    : MsrImGuiStyle.AccentCyan);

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
                    long maxFromSelected = selected.CurrentCredits;

                    bool show1k, show10k, showPrimary, showMultiAll;
                    string primaryLbl, multiAllLbl;
                    string emptyActionMsg = null;

                    if (_depositMode)
                    {
                        show1k = maxFromSelected > 1000L;
                        show10k = maxFromSelected > 10000L;
                        showPrimary = maxFromSelected > 0L;
                        showMultiAll = cards.Count > 1 && totalCardBal > 0L && totalCardBal > maxFromSelected;

                        primaryLbl = cards.Count == 1 || !showMultiAll
                            ? $"Deposit All ({maxFromSelected:N0} Cr)##cc_dep_max"
                            : $"Deposit ({maxFromSelected:N0} Cr)##cc_dep_max";
                        multiAllLbl = $"All Cards ({totalCardBal:N0} Cr)##cc_dep_all";

                        if (!showPrimary && !showMultiAll)
                            emptyActionMsg = "Carried card(s) empty";
                    }
                    else
                    {
                        show1k = maxToSelected > 1000L;
                        show10k = maxToSelected > 10000L;
                        showPrimary = maxToSelected > 0L;
                        showMultiAll = cards.Count > 1 && maxToAll > 0L && maxToAll > maxToSelected;

                        primaryLbl = cards.Count == 1
                            ? $"Withdraw Max ({maxToSelected:N0} Cr)##cc_max"
                            : $"Withdraw ({maxToSelected:N0} Cr)##cc_max";
                        multiAllLbl = $"Fill All ({maxToAll:N0} Cr)##cc_fillall";

                        if (!showPrimary && !showMultiAll)
                        {
                            emptyActionMsg = availCredits <= 0L
                                ? "Treasury empty"
                                : "All cards full (100k max)";
                        }
                    }

                    float rightW = 0f;
                    if (show1k) rightW += MsrImGuiWidgets.MeasureButtonWidth("+1k##cc_1k") + sp;
                    if (show10k) rightW += MsrImGuiWidgets.MeasureButtonWidth("+10k##cc_10k") + sp;
                    if (showPrimary) rightW += MsrImGuiWidgets.MeasureButtonWidth(primaryLbl);
                    if (showMultiAll) rightW += (showPrimary ? sp : 0f) + MsrImGuiWidgets.MeasureButtonWidth(multiAllLbl);
                    if (emptyActionMsg != null) rightW = ImGui.CalcTextSize(emptyActionMsg).x + 6f;

                    MsrImGuiWidgets.Badge(badgeTxt, accent);
                    ImGui.SameLine(0f, 6f);

                    if (MsrImGuiWidgets.Button("Withdraw##cc_mode_w", !_depositMode ? MsrImGuiStyle.TonePrimary : MsrImGuiStyle.ToneDark))
                    {
                        _depositMode = false;
                        _modePinnedByUser = true;
                        selected = PickBestCard(cards, depositMode: false, totalFreeRoom, totalCardBal);
                    }
                    if (ImGui.IsItemHovered())
                        MsrImGuiWidgets.SetHoverHint("Transfer Credits from Datacenter Treasury -> carried Credit Card(s).", MsrHintTone.Info, "WITHDRAW");

                    ImGui.SameLine(0f, 3f);
                    if (MsrImGuiWidgets.Button("Deposit##cc_mode_d", _depositMode ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.ToneDark))
                    {
                        _depositMode = true;
                        _modePinnedByUser = true;
                        selected = PickBestCard(cards, depositMode: true, totalFreeRoom, totalCardBal);
                    }
                    if (ImGui.IsItemHovered())
                        MsrImGuiWidgets.SetHoverHint("Transfer Credits from carried Credit Card(s) -> Datacenter Treasury.", MsrHintTone.Info, "DEPOSIT");

                    ImGui.SameLine(0f, 8f);

                    float leftAvail = Mathf.Max(120f, ImGui.GetContentRegionAvail().x - rightW - padR - 14f);
                    if (cards.Count > 1)
                    {
                        string comboPrev = MsrCreditCardPayout.FormatCardOption(selected);
                        float comboW = Mathf.Clamp(MsrImGuiWidgets.MeasureComboWidth(comboPrev, 200f, leftAvail), 140f, leftAvail);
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
                        string cardSummary = _depositMode
                            ? $"{selected.LocationLabel}  ·  {selected.CurrentCredits:N0} Cr available on card"
                            : $"{selected.LocationLabel}  ·  {selected.CurrentCredits:N0} / {MsrCreditCardPayout.MaxCardCurrency:N0} Cr  ({selected.FreeRoom:N0} free)";
                        MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextPrimary, cardSummary, leftAvail);
                    }

                    ImGui.SameLine();
                    MsrImGuiWidgets.AlignRight(rightW + padR, minGap: 10f);

                    if (_depositMode)
                    {
                        if (show1k)
                        {
                            if (ctx.ControlButton("+1k##cc_dep_1k", MsrImGuiStyle.TonePrimary))
                            {
                                ctx.Motherboard.SendDepositFromCards(1000L, new[] { selected.ReferenceId });
                                localFeedback.Show($"Deposited 1,000 Cr from {selected.LocationLabel} ({selected.CardLabel}) -> Treasury.", 5.0f, MsrImGuiStyle.StatusOk);
                                ctx.RequestRefresh();
                            }
                            ImGui.SameLine();
                        }

                        if (show10k)
                        {
                            if (ctx.ControlButton("+10k##cc_dep_10k", MsrImGuiStyle.TonePrimary))
                            {
                                ctx.Motherboard.SendDepositFromCards(10000L, new[] { selected.ReferenceId });
                                localFeedback.Show($"Deposited 10,000 Cr from {selected.LocationLabel} ({selected.CardLabel}) -> Treasury.", 5.0f, MsrImGuiStyle.StatusOk);
                                ctx.RequestRefresh();
                            }
                            ImGui.SameLine();
                        }

                        if (showPrimary)
                        {
                            if (ctx.ControlButton(primaryLbl, MsrImGuiStyle.ToneOrange))
                            {
                                ctx.Motherboard.SendDepositFromCards(maxFromSelected, new[] { selected.ReferenceId });
                                localFeedback.Show($"Deposited {maxFromSelected:N0} Cr from {selected.LocationLabel} ({selected.CardLabel}) -> Treasury.", 5.0f, MsrImGuiStyle.StatusOk);
                                ctx.RequestRefresh();
                            }
                        }

                        if (showMultiAll)
                        {
                            if (showPrimary) ImGui.SameLine();
                            if (ctx.ControlButton(multiAllLbl, MsrImGuiStyle.ToneOk))
                            {
                                var orderedIds = new List<long>(cards.Count);
                                if (selected.CurrentCredits > 0) orderedIds.Add(selected.ReferenceId);
                                for (int i = 0; i < cards.Count; i++)
                                {
                                    if (cards[i].CurrentCredits > 0 && cards[i].ReferenceId != selected.ReferenceId)
                                        orderedIds.Add(cards[i].ReferenceId);
                                }

                                if (orderedIds.Count > 0)
                                {
                                    ctx.Motherboard.SendDepositFromCards(totalCardBal, orderedIds.ToArray());
                                    localFeedback.Show($"Deposited {totalCardBal:N0} Cr across {orderedIds.Count} carried Credit Cards -> Treasury.", 5.0f, MsrImGuiStyle.StatusOk);
                                    ctx.RequestRefresh();
                                }
                            }
                        }
                    }
                    else
                    {
                        if (show1k)
                        {
                            if (ctx.ControlButton("+1k##cc_1k", MsrImGuiStyle.TonePrimary))
                            {
                                ctx.Motherboard.SendWithdrawToCards(1000L, new[] { selected.ReferenceId });
                                localFeedback.Show($"Paid out 1,000 Cr -> {selected.LocationLabel} ({selected.CardLabel}).", 5.0f, MsrImGuiStyle.StatusOk);
                                ctx.RequestRefresh();
                            }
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
                            ImGui.SameLine();
                        }

                        if (showPrimary)
                        {
                            if (ctx.ControlButton(primaryLbl, MsrImGuiStyle.ToneOk))
                            {
                                ctx.Motherboard.SendWithdrawToCards(maxToSelected, new[] { selected.ReferenceId });
                                localFeedback.Show($"Paid out {maxToSelected:N0} Cr -> {selected.LocationLabel} ({selected.CardLabel}).", 5.0f, MsrImGuiStyle.StatusOk);
                                ctx.RequestRefresh();
                            }
                        }

                        if (showMultiAll)
                        {
                            if (showPrimary) ImGui.SameLine();
                            if (ctx.ControlButton(multiAllLbl, MsrImGuiStyle.ToneOrange))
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
                        }
                    }

                    if (emptyActionMsg != null)
                    {
                        MsrImGuiWidgets.TextColored(
                            _depositMode || availCredits <= 0L ? MsrImGuiStyle.TextMuted : MsrImGuiStyle.StatusWarn,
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

        private MsrCarriedCreditCard PickBestCard(
            List<MsrCarriedCreditCard> cards, bool depositMode, long totalFreeRoom, long totalCardBal)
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

            if (depositMode)
            {
                if (selected == null || (selected.CurrentCredits <= 0 && totalCardBal > 0L))
                {
                    selected = cards[0];
                    for (int i = 1; i < cards.Count; i++)
                    {
                        if (cards[i].CurrentCredits > selected.CurrentCredits)
                            selected = cards[i];
                    }
                    _selectedCreditCardId = selected.ReferenceId;
                }
            }
            else if (selected == null || (selected.IsFull && totalFreeRoom > 0L))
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
