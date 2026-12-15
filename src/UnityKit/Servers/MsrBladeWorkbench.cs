using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Inventory;
using Assets.Scripts.Localization2;
using Assets.Scripts.Networking;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Pipes;
using Assets.Scripts.Util;
using HarmonyLib;
using LibConstruct;
using ModularServerRack.Models;
using UnityEngine;

namespace ModularServerRack
{
    // =========================================================================
    // 1. BLADE ASSEMBLY WORKBENCH (Passive 3x2 SmallGrid + Left ESD Blade Cradle + 19 Staging Slots)
    //    Strictly manual 1-at-a-time fiddly clicking: stages 2 CPU, 1 GPU, and 16 RAM sticks
    //    next to an open-lid S1 / H2 / G1 Twin-Node Blade.
    // =========================================================================
    public class MsrBladeWorkbench : SmallGrid, IPlacementBoardHost, ISmartRotatable
    {
        public const int SlotIndexCpuFirst = 0;  // 0..1   (2x CPU Staging — Top-Left)
        public const int SlotIndexGpuFirst = 2;  // 2      (1x GPU Staging — Top-Right)
        public const int SlotIndexRamFirst = 3;  // 3..18  (16x RAM Staging — Middle + Front)
        public const int TotalStagingSlots = RackSpecs.BladeWorkbenchTotalSlots; // 19

        public static MsrComponentKind ExpectedKindForSlot(int slotIndex)
        {
            if (slotIndex >= SlotIndexCpuFirst && slotIndex < SlotIndexGpuFirst) return MsrComponentKind.Cpu;
            if (slotIndex == SlotIndexGpuFirst) return MsrComponentKind.Gpu;
            if (slotIndex >= SlotIndexRamFirst && slotIndex < TotalStagingSlots) return MsrComponentKind.Ram;
            return MsrComponentKind.None;
        }

        public Transform MountOrigin;
        public BoxCollider MountSurfaceCollider;

        public SmartRotate.ConnectionType ConnectionType = SmartRotate.ConnectionType.FlatExhaustive;
        public int[] OpenEndsPermutation = new int[4] { 0, 1, 2, 3 };

        private BoardRef<BladeWorkbenchMountBoard> _mountBoardRef;

        public BladeWorkbenchMountBoard MountBoard => _mountBoardRef?.Board;

        public override string GetStationpediaCategoryKey() => MsrRack12U.StationpediaCategoryKey;
        public override string GetStationpediaCategory() => MsrRack12U.ResolveStationpediaCategory();

        public SmartRotate.ConnectionType GetConnectionType() => ConnectionType;
        public void SetConnectionType(SmartRotate.ConnectionType connectionType) => ConnectionType = connectionType;
        public int[] GetOpenEndsPermutation() => (int[])OpenEndsPermutation.Clone();
        public void SetOpenEndsPermutation(int[] permutation) => OpenEndsPermutation = (int[])permutation.Clone();

        public override CanConstructInfo CanConstruct()
        {
            if (!MsrRack12U.HasFloorSupportFrame(this))
                return CanConstructInfo.InvalidPlacement(GameStrings.PlacementRequiresFrame.DisplayString);
            return base.CanConstruct();
        }

        protected override CanConstructInfo CanDeconstruct()
        {
            if (MountBoard != null && MountBoard.Structures != null && MountBoard.Structures.Count > 0)
                return CanConstructInfo.InvalidPlacement("Use a Screwdriver to remove the mounted blade before deconstructing this blade workbench.");
            if (Slots != null)
            {
                for (int i = 0; i < Slots.Count; i++)
                {
                    if (Slots[i] != null && Slots[i].Get() != null)
                        return CanConstructInfo.InvalidPlacement("Remove all parts from the organizer tray before deconstructing this blade workbench.");
                }
            }
            return base.CanDeconstruct();
        }

        public override void Awake()
        {
            base.Awake();
            VanillaKitbash.ApplyMatteHullToThing(this);
        }

        public override Material SelectColorSwatchMaterial(bool emissive)
        {
            Material mat = base.SelectColorSwatchMaterial(emissive);
            return emissive ? mat : VanillaKitbash.GetMattePaintMaterial(mat);
        }

        public override void SetCustomColor(int index, bool emissive = false)
        {
            base.SetCustomColor(index, emissive);
            if (!emissive) VanillaKitbash.ApplyMatteHullToThing(this);
        }

        public override void SetCustomColor(bool emissive)
        {
            base.SetCustomColor(emissive);
            if (!emissive) VanillaKitbash.ApplyMatteHullToThing(this);
        }

        public override void OnRenamed()
        {
            base.OnRenamed();
            GetComponentInChildren<MsrLabellerNameplate>(includeInactive: true)?.RefreshText(force: true);
        }

        public override DelayedActionInstance AttackWith(Attack attack, bool doAction = true)
        {
            if (DiegeticLabelKit.TryHandleLabellerAttack(this, attack, doAction, out DelayedActionInstance labelAction))
                return labelAction;
            return base.AttackWith(attack, doAction);
        }

        public IEnumerable<PlacementBoard> GetPlacementBoards()
        {
            if (MountBoard != null) yield return MountBoard;
        }

        public IEnumerable<BoxCollider> CollidersForBoard(PlacementBoard board)
        {
            EnsureBoardRefs();
            if (MountSurfaceCollider != null)
                yield return MountSurfaceCollider;
        }

        public void OnBoardStructureRegistered(PlacementBoard board, IPlacementBoardStructure structure)
        {
            if (MountSurfaceCollider != null)
                MountSurfaceCollider.enabled = false;
        }

        public void OnBoardStructureDeregistered(PlacementBoard board, IPlacementBoardStructure structure)
        {
            if (MountSurfaceCollider != null && (MountBoard == null || MountBoard.Structures.Count == 0))
            {
                MountSurfaceCollider.enabled = true;
                Thing._colliderLookup[MountSurfaceCollider] = this;
            }
        }

        public override void OnRegistered(Cell cell)
        {
            base.OnRegistered(cell);
            if (IsCursor) return;
            EnsureBoardRefs();
            ActivateBoardCollider();
            BoardHostHooks.OnRegisteredBoard(this, ref _mountBoardRef, MountOrigin);
            SyncMountColliderForOccupants();
            VanillaKitbash.ApplyMatteHullToThing(this);
        }

        public override void OnFinishedLoad()
        {
            base.OnFinishedLoad();
            if (IsCursor) return;
            EnsureBoardRefs();
            ActivateBoardCollider();
            BoardHostHooks.OnFinishedLoadBoard(this, ref _mountBoardRef, MountOrigin);
            SyncMountColliderForOccupants();
            RefreshTrayOccupantTransforms();
            VanillaKitbash.ApplyMatteHullToThing(this);
        }

        public override void OnChildEnterInventory(DynamicThing newChild)
        {
            base.OnChildEnterInventory(newChild);
            MsrWorkbench.ApplyTrayOccupantTransform(newChild);
        }

        private void RefreshTrayOccupantTransforms()
        {
            if (Slots == null) return;
            for (int i = 0; i < Slots.Count; i++)
            {
                DynamicThing occ = Slots[i]?.Get();
                if (occ != null)
                    MsrWorkbench.ApplyTrayOccupantTransform(occ);
            }
        }

        private void SyncMountColliderForOccupants()
        {
            if (MountSurfaceCollider == null) return;
            bool hasBlade = MountBoard != null && MountBoard.Structures != null && MountBoard.Structures.Count > 0;
            MountSurfaceCollider.enabled = !hasBlade;
        }

        private void ActivateBoardCollider()
        {
            if (MountSurfaceCollider != null)
            {
                MountSurfaceCollider.enabled = true;
                MountSurfaceCollider.isTrigger = false;
                Thing._colliderLookup[MountSurfaceCollider] = this;
            }
        }

        public override void OnDestroy()
        {
            BladeWorkbenchMountBoard board = MountBoard;
            if (board != null)
            {
                if (PlacementBoard.CursorBoard == board)
                    PlacementBoard.CursorBoard = null;
                if (InventoryManager.ConstructionCursor is MsrRackUnit cursorUnit && cursorUnit.Board == board)
                    cursorUnit.Board = null;
            }
            if (GameManager.GameState == GameState.Running)
                BoardHostHooks.OnDestroyedBoard(this, _mountBoardRef);
            base.OnDestroy();
        }

        public override ThingSaveData SerializeSave()
        {
            ThingSaveData save = new MsrWorkbenchSaveData();
            InitialiseSaveData(ref save);
            var data = (MsrWorkbenchSaveData)save;
            if (_mountBoardRef?.Board != null)
                data.MountBoard = BoardHostHooks.SerializeBoard(this, _mountBoardRef);
            return data;
        }

        public override void DeserializeSave(ThingSaveData savedData)
        {
            base.DeserializeSave(savedData);
            EnsureBoardRefs();
            if (savedData is MsrWorkbenchSaveData wbData && wbData.MountBoard != null)
                BoardHostHooks.DeserializeBoard(this, wbData.MountBoard, out _mountBoardRef, MountOrigin);
        }

        public override void SerializeOnJoin(RocketBinaryWriter writer)
        {
            base.SerializeOnJoin(writer);
            bool hasBoard = _mountBoardRef?.Board != null;
            writer.WriteBoolean(hasBoard);
            if (hasBoard)
                BoardHostHooks.SerializeBoardOnJoin(writer, this, _mountBoardRef.Board);
        }

        public override void DeserializeOnJoin(RocketBinaryReader reader)
        {
            base.DeserializeOnJoin(reader);
            EnsureBoardRefs();
            if (reader.ReadBoolean())
                BoardHostHooks.DeserializeBoardOnJoin(reader, this, out _mountBoardRef, MountOrigin);
        }

        private void EnsureBoardRefs()
        {
            if (MountOrigin == null)
                MountOrigin = transform.Find("BladeWorkbenchBoardOrigin");
            if (MountSurfaceCollider == null && MountOrigin != null)
                MountSurfaceCollider = MountOrigin.GetComponentInChildren<BoxCollider>(includeInactive: true);
        }
    }

    // =========================================================================
    // 2. BLADE WORKBENCH MOUNT BOARD (Single ESD Cradle for Twin-Node Compute Blades)
    // =========================================================================
    public sealed class BladeWorkbenchMountBoard : PlacementBoard, IMsrCustomMountBoard
    {
        public override float GridSize => RackSpecs.UnitPitch;

        public override IPlacementBoardStructure EquivalentStructure(Structure structure)
        {
            return structure is MsrRackUnit unit ? unit : null;
        }

        public CanConstructInfo ValidateMount(MsrRackUnit unit)
        {
            if (!(unit is MsrBladeAssemblyUnit))
                return CanConstructInfo.InvalidPlacement("Only Twin-Node Compute Blades (S1 / H2 / G1) mount on the Blade Workbench.");

            for (int i = 0; i < Structures.Count; i++)
            {
                if (Structures[i] != null &&
                    (!PlacementBoard.IsRelocating || Structures[i] != PlacementBoard.RelocatingStructure))
                {
                    return CanConstructInfo.InvalidPlacement("Blade Workbench already has a blade mounted.");
                }
            }
            return CanConstructInfo.ValidPlacement;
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

    // =========================================================================
    // 3. HARMONY HOOKS: BLADE WORKBENCH SNAPPING & ORIENTATION
    // =========================================================================
    [HarmonyPatch(typeof(PlacementBoard))]
    internal static class BladeWorkbenchBoardPatches
    {
        [HarmonyPatch(nameof(PlacementBoard.WorldToGrid))]
        [HarmonyPostfix]
        private static void WorldToGridPostfix(PlacementBoard __instance, ref Grid3 __result)
        {
            if (__instance is BladeWorkbenchMountBoard)
            {
                __result.x = 0;
                __result.y = 0;
                __result.z = 0;
            }
        }

        [HarmonyPatch(nameof(PlacementBoard.FindCursorBoard))]
        [HarmonyPostfix]
        private static void FindCursorBoardPostfix()
        {
            if (PlacementBoard.CursorBoard == null &&
                CursorManager.Instance != null &&
                (InventoryManager.ConstructionCursor == null || InventoryManager.ConstructionCursor is MsrBladeAssemblyUnit))
            {
                float dist = CursorManager.CursorHit.distance;
                if (dist > 0f && dist <= 2.8f &&
                    CursorManager.CursorThing is MsrBladeWorkbench wb &&
                    wb.MountBoard != null &&
                    wb.MountBoard.Origin != null &&
                    (wb.MountBoard.Structures == null || wb.MountBoard.Structures.Count == 0))
                {
                    PlacementBoard.CursorBoard = wb.MountBoard;
                    PlacementBoard.CursorGrid = new Grid3(0, 0, 0);
                }
            }
        }

        [HarmonyPatch(nameof(PlacementBoard.IndexToRotation))]
        [HarmonyPostfix]
        private static void IndexToRotationPostfix(PlacementBoard __instance, ref Quaternion __result)
        {
            if (__instance is BladeWorkbenchMountBoard && __instance.Origin != null)
                __result = __instance.OriginRotation;
        }

        [HarmonyPatch(nameof(PlacementBoard.RotationToIndex))]
        [HarmonyPostfix]
        private static void RotationToIndexPostfix(PlacementBoard __instance, ref int __result)
        {
            if (__instance is BladeWorkbenchMountBoard)
                __result = 0;
        }
    }
}
