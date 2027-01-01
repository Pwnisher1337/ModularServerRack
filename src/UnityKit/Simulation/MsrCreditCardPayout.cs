using System;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Entities;
using UnityEngine;

namespace ModularServerRack.Simulation
{
    internal sealed class MsrCarriedCreditCard
    {
        public CreditCard Card;
        public long ReferenceId;
        public string LocationLabel = string.Empty;
        public string CardLabel = "Credit Card";
        public int CurrentCredits;
        public int FreeRoom;
        public bool IsFull => FreeRoom <= 0;
    }

    /// <summary>
    /// Scans all vanilla Stationeers CreditCards carried by a player (Hands -> Uniform -> Suit -> Belt -> Backpack,
    /// including nested pouches/containers up to depth 3) so Datacenter Account Credits can be paid out cleanly
    /// to a chosen card or cascaded across multiple cards up to Stationeers' 100,000 Cr per-card cap.
    /// </summary>
    internal static class MsrCreditCardPayout
    {
        public const int MaxCardCurrency = CreditCard.MAX_CURRENCY; // 100,000 Cr

        public static List<MsrCarriedCreditCard> ScanCarriedCards(Human human)
        {
            var results = new List<MsrCarriedCreditCard>();
            if (human == null || human.IsBeingDestroyed) return results;

            var seenThings = new HashSet<long>();
            // Priority order: Active/Hands first, then Uniform (vanilla card slot), Suit, Toolbelt, Backpack
            ScanSlot(human.RightHandSlot, "Right Hand", results, seenThings, depth: 0);
            ScanSlot(human.LeftHandSlot,  "Left Hand",  results, seenThings, depth: 0);
            ScanSlot(human.UniformSlot,   "Uniform",    results, seenThings, depth: 0);
            ScanSlot(human.SuitSlot,      "Suit",       results, seenThings, depth: 0);
            ScanSlot(human.ToolbeltSlot,  "Belt",       results, seenThings, depth: 0);
            ScanSlot(human.BackpackSlot,  "Backpack",   results, seenThings, depth: 0);

            return results;
        }

        private static void ScanSlot(
            Slot slot, string rootLocation, List<MsrCarriedCreditCard> results, HashSet<long> seenThings, int depth)
        {
            if (slot == null || depth > 3) return;
            Thing occ = slot.Get();
            if (occ == null || occ.IsBeingDestroyed) return;
            if (!seenThings.Add(occ.ReferenceId)) return;

            if (occ is CreditCard card)
            {
                int cur = Mathf.Clamp(Mathf.FloorToInt(card.Currency + 0.001f), 0, MaxCardCurrency);
                int room = Mathf.Max(0, MaxCardCurrency - Mathf.CeilToInt(card.Currency - 0.001f));
                string label = DiegeticLabelKit.TryGetCustomLabel(card, out string custom)
                    ? custom
                    : (string.IsNullOrWhiteSpace(card.DisplayName) ? "Credit Card" : card.DisplayName);

                results.Add(new MsrCarriedCreditCard
                {
                    Card = card,
                    ReferenceId = card.ReferenceId,
                    LocationLabel = rootLocation,
                    CardLabel = label,
                    CurrentCredits = cur,
                    FreeRoom = room
                });
                return;
            }

            if (occ.Slots != null && occ.Slots.Count > 0 && depth < 3)
            {
                for (int i = 0; i < occ.Slots.Count; i++)
                    ScanSlot(occ.Slots[i], rootLocation, results, seenThings, depth + 1);
            }
        }

        public static long ComputeTotalFreeRoom(List<MsrCarriedCreditCard> cards)
        {
            long sum = 0;
            if (cards == null) return 0;
            for (int i = 0; i < cards.Count; i++)
                sum += cards[i].FreeRoom;
            return sum;
        }

        public static long ComputeTotalBalance(List<MsrCarriedCreditCard> cards)
        {
            long sum = 0;
            if (cards == null) return 0;
            for (int i = 0; i < cards.Count; i++)
                sum += cards[i].CurrentCredits;
            return sum;
        }

        public static string FormatCardOption(MsrCarriedCreditCard c)
        {
            if (c == null) return "Credit Card";
            string capNote = c.IsFull
                ? $"{c.CurrentCredits:N0} Cr · FULL"
                : $"{c.CurrentCredits:N0} / {MaxCardCurrency:N0} Cr · {c.FreeRoom:N0} free";
            return $"{c.LocationLabel} · {c.CardLabel} ({capNote})";
        }
    }
}
