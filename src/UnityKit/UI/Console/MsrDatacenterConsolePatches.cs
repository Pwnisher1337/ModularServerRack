using Assets.Scripts.Inventory;
using Assets.Scripts.Objects.Items;
using Assets.Scripts.UI;
using HarmonyLib;
using UI.ImGuiUi.ImGuiWindows;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Renders ModularServerRack's orbital relay satellites inside Stationeers' native Celestial Scanner
    /// (<see cref="SPUCelestialScanner"/> Sensor Lenses) AR sky overlay whenever powered Celestial Scanner glasses
    /// are worn. Zero overhead when glasses are off (single boolean check before <see cref="OrbitalSimulation.Draw"/> resets it).
    /// </summary>
    [HarmonyPatch(typeof(OrbitalSimulation), nameof(OrbitalSimulation.Draw))]
    internal static class CelestialScannerOrbitalOverlayPatch
    {
        [HarmonyPrefix]
        [HarmonyWrapSafe]
        private static void Prefix()
        {
            if (!SPUCelestialScanner.ShowVisualization) return;
            MsrCelestialScannerOverlay.DrawIfActive();
        }
    }

    /// <summary>
    /// Renders MsrDatacenterConsole inside Stationeers' native ImGuiManager overlay frame every LateUpdate.
    /// </summary>
    [HarmonyPatch(typeof(ImGuiWindowManager), nameof(ImGuiWindowManager.Draw))]
    internal static class DatacenterConsoleImGuiDrawPatch
    {
        [HarmonyPostfix]
        [HarmonyWrapSafe]
        private static void Postfix()
        {
            MsrNameplateManager.TickFrame();
            MsrRenderPerfMonitor.TickFrame(MsrDatacenterConsole.IsPerfPopupOpen);
            MsrAudioDebugOverlay.DrawIfEnabled();
            MsrRenderPerfHud.DrawIfEnabled();
            MsrDatacenterConsole.DrawIfOpen();
        }
    }

    /// <summary>
    /// Intercepts ESC on KeyUp while MsrDatacenterConsole is focused so pressing ESC closes ONLY
    /// our floating console and NEVER opens the Stationeers Pause Menu behind it!
    /// (In Resume/walk-around mode, IsCapturingInput is false so ESC works normally for Stationeers.)
    /// </summary>
    [HarmonyPatch(typeof(InventoryManager))]
    internal static class DatacenterConsoleCancelPatches
    {
        [HarmonyPatch(nameof(InventoryManager.CancelKeyActionsTypingState))]
        [HarmonyPrefix]
        [HarmonyPriority(Priority.High)]
        private static bool CancelTypingPrefix()
        {
            if (MsrDatacenterConsole.IsCapturingInput || MsrDatacenterConsole.ClosedRecently)
            {
                MsrDatacenterConsole.Close();
                return false;
            }
            return true;
        }

        [HarmonyPatch(nameof(InventoryManager.CancelKeyActions))]
        [HarmonyPrefix]
        [HarmonyPriority(Priority.High)]
        private static bool CancelGamePrefix()
        {
            if (MsrDatacenterConsole.IsCapturingInput || MsrDatacenterConsole.ClosedRecently)
            {
                MsrDatacenterConsole.Close();
                return false;
            }
            return true;
        }
    }

    /// <summary>
    /// Blocks InventoryManager.RunGameState() hotkeys while the Datacenter Console is focused or
    /// an ImGui text box is active (prevents '-' from opening the Creative Spawn Menu, Enter from
    /// opening Chat, F2 from hiding the HUD, etc.).
    /// </summary>
    [HarmonyPatch(typeof(InventoryManager), "RunGameState")]
    internal static class DatacenterConsoleBlockRunGameStatePatch
    {
        [HarmonyPrepare]
        private static bool Prepare()
        {
            if (AccessTools.Method(typeof(InventoryManager), "RunGameState") != null)
                return true;
            Debug.LogWarning("[ModularServerRack] InventoryManager.RunGameState not found in this Stationeers build — skipping hotkey guard patch.");
            return false;
        }

        [HarmonyPrefix]
        [HarmonyPriority(Priority.High)]
        private static bool Prefix()
        {
            return !MsrDatacenterConsole.ShouldBlockGameHotkeys;
        }
    }

    /// <summary>
    /// Prevents F1 (Stationpedia) from popping open while typing or navigating inside MsrDatacenterConsole.
    /// </summary>
    [HarmonyPatch(typeof(Stationpedia), nameof(Stationpedia.HelpOnKeyDown))]
    internal static class DatacenterConsoleBlockStationpediaPatch
    {
        [HarmonyPrefix]
        [HarmonyPriority(Priority.High)]
        private static bool Prefix()
        {
            return !MsrDatacenterConsole.ShouldBlockGameHotkeys;
        }
    }

    /// <summary>
    /// Shields ALL KeyManager.GetButton* polling (Creative Menu '-', Chat, UI toggles, etc.) while
    /// MsrDatacenterConsole is focused or actively capturing ImGui text input. Allows ESC, Console,
    /// and MouseControl (Alt) through so Resume mode and ESC close continue working smoothly.
    /// </summary>
    [HarmonyPatch(typeof(KeyManager))]
    internal static class DatacenterConsoleKeyManagerGuardPatches
    {
        private static bool ShouldSwallow(KeyCode key)
        {
            if (!MsrDatacenterConsole.ShouldBlockGameHotkeys) return false;
            if (key == KeyMap.Cancel || key == KeyMap.ToggleConsole || key == KeyMap.MouseControl)
                return false;
            return true;
        }

        [HarmonyPatch(nameof(KeyManager.GetButtonDown))]
        [HarmonyPrefix]
        [HarmonyPriority(Priority.High)]
        private static bool GetButtonDownPrefix(KeyCode key, ref bool __result)
        {
            if (ShouldSwallow(key))
            {
                __result = false;
                return false;
            }
            return true;
        }

        [HarmonyPatch(nameof(KeyManager.GetButtonUp))]
        [HarmonyPrefix]
        [HarmonyPriority(Priority.High)]
        private static bool GetButtonUpPrefix(KeyCode key, ref bool __result)
        {
            if (ShouldSwallow(key))
            {
                __result = false;
                return false;
            }
            return true;
        }

        [HarmonyPatch(nameof(KeyManager.GetButton))]
        [HarmonyPrefix]
        [HarmonyPriority(Priority.High)]
        private static bool GetButtonPrefix(KeyCode key, ref bool __result)
        {
            if (ShouldSwallow(key))
            {
                __result = false;
                return false;
            }
            return true;
        }
    }
}
