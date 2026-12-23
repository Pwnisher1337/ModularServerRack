using System;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.Objects;
using ModularServerRack.Simulation;
using ModularServerRack.UI;
using Util.Commands;

namespace ModularServerRack
{
    /// <summary>
    /// F3 console command (<c>msr_uninstall [confirm]</c>) that scans or purges every Modular Server Rack
    /// structure, mounted server/blade, slotted/loose item, active freight shuttle, and simulation state
    /// so players can cleanly save and disable the mod without editing <c>world.xml</c>.
    /// </summary>
    internal sealed class MsrUninstallCommand : CommandBase
    {
        public override CommandScope Scope => CommandScope.InGame | CommandScope.HostOrSinglePlayer;

        public override string HelpText =>
            "Scans or removes all Modular Server Rack objects and simulation data so the mod can be cleanly disabled from this save. Usage: msr_uninstall [confirm]";

        public override string[] Arguments => new[] { "confirm" };

        public override bool IsLaunchCmd => false;

        public override IEnumerable<string> GetCompletions(int argIndex, string prefix)
        {
            if (argIndex == 0)
                return new[] { "confirm" };
            return null;
        }

        public override string Execute(string[] args)
        {
            if (!EnforceScope("msr_uninstall"))
                return null;

            if (!GameManager.RunSimulation)
            {
                ConsoleWindow.PrintError("msr_uninstall: can only be run on the host or in singleplayer.", suppressStacktrace: true);
                return null;
            }

            bool confirmed = args != null && args.Length > 0 &&
                             string.Equals(args[0], "confirm", StringComparison.OrdinalIgnoreCase);
            if (args != null && args.Length > 0 && !confirmed)
                return ERROR_INVALID_ARGUMENTS;

            var allModThings = CollectAllLiveModThings();
            int rackAndBenchCount = 0;
            int rackUnitCount = 0;
            int slottedItemCount = 0;
            int looseItemCount = 0;
            var hiddenExamples = new List<string>(10);

            for (int i = 0; i < allModThings.Count; i++)
            {
                Thing t = allModThings[i];
                if (t is MsrRack12U || t is MsrWorkbench || t is MsrBladeWorkbench)
                {
                    rackAndBenchCount++;
                }
                else if (t is MsrRackUnit)
                {
                    rackUnitCount++;
                }
                else if (t is DynamicThing dyn && dyn.ParentSlot != null)
                {
                    slottedItemCount++;
                    if (hiddenExamples.Count < 10 && dyn.ParentSlot.Parent != null && !IsModThing(dyn.ParentSlot.Parent))
                    {
                        string parentName = !string.IsNullOrEmpty(dyn.ParentSlot.Parent.DisplayName)
                            ? dyn.ParentSlot.Parent.DisplayName
                            : dyn.ParentSlot.Parent.PrefabName;
                        hiddenExamples.Add($"  - {t.DisplayName} ({t.PrefabName}) inside {parentName}");
                    }
                }
                else
                {
                    looseItemCount++;
                }
            }

            int activeContracts = MsrHypervisorContext.ActiveContracts.Count;
            int unlockedResearch = MsrResearchEngine.CountUnlockedNodes();
            int activeShuttles = MsrTradingEngine.ActiveDeliveries.Count;
            bool hasSimState = activeContracts > 0 || unlockedResearch > 0 || activeShuttles > 0 ||
                               MsrHypervisorContext.ClusterConfigs.Count > 0 ||
                               MsrHypervisorContext.StorageArraysByRefId.Count > 0;

            if (!confirmed)
            {
                ConsoleWindow.PrintAction($"[MSR Uninstall Scan] Found {allModThings.Count} Modular Server Rack object(s) in this save:");
                ConsoleWindow.Print($"  Racks / Workbenches: {rackAndBenchCount}");
                ConsoleWindow.Print($"  Mounted Servers / Blades / Plates: {rackUnitCount}");
                ConsoleWindow.Print($"  Slotted Items (motherboards, SSDs, CPUs, kits in lockers/hands): {slottedItemCount}");
                ConsoleWindow.Print($"  Loose World Items: {looseItemCount}");
                ConsoleWindow.Print($"  Simulation State: {activeContracts} active contract(s), {unlockedResearch} R&D unlock(s), {activeShuttles} active freight shuttle(s)");

                if (hiddenExamples.Count > 0)
                {
                    ConsoleWindow.Print("  Mod items found inside vanilla containers / computers / players:");
                    for (int i = 0; i < hiddenExamples.Count; i++)
                        ConsoleWindow.Print(hiddenExamples[i]);
                }

                if (allModThings.Count == 0 && !hasSimState)
                {
                    ConsoleWindow.PrintAction("[MSR Uninstall] Save is already clean! Save your game now, exit to menu, and disable ModularServerRack.");
                }
                else if (allModThings.Count == 0)
                {
                    ConsoleWindow.PrintAction("[MSR Uninstall] 0 mod objects remain. Save your game now (MsrWorldSimSaveData will be omitted automatically), or run 'msr_uninstall confirm' to wipe cached sim state first.");
                }
                else
                {
                    ConsoleWindow.Print("Run 'msr_uninstall confirm' to permanently delete ALL listed mod objects & clear simulation state for clean mod removal.", ConsoleColor.Yellow);
                }
                return null;
            }

            // Confirmed purge: close console UI, destroy all mod objects bottom-up, and wipe all simulation state.
            try { MsrDatacenterConsole.Close(); } catch { }

            var pass1Dynamic = new List<Thing>(allModThings.Count);
            var pass2Units = new List<Thing>(allModThings.Count);
            var pass3Hosts = new List<Thing>(allModThings.Count);

            for (int i = 0; i < allModThings.Count; i++)
            {
                Thing t = allModThings[i];
                if (t is DynamicThing)
                    pass1Dynamic.Add(t);
                else if (t is MsrRackUnit)
                    pass2Units.Add(t);
                else
                    pass3Hosts.Add(t);
            }

            int destroyed = 0;
            destroyed += DestroyBatch(pass1Dynamic);
            destroyed += DestroyBatch(pass2Units);
            destroyed += DestroyBatch(pass3Hosts);

            MsrHypervisorEngine.ResetAll();
            MsrGlobalMarketEngine.Reset();
            MsrRackAudioSystem.OnWorldReset();

            var leftover = CollectAllLiveModThings();
            if (leftover.Count == 0)
            {
                ConsoleWindow.PrintAction(
                    $"[MSR Uninstall] Purged {destroyed} Modular Server Rack object(s) and cleared all simulation state (0 remaining).");
                ConsoleWindow.Print(
                    "SAVE your game now, exit to the main menu, and disable ModularServerRack — your save is now 100% vanilla-clean!",
                    ConsoleColor.Green);
            }
            else
            {
                ConsoleWindow.PrintError(
                    $"[MSR Uninstall] Purged {destroyed} object(s), but {leftover.Count} mod object(s) still appear active. Run 'msr_uninstall' again to inspect.",
                    suppressStacktrace: true);
            }

            return null;
        }

        private static int DestroyBatch(List<Thing> batch)
        {
            int count = 0;
            for (int i = 0; i < batch.Count; i++)
            {
                Thing t = batch[i];
                if (t == null || t.IsBeingDestroyed) continue;
                try
                {
                    OnServer.Destroy(t);
                    count++;
                }
                catch (Exception ex)
                {
                    ConsoleWindow.PrintError($"[MSR Uninstall] Failed to destroy '{t.PrefabName}' ({t.ReferenceId}): {ex.Message}", suppressStacktrace: true);
                }
            }
            return count;
        }

        private static List<Thing> CollectAllLiveModThings()
        {
            var seen = new HashSet<Thing>();
            var results = new List<Thing>(64);

            void ConsiderRecursive(Thing thing)
            {
                if (thing == null || thing.IsBeingDestroyed) return;

                if (IsModThing(thing) && seen.Add(thing))
                    results.Add(thing);

                // Walk all slots (catches mod motherboards in vanilla computers, SSDs/kits in lockers/backpacks/hands, etc.)
                var slots = thing.Slots;
                if (slots != null)
                {
                    for (int s = 0; s < slots.Count; s++)
                    {
                        Slot sl = slots[s];
                        if (sl != null && !sl.IsEmpty())
                            ConsiderRecursive(sl.Get());
                    }
                }

                // Walk LibConstruct placement boards on racks, workbenches, and 4U blade enclosures
                if (thing is MsrRack12U rack && rack.RailBoard?.Structures != null)
                {
                    var structs = rack.RailBoard.Structures;
                    for (int i = 0; i < structs.Count; i++)
                        ConsiderRecursive(structs[i] as Thing);
                }
                else if (thing is MsrWorkbench wb && wb.MountBoard?.Structures != null)
                {
                    var structs = wb.MountBoard.Structures;
                    for (int i = 0; i < structs.Count; i++)
                        ConsiderRecursive(structs[i] as Thing);
                }
                else if (thing is MsrBladeWorkbench bwb && bwb.MountBoard?.Structures != null)
                {
                    var structs = bwb.MountBoard.Structures;
                    for (int i = 0; i < structs.Count; i++)
                        ConsiderRecursive(structs[i] as Thing);
                }
                else if (thing is MsrBladeChassis4U enc && enc.BayBoard?.Structures != null)
                {
                    var structs = enc.BayBoard.Structures;
                    for (int i = 0; i < structs.Count; i++)
                        ConsiderRecursive(structs[i] as Thing);
                }
            }

            var enumerator = OcclusionManager.AllThings.Active().GetEnumerator();
            while (enumerator.MoveNext())
            {
                ConsiderRecursive(enumerator.Current);
            }

            return results;
        }

        private static bool IsModThing(Thing t)
        {
            if (t == null) return false;
            return t is MsrRack12U ||
                   t is MsrRackUnit ||
                   t is MsrWorkbench ||
                   t is MsrBladeWorkbench ||
                   t is MsrComponentItem ||
                   t is MsrPortableComputeServer ||
                   t is MsrRackControlMotherboard ||
                   MsrPrefabNames.IsModPrefab(t.PrefabName);
        }
    }
}
