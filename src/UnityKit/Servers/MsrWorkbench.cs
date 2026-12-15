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
    // 1. SERVER ASSEMBLY WORKBENCH (Passive 3x2 SmallGrid + LibConstruct + 14 Staging Slots)
    // =========================================================================
    public class MsrWorkbench : SmallGrid, IPlacementBoardHost, ISmartRotatable
    {
        public const int SlotIndexGpuFirst = 0;   // 0..3   (4x GPU Staging — Top/Rear)
        public const int SlotIndexRamFirst = 4;   // 4..11  (8x RAM Staging — Middle)
        public const int SlotIndexCpuFirst = 12;  // 12..13 (2x CPU Staging — Bottom/Front)
        public const int TotalStagingSlots = RackSpecs.WorkbenchTotalStagingSlots; // 14

        public static MsrComponentKind ExpectedKindForSlot(int slotIndex)
        {
            if (slotIndex >= SlotIndexGpuFirst && slotIndex < SlotIndexRamFirst) return MsrComponentKind.Gpu;
            if (slotIndex >= SlotIndexRamFirst && slotIndex < SlotIndexCpuFirst) return MsrComponentKind.Ram;
            if (slotIndex >= SlotIndexCpuFirst && slotIndex < TotalStagingSlots) return MsrComponentKind.Cpu;
            return MsrComponentKind.None;
        }

        public Transform MountOrigin;
        public BoxCollider MountSurfaceCollider;

        public SmartRotate.ConnectionType ConnectionType = SmartRotate.ConnectionType.FlatExhaustive;
        public int[] OpenEndsPermutation = new int[4] { 0, 1, 2, 3 };

        private BoardRef<WorkbenchMountBoard> _mountBoardRef;

        public WorkbenchMountBoard MountBoard => _mountBoardRef?.Board;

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
                return CanConstructInfo.InvalidPlacement("Remove the mounted server before deconstructing this workbench.");
            if (Slots != null)
            {
                for (int i = 0; i < Slots.Count; i++)
                {
                    if (Slots[i] != null && Slots[i].Get() != null)
                        return CanConstructInfo.InvalidPlacement("Remove all parts from the organizer tray before deconstructing this workbench.");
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
            // Hide the mount-surface collider while a Compute Server sits on the bench so the player can
            // freely click all 14 CPU/RAM/GPU motherboard slots inside the open lid!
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
            Debug.Log($"[ModularServerRack] MsrWorkbench registered MountBoard id={MountBoard?.ID}, collider={(MountSurfaceCollider != null ? MountSurfaceCollider.name : "null")}");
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
            ApplyTrayOccupantTransform(newChild);
        }

        private void RefreshTrayOccupantTransforms()
        {
            if (Slots == null) return;
            for (int i = 0; i < Slots.Count; i++)
            {
                DynamicThing occ = Slots[i]?.Get();
                if (occ != null)
                    ApplyTrayOccupantTransform(occ);
            }
        }

        /// <summary>
        /// Seats every component family cleanly on the rubber-lined Parts Tray floor without altering
        /// model origins (SSDs &amp; LAN/WAN modules have their origin at the center of their front faceplate
        /// for exact hot-swap bay alignment, whereas CPUs/RAM/GPUs sit on Y = 0 centered at Z = 0).
        /// </summary>
        internal static void ApplyTrayOccupantTransform(DynamicThing item)
        {
            if (!(item is MsrComponentItem comp)) return;

            switch (comp.Kind)
            {
                case MsrComponentKind.Drive:
                    // Lay the 62x164x250mm vertical SSD blade flat on its broad side, centered in the 376x214mm pocket
                    comp.ThingTransformLocalRotation = Quaternion.Euler(0f, 0f, -90f);
                    comp.ThingTransformLocalPosition = new Vector3(0f, 0.032f, -0.116f);
                    break;

                case MsrComponentKind.LanModule:
                case MsrComponentKind.WanModule:
                case MsrComponentKind.FirewallModule:
                    // Rest the 146x76x256mm horizontal network/firewall line-card flush on its underside, centered in the pocket
                    comp.ThingTransformLocalRotation = Quaternion.identity;
                    comp.ThingTransformLocalPosition = new Vector3(0f, 0.039f, -0.113f);
                    break;

                default:
                    // CPU, RAM, GPU already have bottom-center origins at (0, 0, 0) matching their ESD staging cradles
                    comp.ThingTransformLocalRotation = Quaternion.identity;
                    comp.ThingTransformLocalPosition = new Vector3(0f, 0.0005f, 0f);
                    break;
            }
        }

        private void SyncMountColliderForOccupants()
        {
            if (MountSurfaceCollider == null) return;
            bool hasServer = MountBoard != null && MountBoard.Structures != null && MountBoard.Structures.Count > 0;
            MountSurfaceCollider.enabled = !hasServer;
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
            WorkbenchMountBoard board = MountBoard;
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
                MountOrigin = transform.Find("WorkbenchBoardOrigin");
            if (MountSurfaceCollider == null && MountOrigin != null)
                MountSurfaceCollider = MountOrigin.GetComponentInChildren<BoxCollider>(includeInactive: true);
        }
    }

    // =========================================================================
    // 2. WORKBENCH MOUNT BOARD (Single Waist-Height Assembly Mount for Compute Servers)
    // =========================================================================
    public sealed class WorkbenchMountBoard : PlacementBoard, IMsrCustomMountBoard
    {
        public override float GridSize => RackSpecs.UnitPitch;

        public override IPlacementBoardStructure EquivalentStructure(Structure structure)
        {
            // Return any MsrRackUnit so Storage/Network/Blanking ghosts snap cleanly flat onto the ESD mat
            // in the bench's rotation instead of freezing in mid-air; ValidateMount rejects non-Compute units in red!
            return structure is MsrRackUnit unit ? unit : null;
        }

        public CanConstructInfo ValidateMount(MsrRackUnit unit)
        {
            if (unit is MsrBladeAssemblyUnit)
                return CanConstructInfo.InvalidPlacement("Use a Blade Assembly Workbench for Twin-Node Blades.");
            if (!(unit is MsrComputeServer))
                return CanConstructInfo.InvalidPlacement("Only 1U or 2U Compute Servers mount on this Workbench.");

            for (int i = 0; i < Structures.Count; i++)
            {
                if (Structures[i] != null &&
                    (!PlacementBoard.IsRelocating || Structures[i] != PlacementBoard.RelocatingStructure))
                {
                    return CanConstructInfo.InvalidPlacement("Workbench already has a server mounted.");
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
    // 3. HARMONY HOOKS: WORKBENCH SNAPPING & PORTABLE COMPUTE SERVER UNPACK
    // =========================================================================
    [HarmonyPatch(typeof(PlacementBoard))]
    internal static class WorkbenchBoardPatches
    {
        [HarmonyPatch(nameof(PlacementBoard.WorldToGrid))]
        [HarmonyPostfix]
        private static void WorldToGridPostfix(PlacementBoard __instance, ref Grid3 __result)
        {
            if (__instance is WorkbenchMountBoard)
            {
                __result.x = 0;
                __result.y = 0;
                __result.z = 0;
            }
        }

        // Aiming ANYWHERE on an empty MsrWorkbench (from any angle or rotation up to 2.8m away)
        // snaps the Compute Server cleanly onto WorkbenchMountBoard in the bench's orientation.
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
                    CursorManager.CursorThing is MsrWorkbench wb &&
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
            if (__instance is WorkbenchMountBoard && __instance.Origin != null)
                __result = __instance.OriginRotation;
        }

        [HarmonyPatch(nameof(PlacementBoard.RotationToIndex))]
        [HarmonyPostfix]
        private static void RotationToIndexPostfix(PlacementBoard __instance, ref int __result)
        {
            if (__instance is WorkbenchMountBoard)
                __result = 0;
        }

        private struct PortableUnpackState
        {
            public int[] ComponentHashes;
            public string CustomName;
            public string GroupName;
        }

        // Seamless Portable Compute Server unpack (installed hardware + Labeller CustomName + GroupName) on Rack or Workbench
        [HarmonyPatch(nameof(PlacementBoard.CreateBoardStructure))]
        [HarmonyPrefix]
        private static void CreateBoardStructurePrefix(CreateBoardStructureInstance create, out PortableUnpackState __state)
        {
            __state = default;
            if (create != null && create.Constructor is MsrPortableComputeServer portable)
            {
                if (portable.InstalledComponentHashes != null)
                    __state.ComponentHashes = (int[])portable.InstalledComponentHashes.Clone();
                if (DiegeticLabelKit.TryGetCustomLabel(portable, out string customName))
                    __state.CustomName = customName;
                __state.GroupName = Simulation.MsrServerGroups.SanitizeGroupName(portable.GroupName);
            }
        }

        [HarmonyPatch(nameof(PlacementBoard.CreateBoardStructure))]
        [HarmonyPostfix]
        private static void CreateBoardStructurePostfix(CreateBoardStructureInstance create, PortableUnpackState __state)
        {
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
