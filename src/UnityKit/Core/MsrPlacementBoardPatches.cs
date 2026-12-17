using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Inventory;
using Assets.Scripts.Objects;
using HarmonyLib;
using LibConstruct;
using ModularServerRack.Models;
using ProcMeshKit;
using UnityEngine;

namespace ModularServerRack
{
    /// <summary>
    /// Unified, single-dispatch HarmonyX patcher for all 4 Modular Server Rack <see cref="PlacementBoard"/>
    /// implementations (<see cref="RackRailBoard"/>, <see cref="WorkbenchMountBoard"/>,
    /// <see cref="BladeWorkbenchMountBoard"/>, and <see cref="BladeEnclosureBoard"/>).
    /// Consolidates 18 duplicate hooks into 7 deterministic hooks with explicit cursor-snapping order
    /// and <c>__runOriginal</c> guards so skipped calls never execute redundant postfixes.
    /// </summary>
    [HarmonyPatch(typeof(PlacementBoard))]
    internal static class MsrPlacementBoardPatches
    {
        private struct PortableUnpackState
        {
            public int[] ComponentHashes;
            public string CustomName;
            public string GroupName;
        }

        // =====================================================================
        // 1. WORLD <-> GRID MAPPING
        // =====================================================================
        // IMPORTANT: BladeEnclosureBoard must run as a Prefix (NOT Postfix) because LibConstruct's
        // PlacementBoard.WorldToGrid mutates its `world` argument in-place (`starg.s world`).
        [HarmonyPatch(nameof(PlacementBoard.WorldToGrid))]
        [HarmonyPrefix]
        private static bool WorldToGridPrefix(PlacementBoard __instance, Vector3 world, ref Grid3 __result)
        {
            if (__instance is BladeEnclosureBoard encBoard && encBoard.Origin != null)
            {
                int bayIdx = BladeEnclosureBoard.WorldPointToBayIndex(encBoard.Origin, world);
                __result = BladeEnclosureBoard.BayIndexToGrid(bayIdx);
                return false;
            }
            return true;
        }

        [HarmonyPatch(nameof(PlacementBoard.WorldToGrid))]
        [HarmonyPostfix]
        private static void WorldToGridPostfix(PlacementBoard __instance, ref Grid3 __result, bool __runOriginal)
        {
            if (!__runOriginal) return;

            if (__instance is RackRailBoard)
            {
                __result.x = 0;
                __result.z = 0;
                if (__result.y < 0) __result.y = 0;
                if (__result.y > 110) __result.y = 110;
            }
            else if (__instance is WorkbenchMountBoard || __instance is BladeWorkbenchMountBoard)
            {
                __result.x = 0;
                __result.y = 0;
                __result.z = 0;
            }
        }

        [HarmonyPatch(nameof(PlacementBoard.GridToWorld))]
        [HarmonyPrefix]
        private static bool GridToWorldPrefix(PlacementBoard __instance, Grid3 grid, ref Vector3 __result)
        {
            if (__instance is BladeEnclosureBoard encBoard && encBoard.Origin != null)
            {
                int bayIdx = BladeEnclosureBoard.GridToBayIndex(grid);
                Vec3 bp = RackSpecs.GetBladeBayLocalPos(bayIdx);
                __result = encBoard.Origin.TransformPoint(new Vector3(bp.X, bp.Y, 0.001f));
                return false;
            }
            return true;
        }

        // =====================================================================
        // 2. DETERMINISTIC CURSOR BOARD SNAPPING (Blade Enclosure -> Rack -> Benches)
        // =====================================================================
        [HarmonyPatch(nameof(PlacementBoard.FindCursorBoard))]
        [HarmonyPostfix]
        [HarmonyWrapSafe]
        private static void FindCursorBoardPostfix()
        {
            if (CursorManager.Instance == null) return;

            Structure cursor = InventoryManager.ConstructionCursor;
            bool holdingBlade = cursor is MsrBladeAssemblyUnit ||
                                (cursor == null && InventoryManager.ActiveHandSlot?.Get() is MsrComputeBladeItem);

            // A. 4U Blade Enclosure bay snapping (overrides RackRailBoard fallback when aiming at a 4U enclosure with a blade)
            if (holdingBlade && (PlacementBoard.CursorBoard == null || PlacementBoard.CursorBoard is RackRailBoard))
            {
                float dist = CursorManager.CursorHit.distance;
                if (dist > 0f && dist <= 2.8f)
                {
                    MsrBladeChassis4U enc = CursorManager.CursorThing as MsrBladeChassis4U
                        ?? (CursorManager.CursorThing as MsrComputeBladeItem)?.ParentSlot?.Parent as MsrBladeChassis4U;
                    if (enc != null &&
                        !enc.IsBeingDestroyed &&
                        enc.BayBoard != null &&
                        enc.BayBoard.Origin != null)
                    {
                        enc.BayBoard.Owner = enc;
                        int bayIdx = BladeEnclosureBoard.WorldPointToBayIndex(enc.BayBoard.Origin, CursorManager.CursorHit.point);
                        PlacementBoard.CursorBoard = enc.BayBoard;
                        PlacementBoard.CursorGrid = BladeEnclosureBoard.BayIndexToGrid(bayIdx);
                    }
                }
            }

            // B. Rack Rail, Server Workbench, and Blade Workbench forgiving 2.8m snapping
            if (PlacementBoard.CursorBoard == null)
            {
                float dist = CursorManager.CursorHit.distance;
                if (dist > 0f && dist <= 2.8f)
                {
                    bool allowRackUnit = cursor == null || (cursor is MsrRackUnit && !(cursor is MsrBladeAssemblyUnit));
                    bool allowBladeUnit = cursor == null || cursor is MsrBladeAssemblyUnit;

                    if (allowRackUnit &&
                        CursorManager.CursorThing is MsrRack12U rack &&
                        rack.IsStructureCompleted &&
                        rack.RailBoard != null &&
                        rack.RailBoard.Origin != null &&
                        CursorManager.Instance.CursorTargetCollider == rack.RailSurfaceCollider)
                    {
                        PlacementBoard.CursorBoard = rack.RailBoard;
                        PlacementBoard.CursorGrid = rack.RailBoard.WorldToGrid(CursorManager.CursorHit.point);
                    }
                    else if (allowRackUnit &&
                             CursorManager.CursorThing is MsrWorkbench wb &&
                             wb.MountBoard != null &&
                             wb.MountBoard.Origin != null &&
                             (wb.MountBoard.Structures == null || wb.MountBoard.Structures.Count == 0))
                    {
                        PlacementBoard.CursorBoard = wb.MountBoard;
                        PlacementBoard.CursorGrid = new Grid3(0, 0, 0);
                    }
                    else if (allowBladeUnit &&
                             CursorManager.CursorThing is MsrBladeWorkbench bwb &&
                             bwb.MountBoard != null &&
                             bwb.MountBoard.Origin != null &&
                             (bwb.MountBoard.Structures == null || bwb.MountBoard.Structures.Count == 0))
                    {
                        PlacementBoard.CursorBoard = bwb.MountBoard;
                        PlacementBoard.CursorGrid = new Grid3(0, 0, 0);
                    }
                }
            }

            // C. Clamp 2U / 4U multi-unit servers cleanly below the 12U top rail
            if (PlacementBoard.CursorBoard is RackRailBoard &&
                cursor is MsrRackUnit unit &&
                unit.SpanUnits >= 2)
            {
                int maxY = (RackSpecs.TotalUnits - unit.SpanUnits) * 10;
                if (maxY < 0) maxY = 0;
                if (PlacementBoard.CursorGrid.y > maxY)
                    PlacementBoard.CursorGrid.y = maxY;
            }
        }

        // =====================================================================
        // 3. UPRIGHT-ONLY ROTATION LOCK ACROSS ALL 4 MSR BOARDS
        // =====================================================================
        [HarmonyPatch(nameof(PlacementBoard.IndexToRotation))]
        [HarmonyPostfix]
        private static void IndexToRotationPostfix(PlacementBoard __instance, ref Quaternion __result)
        {
            if (__instance != null && __instance.Origin != null && IsMsrBoard(__instance))
                __result = __instance.OriginRotation;
        }

        [HarmonyPatch(nameof(PlacementBoard.RotationToIndex))]
        [HarmonyPostfix]
        private static void RotationToIndexPostfix(PlacementBoard __instance, ref int __result)
        {
            if (IsMsrBoard(__instance))
                __result = 0;
        }

        private static bool IsMsrBoard(PlacementBoard board)
        {
            return board is RackRailBoard ||
                   board is WorkbenchMountBoard ||
                   board is BladeWorkbenchMountBoard ||
                   board is BladeEnclosureBoard;
        }

        // =====================================================================
        // 4. BOARD CREATION: BLADE BAY DIRECT SLOT INSERT & PORTABLE SERVER UNPACK
        // =====================================================================
        [HarmonyPatch(nameof(PlacementBoard.CreateBoardStructure))]
        [HarmonyPrefix]
        [HarmonyPriority(Priority.First)]
        private static bool CreateBoardStructurePrefix(CreateBoardStructureInstance create, out PortableUnpackState __state)
        {
            __state = default;
            if (create == null) return true;

            // A. Intercept LibConstruct placement onto a 4U Blade Enclosure bay -> native Stationeers Slots[bayIdx]
            if (create.Board is BladeEnclosureBoard encBoard)
            {
                MsrBladeChassis4U enc = encBoard.Owner ?? (encBoard.Origin != null ? encBoard.Origin.GetComponentInParent<MsrBladeChassis4U>() : null);
                if (enc == null || enc.IsBeingDestroyed)
                    return false;

                int bayIdx = BladeEnclosureBoard.GridToBayIndex(create.Position);
                if (enc.Slots == null || bayIdx < 0 || bayIdx >= enc.Slots.Count || bayIdx >= MsrBladeChassis4U.BayCount)
                    return false;

                Slot targetSlot = enc.Slots[bayIdx];
                if (targetSlot == null || targetSlot.Get() != null || enc.IsBayInsertPending(bayIdx))
                    return false;

                if (create.Constructor is MsrComputeBladeItem bladeItem)
                {
                    bool isLocalPlacer = InventoryManager.Instance != null &&
                                         InventoryManager.ActiveHandSlot?.Get() == bladeItem;
                    if (isLocalPlacer)
                    {
                        targetSlot.PlaySlotEnterUiSound();
                        enc.ScheduleLocalBladeInsert(bladeItem, bayIdx);
                    }
                    else if (GameManager.RunSimulation)
                    {
                        OnServer.MoveToSlot(bladeItem, targetSlot);
                    }
                    return false;
                }

                if (create.AuthoringMode && create.StructurePrefab is MsrBladeAssemblyUnit asmPrefab)
                {
                    if (GameManager.RunSimulation)
                    {
                        Thing bladePrefab = Prefab.Find(asmPrefab.PortablePrefabName);
                        if (bladePrefab != null)
                            OnServer.Create<MsrComputeBladeItem>(bladePrefab, targetSlot);
                    }
                    return false;
                }

                return false;
            }

            // B. Capture Portable Compute Server hardware/name/group before LibConstruct consumes the item
            if (create.Constructor is MsrPortableComputeServer portable)
            {
                if (portable.InstalledComponentHashes != null)
                    __state.ComponentHashes = (int[])portable.InstalledComponentHashes.Clone();
                if (DiegeticLabelKit.TryGetCustomLabel(portable, out string customName))
                    __state.CustomName = customName;
                __state.GroupName = Simulation.MsrServerGroups.SanitizeGroupName(portable.GroupName);
            }

            return true;
        }

        [HarmonyPatch(nameof(PlacementBoard.CreateBoardStructure))]
        [HarmonyPostfix]
        private static void CreateBoardStructurePostfix(CreateBoardStructureInstance create, PortableUnpackState __state, bool __runOriginal)
        {
            if (!__runOriginal) return;
            if ((__state.ComponentHashes == null && string.IsNullOrEmpty(__state.CustomName) && string.IsNullOrEmpty(__state.GroupName)) || create?.Board == null)
                return;

            var list = create.Board.Structures;
            if (list == null || list.Count == 0) return;

            if (list[list.Count - 1] is MsrComputeServer newlyPlaced)
            {
                if (__state.ComponentHashes != null)
                    newlyPlaced.UnpackInstalledComponents(__state.ComponentHashes);
                if (!string.IsNullOrEmpty(__state.CustomName))
                    Thing.RenameThing(newlyPlaced.ReferenceId, __state.CustomName);
                if (!string.IsNullOrEmpty(__state.GroupName))
                    newlyPlaced.SetGroupName(__state.GroupName);
                Debug.Log($"[ModularServerRack] Unpacked PortableComputeServer '{(__state.CustomName ?? "default")}' (group='{__state.GroupName ?? ""}') onto {create.Board.GetType().Name} (lidOpen={newlyPlaced.IsLidOpen}).");
            }
        }
    }
}
