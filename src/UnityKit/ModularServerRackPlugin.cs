using System;
using System.Reflection;
using BepInEx;
using BepInEx.Logging;
using HarmonyLib;
using LaunchPadBooster;

namespace ModularServerRack
{
    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    [BepInProcess("rocketstation.exe")]
    public sealed class ModularServerRackPlugin : BaseUnityPlugin
    {
        public const string PluginGuid = "com.modularserverrack";
        public const string PluginName = "Modular Server Rack";
        public const string PluginVersion = "0.5.0";

        public static Mod LaunchPadMod { get; private set; }
        internal static ManualLogSource Log { get; private set; }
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
                LaunchPadMod.AddSaveDataType<MsrFirewallModuleSaveData>();
                LaunchPadMod.AddSaveDataType<MsrMotherboardSaveData>();
                LaunchPadMod.AddSaveDataType<MsrWorldSimSaveData>();

                _harmony = new Harmony(PluginGuid);
                int patchClassesOk = 0;
                int patchClassesFailed = 0;
                foreach (Type t in Assembly.GetExecutingAssembly().GetTypes())
                {
                    if (!t.IsDefined(typeof(HarmonyPatch), inherit: true))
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

                if (patchClassesFailed > 0)
                    Logger.LogWarning($"[{PluginName}] Registered {patchClassesOk} Harmony patch class(es) with {patchClassesFailed} failure(s).");
                else
                    Logger.LogInfo($"[{PluginName}] Config (EnableDatacenterServers={MsrConfig.EnableDatacenterServers}), {patchClassesOk} Harmony patch class(es) & LaunchPadBooster SaveData types registered cleanly.");
            }
            catch (Exception ex)
            {
                Logger.LogError($"[{PluginName}] Initialization failed: {ex}");
            }
        }

        private void OnDestroy()
        {
            _harmony?.UnpatchSelf();
        }
    }
}
