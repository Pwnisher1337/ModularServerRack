using System;
using Assets.Scripts;
using Assets.Scripts.Objects;
using HarmonyLib;
using Objects.Electrical;
using UnityEngine;

namespace ModularServerRack.Simulation
{
    /// <summary>
    /// Lightweight safety guards between MSR's automated orbital freight shuttles and vanilla
    /// Stationeers <see cref="LandingPadCenter"/> / <see cref="TraderShuttle"/> systems:
    ///   1. Prevents vanilla Satellite Dish traders from landing on a pad currently occupied by an MSR Freight Shuttle.
    ///   2. Guards <see cref="TraderShuttle.LogCrashEvent"/> against null <c>CurrentTradingContact</c> if an
    ///      MSR freight shuttle collides with an un-opened hangar door.
    /// </summary>
    [HarmonyPatch(typeof(LandingPadCenter), nameof(LandingPadCenter.CanTraderLand))]
    internal static class MsrLandingPadOccupancyPatch
    {
        [HarmonyPrefix]
        private static bool Prefix(LandingPadCenter __instance, ref string errorMessage, ref bool __result)
        {
            if (__instance == null) return true;
            MsrFreightDelivery active = MsrTradingEngine.FindActiveDeliveryForPad(__instance.ReferenceId);
            if (active != null)
            {
                errorMessage = $"Pad occupied by MSR Freight Shuttle ({active.FactionName})";
                __result = false;
                return false;
            }
            return true;
        }
    }

    [HarmonyPatch(typeof(TraderShuttle), "LogCrashEvent")]
    internal static class MsrFreightShuttleCrashLogGuardPatch
    {
        [HarmonyPrepare]
        private static bool Prepare()
        {
            return AccessTools.Method(typeof(TraderShuttle), "LogCrashEvent") != null;
        }

        [HarmonyPrefix]
        private static bool Prefix(TraderShuttle __instance, string collisionName)
        {
            if (__instance != null && MsrTradingEngine.OwnsShuttle(__instance))
            {
                Debug.LogWarning($"[ModularServerRack] Orbital freight shuttle collided with '{collisionName}' during approach!");
                return false;
            }
            return true;
        }
    }

    /// <summary>
    /// Captures instant rising-edge Activate = 1 pulses from physical LandingPadDataPowerConnection buttons
    /// or Stationeers IC10 Hangar automation scripts (which auto-reset after 500 ms) so clearance pulses
    /// are never missed between 0.5 s simulation ticks.
    /// </summary>
    [HarmonyPatch(typeof(LandingPadCenter), nameof(LandingPadCenter.OnInteractableUpdated))]
    internal static class MsrLandingPadActivateClearancePatch
    {
        [HarmonyPostfix]
        [HarmonyWrapSafe]
        private static void Postfix(LandingPadCenter __instance, Interactable interactable)
        {
            if (!GameManager.RunSimulation || __instance == null || interactable == null)
                return;
            if (interactable.Action == InteractableType.Activate && __instance.Activate != 0)
            {
                MsrTradingEngine.OnPadActivatePulsed(__instance.ReferenceId);
            }
        }
    }
}
