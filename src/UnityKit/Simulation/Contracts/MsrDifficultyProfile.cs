using System;
using ModularServerRack.UI;
using UnityEngine;

namespace ModularServerRack.Simulation
{
    /// <summary>
    /// Normalized world difficulty tier mapped directly from Stationeers' native
    /// <see cref="DifficultySetting.Current"/> (<c>Creative</c>, <c>Easy</c>, <c>Normal</c>, <c>Stationeer</c>).
    /// </summary>
    public enum MsrDifficultyTier
    {
        Creative   = 0,
        Easy       = 1,
        Normal     = 2,
        Stationeer = 3
    }

    /// <summary>
    /// Resolves Stationeers' active World Difficulty into clean, predictable economy, R&amp;D,
    /// Batch duration, Freight pricing, and SLA decay multipliers. Composes cleanly with
    /// <see cref="MsrConfig"/> user overrides so Mod Config sliders stack on top of World Difficulty.
    /// Zero allocations on hot paths.
    /// </summary>
    public static class MsrDifficultyProfile
    {
        private static DifficultySetting _cachedSetting;
        private static MsrDifficultyTier _cachedTier = MsrDifficultyTier.Normal;

        /// <summary>Optional override used by offline <c>tools/UiPreview</c> scenarios.</summary>
        public static MsrDifficultyTier? PreviewTierOverride;

        public static MsrDifficultyTier CurrentTier
        {
            get
            {
                if (PreviewTierOverride.HasValue)
                    return PreviewTierOverride.Value;
                if (MsrUiRuntime.IsPreviewMode)
                    return MsrDifficultyTier.Normal;

                try
                {
                    DifficultySetting cur = DifficultySetting.Current;
                    if (ReferenceEquals(cur, _cachedSetting))
                        return _cachedTier;

                    _cachedSetting = cur;
                    _cachedTier = ResolveTier(cur);
                    return _cachedTier;
                }
                catch
                {
                    return MsrDifficultyTier.Normal;
                }
            }
        }

        private static MsrDifficultyTier ResolveTier(DifficultySetting s)
        {
            if (s == null) return MsrDifficultyTier.Normal;

            if (s.Creative != null && s.Creative.Value)
                return MsrDifficultyTier.Creative;

            string id = s.Id;
            if (!string.IsNullOrEmpty(id))
            {
                if (string.Equals(id, "Creative", StringComparison.OrdinalIgnoreCase))
                    return MsrDifficultyTier.Creative;
                if (string.Equals(id, "Easy", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(id, "Tutorial", StringComparison.OrdinalIgnoreCase))
                    return MsrDifficultyTier.Easy;
                if (string.Equals(id, "Normal", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(id, "Fallback", StringComparison.OrdinalIgnoreCase))
                    return MsrDifficultyTier.Normal;
                if (string.Equals(id, "Stationeer", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(id, "Stationeers", StringComparison.OrdinalIgnoreCase))
                    return MsrDifficultyTier.Stationeer;
            }

            // Graceful heuristic for custom / modded DifficultySetting XML presets
            float spaceDist = s.SpaceMapDistanceMultiplier != null ? s.SpaceMapDistanceMultiplier.Value : 1f;
            float hunger = s.HungerRate != null ? s.HungerRate.Value : 1f;
            float mining = s.MiningYield != null ? s.MiningYield.Value : 1f;
            if (spaceDist >= 1.35f || hunger >= 1.35f)
                return MsrDifficultyTier.Stationeer;
            if (mining >= 1.75f && hunger <= 0.65f)
                return MsrDifficultyTier.Easy;

            return MsrDifficultyTier.Normal;
        }

        public static string DisplayName
        {
            get
            {
                switch (CurrentTier)
                {
                    case MsrDifficultyTier.Creative:   return "Creative";
                    case MsrDifficultyTier.Easy:       return "Easy";
                    case MsrDifficultyTier.Stationeer: return "Stationeer";
                    default:                           return "Normal";
                }
            }
        }

        public static string ShortTag
        {
            get
            {
                switch (CurrentTier)
                {
                    case MsrDifficultyTier.Creative:   return "CREATIVE";
                    case MsrDifficultyTier.Easy:       return "EASY";
                    case MsrDifficultyTier.Stationeer: return "STATIONEER";
                    default:                           return "NORMAL";
                }
            }
        }

        /// <summary>Base world-difficulty R&amp;D speed multiplier (Stationeer = 0.67x => ~1.5x longer).</summary>
        public static float ResearchSpeedMult
        {
            get
            {
                switch (CurrentTier)
                {
                    case MsrDifficultyTier.Creative:   return 10.00f;
                    case MsrDifficultyTier.Easy:       return 1.75f;
                    case MsrDifficultyTier.Stationeer: return 0.6667f;
                    default:                           return 1.00f;
                }
            }
        }

        /// <summary>Composed R&amp;D speed multiplier (World Difficulty x Mod Config slider).</summary>
        public static float EffectiveResearchSpeedMult =>
            Mathf.Clamp(ResearchSpeedMult * MsrConfig.ResearchSpeedMultiplier, 0.05f, 250f);

        /// <summary>Base world-difficulty Contract credit payout multiplier.</summary>
        public static float PayoutMult
        {
            get
            {
                switch (CurrentTier)
                {
                    case MsrDifficultyTier.Creative:   return 5.00f;
                    case MsrDifficultyTier.Easy:       return 1.60f;
                    case MsrDifficultyTier.Stationeer: return 0.75f;
                    default:                           return 1.00f;
                }
            }
        }

        /// <summary>Composed Contract credit payout multiplier (World Difficulty x Mod Config slider).</summary>
        public static float EffectivePayoutMult =>
            Mathf.Clamp(PayoutMult * MsrConfig.ContractPayoutMultiplier, 0.05f, 100f);

        /// <summary>Batch &amp; Qualification Trial work/duration multiplier (Stationeer = 1.45x longer).</summary>
        public static float BatchDurationMult
        {
            get
            {
                switch (CurrentTier)
                {
                    case MsrDifficultyTier.Creative:   return 0.20f;
                    case MsrDifficultyTier.Easy:       return 0.75f;
                    case MsrDifficultyTier.Stationeer: return 1.45f;
                    default:                           return 1.00f;
                }
            }
        }

        /// <summary>SLA fault decay rate multiplier (Easy = gentler, Stationeer = 1.35x stricter).</summary>
        public static float SlaDecayMult
        {
            get
            {
                switch (CurrentTier)
                {
                    case MsrDifficultyTier.Creative:   return 0.25f;
                    case MsrDifficultyTier.Easy:       return 0.65f;
                    case MsrDifficultyTier.Stationeer: return 1.35f;
                    default:                           return 1.00f;
                }
            }
        }

        /// <summary>Healthy SLA recovery rate multiplier.</summary>
        public static float SlaRecoveryMult
        {
            get
            {
                switch (CurrentTier)
                {
                    case MsrDifficultyTier.Creative:   return 2.00f;
                    case MsrDifficultyTier.Easy:       return 1.35f;
                    case MsrDifficultyTier.Stationeer: return 0.85f;
                    default:                           return 1.00f;
                }
            }
        }

        /// <summary>Reputation / Standing XP gain multiplier.</summary>
        public static float ReputationXpMult
        {
            get
            {
                switch (CurrentTier)
                {
                    case MsrDifficultyTier.Creative:   return 3.00f;
                    case MsrDifficultyTier.Easy:       return 1.50f;
                    case MsrDifficultyTier.Stationeer: return 0.75f;
                    default:                           return 1.00f;
                }
            }
        }

        /// <summary>Orbital Freight catalog unit price multiplier.</summary>
        public static float FreightPriceMult
        {
            get
            {
                switch (CurrentTier)
                {
                    case MsrDifficultyTier.Creative:   return 0.25f;
                    case MsrDifficultyTier.Easy:       return 0.75f;
                    case MsrDifficultyTier.Stationeer: return 1.25f;
                    default:                           return 1.00f;
                }
            }
        }

        /// <summary>Base world-difficulty SSD SMART TBW wear multiplier (Creative = 0.0x unless AllowDiskWearInCreative is enabled).</summary>
        public static float DiskWearMult
        {
            get
            {
                switch (CurrentTier)
                {
                    case MsrDifficultyTier.Creative:   return MsrConfig.AllowDiskWearInCreative ? 1.0f : 0.0f;
                    case MsrDifficultyTier.Easy:       return 0.5f;
                    case MsrDifficultyTier.Stationeer: return 1.5f;
                    default:                           return 1.0f;
                }
            }
        }

        /// <summary>Composed SSD SMART wear multiplier (MsrConfig.DiskWearMode x World Difficulty).</summary>
        public static float EffectiveDiskWearMult
        {
            get
            {
                float modeMult;
                switch (MsrConfig.DiskWearMode)
                {
                    case MsrDiskWearMode.Off:   modeMult = 0.0f; break;
                    case MsrDiskWearMode.Harsh: modeMult = 2.5f; break;
                    default:                    modeMult = 1.0f; break;
                }
                return modeMult * DiskWearMult;
            }
        }

        /// <summary>Manual Tender Board reroll is strictly restricted to Creative sandbox worlds.</summary>
        public static bool AllowManualOfferRefresh => CurrentTier == MsrDifficultyTier.Creative;

        public static int ScaleFreightUnitPrice(int basePriceCr)
        {
            if (basePriceCr <= 0) return 0;
            return Math.Max(1, Mathf.RoundToInt(basePriceCr * FreightPriceMult));
        }

        public static int ScaleReputationXp(int baseXp)
        {
            if (baseXp <= 0) return 0;
            return Math.Max(1, Mathf.RoundToInt(baseXp * ReputationXpMult));
        }

        public static string FormatSummaryHint()
        {
            string wearTxt = EffectiveDiskWearMult <= 0f ? "Off" : $"{EffectiveDiskWearMult:F2}x";
            string cfgNote = (Mathf.Abs(MsrConfig.ResearchSpeedMultiplier - 1f) > 0.01f ||
                              Mathf.Abs(MsrConfig.ContractPayoutMultiplier - 1f) > 0.01f)
                ? $" (Mod Config: R&D {MsrConfig.ResearchSpeedMultiplier:F2}x · Pay {MsrConfig.ContractPayoutMultiplier:F2}x)"
                : string.Empty;

            return $"World Difficulty [{DisplayName}]: R&D {EffectiveResearchSpeedMult:F2}x · Payouts {EffectivePayoutMult:F2}x · " +
                   $"Batch {BatchDurationMult:F2}x · SLA Decay {SlaDecayMult:F2}x · Freight {FreightPriceMult:F2}x · SSD Wear {wearTxt}{cfgNote}";
        }
    }
}
