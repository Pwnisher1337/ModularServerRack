using System;
using System.Collections;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Inventory;
using Assets.Scripts.Networking;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Items;
using HarmonyLib;
using LibConstruct;
using ModularServerRack.Models;
using ModularServerRack.Simulation;
using ProcMeshKit;
using UnityEngine;

namespace ModularServerRack
{
    // =========================================================================
    // 1. 4U TWIN-NODE BLADE ENCLOSURE (SpanUnits = 4, 8 Front Hot-Swap Bays B1..B8)
    //    - Hologram snap-placement via lightweight BladeEnclosureBoard (same feel as Workbench!)
    //      while still storing seated blades inside native Stationeers Slots (zero nested Structures!)
    //    - Deliberate Screwdriver (0.65s hold) ejects a seated blade cleanly into your off-hand
    //      so accidental bare-hand clicks never pull live running blades!
    // =========================================================================
    public class MsrBladeChassis4U : MsrServerUnitBase, IMsrComputeHostContainer, IPlacementBoardHost
    {
        public const int BayCount = RackSpecs.BladeBayCount; // 8 (2 cols x 4 rows)

        public Transform BayBoardOrigin;
        public BoxCollider BaySurfaceCollider;

        private BoardRef<BladeEnclosureBoard> _bayBoardRef;
        public BladeEnclosureBoard BayBoard => _bayBoardRef?.Board;

        private bool _lastServersLit;
        private bool _lastRackThermalWarn;
        private bool _lastLocateUnitMode;
        private long _lastLocateUnitRefId;
        private bool _lastLocateBlink;
        private int _pendingInsertBayMask;

        public bool IsBayInsertPending(int bayIndex) =>
            bayIndex >= 0 && bayIndex < BayCount && (_pendingInsertBayMask & (1 << bayIndex)) != 0;

        internal void ScheduleLocalBladeInsert(MsrComputeBladeItem bladeItem, int bayIndex)
        {
            if (bladeItem == null || bayIndex < 0 || bayIndex >= BayCount)
                return;
            _pendingInsertBayMask |= 1 << bayIndex;
            StartCoroutine(CompleteLocalBladeInsertNextFrame(bladeItem, bayIndex));
        }

        private IEnumerator CompleteLocalBladeInsertNextFrame(MsrComputeBladeItem bladeItem, int bayIndex)
        {
            // Defer 1 frame so InventoryManager.WaitUntilDone finishes ActiveHand.Slot.Occupant.OnPrimaryUseEnd()
            // before MoveToSlot empties the player's active hand (avoiding a NullReferenceException at WaitUntilDone+0x2f5).
            yield return null;
            _pendingInsertBayMask &= ~(1 << bayIndex);

            if (IsBeingDestroyed || bladeItem == null || bladeItem.IsBeingDestroyed)
                yield break;
            if (Slots == null || bayIndex < 0 || bayIndex >= Slots.Count)
                yield break;

            Slot targetSlot = Slots[bayIndex];
            if (targetSlot == null || targetSlot.Get() != null)
                yield break;

            if (GameManager.RunSimulation)
                OnServer.MoveToSlot(bladeItem, targetSlot);

            if (InventoryManager.Instance != null && InventoryManager.ConstructionCursor is MsrBladeAssemblyUnit)
                InventoryManager.Instance.CancelPlacement();
        }

        public int SeatedHostCount
        {
            get
            {
                if (Slots == null) return 0;
                int count = 0;
                int max = Math.Min(Slots.Count, BayCount);
                for (int i = 0; i < max; i++)
                {
                    if (Slots[i]?.Get() is MsrComputeBladeItem b && !b.IsBeingDestroyed)
                        count++;
                }
                return count;
            }
        }

        /// <summary>
        /// Integrated 4-port midplane fabric switch: a populated 4U Blade Enclosure consumes 4 LAN ports
        /// regardless of whether 1 or 8 blades are seated; an empty enclosure (0 blades) consumes 0 ports.
        /// </summary>
        public int LanPortDemand => SeatedHostCount > 0 ? 4 : 0;

        public void CollectComputeHosts(List<IMsrComputeHost> dst)
        {
            if (dst == null || Slots == null) return;
            int max = Math.Min(Slots.Count, BayCount);
            for (int i = 0; i < max; i++)
            {
                if (Slots[i]?.Get() is MsrComputeBladeItem blade && !blade.IsBeingDestroyed)
                    dst.Add(blade);
            }
        }

        public MsrComputeBladeItem GetBladeInBay(int bayIndex)
        {
            if (Slots == null || bayIndex < 0 || bayIndex >= Slots.Count || bayIndex >= BayCount)
                return null;
            return Slots[bayIndex]?.Get() as MsrComputeBladeItem;
        }

        public void SetAllBladesGroupName(string rawGroup)
        {
            if (Slots == null) return;
            string clean = MsrServerGroups.SanitizeGroupName(rawGroup);
            int max = Math.Min(Slots.Count, BayCount);
            for (int i = 0; i < max; i++)
            {
                if (Slots[i]?.Get() is MsrComputeBladeItem blade && !blade.IsBeingDestroyed)
                    blade.SetHostGroupName(clean);
            }
        }

        // --- IPlacementBoardHost (Virtual 8-Bay Snap Board — never holds nested Structures!) ---
        public IEnumerable<PlacementBoard> GetPlacementBoards()
        {
            if (BayBoard != null) yield return BayBoard;
        }

        public IEnumerable<BoxCollider> CollidersForBoard(PlacementBoard board)
        {
            EnsureBayBoardRefs();
            if (BaySurfaceCollider != null)
                yield return BaySurfaceCollider;
        }

        public void OnBoardStructureRegistered(PlacementBoard board, IPlacementBoardStructure structure) { }
        public void OnBoardStructureDeregistered(PlacementBoard board, IPlacementBoardStructure structure) { }

        public override void OnMountedToBoard(PlacementBoard board)
        {
            base.OnMountedToBoard(board);
            if (IsCursor) return;
            EnsureBayBoardRefs();
            ActivateBayBoardCollider();
            LockBaySlotsForPlacementMode();
            if (_bayBoardRef?.Board == null && BayBoardOrigin != null)
                BoardHostHooks.OnRegisteredBoard(this, ref _bayBoardRef, BayBoardOrigin);
            if (BayBoard != null)
                BayBoard.Owner = this;
        }

        public override void OnFinishedLoad()
        {
            base.OnFinishedLoad();
            if (IsCursor) return;
            EnsureBayBoardRefs();
            ActivateBayBoardCollider();
            LockBaySlotsForPlacementMode();
            if (BayBoardOrigin != null)
            {
                if (_bayBoardRef?.Board == null)
                    BoardHostHooks.OnFinishedLoadBoard(this, ref _bayBoardRef, BayBoardOrigin);
                if (BayBoard != null)
                    BayBoard.Owner = this;
            }
            RefreshSeatedBladeTransforms();
            SyncRackLedState(_lastServersLit, _lastRackThermalWarn, _lastLocateUnitMode, _lastLocateUnitRefId, _lastLocateBlink);
        }

        public override void OnDestroy()
        {
            ReleaseBayBoard();
            base.OnDestroy();
        }

        public override void OnUnmountedFromBoard(PlacementBoard board)
        {
            if (Slots != null)
            {
                for (int i = 0; i < Slots.Count; i++)
                {
                    if (Slots[i]?.Get() is MsrComputeBladeItem blade)
                    {
                        MsrLocateBeacon.ClearIfUnitRemoved(blade.ReferenceId);
                        blade.SetStatusVisuals(powerLit: false, busyLit: false, warnLit: false);
                    }
                }
            }
            ReleaseBayBoard();
            base.OnUnmountedFromBoard(board);
        }

        private void ReleaseBayBoard()
        {
            BladeEnclosureBoard board = BayBoard;
            if (board != null)
            {
                if (PlacementBoard.CursorBoard == board)
                    PlacementBoard.CursorBoard = null;
                if (InventoryManager.ConstructionCursor is MsrRackUnit cursorUnit && cursorUnit.Board == board)
                    cursorUnit.Board = null;
            }
            if (GameManager.GameState == GameState.Running && _bayBoardRef != null)
            {
                BoardHostHooks.OnDestroyedBoard(this, _bayBoardRef);
                _bayBoardRef = null;
            }
        }

        private void EnsureBayBoardRefs()
        {
            if (BayBoardOrigin == null)
                BayBoardOrigin = transform.Find("BladeBayBoardOrigin");
            if (BaySurfaceCollider == null && BayBoardOrigin != null)
                BaySurfaceCollider = BayBoardOrigin.GetComponentInChildren<BoxCollider>(includeInactive: true);
        }

        private void ActivateBayBoardCollider()
        {
            if (BaySurfaceCollider != null)
            {
                BaySurfaceCollider.enabled = true;
                BaySurfaceCollider.isTrigger = false;
                Thing._colliderLookup[BaySurfaceCollider] = this;
            }
        }

        private void LockBaySlotsForPlacementMode()
        {
            if (Slots == null) return;
            int max = Math.Min(Slots.Count, BayCount);
            for (int i = 0; i < max; i++)
            {
                Slot s = Slots[i];
                if (s == null) continue;
                s.IsInteractable = false;
                s.HidesOccupant = false;
                s.OccupantAlwaysVisible = true;
                if (s.Collider != null) s.Collider.enabled = false;
            }
        }

        // --- Deliberate Screwdriver Eject (0.65s) + In-Place Blade Labeller + Clear Tool Reminders ---
        internal static bool IsScrewdriverTool(DynamicThing sourceItem)
        {
            if (sourceItem == null) return false;
            if (sourceItem is Screwdriver) return true;
            if (sourceItem is Tool tool)
            {
                if (tool.ReplacementOf is Screwdriver) return true;
                if (!string.IsNullOrEmpty(tool.PrefabName) &&
                    tool.PrefabName.IndexOf("Screwdriver", StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            }
            return false;
        }

        internal static bool IsWrenchTool(DynamicThing sourceItem)
        {
            if (sourceItem == null) return false;
            if (sourceItem is Wrench) return true;
            if (sourceItem is Tool tool)
            {
                if (tool.ReplacementOf is Wrench) return true;
                if (!string.IsNullOrEmpty(tool.PrefabName) &&
                    tool.PrefabName.IndexOf("Wrench", StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            }
            return false;
        }

        public int TryResolveAimedBay(Vector3 worldHitPoint)
        {
            EnsureBayBoardRefs();
            if (BayBoardOrigin == null) return -1;
            Vector3 lp = BayBoardOrigin.InverseTransformPoint(worldHitPoint);
            if (Mathf.Abs(lp.x) > 0.340f || lp.y < -0.194f || lp.y > 0.250f || lp.z < -0.10f || lp.z > 0.16f)
                return -1;
            return BladeEnclosureBoard.WorldPointToBayIndex(BayBoardOrigin, worldHitPoint);
        }

        public override PassiveTooltip GetPassiveTooltip(Collider collider)
        {
            if (CursorManager.CursorThing == this)
            {
                int aimedBay = TryResolveAimedBay(CursorManager.CursorHit.point);
                MsrComputeBladeItem aimedBlade = aimedBay >= 0 ? GetBladeInBay(aimedBay) : null;
                if (aimedBlade != null)
                {
                    bool rackOnline = IsHostedRackOnline();
                    bool isMaint = MsrHypervisorEngine.GetHostMaintenanceState(aimedBlade.ReferenceId) == MsrHostMaintenanceState.InMaintenance;
                    int liveVms = 0;
                    bool liveHazard = rackOnline && MsrHypervisorEngine.TryGetLivePullHazard(aimedBlade.ReferenceId, out liveVms, out _);
                    return new PassiveTooltip(true)
                    {
                        Title = $"Blade B{aimedBay + 1} — {aimedBlade.HostDisplayName}",
                        Extended = liveHazard
                            ? $"<color=#ffaa33>Hosting {liveVms} live VM(s) — Enter Maintenance Mode before ejecting with Screwdriver!</color>"
                            : (isMaint ? "In Maintenance Mode — Safe to eject with Screwdriver." : "Use a Screwdriver to eject this blade.")
                    };
                }
            }
            return base.GetPassiveTooltip(collider);
        }

        public override SelectionInstance GetSelection()
        {
            if (CursorManager.CursorThing == this)
            {
                EnsureBayBoardRefs();
                DynamicThing handItem = InventoryManager.ActiveHandSlot?.Get();
                if (BayBoardOrigin != null && handItem != null &&
                    (IsScrewdriverTool(handItem) || IsWrenchTool(handItem) || handItem is Labeller))
                {
                    int aimedBay = TryResolveAimedBay(CursorManager.CursorHit.point);
                    MsrComputeBladeItem aimedBlade = aimedBay >= 0 ? GetBladeInBay(aimedBay) : null;
                    if (aimedBlade != null)
                    {
                        Vec3 bp = RackSpecs.GetBladeBayLocalPos(aimedBay);
                        return new SelectionInstance
                        {
                            Position = BayBoardOrigin.position,
                            Rotation = BayBoardOrigin.rotation,
                            Bounds = new Bounds(
                                new Vector3(bp.X, bp.Y, 0.007f),
                                new Vector3(RackSpecs.BladeWidth + 0.004f, RackSpecs.BladeHeight + 0.004f, 0.044f)),
                            ParentThingRefernceId = aimedBlade.ReferenceId,
                            InteractableId = aimedBay
                        };
                    }
                }
            }
            return base.GetSelection();
        }

        public override DelayedActionInstance AttackWith(Attack attack, bool doAction = true)
        {
            if (UI.MsrLaptopBridge.TryHandleLaptopRackTap(this, attack, doAction, out DelayedActionInstance laptopAction))
                return laptopAction;

            int aimedBay = TryResolveAimedBay(attack.Position);
            MsrComputeBladeItem aimedBlade = aimedBay >= 0 ? GetBladeInBay(aimedBay) : null;

            // Aiming at an occupied bay with a Labeller renames that specific Blade in-place!
            // (Aiming at the lower PSU/control bar or an empty bay falls through and renames the 4U Enclosure.)
            if (aimedBlade != null &&
                DiegeticLabelKit.TryHandleLabellerAttack(aimedBlade, attack, doAction, out DelayedActionInstance bladeLabelAction))
            {
                return bladeLabelAction;
            }

            // Helpful tool reminder when trying to Wrench an occupied blade directly
            if (aimedBlade != null && IsWrenchTool(attack.SourceItem))
            {
                return new DelayedActionInstance
                {
                    Duration = 0f,
                    ActionMessage = "Eject Blade"
                }.Fail("Use a Screwdriver to eject blades from the enclosure.");
            }

            // Deliberate Screwdriver (0.65s hold) unlatches & ejects the targeted Blade straight into free off-hand!
            if (aimedBlade != null && IsScrewdriverTool(attack.SourceItem))
            {
                Tool tool = attack.SourceItem as Tool;
                float speed = Mathf.Clamp(tool != null ? tool.getToolSpeed() : 1f, 0.2f, 5f);
                bool rackOnline = IsHostedRackOnline();
                bool isMaint = MsrHypervisorEngine.GetHostMaintenanceState(aimedBlade.ReferenceId) == MsrHostMaintenanceState.InMaintenance;
                int liveVms = 0;
                bool liveHazard = rackOnline && MsrHypervisorEngine.TryGetLivePullHazard(aimedBlade.ReferenceId, out liveVms, out _);
                var action = new DelayedActionInstance
                {
                    Duration = (liveHazard ? 1.15f : 0.65f) / speed,
                    ActionMessage = liveHazard
                        ? $"<color=#ff5533>LIVE PULL ({liveVms} LIVE VM{(liveVms == 1 ? "" : "s")}) — Drain in Maintenance Mode first!</color>"
                        : (isMaint ? "Eject Drained Blade (Maintenance Safe)" : "Eject Blade")
                };

                if (tool != null && !tool.CanUseTool(ref action))
                    return action;

                if (!doAction)
                    return action.Succeed();

                if (tool != null && !tool.OnUseItem(0.5f, this))
                    return null;

                if (GameManager.RunSimulation)
                {
                    if (rackOnline && !isMaint)
                        MsrHypervisorEngine.NotifyRecklessHostPull(aimedBlade.ReferenceId, aimedBlade.HostDisplayName);
                    else
                        MsrHypervisorContext.MaintenanceHosts.Remove(aimedBlade.ReferenceId);

                    if (attack.OtherHand != null && attack.OtherHand.Get() == null)
                    {
                        OnServer.MoveToSlot(aimedBlade, attack.OtherHand);
                    }
                    else
                    {
                        Vec3 bp = RackSpecs.GetBladeBayLocalPos(aimedBay);
                        Vector3 ejectWorld = BayBoardOrigin != null
                            ? BayBoardOrigin.TransformPoint(new Vector3(bp.X, bp.Y, -0.34f))
                            : transform.position + transform.rotation * new Vector3(0f, 0.15f, -0.34f);
                        OnServer.MoveToWorld(aimedBlade, ejectWorld, transform.rotation, Vector3.zero, Vector3.zero);
                    }
                }

                return action.Succeed();
            }

            return base.AttackWith(attack, doAction);
        }

        public override void SyncRackLedState(
            bool serversLit, bool rackThermalWarn, bool locateUnitMode, long locateUnitRefId, bool locateBlink)
        {
            _lastServersLit = serversLit;
            _lastRackThermalWarn = rackThermalWarn;
            _lastLocateUnitMode = locateUnitMode;
            _lastLocateUnitRefId = locateUnitRefId;
            _lastLocateBlink = locateBlink;

            bool isLocatedEnclosure = locateUnitMode && locateUnitRefId == ReferenceId;
            if (isLocatedEnclosure)
            {
                SetLocateVisual(locateBlink);
            }
            else if (!serversLit)
            {
                SetStatusVisuals(powerLit: false, busyLit: false, warnLit: false);
            }
            else
            {
                byte encFlags = MsrHypervisorEngine.GetUnitLedFlags(ReferenceId);
                bool encBusy = (encFlags & MsrHypervisorEngine.LedFlagBusy) != 0;
                bool encMaint = (encFlags & MsrHypervisorEngine.LedFlagMaint) != 0;
                bool encWarn = (encFlags & MsrHypervisorEngine.LedFlagWarn) != 0 || encMaint || rackThermalWarn;
                SetStatusVisuals(powerLit: true, busyLit: encBusy, warnLit: encWarn);
            }

            if (Slots == null) return;
            int max = Math.Min(Slots.Count, BayCount);
            for (int i = 0; i < max; i++)
            {
                if (!(Slots[i]?.Get() is MsrComputeBladeItem blade) || blade.IsBeingDestroyed) continue;

                bool isLocatedBlade = isLocatedEnclosure || (locateUnitMode && locateUnitRefId == blade.ReferenceId);
                if (isLocatedBlade)
                {
                    blade.SetLocateVisual(locateBlink);
                }
                else if (!serversLit)
                {
                    blade.SetStatusVisuals(powerLit: false, busyLit: false, warnLit: false);
                }
                else
                {
                    byte bFlags = MsrHypervisorEngine.GetUnitLedFlags(blade.ReferenceId);
                    bool bBusy = (bFlags & MsrHypervisorEngine.LedFlagBusy) != 0;
                    bool bMaint = (bFlags & MsrHypervisorEngine.LedFlagMaint) != 0;
                    bool bWarn = (bFlags & MsrHypervisorEngine.LedFlagWarn) != 0 || bMaint || rackThermalWarn;
                    blade.SetStatusVisuals(powerLit: true, busyLit: bBusy, warnLit: bWarn);
                }
            }
        }

        public override void OnChildEnterInventory(DynamicThing newChild)
        {
            base.OnChildEnterInventory(newChild);
            if (newChild is MsrComputeBladeItem blade)
            {
                blade.ThingTransformLocalPosition = Vector3.zero;
                blade.ThingTransformLocalRotation = Quaternion.identity;
                blade.SetStatusVisuals(powerLit: _lastServersLit, busyLit: false, warnLit: _lastRackThermalWarn);
            }
            NotifyParentRackHardwareChanged();
        }

        public override void OnChildExitInventory(DynamicThing previousChild)
        {
            base.OnChildExitInventory(previousChild);
            if (previousChild is MsrComputeBladeItem blade)
            {
                MsrLocateBeacon.ClearIfUnitRemoved(blade.ReferenceId);
                blade.SetStatusVisuals(powerLit: false, busyLit: false, warnLit: false);
                if (GameManager.RunSimulation && !IsBeingDestroyed)
                    MsrHypervisorContext.MaintenanceHosts.Remove(blade.ReferenceId);
            }
            NotifyParentRackHardwareChanged();
        }

        protected override CanConstructInfo CanDeconstruct()
        {
            if (SeatedHostCount > 0)
                return CanConstructInfo.InvalidPlacement("Use a Screwdriver to eject all seated blades before removing this 4U Blade Enclosure.");
            return base.CanDeconstruct();
        }

        public override ThingSaveData SerializeSave()
        {
            ThingSaveData save = base.SerializeSave();
            if (save is MsrRackUnitSaveData data && _bayBoardRef?.Board != null)
                data.HostedBoard = BoardHostHooks.SerializeBoard(this, _bayBoardRef);
            return save;
        }

        public override void DeserializeSave(ThingSaveData savedData)
        {
            base.DeserializeSave(savedData);
            EnsureBayBoardRefs();
            if (savedData is MsrRackUnitSaveData data && data.HostedBoard != null && BayBoardOrigin != null)
            {
                BoardHostHooks.DeserializeBoard(this, data.HostedBoard, out _bayBoardRef, BayBoardOrigin);
                if (BayBoard != null) BayBoard.Owner = this;
            }
        }

        public override void SerializeOnJoin(RocketBinaryWriter writer)
        {
            base.SerializeOnJoin(writer);
            bool hasBoard = _bayBoardRef?.Board != null;
            writer.WriteBoolean(hasBoard);
            if (hasBoard)
                BoardHostHooks.SerializeBoardOnJoin(writer, this, _bayBoardRef.Board);
        }

        public override void DeserializeOnJoin(RocketBinaryReader reader)
        {
            base.DeserializeOnJoin(reader);
            EnsureBayBoardRefs();
            if (reader.ReadBoolean() && BayBoardOrigin != null)
            {
                BoardHostHooks.DeserializeBoardOnJoin(reader, this, out _bayBoardRef, BayBoardOrigin);
                if (BayBoard != null) BayBoard.Owner = this;
            }
        }

        private void RefreshSeatedBladeTransforms()
        {
            if (Slots == null) return;
            int max = Math.Min(Slots.Count, BayCount);
            for (int i = 0; i < max; i++)
            {
                if (Slots[i]?.Get() is MsrComputeBladeItem blade)
                {
                    blade.ThingTransformLocalPosition = Vector3.zero;
                    blade.ThingTransformLocalRotation = Quaternion.identity;
                }
            }
        }

        private void NotifyParentRackHardwareChanged()
        {
            if (Board is RackRailBoard rb && rb.Origin != null)
            {
                MsrRack12U rack = rb.Origin.GetComponentInParent<MsrRack12U>();
                rack?.NotifyHardwareChanged();
                rack?.MarkLedsDirty();
            }
        }
    }

    // =========================================================================
    // 1B. VIRTUAL 8-BAY BLADE ENCLOSURE PLACEMENT BOARD (Exact 2x4 Bay Snap!)
    //     Stores (col, row, 0) in Grid3 with GridToWorld/WorldToGrid Prefixes
    //     providing 0.000mm green/red hologram snapping across all 8 bays B1..B8
    //     while CreateBoardStructurePrefix redirects into native Slots[bayIdx].
    // =========================================================================
    public sealed class BladeEnclosureBoard : PlacementBoard, IMsrCustomMountBoard
    {
        public const float BoardGridSize = 0.25f; // Coarse cell grid (~6 cells total); exact bay transforms come from GridToWorldPrefix!

        public MsrBladeChassis4U Owner;

        public override float GridSize => BoardGridSize;

        public override IPlacementBoardStructure EquivalentStructure(Structure structure)
        {
            return structure is MsrBladeAssemblyUnit unit ? unit : null;
        }

        public static Grid3 BayIndexToGrid(int bayIndex)
        {
            bayIndex = Mathf.Clamp(bayIndex, 0, RackSpecs.BladeBayCount - 1);
            int col = bayIndex & 1;
            int row = bayIndex >> 1;
            return new Grid3(col, row, 0);
        }

        public static int WorldPointToBayIndex(Transform origin, Vector3 worldPos)
        {
            if (origin == null) return 0;
            Vector3 lp = origin.InverseTransformPoint(worldPos);
            int col = lp.x >= 0f ? 1 : 0;
            float rawRow = 1.5f - (lp.y - RackSpecs.BladeCageCenterY) / RackSpecs.BladeBayPitchY;
            int row = Mathf.Clamp(Mathf.RoundToInt(rawRow), 0, RackSpecs.BladeBayRows - 1);
            return (row << 1) | col;
        }

        public static int GridToBayIndex(Grid3 grid)
        {
            int col = Mathf.Clamp(grid.x, 0, RackSpecs.BladeBayCols - 1);
            int row = Mathf.Clamp(grid.y, 0, RackSpecs.BladeBayRows - 1);
            return (row << 1) | col;
        }

        public CanConstructInfo ValidateMount(MsrRackUnit unit)
        {
            if (!(unit is MsrBladeAssemblyUnit))
                return CanConstructInfo.InvalidPlacement("Only Twin-Node Compute Blades (S1 / H2 / G1) fit inside a 4U Blade Enclosure.");

            MsrBladeChassis4U enc = Owner ?? (Origin != null ? Origin.GetComponentInParent<MsrBladeChassis4U>() : null);
            if (enc == null || enc.IsBeingDestroyed)
                return CanConstructInfo.InvalidPlacement("4U Blade Enclosure unavailable.");

            int bayIdx = unit.IsCursor
                ? GridToBayIndex(PlacementBoard.CursorGrid)
                : WorldPointToBayIndex(Origin, unit.transform.position);

            if (enc.GetBladeInBay(bayIdx) != null || enc.IsBayInsertPending(bayIdx))
                return CanConstructInfo.InvalidPlacement($"Blade Bay B{bayIdx + 1} is already occupied (use a Screwdriver to eject).");

            if (unit.IsCursor)
                unit.Board = this;
            return CanConstructInfo.ValidPlacement;
        }
    }

    [HarmonyPatch(typeof(PlacementBoard))]
    internal static class BladeEnclosureBoardPatches
    {
        // IMPORTANT: Must be a Prefix (NOT Postfix)! LibConstruct's PlacementBoard.WorldToGrid mutates
        // its `world` argument in-place (`starg.s world` after subtracting OriginPosition), which would
        // corrupt `__0` in a Postfix and lock every aim point to a single corner bay!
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

        [HarmonyPatch(nameof(PlacementBoard.FindCursorBoard))]
        [HarmonyPostfix]
        private static void FindCursorBoardPostfix()
        {
            if (CursorManager.Instance == null)
                return;

            bool holdingBlade = InventoryManager.ConstructionCursor is MsrBladeAssemblyUnit ||
                                (InventoryManager.ConstructionCursor == null &&
                                 InventoryManager.ActiveHandSlot?.Get() is MsrComputeBladeItem);
            if (!holdingBlade)
                return;

            // LibConstruct falls back to IPlacementBoardStructure.Board (RackRailBoard!) whenever a raycast
            // hits the 4U enclosure's outer rails/frame or exceeds MaxCursorDistance. Override both null and
            // RackRailBoard so aiming anywhere on a 4U Blade Enclosure snaps cleanly to its aimed bay B1..B8!
            if (PlacementBoard.CursorBoard == null || PlacementBoard.CursorBoard is RackRailBoard)
            {
                float dist = CursorManager.CursorHit.distance;
                if (dist <= 0f || dist > 2.8f)
                    return;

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

        [HarmonyPatch(nameof(PlacementBoard.IndexToRotation))]
        [HarmonyPostfix]
        private static void IndexToRotationPostfix(PlacementBoard __instance, ref Quaternion __result)
        {
            if (__instance is BladeEnclosureBoard && __instance.Origin != null)
                __result = __instance.OriginRotation;
        }

        [HarmonyPatch(nameof(PlacementBoard.RotationToIndex))]
        [HarmonyPostfix]
        private static void RotationToIndexPostfix(PlacementBoard __instance, ref int __result)
        {
            if (__instance is BladeEnclosureBoard)
                __result = 0;
        }

        /// <summary>
        /// Intercepts LibConstruct placement onto a 4U Blade Enclosure bay and slides the exact carried
        /// MsrComputeBladeItem directly into native Stationeers Slots[bayIdx] (zero nested Structures!).
        /// </summary>
        [HarmonyPatch(nameof(PlacementBoard.CreateBoardStructure))]
        [HarmonyPrefix]
        [HarmonyPriority(Priority.First)]
        private static bool CreateBoardStructurePrefix(CreateBoardStructureInstance create)
        {
            if (create == null || !(create.Board is BladeEnclosureBoard encBoard))
                return true;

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
    }

    // =========================================================================
    // 2. HOT-SWAP COMPUTE BLADE ITEM (S1: 1C/8R · H2: 2C/16R · G1: 1C/4R/1G)
    //    Acts simultaneously as:
    //      - Carried/slotted DynamicThing inside BladeChassis4U bays (zero nested boards!)
    //      - MultiConstructor that snaps onto BOTH BladeWorkbench AND 4U Blade Enclosure bays
    //      - Live IMsrComputeHost directly participating in Hypervisor, Thermal, Groups & R&D!
    // =========================================================================
    public class MsrComputeBladeItem : MsrPortableComputeServer, IMsrComputeHost
    {
        public BladeModelKind BladeKind = BladeModelKind.Standard;
        public MsrDynamicLedGroup LedGroup;

        public override int CpuSlotCount => BladeKind == BladeModelKind.Heavy ? 2 : 1;
        public override int RamSlotCount => BladeKind == BladeModelKind.Heavy ? 16 : (BladeKind == BladeModelKind.Gpu ? 4 : 8);
        public override int GpuSlotCount => BladeKind == BladeModelKind.Gpu ? 1 : 0;
        public override int ComponentSlotCount => CpuSlotCount + RamSlotCount + GpuSlotCount;

        public override string DefaultServerLabel =>
            BladeKind == BladeModelKind.Heavy ? "Blade H2" :
            BladeKind == BladeModelKind.Gpu   ? "Blade G1" : "Blade S1";

        public string BladeTypeCode =>
            BladeKind == BladeModelKind.Heavy ? "H2" :
            BladeKind == BladeModelKind.Gpu   ? "G1" : "S1";

        public override int[] NormalizeHashes(int[] hashes) => NormalizeBladeHashes(hashes, ComponentSlotCount);

        public static int[] NormalizeBladeHashes(int[] hashes, int slotCount)
        {
            var normalized = new int[slotCount];
            if (hashes == null) return normalized;
            int copy = Math.Min(hashes.Length, slotCount);
            Array.Copy(hashes, normalized, copy);
            return normalized;
        }

        // IMsrComputeHost implementation (used while seated inside MsrBladeChassis4U)
        public long HostRefId => ReferenceId;

        public string HostDisplayName =>
            DiegeticLabelKit.TryGetCustomLabel(this, out string custom) ? custom : DefaultServerLabel;

        public string HostGroupName => GroupName;

        public void SetHostGroupName(string rawGroup)
        {
            GroupName = MsrServerGroups.SanitizeGroupName(rawGroup);
            MarkNetworkDirty();
        }

        public MsrUnitCapacity ComputeHostCapacity() => MsrHardwareSpecs.ComputeBladeCapacity(this);

        public void SetStatusVisuals(bool powerLit, bool busyLit, bool warnLit)
        {
            if (LedGroup == null)
                LedGroup = GetComponentInChildren<MsrDynamicLedGroup>(includeInactive: true);
            if (LedGroup == null) return;

            if (!powerLit)
                LedGroup.SetLit(false);
            else
                LedGroup.SetChannels(green: true, cyan: busyLit, amber: warnLit, red: false);
        }

        public void SetLocateVisual(bool blinkOn)
        {
            if (LedGroup == null)
                LedGroup = GetComponentInChildren<MsrDynamicLedGroup>(includeInactive: true);
            LedGroup?.SetChannels(green: blinkOn, cyan: blinkOn, amber: blinkOn, red: blinkOn);
        }

        public override void OnFinishedLoad()
        {
            base.OnFinishedLoad();
            if (ParentSlot?.Parent is MsrBladeChassis4U)
            {
                ThingTransformLocalPosition = Vector3.zero;
                ThingTransformLocalRotation = Quaternion.identity;
            }
            else
            {
                SetStatusVisuals(powerLit: false, busyLit: false, warnLit: false);
            }
        }
    }

    // =========================================================================
    // 3. OPEN-LID BLADE WORKBENCH ASSEMBLY UNIT (Only mounts on BladeWorkbenchMountBoard!)
    //    Exposes all 9 (S1), 18 (H2), or 6 (G1 + 90-deg flat GPU) clickable sockets.
    //    Using a Screwdriver packs cleanly back into the matching MsrComputeBladeItem!
    // =========================================================================
    public class MsrBladeAssemblyUnit : MsrComputeServer
    {
        public BladeModelKind BladeKind = BladeModelKind.Standard;

        public override int CpuSlotCount => BladeKind == BladeModelKind.Heavy ? 2 : 1;
        public override int RamSlotCount => BladeKind == BladeModelKind.Heavy ? 16 : (BladeKind == BladeModelKind.Gpu ? 4 : 8);
        public override int GpuSlotCount => BladeKind == BladeModelKind.Gpu ? 1 : 0;
        public override int ComponentSlotCount => CpuSlotCount + RamSlotCount + GpuSlotCount;
        public override float ChassisIdleWatts => 0f;

        public override string PortablePrefabName =>
            BladeKind == BladeModelKind.Heavy ? MsrPrefabNames.BladeHeavy :
            BladeKind == BladeModelKind.Gpu   ? MsrPrefabNames.BladeGpu : MsrPrefabNames.BladeStandard;

        public override string DefaultServerLabel =>
            BladeKind == BladeModelKind.Heavy ? "Blade H2" :
            BladeKind == BladeModelKind.Gpu   ? "Blade G1" : "Blade S1";

        protected override bool IsDeconstructTool(DynamicThing sourceItem) =>
            MsrBladeChassis4U.IsScrewdriverTool(sourceItem);

        protected override string GetPackActionMessage(bool hasParts) =>
            hasParts ? "Close & Pack Compute Blade" : "Remove Compute Blade";

        public override DelayedActionInstance AttackWith(Attack attack, bool doAction = true)
        {
            if (MsrBladeChassis4U.IsWrenchTool(attack.SourceItem))
            {
                return new DelayedActionInstance
                {
                    Duration = 0f,
                    ActionMessage = "Remove Blade"
                }.Fail("Use a Screwdriver to close & remove Compute Blades.");
            }
            return base.AttackWith(attack, doAction);
        }

        public override int[] NormalizeHashes(int[] hashes) =>
            MsrComputeBladeItem.NormalizeBladeHashes(hashes, ComponentSlotCount);

        protected override void ApplyBoardCellBounds()
        {
            float fullD = RackSpecs.BladeDepth + 0.03f;
            Bounds = new Bounds(
                new Vector3(0f, 0f, fullD * 0.5f - 0.02f),
                new Vector3(RackSpecs.BladeWidth, RackSpecs.BladeHeight, fullD));
        }

        public override void OnMountedToBoard(PlacementBoard board)
        {
            base.OnMountedToBoard(board);
            SetLidState(board is BladeWorkbenchMountBoard);
            RefreshFlatGpuOrientations();
        }

        public override void OnFinishedLoad()
        {
            base.OnFinishedLoad();
            if (!IsCursor)
            {
                SetLidState(Board is BladeWorkbenchMountBoard);
                RefreshFlatGpuOrientations();
            }
        }

        public override void OnChildEnterInventory(DynamicThing newChild)
        {
            base.OnChildEnterInventory(newChild);
            ApplyBladeOccupantTransform(newChild);
        }

        private void RefreshFlatGpuOrientations()
        {
            if (BladeKind != BladeModelKind.Gpu || Slots == null) return;
            for (int i = 0; i < Slots.Count; i++)
            {
                DynamicThing occ = Slots[i]?.Get();
                if (occ != null)
                    ApplyBladeOccupantTransform(occ);
            }
        }

        private void ApplyBladeOccupantTransform(DynamicThing item)
        {
            if (BladeKind != BladeModelKind.Gpu || !(item is MsrComponentItem comp)) return;
            if (comp.Kind == MsrComponentKind.Gpu)
            {
                // Rotate GPU +90 deg around Z so its enterprise shroud faces straight +Y up inside the horizontal PCIe riser!
                comp.ThingTransformLocalPosition = Vector3.zero;
                comp.ThingTransformLocalRotation = Quaternion.Euler(0f, 0f, ComputeBladeModel.GpuRiserRollDegrees);
            }
        }
    }
}
