using System;

namespace ModularServerRack.Simulation
{
    public enum MsrBillingCadence : byte
    {
        Daily   = 0,
        Weekly  = 1,
        Monthly = 2
    }

    public enum MsrRenewalState : byte
    {
        None         = 0,
        OfferPending = 1,
        WillRenew    = 2,
        WillExpire   = 3
    }

    public readonly struct MsrCalendarDate
    {
        public readonly int TotalDayIndex; // 0-based continuous Contract Day counter
        public readonly int Year;          // 1-based (Y1, Y2...)
        public readonly int MonthOfYear;   // 1..12
        public readonly int DayOfMonth;    // 1..28
        public readonly int WeekOfMonth;   // 1..4
        public readonly int DayOfWeek;     // 1..7 (1..5 = Workweek, 6..7 = Weekend)
        public readonly float DayFraction; // 0..1 within current Contract Day

        public bool IsWeekend => DayOfWeek >= 6;
        public bool IsMonthEndClosing => DayOfMonth >= 26;

        public MsrCalendarDate(
            int totalDayIndex,
            int year,
            int monthOfYear,
            int dayOfMonth,
            int weekOfMonth,
            int dayOfWeek,
            float dayFraction)
        {
            TotalDayIndex = totalDayIndex;
            Year = year;
            MonthOfYear = monthOfYear;
            DayOfMonth = dayOfMonth;
            WeekOfMonth = weekOfMonth;
            DayOfWeek = dayOfWeek;
            DayFraction = dayFraction;
        }
    }

    /// <summary>
    /// Pure-C# deterministic calendar, zero-mean weekly/monthly demand wave, global market wave,
    /// standing yield curve, statement dividend, maturity bonus, and early-termination buyout math.
    /// Contains zero UnityEngine or scene dependencies so tools/SimBench compiles it directly.
    /// </summary>
    public static class MsrCalendarAndMarketMath
    {
        public const float ContractDaySeconds = 1200f; // 20 min real-time
        public const int DaysPerWeek = 7;              // 8,400 s = 2h 20m
        public const int WeeksPerMonth = 4;
        public const int DaysPerMonth = 28;            // 33,600 s = 9h 20m
        public const int MonthsPerYear = 12;           // 336 Days
        public const int MinContractTermDays = 3;
        public const int MaxContractTermDays = 50;     // 60,000 s = 16h 40m hard cap

        public const float HistorySampleIntervalSec = 600f; // 0.5 Contract Days
        public const int HistorySampleCount = 56;           // 28 Contract Days rolling window

        public const float MinMarketMultiplier = 0.80f;
        public const float MaxMarketMultiplier = 1.22f;
        public const float MaxCombinedRateMultiplier = 1.50f;

        /// <summary>
        /// Combines Locked Market (or Loyalty) rate and Reputation Standing Yield ADDITIVELY
        /// with a strict 1.50x ceiling so layered bonuses reward strong ops without runaway inflation.
        /// </summary>
        public static float CombineRateMultipliers(float lockedMarketMult, float repYieldMult)
        {
            float mkt = lockedMarketMult > 0.01f ? lockedMarketMult : 1.0f;
            float repBonus = repYieldMult > 1.0f ? (repYieldMult - 1.0f) : 0f;
            return Clamp(Math.Max(0.50f, mkt) + repBonus, 0.50f, MaxCombinedRateMultiplier);
        }

        private const double TwoPi = Math.PI * 2.0;

        public static MsrCalendarDate DecomposeDate(double calendarSeconds)
        {
            double s = calendarSeconds > 0.0 ? calendarSeconds : 0.0;
            double totalDaysExact = s / ContractDaySeconds;
            int totalDayIndex = (int)Math.Floor(totalDaysExact);
            float dayFrac = Clamp01((float)(totalDaysExact - totalDayIndex));

            int daysPerYear = DaysPerMonth * MonthsPerYear;
            int year = (totalDayIndex / daysPerYear) + 1;
            int dayOfYear0 = totalDayIndex % daysPerYear;
            int monthOfYear = (dayOfYear0 / DaysPerMonth) + 1;
            int dayOfMonth0 = dayOfYear0 % DaysPerMonth;
            int dayOfMonth = dayOfMonth0 + 1;
            int weekOfMonth = (dayOfMonth0 / DaysPerWeek) + 1;
            int dayOfWeek = (dayOfMonth0 % DaysPerWeek) + 1;

            return new MsrCalendarDate(totalDayIndex, year, monthOfYear, dayOfMonth, weekOfMonth, dayOfWeek, dayFrac);
        }

        public static string FormatDateShort(in MsrCalendarDate d)
        {
            return d.Year > 1
                ? $"Y{d.Year} M{d.MonthOfYear} W{d.WeekOfMonth} D{d.DayOfWeek}"
                : $"M{d.MonthOfYear} W{d.WeekOfMonth} D{d.DayOfWeek}";
        }

        public static string FormatDateFull(in MsrCalendarDate d)
        {
            return $"Year {d.Year} · Month {d.MonthOfYear:00} · Week {d.WeekOfMonth} · Day {d.DayOfWeek}";
        }

        public static string FormatCadenceLabel(MsrBillingCadence cadence)
        {
            switch (cadence)
            {
                case MsrBillingCadence.Daily:   return "Daily";
                case MsrBillingCadence.Weekly:  return "Weekly";
                case MsrBillingCadence.Monthly: return "Monthly";
                default:                        return "Daily";
            }
        }

        public static float GetCadenceDurationSeconds(MsrBillingCadence cadence)
        {
            switch (cadence)
            {
                case MsrBillingCadence.Daily:   return ContractDaySeconds;
                case MsrBillingCadence.Weekly:  return ContractDaySeconds * DaysPerWeek;
                case MsrBillingCadence.Monthly: return ContractDaySeconds * DaysPerMonth;
                default:                        return ContractDaySeconds;
            }
        }

        public static MsrBillingCadence ResolveBillingCadence(int termDays)
        {
            if (termDays <= 9) return MsrBillingCadence.Daily;
            if (termDays <= 24) return MsrBillingCadence.Weekly;
            return MsrBillingCadence.Monthly;
        }

        public static float GetRenewalWindowSeconds(int termDays)
        {
            return termDays <= 6 ? ContractDaySeconds : ContractDaySeconds * 2f;
        }

        public static string FormatDaysShort(float seconds)
        {
            float days = Math.Max(0f, seconds) / ContractDaySeconds;
            return days >= 9.95f ? $"{days:F0}d" : $"{days:F1}d";
        }

        /// <summary>
        /// Zero-mean (mean == 1.000x across cycle) coupled Weekly &amp; Monthly SLA demand wave.
        /// Batch jobs remain flat 1.000x.
        /// </summary>
        public static float EvaluateCalendarLoadMultiplier(MsrHostingPathKind path, double calendarSeconds)
        {
            MsrCalendarDate d = DecomposeDate(calendarSeconds);
            switch (path)
            {
                case MsrHostingPathKind.CloudVms:
                case MsrHostingPathKind.FinancialTrading:
                case MsrHostingPathKind.CadRendering:
                {
                    float weekly = d.IsWeekend ? 0.920f : 1.032f;
                    float monthOff = d.IsMonthEndClosing ? 0.065f : -0.0078f;
                    return Clamp(weekly + monthOff, 0.85f, 1.15f);
                }

                case MsrHostingPathKind.MediaEntertainment:
                {
                    float weekly = d.IsWeekend ? 1.100f : 0.960f;
                    float monthOff = d.DayOfMonth >= 27 ? 0.030f : -0.0023077f;
                    return Clamp(weekly + monthOff, 0.88f, 1.15f);
                }

                default: // ScientificSims, AiTrainingHosting, ColdStorage, BlackBoxDefense
                {
                    double phase = (((d.DayOfMonth - 1) + d.DayFraction) / DaysPerMonth) * TwoPi + ((int)path * 1.15);
                    return 1.000f + 0.045f * (float)Math.Sin(phase);
                }
            }
        }

        public static string FormatCalendarWaveTag(MsrHostingPathKind path, double calendarSeconds)
        {
            float mult = EvaluateCalendarLoadMultiplier(path, calendarSeconds);
            MsrCalendarDate d = DecomposeDate(calendarSeconds);
            int pct = (int)Math.Round((mult - 1.0f) * 100f, MidpointRounding.AwayFromZero);
            string signPct = pct > 0 ? $"+{pct}%" : $"{pct}%";

            switch (path)
            {
                case MsrHostingPathKind.CloudVms:
                case MsrHostingPathKind.FinancialTrading:
                case MsrHostingPathKind.CadRendering:
                    if (d.IsMonthEndClosing) return $"Month-End {signPct}";
                    return d.IsWeekend ? $"Weekend {signPct}" : $"Workweek {signPct}";

                case MsrHostingPathKind.MediaEntertainment:
                    if (d.DayOfMonth >= 27) return $"Prime Closing {signPct}";
                    return d.IsWeekend ? $"Weekend {signPct}" : $"Workweek {signPct}";

                default:
                    return $"28d Wave {signPct}";
            }
        }

        /// <summary>
        /// Continuous piecewise-linear Reputation XP -> Standing Yield multiplier (1.00x .. 1.12x).
        /// </summary>
        public static float EvaluateReputationYieldMultiplier(int xp)
        {
            int c = xp < 0 ? 0 : (xp > 1000 ? 1000 : xp);
            if (c <= 100) return 1.000f + (c / 100f) * 0.025f;
            if (c <= 350) return 1.025f + ((c - 100) / 250f) * 0.035f;
            if (c <= 800) return 1.060f + ((c - 350) / 450f) * 0.035f;
            return 1.095f + ((c - 800) / 200f) * 0.025f;
        }

        /// <summary>
        /// Deterministic multi-harmonic Solar-System macro wave per Hosting Path (~0.81x .. ~1.19x base).
        /// </summary>
        public static float EvaluateBaseMarketWave(MsrHostingPathKind path, double calendarSeconds, int worldSeed)
        {
            double days = (calendarSeconds > 0.0 ? calendarSeconds : 0.0) / ContractDaySeconds;
            int pIdx = Math.Max(0, Math.Min(7, (int)path));

            double seedPhase0 = Hash01(worldSeed, 17) * TwoPi;
            double seedPhase1 = Hash01(worldSeed, 101 + pIdx * 13) * TwoPi;
            double seedPhase2 = Hash01(worldSeed, 311 + pIdx * 29) * TwoPi;

            double solar = 0.055 * Math.Sin(TwoPi * days / 22.0 + seedPhase0);
            double sectorPrimary = 0.095 * Math.Sin(TwoPi * days / (9.5 + 1.4 * pIdx) + seedPhase1);
            double sectorHarmonic = 0.040 * Math.Sin(TwoPi * days / (4.3 + 0.6 * pIdx) + seedPhase2);

            return Clamp((float)(1.0 + solar + sectorPrimary + sectorHarmonic), MinMarketMultiplier, MaxMarketMultiplier);
        }

        public static int RollTermDays(int tier, bool isDedicated, bool longAnchorSlot, Random rng)
        {
            if (rng == null) rng = new Random();
            int days;
            if (isDedicated)
            {
                days = rng.Next(25, 51);
            }
            else if (tier <= 1)
            {
                days = longAnchorSlot ? rng.Next(6, 11) : rng.Next(3, 6);
            }
            else if (tier == 2)
            {
                days = longAnchorSlot ? rng.Next(10, 19) : rng.Next(4, 9);
            }
            else if (tier == 3)
            {
                days = longAnchorSlot ? rng.Next(18, 36) : rng.Next(7, 15);
            }
            else
            {
                days = longAnchorSlot ? rng.Next(25, 51) : rng.Next(8, 17);
            }

            return ClampTermDays(days);
        }

        public static int InferLegacyTermDays(int tier, MsrContractSize size, int seedId)
        {
            if (size == MsrContractSize.DedicatedGroup)
                return 35;

            int s = Math.Abs(seedId);
            switch (tier)
            {
                case 1:  return (s % 2 == 0) ? 4 : 8;
                case 2:  return (s % 2 == 0) ? 6 : 14;
                case 3:  return (s % 2 == 0) ? 10 : 24;
                default: return (s % 2 == 0) ? 12 : 36;
            }
        }

        public static int InferLegacyActiveTermDays(int tier, bool isDedicated)
        {
            if (isDedicated) return 35;
            switch (tier)
            {
                case 1:  return 7;
                case 2:  return 14;
                case 3:  return 24;
                default: return 36;
            }
        }

        public static int ClampTermDays(int termDays)
        {
            if (termDays < MinContractTermDays) return MinContractTermDays;
            if (termDays > MaxContractTermDays) return MaxContractTermDays;
            return termDays;
        }

        /// <summary>
        /// Computes the +8% Term Completion Bonus awarded upon maturing with SlaHealth >= 80%.
        /// </summary>
        public static int ComputeTermCompletionBonus(
            int payoutPerCycle,
            int termDays,
            float lockedMarketMult,
            float repYieldMult,
            float payoutMult,
            float slaHealth)
        {
            if (slaHealth < 80f || termDays <= 0 || payoutPerCycle <= 0)
                return 0;

            double hours = ClampTermDays(termDays) * (ContractDaySeconds / 3600.0);
            double combinedRate = CombineRateMultipliers(lockedMarketMult, repYieldMult);
            double effHourly = payoutPerCycle * combinedRate * Math.Max(0f, payoutMult);
            double bonus = effHourly * hours * 0.08;
            return Math.Max(10, (int)Math.Round(bonus, MidpointRounding.AwayFromZero));
        }

        /// <summary>
        /// Computes the +3% Clean Statement SLA Dividend &amp; Standing XP for >= 95% statement uptime.
        /// </summary>
        public static int ComputeCleanStatementDividend(long accruedCr, MsrBillingCadence cadence, out int bonusXp)
        {
            switch (cadence)
            {
                case MsrBillingCadence.Daily:   bonusXp = 2; break;
                case MsrBillingCadence.Weekly:  bonusXp = 10; break;
                case MsrBillingCadence.Monthly: bonusXp = 35; break;
                default:                        bonusXp = 2; break;
            }

            if (accruedCr <= 0L)
                return 0;

            return Math.Max(5, (int)Math.Round(accruedCr * 0.03, MidpointRounding.AwayFromZero));
        }

        /// <summary>
        /// Prorated Early-Termination Buyout Fee &amp; Reputation penalty scaled by TermRemainingSeconds / ContractTermSeconds.
        /// </summary>
        public static void ComputeEarlyTerminationPenalty(
            int payoutPerCycle,
            int reputationReward,
            float contractTermSec,
            float termRemainingSec,
            float lockedMarketMult,
            float payoutMult,
            bool isDedicated,
            bool strictZeroThrottle,
            bool requiresBlackBoxL2,
            out int buyoutCr,
            out int repLoss)
        {
            float safeTerm = Math.Max(ContractDaySeconds, contractTermSec);
            float safeRem = Math.Max(0f, termRemainingSec);
            float remFrac = Clamp(safeRem / safeTerm, 0.08f, 1.00f);
            float remHours = Math.Max(0.2f, safeRem / 3600f);

            float effPayout = Math.Max(1f, payoutPerCycle) * Math.Max(0.50f, lockedMarketMult) * Math.Max(0.1f, payoutMult);
            bool highCommitment = isDedicated || strictZeroThrottle || requiresBlackBoxL2;

            float pctShare = highCommitment ? 0.28f : 0.20f;
            float nominalRemainingValue = effPayout * remHours;
            float rawPctBuyout = nominalRemainingValue * pctShare;

            float scaleFactor = 0.25f + 0.75f * remFrac;
            float minFee = effPayout * 0.75f * scaleFactor;
            float maxFee = effPayout * (highCommitment ? 8.50f : 6.50f) * scaleFactor;

            float clampedFee = Clamp(rawPctBuyout, minFee, maxFee);
            buyoutCr = Math.Max(10, (int)Math.Round(clampedFee, MidpointRounding.AwayFromZero));

            float repCommitmentMult = highCommitment ? 1.35f : 1.00f;
            repLoss = Math.Max(8, (int)Math.Round(reputationReward * repCommitmentMult * (0.30f + 0.85f * remFrac), MidpointRounding.AwayFromZero));
        }

        public static float Clamp(float value, float min, float max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }

        public static float Clamp01(float value)
        {
            if (value < 0f) return 0f;
            if (value > 1f) return 1f;
            return value;
        }

        private static double Hash01(int a, int b)
        {
            unchecked
            {
                uint x = (uint)((a * 73856093) ^ (b * 19349663) ^ 0x27d4eb2d);
                x ^= x >> 16;
                x *= 0x85ebca6bU;
                x ^= x >> 13;
                return (x & 0x00FFFFFFU) / 16777215.0;
            }
        }
    }
}
