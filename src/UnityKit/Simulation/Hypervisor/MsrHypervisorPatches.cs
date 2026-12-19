using System;
using System.Reflection;
using Assets.Scripts;
using Assets.Scripts.Objects;
using Assets.Scripts.Serialization;
using HarmonyLib;
using UnityEngine;

namespace ModularServerRack.Simulation
{
    /// <summary>
    /// Drives MsrHypervisorEngine on Unity's main thread every frame via Stationeers' GameManager Update loop.
    /// Runs even when the Datacenter Console is closed so Contracts, VMs, Downloads, Migrations, and Heat run live 24/7.
    /// </summary>
    [HarmonyPatch(typeof(GameManager), "Update")]
    internal static class HypervisorGameUpdatePatch
    {
        [HarmonyPostfix]
        [HarmonyWrapSafe]
        private static void Postfix()
        {
            float dt = Time.deltaTime;
            MsrRack12U.TickAllRacksFrame(dt);
            MsrHypervisorEngine.UpdateFrame(dt);
            MsrRackAudioSystem.UpdateFrame(dt);
        }
    }

    [HarmonyPatch(typeof(XmlSaveLoad), nameof(XmlSaveLoad.LoadWorld))]
    internal static class WorldSimLoadWorldPatch
    {
        [HarmonyPrefix]
        private static void Prefix()
        {
            MsrHypervisorEngine.BeginWorldLoad();
        }
    }

    [HarmonyPatch(typeof(XmlSaveLoad), nameof(XmlSaveLoad.GetWorldData))]
    internal static class WorldSimGetWorldDataPatch
    {
        [HarmonyPostfix]
        private static void Postfix(XmlSaveLoad.WorldData __result)
        {
            if (__result?.OrderedThings == null) return;
            __result.OrderedThings.Insert(0, new MsrWorldSimSaveData
            {
                ReferenceId = 0L,
                PrefabName = MsrWorldSimSaveData.MarkerPrefabName,
                WorldPosition = Vector3.zero,
                WorldRotation = Quaternion.identity,
                SimulationStatePayload = MsrHypervisorEngine.ExportSerializedState()
            });
        }
    }

    [HarmonyPatch]
    internal static class WorldSimThingLoadPatch
    {
        /// <summary>
        /// Explicitly picks the non-generic <c>Thing XmlSaveLoad.Load(ThingSaveData, bool)</c> overload
        /// called by <c>XmlSaveLoad.LoadWorld</c> so Harmony does not throw AmbiguousMatchException against
        /// the generic <c>T XmlSaveLoad.Load&lt;T&gt;(ThingSaveData, bool)</c> overload.
        /// </summary>
        [HarmonyTargetMethod]
        private static MethodBase TargetMethod()
        {
            MethodInfo[] methods = typeof(XmlSaveLoad).GetMethods(
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            for (int i = 0; i < methods.Length; i++)
            {
                MethodInfo m = methods[i];
                if (m.Name != nameof(XmlSaveLoad.Load) || m.IsGenericMethod || m.IsGenericMethodDefinition)
                    continue;
                ParameterInfo[] ps = m.GetParameters();
                if (ps.Length == 2 &&
                    ps[0].ParameterType == typeof(ThingSaveData) &&
                    ps[1].ParameterType == typeof(bool) &&
                    m.ReturnType == typeof(Thing))
                {
                    return m;
                }
            }
            throw new MissingMethodException(typeof(XmlSaveLoad).FullName, "Thing Load(ThingSaveData, bool)");
        }

        [HarmonyPrefix]
        private static bool Prefix(ThingSaveData thingData, ref Thing __result)
        {
            if (thingData is MsrWorldSimSaveData ws)
            {
                if (!string.IsNullOrEmpty(ws.SimulationStatePayload))
                {
                    MsrHypervisorEngine.ImportSerializedState(ws.SimulationStatePayload);
                    MsrHypervisorEngine.MarkWorldSimImported();
                }
                __result = null;
                return false;
            }
            if (thingData != null && string.Equals(thingData.PrefabName, MsrWorldSimSaveData.MarkerPrefabName, StringComparison.Ordinal))
            {
                __result = null;
                return false;
            }
            return true;
        }
    }
}
