using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace ModularServerRack.Simulation
{
    /// <summary>
    /// Definition of one sequential chapter inside a Faction's Story Arc (loaded from XML).
    /// Supports both the 36 built-in chapters (3 per Stationeers Faction) and custom player-authored arcs.
    /// </summary>
    public sealed class MsrStoryArcChapterDef
    {
        public readonly string Id;
        public readonly MsrFactionId Faction;
        public readonly int Stage;
        public readonly string PrereqChapterId;
        public readonly MsrHostingPathKind Path;
        public readonly int Tier;
        public readonly MsrWorkloadMode Mode;
        public readonly MsrContractSize Size;
        public readonly string Title;
        public readonly string VmPrefix;
        public readonly string[] CoreRoles;
        public readonly string[] ScaleRoles;
        public readonly string StoryBrief;
        public readonly string CompletionNote;

        public readonly float VmCountMul;
        public readonly float MaxScaleMul;
        public readonly float CpuMul;
        public readonly float RamMul;
        public readonly float GpuMul;
        public readonly int AddGpuBaseCores;
        public readonly float StorageMul;
        public readonly float IoMul;
        public readonly float WanMul;
        public readonly float BatchDurationMul;
        public readonly float PayoutMul;
        public readonly int TermDaysOverride;
        public readonly int BonusRepXp;

        public readonly int ExtraMinWanTier;
        public readonly bool RequirePin;
        public readonly bool RequireBlackBox;
        public readonly bool RequireZeroThrottle;

        public readonly bool IsCustom;
        public readonly string SourcePack;

        public MsrStoryArcChapterDef(
            string id,
            MsrFactionId faction,
            int stage,
            string prereqChapterId,
            MsrHostingPathKind path,
            int tier,
            MsrWorkloadMode mode,
            MsrContractSize size,
            string title,
            string vmPrefix,
            string[] coreRoles,
            string[] scaleRoles,
            string storyBrief,
            string completionNote,
            float vmCountMul = 1f,
            float maxScaleMul = 1f,
            float cpuMul = 1f,
            float ramMul = 1f,
            float gpuMul = 1f,
            int addGpuBaseCores = 0,
            float storageMul = 1f,
            float ioMul = 1f,
            float wanMul = 1f,
            float batchDurationMul = 1f,
            float payoutMul = 1.25f,
            int termDaysOverride = 0,
            int bonusRepXp = 60,
            int extraMinWanTier = 0,
            bool requirePin = false,
            bool requireBlackBox = false,
            bool requireZeroThrottle = false,
            bool isCustom = false,
            string sourcePack = "Built-In")
        {
            Id = id ?? string.Empty;
            Faction = faction;
            Stage = Math.Max(1, stage);
            PrereqChapterId = prereqChapterId ?? string.Empty;
            Path = path;
            Tier = Mathf.Clamp(tier, 1, 4);
            Mode = mode;
            Size = size;
            Title = title ?? Id;
            VmPrefix = vmPrefix ?? string.Empty;
            CoreRoles = coreRoles != null && coreRoles.Length > 0 ? coreRoles : new[] { "ctrl", "wrk" };
            ScaleRoles = scaleRoles != null && scaleRoles.Length > 0 ? scaleRoles : new[] { "wrk" };
            StoryBrief = storyBrief ?? string.Empty;
            CompletionNote = completionNote ?? string.Empty;
            VmCountMul = vmCountMul;
            MaxScaleMul = maxScaleMul;
            CpuMul = cpuMul;
            RamMul = ramMul;
            GpuMul = gpuMul;
            AddGpuBaseCores = addGpuBaseCores;
            StorageMul = storageMul;
            IoMul = ioMul;
            WanMul = wanMul;
            BatchDurationMul = batchDurationMul;
            PayoutMul = payoutMul;
            TermDaysOverride = Math.Max(0, termDaysOverride);
            BonusRepXp = Math.Max(0, bonusRepXp);
            ExtraMinWanTier = Math.Max(0, extraMinWanTier);
            RequirePin = requirePin;
            RequireBlackBox = requireBlackBox;
            RequireZeroThrottle = requireZeroThrottle;
            IsCustom = isCustom;
            SourcePack = sourcePack ?? "Built-In";
        }

        public MsrContractBlueprint ToBlueprint()
        {
            return new MsrContractBlueprint(
                Title, Path, Tier, Mode, CoreRoles, ScaleRoles,
                vmCountMul: VmCountMul, maxScaleMul: MaxScaleMul,
                cpuMul: CpuMul, ramMul: RamMul, gpuMul: GpuMul,
                addGpuBaseCores: AddGpuBaseCores, storageMul: StorageMul,
                ioMul: IoMul, wanMul: WanMul, batchDurationMul: BatchDurationMul,
                payoutMul: PayoutMul, extraMinWanTier: ExtraMinWanTier,
                requirePin: RequirePin, requireBlackBox: RequireBlackBox,
                requireZeroThrottle: RequireZeroThrottle,
                id: Id, faction: Faction, storyBrief: StoryBrief,
                isCustom: IsCustom, sourcePack: SourcePack);
        }
    }

    /// <summary>
    /// Tracks world-persistent Faction Story Arc completion (<c>STORY|</c> records),
    /// resolves unlocked next chapters, and generates highlighted Story tenders.
    /// </summary>
    public static class MsrStoryArcService
    {
        private static readonly List<MsrStoryArcChapterDef> _allChapters = new List<MsrStoryArcChapterDef>(40);
        private static readonly Dictionary<string, MsrStoryArcChapterDef> _byId =
            new Dictionary<string, MsrStoryArcChapterDef>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<MsrFactionId, List<MsrStoryArcChapterDef>> _byFaction =
            new Dictionary<MsrFactionId, List<MsrStoryArcChapterDef>>(12);

        // World-persistent completed chapter IDs
        private static readonly HashSet<string> _completedIds =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public static IReadOnlyList<MsrStoryArcChapterDef> AllChapters
        {
            get
            {
                MsrContractXmlLoader.EnsureLoaded();
                return _allChapters;
            }
        }

        internal static void ClearCatalog()
        {
            _allChapters.Clear();
            _byId.Clear();
            _byFaction.Clear();
        }

        internal static void RegisterChapter(MsrStoryArcChapterDef chapter)
        {
            if (chapter == null || string.IsNullOrWhiteSpace(chapter.Id) || chapter.Faction == MsrFactionId.None)
                return;

            if (_byId.TryGetValue(chapter.Id, out MsrStoryArcChapterDef existing))
            {
                int idx = _allChapters.IndexOf(existing);
                if (idx >= 0) _allChapters[idx] = chapter;
                if (_byFaction.TryGetValue(existing.Faction, out var oldList))
                    oldList.Remove(existing);
            }
            else
            {
                _allChapters.Add(chapter);
            }

            _byId[chapter.Id] = chapter;
            if (!_byFaction.TryGetValue(chapter.Faction, out var list))
            {
                list = new List<MsrStoryArcChapterDef>(4);
                _byFaction[chapter.Faction] = list;
            }
            list.Add(chapter);
            list.Sort((a, b) =>
            {
                int cmp = a.Stage.CompareTo(b.Stage);
                return cmp != 0 ? cmp : string.Compare(a.Id, b.Id, StringComparison.OrdinalIgnoreCase);
            });
        }

        public static void ResetWorldProgress()
        {
            _completedIds.Clear();
        }

        public static bool IsCompleted(string chapterId)
        {
            return !string.IsNullOrEmpty(chapterId) && _completedIds.Contains(chapterId);
        }

        public static MsrStoryArcChapterDef FindChapter(string chapterId)
        {
            MsrContractXmlLoader.EnsureLoaded();
            if (string.IsNullOrWhiteSpace(chapterId)) return null;
            return _byId.TryGetValue(chapterId.Trim(), out MsrStoryArcChapterDef def) ? def : null;
        }

        public static IReadOnlyList<MsrStoryArcChapterDef> GetChaptersForFaction(MsrFactionId faction)
        {
            MsrContractXmlLoader.EnsureLoaded();
            return _byFaction.TryGetValue(faction, out var list) ? list : (IReadOnlyList<MsrStoryArcChapterDef>)Array.Empty<MsrStoryArcChapterDef>();
        }

        public static int GetCompletedCount(MsrFactionId faction)
        {
            IReadOnlyList<MsrStoryArcChapterDef> chapters = GetChaptersForFaction(faction);
            int done = 0;
            for (int i = 0; i < chapters.Count; i++)
                if (_completedIds.Contains(chapters[i].Id)) done++;
            return done;
        }

        public static int GetTotalCount(MsrFactionId faction) => GetChaptersForFaction(faction).Count;

        public static int GetTotalCompletedChapters()
        {
            MsrContractXmlLoader.EnsureLoaded();
            int count = 0;
            for (int i = 0; i < _allChapters.Count; i++)
                if (_completedIds.Contains(_allChapters[i].Id)) count++;
            return count;
        }

        public static int GetTotalChapters()
        {
            MsrContractXmlLoader.EnsureLoaded();
            return _allChapters.Count;
        }

        public static bool ArePrereqsMet(MsrStoryArcChapterDef chapter)
        {
            if (chapter == null) return false;
            if (!string.IsNullOrEmpty(chapter.PrereqChapterId))
                return _completedIds.Contains(chapter.PrereqChapterId);

            if (chapter.Stage <= 1) return true;

            // Default stage chain: require at least one chapter of (Stage - 1) for the same faction to be completed
            IReadOnlyList<MsrStoryArcChapterDef> list = GetChaptersForFaction(chapter.Faction);
            bool foundPrevStage = false;
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i].Stage == chapter.Stage - 1)
                {
                    foundPrevStage = true;
                    if (_completedIds.Contains(list[i].Id))
                        return true;
                }
            }
            return !foundPrevStage;
        }

        /// <summary>Returns the next incomplete, prerequisite-unlocked Story Chapter for the given Faction.</summary>
        public static MsrStoryArcChapterDef GetNextUnlockedChapter(MsrFactionId faction)
        {
            IReadOnlyList<MsrStoryArcChapterDef> list = GetChaptersForFaction(faction);
            for (int i = 0; i < list.Count; i++)
            {
                MsrStoryArcChapterDef ch = list[i];
                if (_completedIds.Contains(ch.Id)) continue;
                if (ArePrereqsMet(ch)) return ch;
            }
            return null;
        }

        public static bool IsChapterActiveOrOnBoard(string chapterId)
        {
            if (string.IsNullOrEmpty(chapterId)) return false;
            for (int i = 0; i < MsrHypervisorContext.ActiveContracts.Count; i++)
            {
                if (string.Equals(MsrHypervisorContext.ActiveContracts[i].StoryChapterId, chapterId, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            for (int i = 0; i < MsrHypervisorContext.AvailableOffers.Count; i++)
            {
                if (string.Equals(MsrHypervisorContext.AvailableOffers[i].StoryChapterId, chapterId, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Collects all unlocked, uncompleted, not-currently-running/listed Story Chapters eligible
        /// to flow onto the Rolling Tender Board under the strict Dual-Gate tier ceiling.
        /// </summary>
        public static void CollectEligibleStoryChapters(List<MsrStoryArcChapterDef> output)
        {
            output.Clear();
            MsrContractXmlLoader.EnsureLoaded();
            IReadOnlyList<MsrFactionDef> factions = MsrFactionCatalog.All;
            for (int i = 0; i < factions.Count; i++)
            {
                MsrStoryArcChapterDef next = GetNextUnlockedChapter(factions[i].Id);
                if (next == null) continue;
                if (IsChapterActiveOrOnBoard(next.Id)) continue;
                // Strict Dual-Gate enforcement: never leak T2–T4 Story Chapters before that tier is unlocked
                int maxAllowed = MsrContractTierGate.GetMaxUnlockedTierForPath(next.Path);
                if (next.Tier > maxAllowed) continue;
                output.Add(next);
            }
        }

        /// <summary>
        /// Marks a Story Arc chapter complete, returns its lore completion note and bonus Rep XP,
        /// and nudges the Tender Board so the next chapter flows in soon.
        /// </summary>
        public static bool CompleteChapter(string chapterId, out MsrStoryArcChapterDef chapter)
        {
            chapter = FindChapter(chapterId);
            if (string.IsNullOrWhiteSpace(chapterId)) return false;
            bool newlyCompleted = _completedIds.Add(chapterId.Trim());
            if (newlyCompleted)
            {
                MsrTenderBoardService.NudgeForUnlockedStory();
                MsrHypervisorContext.StateRevision++;
                MsrHypervisorContext.RequestImmediateNetworkSync();
            }
            return newlyCompleted;
        }

        /// <summary>Builds a playable <see cref="MsrContractOffer"/> from a Story Arc chapter definition.</summary>
        public static MsrContractOffer CreateOfferForChapter(
            MsrStoryArcChapterDef chapter,
            int offerId,
            System.Random rng)
        {
            if (chapter == null) return null;
            MsrContractBlueprint bp = chapter.ToBlueprint();
            MsrContractOffer offer = MsrContractGenerator.CreateOfferFromBlueprint(
                bp,
                chapter.Faction,
                chapter.Size,
                offerId,
                rng,
                preferLongTerm: chapter.Stage >= 2,
                termDaysOverride: chapter.TermDaysOverride);

            offer.BlueprintId = chapter.Id;
            offer.StoryChapterId = chapter.Id;
            offer.StoryStage = chapter.Stage;
            offer.StoryBrief = chapter.StoryBrief;
            if (!string.IsNullOrWhiteSpace(chapter.VmPrefix))
                offer.VmPrefix = chapter.VmPrefix;
            offer.ReputationReward = Math.Max(offer.ReputationReward, chapter.BonusRepXp);
            return offer;
        }

        internal static void AppendSerializedLines(StringBuilder sb)
        {
            foreach (string id in _completedIds)
            {
                if (!string.IsNullOrEmpty(id))
                    sb.Append("STORY|").AppendLine(id);
            }
        }

        internal static void ImportSerializedLine(string chapterId)
        {
            if (!string.IsNullOrWhiteSpace(chapterId))
                _completedIds.Add(chapterId.Trim());
        }
    }
}
