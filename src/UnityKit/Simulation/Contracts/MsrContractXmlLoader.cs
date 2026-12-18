using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Xml.Linq;
using BepInEx;
using UnityEngine;

namespace ModularServerRack.Simulation
{
    public sealed class MsrContractLoadReport
    {
        public int PackFilesLoaded;
        public int BuiltInContracts;
        public int StoryChapters;
        public int CustomContracts;
        public int CustomStoryChapters;
        public readonly List<string> Warnings = new List<string>();
        public readonly List<string> Errors = new List<string>();
    }

    /// <summary>
    /// Forward-compatible, schema-versioned (<c>SchemaVersion="1"</c>) XML loader for Factions,
    /// Commercial Contracts, and Story Arc Chapters.
    /// Load priority:
    ///   1. Embedded DLL defaults (zero-failure fallback even in DLL-only or UiPreview runs)
    ///   2. Mod folder <c>Contracts/*.xml</c> (ships on Steam Workshop)
    ///   3. Player custom packs in <c>BepInEx/config/ModularServerRack/Contracts/*.xml</c> (survives updates)
    ///   4. Sibling mod packs in <c>*/ModularServerRackContracts/*.xml</c> (Workshop contract packs)
    /// Implements tolerant reading (unknown tags/attributes warn softly; missing fields default;
    /// partial overrides merge by stable string <c>Id</c>; bad entries are quarantined individually).
    /// </summary>
    public static class MsrContractXmlLoader
    {
        public const int CurrentSchemaVersion = 1;

        private static bool _loaded;
        private static bool _loading;
        private static readonly object _loadLock = new object();

        public static MsrContractLoadReport LastReport { get; private set; } = new MsrContractLoadReport();

        private static readonly string[] BuiltInResourceFiles =
        {
            "factions.xml",
            "story_arcs.xml",
            "contracts.xml"
        };

        private static readonly Dictionary<string, MsrHostingPathKind> PathAliases =
            new Dictionary<string, MsrHostingPathKind>(StringComparer.OrdinalIgnoreCase)
            {
                { "CloudVms",           MsrHostingPathKind.CloudVms },
                { "Cloud",              MsrHostingPathKind.CloudVms },
                { "ScientificSims",     MsrHostingPathKind.ScientificSims },
                { "Scientific",         MsrHostingPathKind.ScientificSims },
                { "Science",            MsrHostingPathKind.ScientificSims },
                { "ColdStorage",        MsrHostingPathKind.ColdStorage },
                { "Storage",            MsrHostingPathKind.ColdStorage },
                { "Archival",           MsrHostingPathKind.ColdStorage },
                { "AiTrainingHosting",  MsrHostingPathKind.AiTrainingHosting },
                { "AiTraining",         MsrHostingPathKind.AiTrainingHosting },
                { "AI",                 MsrHostingPathKind.AiTrainingHosting },
                { "FinancialTrading",   MsrHostingPathKind.FinancialTrading },
                { "Financial",          MsrHostingPathKind.FinancialTrading },
                { "Finance",            MsrHostingPathKind.FinancialTrading },
                { "MediaEntertainment", MsrHostingPathKind.MediaEntertainment },
                { "Media",              MsrHostingPathKind.MediaEntertainment },
                { "CDN",                MsrHostingPathKind.MediaEntertainment },
                { "CadRendering",       MsrHostingPathKind.CadRendering },
                { "CAD",                MsrHostingPathKind.CadRendering },
                { "BlackBoxDefense",    MsrHostingPathKind.BlackBoxDefense },
                { "BlackBox",           MsrHostingPathKind.BlackBoxDefense },
                { "Defense",            MsrHostingPathKind.BlackBoxDefense }
            };

        private static readonly Dictionary<string, MsrWorkloadMode> ModeAliases =
            new Dictionary<string, MsrWorkloadMode>(StringComparer.OrdinalIgnoreCase)
            {
                { "SlaContinuous", MsrWorkloadMode.SlaContinuous },
                { "SLA",           MsrWorkloadMode.SlaContinuous },
                { "Continuous",    MsrWorkloadMode.SlaContinuous },
                { "BatchJob",      MsrWorkloadMode.BatchJob },
                { "Batch",         MsrWorkloadMode.BatchJob }
            };

        private static readonly Dictionary<string, MsrContractSize> SizeAliases =
            new Dictionary<string, MsrContractSize>(StringComparer.OrdinalIgnoreCase)
            {
                { "Low",            MsrContractSize.Low },
                { "Small",          MsrContractSize.Low },
                { "Medium",         MsrContractSize.Medium },
                { "Med",            MsrContractSize.Medium },
                { "High",           MsrContractSize.High },
                { "Large",          MsrContractSize.High },
                { "DedicatedGroup", MsrContractSize.DedicatedGroup },
                { "Dedicated",      MsrContractSize.DedicatedGroup }
            };

        public static void EnsureLoaded()
        {
            if (_loaded || _loading) return;
            lock (_loadLock)
            {
                if (_loaded || _loading) return;
                _loading = true;
                try
                {
                    ReloadAllInternal(scaffoldUserDir: !UI.MsrUiRuntime.IsPreviewMode);
                    _loaded = true;
                }
                finally
                {
                    _loading = false;
                }
            }
        }

        public static MsrContractLoadReport ReloadAll()
        {
            lock (_loadLock)
            {
                _loading = true;
                try
                {
                    ReloadAllInternal(scaffoldUserDir: !UI.MsrUiRuntime.IsPreviewMode);
                    _loaded = true;
                    return LastReport;
                }
                finally
                {
                    _loading = false;
                }
            }
        }

        private static void ReloadAllInternal(bool scaffoldUserDir)
        {
            var report = new MsrContractLoadReport();
            var blueprintsById = new Dictionary<string, MsrContractBlueprint>(160, StringComparer.OrdinalIgnoreCase);
            var orderedBlueprintIds = new List<string>(160);

            MsrFactionCatalog.ResetToBuiltInDefaults();
            MsrStoryArcService.ClearCatalog();

            // 1. Embedded XML resources inside ModularServerRack.dll (guaranteed fallback)
            LoadEmbeddedResources(blueprintsById, orderedBlueprintIds, report);

            // 2. Built-in mod directory Contracts/*.xml (allows live tweaking of bundled files)
            string modContractsDir = ResolveModContractsDir();
            if (!string.IsNullOrEmpty(modContractsDir) && Directory.Exists(modContractsDir))
            {
                LoadDirectoryXmlFiles(modContractsDir, isCustomPack: false, blueprintsById, orderedBlueprintIds, report);
            }

            // 3. Player custom contracts under BepInEx/config/ModularServerRack/Contracts/*.xml
            string userContractsDir = ResolveUserCustomContractsDir();
            if (!string.IsNullOrEmpty(userContractsDir))
            {
                if (scaffoldUserDir)
                    EnsureUserScaffold(userContractsDir);
                if (Directory.Exists(userContractsDir))
                    LoadDirectoryXmlFiles(userContractsDir, isCustomPack: true, blueprintsById, orderedBlueprintIds, report);
            }

            // 4. Sibling modpacks: */ModularServerRackContracts/*.xml in local mods & Steam Workshop
            foreach (string packDir in DiscoverSiblingModPackDirs())
            {
                LoadDirectoryXmlFiles(packDir, isCustomPack: true, blueprintsById, orderedBlueprintIds, report);
            }

            // Commit resolved catalog into MsrContractCatalog
            var finalList = new List<MsrContractBlueprint>(orderedBlueprintIds.Count);
            for (int i = 0; i < orderedBlueprintIds.Count; i++)
            {
                if (blueprintsById.TryGetValue(orderedBlueprintIds[i], out MsrContractBlueprint bp))
                    finalList.Add(bp);
            }

            MsrContractCatalog.ApplyLoadedBlueprints(finalList);

            // Tally stats cleanly
            for (int i = 0; i < finalList.Count; i++)
            {
                if (finalList[i].IsCustom) report.CustomContracts++;
                else report.BuiltInContracts++;
            }
            IReadOnlyList<MsrStoryArcChapterDef> allStory = MsrStoryArcService.AllChapters;
            for (int i = 0; i < allStory.Count; i++)
            {
                if (allStory[i].IsCustom) report.CustomStoryChapters++;
                else report.StoryChapters++;
            }

            LastReport = report;
            LogSummary(report);
        }

        private static void LoadEmbeddedResources(
            Dictionary<string, MsrContractBlueprint> blueprintsById,
            List<string> orderedIds,
            MsrContractLoadReport report)
        {
            Assembly asm = typeof(MsrContractXmlLoader).Assembly;
            string[] names = asm.GetManifestResourceNames();
            for (int f = 0; f < BuiltInResourceFiles.Length; f++)
            {
                string fileName = BuiltInResourceFiles[f];
                string match = null;
                for (int i = 0; i < names.Length; i++)
                {
                    if (names[i].EndsWith("." + fileName, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(names[i], fileName, StringComparison.OrdinalIgnoreCase))
                    {
                        match = names[i];
                        break;
                    }
                }
                if (match == null) continue;
                try
                {
                    using (Stream stream = asm.GetManifestResourceStream(match))
                    {
                        if (stream == null) continue;
                        XDocument doc = XDocument.Load(stream);
                        ParseContractPackDocument(doc, $"embedded:{fileName}", isCustomPack: false, blueprintsById, orderedIds, report);
                    }
                }
                catch (Exception ex)
                {
                    report.Errors.Add($"Failed loading embedded '{fileName}': {ex.Message}");
                }
            }
        }

        private static void LoadDirectoryXmlFiles(
            string dir,
            bool isCustomPack,
            Dictionary<string, MsrContractBlueprint> blueprintsById,
            List<string> orderedIds,
            MsrContractLoadReport report)
        {
            string[] files;
            try
            {
                files = Directory.GetFiles(dir, "*.xml", SearchOption.TopDirectoryOnly);
            }
            catch (Exception ex)
            {
                report.Warnings.Add($"Could not scan '{dir}': {ex.Message}");
                return;
            }

            Array.Sort(files, (a, b) =>
            {
                // Always load factions.xml first, story_arcs.xml second, contracts.xml third, then alphabetical
                int Rank(string p)
                {
                    string n = Path.GetFileName(p);
                    if (string.Equals(n, "factions.xml", StringComparison.OrdinalIgnoreCase)) return 0;
                    if (string.Equals(n, "story_arcs.xml", StringComparison.OrdinalIgnoreCase)) return 1;
                    if (string.Equals(n, "contracts.xml", StringComparison.OrdinalIgnoreCase)) return 2;
                    return 10;
                }
                int cmp = Rank(a).CompareTo(Rank(b));
                return cmp != 0 ? cmp : StringComparer.OrdinalIgnoreCase.Compare(a, b);
            });

            for (int i = 0; i < files.Length; i++)
            {
                string filePath = files[i];
                string shortName = Path.GetFileName(filePath);
                try
                {
                    XDocument doc = XDocument.Load(filePath);
                    ParseContractPackDocument(doc, shortName, isCustomPack, blueprintsById, orderedIds, report);
                    report.PackFilesLoaded++;
                }
                catch (Exception ex)
                {
                    report.Errors.Add($"[{shortName}] XML parse error (file skipped): {ex.Message}");
                }
            }
        }

        private static void ParseContractPackDocument(
            XDocument doc,
            string sourceLabel,
            bool isCustomPack,
            Dictionary<string, MsrContractBlueprint> blueprintsById,
            List<string> orderedIds,
            MsrContractLoadReport report)
        {
            XElement root = doc?.Root;
            if (root == null)
            {
                report.Warnings.Add($"[{sourceLabel}] Empty XML document.");
                return;
            }

            if (!string.Equals(root.Name.LocalName, "MsrContractPack", StringComparison.OrdinalIgnoreCase))
            {
                report.Warnings.Add($"[{sourceLabel}] Expected root <MsrContractPack>, found <{root.Name.LocalName}> (skipped).");
                return;
            }

            int schemaVersion = ParseIntAttr(root, "SchemaVersion", CurrentSchemaVersion);
            if (schemaVersion > CurrentSchemaVersion)
            {
                report.Warnings.Add($"[{sourceLabel}] Pack targets newer SchemaVersion={schemaVersion} (mod supports {CurrentSchemaVersion}); unknown fields will be ignored.");
            }
            string packName = Attr(root, "PackId") ?? Attr(root, "Author") ?? sourceLabel;

            foreach (XElement elem in root.Elements())
            {
                string tag = elem.Name.LocalName;
                if (string.Equals(tag, "Faction", StringComparison.OrdinalIgnoreCase))
                {
                    TryParseFactionElement(elem, sourceLabel, report);
                }
                else if (string.Equals(tag, "Contract", StringComparison.OrdinalIgnoreCase))
                {
                    TryParseContractElement(elem, sourceLabel, packName, isCustomPack, blueprintsById, orderedIds, report);
                }
                else if (string.Equals(tag, "StoryContract", StringComparison.OrdinalIgnoreCase))
                {
                    TryParseStoryElement(elem, sourceLabel, packName, isCustomPack, report);
                }
                else
                {
                    // Tolerant reader: ignore unknown top-level elements gracefully
                    report.Warnings.Add($"[{sourceLabel}] Ignoring unknown element <{tag}>.");
                }
            }
        }

        private static void TryParseFactionElement(XElement el, string src, MsrContractLoadReport report)
        {
            string key = Attr(el, "Id") ?? Attr(el, "Key");
            if (!MsrFactionCatalog.TryParse(key, out MsrFactionId fid))
            {
                report.Errors.Add($"[{src}] <Faction> invalid or missing Id '{key}'.");
                return;
            }

            MsrFactionDef baseDef = MsrFactionCatalog.Get(fid);
            string displayName = Attr(el, "Name") ?? ChildText(el, "Name") ?? baseDef.DisplayName;
            string shortTag = Attr(el, "ShortTag") ?? baseDef.ShortTag;
            string slug = Attr(el, "Slug") ?? baseDef.Slug;
            string accent = Attr(el, "AccentColor") ?? Attr(el, "Color") ?? baseDef.AccentHex;
            string tagline = Attr(el, "Tagline") ?? ChildText(el, "Tagline") ?? baseDef.Tagline;
            string lore = ChildText(el, "Lore") ?? ChildText(el, "Summary") ?? baseDef.LoreSummary;

            MsrHostingPathKind primary = TryParsePath(Attr(el, "PrimaryPath"), out MsrHostingPathKind p1) ? p1 : baseDef.PrimaryPath;
            MsrHostingPathKind secondary = TryParsePath(Attr(el, "SecondaryPath"), out MsrHostingPathKind p2) ? p2 : baseDef.SecondaryPath;

            MsrFactionCatalog.Register(new MsrFactionDef(
                fid, baseDef.Key, displayName, shortTag, slug, accent, tagline, lore, primary, secondary));
        }

        private static void TryParseContractElement(
            XElement el,
            string src,
            string packName,
            bool isCustomPack,
            Dictionary<string, MsrContractBlueprint> byId,
            List<string> orderedIds,
            MsrContractLoadReport report)
        {
            string id = Attr(el, "Id");
            string title = Attr(el, "Title") ?? ChildText(el, "Title");
            if (string.IsNullOrWhiteSpace(id))
            {
                if (!string.IsNullOrWhiteSpace(title))
                    id = MakeSlugId(title);
                else
                {
                    report.Errors.Add($"[{src}] <Contract> skipped: missing both Id and Title.");
                    return;
                }
            }

            byId.TryGetValue(id, out MsrContractBlueprint baseBp);

            // Partial override support: inherit omitted values from baseBp if matching Id exists
            string resolvedTitle = !string.IsNullOrWhiteSpace(title) ? title.Trim() : baseBp?.Title;
            if (string.IsNullOrWhiteSpace(resolvedTitle))
            {
                report.Errors.Add($"[{src}] <Contract Id='{id}'> skipped: missing Title.");
                return;
            }

            MsrHostingPathKind path;
            string rawPath = Attr(el, "Path");
            if (!string.IsNullOrWhiteSpace(rawPath))
            {
                if (!TryParsePath(rawPath, out path))
                {
                    report.Errors.Add($"[{src}] <Contract Id='{id}'> skipped: unknown Path '{rawPath}'.");
                    return;
                }
            }
            else if (baseBp != null)
            {
                path = baseBp.Path;
            }
            else
            {
                report.Errors.Add($"[{src}] <Contract Id='{id}'> skipped: missing Path.");
                return;
            }

            MsrFactionId faction = baseBp != null ? baseBp.Faction : MsrFactionId.None;
            string rawFaction = Attr(el, "Faction");
            if (!string.IsNullOrWhiteSpace(rawFaction))
            {
                if (!MsrFactionCatalog.TryParse(rawFaction, out faction))
                {
                    report.Warnings.Add($"[{src}] <Contract Id='{id}'> unknown Faction '{rawFaction}', inferring from Path.");
                    faction = MsrFactionCatalog.ResolveFaction(MsrFactionId.None, null, path);
                }
            }
            else if (faction == MsrFactionId.None)
            {
                faction = MsrFactionCatalog.ResolveFaction(MsrFactionId.None, null, path);
            }

            int tier = Mathf.Clamp(ParseIntAttr(el, "Tier", baseBp != null ? baseBp.Tier : 1), 1, 4);

            MsrWorkloadMode mode = baseBp != null ? baseBp.Mode : MsrWorkloadMode.SlaContinuous;
            string rawMode = Attr(el, "Mode");
            if (!string.IsNullOrWhiteSpace(rawMode) && !TryParseMode(rawMode, out mode))
            {
                report.Errors.Add($"[{src}] <Contract Id='{id}'> skipped: unknown Mode '{rawMode}'.");
                return;
            }

            string[] coreRoles = ParseRoleList(Attr(el, "CoreRoles")) ?? baseBp?.CoreRoles ?? new[] { "ctrl", "wrk" };
            string[] scaleRoles = ParseRoleList(Attr(el, "ScaleRoles")) ?? baseBp?.ScaleRoles ?? new[] { "wrk" };
            string brief = ChildText(el, "Brief") ?? Attr(el, "Brief") ?? baseBp?.StoryBrief ?? string.Empty;

            XElement shape = el.Element("Shape");
            XElement sec = el.Element("Security");

            float vmCountMul      = ParseFloatAttr(shape, "VmCountMul",       ParseFloatAttr(el, "VmCountMul",       baseBp != null ? baseBp.VmCountMul : 1f));
            float maxScaleMul     = ParseFloatAttr(shape, "MaxScaleMul",      ParseFloatAttr(el, "MaxScaleMul",      baseBp != null ? baseBp.MaxScaleMul : 1f));
            float cpuMul          = ParseFloatAttr(shape, "CpuMul",           ParseFloatAttr(el, "CpuMul",           baseBp != null ? baseBp.CpuMul : 1f));
            float ramMul          = ParseFloatAttr(shape, "RamMul",           ParseFloatAttr(el, "RamMul",           baseBp != null ? baseBp.RamMul : 1f));
            float gpuMul          = ParseFloatAttr(shape, "GpuMul",           ParseFloatAttr(el, "GpuMul",           baseBp != null ? baseBp.GpuMul : 1f));
            int   addGpuBaseCores = ParseIntAttr(shape,   "AddGpuBaseCores",  ParseIntAttr(el,   "AddGpuBaseCores",  baseBp != null ? baseBp.AddGpuBaseCores : 0));
            float storageMul      = ParseFloatAttr(shape, "StorageMul",       ParseFloatAttr(el, "StorageMul",       baseBp != null ? baseBp.StorageMul : 1f));
            float ioMul           = ParseFloatAttr(shape, "IoMul",            ParseFloatAttr(el, "IoMul",            baseBp != null ? baseBp.IoMul : 1f));
            float wanMul          = ParseFloatAttr(shape, "WanMul",           ParseFloatAttr(el, "WanMul",           baseBp != null ? baseBp.WanMul : 1f));
            float batchDurMul     = ParseFloatAttr(shape, "BatchDurationMul", ParseFloatAttr(el, "BatchDurationMul", baseBp != null ? baseBp.BatchDurationMul : 1f));
            float payoutMul       = ParseFloatAttr(shape, "PayoutMul",        ParseFloatAttr(el, "PayoutMul",        baseBp != null ? baseBp.PayoutMul : 1f));

            int  extraWanTier   = ParseIntAttr(sec,  "ExtraMinWanTier",    ParseIntAttr(el,  "ExtraMinWanTier",    baseBp != null ? baseBp.ExtraMinWanTier : 0));
            bool reqPin         = ParseBoolAttr(sec, "RequirePin",         ParseBoolAttr(el, "RequirePin",         baseBp != null && baseBp.RequirePin));
            bool reqBlackBox    = ParseBoolAttr(sec, "RequireBlackBox",    ParseBoolAttr(el, "RequireBlackBox",    baseBp != null && baseBp.RequireBlackBox));
            bool reqZeroThrot   = ParseBoolAttr(sec, "RequireZeroThrottle",ParseBoolAttr(el, "RequireZeroThrottle",baseBp != null && baseBp.RequireZeroThrottle));

            // Clamp multipliers into sane bounds so accidental typos can't generate NaN / 0-core VMs
            vmCountMul  = Mathf.Clamp(vmCountMul, 0.4f, 3.0f);
            maxScaleMul = Mathf.Clamp(maxScaleMul, 0.5f, 3.0f);
            cpuMul      = Mathf.Clamp(cpuMul, 0.4f, 4.0f);
            ramMul      = Mathf.Clamp(ramMul, 0.4f, 4.0f);
            gpuMul      = Mathf.Clamp(gpuMul, 0.25f, 4.0f);
            storageMul  = Mathf.Clamp(storageMul, 0.4f, 5.0f);
            ioMul       = Mathf.Clamp(ioMul, 0.4f, 4.0f);
            wanMul      = Mathf.Clamp(wanMul, 0.4f, 4.0f);
            batchDurMul = Mathf.Clamp(batchDurMul, 0.35f, 4.0f);
            payoutMul   = Mathf.Clamp(payoutMul, 0.25f, 4.0f);

            bool markCustom = isCustomPack && baseBp == null;
            var bp = new MsrContractBlueprint(
                resolvedTitle, path, tier, mode, coreRoles, scaleRoles,
                vmCountMul: vmCountMul, maxScaleMul: maxScaleMul,
                cpuMul: cpuMul, ramMul: ramMul, gpuMul: gpuMul,
                addGpuBaseCores: Math.Max(0, addGpuBaseCores),
                storageMul: storageMul, ioMul: ioMul, wanMul: wanMul,
                batchDurationMul: batchDurMul, payoutMul: payoutMul,
                extraMinWanTier: Mathf.Clamp(extraWanTier, 0, 4),
                requirePin: reqPin, requireBlackBox: reqBlackBox, requireZeroThrottle: reqZeroThrot,
                id: id, faction: faction, storyBrief: brief,
                isCustom: markCustom, sourcePack: isCustomPack ? packName : "Built-In");

            if (!byId.ContainsKey(id))
                orderedIds.Add(id);
            byId[id] = bp;
        }

        private static void TryParseStoryElement(
            XElement el,
            string src,
            string packName,
            bool isCustomPack,
            MsrContractLoadReport report)
        {
            string id = Attr(el, "Id");
            string title = Attr(el, "Title") ?? ChildText(el, "Title");
            if (string.IsNullOrWhiteSpace(id))
            {
                if (!string.IsNullOrWhiteSpace(title))
                    id = "story_" + MakeSlugId(title);
                else
                {
                    report.Errors.Add($"[{src}] <StoryContract> skipped: missing Id and Title.");
                    return;
                }
            }

            MsrStoryArcChapterDef baseCh = MsrStoryArcService.FindChapter(id);

            MsrFactionId faction = baseCh != null ? baseCh.Faction : MsrFactionId.None;
            string rawFaction = Attr(el, "Faction");
            if (!string.IsNullOrWhiteSpace(rawFaction))
            {
                if (!MsrFactionCatalog.TryParse(rawFaction, out faction))
                {
                    report.Errors.Add($"[{src}] <StoryContract Id='{id}'> skipped: unknown Faction '{rawFaction}'.");
                    return;
                }
            }
            if (faction == MsrFactionId.None)
            {
                report.Errors.Add($"[{src}] <StoryContract Id='{id}'> skipped: missing Faction.");
                return;
            }

            string resolvedTitle = !string.IsNullOrWhiteSpace(title) ? title.Trim() : baseCh?.Title;
            if (string.IsNullOrWhiteSpace(resolvedTitle))
            {
                report.Errors.Add($"[{src}] <StoryContract Id='{id}'> skipped: missing Title.");
                return;
            }

            MsrHostingPathKind path = baseCh != null ? baseCh.Path : MsrFactionCatalog.Get(faction).PrimaryPath;
            string rawPath = Attr(el, "Path");
            if (!string.IsNullOrWhiteSpace(rawPath) && !TryParsePath(rawPath, out path))
            {
                report.Errors.Add($"[{src}] <StoryContract Id='{id}'> skipped: unknown Path '{rawPath}'.");
                return;
            }

            MsrWorkloadMode mode = baseCh != null ? baseCh.Mode : MsrWorkloadMode.SlaContinuous;
            string rawMode = Attr(el, "Mode");
            if (!string.IsNullOrWhiteSpace(rawMode) && !TryParseMode(rawMode, out mode))
            {
                report.Errors.Add($"[{src}] <StoryContract Id='{id}'> skipped: unknown Mode '{rawMode}'.");
                return;
            }

            MsrContractSize size = baseCh != null ? baseCh.Size : MsrContractSize.Low;
            string rawSize = Attr(el, "Size");
            if (!string.IsNullOrWhiteSpace(rawSize) && !TryParseSize(rawSize, out size))
            {
                report.Warnings.Add($"[{src}] <StoryContract Id='{id}'> unknown Size '{rawSize}', defaulting to {size}.");
            }

            int stage = ParseIntAttr(el, "Stage", baseCh != null ? baseCh.Stage : 1);
            int tier = Mathf.Clamp(ParseIntAttr(el, "Tier", baseCh != null ? baseCh.Tier : Math.Min(4, stage)), 1, 4);
            string prereqId = Attr(el, "PrereqId") ?? Attr(el, "PrereqChapterId") ?? baseCh?.PrereqChapterId ?? string.Empty;
            string vmPrefix = Attr(el, "VmPrefix") ?? baseCh?.VmPrefix ?? string.Empty;
            string[] coreRoles = ParseRoleList(Attr(el, "CoreRoles")) ?? baseCh?.CoreRoles ?? new[] { "ctrl", "wrk" };
            string[] scaleRoles = ParseRoleList(Attr(el, "ScaleRoles")) ?? baseCh?.ScaleRoles ?? new[] { "wrk" };
            string brief = ChildText(el, "Brief") ?? Attr(el, "Brief") ?? baseCh?.StoryBrief ?? string.Empty;
            string compNote = ChildText(el, "CompletionNote") ?? Attr(el, "CompletionNote") ?? baseCh?.CompletionNote ?? string.Empty;

            XElement shape = el.Element("Shape");
            XElement sec = el.Element("Security");

            float vmCountMul      = Mathf.Clamp(ParseFloatAttr(shape, "VmCountMul",       ParseFloatAttr(el, "VmCountMul",       baseCh != null ? baseCh.VmCountMul : 1f)), 0.4f, 3.0f);
            float maxScaleMul     = Mathf.Clamp(ParseFloatAttr(shape, "MaxScaleMul",      ParseFloatAttr(el, "MaxScaleMul",      baseCh != null ? baseCh.MaxScaleMul : 1f)), 0.5f, 3.0f);
            float cpuMul          = Mathf.Clamp(ParseFloatAttr(shape, "CpuMul",           ParseFloatAttr(el, "CpuMul",           baseCh != null ? baseCh.CpuMul : 1f)), 0.4f, 4.0f);
            float ramMul          = Mathf.Clamp(ParseFloatAttr(shape, "RamMul",           ParseFloatAttr(el, "RamMul",           baseCh != null ? baseCh.RamMul : 1f)), 0.4f, 4.0f);
            float gpuMul          = Mathf.Clamp(ParseFloatAttr(shape, "GpuMul",           ParseFloatAttr(el, "GpuMul",           baseCh != null ? baseCh.GpuMul : 1f)), 0.25f, 4.0f);
            int   addGpuBaseCores = Math.Max(0, ParseIntAttr(shape,   "AddGpuBaseCores",  ParseIntAttr(el,   "AddGpuBaseCores",  baseCh != null ? baseCh.AddGpuBaseCores : 0)));
            float storageMul      = Mathf.Clamp(ParseFloatAttr(shape, "StorageMul",       ParseFloatAttr(el, "StorageMul",       baseCh != null ? baseCh.StorageMul : 1f)), 0.4f, 5.0f);
            float ioMul           = Mathf.Clamp(ParseFloatAttr(shape, "IoMul",            ParseFloatAttr(el, "IoMul",            baseCh != null ? baseCh.IoMul : 1f)), 0.4f, 4.0f);
            float wanMul          = Mathf.Clamp(ParseFloatAttr(shape, "WanMul",           ParseFloatAttr(el, "WanMul",           baseCh != null ? baseCh.WanMul : 1f)), 0.4f, 4.0f);
            float batchDurMul     = Mathf.Clamp(ParseFloatAttr(shape, "BatchDurationMul", ParseFloatAttr(el, "BatchDurationMul", baseCh != null ? baseCh.BatchDurationMul : 1f)), 0.35f, 4.0f);
            float payoutMul       = Mathf.Clamp(ParseFloatAttr(shape, "PayoutMul",        ParseFloatAttr(el, "PayoutMul",        baseCh != null ? baseCh.PayoutMul : 1.25f)), 0.25f, 4.0f);
            int   termDays        = ParseIntAttr(el, "TermDays", ParseIntAttr(shape, "TermDays", baseCh != null ? baseCh.TermDaysOverride : 0));
            int   bonusRep        = ParseIntAttr(el, "BonusRepXp", ParseIntAttr(shape, "BonusRepXp", baseCh != null ? baseCh.BonusRepXp : (50 * tier)));

            int  extraWanTier = Mathf.Clamp(ParseIntAttr(sec,  "ExtraMinWanTier",    ParseIntAttr(el,  "ExtraMinWanTier",    baseCh != null ? baseCh.ExtraMinWanTier : 0)), 0, 4);
            bool reqPin       = ParseBoolAttr(sec, "RequirePin",         ParseBoolAttr(el, "RequirePin",         baseCh != null && baseCh.RequirePin));
            bool reqBlackBox  = ParseBoolAttr(sec, "RequireBlackBox",    ParseBoolAttr(el, "RequireBlackBox",    baseCh != null && baseCh.RequireBlackBox));
            bool reqZeroThrot = ParseBoolAttr(sec, "RequireZeroThrottle",ParseBoolAttr(el, "RequireZeroThrottle",baseCh != null && baseCh.RequireZeroThrottle));

            MsrStoryArcService.RegisterChapter(new MsrStoryArcChapterDef(
                id: id, faction: faction, stage: stage, prereqChapterId: prereqId,
                path: path, tier: tier, mode: mode, size: size,
                title: resolvedTitle, vmPrefix: vmPrefix, coreRoles: coreRoles, scaleRoles: scaleRoles,
                storyBrief: brief, completionNote: compNote,
                vmCountMul: vmCountMul, maxScaleMul: maxScaleMul,
                cpuMul: cpuMul, ramMul: ramMul, gpuMul: gpuMul, addGpuBaseCores: addGpuBaseCores,
                storageMul: storageMul, ioMul: ioMul, wanMul: wanMul,
                batchDurationMul: batchDurMul, payoutMul: payoutMul,
                termDaysOverride: termDays, bonusRepXp: bonusRep,
                extraMinWanTier: extraWanTier, requirePin: reqPin,
                requireBlackBox: reqBlackBox, requireZeroThrottle: reqZeroThrot,
                isCustom: isCustomPack && baseCh == null,
                sourcePack: isCustomPack ? packName : "Built-In"));
        }

        private static string ResolveModContractsDir()
        {
            try
            {
                string asmLoc = typeof(MsrContractXmlLoader).Assembly.Location;
                if (!string.IsNullOrEmpty(asmLoc))
                {
                    string dir = Path.GetDirectoryName(asmLoc);
                    if (!string.IsNullOrEmpty(dir))
                    {
                        string candidate = Path.Combine(dir, "Contracts");
                        if (Directory.Exists(candidate)) return candidate;
                    }
                }
            }
            catch { }
            return null;
        }

        public static string ResolveUserCustomContractsDir()
        {
            try
            {
                if (!string.IsNullOrEmpty(Paths.ConfigPath))
                    return Path.Combine(Paths.ConfigPath, "ModularServerRack", "Contracts");
            }
            catch { }
            return null;
        }

        private static IEnumerable<string> DiscoverSiblingModPackDirs()
        {
            var found = new List<string>();
            var roots = new List<string>();
            try
            {
                string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                if (!string.IsNullOrEmpty(docs))
                    roots.Add(Path.Combine(docs, "My Games", "Stationeers", "mods"));

                string asmLoc = typeof(MsrContractXmlLoader).Assembly.Location;
                if (!string.IsNullOrEmpty(asmLoc))
                {
                    string modDir = Path.GetDirectoryName(asmLoc);
                    string parent = modDir != null ? Path.GetDirectoryName(modDir) : null;
                    if (!string.IsNullOrEmpty(parent) && !roots.Contains(parent))
                        roots.Add(parent);
                }
            }
            catch { }

            for (int r = 0; r < roots.Count; r++)
            {
                string root = roots[r];
                if (!Directory.Exists(root)) continue;
                try
                {
                    foreach (string sub in Directory.GetDirectories(root))
                    {
                        string packDir = Path.Combine(sub, "ModularServerRackContracts");
                        if (Directory.Exists(packDir))
                            found.Add(packDir);
                    }
                }
                catch { }
            }
            return found;
        }

        private static void EnsureUserScaffold(string dir)
        {
            try
            {
                if (!Directory.Exists(dir))
                    Directory.CreateDirectory(dir);

                string examplePath = Path.Combine(dir, "EXAMPLE_custom_contracts.xml.disabled");
                if (!File.Exists(examplePath))
                {
                    File.WriteAllText(examplePath,
@"<?xml version=""1.0"" encoding=""utf-8""?>
<!--
  Modular Server Rack — Custom Contract Pack Template (SchemaVersion 1)
  Rename this file to end with .xml (e.g. my_contracts.xml) to activate it!
  Files in BepInEx/config/ModularServerRack/Contracts/*.xml survive Steam Workshop updates.

  Valid Factions: ODA, Xigo, Hiiragi, Sinotai, ExMin, RecursoEspaciais, Agrizero,
                  AsuraBiomedia, TKSystems, CHAC, GeFabrik, Norsec
  Valid Paths:    CloudVms, ScientificSims, ColdStorage, AiTrainingHosting,
                  FinancialTrading, MediaEntertainment, CadRendering, BlackBoxDefense
  Valid Modes:    SlaContinuous, BatchJob
  Valid Sizes:    Low, Medium, High, DedicatedGroup (for StoryContract)
-->
<MsrContractPack SchemaVersion=""1"" Author=""YourName"" PackId=""my_custom_pack"">
  <!-- Example 1: Add a brand-new commercial contract -->
  <Contract Id=""custom_exmin_belt_assay""
            Faction=""ExMin""
            Path=""ScientificSims""
            Tier=""2""
            Mode=""BatchJob""
            Title=""Ceres Deep-Core Isotope Assay""
            CoreRoles=""ctrl,assay,spec""
            ScaleRoles=""assay"">
    <Brief>ExMin's survey barge returned uncalibrated Lorenz spectrometer sweeps from the outer Belt. Process the core-density batch before the Manaus freight window closes.</Brief>
    <Shape CpuMul=""1.15"" RamMul=""1.10"" StorageMul=""1.20"" BatchDurationMul=""1.10"" PayoutMul=""1.15"" />
    <Security ExtraMinWanTier=""0"" RequirePin=""false"" RequireBlackBox=""false"" RequireZeroThrottle=""false"" />
  </Contract>

  <!-- Example 2: Add a custom Story Arc chapter (Stage 1 -> 2 -> 3) -->
  <StoryContract Id=""custom_oda_relay_01""
                 Faction=""ODA""
                 Stage=""1""
                 Path=""CloudVms""
                 Tier=""1""
                 Mode=""SlaContinuous""
                 Size=""Low""
                 TermDays=""4""
                 BonusRepXp=""75""
                 Title=""Frontier Relay Telemetry Pilot""
                 CoreRoles=""gw,ing,tsdb,api""
                 ScaleRoles=""ing"">
    <Brief>The Offworld Development Agency needs an independent relay node to keep outer-rim Stationeer beacons synchronized during solar conjunction.</Brief>
    <CompletionNote>ODA certified your outpost relay and cleared Stage 2 logistics routing.</CompletionNote>
    <Shape PayoutMul=""1.20"" />
  </StoryContract>
</MsrContractPack>
");
                }
            }
            catch { }
        }

        private static void LogSummary(MsrContractLoadReport r)
        {
            if (UI.MsrUiRuntime.IsPreviewMode) return;
            string summary =
                $"[ModularServerRack] Contract XML Catalog loaded: {r.BuiltInContracts} commercial + {r.StoryChapters} story chapters" +
                (r.CustomContracts > 0 || r.CustomStoryChapters > 0
                    ? $" (+{r.CustomContracts} custom commercial, +{r.CustomStoryChapters} custom story)"
                    : string.Empty) +
                $" across {r.PackFilesLoaded} disk XML file(s) ({r.Warnings.Count} warn, {r.Errors.Count} err).";
            if (ModularServerRackPlugin.Log != null)
            {
                ModularServerRackPlugin.Log.LogInfo(summary);
                for (int i = 0; i < r.Warnings.Count; i++)
                    ModularServerRackPlugin.Log.LogWarning($"[ContractXML] {r.Warnings[i]}");
                for (int i = 0; i < r.Errors.Count; i++)
                    ModularServerRackPlugin.Log.LogError($"[ContractXML] {r.Errors[i]}");
            }
        }

        private static bool TryParsePath(string raw, out MsrHostingPathKind path)
        {
            path = MsrHostingPathKind.CloudVms;
            if (string.IsNullOrWhiteSpace(raw)) return false;
            return PathAliases.TryGetValue(raw.Trim(), out path) || Enum.TryParse(raw.Trim(), true, out path);
        }

        private static bool TryParseMode(string raw, out MsrWorkloadMode mode)
        {
            mode = MsrWorkloadMode.SlaContinuous;
            if (string.IsNullOrWhiteSpace(raw)) return false;
            return ModeAliases.TryGetValue(raw.Trim(), out mode) || Enum.TryParse(raw.Trim(), true, out mode);
        }

        private static bool TryParseSize(string raw, out MsrContractSize size)
        {
            size = MsrContractSize.Low;
            if (string.IsNullOrWhiteSpace(raw)) return false;
            return SizeAliases.TryGetValue(raw.Trim(), out size) || Enum.TryParse(raw.Trim(), true, out size);
        }

        private static string Attr(XElement el, string name)
        {
            if (el == null) return null;
            XAttribute a = el.Attribute(name);
            return a != null ? a.Value : null;
        }

        private static string ChildText(XElement el, string name)
        {
            if (el == null) return null;
            XElement c = el.Element(name);
            if (c == null) return null;
            string v = c.Value;
            return string.IsNullOrWhiteSpace(v) ? null : v.Trim();
        }

        private static int ParseIntAttr(XElement el, string name, int fallback)
        {
            string v = Attr(el, name);
            return !string.IsNullOrWhiteSpace(v) && int.TryParse(v.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int r)
                ? r : fallback;
        }

        private static float ParseFloatAttr(XElement el, string name, float fallback)
        {
            string v = Attr(el, name);
            return !string.IsNullOrWhiteSpace(v) && float.TryParse(v.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float r) && !float.IsNaN(r) && !float.IsInfinity(r)
                ? r : fallback;
        }

        private static bool ParseBoolAttr(XElement el, string name, bool fallback)
        {
            string v = Attr(el, name);
            if (string.IsNullOrWhiteSpace(v)) return fallback;
            string s = v.Trim();
            if (string.Equals(s, "true", StringComparison.OrdinalIgnoreCase) || s == "1") return true;
            if (string.Equals(s, "false", StringComparison.OrdinalIgnoreCase) || s == "0") return false;
            return fallback;
        }

        private static string[] ParseRoleList(string csv)
        {
            if (string.IsNullOrWhiteSpace(csv)) return null;
            string[] parts = csv.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) return null;
            for (int i = 0; i < parts.Length; i++)
                parts[i] = parts[i].Trim().ToLowerInvariant();
            return parts;
        }

        private static string MakeSlugId(string title)
        {
            var chars = new List<char>(title.Length);
            bool prevUnderscore = false;
            for (int i = 0; i < title.Length; i++)
            {
                char c = char.ToLowerInvariant(title[i]);
                if ((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9'))
                {
                    chars.Add(c);
                    prevUnderscore = false;
                }
                else if (!prevUnderscore && chars.Count > 0)
                {
                    chars.Add('_');
                    prevUnderscore = true;
                }
            }
            while (chars.Count > 0 && chars[chars.Count - 1] == '_')
                chars.RemoveAt(chars.Count - 1);
            return chars.Count > 0 ? new string(chars.ToArray()) : "custom_contract";
        }
    }
}
