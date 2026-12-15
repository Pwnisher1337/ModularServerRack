using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Inventory;
using Assets.Scripts.Objects;
using HarmonyLib;
using LibConstruct;
using ModularServerRack.Models;
using UnityEngine;

namespace ModularServerRack
{
    /// <summary>
    /// Extension point allowing specialized PlacementBoards (such as WorkbenchMountBoard in Servers/)
    /// to validate mounting rules for an MsrRackUnit without coupling Core to module-specific classes.
    /// </summary>
    internal interface IMsrCustomMountBoard
    {
        CanConstructInfo ValidateMount(MsrRackUnit unit);
    }

    /// <summary>
    /// 12U vertical rail PlacementBoard hosted by MsrRack12U.
    /// GridSize = 0.130 m (exact 1U pitch). Any 1U, 2U, or 4U MsrRackUnit mounts cleanly onto its U-slots.
    /// </summary>
    public sealed class RackRailBoard : PlacementBoard, IMsrCustomMountBoard
    {
        public override float GridSize => RackSpecs.UnitPitch;

        public override IPlacementBoardStructure EquivalentStructure(Structure structure)
        {
            if (structure is MsrBladeAssemblyUnit)
                return null;
            return structure is MsrRackUnit unit ? unit : null;
        }

        public CanConstructInfo ValidateMount(MsrRackUnit unit)
        {
            if (unit is MsrBladeAssemblyUnit)
                return CanConstructInfo.InvalidPlacement("Insert server blades into a 4U Blade Enclosure, or mount on a Blade Assembly Workbench.");
            if (unit.IsCursor)
                unit.Board = this;
            return BoardStructureHooks.CanConstruct(unit);
        }

        public override void OnStructureRegistered(IPlacementBoardStructure structure)
        {
            base.OnStructureRegistered(structure);
            if (structure is MsrRackUnit unit)
                unit.OnMountedToBoard(this);
        }

        public override void OnStructureDeregistered(IPlacementBoardStructure structure)
        {
            base.OnStructureDeregistered(structure);
            if (structure is MsrRackUnit unit)
                unit.OnUnmountedFromBoard(this);
        }
    }

    /// <summary>
    /// Core snapping &amp; orientation rules for RackRailBoard (12U vertical rail grid, forgiving 2.8m reach,
    /// 2U top-slot clamping, and upright-only alignment).
    /// </summary>
    [HarmonyPatch(typeof(PlacementBoard))]
    internal static class RackRailBoardPatches
    {
        [HarmonyPatch(nameof(PlacementBoard.WorldToGrid))]
        [HarmonyPostfix]
        private static void WorldToGridPostfix(PlacementBoard __instance, ref Grid3 __result)
        {
            if (__instance is RackRailBoard)
            {
                __result.x = 0;
                __result.z = 0;
                if (__result.y < 0) __result.y = 0;
                if (__result.y > 110) __result.y = 110;
            }
        }

        [HarmonyPatch(nameof(PlacementBoard.FindCursorBoard))]
        [HarmonyPostfix]
        private static void FindCursorBoardPostfix()
        {
            if (PlacementBoard.CursorBoard == null &&
                CursorManager.Instance != null &&
                (InventoryManager.ConstructionCursor == null ||
                 (InventoryManager.ConstructionCursor is MsrRackUnit &&
                  !(InventoryManager.ConstructionCursor is MsrBladeAssemblyUnit))))
            {
                float dist = CursorManager.CursorHit.distance;
                if (dist > 0f && dist <= 2.8f &&
                    CursorManager.CursorThing is MsrRack12U rack &&
                    rack.IsStructureCompleted &&
                    rack.RailBoard != null &&
                    rack.RailBoard.Origin != null &&
                    CursorManager.Instance.CursorTargetCollider == rack.RailSurfaceCollider)
                {
                    PlacementBoard.CursorBoard = rack.RailBoard;
                    PlacementBoard.CursorGrid = rack.RailBoard.WorldToGrid(CursorManager.CursorHit.point);
                }
            }

            if (PlacementBoard.CursorBoard is RackRailBoard &&
                InventoryManager.ConstructionCursor is MsrRackUnit unit &&
                unit.SpanUnits >= 2)
            {
                int maxY = (RackSpecs.TotalUnits - unit.SpanUnits) * 10;
                if (maxY < 0) maxY = 0;
                if (PlacementBoard.CursorGrid.y > maxY)
                    PlacementBoard.CursorGrid.y = maxY;
            }
        }

        [HarmonyPatch(nameof(PlacementBoard.IndexToRotation))]
        [HarmonyPostfix]
        private static void IndexToRotationPostfix(PlacementBoard __instance, ref Quaternion __result)
        {
            if (__instance is RackRailBoard && __instance.Origin != null)
                __result = __instance.OriginRotation;
        }

        [HarmonyPatch(nameof(PlacementBoard.RotationToIndex))]
        [HarmonyPostfix]
        private static void RotationToIndexPostfix(PlacementBoard __instance, ref int __result)
        {
            if (__instance is RackRailBoard)
                __result = 0;
        }
    }
}
