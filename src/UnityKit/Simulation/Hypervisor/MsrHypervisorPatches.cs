using System;
using System.Reflection;
using Assets.Scripts;
using Assets.Scripts.Networks;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Electrical;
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
            MsrSatelliteDishService.UpdateSkyBeaconsFrame();
            MsrRackAudioSystem.UpdateFrame(dt);
        }
    }

    /// <summary>
    /// Ensures claimed online Datacenter Satellite Dishes draw continuous real Stationeers watts
    /// proportional to their <c>Setting</c> transmit wattage knob instead of dropping to 50 W idle.
    /// Ignored vanilla trading dishes are left completely untouched.
    /// </summary>
    [HarmonyPatch(typeof(SatelliteDish), nameof(SatelliteDish.GetUsedPower))]
    internal static class SatelliteDishUsedPowerPatch
    {
        [HarmonyPostfix]
        [HarmonyWrapSafe]
        private static void Postfix(SatelliteDish __instance, CableNetwork cableNetwork, ref float __result)
        {
            if (__instance == null || __result < 0f || !__instance.OnOff)
                return;
            if (MsrSatelliteDishService.TryGetClaimedDishTransmitWatts(__instance, out float txWatts) && txWatts > __result)
                __result = txWatts;
        }
    }

    /// <summary>
    /// Smooths audio for continuously IC10-tracked Datacenter Satellite Dishes:
    /// vanilla <see cref="RotatableBehaviour"/> fires a loud Start+Loop+Finish clank every 0.5 s IC10 nudge
    /// because small ~0.4 deg tracking steps complete in ~0.2 s. This suppresses audio strictly on micro-tracking
    /// adjustments (&lt; 5 deg) for claimed Datacenter dishes, while preserving the full authentic hydraulic slew
    /// sound on real sweeps (&gt;= 5 deg, e.g. manual aiming or LEO handoff slew-backs) and leaving vanilla trading dishes untouched.
    /// </summary>
    internal static class SatelliteDishMicroTrackAudioPatches
    {
        private static readonly FieldInfo FiParentRotatable =
            typeof(RotatableBehaviour).GetField("_parentRotatable", BindingFlags.Instance | BindingFlags.NonPublic);

        internal static bool TryGetDish(RotatableBehaviour rb, out SatelliteDish dish)
        {
            dish = null;
            if (rb == null || FiParentRotatable == null) return false;
            if (FiParentRotatable.GetValue(rb) is SatelliteDish sd && !sd.IsBeingDestroyed)
            {
                dish = sd;
                return true;
            }
            return false;
        }
    }

    [HarmonyPatch(typeof(RotatableBehaviour), nameof(RotatableBehaviour.SyncTargetHorizontal))]
    internal static class SatelliteDishSyncHorizPatch
    {
        [HarmonyPrefix]
        [HarmonyWrapSafe]
        private static void Prefix(RotatableBehaviour __instance, double f)
        {
            if (!SatelliteDishMicroTrackAudioPatches.TryGetDish(__instance, out SatelliteDish dish)) return;
            double diff = Math.Abs(f - dish.Horizontal) % 1.0;
            if (diff > 0.5) diff = 1.0 - diff;
            float deg = (float)(diff * dish.MaximumHorizontal);
            MsrSatelliteDishService.NotifyDishTargetStep(dish.ReferenceId, isHorizontal: true, deg);
        }
    }

    [HarmonyPatch(typeof(RotatableBehaviour), nameof(RotatableBehaviour.SyncTargetVertical))]
    internal static class SatelliteDishSyncVertPatch
    {
        [HarmonyPrefix]
        [HarmonyWrapSafe]
        private static void Prefix(RotatableBehaviour __instance, double f)
        {
            if (!SatelliteDishMicroTrackAudioPatches.TryGetDish(__instance, out SatelliteDish dish)) return;
            float deg = (float)(Math.Abs(f - dish.Vertical) * dish.MaximumVertical);
            MsrSatelliteDishService.NotifyDishTargetStep(dish.ReferenceId, isHorizontal: false, deg);
        }
    }

    [HarmonyPatch(typeof(RotatableBehaviour), nameof(RotatableBehaviour.PlayMovingHorizontalSound), MethodType.Setter)]
    internal static class SatelliteDishPlayHorizSoundPatch
    {
        [HarmonyPrefix]
        [HarmonyWrapSafe]
        private static bool Prefix(RotatableBehaviour __instance, bool value)
        {
            if (!value) return true; // Always allow stopping any already-playing slew sound
            if (!SatelliteDishMicroTrackAudioPatches.TryGetDish(__instance, out SatelliteDish dish)) return true;
            return !MsrSatelliteDishService.ShouldSuppressMoveAudio(dish.ReferenceId, isHorizontal: true);
        }
    }

    [HarmonyPatch(typeof(RotatableBehaviour), nameof(RotatableBehaviour.PlayMovingVerticalSound), MethodType.Setter)]
    internal static class SatelliteDishPlayVertSoundPatch
    {
        [HarmonyPrefix]
        [HarmonyWrapSafe]
        private static bool Prefix(RotatableBehaviour __instance, bool value)
        {
            if (!value) return true; // Always allow stopping any already-playing slew sound
            if (!SatelliteDishMicroTrackAudioPatches.TryGetDish(__instance, out SatelliteDish dish)) return true;
            return !MsrSatelliteDishService.ShouldSuppressMoveAudio(dish.ReferenceId, isHorizontal: false);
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
        private static bool ContainsAnyModSaveData(System.Collections.Generic.List<ThingSaveData> things)
        {
            if (things == null) return false;
            for (int i = 0; i < things.Count; i++)
            {
                ThingSaveData td = things[i];
                if (td == null) continue;
                if (td is MsrRackSaveData ||
                    td is MsrWorkbenchSaveData ||
                    td is MsrRackUnitSaveData ||
                    td is MsrPortableServerSaveData ||
                    td is MsrComponentSaveData ||
                    td is MsrFirewallModuleSaveData ||
                    td is MsrMotherboardSaveData ||
                    MsrPrefabNames.IsModPrefab(td.PrefabName))
                {
                    return true;
                }
            }
            return false;
        }

        [HarmonyPostfix]
        private static void Postfix(XmlSaveLoad.WorldData __result)
        {
            if (__result?.OrderedThings == null) return;
            // Omit MsrWorldSimSaveData when zero Modular Server Rack structures/items exist in the save,
            // keeping untouched saves and post-uninstall saves 100% vanilla-clean with zero XML load errors.
            if (!ContainsAnyModSaveData(__result.OrderedThings))
                return;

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
