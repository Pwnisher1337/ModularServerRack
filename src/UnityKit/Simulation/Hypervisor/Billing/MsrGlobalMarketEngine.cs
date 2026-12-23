using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace ModularServerRack.Simulation
{
    public readonly struct MsrMarketEventDef
    {
        public readonly int Id;
        public readonly string Title;
        public readonly string Summary;
        public readonly MsrHostingPathKind PrimaryPath;
        public readonly float PrimaryDelta;
        public readonly int SecondaryPathIdx; // -1 if none, 0..7 otherwise
        public readonly float SecondaryDelta;
        public readonly float MinDays;
        public readonly float MaxDays;

        public MsrMarketEventDef(
            int id,
            string title,
            string summary,
            MsrHostingPathKind primaryPath,
            float primaryDelta,
            int secondaryPathIdx,
            float secondaryDelta,
            float minDays,
            float maxDays)
        {
            Id = id;
            Title = title;
            Summary = summary;
            PrimaryPath = primaryPath;
            PrimaryDelta = primaryDelta;
            SecondaryPathIdx = secondaryPathIdx;
            SecondaryDelta = secondaryDelta;
            MinDays = minDays;
            MaxDays = maxDays;
        }
    }

    public sealed class MsrActiveMarketEvent
    {
        public int CatalogId;
        public float RemainingSec;
        public float TotalDurationSec;
    }

    /// <summary>
    /// Persistent Solar-System Calendar Clock, 12-event Market Event scheduler,
    /// per-sector rate evaluator, and 28-Day (56 half-day) zero-GC history ring buffer.
    /// </summary>
    internal static class MsrGlobalMarketEngine
    {
        public static readonly MsrMarketEventDef[] EventCatalog =
        {
            new MsrMarketEventDef(0,  "Orbital Foundation LLM Arms Race",     "AI Training +24% · CAD Rendering +8%",
                MsrHostingPathKind.AiTrainingHosting, +0.24f, (int)MsrHostingPathKind.CadRendering, +0.08f, 4.0f, 7.0f),
            new MsrMarketEventDef(1,  "Ceres Commodity Volatility",           "Financial Trading +22% · Cloud VMs +6%",
                MsrHostingPathKind.FinancialTrading, +0.22f, (int)MsrHostingPathKind.CloudVms, +0.06f, 3.0f, 5.5f),
            new MsrMarketEventDef(2,  "Off-World Rig Dump",                 "AI Training -18% · Cloud VMs -10%",
                MsrHostingPathKind.AiTrainingHosting, -0.18f, (int)MsrHostingPathKind.CloudVms, -0.10f, 3.5f, 6.0f),
            new MsrMarketEventDef(3,  "Europa Holo-Cup Broadcast",            "Media/VR CDN +24% · Cloud VMs +8%",
                MsrHostingPathKind.MediaEntertainment, +0.24f, (int)MsrHostingPathKind.CloudVms, +0.08f, 3.0f, 5.0f),
            new MsrMarketEventDef(4,  "Lunar Defense Alert Posture",          "Black Box Defense +25% · Cold Storage +8%",
                MsrHostingPathKind.BlackBoxDefense, +0.25f, (int)MsrHostingPathKind.ColdStorage, +0.08f, 4.0f, 6.5f),
            new MsrMarketEventDef(5,  "Mars Megastructure Blueprint Sprint",  "CAD Rendering +22% · Scientific Sims +10%",
                MsrHostingPathKind.CadRendering, +0.22f, (int)MsrHostingPathKind.ScientificSims, +0.10f, 4.0f, 7.0f),
            new MsrMarketEventDef(6,  "Deep-Space Audit & Compliance Mandate","Cold Storage +22% · Black Box Defense +8%",
                MsrHostingPathKind.ColdStorage, +0.22f, (int)MsrHostingPathKind.BlackBoxDefense, +0.08f, 4.0f, 6.5f),
            new MsrMarketEventDef(7,  "Belt SaaS Relay Congestion",           "Cloud VMs +20% · Financial Trading +8%",
                MsrHostingPathKind.CloudVms, +0.20f, (int)MsrHostingPathKind.FinancialTrading, +0.08f, 3.0f, 5.5f),
            new MsrMarketEventDef(8,  "Fusion & Plasma Nobel Symposium",      "Scientific Sims +24% · AI Training +8%",
                MsrHostingPathKind.ScientificSims, +0.24f, (int)MsrHostingPathKind.AiTrainingHosting, +0.08f, 3.5f, 6.0f),
            new MsrMarketEventDef(9,  "Exchange Freeze & Risk-Off Cycle",     "Financial Trading -20% · CAD Rendering -8%",
                MsrHostingPathKind.FinancialTrading, -0.20f, (int)MsrHostingPathKind.CadRendering, -0.08f, 3.0f, 5.0f),
            new MsrMarketEventDef(10, "Colonial Fiber Backbone Surplus",      "Media/VR CDN -16% · Cold Storage -10%",
                MsrHostingPathKind.MediaEntertainment, -0.16f, (int)MsrHostingPathKind.ColdStorage, -0.10f, 3.0f, 5.5f),
            new MsrMarketEventDef(11, "Station Reactor Upgrade Cycle",        "Scientific Sims +16% · CAD Rendering +14%",
                MsrHostingPathKind.ScientificSims, +0.16f, (int)MsrHostingPathKind.CadRendering, +0.14f, 4.0f, 6.5f)
        };

        public static double WorldCalendarSeconds;
        public static int WorldMarketSeed = 42421;
        public static float NextEventTimerSec = 2.5f * MsrCalendarAndMarketMath.ContractDaySeconds;
        public static long LastHistorySampleHalfDay = -1;
        public static readonly float[] LivePathMultipliers = new float[8];
        public static float CompositeMarketMultiplier = 1.0f;
        public static readonly List<MsrActiveMarketEvent> ActiveEvents = new List<MsrActiveMarketEvent>(2);
        public static int HistoryRevision { get; private set; }

        private static readonly float[,] _history = new float[8, MsrCalendarAndMarketMath.HistorySampleCount];
        private static int _historyHead;
        private static int _clientHistorySeed = -1;
        private static long _clientHistoryHalfDay = -1;

        static MsrGlobalMarketEngine()
        {
            BackfillHistoryFromCurrentClock();
            RecomputeLiveRates();
        }

        public static void Reset(int? seedOverride = null)
        {
            WorldCalendarSeconds = 0.0;
            WorldMarketSeed = seedOverride ?? (MsrHypervisorContext.Rng != null ? MsrHypervisorContext.Rng.Next(1, 999999) : 42421);
            NextEventTimerSec = 2.5f * MsrCalendarAndMarketMath.ContractDaySeconds;
            LastHistorySampleHalfDay = 0;
            ActiveEvents.Clear();
            BackfillHistoryFromCurrentClock();
            RecomputeLiveRates();
        }

        public static MsrMarketEventDef GetEventDef(int catalogId)
        {
            if (catalogId < 0 || catalogId >= EventCatalog.Length)
                return EventCatalog[0];
            return EventCatalog[catalogId];
        }

        public static MsrCalendarDate GetCurrentDate()
        {
            return MsrCalendarAndMarketMath.DecomposeDate(WorldCalendarSeconds);
        }

        public static void Tick(float dt)
        {
            if (dt <= 0f) return;
            WorldCalendarSeconds += dt;

            bool eventChanged = false;
            for (int i = ActiveEvents.Count - 1; i >= 0; i--)
            {
                MsrActiveMarketEvent ev = ActiveEvents[i];
                ev.RemainingSec -= dt;
                if (ev.RemainingSec <= 0f)
                {
                    ActiveEvents.RemoveAt(i);
                    eventChanged = true;
                }
            }

            NextEventTimerSec -= dt;
            if (NextEventTimerSec <= 0f)
            {
                if (ActiveEvents.Count < 2)
                {
                    SpawnRandomEvent();
                    eventChanged = true;
                }
                NextEventTimerSec = (3.5f + (float)MsrHypervisorContext.Rng.NextDouble() * 2.5f) * MsrCalendarAndMarketMath.ContractDaySeconds;
            }

            RecomputeLiveRates();

            long curHalfDay = Math.Max(0L, (long)Math.Floor(WorldCalendarSeconds / MsrCalendarAndMarketMath.HistorySampleIntervalSec));
            if (LastHistorySampleHalfDay < 0)
            {
                BackfillHistoryFromCurrentClock();
            }
            else if (curHalfDay > LastHistorySampleHalfDay)
            {
                long steps = curHalfDay - LastHistorySampleHalfDay;
                if (steps >= 4)
                {
                    BackfillHistoryFromCurrentClock();
                }
                else
                {
                    while (LastHistorySampleHalfDay < curHalfDay)
                    {
                        LastHistorySampleHalfDay++;
                        PushLiveSampleToHistory();
                    }
                }
            }
            else if (eventChanged)
            {
                UpdateLatestHistorySampleFromLive();
            }

            if (eventChanged)
                MsrHypervisorContext.StateRevision++;
        }

        public static void RecomputeLiveRates()
        {
            float sum = 0f;
            for (int p = 0; p < 8; p++)
            {
                var path = (MsrHostingPathKind)p;
                float baseWave = MsrCalendarAndMarketMath.EvaluateBaseMarketWave(path, WorldCalendarSeconds, WorldMarketSeed);
                float evDelta = ComputeActiveEventDelta(p);
                float live = MsrCalendarAndMarketMath.Clamp(
                    baseWave + evDelta,
                    MsrCalendarAndMarketMath.MinMarketMultiplier,
                    MsrCalendarAndMarketMath.MaxMarketMultiplier);
                LivePathMultipliers[p] = live;
                sum += live;
            }

            CompositeMarketMultiplier = sum / 8f;
            MsrHypervisorContext.MarketRateMultiplier = CompositeMarketMultiplier;
        }

        public static void BackfillHistoryFromCurrentClock()
        {
            long curHalfDay = Math.Max(0L, (long)Math.Floor(WorldCalendarSeconds / MsrCalendarAndMarketMath.HistorySampleIntervalSec));
            LastHistorySampleHalfDay = curHalfDay;
            _historyHead = 0;

            int count = MsrCalendarAndMarketMath.HistorySampleCount;
            double interval = MsrCalendarAndMarketMath.HistorySampleIntervalSec;

            for (int k = 0; k < count; k++)
            {
                double tSample = WorldCalendarSeconds - (count - 1 - k) * interval;
                for (int p = 0; p < 8; p++)
                {
                    float val = MsrCalendarAndMarketMath.EvaluateBaseMarketWave((MsrHostingPathKind)p, tSample, WorldMarketSeed);
                    if (k == count - 1)
                    {
                        val = MsrCalendarAndMarketMath.Clamp(
                            val + ComputeActiveEventDelta(p),
                            MsrCalendarAndMarketMath.MinMarketMultiplier,
                            MsrCalendarAndMarketMath.MaxMarketMultiplier);
                    }
                    _history[p, k] = val;
                }
            }

            _clientHistorySeed = WorldMarketSeed;
            _clientHistoryHalfDay = LastHistorySampleHalfDay;
            HistoryRevision++;
        }

        public static void SyncClientHistoryToClock()
        {
            long targetHalfDay = Math.Max(0L, (long)Math.Floor(WorldCalendarSeconds / MsrCalendarAndMarketMath.HistorySampleIntervalSec));
            if (_clientHistorySeed != WorldMarketSeed || _clientHistoryHalfDay < 0 || Math.Abs(targetHalfDay - _clientHistoryHalfDay) >= 4)
            {
                BackfillHistoryFromCurrentClock();
                return;
            }

            while (_clientHistoryHalfDay < targetHalfDay)
            {
                _clientHistoryHalfDay++;
                LastHistorySampleHalfDay = _clientHistoryHalfDay;
                RecomputeLiveRates();
                PushLiveSampleToHistory();
            }

            RecomputeLiveRates();
            UpdateLatestHistorySampleFromLive();
        }

        public static float GetPathMarketMultiplier(MsrHostingPathKind path)
        {
            int idx = (int)path;
            if (idx < 0 || idx >= 8) return 1.0f;
            float v = LivePathMultipliers[idx];
            return v > 0.01f ? v : 1.0f;
        }

        public static float GetPathDelta24h(MsrHostingPathKind path)
        {
            int idx = (int)path;
            if (idx < 0 || idx >= 8) return 0f;
            float prev = GetHistorySample(idx, MsrCalendarAndMarketMath.HistorySampleCount - 3);
            return LivePathMultipliers[idx] - prev;
        }

        public static float GetLiveReputationYieldMultiplier(MsrHostingPathKind path)
        {
            int idx = (int)path;
            float baseMult = (idx >= 0 && idx < MsrHypervisorContext.Reputations.Length)
                ? MsrCalendarAndMarketMath.EvaluateReputationYieldMultiplier(MsrHypervisorContext.Reputations[idx].Xp)
                : 1.0f;
            if (MsrResearchEngine.IsUnlocked(MsrResearchNodeId.TunnelCompT4))
                baseMult += 0.03f;
            return baseMult;
        }

        public static float GetContractEffectiveRateMultiplier(MsrActiveContract c)
        {
            if (c == null) return 1.0f;
            return c.GetEffectiveRateMultiplier(GetLiveReputationYieldMultiplier(c.Path));
        }

        public static float GetOfferEffectiveRateMultiplier(MsrContractOffer o)
        {
            if (o == null) return 1.0f;
            return MsrCalendarAndMarketMath.CombineRateMultipliers(
                GetPathMarketMultiplier(o.Path),
                GetLiveReputationYieldMultiplier(o.Path));
        }

        public static bool HasAnyBoomSector(float threshold = 1.14f)
        {
            for (int p = 0; p < 8; p++)
            {
                if (LivePathMultipliers[p] >= threshold)
                    return true;
            }
            return false;
        }

        public static float GetHistorySample(int pathIdx, int chronologicalIdx)
        {
            int p = pathIdx < 0 ? 0 : (pathIdx >= 8 ? 7 : pathIdx);
            int count = MsrCalendarAndMarketMath.HistorySampleCount;
            int ci = chronologicalIdx < 0 ? 0 : (chronologicalIdx >= count ? count - 1 : chronologicalIdx);
            int slot = (_historyHead + ci) % count;
            float v = _history[p, slot];
            return v > 0.01f ? v : 1.0f;
        }

        public static void AppendHistorySerializedLines(StringBuilder sb)
        {
            if (sb == null) return;
            var inv = CultureInfo.InvariantCulture;
            int count = MsrCalendarAndMarketMath.HistorySampleCount;
            for (int p = 0; p < 8; p++)
            {
                sb.Append("MKTH|");
                sb.Append(p.ToString(inv));
                for (int k = 0; k < count; k++)
                {
                    sb.Append('|');
                    sb.Append(GetHistorySample(p, k).ToString("F3", inv));
                }
                sb.AppendLine();
            }
        }

        public static bool ImportHistoryLine(string[] p)
        {
            if (p == null || p.Length < 4) return false;
            if (!int.TryParse(p[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int pathIdx)) return false;
            if (pathIdx < 0 || pathIdx >= 8) return false;

            int count = MsrCalendarAndMarketMath.HistorySampleCount;
            _historyHead = 0;
            int available = p.Length - 2;
            int copyCount = Math.Min(count, available);
            int startDst = count - copyCount;

            for (int k = 0; k < startDst; k++)
                _history[pathIdx, k] = 1.0f;

            for (int k = 0; k < copyCount; k++)
            {
                if (float.TryParse(p[2 + k], NumberStyles.Float, CultureInfo.InvariantCulture, out float parsed) &&
                    !float.IsNaN(parsed) && !float.IsInfinity(parsed) && parsed > 0.01f)
                {
                    _history[pathIdx, startDst + k] = MsrCalendarAndMarketMath.Clamp(
                        parsed,
                        MsrCalendarAndMarketMath.MinMarketMultiplier,
                        MsrCalendarAndMarketMath.MaxMarketMultiplier);
                }
                else
                {
                    _history[pathIdx, startDst + k] = 1.0f;
                }
            }

            _clientHistorySeed = WorldMarketSeed;
            _clientHistoryHalfDay = LastHistorySampleHalfDay;
            HistoryRevision++;
            return true;
        }

        private static float ComputeActiveEventDelta(int pathIdx)
        {
            float sum = 0f;
            for (int i = 0; i < ActiveEvents.Count; i++)
            {
                MsrActiveMarketEvent ae = ActiveEvents[i];
                MsrMarketEventDef def = GetEventDef(ae.CatalogId);
                if ((int)def.PrimaryPath == pathIdx) sum += def.PrimaryDelta;
                if (def.SecondaryPathIdx == pathIdx) sum += def.SecondaryDelta;
            }
            return sum;
        }

        private static void SpawnRandomEvent()
        {
            int catCount = EventCatalog.Length;
            int start = MsrHypervisorContext.Rng.Next(catCount);
            int chosen = -1;
            for (int offset = 0; offset < catCount; offset++)
            {
                int cand = (start + offset) % catCount;
                bool dup = false;
                for (int i = 0; i < ActiveEvents.Count; i++)
                {
                    if (ActiveEvents[i].CatalogId == cand) { dup = true; break; }
                }
                if (!dup) { chosen = cand; break; }
            }
            if (chosen < 0) return;

            MsrMarketEventDef def = EventCatalog[chosen];
            float days = def.MinDays + (float)MsrHypervisorContext.Rng.NextDouble() * Math.Max(0.5f, def.MaxDays - def.MinDays);
            float durSec = days * MsrCalendarAndMarketMath.ContractDaySeconds;
            ActiveEvents.Add(new MsrActiveMarketEvent
            {
                CatalogId = chosen,
                RemainingSec = durSec,
                TotalDurationSec = durSec
            });
        }

        private static void PushLiveSampleToHistory()
        {
            for (int p = 0; p < 8; p++)
                _history[p, _historyHead] = LivePathMultipliers[p];

            _historyHead = (_historyHead + 1) % MsrCalendarAndMarketMath.HistorySampleCount;
            _clientHistorySeed = WorldMarketSeed;
            _clientHistoryHalfDay = LastHistorySampleHalfDay;
            HistoryRevision++;
        }

        private static void UpdateLatestHistorySampleFromLive()
        {
            int count = MsrCalendarAndMarketMath.HistorySampleCount;
            int latestSlot = (_historyHead + count - 1) % count;
            for (int p = 0; p < 8; p++)
                _history[p, latestSlot] = LivePathMultipliers[p];
            HistoryRevision++;
        }
    }
}
