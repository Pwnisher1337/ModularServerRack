using System;
using System.Reflection;
using BepInEx;
using BepInEx.Logging;
using HarmonyLib;
using LaunchPadBooster;
using Util.Commands;

namespace ModularServerRack
{
    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    [BepInProcess("rocketstation.exe")]
    public sealed class ModularServerRackPlugin : BaseUnityPlugin
    {
        public const string PluginGuid = "com.modularserverrack";
        public const string PluginName = "Modular Server Rack";
        public const string PluginVersion = "0.11.0";

        public static Mod LaunchPadMod { get; private set; }
        internal static ManualLogSource Log { get; private set; }
        internal static Harmony HarmonyInstance { get; private set; }
        internal static int PatchClassesOk { get; private set; }
        internal static int PatchClassesFailed { get; private set; }
        private Harmony _harmony;

        private void Awake()
        {
            Log = Logger;
            Logger.LogInfo($"[{PluginName}] v{PluginVersion} initializing...");

            try
            {
                MsrConfig.Bind(Config);

                LaunchPadMod = new Mod("ModularServerRack", PluginVersion);
                LaunchPadMod.AddSaveDataType<MsrRackSaveData>();
                LaunchPadMod.AddSaveDataType<MsrWorkbenchSaveData>();
                LaunchPadMod.AddSaveDataType<MsrRackUnitSaveData>();
                LaunchPadMod.AddSaveDataType<MsrPortableServerSaveData>();
                LaunchPadMod.AddSaveDataType<MsrComponentSaveData>();
                LaunchPadMod.AddSaveDataType<MsrFirewallModuleSaveData>();
                LaunchPadMod.AddSaveDataType<MsrMotherboardSaveData>();
                LaunchPadMod.AddSaveDataType<MsrWorldSimSaveData>();

                CommandLine.AddCommand("msr_uninstall", new MsrUninstallCommand());

                _harmony = new Harmony(PluginGuid);
                HarmonyInstance = _harmony;
                int patchClassesOk = 0;
                int patchClassesFailed = 0;
                // Use HarmonyX's AccessTools.GetTypesFromAssembly so a ReflectionTypeLoadException on one
                // unrelated/optional type can never abort registration of all remaining Harmony patches.
                Type[] asmTypes = AccessTools.GetTypesFromAssembly(Assembly.GetExecutingAssembly());
                for (int i = 0; i < asmTypes.Length; i++)
                {
                    Type t = asmTypes[i];
                    if (t == null || !t.IsDefined(typeof(HarmonyPatch), inherit: true))
                        continue;

                    try
                    {
                        _harmony.CreateClassProcessor(t).Patch();
                        patchClassesOk++;
                    }
                    catch (Exception patchEx)
                    {
                        patchClassesFailed++;
                        Logger.LogError($"[{PluginName}] Harmony patch class '{t.FullName}' failed: {patchEx}");
                    }
                }

                PatchClassesOk = patchClassesOk;
                PatchClassesFailed = patchClassesFailed;

                if (patchClassesFailed > 0)
                    Logger.LogWarning($"[{PluginName}] Registered {patchClassesOk} Harmony patch class(es) with {patchClassesFailed} failure(s).");
                else
                    Logger.LogInfo($"[{PluginName}] Config (EnableDatacenterServers={MsrConfig.EnableDatacenterServers}), {patchClassesOk} Harmony patch class(es) & LaunchPadBooster SaveData types registered cleanly.");

                // Start pure-C# procedural rack audio DSP synthesis on a background thread now
                // so all 26 PCM clips are ready before the player loads into a world.
                MsrRackAudioSystem.PrewarmAudioAsync();
            }
            catch (Exception ex)
            {
                Logger.LogError($"[{PluginName}] Initialization failed: {ex}");
            }
        }

        private void OnDestroy()
        {
            _harmony?.UnpatchSelf();
            if (ReferenceEquals(HarmonyInstance, _harmony))
                HarmonyInstance = null;
        }
    }
}
