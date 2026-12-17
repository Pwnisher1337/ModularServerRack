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
}
