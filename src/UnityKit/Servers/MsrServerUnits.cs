using System;
using System.Collections.Generic;
using System.Text;
using Assets.Scripts;
using Assets.Scripts.Networking;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Electrical;
using Assets.Scripts.Objects.Items;
using Assets.Scripts.Util;
using HarmonyLib;
using LibConstruct;
using Reagents;
using UnityEngine;

namespace ModularServerRack
{
    // =========================================================================
    // 1. BASE DATACENTER SERVER UNIT (Stackable 1-at-a-time Hardware Slot Switching)
    // =========================================================================
    public abstract class MsrServerUnitBase : MsrRackUnit
    {
        protected virtual bool IsComponentAllowedInSlot(MsrComponentItem comp, int slotIndex) => false;

        protected virtual void OnSingleComponentInstalled(MsrComponentItem spawned) { }

        /// <summary>
        /// Ergonomic 1-at-a-time stackable hardware slot interaction:
        ///   - Holding a stack (Qty &gt; 1) and clicking an empty slot installs 1 part and leaves Qty-1 in hand.
        ///   - Holding a matching stack and clicking an occupied slot pulls the 1 installed part into your hand stack
        ///     (never merging multiple parts into a single physical CPU/RAM/GPU/SSD/Network bay!).
        /// </summary>
        protected DelayedActionInstance HandleHardwareSlotSwitch(
            Interaction interaction, int slotIndex, DelayedActionInstance result, bool doAction, bool force)
        {
            if (Slots == null || slotIndex < 0 || slotIndex >= Slots.Count || interaction.SourceSlot == null)
                return base.HandleSwitch(interaction, slotIndex, result, doAction, force);

            Slot targetSlot = Slots[slotIndex];
            Slot sourceSlot = interaction.SourceSlot;
            if (targetSlot == null || (!force && (!targetSlot.IsInteractable || targetSlot.IsLocked)))
                return base.HandleSwitch(interaction, slotIndex, result, doAction, force);

            DynamicThing handThing = sourceSlot.Get();
            DynamicThing slotThing = targetSlot.Get();

            if (handThing == null)
                return base.HandleSwitch(interaction, slotIndex, result, doAction, force);

            if (!(handThing is MsrComponentItem handComp) || !IsComponentAllowedInSlot(handComp, slotIndex))
                return base.HandleSwitch(interaction, slotIndex, result, doAction, force);

            // Empty slot + multi-item stack in hand -> install exactly 1 part, keep remainder in hand!
            if (slotThing == null && handComp.Quantity > 1)
            {
                result.ActionMessage = $"Install 1x {handComp.DisplayName}";
                if (!doAction)
                    return result.Succeed();

                if (sourceSlot.Parent != null && sourceSlot.Parent.HasAuthority)
                    targetSlot.PlaySlotEnterUiSound();

                if (GameManager.RunSimulation)
                {
                    Thing prefab = Prefab.Find(handComp.PrefabHash);
                    if (prefab != null)
                    {
                        var spawned = OnServer.Create<MsrComponentItem>(prefab, targetSlot);
                        if (spawned != null)
                        {
                            if (handComp.Kind == MsrComponentKind.Drive)
                            {
                                spawned.SmartHealth01 = handComp.SmartHealth01;
                                spawned.UpdateDriveStackLimit();
                                spawned.SyncDriveHealthDirty(force: true);
                            }
                            spawned.SetQuantity(1);
                            handComp.Quantity--;
                            OnSingleComponentInstalled(spawned);
                        }
                    }
                }
                return result.Succeed();
            }

            // Occupied slot + matching stack in hand -> pull installed part cleanly into hand stack!
            if (slotThing is MsrComponentItem slotComp && handComp.CanStack(slotComp))
            {
                if (handComp.IsStackFull)
                    return result.Fail("Hand stack is full");

                result.ActionMessage = $"Remove {slotComp.DisplayName}";
                if (!doAction)
                    return result.Succeed();

                if (sourceSlot.Parent != null && sourceSlot.Parent.HasAuthority)
                    sourceSlot.PlaySlotEnterUiSound();

                if (GameManager.RunSimulation)
                {
                    int available = Math.Max(1, slotComp.Quantity);
                    int space = handComp.MaxQuantity - handComp.Quantity;
                    int move = Math.Min(available, space);
                    if (move > 0)
                    {
                        if (handComp.Kind == MsrComponentKind.Drive)
                        {
                            int total = Math.Max(1, handComp.Quantity + move);
                            handComp.SmartHealth01 = Mathf.Clamp01(
                                (handComp.SmartHealth01 * handComp.Quantity + slotComp.SmartHealth01 * move) / total);
                            handComp.UpdateDriveStackLimit();
                        }
                        handComp.AddQuantity(move);
                        if (handComp.Kind == MsrComponentKind.Drive)
                            handComp.SyncDriveHealthDirty(force: true);
                        if (move >= slotComp.Quantity)
                            OnServer.Destroy(slotComp);
                        else
                            slotComp.Quantity -= move;
                    }
                }
                return result.Succeed();
            }

            // Occupied slot + different multi-item stack in hand -> 1-click SSD hot-swap (ejects old SSD cleanly to inventory/world)
            // instead of forcing players to drop their stack; non-SSD sockets still block cramming stacks!
            if (slotThing != null && handComp.Quantity > 1)
            {
                if (this is MsrStorageServer &&
                    slotThing is MsrComponentItem slotDrive &&
                    slotDrive.Kind == MsrComponentKind.Drive &&
                    handComp.Kind == MsrComponentKind.Drive &&
                    !handComp.IsDriveFailed &&
                    !handComp.CanStack(slotDrive))
                {
                    result.ActionMessage = $"Swap 1x {handComp.DisplayName} for {slotDrive.DisplayName}";
                    if (!doAction)
                        return result.Succeed();

                    if (sourceSlot.Parent != null && sourceSlot.Parent.HasAuthority)
                        targetSlot.PlaySlotEnterUiSound();

                    if (GameManager.RunSimulation)
                    {
                        Slot freeDest = null;
                        if (sourceSlot.Parent is Assets.Scripts.Objects.Entities.Human human)
                        {
                            Slot offhand = human.LeftHandSlot == sourceSlot ? human.RightHandSlot : human.LeftHandSlot;
                            if (offhand != null && offhand.Get() == null && Slot.AllowMove(slotDrive, offhand))
                                freeDest = offhand;
                            if (freeDest == null)
                                freeDest = FindFirstFreeStorageSlot(human.BackpackSlot, slotDrive);
                            if (freeDest == null)
                                freeDest = FindFirstFreeStorageSlot(human.ToolbeltSlot, slotDrive);
                            if (freeDest == null)
                                freeDest = FindFirstFreeStorageSlot(human.UniformSlot, slotDrive);
                            if (freeDest == null)
                                freeDest = FindFirstFreeStorageSlot(human.SuitSlot, slotDrive);
                        }

                        if (freeDest != null)
                        {
                            OnServer.MoveToSlot(slotDrive, freeDest);
                        }
                        else
                        {
                            Vector3 dropPos = transform.position + transform.rotation * new Vector3(0f, 0.05f, -0.34f);
                            OnServer.MoveToWorld(slotDrive, dropPos, transform.rotation, Vector3.zero, Vector3.zero);
                        }

                        Thing prefab = Prefab.Find(handComp.PrefabHash);
                        if (prefab != null)
                        {
                            var spawned = OnServer.Create<MsrComponentItem>(prefab, targetSlot);
                            if (spawned != null)
                            {
                                spawned.SmartHealth01 = handComp.SmartHealth01;
                                spawned.UpdateDriveStackLimit();
                                spawned.SyncDriveHealthDirty(force: true);
                                spawned.SetQuantity(1);
                                handComp.Quantity--;
                                OnSingleComponentInstalled(spawned);
                            }
                        }
                    }
                    return result.Succeed();
                }
                return result.Fail("Remove installed part first or hold a single part to swap");
            }

            return base.HandleSwitch(interaction, slotIndex, result, doAction, force);
        }

        private static Slot FindFirstFreeStorageSlot(Slot wearSlot, DynamicThing item)
        {
            DynamicThing container = wearSlot?.Get();
            if (container?.Slots == null) return null;
            for (int i = 0; i < container.Slots.Count; i++)
            {
                Slot s = container.Slots[i];
                if (s != null && s.Get() == null && Slot.AllowMove(item, s))
                    return s;
            }
            return null;
        }
    }

    // =========================================================================
    // 2. 2U COMPUTE SERVER (Open-Lid on Workbench / Closed-Lid in Rack + 14 Slots!)
    // =========================================================================
    public class MsrComputeServer : MsrServerUnitBase, Simulation.IMsrComputeHost
    {
        public const int SlotIndexCpuFirst = 0;  // 0..1  (2 CPUs on 2U)
        public const int SlotIndexRamFirst = 2;  // 2..9  (8 RAM DIMMs on 2U)
        public const int SlotIndexGpuFirst = 10; // 10..13 (4 PCIe GPUs on 2U)
        public const int TotalComponentSlots = 14;

        public virtual int CpuSlotCount => 2;
        public virtual int RamSlotCount => 8;
        public virtual int GpuSlotCount => 4;
        public virtual int ComponentSlotCount => TotalComponentSlots;
        public virtual float ChassisIdleWatts => Simulation.MsrHardwareSpecs.ComputeChassisIdleWatts;
        public virtual string PortablePrefabName => MsrPrefabNames.PortableComputeServer;
        public virtual string DefaultServerLabel => "2U Compute Server";

        public int CpuSlotStart => 0;
        public int RamSlotStart => CpuSlotCount;
        public int GpuSlotStart => CpuSlotCount + RamSlotCount;

        private string _cachedRawCustomName;
        private string _cachedHostDisplayName;

        public long HostRefId => ReferenceId;
        public string HostDisplayName
        {
            get
            {
                string raw = CustomName;
                if (_cachedHostDisplayName != null && ReferenceEquals(raw, _cachedRawCustomName))
                    return _cachedHostDisplayName;
                _cachedRawCustomName = raw;
                _cachedHostDisplayName = DiegeticLabelKit.TryGetCustomLabel(this, out string custom)
                    ? custom
                    : DefaultServerLabel;
                return _cachedHostDisplayName;
            }
        }
        public string HostGroupName => GroupName;
        public void SetHostGroupName(string rawGroup) => SetGroupName(rawGroup);
        public Simulation.MsrUnitCapacity ComputeHostCapacity() => Simulation.MsrHardwareSpecs.ComputeUnitCapacity(this);

        public Mesh ClosedMesh;
        public Material[] ClosedMaterials;
        public Mesh OpenMesh;
        public Material[] OpenMaterials;

        public bool IsLidOpen { get; private set; }

        public override void OnMountedToBoard(PlacementBoard board)
        {
            base.OnMountedToBoard(board);
            SetLidState(board is WorkbenchMountBoard);
        }

        public override void OnFinishedLoad()
        {
            base.OnFinishedLoad();
            if (!IsCursor)
                SetLidState(Board is WorkbenchMountBoard);
        }

        public void SetLidState(bool open)
        {
            IsLidOpen = open;

            var mf = GetComponent<MeshFilter>();
            var mr = GetComponent<MeshRenderer>();
            if (mf != null && mr != null)
            {
                Material[] srcMats = null;
                if (open && OpenMesh != null)
                {
                    mf.sharedMesh = OpenMesh;
                    srcMats = OpenMaterials;
                }
                else if (!open && ClosedMesh != null)
                {
                    mf.sharedMesh = ClosedMesh;
                    srcMats = ClosedMaterials;
                }

                if (srcMats != null)
                {
                    // Critical: Stationeers Thing.Awake() replaces PaintableMaterial with GameManager.GetTextureArrayColorMaterial()
                    // and drives Spray Can colors via _DiffuseIndex MaterialPropertyBlock. Preserve the Texture2DArray paint
                    // material (native reflective for metallic spray paints, matte for standard paints) when swapping Open/Closed meshes.
                    Material texArrayMat = GameManager.GetTextureArrayColorMaterial();
                    Material paintMat = VanillaKitbash.GetPaintMaterial(texArrayMat != null ? texArrayMat : PaintableMaterial, CustomColor);
                    var mats = new Material[srcMats.Length];
                    int paintIdx = -1;
                    for (int i = 0; i < srcMats.Length; i++)
                    {
                        Material m = srcMats[i];
                        bool isPaintSlot = m != null && (m == PaintableMaterial || m == VanillaKitbash.PaintableMaterial || m.mainTexture is Texture2DArray);
                        if (isPaintSlot && paintMat != null)
                        {
                            mats[i] = paintMat;
                            if (paintIdx < 0) paintIdx = i;
                        }
                        else
                        {
                            mats[i] = m;
                        }
                    }
                    mr.sharedMaterials = mats;

                    // Keep Stationeers' _customMaterials MaterialIndex synced with the active Open/Closed submesh layout
                    if (paintIdx >= 0 && _customMaterials != null)
                    {
                        for (int c = 0; c < _customMaterials.Count; c++)
                        {
                            if (_customMaterials[c] != null && _customMaterials[c].ThingRenderer?.GetRenderer() == mr)
                                _customMaterials[c].MaterialIndex = paintIdx;
                        }
                    }
                }

                // Re-apply Spray Can tint + dead-matte powder-coat finish after swapping Open/Closed meshes
                if (CustomColor != null)
                    SetCustomColor(CustomColor.Index);
                else
                    VanillaKitbash.ApplyMatteHullToThing(this);
            }

            // Enable CPU/RAM/GPU slot triggers and show internal hardware only while open on the Workbench
            if (Slots != null)
            {
                for (int i = 0; i < Slots.Count; i++)
                {
                    Slot slot = Slots[i];
                    if (slot == null) continue;
                    slot.IsInteractable = open;
                    slot.HidesOccupant = !open;
                    slot.OccupantAlwaysVisible = open;
                    if (slot.Collider != null)
                        slot.Collider.enabled = open;
                    DynamicThing occ = slot.Get();
                    if (occ != null)
                        SetThingRenderersEnabled(occ, open);
                }
            }
        }

        private static void SetThingRenderersEnabled(Thing thing, bool enabled)
        {
            if (thing == null) return;
            Renderer[] rends = thing.GetComponentsInChildren<Renderer>(includeInactive: true);
            for (int r = 0; r < rends.Length; r++)
            {
                if (rends[r] != null) rends[r].enabled = enabled;
            }
        }

        public static MsrComponentKind ExpectedKindForSlot(int slotIndex)
        {
            if (slotIndex >= SlotIndexCpuFirst && slotIndex < SlotIndexRamFirst) return MsrComponentKind.Cpu;
            if (slotIndex >= SlotIndexRamFirst && slotIndex < SlotIndexGpuFirst) return MsrComponentKind.Ram;
            if (slotIndex >= SlotIndexGpuFirst && slotIndex < TotalComponentSlots) return MsrComponentKind.Gpu;
            return MsrComponentKind.None;
        }

        public virtual MsrComponentKind GetExpectedKindForSlot(int slotIndex)
        {
            if (slotIndex < 0 || slotIndex >= ComponentSlotCount) return MsrComponentKind.None;
            if (slotIndex < RamSlotStart) return MsrComponentKind.Cpu;
            if (slotIndex < GpuSlotStart) return MsrComponentKind.Ram;
            return MsrComponentKind.Gpu;
        }

        public virtual int[] NormalizeHashes(int[] hashes) => NormalizeComponentHashes(hashes);

        protected override bool IsComponentAllowedInSlot(MsrComponentItem comp, int slotIndex)
        {
            return IsLidOpen && comp != null && comp.Kind == GetExpectedKindForSlot(slotIndex);
        }

        public override void OnChildEnterInventory(DynamicThing newChild)
        {
            base.OnChildEnterInventory(newChild);
            SetThingRenderersEnabled(newChild, IsLidOpen);
            NotifyParentRackHardwareChanged();
        }

        public override void OnChildExitInventory(DynamicThing previousChild)
        {
            base.OnChildExitInventory(previousChild);
            SetThingRenderersEnabled(previousChild, true);
            NotifyParentRackHardwareChanged();
        }

        private void NotifyParentRackHardwareChanged()
        {
            InvalidateCapacityCache();
            if (Board is RackRailBoard rb && rb.Origin != null)
                rb.Origin.GetComponentInParent<MsrRack12U>()?.NotifyHardwareChanged();
        }

        public override DelayedActionInstance HandleSwitch(
            Interaction interaction, int slot, DelayedActionInstance result, bool doAction = true, bool force = false)
        {
            return HandleHardwareSlotSwitch(interaction, slot, result, doAction, force);
        }

        /// <summary>
        /// Safely upgrades legacy 7-slot saved portable server arrays (1 CPU, 4 RAM, 2 GPU)
        /// into the current 14-slot layout (2 CPU, 8 RAM, 4 GPU) without losing installed hardware.
        /// </summary>
        public static int[] NormalizeComponentHashes(int[] hashes)
        {
            var normalized = new int[TotalComponentSlots];
            if (hashes == null) return normalized;

            if (hashes.Length == 7)
            {
                normalized[SlotIndexCpuFirst] = hashes[0];
                for (int r = 0; r < 4; r++) normalized[SlotIndexRamFirst + r] = hashes[1 + r];
                for (int g = 0; g < 2; g++) normalized[SlotIndexGpuFirst + g] = hashes[5 + g];
                return normalized;
            }

            int copy = Math.Min(hashes.Length, TotalComponentSlots);
            Array.Copy(hashes, normalized, copy);
            return normalized;
        }

        public bool HasAnyInstalledComponents()
        {
            if (Slots == null) return false;
            int max = ComponentSlotCount;
            for (int i = 0; i < Slots.Count && i < max; i++)
            {
                if (Slots[i] != null && Slots[i].Get() != null)
                    return true;
            }
            return false;
        }

        public int[] SnapshotInstalledHashes()
        {
            int max = ComponentSlotCount;
            var hashes = new int[max];
            if (Slots == null) return hashes;
            for (int i = 0; i < Slots.Count && i < max; i++)
            {
                Thing occ = Slots[i]?.Get();
                hashes[i] = occ != null ? occ.PrefabHash : 0;
            }
            return hashes;
        }

        public void UnpackInstalledComponents(int[] hashes)
        {
            if (!GameManager.RunSimulation || hashes == null || Slots == null) return;
            int[] normalized = NormalizeHashes(hashes);
            for (int i = 0; i < normalized.Length && i < Slots.Count; i++)
            {
                int hash = normalized[i];
                if (hash == 0 || Slots[i] == null || Slots[i].Get() != null) continue;
                Thing prefab = Prefab.Find(hash);
                if (prefab != null)
                {
                    Item spawned = OnServer.Create<Item>(prefab, Slots[i]);
                    if (spawned != null && !IsLidOpen)
                        SetThingRenderersEnabled(spawned, false);
                }
            }
        }

        protected virtual bool IsDeconstructTool(DynamicThing sourceItem)
        {
            if (sourceItem == null) return false;
            // Honor Stationeers' native ToolUse.IsToolExit so EVERY wrench variant works
            // (basic Wrench, Powered Wrench, Heavy Wrench, MKII Wrench via Tool.ReplacementOf)!
            if (sourceItem is Item item && BuildStates != null && BuildStates.Count > 0 && BuildStates[0]?.Tool != null)
            {
                if (BuildStates[0].Tool.IsToolExit(item))
                    return true;
            }
            return string.Equals(sourceItem.PrefabName, "ItemWrench", StringComparison.Ordinal);
        }

        protected virtual string GetPackActionMessage(bool hasParts) =>
            hasParts ? "Pack Assembled Compute Server" : "Pack Compute Server";

        /// <summary>
        /// Deconstructing a Compute Server (with its BuildState exit tool: Wrench for 1U/2U Servers,
        /// Screwdriver for Compute Blades) that has installed CPU/RAM/GPU cleanly packs it into its
        /// portable carrier (preserving all installed parts, group, paint, and Labeller name, delivered
        /// straight to the player's free offhand if available!).
        /// </summary>
        public override DelayedActionInstance AttackWith(Attack attack, bool doAction = true)
        {
            if (UI.MsrLaptopBridge.TryHandleLaptopRackTap(this, attack, doAction, out DelayedActionInstance laptopAction))
                return laptopAction;

            if (DiegeticLabelKit.TryHandleLabellerAttack(this, attack, doAction, out DelayedActionInstance labelAction))
                return labelAction;

            bool hasParts = HasAnyInstalledComponents();
            bool hasName = DiegeticLabelKit.TryGetCustomLabel(this, out string customName);
            string savedGroup = Simulation.MsrServerGroups.SanitizeGroupName(GroupName);
            bool hasGroup = !string.IsNullOrEmpty(savedGroup);
            if (IsDeconstructTool(attack.SourceItem) && (hasParts || hasName || hasGroup))
            {
                Tool tool = attack.SourceItem as Tool;
                float speed = Mathf.Clamp(tool != null ? tool.getToolSpeed() : 1f, 0.2f, 5f);

                var action = new DelayedActionInstance
                {
                    Duration = 0.65f / speed,
                    ActionMessage = GetPackActionMessage(hasParts)
                };

                if (tool != null && !tool.IsOperable)
                    return action.Fail("Tool is inoperable");

                if (!doAction)
                    return action.Succeed();

                if (tool != null && BuildStates != null && BuildStates.Count > 0 && BuildStates[0]?.Tool != null)
                {
                    if (!tool.OnUseItem(BuildStates[0].Tool.ExitQuantity, this))
                        return null;
                }

                if (GameManager.RunSimulation)
                {
                    bool rackOnline = IsHostedRackOnline();
                    bool isMaint = Simulation.MsrHypervisorEngine.GetHostMaintenanceState(ReferenceId) ==
                                   Simulation.MsrHostMaintenanceState.InMaintenance;
                    if (rackOnline && !isMaint)
                        Simulation.MsrHypervisorEngine.NotifyRecklessHostPull(ReferenceId, DisplayName);
                    else
                        Simulation.MsrHypervisorContext.MaintenanceHosts.Remove(ReferenceId);

                    int[] snapshot = SnapshotInstalledHashes();
                    int colorIdx = CustomColor != null ? CustomColor.Index : 0;
                    Vector3 spawnPos = transform.position + transform.rotation * new Vector3(0f, 0.08f, -0.32f);
                    Quaternion spawnRot = transform.rotation;

                    // Destroy loose slotted components cleanly (they are now packed inside the Portable Server!)
                    for (int i = 0; i < Slots.Count; i++)
                    {
                        Thing occ = Slots[i]?.Get();
                        if (occ != null)
                            OnServer.Destroy(occ);
                    }

                    Thing portablePrefab = Prefab.Find(PortablePrefabName);
                    if (portablePrefab != null)
                    {
                        var portable = OnServer.Create<MsrPortableComputeServer>(portablePrefab, spawnPos, spawnRot);
                        if (portable != null)
                        {
                            portable.InstalledComponentHashes = snapshot;
                            portable.GroupName = savedGroup;
                            portable.MarkNetworkDirty();
                            if (colorIdx >= 0) OnServer.SetCustomColor(portable, colorIdx);
                            if (hasName) Thing.RenameThing(portable.ReferenceId, customName);
                            if (attack.OtherHand != null && attack.OtherHand.Get() == null)
                                OnServer.MoveToSlot(portable, attack.OtherHand);
                            Debug.Log($"[ModularServerRack] Packed {DefaultServerLabel} '{(hasName ? customName : "default")}'{portable.BuildSummarySuffix()} into {PortablePrefabName}.");
                        }
                    }

                    OnServer.Destroy(this);
                }

                return action.Succeed();
            }

            return base.AttackWith(attack, doAction);
        }
    }

    // =========================================================================
    // 2B. 1U COMPACT COMPUTE SERVER (Open-Lid on Workbench / Closed in Rack + 5 Slots: 1 CPU, 4 RAM)
    // =========================================================================
    public class MsrComputeServer1U : MsrComputeServer
    {
        public const int Slot1UCpuFirst = 0;   // 0    (1 CPU)
        public const int Slot1URamFirst = 1;   // 1..4 (4 RAM DIMMs)
        public const int Total1UComponentSlots = 5;

        public override int CpuSlotCount => 1;
        public override int RamSlotCount => 4;
        public override int GpuSlotCount => 0;
        public override int ComponentSlotCount => Total1UComponentSlots;
        public override float ChassisIdleWatts => Simulation.MsrHardwareSpecs.Compute1UChassisIdleWatts;
        public override string PortablePrefabName => MsrPrefabNames.PortableComputeServer1U;
        public override string DefaultServerLabel => "1U Compute Server";

        public override int[] NormalizeHashes(int[] hashes) => Normalize1UHashes(hashes);

        public static int[] Normalize1UHashes(int[] hashes)
        {
            var normalized = new int[Total1UComponentSlots];
            if (hashes == null) return normalized;
            int copy = Math.Min(hashes.Length, Total1UComponentSlots);
            Array.Copy(hashes, normalized, copy);
            return normalized;
        }
    }

    // =========================================================================
    // 3. 2U ALL-FLASH STORAGE SERVER (8 Vertical Front-Facing Hot-Swap SSD Bays!)
    // =========================================================================
    public class MsrStorageServer : MsrServerUnitBase, Simulation.IMsrStorageHost
    {
        public const int DriveBayCount = Models.RackSpecs.StorageDriveBayCount; // 8
        internal Simulation.MsrStorageUnitArrayMirror ArrayMirror;
        internal uint BayStateRevision = 1;
        private readonly long[] _lastBayDriveRefIds = new long[DriveBayCount];
        private readonly bool[] _lastBayWasHealthy = new bool[DriveBayCount];
        private bool _isPowerLit;
        private bool _isBusyLit;
        private bool _isWarnLit;
        private bool _isLocateActive;
        private bool _isLocateBlink;
        private string _cachedRawCustomName;
        private string _cachedHostDisplayName;

        internal bool HasActiveRebuild =>
            ArrayMirror.HasInitializedState &&
            (ArrayMirror.RebuildingBayIndex >= 0 ||
             ArrayMirror.RebuildingBayIndex == Simulation.MsrStorageArrayState.ParityInitRebuildIndex ||
             ArrayMirror.RebuildingBayIndex == Simulation.MsrStorageArrayState.VdevFormatInitIndex);

        public long HostRefId => ReferenceId;
        public string HostDisplayName
        {
            get
            {
                string raw = CustomName;
                if (_cachedHostDisplayName != null && ReferenceEquals(raw, _cachedRawCustomName))
                    return _cachedHostDisplayName;
                _cachedRawCustomName = raw;
                _cachedHostDisplayName = DiegeticLabelKit.TryGetCustomLabel(this, out string custom)
                    ? custom
                    : "2U Storage Server";
                return _cachedHostDisplayName;
            }
        }
        public string HostGroupName => GroupName;
        public void SetHostGroupName(string rawGroup) => SetGroupName(rawGroup);
        public Simulation.MsrUnitCapacity ComputeHostCapacity() => Simulation.MsrHardwareSpecs.ComputeUnitCapacity(this);

        public bool HasSeatedDriveFault
        {
            get
            {
                if (Slots == null) return false;
                for (int i = 0; i < Slots.Count; i++)
                {
                    if (Slots[i]?.Get() is MsrComponentItem drive &&
                        drive.Kind == MsrComponentKind.Drive &&
                        drive.DriveHealthState != MsrDriveHealthState.Healthy)
                        return true;
                }
                return false;
            }
        }

        public override void SetStatusVisuals(bool powerLit, bool busyLit, bool warnLit)
        {
            _isPowerLit = powerLit;
            _isBusyLit = busyLit;
            _isWarnLit = warnLit;
            _isLocateActive = false;
            _isLocateBlink = false;
            bool effectiveWarn = warnLit || (powerLit && HasSeatedDriveFault);
            base.SetStatusVisuals(powerLit, busyLit, effectiveWarn);
            SyncInstalledDriveLeds(powerLit, locateOverride: false);
        }

        public override void SetLocateVisual(bool blinkOn)
        {
            _isLocateActive = true;
            _isLocateBlink = blinkOn;
            base.SetLocateVisual(blinkOn);
            SyncInstalledDriveLeds(blinkOn, locateOverride: true);
        }

        public override void OnFinishedLoad()
        {
            base.OnFinishedLoad();
            if (!IsCursor)
            {
                SnapshotBayOccupants();
                SyncInstalledDriveLeds(_isPowerLit, locateOverride: false);
            }
        }

        public override void OnDestroy()
        {
            if (GameManager.GameState == Assets.Scripts.GridSystem.GameState.Running && ReferenceId != 0L)
            {
                Simulation.MsrStorageArrayService.OnStorageServerDestroyed(this);
                Simulation.MsrHypervisorContext.StorageArraysByRefId.Remove(ReferenceId);
                Simulation.MsrHypervisorContext.StorageServerLoadByRefId.Remove(ReferenceId);
                Simulation.MsrHypervisorContext.StorageServerByRefId.Remove(ReferenceId);
                Simulation.MsrHypervisorContext.MaintenanceHosts.Remove(ReferenceId);
                Simulation.MsrHypervisorContext.RdEvacuatedStorageRefIds.Remove(ReferenceId);
                Simulation.MsrHypervisorContext.SanFullArraysActive.Remove(ReferenceId);
            }
            base.OnDestroy();
        }

        private void SnapshotBayOccupants()
        {
            BayStateRevision++;
            if (Slots == null) return;
            int count = Math.Min(Slots.Count, DriveBayCount);
            for (int i = 0; i < count; i++)
            {
                if (Slots[i]?.Get() is MsrComponentItem drive && drive.Kind == MsrComponentKind.Drive)
                {
                    _lastBayDriveRefIds[i] = drive.ReferenceId;
                    _lastBayWasHealthy[i] = !drive.IsDriveFailed;
                }
                else
                {
                    _lastBayDriveRefIds[i] = 0L;
                    _lastBayWasHealthy[i] = false;
                }
            }
        }

        private int FindBayIndexByThing(DynamicThing thing)
        {
            if (thing == null) return -1;
            if (Slots != null)
            {
                int count = Math.Min(Slots.Count, DriveBayCount);
                for (int i = 0; i < count; i++)
                {
                    if (Slots[i]?.Get() == thing)
                        return i;
                }
            }
            long rid = thing.ReferenceId;
            if (rid != 0L)
            {
                for (int i = 0; i < DriveBayCount; i++)
                {
                    if (_lastBayDriveRefIds[i] == rid)
                        return i;
                }
            }
            return -1;
        }

        private Simulation.MsrBayRole GetBayRoleForLed(int bayIdx, MsrComponentItem drive)
        {
            Simulation.MsrStorageUnitArrayMirror m = ArrayMirror;
            if (!m.HasInitializedState)
                return drive.IsDriveFailed ? Simulation.MsrBayRole.Failed : Simulation.MsrBayRole.Data;
            byte bit = (byte)(1 << bayIdx);
            if ((m.EvictedFailedBayMask & bit) != 0)
                return Simulation.MsrBayRole.EvictedFailed;
            if (drive.IsDriveFailed)
                return Simulation.MsrBayRole.Failed;
            if (m.Mode == Simulation.MsrRaidMode.Jbod)
                return m.RebuildingBayIndex == Simulation.MsrStorageArrayState.VdevFormatInitIndex
                    ? Simulation.MsrBayRole.Rebuilding
                    : Simulation.MsrBayRole.Data;
            if (bayIdx == m.SpareBayIndex)
                return Simulation.MsrBayRole.HotSpare;
            if (bayIdx == m.RebuildingBayIndex)
                return Simulation.MsrBayRole.Rebuilding;
            if ((m.RebuildingBayIndex == Simulation.MsrStorageArrayState.ParityInitRebuildIndex ||
                 m.RebuildingBayIndex == Simulation.MsrStorageArrayState.VdevFormatInitIndex) &&
                IsBayInMirrorMembers(in m, bayIdx))
                return Simulation.MsrBayRole.Rebuilding;
            if (!IsBayInMirrorMembers(in m, bayIdx))
                return Simulation.MsrBayRole.Unassigned;
            return Simulation.MsrBayRole.Data;
        }

        private static bool IsBayInMirrorMembers(in Simulation.MsrStorageUnitArrayMirror m, int bayIdx)
        {
            int n = m.MemberCount > DriveBayCount ? DriveBayCount : m.MemberCount;
            for (int i = 0; i < n; i++)
            {
                if (Simulation.MsrStorageArrayMath.UnpackSignedNibble(m.PackedLogicalBays, i) == bayIdx)
                    return true;
            }
            return false;
        }

        internal void TickRebuildBayLeds(bool blinkOn)
        {
            if (_isLocateActive || Slots == null || !ArrayMirror.HasInitializedState) return;
            int rebBay = ArrayMirror.RebuildingBayIndex;
            if (rebBay == Simulation.MsrStorageArrayState.ParityInitRebuildIndex ||
                rebBay == Simulation.MsrStorageArrayState.VdevFormatInitIndex)
            {
                int count = Math.Min(Slots.Count, DriveBayCount);
                for (int b = 0; b < count; b++)
                {
                    if ((ArrayMirror.EvictedFailedBayMask & (1 << b)) != 0 || b == ArrayMirror.SpareBayIndex) continue;
                    if (ArrayMirror.Mode != Simulation.MsrRaidMode.Jbod && !IsBayInMirrorMembers(in ArrayMirror, b)) continue;
                    if (Slots[b]?.Get() is MsrComponentItem drv && drv.Kind == MsrComponentKind.Drive && !drv.IsDriveFailed)
                        drv.SetDriveLedState(_isPowerLit, locateOverride: false, Simulation.MsrBayRole.Rebuilding, blinkOn);
                }
                return;
            }
            if (rebBay < 0 || rebBay >= DriveBayCount || rebBay >= Slots.Count) return;
            if (Slots[rebBay]?.Get() is MsrComponentItem drive && drive.Kind == MsrComponentKind.Drive)
                drive.SetDriveLedState(_isPowerLit, locateOverride: false, Simulation.MsrBayRole.Rebuilding, blinkOn);
        }

        public override void OnChildEnterInventory(DynamicThing newChild)
        {
            base.OnChildEnterInventory(newChild);
            if (newChild is MsrComponentItem drive)
            {
                int bayIdx = FindBayIndexByThing(drive);
                if (bayIdx >= 0 && bayIdx < DriveBayCount)
                {
                    _lastBayDriveRefIds[bayIdx] = drive.ReferenceId;
                    _lastBayWasHealthy[bayIdx] = !drive.IsDriveFailed;
                }
                Simulation.MsrBayRole role = bayIdx >= 0 ? GetBayRoleForLed(bayIdx, drive) : Simulation.MsrBayRole.Data;
                drive.SetDriveLedState(_isPowerLit, locateOverride: false, role, MsrRack12U.CurrentRebuildBlinkOn);
            }
            NotifyParentRackHardwareChanged();
        }

        public override void OnChildExitInventory(DynamicThing previousChild)
        {
            base.OnChildExitInventory(previousChild);
            if (previousChild is MsrComponentItem drive)
            {
                int bayIdx = FindBayIndexByThing(drive);
                bool wasHealthy = !drive.IsDriveFailed;
                if (bayIdx >= 0 && bayIdx < DriveBayCount)
                {
                    wasHealthy = !drive.IsDriveFailed;
                    _lastBayDriveRefIds[bayIdx] = 0L;
                    _lastBayWasHealthy[bayIdx] = false;
                }
                drive.SetDriveLedState(false, locateOverride: false, Simulation.MsrBayRole.Empty, true);
                if (bayIdx >= 0 && GameManager.RunSimulation && !IsCursor && !IsBeingDestroyed && GameManager.GameState == Assets.Scripts.GridSystem.GameState.Running)
                    Simulation.MsrStorageArrayService.OnPhysicalDriveRemoved(this, bayIdx, wasHealthy);
            }
            NotifyParentRackHardwareChanged();
        }

        internal void NotifyParentRackHardwareChanged()
        {
            BayStateRevision++;
            InvalidateCapacityCache();
            if (Board is RackRailBoard rb && rb.Origin != null)
                rb.Origin.GetComponentInParent<MsrRack12U>()?.NotifyHardwareChanged();
        }

        internal void RefreshDriveFaultVisuals(bool rackOnline)
        {
            if (!_isLocateActive)
                SetStatusVisuals(rackOnline, _isBusyLit, _isWarnLit);
            else
                _isPowerLit = rackOnline;
            NotifyParentRackHardwareChanged();
        }

        internal void OnDriveHealthSyncedFromNetwork(MsrComponentItem drive)
        {
            if (_isLocateActive)
                drive?.SetDriveLedState(_isLocateBlink, locateOverride: true);
            else
                SetStatusVisuals(_isPowerLit, _isBusyLit, _isWarnLit);
            NotifyParentRackHardwareChanged();
        }

        protected override bool IsComponentAllowedInSlot(MsrComponentItem comp, int slotIndex)
        {
            return comp != null && comp.Kind == MsrComponentKind.Drive && !comp.IsDriveFailed;
        }

        protected override void OnSingleComponentInstalled(MsrComponentItem spawned)
        {
            if (spawned != null)
            {
                int bayIdx = FindBayIndexByThing(spawned);
                if (bayIdx >= 0 && bayIdx < DriveBayCount)
                {
                    _lastBayDriveRefIds[bayIdx] = spawned.ReferenceId;
                    _lastBayWasHealthy[bayIdx] = !spawned.IsDriveFailed;
                }
                Simulation.MsrBayRole role = bayIdx >= 0 ? GetBayRoleForLed(bayIdx, spawned) : Simulation.MsrBayRole.Data;
                spawned.SetDriveLedState(_isPowerLit, locateOverride: false, role, MsrRack12U.CurrentRebuildBlinkOn);
            }
            NotifyParentRackHardwareChanged();
        }

        public override DelayedActionInstance AttackWith(Attack attack, bool doAction = true)
        {
            DelayedActionInstance res = base.AttackWith(attack, doAction);
            if (!doAction && res != null && !res.IsDisabled && attack.SourceItem != null &&
                string.Equals(attack.SourceItem.PrefabName, "ItemWrench", StringComparison.Ordinal) &&
                Simulation.MsrStorageArrayService.TryGetStorageDismantleHazard(this, out int liveContracts))
            {
                res.ActionMessage = $"DISMANTLE LIVE SAN ({liveContracts} ZVOL{(liveContracts == 1 ? "" : "s")} — CONTRACT BREACH!)";
                res.AppendStateMessage("Drain in Storage Console first or all hosted contracts fail immediately!");
            }
            return res;
        }

        public override DelayedActionInstance HandleSwitch(
            Interaction interaction, int slot, DelayedActionInstance result, bool doAction = true, bool force = false)
        {
            if (interaction.SourceSlot?.Get() is MsrComponentItem heldComp && heldComp.IsDriveFailed)
                return result.Fail("SSD Failed (0% SMART) — Recycle to reclaim alloys");

            DelayedActionInstance res = HandleHardwareSlotSwitch(interaction, slot, result, doAction, force);
            if (!doAction && res != null && !res.IsDisabled && Slots != null && slot >= 0 && slot < Slots.Count &&
                Slots[slot]?.Get() is MsrComponentItem occDrive && occDrive.Kind == MsrComponentKind.Drive &&
                Simulation.MsrStorageArrayService.TryGetSsdPullDataLossHazard(this, slot, out int affectedContracts, out bool anyImmediateBreach))
            {
                res.ActionMessage = anyImmediateBreach
                    ? $"PULL SSD — DESTROYS {affectedContracts} ZVOL{(affectedContracts == 1 ? "" : "s")} (BREACH!)"
                    : $"PULL SSD — EXCEEDS VDEV PARITY ({affectedContracts} ZVOL{(affectedContracts == 1 ? "" : "s")})!";
                res.AppendStateMessage(anyImmediateBreach
                    ? "Drain shelf first! Pulling this SSD causes immediate contract breach."
                    : "Drain shelf first! Pulling this SSD causes data loss, fines, and WAN Resync.");
            }
            return res;
        }

        protected override CanConstructInfo CanDeconstruct()
        {
            if (Slots != null)
            {
                for (int i = 0; i < Slots.Count; i++)
                {
                    if (Slots[i] != null && Slots[i].Get() != null)
                        return CanConstructInfo.InvalidPlacement("Remove all installed SSDs before removing this storage server.");
                }
            }
            return base.CanDeconstruct();
        }

        private void SyncInstalledDriveLeds(bool lit, bool locateOverride)
        {
            if (Slots == null) return;
            bool blinkOn = MsrRack12U.CurrentRebuildBlinkOn;
            int count = Math.Min(Slots.Count, DriveBayCount);
            for (int i = 0; i < count; i++)
            {
                if (Slots[i]?.Get() is MsrComponentItem drive)
                {
                    _lastBayDriveRefIds[i] = drive.ReferenceId;
                    _lastBayWasHealthy[i] = !drive.IsDriveFailed;
                    Simulation.MsrBayRole role = GetBayRoleForLed(i, drive);
                    drive.SetDriveLedState(lit, locateOverride, role, blinkOn);
                }
                else
                {
                    _lastBayDriveRefIds[i] = 0L;
                    _lastBayWasHealthy[i] = false;
                }
            }
        }
    }

    // =========================================================================
    // 4. 1U MODULAR NETWORK CHASSIS (4 Universal Front Hot-Swap Module Bays!)
    // =========================================================================
    public class MsrNetworkChassis : MsrServerUnitBase
    {
        public const int ModuleBayCount = Models.RackSpecs.NetworkModuleBayCount; // 4
        private bool _isPowerLit;

        public override void SetStatusVisuals(bool powerLit, bool busyLit, bool warnLit)
        {
            _isPowerLit = powerLit;
            base.SetStatusVisuals(powerLit, busyLit, warnLit);
            SyncInstalledModuleLeds(powerLit, locateOverride: false);
        }

        public override void SetLocateVisual(bool blinkOn)
        {
            base.SetLocateVisual(blinkOn);
            SyncInstalledModuleLeds(blinkOn, locateOverride: true);
        }

        public override void OnFinishedLoad()
        {
            base.OnFinishedLoad();
            if (!IsCursor)
                SyncInstalledModuleLeds(_isPowerLit, locateOverride: false);
        }

        public override void OnChildEnterInventory(DynamicThing newChild)
        {
            base.OnChildEnterInventory(newChild);
            if (newChild is MsrFirewallModuleItem fw)
                TryAssignDefaultFirewallIdForSite(fw);
            if (newChild is MsrComponentItem mod)
                ApplyModuleLedState(mod, _isPowerLit, locateOverride: false);
            NotifyParentRackHardwareChanged();
        }

        private void TryAssignDefaultFirewallIdForSite(MsrFirewallModuleItem fw)
        {
            if (fw == null || fw.IsCursor || fw.IsBeingDestroyed) return;
            if (GameManager.GameState != Assets.Scripts.GridSystem.GameState.Running) return;
            if (Simulation.MsrHypervisorContext.WorldLoadGraceRemainingSec > 0f) return;
            if (fw.AuthEpoch != 1 || fw.HasPin) return;
            if (!string.Equals(fw.MgmtNetworkId, MsrFirewallModuleItem.DefaultNetworkId, StringComparison.OrdinalIgnoreCase))
                return;

            MsrRack12U rack = Board is RackRailBoard rb && rb.Origin != null
                ? rb.Origin.GetComponentInParent<MsrRack12U>()
                : null;
            if (rack == null || rack.IsCursor || rack.IsBeingDestroyed) return;

            long scopeId = Simulation.MsrHypervisorContext.GetNetworkScopeId(rack.DataCableNetwork, rack);
            Simulation.MsrSiteNetworkConfig siteCfg = Simulation.MsrHypervisorContext.EnsureSiteIdentity(scopeId);
            if (siteCfg != null && siteCfg.SiteNumber > 0)
                fw.MgmtNetworkId = Simulation.MsrSiteNetworkConfig.FormatDefaultNetworkCode(siteCfg.SiteNumber);
        }

        public override void OnChildExitInventory(DynamicThing previousChild)
        {
            base.OnChildExitInventory(previousChild);
            if (previousChild is MsrComponentItem mod)
                mod.SetPowerVisual(false);
            NotifyParentRackHardwareChanged();
        }

        private void NotifyParentRackHardwareChanged()
        {
            InvalidateCapacityCache();
            if (Board is RackRailBoard rb && rb.Origin != null)
                rb.Origin.GetComponentInParent<MsrRack12U>()?.NotifyHardwareChanged();
        }

        protected override bool IsComponentAllowedInSlot(MsrComponentItem comp, int slotIndex)
        {
            return comp != null && (comp.Kind == MsrComponentKind.LanModule ||
                                    comp.Kind == MsrComponentKind.WanModule ||
                                    comp.Kind == MsrComponentKind.FirewallModule);
        }

        protected override void OnSingleComponentInstalled(MsrComponentItem spawned)
        {
            if (spawned != null)
                ApplyModuleLedState(spawned, _isPowerLit, locateOverride: false);
            NotifyParentRackHardwareChanged();
        }

        public override DelayedActionInstance HandleSwitch(
            Interaction interaction, int slot, DelayedActionInstance result, bool doAction = true, bool force = false)
        {
            return HandleHardwareSlotSwitch(interaction, slot, result, doAction, force);
        }

        protected override CanConstructInfo CanDeconstruct()
        {
            if (Slots != null)
            {
                for (int i = 0; i < Slots.Count; i++)
                {
                    if (Slots[i] != null && Slots[i].Get() != null)
                        return CanConstructInfo.InvalidPlacement("Remove all installed network modules before removing this network chassis.");
                }
            }
            return base.CanDeconstruct();
        }

        private void SyncInstalledModuleLeds(bool lit, bool locateOverride)
        {
            if (Slots == null) return;
            for (int i = 0; i < Slots.Count; i++)
            {
                if (Slots[i]?.Get() is MsrComponentItem mod)
                    ApplyModuleLedState(mod, lit, locateOverride);
            }
        }

        private static void ApplyModuleLedState(MsrComponentItem mod, bool lit, bool locateOverride)
        {
            if (mod == null) return;
            if (!locateOverride && mod is MsrFirewallModuleItem fw)
            {
                if (fw.LedGroup == null)
                    fw.LedGroup = fw.GetComponentInChildren<MsrDynamicLedGroup>(includeInactive: true);
                if (fw.LedGroup != null)
                {
                    if (!lit) fw.LedGroup.SetLit(false);
                    else fw.LedGroup.SetChannels(green: true, cyan: false, amber: fw.HasPin, red: false);
                }
                return;
            }
            mod.SetPowerVisual(lit);
        }
    }

    public enum MsrDriveHealthState : byte
    {
        Healthy   = 0,
        SmartWarn = 1,
        Failed    = 2
    }

    // =========================================================================
    // 5. HANDHELD STACKABLE COMPONENT ITEMS (CPU / RAM / GPU / SSD / LAN / WAN — T1..T4)
    // =========================================================================
    public class MsrComponentItem : Stackable, IMsrCustomDisplayNameThing
    {
        public const float SmartWarnThreshold = 0.15f;
        public const int DriveHealthyMaxQuantity = 16;

        public MsrComponentKind Kind;
        public int Tier = 1;
        public MsrDynamicLedGroup LedGroup;
        public float SmartHealth01 = 1.0f;

        private byte _lastSyncedHealthPct = 100;
        private MsrDriveHealthState _lastLedHealthState = MsrDriveHealthState.Healthy;

        public int SmartHealthPct
        {
            get
            {
                if (SmartHealth01 <= 0f) return 0;
                if (SmartHealth01 >= 1f) return 100;
                int pct = Mathf.FloorToInt(SmartHealth01 * 100f + 1e-4f);
                return SmartHealth01 < SmartWarnThreshold
                    ? Mathf.Clamp(pct, 1, 14)
                    : Mathf.Clamp(pct, 15, 99);
            }
        }

        public bool IsDriveFailed => Kind == MsrComponentKind.Drive && SmartHealth01 <= 0f;
        public bool IsDriveSmartWarn => Kind == MsrComponentKind.Drive && SmartHealth01 > 0f && SmartHealth01 < SmartWarnThreshold;
        public MsrDriveHealthState DriveHealthState => IsDriveFailed
            ? MsrDriveHealthState.Failed
            : (IsDriveSmartWarn ? MsrDriveHealthState.SmartWarn : MsrDriveHealthState.Healthy);

        public static float ComputeDriveWearFactor(long referenceId)
        {
            return Simulation.MsrStorageArrayMath.ComputeDriveWearFactor(referenceId);
        }

        public void UpdateDriveStackLimit()
        {
            if (Kind != MsrComponentKind.Drive) return;
            MaxQuantity = (DriveHealthState == MsrDriveHealthState.Healthy || Quantity > 1)
                ? DriveHealthyMaxQuantity
                : 1;
        }

        public void SyncDriveHealthDirty(bool force = false)
        {
            if (Kind != MsrComponentKind.Drive) return;
            byte pct = (byte)SmartHealthPct;
            if (force || pct != _lastSyncedHealthPct)
            {
                _lastSyncedHealthPct = pct;
                if (NetworkManager.IsServer)
                    NetworkUpdateFlags |= 1024;
            }
        }

        public void ApplySyncedDriveHealthPct(byte pct)
        {
            if (Kind != MsrComponentKind.Drive) return;
            int clamped = Math.Min((int)pct, 100);
            SmartHealth01 = clamped / 100f;
            _lastSyncedHealthPct = (byte)clamped;
            _lastLedHealthState = DriveHealthState;
            UpdateDriveStackLimit();
            if (ParentSlot?.Parent is MsrStorageServer storage)
                storage.OnDriveHealthSyncedFromNetwork(this);
            else
                SetDriveLedState(lit: false, locateOverride: false);
        }

        public void OnSmartHealthUpdated(bool rackOnline, MsrStorageServer parentStorage)
        {
            if (Kind != MsrComponentKind.Drive) return;
            if (parentStorage != null)
                parentStorage.BayStateRevision++;
            MsrDriveHealthState state = DriveHealthState;
            UpdateDriveStackLimit();
            SyncDriveHealthDirty();
            if (state != _lastLedHealthState)
            {
                _lastLedHealthState = state;
                if (parentStorage != null)
                    parentStorage.RefreshDriveFaultVisuals(rackOnline);
                else
                    SetDriveLedState(rackOnline, locateOverride: false);
            }
        }

        public override bool CanStack(IMergeable targetStack)
        {
            if (!base.CanStack(targetStack)) return false;
            if (Kind != MsrComponentKind.Drive) return true;
            if (DriveHealthState != MsrDriveHealthState.Healthy) return false;
            return targetStack is MsrComponentItem other && other.DriveHealthState == MsrDriveHealthState.Healthy;
        }

        public override void Merge(IMergeable mergeable)
        {
            if (!CanStack(mergeable)) return;
            base.Merge(mergeable);
        }

        protected override void OnSplitStack(Stackable newStack)
        {
            base.OnSplitStack(newStack);
            if (Kind == MsrComponentKind.Drive && newStack is MsrComponentItem newDrive)
            {
                newDrive.SmartHealth01 = SmartHealth01;
                newDrive.UpdateDriveStackLimit();
                newDrive.SyncDriveHealthDirty(force: true);
            }
        }

        protected override void OnMergeStack(Stackable oldStack, float delta)
        {
            base.OnMergeStack(oldStack, delta);
            int merged = Mathf.RoundToInt(delta);
            if (Kind == MsrComponentKind.Drive && merged > 0 && oldStack is MsrComponentItem other)
            {
                int total = Math.Max(1, Quantity + merged);
                SmartHealth01 = Mathf.Clamp01((SmartHealth01 * Quantity + other.SmartHealth01 * merged) / total);
                UpdateDriveStackLimit();
                SyncDriveHealthDirty(force: true);
            }
        }

        protected override void InitialiseSaveData(ref ThingSaveData savedData)
        {
            base.InitialiseSaveData(ref savedData);
            if (savedData is MsrComponentSaveData csd)
                csd.SmartHealth01 = SmartHealth01;
        }

        public override ThingSaveData SerializeSave()
        {
            if (Kind != MsrComponentKind.Drive || SmartHealth01 >= 1.0f)
                return base.SerializeSave();
            ThingSaveData savedData = new MsrComponentSaveData();
            InitialiseSaveData(ref savedData);
            return savedData;
        }

        public override void DeserializeSave(ThingSaveData saveData)
        {
            base.DeserializeSave(saveData);
            if (saveData is MsrComponentSaveData csd)
                SmartHealth01 = Mathf.Clamp01(csd.SmartHealth01);
            else if (Kind == MsrComponentKind.Drive)
                SmartHealth01 = 1.0f;
            if (Kind == MsrComponentKind.Drive)
            {
                UpdateDriveStackLimit();
                _lastSyncedHealthPct = (byte)SmartHealthPct;
                _lastLedHealthState = DriveHealthState;
            }
        }

        public override void BuildUpdate(RocketBinaryWriter writer, ushort networkUpdateType)
        {
            base.BuildUpdate(writer, networkUpdateType);
            if (Kind == MsrComponentKind.Drive && Thing.IsNetworkUpdateRequired(1024u, networkUpdateType))
                writer.WriteByte((byte)SmartHealthPct);
        }

        public override void ProcessUpdate(RocketBinaryReader reader, ushort networkUpdateType)
        {
            base.ProcessUpdate(reader, networkUpdateType);
            if (Kind == MsrComponentKind.Drive && Thing.IsNetworkUpdateRequired(1024u, networkUpdateType))
                ApplySyncedDriveHealthPct(reader.ReadByte());
        }

        public override void SerializeOnJoin(RocketBinaryWriter writer)
        {
            base.SerializeOnJoin(writer);
            if (Kind == MsrComponentKind.Drive)
                writer.WriteByte((byte)SmartHealthPct);
        }

        public override void DeserializeOnJoin(RocketBinaryReader reader)
        {
            base.DeserializeOnJoin(reader);
            if (Kind == MsrComponentKind.Drive)
                ApplySyncedDriveHealthPct(reader.ReadByte());
        }

        public string FormatDisplayName(string localizedBaseName)
        {
            string rootName = DiegeticLabelKit.TryGetCustomLabel(this, out string custom)
                ? custom
                : localizedBaseName;
            if (Kind != MsrComponentKind.Drive || IsCursor)
                return rootName;

            int pct = SmartHealthPct;
            if (pct >= 100)
                return rootName;
            if (pct <= 0)
                return $"{rootName} [FAILED — Recycle]";
            if (IsDriveSmartWarn)
                return $"{rootName} [SMART {pct}% WARN]";
            return $"{rootName} [SMART {pct}%]";
        }

        public override string GetStationpediaCategoryKey() => MsrRack12U.StationpediaCategoryKey;
        public override string GetStationpediaCategory() => MsrRack12U.ResolveStationpediaCategory();

        public override bool CanCacheRenderer(Renderer selectedRenderer)
        {
            if (selectedRenderer != null && selectedRenderer.gameObject.name == "DynamicLeds")
                return false;
            return base.CanCacheRenderer(selectedRenderer);
        }

        public void SetDriveLedState(
            bool lit,
            bool locateOverride,
            Simulation.MsrBayRole bayRole = Simulation.MsrBayRole.Data,
            bool rebuildBlinkOn = true)
        {
            if (LedGroup == null)
                LedGroup = GetComponentInChildren<MsrDynamicLedGroup>(includeInactive: true);
            if (LedGroup == null) return;
            if (!lit)
            {
                LedGroup.SetChannels(green: false, cyan: false, amber: false, red: false);
                return;
            }
            if (locateOverride)
            {
                LedGroup.SetChannels(green: false, cyan: true, amber: true, red: true);
                return;
            }

            if (bayRole == Simulation.MsrBayRole.EvictedFailed || bayRole == Simulation.MsrBayRole.Failed || DriveHealthState == MsrDriveHealthState.Failed)
            {
                LedGroup.SetChannels(green: false, cyan: false, amber: false, red: true);
                return;
            }
            if (bayRole == Simulation.MsrBayRole.HotSpare || bayRole == Simulation.MsrBayRole.Unassigned)
            {
                LedGroup.SetChannels(green: false, cyan: false, amber: false, red: false);
                return;
            }
            if (bayRole == Simulation.MsrBayRole.Rebuilding)
            {
                LedGroup.SetChannels(green: false, cyan: rebuildBlinkOn, amber: false, red: false);
                return;
            }

            switch (DriveHealthState)
            {
                case MsrDriveHealthState.SmartWarn:
                    LedGroup.SetChannels(green: false, cyan: false, amber: true, red: false);
                    break;
                default:
                    LedGroup.SetChannels(green: false, cyan: true, amber: false, red: false);
                    break;
            }
        }

        public void SetPowerVisual(bool lit)
        {
            if (Kind == MsrComponentKind.Drive)
            {
                SetDriveLedState(lit, locateOverride: false);
                return;
            }
            if (LedGroup == null)
                LedGroup = GetComponentInChildren<MsrDynamicLedGroup>(includeInactive: true);
            LedGroup?.SetLit(lit);
        }
    }

    // =========================================================================
    // 5B. HOT-SWAP FIREWALL & MANAGEMENT MODULE (Network ID + PIN + 35m Wireless)
    // =========================================================================
    public class MsrFirewallModuleItem : MsrComponentItem
    {
        public const string DefaultNetworkId = "MSR-NET";
        public static readonly HashSet<MsrFirewallModuleItem> ActiveModules = new HashSet<MsrFirewallModuleItem>();

        public string MgmtNetworkId = DefaultNetworkId;
        public string AccessPin = string.Empty; // Empty = open network; 1..8 chars = PIN-protected
        public bool WirelessEnabled = true;
        public bool HideNetworkId = false;
        public int AuthEpoch = 1;

        public bool HasPin => !string.IsNullOrEmpty(AccessPin);

        public override void Awake()
        {
            base.Awake();
            if (!IsCursor)
                ActiveModules.Add(this);
        }

        public override void OnFinishedLoad()
        {
            base.OnFinishedLoad();
            if (!IsCursor)
                ActiveModules.Add(this);
        }

        public override void OnDestroy()
        {
            ActiveModules.Remove(this);
            base.OnDestroy();
        }

        public override bool CanStack(IMergeable targetStack) => false;

        public MsrRack12U GetParentRack()
        {
            if (ParentSlot?.Parent is MsrNetworkChassis net &&
                net.Board is RackRailBoard railBoard &&
                railBoard.Origin != null)
            {
                return railBoard.Origin.GetComponentInParent<MsrRack12U>();
            }
            return null;
        }

        public bool IsSeatedInOnlineRack(out MsrRack12U rack)
        {
            rack = GetParentRack();
            return rack != null && !rack.IsBeingDestroyed && rack.IsEffectivelyPowered;
        }

        public static string SanitizeNetworkId(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return DefaultNetworkId;
            var sb = new StringBuilder(24);
            string trimmed = raw.Trim();
            for (int i = 0; i < trimmed.Length && sb.Length < 24; i++)
            {
                char c = trimmed[i];
                if (char.IsLetterOrDigit(c) || c == '-' || c == '_' || c == '.' || c == ' ')
                    sb.Append(c);
            }
            string cleaned = sb.ToString().Trim();
            return string.IsNullOrEmpty(cleaned) ? DefaultNetworkId : cleaned;
        }

        public static string SanitizePin(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            var sb = new StringBuilder(8);
            string trimmed = raw.Trim();
            for (int i = 0; i < trimmed.Length && sb.Length < 8; i++)
            {
                char c = trimmed[i];
                if (!char.IsControl(c) && c != '|' && c != '\n' && c != '\r' && c != '=')
                    sb.Append(c);
            }
            return sb.ToString();
        }

        public bool VerifyPin(string pin)
        {
            if (!HasPin) return true;
            return string.Equals(AccessPin, pin ?? string.Empty, StringComparison.Ordinal);
        }

        public bool VerifyCredential(string savedPin, int savedEpoch)
        {
            if (!HasPin) return true;
            return savedEpoch == AuthEpoch && string.Equals(AccessPin, savedPin ?? string.Empty, StringComparison.Ordinal);
        }

        /// <summary>
        /// Epoch that results from applying this change. The sender computes it once and transmits the absolute value:
        /// a multiplayer client runs each MotherboardCommand twice (locally + server echo), so ApplyConfig must be idempotent.
        /// </summary>
        public int NextAuthEpoch(string networkId, string accessPin, bool forceRevoke)
        {
            bool credentialChanged = !string.Equals(AccessPin, SanitizePin(accessPin), StringComparison.Ordinal) ||
                                     !string.Equals(MgmtNetworkId, SanitizeNetworkId(networkId), StringComparison.Ordinal);
            return forceRevoke || credentialChanged ? AuthEpoch + 1 : AuthEpoch;
        }

        public void ApplyConfig(string networkId, string accessPin, bool wirelessEnabled, bool hideNetworkId, int authEpoch)
        {
            string cleanId = SanitizeNetworkId(networkId);
            string cleanPin = SanitizePin(accessPin);
            MgmtNetworkId = cleanId;
            AccessPin = cleanPin;
            WirelessEnabled = wirelessEnabled;
            HideNetworkId = hideNetworkId;
            AuthEpoch = Math.Max(AuthEpoch, authEpoch); // never moves backwards, safe to apply repeatedly
        }

        public override ThingSaveData SerializeSave()
        {
            ThingSaveData save = new MsrFirewallModuleSaveData();
            InitialiseSaveData(ref save);
            var data = (MsrFirewallModuleSaveData)save;
            data.NetworkId = MgmtNetworkId;
            data.AccessPin = AccessPin;
            data.WirelessEnabled = WirelessEnabled;
            data.HideNetworkId = HideNetworkId;
            data.AuthEpoch = AuthEpoch;
            return data;
        }

        public override void DeserializeSave(ThingSaveData savedData)
        {
            base.DeserializeSave(savedData);
            if (savedData is MsrFirewallModuleSaveData fwData)
            {
                MgmtNetworkId = SanitizeNetworkId(fwData.NetworkId);
                AccessPin = SanitizePin(fwData.AccessPin);
                WirelessEnabled = fwData.WirelessEnabled;
                HideNetworkId = fwData.HideNetworkId;
                AuthEpoch = Math.Max(1, fwData.AuthEpoch);
            }
        }

        public override void SerializeOnJoin(RocketBinaryWriter writer)
        {
            base.SerializeOnJoin(writer);
            writer.WriteString(MgmtNetworkId ?? DefaultNetworkId);
            writer.WriteString(AccessPin ?? string.Empty);
            writer.WriteBoolean(WirelessEnabled);
            writer.WriteBoolean(HideNetworkId);
            writer.WriteInt32(AuthEpoch);
        }

        public override void DeserializeOnJoin(RocketBinaryReader reader)
        {
            base.DeserializeOnJoin(reader);
            MgmtNetworkId = SanitizeNetworkId(reader.ReadString());
            AccessPin = SanitizePin(reader.ReadString());
            WirelessEnabled = reader.ReadBoolean();
            HideNetworkId = reader.ReadBoolean();
            AuthEpoch = Math.Max(1, reader.ReadInt32());
        }
    }

    // =========================================================================
    // 6. DEDICATED KIT (2U COMPUTE SERVER) — ALSO CARRIES INSTALLED CPU/RAM/GPU!
    // =========================================================================
    public class MsrPortableComputeServer : MultiConstructor, IMsrCustomDisplayNameThing
    {
        private const ushort NetFlagPortablePayload = 512;

        public virtual int CpuSlotCount => 2;
        public virtual int RamSlotCount => 8;
        public virtual int GpuSlotCount => 4;
        public virtual int ComponentSlotCount => MsrComputeServer.TotalComponentSlots;
        public virtual string DefaultServerLabel => "2U Compute Server";

        public int[] InstalledComponentHashes;
        public string GroupName = string.Empty;

        public virtual int[] NormalizeHashes(int[] hashes) => MsrComputeServer.NormalizeComponentHashes(hashes);

        public virtual MsrComponentKind GetExpectedKindForSlot(int slotIndex)
        {
            if (slotIndex < 0 || slotIndex >= ComponentSlotCount) return MsrComponentKind.None;
            if (slotIndex < CpuSlotCount) return MsrComponentKind.Cpu;
            if (slotIndex < CpuSlotCount + RamSlotCount) return MsrComponentKind.Ram;
            return MsrComponentKind.Gpu;
        }

        public void MarkNetworkDirty()
        {
            if (NetworkManager.IsServer)
                NetworkUpdateFlags |= NetFlagPortablePayload;
        }

        public override void Awake()
        {
            base.Awake();
            if (InstalledComponentHashes == null || InstalledComponentHashes.Length != ComponentSlotCount)
                InstalledComponentHashes = NormalizeHashes(InstalledComponentHashes);
            VanillaKitbash.ApplyMatteHullToThing(this);
        }

        public override bool CanCacheRenderer(Renderer selectedRenderer)
        {
            if (selectedRenderer != null && selectedRenderer.gameObject.name == "DynamicLeds")
                return false;
            return base.CanCacheRenderer(selectedRenderer);
        }

        public virtual void InvalidateBladeCapacityCache() { }

        public override void OnFinishedLoad()
        {
            base.OnFinishedLoad();
            InvalidateBladeCapacityCache();
            if (!IsCursor)
                VanillaKitbash.ApplyMatteHullToThing(this);
        }

        public override Material SelectColorSwatchMaterial(bool emissive)
        {
            Material mat = base.SelectColorSwatchMaterial(emissive);
            return emissive ? mat : VanillaKitbash.GetPaintMaterial(mat, CustomColor);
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
            // Strip any auto-appended "(X CPU, Y RAM, Z GPU)" summary if the player edited the pre-filled Labeller string
            if (!string.IsNullOrEmpty(CustomName))
            {
                string summary = BuildPopulatedSummarySuffix();
                if (!string.IsNullOrEmpty(summary) && CustomName.EndsWith(summary, StringComparison.Ordinal))
                    CustomName = CustomName.Substring(0, CustomName.Length - summary.Length).Trim();
            }
            base.OnRenamed();
            GetComponentInChildren<MsrLabellerNameplate>(includeInactive: true)?.RefreshText(force: true);
        }

        public override DelayedActionInstance AttackWith(Attack attack, bool doAction = true)
        {
            if (DiegeticLabelKit.TryHandleLabellerAttack(this, attack, doAction, out DelayedActionInstance labelAction))
                return labelAction;
            return base.AttackWith(attack, doAction);
        }

        public string BuildPopulatedSummarySuffix()
        {
            int[] hashes = NormalizeHashes(InstalledComponentHashes);
            int cpus = 0, rams = 0, gpus = 0;
            for (int i = 0; i < hashes.Length; i++)
            {
                if (hashes[i] == 0) continue;
                var kind = GetExpectedKindForSlot(i);
                if (kind == MsrComponentKind.Cpu) cpus++;
                else if (kind == MsrComponentKind.Ram) rams++;
                else if (kind == MsrComponentKind.Gpu) gpus++;
            }
            if (cpus == 0 && rams == 0 && gpus == 0) return string.Empty;
            return GpuSlotCount > 0
                ? $" ({cpus} CPU, {rams} RAM, {gpus} GPU)"
                : $" ({cpus} CPU, {rams} RAM)";
        }

        public string FormatDisplayName(string localizedBaseName) => BuildDisplayName(localizedBaseName);

        public string BuildDisplayName(string defaultEmptyName)
        {
            string summary = BuildPopulatedSummarySuffix();
            if (DiegeticLabelKit.TryGetCustomLabel(this, out string custom))
                return string.IsNullOrEmpty(summary) ? custom : custom + summary;

            if (string.IsNullOrEmpty(summary)) return defaultEmptyName;
            return DefaultServerLabel + summary;
        }

        public string BuildSummarySuffix()
        {
            string summary = BuildPopulatedSummarySuffix();
            return string.IsNullOrEmpty(summary) ? " (Empty)" : summary;
        }

        public override ThingSaveData SerializeSave()
        {
            ThingSaveData save = new MsrPortableServerSaveData();
            InitialiseSaveData(ref save);
            var data = (MsrPortableServerSaveData)save;
            data.InstalledComponentHashes = NormalizeHashes(InstalledComponentHashes);
            data.GroupName = Simulation.MsrServerGroups.SanitizeGroupName(GroupName);
            return data;
        }

        public override void DeserializeSave(ThingSaveData savedData)
        {
            base.DeserializeSave(savedData);
            if (savedData is MsrPortableServerSaveData pData)
            {
                if (pData.InstalledComponentHashes != null)
                    InstalledComponentHashes = NormalizeHashes(pData.InstalledComponentHashes);
                GroupName = Simulation.MsrServerGroups.SanitizeGroupName(pData.GroupName);
            }
            InvalidateBladeCapacityCache();
        }

        public override void SerializeOnJoin(RocketBinaryWriter writer)
        {
            base.SerializeOnJoin(writer);
            int[] hashes = NormalizeHashes(InstalledComponentHashes);
            writer.WriteInt32(hashes.Length);
            for (int i = 0; i < hashes.Length; i++)
                writer.WriteInt32(hashes[i]);
            writer.WriteString(Simulation.MsrServerGroups.SanitizeGroupName(GroupName));
        }

        public override void DeserializeOnJoin(RocketBinaryReader reader)
        {
            base.DeserializeOnJoin(reader);
            int len = reader.ReadInt32();
            if (len > 0 && len <= 32)
            {
                var hashes = new int[len];
                for (int i = 0; i < len; i++)
                    hashes[i] = reader.ReadInt32();
                InstalledComponentHashes = NormalizeHashes(hashes);
            }
            GroupName = Simulation.MsrServerGroups.SanitizeGroupName(reader.ReadString());
            InvalidateBladeCapacityCache();
        }

        public override void BuildUpdate(RocketBinaryWriter writer, ushort networkUpdateType)
        {
            base.BuildUpdate(writer, networkUpdateType);
            if (IsNetworkUpdateRequired(NetFlagPortablePayload, networkUpdateType))
            {
                int[] hashes = NormalizeHashes(InstalledComponentHashes);
                writer.WriteInt32(hashes.Length);
                for (int i = 0; i < hashes.Length; i++)
                    writer.WriteInt32(hashes[i]);
                writer.WriteString(Simulation.MsrServerGroups.SanitizeGroupName(GroupName));
            }
        }

        public override void ProcessUpdate(RocketBinaryReader reader, ushort networkUpdateType)
        {
            base.ProcessUpdate(reader, networkUpdateType);
            if (IsNetworkUpdateRequired(NetFlagPortablePayload, networkUpdateType))
            {
                int len = reader.ReadInt32();
                if (len > 0 && len <= 32)
                {
                    var hashes = new int[len];
                    for (int i = 0; i < len; i++)
                        hashes[i] = reader.ReadInt32();
                    InstalledComponentHashes = NormalizeHashes(hashes);
                }
                GroupName = Simulation.MsrServerGroups.SanitizeGroupName(reader.ReadString());
                InvalidateBladeCapacityCache();
                GetComponentInChildren<MsrLabellerNameplate>(includeInactive: true)?.RefreshText(force: true);
            }
        }
    }

    // =========================================================================
    // 6B. DEDICATED KIT (1U COMPUTE SERVER) — CARRIES INSTALLED 1 CPU + 4 RAM!
    // =========================================================================
    public class MsrPortableComputeServer1U : MsrPortableComputeServer
    {
        public override int CpuSlotCount => 1;
        public override int RamSlotCount => 4;
        public override int GpuSlotCount => 0;
        public override int ComponentSlotCount => MsrComputeServer1U.Total1UComponentSlots;
        public override string DefaultServerLabel => "1U Compute Server";

        public override int[] NormalizeHashes(int[] hashes) => MsrComputeServer1U.Normalize1UHashes(hashes);
    }

    /// <summary>
    /// Ensures recycling a packed <see cref="MsrPortableComputeServer"/> refunds the recycle reagent
    /// mixtures of all installed internal CPUs, ECC RAM, and GPUs in addition to the empty server chassis
    /// (matching vanilla Stationeers backpack/crate behavior instead of silently destroying internal parts).
    /// </summary>
    [HarmonyPatch(typeof(Recycler), "GetSafeMixture", new[] { typeof(DynamicThing) })]
    internal static class PortableServerRecyclerPatch
    {
        [HarmonyPrepare]
        private static bool Prepare()
        {
            if (AccessTools.Method(typeof(Recycler), "GetSafeMixture", new[] { typeof(DynamicThing) }) != null)
                return true;
            Debug.LogWarning("[ModularServerRack] Recycler.GetSafeMixture(DynamicThing) not found in this Stationeers build — skipping recycler refund patch.");
            return false;
        }

        [HarmonyPostfix]
        [HarmonyWrapSafe]
        private static void Postfix(DynamicThing occupant, ref ReagentMixture __result)
        {
            if (!(occupant is MsrPortableComputeServer portable) || portable.InstalledComponentHashes == null)
                return;

            bool hasInstalled = false;
            for (int i = 0; i < portable.InstalledComponentHashes.Length; i++)
            {
                if (portable.InstalledComponentHashes[i] != 0)
                {
                    hasInstalled = true;
                    break;
                }
            }
            if (!hasInstalled) return;

            // Always copy the cached chassis ReagentMixture so Recycler.RecycleRecipes is never mutated!
            ReagentMixture total = __result != null ? new ReagentMixture(__result) : new ReagentMixture();
            for (int i = 0; i < portable.InstalledComponentHashes.Length; i++)
            {
                int hash = portable.InstalledComponentHashes[i];
                if (hash != 0 &&
                    Recycler.RecycleRecipes.TryGetValue(hash, out ReagentMixture compMix) &&
                    compMix != null &&
                    compMix.TotalReagents > 0.0)
                {
                    total.Add(compMix);
                }
            }
            __result = total;
        }
    }

    /// <summary>
    /// Prevents chute Stackers from looping OnServer.Merge every tick when a healthy partial SSD stack
    /// waits in ProcessingSlot and a worn/failed SSD (MaxQuantity = 1, CanStack == false) arrives in ImportSlot.
    /// </summary>
    [HarmonyPatch(typeof(Stacker), "TryMoveToProcess")]
    internal static class StackerDrivePassThroughPatch
    {
        [HarmonyPrepare]
        private static bool Prepare()
        {
            if (AccessTools.Method(typeof(Stacker), "TryMoveToProcess") != null)
                return true;
            Debug.LogWarning("[ModularServerRack] Stacker.TryMoveToProcess() not found in this Stationeers build — skipping SSD pass-through patch.");
            return false;
        }

        [HarmonyPrefix]
        [HarmonyWrapSafe]
        private static bool Prefix(Stacker __instance, ref bool __result)
        {
            if (__instance == null) return true;
            if (__instance.ProcessingThing is MsrComponentItem proc &&
                __instance.ImportingThing is MsrComponentItem imp &&
                proc.PrefabHash == imp.PrefabHash &&
                !proc.CanStack(imp))
            {
                if (__instance.IsNextExportReady && __instance.ExportingThing == null && __instance.ExportSlot != null)
                    OnServer.MoveToSlot(proc, __instance.ExportSlot);
                __result = false;
                return false;
            }
            return true;
        }
    }
}
