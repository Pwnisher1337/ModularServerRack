using System;
using System.Collections.Generic;
using UnityEngine;

namespace ModularServerRack.Simulation
{
    /// <summary>
    /// Organic Rolling Tender Board manager (replaces manual Refresh-button cheese).
    /// Maintains 14–18 open tenders with staggered 20–45 minute bidding windows (35–55 min for
    /// Faction Story Arcs &amp; Dedicated leases) and spawns 1 fresh tender every ~3–4 minutes
    /// (accelerating to ~60–95 s whenever the board dips below 14 open tenders).
    /// Persisted cleanly across save/reload via <c>TBRD|</c> and per-offer timers on <c>OFF|</c>.
    /// </summary>
    public static class MsrTenderBoardService
    {
        public const int SoftMinTenders = 14;
        public const int InitialBoardCount = 16;
        public const int MaxTenders = 18;
        public const int TargetStoryTenders = 3;
        public const int TargetDedicatedTenders = 3;

        public const float NormalArrivalMinSec = 180f; // 3m
        public const float NormalArrivalMaxSec = 240f; // 4m
        public const float CatchupArrivalMinSec = 60f; // 1m when board < SoftMinTenders
        public const float CatchupArrivalMaxSec = 95f;

        private static readonly List<MsrStoryArcChapterDef> _storyScratch = new List<MsrStoryArcChapterDef>(12);
        private static readonly int[] _pathCountsScratch = new int[8];
        private static int _lastObservedGlobalTier = 1;

        public static float NextTenderArrivalSec
        {
            get => MsrHypervisorContext.NextTenderArrivalSec;
            internal set => MsrHypervisorContext.NextTenderArrivalSec = value;
        }

        public static void EnsureBoardPopulated()
        {
            MsrContractXmlLoader.EnsureLoaded();
            List<MsrContractOffer> board = MsrHypervisorContext.AvailableOffers;

            if (board.Count == 0)
            {
                SeedInitialBoard(MsrHypervisorContext.Rng);
                MsrHypervisorContext.StateRevision++;
                return;
            }

            // Seamlessly backfill faction, lore brief & staggered bidding windows on offers loaded from pre-0.7.0 saves
            bool mutated = false;
            System.Random rng = MsrHypervisorContext.Rng;
            for (int i = 0; i < board.Count; i++)
            {
                MsrContractOffer o = board[i];
                if (o.Faction == MsrFactionId.None)
                {
                    o.Faction = MsrFactionCatalog.ResolveFaction(MsrFactionId.None, o.ClientName, o.Path);
                    mutated = true;
                }
                if (string.IsNullOrEmpty(o.StoryBrief) && MsrContractCatalog.TryGetBlueprint(o.Title, out MsrContractBlueprint bp) && !string.IsNullOrEmpty(bp.StoryBrief))
                {
                    o.StoryBrief = bp.StoryBrief;
                    if (string.IsNullOrEmpty(o.BlueprintId)) o.BlueprintId = bp.Id;
                    mutated = true;
                }
                if (o.TotalWindowSec <= 1f)
                {
                    float total = RollWindowSeconds(o, rng);
                    o.TotalWindowSec = total;
                    o.RemainingWindowSec = Mathf.Lerp(total * 0.35f, total * 0.95f, (float)rng.NextDouble());
                    o.AgeOnBoardSec = Mathf.Max(200f, total - o.RemainingWindowSec);
                    mutated = true;
                }
            }

            // Ensure at least 2 Story Arc tenders exist when loading an existing save for the first time
            int storyCount = CountStoryTenders(board);
            if (storyCount == 0)
            {
                int added = TryInjectStoryTenders(TargetStoryTenders, rng, staggeredAge: true);
                if (added > 0) mutated = true;
            }

            if (MsrHypervisorContext.NextTenderArrivalSec <= 0f)
                MsrHypervisorContext.NextTenderArrivalSec = RollNextArrivalSeconds(board.Count, rng);

            if (mutated)
                MsrHypervisorContext.StateRevision++;
        }

        /// <summary>Advances all bidding-window countdowns, expires timed-out tenders, and rolls in new ones.</summary>
        public static void TickTenderBoard(float dt)
        {
            if (dt <= 0f) return;
            EnsureBoardPopulated();

            List<MsrContractOffer> board = MsrHypervisorContext.AvailableOffers;
            System.Random rng = MsrHypervisorContext.Rng;
            bool changed = false;

            // 0. Detect newly unlocked Hardware+Reputation Tier (T1->T2->T3->T4) and surface fresh tenders within 10s
            int curGlobalTier = MsrContractTierGate.GetGlobalMaxUnlockedTier();
            if (curGlobalTier > _lastObservedGlobalTier)
            {
                _lastObservedGlobalTier = curGlobalTier;
                if (MsrHypervisorContext.NextTenderArrivalSec > 10f)
                    MsrHypervisorContext.NextTenderArrivalSec = 10f;
            }
            else if (curGlobalTier < _lastObservedGlobalTier)
            {
                _lastObservedGlobalTier = curGlobalTier;
            }

            // 1. Advance offer timers & expire tenders whose bidding window closed
            for (int i = board.Count - 1; i >= 0; i--)
            {
                MsrContractOffer o = board[i];
                if (o.TotalWindowSec <= 1f)
                {
                    o.TotalWindowSec = RollWindowSeconds(o, rng);
                    o.RemainingWindowSec = o.TotalWindowSec;
                }

                o.AgeOnBoardSec += dt;
                o.RemainingWindowSec -= dt;

                // Keep at least 6 tenders on the board even during extreme edge cases
                if (o.RemainingWindowSec <= 0f && board.Count > 6)
                {
                    board.RemoveAt(i);
                    changed = true;
                }
            }

            // 2. Count down next organic tender arrival
            MsrHypervisorContext.NextTenderArrivalSec -= dt;
            if (MsrHypervisorContext.NextTenderArrivalSec <= 0f)
            {
                if (board.Count < MaxTenders)
                {
                    if (SpawnOneRollingTender(rng, initialStaggered: false))
                        changed = true;
                }
                MsrHypervisorContext.NextTenderArrivalSec = RollNextArrivalSeconds(board.Count, rng);
            }

            // 3. Emergency floor: if board ever drops below 8 (e.g. player accepted 6 tenders at once), top up 1 immediately
            if (board.Count < 8)
            {
                if (SpawnOneRollingTender(rng, initialStaggered: false))
                    changed = true;
            }

            if (changed)
            {
                MsrHypervisorContext.StateRevision++;
                MsrHypervisorContext.RequestImmediateNetworkSync();
            }
        }

        public static void NudgeForUnlockedStory()
        {
            if (MsrHypervisorContext.NextTenderArrivalSec > 15f)
                MsrHypervisorContext.NextTenderArrivalSec = 15f;
        }

        /// <summary>
        /// Strictly Creative-only full board reroll (blocked on Easy / Normal / Stationeer to prevent cheese).
        /// </summary>
        public static bool TryCreativeRerollBoard(int seed = 0)
        {
            if (!MsrDifficultyProfile.AllowManualOfferRefresh)
                return false;

            if (seed != 0 && seed == MsrHypervisorContext.LastOfferRefreshSeed)
                return false;
            if (seed != 0)
                MsrHypervisorContext.LastOfferRefreshSeed = seed;

            System.Random rng = seed != 0 ? new System.Random(seed) : MsrHypervisorContext.Rng;
            MsrHypervisorContext.AvailableOffers.Clear();
            SeedInitialBoard(rng);
            MsrHypervisorContext.StateRevision++;
            MsrHypervisorContext.RequestImmediateNetworkSync();
            return true;
        }

        private static void SeedInitialBoard(System.Random rng)
        {
            List<MsrContractOffer> board = MsrHypervisorContext.AvailableOffers;
            board.Clear();

            // 1. Seed 3 active Story Arc tenders so narrative hooks are immediately visible
            TryInjectStoryTenders(TargetStoryTenders, rng, staggeredAge: true);

            // 2. Seed commercial tenders across all 8 Hosting Paths + Dedicated Group offers up to InitialBoardCount (16)
            HashSet<string> excluded = MsrHypervisorContext.BuildExcludedOfferTitles(includeAvailableOffers: true);

            // Ensure every Hosting Path gets at least 1 commercial tender on initial seed (strictly within Dual-Gate tier!)
            for (int p = 0; p < 8 && board.Count < InitialBoardCount - 2; p++)
            {
                var path = (MsrHostingPathKind)p;
                int allowedTier = MsrContractTierGate.GetMaxUnlockedTierForPath(path);
                int tier = MsrContractGenerator.PickTierForRank(allowedTier, path, rng, preferEntry: p % 2 == 0);
                MsrContractSize size = MsrContractGenerator.PickSharedSizeForRank(allowedTier, rng, preferCompact: p % 2 == 0);
                MsrContractOffer o = MsrContractGenerator.CreateOffer(
                    path, tier, MsrHypervisorContext.NextOfferId++, rng, excluded, size, preferLongTerm: p % 2 == 1);
                AssignInitialStaggeredWindow(o, board.Count, InitialBoardCount, rng);
                board.Add(o);
                excluded.Add(o.Title);
            }

            // Fill remaining slots (Dedicated Group leases only once T2+ is unlocked)
            int safety = 0;
            while (board.Count < InitialBoardCount && safety++ < 32)
            {
                if (!SpawnOneRollingTender(rng, initialStaggered: true))
                    break;
            }

            _lastObservedGlobalTier = MsrContractTierGate.GetGlobalMaxUnlockedTier();
            MsrHypervisorContext.NextTenderArrivalSec = RollNextArrivalSeconds(board.Count, rng);
        }

        private static bool SpawnOneRollingTender(System.Random rng, bool initialStaggered)
        {
            List<MsrContractOffer> board = MsrHypervisorContext.AvailableOffers;

            // Priority 1: keep 2-3 Story Arc chapters present when unlocked chapters exist
            if (CountStoryTenders(board) < TargetStoryTenders)
            {
                if (TryInjectStoryTenders(1, rng, staggeredAge: initialStaggered) > 0)
                    return true;
            }

            HashSet<string> excluded = MsrHypervisorContext.BuildExcludedOfferTitles(includeAvailableOffers: true);

            // Count current commercial offers per Hosting Path to favor underrepresented paths
            Array.Clear(_pathCountsScratch, 0, _pathCountsScratch.Length);
            int dedicatedCount = 0;
            for (int i = 0; i < board.Count; i++)
            {
                MsrContractOffer existing = board[i];
                if (existing.IsDedicatedGroup) dedicatedCount++;
                int pi = (int)existing.Path;
                if (pi >= 0 && pi < 8) _pathCountsScratch[pi]++;
            }

            int minCount = int.MaxValue;
            for (int p = 0; p < 8; p++)
                if (_pathCountsScratch[p] < minCount) minCount = _pathCountsScratch[p];

            // Pick randomly among least-represented paths
            int pickedPath = 0;
            int ties = 0;
            for (int p = 0; p < 8; p++)
            {
                if (_pathCountsScratch[p] <= minCount + 1)
                {
                    ties++;
                    if (rng.Next(ties) == 0) pickedPath = p;
                }
            }

            var path = (MsrHostingPathKind)pickedPath;
            int allowedTier = MsrContractTierGate.GetMaxUnlockedTierForPath(path);
            bool spawnDedicated = allowedTier >= 2 && dedicatedCount < TargetDedicatedTenders && rng.Next(100) < 24;

            int tier = MsrContractGenerator.PickTierForRank(allowedTier, path, rng, preferEntry: rng.Next(100) < 35);
            MsrContractSize size;
            if (spawnDedicated)
            {
                tier = Mathf.Clamp(Math.Max(2, tier), 2, allowedTier);
                size = MsrContractSize.DedicatedGroup;
            }
            else
            {
                size = MsrContractGenerator.PickSharedSizeForRank(allowedTier, rng, preferCompact: rng.Next(100) < 40);
            }

            MsrContractOffer offer = MsrContractGenerator.CreateOffer(
                path, tier, MsrHypervisorContext.NextOfferId++, rng, excluded, size, preferLongTerm: spawnDedicated || rng.Next(100) < 45);

            if (initialStaggered)
            {
                AssignInitialStaggeredWindow(offer, board.Count, InitialBoardCount, rng);
            }
            else
            {
                float total = RollWindowSeconds(offer, rng);
                offer.TotalWindowSec = total;
                offer.RemainingWindowSec = total;
                offer.AgeOnBoardSec = 0f;
            }

            board.Add(offer);
            return true;
        }

        private static int TryInjectStoryTenders(int maxToAdd, System.Random rng, bool staggeredAge)
        {
            if (maxToAdd <= 0) return 0;
            MsrStoryArcService.CollectEligibleStoryChapters(_storyScratch);
            if (_storyScratch.Count == 0) return 0;

            // Shuffle eligible chapters cleanly
            for (int i = _storyScratch.Count - 1; i > 0; i--)
            {
                int j = rng.Next(i + 1);
                MsrStoryArcChapterDef tmp = _storyScratch[i];
                _storyScratch[i] = _storyScratch[j];
                _storyScratch[j] = tmp;
            }

            // Favor highest unlocked tier / ongoing story progressions slightly while preserving variety
            int globalTier = MsrContractTierGate.GetGlobalMaxUnlockedTier();
            _storyScratch.Sort((a, b) =>
            {
                int aInTier = a.Tier <= globalTier ? 0 : 1;
                int bInTier = b.Tier <= globalTier ? 0 : 1;
                return aInTier.CompareTo(bInTier);
            });

            int added = 0;
            List<MsrContractOffer> board = MsrHypervisorContext.AvailableOffers;
            for (int i = 0; i < _storyScratch.Count && added < maxToAdd && board.Count < MaxTenders; i++)
            {
                MsrContractOffer offer = MsrStoryArcService.CreateOfferForChapter(
                    _storyScratch[i], MsrHypervisorContext.NextOfferId++, rng);
                if (offer == null) continue;

                float total = RollWindowSeconds(offer, rng);
                offer.TotalWindowSec = total;
                if (staggeredAge)
                {
                    offer.RemainingWindowSec = Mathf.Lerp(total * 0.55f, total * 0.95f, (float)rng.NextDouble());
                    offer.AgeOnBoardSec = Mathf.Max(200f, total - offer.RemainingWindowSec);
                }
                else
                {
                    offer.RemainingWindowSec = total;
                    offer.AgeOnBoardSec = 0f;
                }

                board.Add(offer);
                added++;
            }
            return added;
        }

        private static int CountStoryTenders(List<MsrContractOffer> board)
        {
            int count = 0;
            for (int i = 0; i < board.Count; i++)
                if (board[i].IsStoryArc) count++;
            return count;
        }

        public static float RollWindowSeconds(MsrContractOffer o, System.Random rng)
        {
            if (o == null) return 1800f;
            float minSec, maxSec;
            if (o.IsStoryArc)
            {
                minSec = 2100f; // 35 min
                maxSec = 3300f; // 55 min
            }
            else if (o.IsDedicatedGroup || o.Size == MsrContractSize.High)
            {
                minSec = 2000f; // 33 min
                maxSec = 2700f; // 45 min
            }
            else if (o.Size == MsrContractSize.Medium)
            {
                minSec = 1500f; // 25 min
                maxSec = 2280f; // 38 min
            }
            else
            {
                minSec = 1200f; // 20 min
                maxSec = 1800f; // 30 min
            }
            return Mathf.Round(Mathf.Lerp(minSec, maxSec, (float)rng.NextDouble()));
        }

        private static void AssignInitialStaggeredWindow(MsrContractOffer o, int slotIdx, int totalSlots, System.Random rng)
        {
            float total = RollWindowSeconds(o, rng);
            o.TotalWindowSec = total;
            // Spread remaining windows evenly across 35%..95% of total so the board starts flowing immediately
            float frac = totalSlots > 1 ? Mathf.Lerp(0.35f, 0.95f, (float)slotIdx / (totalSlots - 1)) : 0.8f;
            float jitter = Mathf.Lerp(-0.08f, 0.08f, (float)rng.NextDouble());
            o.RemainingWindowSec = Mathf.Clamp(total * (frac + jitter), 480f, total);
            o.AgeOnBoardSec = Mathf.Max(200f, total - o.RemainingWindowSec);
        }

        private static float RollNextArrivalSeconds(int currentOpenCount, System.Random rng)
        {
            if (currentOpenCount < SoftMinTenders)
                return Mathf.Lerp(CatchupArrivalMinSec, CatchupArrivalMaxSec, (float)rng.NextDouble());
            return Mathf.Lerp(NormalArrivalMinSec, NormalArrivalMaxSec, (float)rng.NextDouble());
        }

        public static string FormatCountdown(float seconds)
        {
            if (seconds <= 0f) return "0m 00s";
            int total = Mathf.CeilToInt(seconds);
            int mins = total / 60;
            int secs = total % 60;
            if (mins >= 60)
            {
                int hrs = mins / 60;
                int remMin = mins % 60;
                return $"{hrs}h {remMin:00}m";
            }
            return $"{mins}m {secs:00}s";
        }
    }
}
