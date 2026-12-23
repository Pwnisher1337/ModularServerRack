using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Xml.Linq;

namespace UnityEngine
{
    /// <summary>
    /// Minimal Mathf shim so tools/SimBench compiles exact production simulation files offline without UnityEngine.dll.
    /// </summary>
    internal static class Mathf
    {
        public static float Clamp(float v, float min, float max) => v < min ? min : (v > max ? max : v);
        public static int Clamp(int v, int min, int max) => v < min ? min : (v > max ? max : v);
        public static float Clamp01(float v) => v < 0f ? 0f : (v > 1f ? 1f : v);
        public static float Min(float a, float b) => a < b ? a : b;
        public static int Min(int a, int b) => a < b ? a : b;
        public static float Max(float a, float b) => a > b ? a : b;
        public static int Max(int a, int b) => a > b ? a : b;
        public static float Abs(float v) => MathF.Abs(v);
        public static float Sin(float v) => MathF.Sin(v);
        public static float Cos(float v) => MathF.Cos(v);
        public static float Pow(float a, float b) => MathF.Pow(a, b);
        public static float Round(float v) => MathF.Round(v);
        public static int RoundToInt(float v) => (int)MathF.Round(v);
        public static int FloorToInt(float v) => (int)MathF.Floor(v);
        public static int CeilToInt(float v) => (int)MathF.Ceiling(v);
        public static float Lerp(float a, float b, float t) => a + (b - a) * Clamp01(t);
    }
}

namespace ModularServerRack.Simulation
{
    public enum MsrFactionId
    {
        None             = 0,
        ODA              = 1,
        Xigo             = 2,
        Hiiragi          = 3,
        Sinotai          = 4,
        ExMin            = 5,
        RecursoEspaciais = 6,
        Agrizero         = 7,
        AsuraBiomedia    = 8,
        TKSystems        = 9,
        CHAC             = 10,
        GeFabrik         = 11,
        Norsec           = 12
    }

    public sealed class MsrFactionDef
    {
        public readonly MsrFactionId Id;
        public readonly string DisplayName;
        public readonly string Slug;
        public MsrFactionDef(MsrFactionId id, string displayName, string slug)
        {
            Id = id;
            DisplayName = displayName;
            Slug = slug;
        }
    }

    public static class MsrFactionCatalog
    {
        public const int FactionCount = 12;

        private static readonly MsrFactionDef DefaultDef = new MsrFactionDef(MsrFactionId.ODA, "ODA", "oda");
        private static readonly Dictionary<MsrFactionId, MsrFactionDef> ById = new Dictionary<MsrFactionId, MsrFactionDef>();
        private static readonly Dictionary<string, MsrFactionId> NameToId = new Dictionary<string, MsrFactionId>(StringComparer.OrdinalIgnoreCase);

        internal static void Register(MsrFactionDef def)
        {
            if (def == null || def.Id == MsrFactionId.None) return;
            ById[def.Id] = def;
            if (!string.IsNullOrWhiteSpace(def.DisplayName)) NameToId[def.DisplayName.Trim()] = def.Id;
            if (!string.IsNullOrWhiteSpace(def.Slug)) NameToId[def.Slug.Trim()] = def.Id;
        }

        public static MsrFactionId ResolveFaction(MsrFactionId explicitId, string key, MsrHostingPathKind path)
        {
            if (explicitId != MsrFactionId.None) return explicitId;
            if (!string.IsNullOrWhiteSpace(key) && TryParse(key, out MsrFactionId parsed)) return parsed;
            return (MsrFactionId)(1 + ((int)path % FactionCount));
        }

        public static bool TryParse(string raw, out MsrFactionId id)
        {
            id = MsrFactionId.None;
            if (string.IsNullOrWhiteSpace(raw)) return false;
            string clean = raw.Trim();
            if (Enum.TryParse(clean, true, out id) && id != MsrFactionId.None)
                return true;
            return NameToId.TryGetValue(clean, out id);
        }

        public static MsrFactionDef Get(MsrFactionId id)
        {
            MsrContractXmlLoader.EnsureLoaded();
            return ById.TryGetValue(id, out MsrFactionDef def) ? def : DefaultDef;
        }
    }

    public static class MsrContractTierGate
    {
        public static int GetMaxUnlockedTierForPath(MsrHostingPathKind path) => 4;
    }

    public static class MsrDifficultyProfile
    {
        public static float BatchDurationMult => 1.0f;
    }

    /// <summary>
    /// Loads the REAL production XML catalogs (mod/Contracts/factions.xml &amp; mod/Contracts/contracts.xml)
    /// embedded into SimBench so all offline benchmarks and verification suites exercise every real
    /// commercial blueprint, microservice role topology, Shape multiplier, and Security flag.
    /// </summary>
    internal static class MsrContractXmlLoader
    {
        private static bool _loaded;
        public static int LoadedBlueprintCount { get; private set; }
        public static int LoadedFactionCount { get; private set; }

        public static void EnsureLoaded()
        {
            if (_loaded) return;
            _loaded = true;

            Assembly asm = typeof(MsrContractXmlLoader).Assembly;
            LoadFactionsXml(asm);
            LoadContractsXml(asm);
        }

        private static void LoadFactionsXml(Assembly asm)
        {
            using (Stream s = asm.GetManifestResourceStream("factions.xml"))
            {
                if (s == null) return;
                XDocument doc = XDocument.Load(s);
                if (doc.Root == null) return;
                int count = 0;
                foreach (XElement el in doc.Root.Elements("Faction"))
                {
                    string idRaw = (string)el.Attribute("Id");
                    if (!Enum.TryParse(idRaw ?? string.Empty, true, out MsrFactionId fid) || fid == MsrFactionId.None)
                        continue;
                    string name = (string)el.Attribute("Name") ?? idRaw;
                    string slug = (string)el.Attribute("Slug") ?? idRaw.ToLowerInvariant();
                    MsrFactionCatalog.Register(new MsrFactionDef(fid, name, slug));
                    count++;
                }
                LoadedFactionCount = count;
            }
        }

        private static void LoadContractsXml(Assembly asm)
        {
            var list = new List<MsrContractBlueprint>(160);
            using (Stream s = asm.GetManifestResourceStream("contracts.xml"))
            {
                if (s == null)
                    throw new InvalidOperationException("Embedded production contracts.xml resource missing from SimBench.");

                XDocument doc = XDocument.Load(s);
                if (doc.Root == null) return;
                foreach (XElement el in doc.Root.Elements("Contract"))
                {
                    string id = (string)el.Attribute("Id") ?? string.Empty;
                    string title = ((string)el.Attribute("Title") ?? (string)el.Element("Title") ?? string.Empty).Trim();
                    string rawPath = (string)el.Attribute("Path") ?? string.Empty;
                    if (string.IsNullOrEmpty(title) || !Enum.TryParse(rawPath, true, out MsrHostingPathKind path))
                        continue;

                    MsrFactionId faction = MsrFactionId.None;
                    string rawFac = (string)el.Attribute("Faction");
                    if (!string.IsNullOrWhiteSpace(rawFac))
                        MsrFactionCatalog.TryParse(rawFac, out faction);
                    if (faction == MsrFactionId.None)
                        faction = MsrFactionCatalog.ResolveFaction(MsrFactionId.None, null, path);

                    int tier = UnityEngine.Mathf.Clamp(ParseInt((string)el.Attribute("Tier"), 1), 1, 4);
                    MsrWorkloadMode mode = MsrWorkloadMode.SlaContinuous;
                    string rawMode = (string)el.Attribute("Mode");
                    if (!string.IsNullOrWhiteSpace(rawMode) && Enum.TryParse(rawMode, true, out MsrWorkloadMode parsedMode))
                        mode = parsedMode;

                    string[] coreRoles = ParseRoles((string)el.Attribute("CoreRoles")) ?? new[] { "ctrl", "wrk" };
                    string[] scaleRoles = ParseRoles((string)el.Attribute("ScaleRoles")) ?? new[] { "wrk" };
                    string brief = ((string)el.Element("Brief") ?? (string)el.Attribute("Brief") ?? string.Empty).Trim();

                    XElement shape = el.Element("Shape");
                    XElement sec = el.Element("Security");

                    float vmCountMul  = UnityEngine.Mathf.Clamp(ParseFloat(shape, el, "VmCountMul", 1f), 0.4f, 3.0f);
                    float maxScaleMul = UnityEngine.Mathf.Clamp(ParseFloat(shape, el, "MaxScaleMul", 1f), 0.5f, 3.0f);
                    float cpuMul      = UnityEngine.Mathf.Clamp(ParseFloat(shape, el, "CpuMul", 1f), 0.4f, 4.0f);
                    float ramMul      = UnityEngine.Mathf.Clamp(ParseFloat(shape, el, "RamMul", 1f), 0.4f, 4.0f);
                    float gpuMul      = UnityEngine.Mathf.Clamp(ParseFloat(shape, el, "GpuMul", 1f), 0.25f, 4.0f);
                    int addGpuBase    = Math.Max(0, ParseInt(shape, el, "AddGpuBaseCores", 0));
                    float storageMul  = UnityEngine.Mathf.Clamp(ParseFloat(shape, el, "StorageMul", 1f), 0.4f, 5.0f);
                    float ioMul       = UnityEngine.Mathf.Clamp(ParseFloat(shape, el, "IoMul", 1f), 0.4f, 4.0f);
                    float wanMul      = UnityEngine.Mathf.Clamp(ParseFloat(shape, el, "WanMul", 1f), 0.4f, 4.0f);
                    float batchDurMul = UnityEngine.Mathf.Clamp(ParseFloat(shape, el, "BatchDurationMul", 1f), 0.35f, 4.0f);
                    float payoutMul   = UnityEngine.Mathf.Clamp(ParseFloat(shape, el, "PayoutMul", 1f), 0.25f, 4.0f);

                    int extraWanTier = UnityEngine.Mathf.Clamp(ParseInt(sec, el, "ExtraMinWanTier", 0), 0, 4);
                    bool reqPin      = ParseBool(sec, el, "RequirePin", false);
                    bool reqBlackBox = ParseBool(sec, el, "RequireBlackBox", false);
                    bool reqZeroThrt = ParseBool(sec, el, "RequireZeroThrottle", false);

                    list.Add(new MsrContractBlueprint(
                        title, path, tier, mode, coreRoles, scaleRoles,
                        vmCountMul: vmCountMul, maxScaleMul: maxScaleMul,
                        cpuMul: cpuMul, ramMul: ramMul, gpuMul: gpuMul,
                        addGpuBaseCores: addGpuBase,
                        storageMul: storageMul, ioMul: ioMul, wanMul: wanMul,
                        batchDurationMul: batchDurMul, payoutMul: payoutMul,
                        extraMinWanTier: extraWanTier,
                        requirePin: reqPin, requireBlackBox: reqBlackBox, requireZeroThrottle: reqZeroThrt,
                        id: id, faction: faction, storyBrief: brief,
                        isCustom: false, sourcePack: "Built-In"));
                }
            }

            LoadedBlueprintCount = list.Count;
            MsrContractCatalog.ApplyLoadedBlueprints(list);
        }

        private static string[] ParseRoles(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            string[] parts = raw.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++) parts[i] = parts[i].Trim().ToLowerInvariant();
            return parts.Length > 0 ? parts : null;
        }

        private static int ParseInt(string raw, int fallback)
        {
            return int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : fallback;
        }

        private static int ParseInt(XElement primary, XElement fallbackEl, string attr, int defVal)
        {
            string s = (string)primary?.Attribute(attr) ?? (string)fallbackEl?.Attribute(attr);
            return ParseInt(s, defVal);
        }

        private static float ParseFloat(XElement primary, XElement fallbackEl, string attr, float defVal)
        {
            string s = (string)primary?.Attribute(attr) ?? (string)fallbackEl?.Attribute(attr);
            return float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float v) && !float.IsNaN(v) && !float.IsInfinity(v) ? v : defVal;
        }

        private static bool ParseBool(XElement primary, XElement fallbackEl, string attr, bool defVal)
        {
            string s = (string)primary?.Attribute(attr) ?? (string)fallbackEl?.Attribute(attr);
            if (string.IsNullOrWhiteSpace(s)) return defVal;
            if (bool.TryParse(s.Trim(), out bool b)) return b;
            return s.Trim() == "1";
        }
    }

    public enum MsrPlacementPolicy
    {
        Balanced     = 0,
        Consolidated = 1
    }

    public enum MsrHostingPathKind
    {
        CloudVms           = 0,
        ScientificSims     = 1,
        ColdStorage        = 2,
        AiTrainingHosting  = 3,
        FinancialTrading   = 4,
        MediaEntertainment = 5,
        CadRendering       = 6,
        BlackBoxDefense    = 7
    }

    public static class MsrHardwareSpecs
    {
        public const float ReferenceCoreClockMhz = 2400f;

        public static int MigrateLegacyTflopsToGpuCores(float legacyTflops, int tier)
        {
            if (legacyTflops <= 0.01f) return 0;
            float perCoreTflops = tier >= 4 ? 4.0f : tier == 3 ? 2.5f : tier == 2 ? 1.5f : 0.75f;
            return Math.Max(1, (int)Math.Round(legacyTflops / perCoreTflops));
        }

        public static string FormatCapacityGb(int gb)
        {
            return gb >= 1024 ? $"{gb / 1024f:F2} TB" : $"{gb} GB";
        }

        public static string FormatStorageTb(float tb)
        {
            return tb >= 1000f ? $"{tb / 1000f:F2} PB" : $"{tb:F1} TB";
        }
    }

    public static class MsrHypervisorEngine
    {
        public const float SlaPayoutMinHealth = 80f;
    }
}
