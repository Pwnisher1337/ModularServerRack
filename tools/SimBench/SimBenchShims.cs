using System;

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
        public readonly string DisplayName;
        public readonly string Slug;
        public MsrFactionDef(string displayName, string slug) { DisplayName = displayName; Slug = slug; }
    }

    public static class MsrFactionCatalog
    {
        private static readonly MsrFactionDef DefaultDef = new MsrFactionDef("ODA Orbital", "oda");
        public static MsrFactionId ResolveFaction(MsrFactionId explicitId, string key, MsrHostingPathKind path) =>
            explicitId != MsrFactionId.None ? explicitId : (MsrFactionId)(1 + ((int)path % 12));
        public static bool TryParse(string raw, out MsrFactionId id) => Enum.TryParse(raw, true, out id);
        public static MsrFactionDef Get(MsrFactionId id) => DefaultDef;
    }

    public static class MsrContractTierGate
    {
        public static int GetMaxUnlockedTierForPath(MsrHostingPathKind path) => 4;
    }

    public static class MsrDifficultyProfile
    {
        public static float BatchDurationMult => 1.0f;
    }

    internal static class MsrContractXmlLoader
    {
        private static bool _loaded;
        public static void EnsureLoaded()
        {
            if (_loaded) return;
            _loaded = true;
            var list = new System.Collections.Generic.List<MsrContractBlueprint>(32);
            string[] coreRoles = { "ctrl", "app" };
            string[] scaleRoles = { "wrk" };
            for (int p = 0; p < 8; p++)
            {
                var path = (MsrHostingPathKind)p;
                for (int t = 1; t <= 4; t++)
                {
                    var mode = (t & 1) == 1 ? MsrWorkloadMode.SlaContinuous : MsrWorkloadMode.BatchJob;
                    list.Add(new MsrContractBlueprint(
                        $"Bench {path} T{t}", path, t, mode, coreRoles, scaleRoles,
                        id: $"bench_{p}_{t}", faction: MsrFactionId.ODA, storyBrief: "Benchmark blueprint"));
                }
            }
            MsrContractCatalog.ApplyLoadedBlueprints(list);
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
