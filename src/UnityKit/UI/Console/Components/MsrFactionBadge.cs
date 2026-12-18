using System;
using ImGuiNET;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Reusable UI widgets for Stationeers Faction badges, Faction Lore &amp; Mission Brief cards,
    /// Story Arc chapter pills, Rolling Tender Board countdown pills, and World Difficulty pills.
    /// </summary>
    internal static class MsrFactionBadge
    {
        public static readonly Vector4 StoryGold = new Vector4(0.98f, 0.78f, 0.28f, 1.0f);

        public static MsrFactionDef ResolveDef(MsrFactionId faction, string clientName, MsrHostingPathKind path)
        {
            MsrFactionId resolved = MsrFactionCatalog.ResolveFaction(faction, clientName, path);
            return MsrFactionCatalog.Get(resolved);
        }

        public static void DrawFactionPill(
            MsrFactionId faction,
            string clientName,
            MsrHostingPathKind path,
            bool fullName = false)
        {
            MsrFactionDef def = ResolveDef(faction, clientName, path);
            string label = fullName ? def.DisplayName.ToUpperInvariant() : def.ShortTag;
            MsrImGuiWidgets.Badge(label, def.AccentColor);
            if (ImGui.IsItemHovered())
                MsrImGuiWidgets.SetHoverHint($"{def.DisplayName} — {def.Tagline}. {def.LoreSummary}", MsrHintTone.Info, def.ShortTag);
        }

        public static void DrawStoryStagePill(MsrFactionId faction, int stage)
        {
            if (stage <= 0) return;
            int total = Math.Max(stage, MsrStoryArcService.GetTotalCount(faction));
            MsrImGuiWidgets.Badge($"STORY {stage}/{total}", StoryGold);
            if (ImGui.IsItemHovered())
                MsrImGuiWidgets.SetHoverHint(
                    $"Faction Story Arc Chapter {stage} of {total}. Completing this contract advances the faction's storyline and unlocks the next chapter.",
                    MsrHintTone.Info,
                    "STORY");
        }

        public static void DrawTenderWindowPill(MsrContractOffer o)
        {
            if (o == null || o.IsClearanceTrial) return;

            if (o.IsFreshTender)
            {
                MsrImGuiWidgets.Badge("NEW", MsrImGuiStyle.StatusOk);
                ImGui.SameLine(0f, 5f);
            }

            if (o.TotalWindowSec > 1f)
            {
                string timeTxt = MsrTenderBoardService.FormatCountdown(o.RemainingWindowSec);
                if (o.IsExpiringSoon)
                {
                    MsrImGuiWidgets.Badge($"EXPIRING {timeTxt}", MsrImGuiStyle.StatusWarn);
                    if (ImGui.IsItemHovered())
                        MsrImGuiWidgets.SetHoverHint("Bidding window closing soon — after 0:00 this client awards the tender elsewhere.", MsrHintTone.Warn, "TENDER");
                }
                else
                {
                    MsrImGuiWidgets.Badge($"OPEN {timeTxt}", MsrImGuiStyle.TextSecondary);
                    if (ImGui.IsItemHovered())
                        MsrImGuiWidgets.SetHoverHint("Time remaining to accept this tender before it rotates off the market naturally.", MsrHintTone.Info, "TENDER");
                }
            }
        }

        public static void DrawFactionDossierCard(
            string cardId,
            MsrFactionId faction,
            string clientName,
            MsrHostingPathKind path,
            string storyBrief,
            bool isStoryArc,
            int storyStage)
        {
            MsrFactionDef def = ResolveDef(faction, clientName, path);
            Vector4 stripeCol = isStoryArc ? StoryGold : def.AccentColor;
            Vector4 borderCol = isStoryArc ? StoryGold : MsrImGuiStyle.Border;

            MsrImGuiWidgets.FramedCard(
                cardId,
                MsrImGuiStyle.CardBg,
                borderCol,
                stripeCol,
                4f,
                padR =>
                {
                    MsrImGuiWidgets.Badge(def.DisplayName.ToUpperInvariant(), def.AccentColor);
                    ImGui.SameLine(0f, 8f);
                    MsrImGuiWidgets.TextEllipsis(
                        MsrImGuiStyle.TextSecondary,
                        def.Tagline,
                        Mathf.Max(100f, ImGui.GetContentRegionAvail().x - padR));

                    string body = !string.IsNullOrWhiteSpace(storyBrief) ? storyBrief : def.LoreSummary;
                    if (!string.IsNullOrWhiteSpace(body))
                    {
                        ImGui.Spacing();
                        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + Mathf.Max(180f, ImGui.GetContentRegionAvail().x - padR));
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextPrimary, body);
                        ImGui.PopTextWrapPos();
                    }
                });
        }

        public static Vector4 GetDifficultyColor(MsrDifficultyTier tier)
        {
            switch (tier)
            {
                case MsrDifficultyTier.Creative:   return MsrImGuiStyle.AccentCyan;
                case MsrDifficultyTier.Easy:       return MsrImGuiStyle.StatusOk;
                case MsrDifficultyTier.Stationeer: return MsrImGuiStyle.StatusWarn;
                default:                           return MsrImGuiStyle.TextSecondary;
            }
        }

        public static void DrawDifficultyPill()
        {
            MsrDifficultyTier tier = MsrDifficultyProfile.CurrentTier;
            MsrImGuiWidgets.Badge(MsrDifficultyProfile.ShortTag, GetDifficultyColor(tier));
            if (ImGui.IsItemHovered())
                MsrImGuiWidgets.SetHoverHint(MsrDifficultyProfile.FormatSummaryHint(), MsrHintTone.Info, "DIFF");
        }
    }
}
