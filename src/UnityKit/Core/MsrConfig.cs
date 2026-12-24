using Assets.Scripts.Util;
using BepInEx.Configuration;
using HarmonyLib;
using ModularServerRack.Simulation;

namespace ModularServerRack
{
    /// <summary>
    /// Implemented by any custom Thing whose dynamic DisplayName formats a localized base string
    /// (e.g., Portable Compute Server appending installed CPU/RAM/GPU counts) without coupling Core to Servers.
    /// </summary>
    internal interface IMsrCustomDisplayNameThing
    {
        string FormatDisplayName(string localizedBaseName);
    }

    public enum MsrDiskWearMode
    {
        Off       = 0,
        Realistic = 1,
        Harsh     = 2
    }

    /// <summary>
    /// BepInEx / StationeersLaunchPad in-game Mod Menu toggles for ModularServerRack submodules.
    /// Disabling a module hides its Electronics Printer recipes and F1 Stationpedia entries while keeping
    /// prefabs registered in memory so existing saves never corrupt or throw missing-prefab errors.
    /// </summary>
    public static class MsrConfig
    {
        private static ConfigEntry<bool> _enableDatacenterServers;
        private static ConfigEntry<float> _researchSpeedMultiplier;
        private static ConfigEntry<float> _contractPayoutMultiplier;
        private static ConfigEntry<MsrDiskWearMode> _diskWearMode;
        private static ConfigEntry<bool> _allowDiskWearInCreative;
        private static ConfigEntry<MsrSatelliteDishMode> _satelliteDishMode;
        private static ConfigEntry<float> _rackAudioVolume;
        private static ConfigEntry<bool> _locateBeaconPing;
        private static ConfigEntry<bool> _enablePerfDiagnostics;
        private static ConfigEntry<float> _perfAutoLogSeconds;
        private static ConfigEntry<bool> _enableAudioDebugOverlay;

        internal static MsrDiskWearMode? DiskWearModeOverride;
        internal static bool? AllowDiskWearInCreativeOverride;
        internal static MsrSatelliteDishMode? SatelliteDishModeOverride;

        public static bool EnableDatacenterServers => _enableDatacenterServers == null || _enableDatacenterServers.Value;
        public static float ResearchSpeedMultiplier => _researchSpeedMultiplier == null
            ? 1.0f
            : UnityEngine.Mathf.Clamp(_researchSpeedMultiplier.Value, 0.1f, 100.0f);
        public static float ContractPayoutMultiplier => _contractPayoutMultiplier == null
            ? 1.0f
            : UnityEngine.Mathf.Clamp(_contractPayoutMultiplier.Value, 0.1f, 50.0f);
        public static MsrDiskWearMode DiskWearMode => DiskWearModeOverride.HasValue
            ? DiskWearModeOverride.Value
            : (_diskWearMode == null ? MsrDiskWearMode.Realistic : _diskWearMode.Value);
        public static bool AllowDiskWearInCreative => AllowDiskWearInCreativeOverride.HasValue
            ? AllowDiskWearInCreativeOverride.Value
            : (_allowDiskWearInCreative != null && _allowDiskWearInCreative.Value);
        public static MsrSatelliteDishMode SatelliteDishMode => SatelliteDishModeOverride.HasValue
            ? SatelliteDishModeOverride.Value
            : (_satelliteDishMode == null ? MsrSatelliteDishMode.Enforced : _satelliteDishMode.Value);
        public static float RackAudioVolume => _rackAudioVolume == null
            ? 0.75f
            : UnityEngine.Mathf.Clamp(_rackAudioVolume.Value, 0.0f, 2.0f);
        public static bool LocateBeaconPing => _locateBeaconPing == null || _locateBeaconPing.Value;
        public static bool EnablePerfDiagnostics => _enablePerfDiagnostics != null && _enablePerfDiagnostics.Value;
        public static float PerfAutoLogSeconds => _perfAutoLogSeconds == null
            ? 0f
            : UnityEngine.Mathf.Clamp(_perfAutoLogSeconds.Value, 0f, 300f);
        public static bool EnableAudioDebugOverlay => _enableAudioDebugOverlay != null && _enableAudioDebugOverlay.Value;

        internal static void Bind(ConfigFile config)
        {
            if (config == null) return;
            _enableDatacenterServers = config.Bind(
                "Modules",
                "EnableDatacenterServers",
                true,
                "Enable the Datacenter Servers module (Assembly Workbench, 2U Compute/Storage Servers, 1U Network Chassis, and T1-T4 hardware recipes). Restart required after changing. Existing saves stay safe if disabled.");

            _researchSpeedMultiplier = config.Bind(
                "Simulation",
                "ResearchSpeedMultiplier",
                1.0f,
                "Multiplier for Server R&D progress rate (1.0 = default late-game curve: ~5.5h for all T2 on 5 full T1 Compute Racks up to >1 in-game year for T4 on T1; higher = faster).");

            _contractPayoutMultiplier = config.Bind(
                "Simulation",
                "ContractPayoutMultiplier",
                1.0f,
                new ConfigDescription(
                    "Multiplier for Contract Credit payouts (1.0 = default Stationeers Trader economy pacing; raise up to 50.0 or lower to 0.1 live without restart).",
                    new AcceptableValueRange<float>(0.1f, 50.0f)));

            _diskWearMode = config.Bind(
                "Simulation",
                "DiskWearMode",
                MsrDiskWearMode.Realistic,
                "Enterprise SSD SMART write endurance wear mode (Off = no wear, Realistic = default hours-long TBW curve, Harsh = 2.5x faster wear). Creative worlds default to 0x unless AllowDiskWearInCreative is enabled. Live adjustable without restart.");

            _allowDiskWearInCreative = config.Bind(
                "Simulation",
                "AllowDiskWearInCreative",
                false,
                "Allow Enterprise SSD SMART write wear in Creative difficulty worlds using Normal (1.0x) base scaling (for playtesting and sandbox builds). Live adjustable without restart.");

            _satelliteDishMode = config.Bind(
                "Simulation",
                "SatelliteDishMode",
                MsrSatelliteDishMode.Enforced,
                "Vanilla Stationeers Satellite Dish WAN uplink mode (Off = ignore dishes, MonitorOnly = show RF signal & sky beacons without capping WAN, Enforced = dishes cap WAN Gbps/tier & storms attenuate signal; existing pre-dish saves preserve active contracts gracefully). Live adjustable without restart.");

            _rackAudioVolume = config.Bind(
                "Audio",
                "RackAudioVolume",
                0.75f,
                new ConfigDescription(
                    "Volume multiplier for procedural 12U Server Rack cooling fan acoustics and power-on swell (0.0 = mute, 0.75 = default warm aisle hum, up to 2.0). Live adjustable without restart.",
                    new AcceptableValueRange<float>(0.0f, 2.0f)));

            _locateBeaconPing = config.Bind(
                "Audio",
                "LocateBeaconPing",
                true,
                "Play a soft directional ping when the Enterprise UID Locate beacon is active on a Rack or Server.");

            _enablePerfDiagnostics = config.Bind(
                "Diagnostics",
                "EnablePerfDiagnostics",
                false,
                "Enable lightweight runtime performance profiling (sim tick ms, audio, atmo thermal, console UI, and GC allocations) and show the Perf button in the Datacenter Console. Live adjustable without restart.");

            _perfAutoLogSeconds = config.Bind(
                "Diagnostics",
                "PerfAutoLogSeconds",
                0f,
                new ConfigDescription(
                    "When EnablePerfDiagnostics is enabled, periodically write a 1-line performance summary to BepInEx/LogOutput.log every N seconds (0 = disabled; manual dump still available in the Perf popup).",
                    new AcceptableValueRange<float>(0f, 300f)));

            _enableAudioDebugOverlay = config.Bind(
                "Diagnostics",
                "AudioDebugOverlay",
                false,
                "Show a live walk-around 3D spatial audio overlay and top-down voice radar (cluster centroids, active/releasing/occluded/virtualized voices, and Room Bed anchor). Click-through; live toggleable without restart.");
        }

        public static bool IsPrefabModuleEnabled(string prefabName)
        {
            if (MsrPrefabNames.IsServerModulePrefab(prefabName))
                return EnableDatacenterServers;
            return true;
        }
    }

    /// <summary>
    /// Filters Electronics Printer recipes cleanly when an optional submodule is toggled off in the Mod Menu.
    /// </summary>
    [HarmonyPatch(typeof(DynamicThingRecipeComparable), nameof(DynamicThingRecipeComparable.AddRecipe))]
    internal static class ModuleRecipeTogglePatch
    {
        [HarmonyPrefix]
        private static bool Prefix(WorldManager.RecipeData recipe, ref bool __result)
        {
            if (recipe != null && !MsrConfig.IsPrefabModuleEnabled(recipe.PrefabName))
            {
                __result = false;
                return false;
            }
            return true;
        }
    }
}
