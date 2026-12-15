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
