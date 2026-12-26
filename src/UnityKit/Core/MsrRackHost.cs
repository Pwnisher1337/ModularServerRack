using System;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Inventory;
using Assets.Scripts.Localization2;
using Assets.Scripts.Networking;
using Assets.Scripts.Networks;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Electrical;
using Assets.Scripts.Objects.Motherboards;
using Assets.Scripts.Objects.Pipes;
using Assets.Scripts.Util;
using LibConstruct;
using ModularServerRack.Simulation;
using ProcMeshKit;
using UnityEngine;
using UnityEngine.Rendering;

namespace ModularServerRack
{
    // =========================================================================
    // 1. 12U FULL SERVER RACK (Device + LibConstruct IPlacementBoardHost + Station-Battery SmartRotate)
    // =========================================================================
    public class MsrRack12U : Device, IPlacementBoardHost, ISmartRotatable, IMemoryReadable, IInstructable
    {
        public Transform RailOrigin;
        public BoxCollider RailSurfaceCollider;
        public MsrDynamicLedGroup LedGroup;

        // Exact StructureBatteryLarge SmartRotate config (4 horizontal 90° Y rotations via C / Scroll / Delete / PageDown)
        public SmartRotate.ConnectionType ConnectionType = SmartRotate.ConnectionType.FlatExhaustive;
        public int[] OpenEndsPermutation = new int[4] { 0, 1, 2, 3 };

        private BoardRef<RackRailBoard> _railBoardRef;

        /// <summary>
        /// World-wide registry of all placed 12U Racks for O(N_racks) Hypervisor &amp; Contract simulation ticks.
        /// </summary>
        internal static readonly HashSet<MsrRack12U> ActiveRacks = new HashSet<MsrRack12U>();

        /// <summary>
        /// Monotonic counter bumped whenever any rack/unit hardware, name, paint, group, or power state changes.
        /// Allows wallboard snapshot caches to stay valid without polling every slot.
        /// </summary>
        internal static int HardwareRevision { get; private set; }
        internal static void BumpHardwareRevision() => HardwareRevision++;

        /// <summary>
        /// Live electrical power &amp; room-atmosphere thermal simulation state for this 12U Rack.
        /// </summary>
        public readonly MsrRackThermalState Thermal = new MsrRackThermalState();

        private const ushort NetFlagThermal = 512;
        internal const ushort NetFlagSimState = 1024;

        // Thread-safe bridge from OnAtmosphericTick() worker thread to Unity main thread LED & network updates
        private volatile bool _ledsDirty;
        private volatile bool _thermalNetDirty;
        private volatile bool _hardwareWattsDirty;
        private volatile bool _hasChildHardwareWarn;
        private volatile bool _netChildHardwareWarn;
        private bool _hasSentThermal;
        private float _sentTempC;
        private float _sentAmbC;
        private float _sentPressKpa;
        private float _sentLoad;
        private float _sentWatts;
        private int _sentStatusMask;
        private int _lastLedMask = -1;
        private bool _wasLocateRack;
        private bool _lastLocateBlink;

        // Built-in PSU Hold-Up Capacitors (3.0 s ride-through): absorbs Stationeers' 1-3 tick
        // CableNetwork.Merge / power-grid rebuild blips while OnOff == true without acting as a free UPS.
        internal const float PowerHoldupMaxSec = 3.0f;
        private const float PowerHoldupRechargeRate = 0.5f; // 6.0 s steady power to recharge 3.0 s (anti-flicker)
        private volatile float _powerHoldupSec;
        private CableNetwork _lastPowerNetwork;
        private bool _wasEffectivelyPowered;
        private string _cachedRawCustomName;
        private string _cachedFastDisplayName;

        /// <summary>
        /// Zero-allocation cached display name for 0.5 s hypervisor ticks (updates automatically when CustomName reference changes).
        /// </summary>
        public string FastDisplayName
        {
            get
            {
                string raw = CustomName;
                if (_cachedFastDisplayName != null && ReferenceEquals(raw, _cachedRawCustomName))
                    return _cachedFastDisplayName;
                _cachedRawCustomName = raw;
                _cachedFastDisplayName = DiegeticLabelKit.TryGetCustomLabel(this, out string custom)
                    ? custom
                    : "12U Server Rack";
                return _cachedFastDisplayName;
            }
        }

        /// <summary>
        /// True when the rack is completed, switched ON, and either has live electrical power or is
        /// riding through a brief (&lt;= 3.0 s) Stationeers CableNetwork merge/rebuild power blip on
        /// its internal PSU hold-up capacitors. Immediately false when switched OFF (<see cref="OnOff"/> == false).
        /// </summary>
        public bool IsEffectivelyPowered =>
            IsStructureCompleted && OnOff && (Powered || _powerHoldupSec > 0f);

        /// <summary>
        /// True when the rack is completed, switched ON, effectively powered (including &lt;= 3.0 s PSU
        /// capacitor hold-up across cable-network merges), and not halted by overheating or low pressure.
        /// </summary>
        public bool IsEffectivelyOnline =>
            IsEffectivelyPowered && !Thermal.IsHalted;

        /// <summary>True specifically while riding through a momentary power blip on PSU hold-up capacitors.</summary>
        public bool IsRidingThroughPowerBlip =>
            IsStructureCompleted && OnOff && !Powered && _powerHoldupSec > 0f;

        public void MarkLedsDirty()
        {
            _ledsDirty = true;
            _thermalNetDirty = true;
        }

        public void QueueNetworkSimSync()
        {
            if (NetworkManager.IsServer)
                NetworkUpdateFlags |= NetFlagSimState;
        }

        public RackRailBoard RailBoard => _railBoardRef?.Board;

        // 100% of electrical Watts (J/s) dumped into room atmosphere on Stationeers' 0.5 s atmospheric tick
        protected override float EnergyToHeatRatio => 0.5f;

        public const string StationpediaCategoryKey = "MsrDatacenterCategory";

        internal static string ResolveStationpediaCategory()
        {
            return Localization.InterfaceExists(StationpediaCategoryKey)
                ? Localization.GetInterface(StationpediaCategoryKey)
                : "Modular Server Rack";
        }

        public override string GetStationpediaCategoryKey() => StationpediaCategoryKey;
        public override string GetStationpediaCategory() => ResolveStationpediaCategory();

        public SmartRotate.ConnectionType GetConnectionType() => ConnectionType;
        public void SetConnectionType(SmartRotate.ConnectionType connectionType) => ConnectionType = connectionType;
        public int[] GetOpenEndsPermutation() => (int[])OpenEndsPermutation.Clone();
        public void SetOpenEndsPermutation(int[] permutation) => OpenEndsPermutation = (int[])permutation.Clone();

        public override CanConstructInfo CanConstruct()
        {
            if (!HasFloorSupportFrame(this))
                return CanConstructInfo.InvalidPlacement(GameStrings.PlacementRequiresFrame.DisplayString);
            return base.CanConstruct();
        }

        /// <summary>
        /// Floor-only frame support check for upright 2x2 Racks &amp; 3x2 Workbenches.
        /// Unlike vanilla SmallGrid.HasFrameBelow(), this does NOT reject placements backed up against a wall
        /// (vanilla checks +0.99m along ThingTransform.forward and fails if a wall/frame sits behind the unit!).
        /// </summary>
        internal static bool HasFloorSupportFrame(SmallGrid structure)
        {
            if (structure == null || structure.GridController == null)
                return false;

            Vector3 pos = structure.ThingTransformPosition;
            if (Cell.IsInCrewModule(new WorldGrid(pos), out var crewModule) && crewModule.AllowMounting)
                return true;

            WorldGrid belowGrid = new WorldGrid(pos - structure.ThingTransform.up * (structure.GridSize * 0.5f));
            Structure below = structure.GridController.Get<Structure>(belowGrid);
            return below != null && below.AllowMounting;
        }

        public override void Awake()
        {
            base.Awake();
            if (IsCursor)
                UnityMeshBridge.SetShadowProxyActive(gameObject, false);
            VanillaKitbash.ApplyMatteHullToThing(this);
        }

        public override bool CanCacheRenderer(Renderer selectedRenderer)
        {
            if (selectedRenderer != null)
            {
                string n = selectedRenderer.gameObject.name;
                if (n == "DynamicLeds" || n == "ShadowProxy")
                    return false;
            }
            return base.CanCacheRenderer(selectedRenderer);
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
            BumpHardwareRevision();
        }

        public override void SetCustomColor(bool emissive)
        {
            base.SetCustomColor(emissive);
            if (!emissive) VanillaKitbash.ApplyMatteHullToThing(this);
            BumpHardwareRevision();
        }

        public override void OnRenamed()
        {
            base.OnRenamed();
            GetComponentInChildren<MsrLabellerNameplate>(includeInactive: true)?.RefreshText(force: true);
            BumpHardwareRevision();
        }

        public override DelayedActionInstance AttackWith(Attack attack, bool doAction = true)
        {
            if (UI.MsrLaptopBridge.TryHandleLaptopRackTap(this, attack, doAction, out DelayedActionInstance laptopAction))
                return laptopAction;
            return base.AttackWith(attack, doAction);
        }

        public IEnumerable<PlacementBoard> GetPlacementBoards()
        {
            if (RailBoard != null) yield return RailBoard;
        }

        public IEnumerable<BoxCollider> CollidersForBoard(PlacementBoard board)
        {
            EnsureBoardRefs();
            if (RailSurfaceCollider != null)
                yield return RailSurfaceCollider;
        }

        public void OnBoardStructureRegistered(PlacementBoard board, IPlacementBoardStructure structure)
        {
            NotifyHardwareChanged();
        }

        public void OnBoardStructureDeregistered(PlacementBoard board, IPlacementBoardStructure structure)
        {
            if (structure is MsrRackUnit unit)
                unit.SetPowerVisual(false);
            NotifyHardwareChanged();
        }

        internal void RefreshChildHardwareWarnCache()
        {
            bool warn = false;
            var list = RailBoard?.Structures;
            if (list != null)
            {
                for (int i = 0; i < list.Count; i++)
                {
                    if (list[i] is MsrStorageServer stor && !stor.IsBeingDestroyed && stor.HasSeatedDriveFault)
                    {
                        warn = true;
                        break;
                    }
                }
            }
            if (warn != _hasChildHardwareWarn)
            {
                _hasChildHardwareWarn = warn;
                _lastLedMask = -1;
                _ledsDirty = true;
                _thermalNetDirty = true;
            }
        }

        private long _lastShadowProxyKey = -1L;
        private MeshFilter _shadowProxyMf;
        private volatile bool _shadowProxyDirty;

        internal static bool CurrentRebuildBlinkOn { get; private set; } = true;
        private static bool _lastGlobalRebuildBlink = true;
        internal bool HasActiveStorageRebuild { get; private set; }

        public void NotifyHardwareChanged()
        {
            BumpHardwareRevision();
            var list = RailBoard?.Structures;
            if (list != null)
            {
                for (int i = 0; i < list.Count; i++)
                {
                    if (list[i] is MsrRackUnit unit && unit != null)
                        unit.InvalidateCapacityCache();
                }
            }

            if (!GameManager.IsThread)
            {
                _hardwareWattsDirty = false;
                Thermal.RecalculatePower(this);
                RefreshChildHardwareWarnCache();
                RefreshStorageRebuildFlag();
                RefreshShadowProxyMesh();
            }
            else
            {
                _hardwareWattsDirty = true;
                _shadowProxyDirty = true;
            }
            _lastLedMask = -1;
            _ledsDirty = true;
            _thermalNetDirty = true;
            if (!GameManager.IsThread)
                RefreshRackPowerVisuals();
        }

        internal void MarkShadowProxyDirty() => _shadowProxyDirty = true;

        internal void RefreshShadowProxyMesh()
        {
            if (IsCursor || VanillaKitbash.IsHeadless) return;
            if (_shadowProxyMf == null)
            {
                Transform t = transform.Find("ShadowProxy");
                if (t != null) _shadowProxyMf = t.GetComponent<MeshFilter>();
                if (_shadowProxyMf == null) return;
            }

            long key = 0L;
            var board = RailBoard;
            var list = board?.Structures;
            if (list != null)
            {
                for (int i = 0; i < list.Count; i++)
                {
                    if (!(list[i] is MsrRackUnit unit) || unit == null || unit.IsBeingDestroyed)
                        continue;

                    int bottomU = ResolveUnitBottomU(board, unit);
                    int span = Math.Max(1, unit.SpanUnits);
                    int slotKind = unit is MsrBlankingPlate ? UnityMeshBridge.RackShadowSlotBlanking
                                 : unit is MsrBladeChassis4U ? UnityMeshBridge.RackShadowSlotBladeRear
                                 : (unit is MsrStorageServer || unit is MsrNetworkChassis || unit is MsrNetworkApplianceBase) ? UnityMeshBridge.RackShadowSlotFrontBay
                                 : UnityMeshBridge.RackShadowSlotClosed;

                    for (int k = 0; k < span; k++)
                    {
                        int u = bottomU + k;
                        if (u < 0 || u >= Models.RackSpecs.TotalUnits) continue;
                        int shift = u * 3;
                        key = (key & ~(7L << shift)) | ((long)slotKind << shift);
                    }
                }
            }

            if (key == _lastShadowProxyKey) return;
            _lastShadowProxyKey = key;

            Mesh mesh = UnityMeshBridge.GetOrCreateRackShadowProxyMesh(key, new Vector3(0.25f, 0f, 0.25f));
            if (mesh != null)
                _shadowProxyMf.sharedMesh = mesh;
        }

        private static int ResolveUnitBottomU(RackRailBoard board, MsrRackUnit unit)
        {
            if (unit.BoardCells != null && unit.BoardCells.Length > 0)
            {
                int minGridY = int.MaxValue;
                for (int i = 0; i < unit.BoardCells.Length; i++)
                {
                    var cell = unit.BoardCells[i];
                    if (cell != null && cell.Position.y < minGridY)
                        minGridY = cell.Position.y;
                }
                if (minGridY < int.MaxValue)
                    return Mathf.Clamp(Mathf.RoundToInt(minGridY / 10f), 0, Models.RackSpecs.TotalUnits - 1);
            }

            if (board != null && board.Origin != null)
            {
                var g = board.WorldToGrid(unit.transform.position);
                return Mathf.Clamp(Mathf.RoundToInt(g.y / 10f), 0, Models.RackSpecs.TotalUnits - 1);
            }
            return 0;
        }

        public override float GetUsedPower(CableNetwork cableNetwork)
        {
            if (PowerCable == null || PowerCable.CableNetwork != cableNetwork)
                return -1f;
            if (!OnOff || !IsStructureCompleted)
                return 0f;
            return Thermal.CurrentWatts;
        }

        internal Assets.Scripts.Atmospherics.Atmosphere SampleRackAtmosphere()
        {
            return MsrAtmosCompat.SampleGlobalAtmosphere(AtmosphericsController, WorldGrid);
        }

        internal bool IsInsideSealedRoom(Assets.Scripts.Atmospherics.Atmosphere atm)
        {
            if (WorldGrid != WorldGrid.INVALID)
            {
                if (RoomController.World != null && RoomController.World.GetRoom(WorldGrid) != null)
                    return true;
                if (Cell.IsInCrewModule(WorldGrid, out _))
                    return true;
            }
            return atm != null && atm.Room != null && !atm.IsGlobalAtmosphere;
        }

        public override void OnAtmosphericTick()
        {
            if (!IsCursor && IsStructureCompleted)
            {
                long t0 = MsrPerfProfiler.Begin();
                Thermal.UpdateCurrentWatts(this);
                base.OnAtmosphericTick(); // Injects CurrentWatts * EnergyToHeatRatio Joules into WorldAtmosphere
                Thermal.StepAtmosphereTick(this, 0.5f);

                int nextMask = ComputeLedMask();
                if (nextMask != _lastLedMask)
                    _ledsDirty = true;
                _thermalNetDirty = true;
                MsrPerfProfiler.RecordAtmoWorkerEnd(t0);
            }
            else
            {
                base.OnAtmosphericTick();
            }
        }

        private void StepPowerHoldup(float dt)
        {
            CableNetwork curPowerNet = PowerCable?.CableNetwork;

            if (!IsStructureCompleted || !OnOff)
            {
                _powerHoldupSec = 0f;
                _lastPowerNetwork = curPowerNet;
                if (_wasEffectivelyPowered)
                {
                    _wasEffectivelyPowered = false;
                    _ledsDirty = true;
                    _thermalNetDirty = true;
                }
                return;
            }

            if (Powered)
            {
                float next = _powerHoldupSec + dt * PowerHoldupRechargeRate;
                _powerHoldupSec = next > PowerHoldupMaxSec ? PowerHoldupMaxSec : next;
                _lastPowerNetwork = curPowerNet;
                if (!_wasEffectivelyPowered)
                {
                    _wasEffectivelyPowered = true;
                    _ledsDirty = true;
                    _thermalNetDirty = true;
                }
                return;
            }

            // Unexpected power dip while switched ON: if Stationeers just merged/rebuilt the CableNetwork
            // on a live running rack, top up the 3.0 s PSU hold-up window so multi-tick grid recalculation
            // never drops VMs or corrupts Strict Batch runs (requires >0.1 s charge so dead racks can't cheese it).
            if (curPowerNet != _lastPowerNetwork)
            {
                if (_powerHoldupSec > 0.1f)
                    _powerHoldupSec = PowerHoldupMaxSec;
                _lastPowerNetwork = curPowerNet;
            }

            if (_powerHoldupSec > 0f)
            {
                float rem = _powerHoldupSec - dt;
                _powerHoldupSec = rem > 0f ? rem : 0f;
            }

            bool effNow = _powerHoldupSec > 0f;
            if (effNow != _wasEffectivelyPowered)
            {
                _wasEffectivelyPowered = effNow;
                _ledsDirty = true;
                _thermalNetDirty = true;
            }
        }

        internal void RefreshStorageRebuildFlag()
        {
            bool rebuilding = false;
            var list = RailBoard?.Structures;
            if (list != null)
            {
                for (int i = 0; i < list.Count; i++)
                {
                    if (list[i] is MsrStorageServer stor && !stor.IsBeingDestroyed && stor.HasActiveRebuild)
                    {
                        rebuilding = true;
                        break;
                    }
                }
            }
            HasActiveStorageRebuild = rebuilding;
        }

        internal void TickStorageRebuildLeds(bool blinkOn)
        {
            var list = RailBoard?.Structures;
            if (list == null) return;
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i] is MsrStorageServer stor && !stor.IsBeingDestroyed && stor.HasActiveRebuild)
                    stor.TickRebuildBayLeds(blinkOn);
            }
        }

        /// <summary>
        /// Centralized per-frame rack manager tick (called once from HypervisorGameUpdatePatch)
        /// replacing N separate Unity MonoBehaviour.Update() native->managed callbacks.
        /// </summary>
        internal static void TickAllRacksFrame(float dt)
        {
            if (ActiveRacks.Count == 0) return;
            bool running = GameManager.GameState == GameState.Running;
            float clampedDt = running && dt > 0f ? Mathf.Clamp(dt, 0f, 0.25f) : 0f;
            bool isServer = NetworkManager.IsServer;
            bool locateActive = MsrLocateBeacon.IsActive;
            long locateRackId = locateActive ? MsrLocateBeacon.TargetRackRefId : 0L;
            bool locateBlink = locateActive && MsrLocateBeacon.IsBlinkPhaseOn;
            bool rebuildBlink = ((int)(Time.unscaledTime * 4f) & 1) == 0;
            bool rebuildPhaseFlipped = rebuildBlink != _lastGlobalRebuildBlink;
            if (rebuildPhaseFlipped)
            {
                _lastGlobalRebuildBlink = rebuildBlink;
                CurrentRebuildBlinkOn = rebuildBlink;
            }

            foreach (MsrRack12U rack in ActiveRacks)
            {
                if (rack == null || rack.IsBeingDestroyed || rack.IsCursor) continue;
                rack.TickFrame(running, clampedDt, isServer, locateRackId, locateBlink);
                if (rebuildPhaseFlipped && rack.HasActiveStorageRebuild && rack.IsEffectivelyOnline)
                    rack.TickStorageRebuildLeds(rebuildBlink);
            }
        }

        private void TickFrame(bool running, float clampedDt, bool isServer, long locateRackId, bool locateBlink)
        {
            if (clampedDt > 0f)
                StepPowerHoldup(clampedDt);

            if (_hardwareWattsDirty)
            {
                _hardwareWattsDirty = false;
                Thermal.RecalculatePower(this);
                RefreshChildHardwareWarnCache();
                RefreshStorageRebuildFlag();
            }

            bool isLocateRack = locateRackId != 0L && locateRackId == ReferenceId;
            if (isLocateRack)
            {
                if (!_wasLocateRack || locateBlink != _lastLocateBlink)
                {
                    _wasLocateRack = true;
                    _lastLocateBlink = locateBlink;
                    _ledsDirty = true;
                }
            }
            else if (_wasLocateRack)
            {
                _wasLocateRack = false;
                _ledsDirty = true;
            }

            if (_ledsDirty)
            {
                _ledsDirty = false;
                RefreshRackPowerVisuals();
            }

            if (_shadowProxyDirty)
            {
                _shadowProxyDirty = false;
                RefreshShadowProxyMesh();
            }

            if (isServer && _thermalNetDirty)
            {
                _thermalNetDirty = false;
                int statusMask = (int)Thermal.Status
                    | (Thermal.IsInSealedRoom ? 16 : 0)
                    | (Thermal.IsLowPressureShutdown ? 32 : 0)
                    | (Thermal.IsThermalShutdown ? 64 : 0)
                    | (Thermal.HasInitializedTemp ? 128 : 0)
                    | (_hasChildHardwareWarn ? 256 : 0);
                if (!_hasSentThermal ||
                    Mathf.Abs(Thermal.ChassisTempC - _sentTempC) >= 0.15f ||
                    Mathf.Abs(Thermal.AmbientTempC - _sentAmbC) >= 0.25f ||
                    Mathf.Abs(Thermal.AmbientPressureKpa - _sentPressKpa) >= 0.25f ||
                    Mathf.Abs(Thermal.LoadFactor - _sentLoad) >= 0.01f ||
                    Mathf.Abs(Thermal.CurrentWatts - _sentWatts) >= 2.0f ||
                    statusMask != _sentStatusMask)
                {
                    _hasSentThermal = true;
                    _sentTempC = Thermal.ChassisTempC;
                    _sentAmbC = Thermal.AmbientTempC;
                    _sentPressKpa = Thermal.AmbientPressureKpa;
                    _sentLoad = Thermal.LoadFactor;
                    _sentWatts = Thermal.CurrentWatts;
                    _sentStatusMask = statusMask;
                    NetworkUpdateFlags |= NetFlagThermal;
                }
            }
        }

        private int ComputeLedMask()
        {
            bool online = !IsCursor && IsEffectivelyPowered;
            if (!online) return 0;

            bool halted = Thermal.IsHalted;
            bool warm = Thermal.Status == MsrThermalStatus.Warm ||
                        Thermal.Status == MsrThermalStatus.Throttling ||
                        halted ||
                        _hasChildHardwareWarn ||
                        _netChildHardwareWarn;
            bool cyan = !halted && Thermal.LoadFactor > 0.01f;
            bool serversLit = !halted;

            return (cyan ? 1 : 0) | (warm ? 2 : 0) | (halted ? 4 : 0) | (serversLit ? 8 : 0);
        }

        public override void OnRegistered(Cell cell)
        {
            base.OnRegistered(cell);
            if (IsCursor) return;
            ActiveRacks.Add(this);
            EnsureBoardRefs();
            if (IsStructureCompleted)
            {
                ActivateBoardCollider();
                EnsureSwitchReady();
            }
            BoardHostHooks.OnRegisteredBoard(this, ref _railBoardRef, RailOrigin);
            VanillaKitbash.ApplyMatteHullToThing(this);
            RefreshShadowProxyMesh();
            RefreshRackPowerVisuals();
            BumpHardwareRevision();
            Debug.Log($"[ModularServerRack] MsrRack12U registered RailBoard id={RailBoard?.ID}, buildState={CurrentBuildStateIndex}/{BuildStates?.Count ?? 0}");
        }

        public override void OnFinishedLoad()
        {
            base.OnFinishedLoad();
            if (IsCursor) return;
            ActiveRacks.Add(this);
            EnsureBoardRefs();
            if (IsStructureCompleted)
            {
                ActivateBoardCollider();
                EnsureSwitchReady();
            }
            BoardHostHooks.OnFinishedLoadBoard(this, ref _railBoardRef, RailOrigin);
            VanillaKitbash.ApplyMatteHullToThing(this);
            RefreshShadowProxyMesh();
            _lastPowerNetwork = PowerCable?.CableNetwork;
            if (IsStructureCompleted && OnOff && Powered)
            {
                _powerHoldupSec = PowerHoldupMaxSec;
                _wasEffectivelyPowered = true;
            }
            RefreshAnimState(skipAnimation: true);
            RefreshRackPowerVisuals();
        }

        public override void UpdateStateVisualizer(bool visualOnly = false)
        {
            base.UpdateStateVisualizer(visualOnly);
            if (IsCursor) return;
            EnsureBoardRefs();
            if (IsStructureCompleted)
            {
                ActivateBoardCollider();
                EnsureSwitchReady();
            }
            VanillaKitbash.ApplyMatteHullToThing(this);
            RefreshRackPowerVisuals();
        }

        protected override void RefreshAnimState(bool skipAnimation = false)
        {
            base.RefreshAnimState(skipAnimation);
            RefreshRackPowerVisuals();
        }

        public override void OnInteractableUpdated(Interactable interactable)
        {
            base.OnInteractableUpdated(interactable);
            BumpHardwareRevision();
            RefreshRackPowerVisuals();
        }

        public void RefreshRackPowerVisuals()
        {
            bool online = !IsCursor && IsEffectivelyPowered;
            Thermal.EvaluateStatus(online);
            Thermal.RecalculatePower(this);
            RefreshChildHardwareWarnCache();

            int mask = ComputeLedMask();
            _lastLedMask = mask;

            bool cyanLit    = (mask & 1) != 0;
            bool amberLit   = (mask & 2) != 0;
            bool redLit     = (mask & 4) != 0;
            bool serversLit = (mask & 8) != 0;

            bool locateRack = MsrLocateBeacon.IsTargetRack(ReferenceId);
            bool locateUnitMode = locateRack && MsrLocateBeacon.TargetUnitRefId != 0L;
            bool locateBlink = locateRack && MsrLocateBeacon.IsBlinkPhaseOn;

            if (LedGroup == null)
                LedGroup = GetComponentInChildren<MsrDynamicLedGroup>(includeInactive: true);
            if (LedGroup != null)
            {
                if (locateRack)
                {
                    // Enterprise UID Locate beacon: flashes Rack header even if rack is OFF/Standby!
                    if (locateUnitMode)
                        LedGroup.SetChannels(green: false, cyan: locateBlink, amber: locateBlink, red: online && redLit);
                    else
                        LedGroup.SetChannels(green: false, cyan: locateBlink, amber: locateBlink, red: locateBlink);
                }
                else if (!online)
                {
                    LedGroup.SetLit(false);
                }
                else
                {
                    LedGroup.SetChannels(green: false, cyan: cyanLit, amber: amberLit, red: redLit);
                }
            }

            bool rackThermalWarn = online && (Thermal.Status == MsrThermalStatus.Warm || Thermal.Status == MsrThermalStatus.Throttling);
            if (RailBoard?.Structures != null)
            {
                for (int i = 0; i < RailBoard.Structures.Count; i++)
                {
                    if (RailBoard.Structures[i] is MsrRackUnit unit)
                    {
                        unit.SyncRackLedState(
                            serversLit, rackThermalWarn, locateUnitMode, MsrLocateBeacon.TargetUnitRefId, locateBlink);
                    }
                }
            }
        }

        protected override CanConstructInfo CanDeconstruct()
        {
            if (RailBoard != null && RailBoard.Structures != null && RailBoard.Structures.Count > 0)
                return CanConstructInfo.InvalidPlacement("Remove all mounted servers before deconstructing this rack.");
            return base.CanDeconstruct();
        }

        private void EnsureSwitchReady()
        {
            if (SwitchOnOff != null)
            {
                SwitchOnOff.SetParentThing(this);
                Collider swCol = SwitchOnOff.InteractOnOffCollider;
                if (swCol != null)
                {
                    swCol.enabled = true;
                    Thing._colliderLookup[swCol] = this;
                }
            }
        }

        private void ActivateBoardCollider()
        {
            if (RailSurfaceCollider != null)
            {
                RailSurfaceCollider.enabled = true;
                RailSurfaceCollider.isTrigger = false;
                Thing._colliderLookup[RailSurfaceCollider] = this;
            }
        }

        public override void OnDestroy()
        {
            if (GameManager.GameState == GameState.Running)
                MsrHypervisorEngine.OnRackDestroying(this);
            ActiveRacks.Remove(this);
            BumpHardwareRevision();
            MsrLocateBeacon.ClearIfRackRemoved(ReferenceId);
            RackRailBoard board = RailBoard;
            if (board != null)
            {
                if (PlacementBoard.CursorBoard == board)
                    PlacementBoard.CursorBoard = null;
                if (InventoryManager.ConstructionCursor is MsrRackUnit cursorUnit && cursorUnit.Board == board)
                    cursorUnit.Board = null;
            }
            if (GameManager.GameState == GameState.Running)
                BoardHostHooks.OnDestroyedBoard(this, _railBoardRef);
            base.OnDestroy();
        }

        public override ThingSaveData SerializeSave()
        {
            ThingSaveData save = new MsrRackSaveData();
            InitialiseSaveData(ref save);
            var data = (MsrRackSaveData)save;
            if (_railBoardRef?.Board != null)
                data.RailBoard = BoardHostHooks.SerializeBoard(this, _railBoardRef);
            data.HasThermalState = Thermal.HasInitializedTemp;
            data.ChassisTempC = Thermal.ChassisTempC;
            data.ThermalShutdown = Thermal.IsThermalShutdown;
            if (MsrHypervisorEngine.IsPrimaryPersistenceRack(this))
                data.SimulationStatePayload = MsrHypervisorEngine.ExportSerializedState();
            return data;
        }

        public override void DeserializeSave(ThingSaveData savedData)
        {
            base.DeserializeSave(savedData);
            EnsureBoardRefs();
            if (savedData is MsrRackSaveData rackData)
            {
                if (rackData.RailBoard != null)
                    BoardHostHooks.DeserializeBoard(this, rackData.RailBoard, out _railBoardRef, RailOrigin);
                if (rackData.HasThermalState)
                    Thermal.RestoreSavedState(rackData.ChassisTempC, rackData.ThermalShutdown);
                if (!MsrHypervisorEngine.HasImportedWorldSimThisLoad && !string.IsNullOrEmpty(rackData.SimulationStatePayload))
                    MsrHypervisorEngine.ImportSerializedState(rackData.SimulationStatePayload);
            }

            // Safe migration for older 1-stage saves that already have servers mounted in this rack
            if (BuildStates != null && BuildStates.Count > 1 &&
                CurrentBuildStateIndex < BuildStates.Count - 1 &&
                RailBoard != null && RailBoard.Structures != null && RailBoard.Structures.Count > 0)
            {
                CurrentBuildStateIndex = BuildStates.Count - 1;
                UpdateStateVisualizer();
            }

            // Guarantee saved OnOff / Powered / Error states survive UpdateStateVisualizer() and sync the cloned SwitchOnOff
            if (savedData?.States != null)
            {
                for (int i = 0; i < savedData.States.Count; i++)
                {
                    InteractableState st = savedData.States[i];
                    if (st.StateName == "OnOff" && InteractOnOff != null) InteractOnOff.State = st.State;
                    else if (st.StateName == "Powered" && InteractPowered != null) InteractPowered.State = st.State;
                    else if (st.StateName == "Error" && InteractError != null) InteractError.State = st.State;
                }
            }
            if (IsStructureCompleted)
                EnsureSwitchReady();
            RefreshAnimState(skipAnimation: true);
            RefreshRackPowerVisuals();
        }

        public override void SerializeOnJoin(RocketBinaryWriter writer)
        {
            base.SerializeOnJoin(writer);
            bool hasBoard = _railBoardRef?.Board != null;
            writer.WriteBoolean(hasBoard);
            if (hasBoard)
                BoardHostHooks.SerializeBoardOnJoin(writer, this, _railBoardRef.Board);
            WriteThermalState(writer);
            bool writeSim = MsrHypervisorEngine.IsPrimaryPersistenceRack(this);
            writer.WriteBoolean(writeSim);
            if (writeSim)
                writer.WriteString(MsrHypervisorEngine.ExportNetworkSyncState());
        }

        public override void DeserializeOnJoin(RocketBinaryReader reader)
        {
            base.DeserializeOnJoin(reader);
            EnsureBoardRefs();
            if (reader.ReadBoolean())
                BoardHostHooks.DeserializeBoardOnJoin(reader, this, out _railBoardRef, RailOrigin);
            ReadThermalState(reader);
            if (reader.ReadBoolean())
            {
                string simPayload = reader.ReadString();
                if (!string.IsNullOrEmpty(simPayload))
                    MsrHypervisorEngine.ImportNetworkSyncState(simPayload);
            }
        }

        public override void BuildUpdate(RocketBinaryWriter writer, ushort networkUpdateType)
        {
            base.BuildUpdate(writer, networkUpdateType);
            if (IsNetworkUpdateRequired(NetFlagThermal, networkUpdateType))
                WriteThermalState(writer);
            if (IsNetworkUpdateRequired(NetFlagSimState, networkUpdateType))
            {
                bool writeSim = MsrHypervisorEngine.IsPrimaryPersistenceRack(this);
                writer.WriteBoolean(writeSim);
                if (writeSim)
                    writer.WriteString(MsrHypervisorEngine.ExportNetworkSyncState());
            }
        }

        public override void ProcessUpdate(RocketBinaryReader reader, ushort networkUpdateType)
        {
            base.ProcessUpdate(reader, networkUpdateType);
            if (IsNetworkUpdateRequired(NetFlagThermal, networkUpdateType))
                ReadThermalState(reader);
            if (IsNetworkUpdateRequired(NetFlagSimState, networkUpdateType))
            {
                if (reader.ReadBoolean())
                {
                    string simPayload = reader.ReadString();
                    if (!string.IsNullOrEmpty(simPayload))
                        MsrHypervisorEngine.ImportNetworkSyncState(simPayload);
                }
            }
        }

        private void WriteThermalState(RocketBinaryWriter writer)
        {
            writer.WriteBoolean(Thermal.HasInitializedTemp);
            writer.WriteSingle(Thermal.ChassisTempC);
            writer.WriteSingle(Thermal.AmbientTempC);
            writer.WriteSingle(Thermal.AmbientPressureKpa);
            writer.WriteSingle(Thermal.ConvectionEfficiency);
            writer.WriteBoolean(Thermal.IsInSealedRoom);
            writer.WriteBoolean(Thermal.IsLowPressureShutdown);
            writer.WriteBoolean(Thermal.IsThermalShutdown);
            writer.WriteSingle(Thermal.LoadFactor);
            writer.WriteSingle(Thermal.CurrentWatts);
            writer.WriteSingle(Thermal.PerformanceScale);
            writer.WriteByte((byte)((byte)Thermal.Status | (_hasChildHardwareWarn ? 0x80 : 0)));
        }

        private void ReadThermalState(RocketBinaryReader reader)
        {
            bool hasInit = reader.ReadBoolean();
            float chassisTempC = reader.ReadSingle();
            float ambientTempC = reader.ReadSingle();
            float ambientPressKpa = reader.ReadSingle();
            float convEff = reader.ReadSingle();
            bool sealedRoom = reader.ReadBoolean();
            bool lowPress = reader.ReadBoolean();
            bool thermalShutdown = reader.ReadBoolean();
            float loadFactor = reader.ReadSingle();
            float currentWatts = reader.ReadSingle();
            float perfScale = reader.ReadSingle();
            byte rawStatus = reader.ReadByte();
            _netChildHardwareWarn = (rawStatus & 0x80) != 0;
            MsrThermalStatus status = (MsrThermalStatus)Mathf.Clamp(rawStatus & 0x0F, 0, 6);
            Thermal.ApplyNetworkState(
                hasInit, chassisTempC, ambientTempC, ambientPressKpa,
                convEff, sealedRoom, lowPress, thermalShutdown,
                loadFactor, currentWatts, perfScale, status);
            _ledsDirty = true;
        }

        private sealed class MsrOrbitalMemoryInstructionCollection : IEnumCollection
        {
            public static readonly MsrOrbitalMemoryInstructionCollection Instance = new MsrOrbitalMemoryInstructionCollection();

            // Index 0 is intentionally skipped by vanilla Stationpedia.AddInstructionInfo (loops i = 1 .. Length - 1)
            private static readonly string[] EntryNames =
            {
                "None",
                "DeepRelay",
                "LeoPlaneA",
                "LeoPlaneB",
                "SiteUplink",
                "PlanetProfile"
            };

            private static readonly int[] EntryOpCodes =
            {
                MsrSatelliteOrbitalMath.OrbitalMemOpNone,
                MsrSatelliteOrbitalMath.OrbitalMemOpDeepRelay,
                MsrSatelliteOrbitalMath.OrbitalMemOpLeoPlaneA,
                MsrSatelliteOrbitalMath.OrbitalMemOpLeoPlaneB,
                MsrSatelliteOrbitalMath.OrbitalMemOpSiteUplink,
                MsrSatelliteOrbitalMath.OrbitalMemOpPlanetProfile
            };

            private static string _relayFormat;
            private static string _siteUplinkFormat;
            private static string _planetProfileFormat;

            private static void EnsureFormatted()
            {
                if (_relayFormat != null) return;
                _relayFormat = LogicStack.FormatInstruction(
                    0, MsrSatelliteOrbitalMath.MaxRelayCount - 1,
                    LogicStack.OpCode,
                    new LogicStack.InstructionFormat("Lockable", typeof(bool)),
                    new LogicStack.InstructionFormat("Horizontal_x10", typeof(ushort)),
                    new LogicStack.InstructionFormat("Vertical_x10", typeof(ushort)));
                _siteUplinkFormat = LogicStack.FormatInstruction(
                    MsrSatelliteOrbitalMath.OrbitalMemAddrSiteUplink,
                    LogicStack.OpCode,
                    new LogicStack.InstructionFormat("Signal_Pct", typeof(byte)),
                    new LogicStack.InstructionFormat("Sky_RF_Pct", typeof(byte)),
                    new LogicStack.InstructionFormat("Storm_Active", typeof(bool)),
                    new LogicStack.InstructionFormat("Dish_Gbps_x10", typeof(ushort)));
                _planetProfileFormat = LogicStack.FormatInstruction(
                    MsrSatelliteOrbitalMath.OrbitalMemAddrPlanetProfile,
                    LogicStack.OpCode,
                    new LogicStack.InstructionFormat("Relay_Count", typeof(byte)),
                    new LogicStack.InstructionFormat("Horizon_Mask", typeof(byte)),
                    new LogicStack.InstructionFormat("Max_Vertical", typeof(byte)));
            }

            public int Length => EntryNames.Length;
            public string GetEnumTypeName() => "OrbitalMemory";

            public string GetNameFromIndex(int index, bool padded = false) =>
                (index >= 0 && index < EntryNames.Length) ? EntryNames[index] : string.Empty;

            public string GetNameFromValue(int value, bool padded = false)
            {
                for (int i = 1; i < EntryOpCodes.Length; i++)
                    if (EntryOpCodes[i] == value) return EntryNames[i];
                return string.Empty;
            }

            public int GetIntFromIndex(int i) =>
                (i >= 0 && i < EntryOpCodes.Length) ? EntryOpCodes[i] : 0;

            public string GetDescriptionFromIndex(int i)
            {
                EnsureFormatted();
                switch (i)
                {
                    case 1:
                    case 2:
                    case 3:
                        return _relayFormat;
                    case 4:
                        return _siteUplinkFormat;
                    case 5:
                        return _planetProfileFormat;
                    default:
                        return string.Empty;
                }
            }
        }

        private int _ic10RelaySignalId = 1; // Default SignalID 1 (Public anchor: Mars GEO-ALPHA, Moons/Vulcan/Venus L1)

        public int GetStackSize() => MsrSatelliteOrbitalMath.OrbitalMemStackSize;

        public double ReadMemory(int address) => MsrSatelliteDishService.ReadRackIc10StackMemory(ReferenceId, address);

        public IEnumCollection GetInstructions() => MsrOrbitalMemoryInstructionCollection.Instance;

        public string GetInstructionDescription(int i) => MsrOrbitalMemoryInstructionCollection.Instance.GetDescriptionFromIndex(i);

        // IC10 Logic: On (r/w), Power, PowerActual, RequiredPower, Temperature (K), Ratio (0..1 load),
        //             Setting (0..100 worst hosted contract SLA %), Mode (0 OK, 1 Off/Unpowered, 2 No Room/Low Air, 3 Throttle, 4 Overheat, 5 SLA Fault),
        //             Error (1 on hardware fault OR hosted SLA fault),
        //             SignalID (r/w 1..ActiveRelayCount: GEO/IGSO or Lagrange L1/L2/L4/L5 + 8-sat Walker LEO),
        //             Horizontal [0..360) / Vertical [0..180] (raw Keplerian ephemeris for selected SignalID; <90 above horizon),
        //             SignalStrength (0..100 site Dish RF signal %), StackSize (16 read-only packed LogicStack words via `get` + `ext`)
        public override bool CanLogicRead(LogicType logicType)
        {
            if (logicType == LogicType.On || logicType == LogicType.PowerActual || logicType == LogicType.Power ||
                logicType == LogicType.RequiredPower || logicType == LogicType.Temperature ||
                logicType == LogicType.Ratio || logicType == LogicType.Setting ||
                logicType == LogicType.Mode || logicType == LogicType.Error ||
                logicType == LogicType.SignalID || logicType == LogicType.Horizontal ||
                logicType == LogicType.Vertical || logicType == LogicType.SignalStrength ||
                logicType == LogicType.StackSize)
                return true;
            return base.CanLogicRead(logicType);
        }

        public override bool CanLogicWrite(LogicType logicType)
        {
            if (logicType == LogicType.On || logicType == LogicType.SignalID) return true;
            return base.CanLogicWrite(logicType);
        }

        public override double GetLogicValue(LogicType logicType)
        {
            if (logicType == LogicType.On) return OnOff ? 1.0 : 0.0;
            if (logicType == LogicType.Power) return Powered ? 1.0 : 0.0;
            if (logicType == LogicType.PowerActual) return OnOff && Powered ? Thermal.CurrentWatts : 0.0;
            if (logicType == LogicType.RequiredPower) return OnOff && IsStructureCompleted ? Thermal.CurrentWatts : 0.0;
            if (logicType == LogicType.Temperature) return Thermal.ChassisTempC + 273.15;
            if (logicType == LogicType.Ratio) return IsEffectivelyOnline ? Mathf.Clamp01(Thermal.LoadFactor) : 0.0;
            if (logicType == LogicType.Setting)
            {
                float worstSla = MsrHypervisorEngine.GetRackWorstSlaHealth(ReferenceId);
                return Mathf.Round(worstSla * 10f) * 0.1;
            }
            if (logicType == LogicType.Mode)
            {
                if (!IsEffectivelyPowered) return 1.0;
                if (Thermal.Status == MsrThermalStatus.Shutdown) return 4.0;
                if (Thermal.IsHalted) return 2.0; // No Room / Low Pressure (<20 kPa)
                if (Thermal.Status == MsrThermalStatus.Throttling) return 3.0;
                if (MsrHypervisorEngine.HasRackSlaFault(ReferenceId)) return 5.0;
                return 0.0;
            }
            if (logicType == LogicType.Error)
            {
                bool fault = Thermal.IsHalted ||
                             Thermal.Status == MsrThermalStatus.Throttling ||
                             (IsStructureCompleted && OnOff && !IsEffectivelyPowered) ||
                             MsrHypervisorEngine.HasRackSlaFault(ReferenceId);
                return fault ? 1.0 : 0.0;
            }
            if (logicType == LogicType.SignalID)
                return _ic10RelaySignalId;
            if (logicType == LogicType.Horizontal)
                return MsrSatelliteDishService.GetRackIc10RelayHorizontalDeg(ReferenceId, _ic10RelaySignalId);
            if (logicType == LogicType.Vertical)
                return MsrSatelliteDishService.GetRackIc10RelayVerticalDeg(ReferenceId, _ic10RelaySignalId);
            if (logicType == LogicType.SignalStrength)
                return MsrSatelliteDishService.GetRackIc10SiteSignalPct(ReferenceId);
            if (logicType == LogicType.StackSize)
                return GetStackSize();
            return base.GetLogicValue(logicType);
        }

        public override void SetLogicValue(LogicType logicType, double value)
        {
            if (logicType == LogicType.On)
            {
                OnServer.Interact(InteractOnOff, value > 0.5 ? 1 : 0, false);
                return;
            }
            if (logicType == LogicType.SignalID)
            {
                int id = Mathf.RoundToInt((float)value);
                int maxId = Math.Max(1, MsrSatelliteDishService.ActiveRelayCount);
                _ic10RelaySignalId = (id >= 1 && id <= maxId) ? id : Math.Min(2, maxId);
                return;
            }
            base.SetLogicValue(logicType, value);
        }

        private void EnsureBoardRefs()
        {
            if (RailOrigin == null)
                RailOrigin = transform.Find("RailBoardOrigin");
            if (RailSurfaceCollider == null && RailOrigin != null)
                RailSurfaceCollider = RailOrigin.GetComponentInChildren<BoxCollider>(includeInactive: true);
        }
    }

    // =========================================================================
    // 2. BASE RACK-MOUNTED UNIT (LibConstruct IPlacementBoardStructure)
    //    Shared by Datacenter Servers, Blanking Plates, and future Rack Logic units.
    // =========================================================================
    public class MsrRackUnit : Structure, IPlacementBoardStructure
    {
        private const ushort NetFlagUnitGroup = 512;

        public PlacementBoard Board { get; set; }
        public PlacementBoard.BoardCell[] BoardCells { get; set; }
        public int SpanUnits = 1;
        public MsrDynamicLedGroup LedGroup;

        /// <summary>
        /// Optional Server Group / Cluster name (used by 2U Compute &amp; 2U Storage Servers for pooled Contract allocation).
        /// Empty string means Unassigned. Persists in SaveData, Multiplayer Join, and Portable Compute Server packing!
        /// </summary>
        public string GroupName = string.Empty;

        private bool _capacityCacheValid;
        private MsrUnitCapacity _cachedCapacity;

        public void InvalidateCapacityCache() => _capacityCacheValid = false;

        internal MsrUnitCapacity GetCachedCapacity()
        {
            if (!_capacityCacheValid)
            {
                _cachedCapacity = MsrHardwareSpecs.ComputeUnitCapacityUncached(this);
                _capacityCacheValid = true;
            }
            return _cachedCapacity;
        }

        public void SetGroupName(string rawGroup) => SetGroupName(rawGroup, preserveStoragePool: false);

        public void SetGroupName(string rawGroup, bool preserveStoragePool)
        {
            string nextGroup = MsrServerGroups.CanBelongToGroup(this)
                ? MsrServerGroups.SanitizeGroupName(rawGroup)
                : string.Empty;
            if (!preserveStoragePool && !string.Equals(GroupName, nextGroup, StringComparison.OrdinalIgnoreCase))
            {
                MsrStorageArrayState arr = MsrHypervisorContext.GetStorageArrayState(ReferenceId);
                if (arr != null && !string.IsNullOrEmpty(arr.PoolName))
                {
                    arr.PoolName = string.Empty;
                    MsrHypervisorContext.RequestImmediateNetworkSync();
                }
            }
            GroupName = nextGroup;
            MsrHypervisorContext.RdEvacuatedStorageRefIds.Remove(ReferenceId);
            MsrRack12U.BumpHardwareRevision();
            if (NetworkManager.IsServer)
                NetworkUpdateFlags |= NetFlagUnitGroup;
        }

        public override string GetStationpediaCategoryKey() => MsrRack12U.StationpediaCategoryKey;
        public override string GetStationpediaCategory() => MsrRack12U.ResolveStationpediaCategory();

        public override void Awake()
        {
            base.Awake();
            BoardStructureHooks.Awake(this);
            ApplyBoardCellBounds();
            VanillaKitbash.ApplyMatteHullToThing(this);
        }

        public override bool CanCacheRenderer(Renderer selectedRenderer)
        {
            if (selectedRenderer != null)
            {
                string n = selectedRenderer.gameObject.name;
                if (n == "DynamicLeds" || n == "ShadowProxy")
                    return false;
            }
            return base.CanCacheRenderer(selectedRenderer);
        }

        public override ShadowCastingMode GetShadowCastingMode() => ShadowCastingMode.Off;

        public override Material SelectColorSwatchMaterial(bool emissive)
        {
            Material mat = base.SelectColorSwatchMaterial(emissive);
            return emissive ? mat : VanillaKitbash.GetPaintMaterial(mat, CustomColor);
        }

        public override void SetCustomColor(int index, bool emissive = false)
        {
            base.SetCustomColor(index, emissive);
            if (!emissive) VanillaKitbash.ApplyMatteHullToThing(this);
            MsrRack12U.BumpHardwareRevision();
        }

        public override void SetCustomColor(bool emissive)
        {
            base.SetCustomColor(emissive);
            if (!emissive) VanillaKitbash.ApplyMatteHullToThing(this);
            MsrRack12U.BumpHardwareRevision();
        }

        internal bool TryGetMountedRack(out MsrRack12U rack)
        {
            if (Board is RackRailBoard rb && rb.Origin != null)
            {
                rack = rb.Origin.GetComponentInParent<MsrRack12U>();
                return rack != null && !rack.IsBeingDestroyed;
            }
            rack = null;
            return false;
        }

        internal bool IsHostedRackOnline()
        {
            return TryGetMountedRack(out MsrRack12U rack) && rack.IsEffectivelyOnline;
        }

        public virtual void SetPowerVisual(bool lit)
        {
            SetStatusVisuals(powerLit: lit, busyLit: false, warnLit: false);
        }

        /// <summary>
        /// Drives steady live per-channel status LEDs on mounted servers:
        ///   - Green: Power / Online
        ///   - Cyan:  Active workload / SAN / Network traffic
        ///   - Amber: Real warning (CPU contention, degraded VM, SAN >85% / stalled, LAN shortfall, or warm/throttling rack)
        /// </summary>
        public virtual void SetStatusVisuals(bool powerLit, bool busyLit, bool warnLit)
        {
            if (LedGroup == null)
                LedGroup = GetComponentInChildren<MsrDynamicLedGroup>(includeInactive: true);
            if (LedGroup == null) return;

            if (!powerLit)
                LedGroup.SetLit(false);
            else
                LedGroup.SetChannels(green: true, cyan: busyLit, amber: warnLit, red: false);
        }

        /// <summary>
        /// Overrides all bezel LEDs with the enterprise UID Locate beacon pulse.
        /// </summary>
        public virtual void SetLocateVisual(bool blinkOn)
        {
            if (LedGroup == null)
                LedGroup = GetComponentInChildren<MsrDynamicLedGroup>(includeInactive: true);
            LedGroup?.SetChannels(green: blinkOn, cyan: blinkOn, amber: blinkOn, red: blinkOn);
        }

        /// <summary>
        /// Called by parent MsrRack12U during LED sync; containers (such as 4U Blade Enclosures)
        /// override this to also drive per-blade status &amp; individual blade UID Locate beacons.
        /// </summary>
        public virtual void SyncRackLedState(
            bool serversLit, bool rackThermalWarn, bool locateUnitMode, long locateUnitRefId, bool locateBlink)
        {
            bool isLocatedUnit = locateUnitMode && locateUnitRefId == ReferenceId;
            if (isLocatedUnit)
            {
                SetLocateVisual(locateBlink);
            }
            else if (!serversLit)
            {
                SetStatusVisuals(powerLit: false, busyLit: false, warnLit: false);
            }
            else
            {
                byte flags = MsrHypervisorEngine.GetUnitLedFlags(ReferenceId);
                bool busy = (flags & MsrHypervisorEngine.LedFlagBusy) != 0;
                bool maint = (flags & MsrHypervisorEngine.LedFlagMaint) != 0;
                bool warn = (flags & MsrHypervisorEngine.LedFlagWarn) != 0 || maint || rackThermalWarn;
                SetStatusVisuals(powerLit: true, busyLit: busy, warnLit: warn);
            }
        }

        /// <summary>
        /// Critical: Thing.CachePrefabBounds() normally overwrites Bounds with the full 0.78m visual
        /// mesh renderer bounds, which overflows LibConstruct's 1-column U-rail board cells!
        /// Always restore exact 1U / 2U / 4U LibConstruct cell-reservation bounds right after caching.
        /// </summary>
        public override void CachePrefabBounds()
        {
            base.CachePrefabBounds();
            ApplyBoardCellBounds();
        }

        protected virtual void ApplyBoardCellBounds()
        {
            // Full server width (covering left/right handles) + exact 1U/2U/4U vertical height so LibConstruct
            // reserves exact U-cells while Stationeers' highlight box cleanly frames the whole front & handles!
            if (SpanUnits >= 2)
            {
                float fullD = Models.RackSpecs.ComputeServerDepth + 0.04f;
                Bounds = new Bounds(
                    new Vector3(0f, Models.RackSpecs.UnitPitch * ((SpanUnits - 1) * 0.5f), fullD * 0.5f - 0.04f),
                    new Vector3(Models.RackSpecs.ServerEarWidth, Models.RackSpecs.UnitPitch * (SpanUnits - 0.22f), fullD));
            }
            else
            {
                float fullD = Models.RackSpecs.NetworkUnitDepth + 0.02f;
                Bounds = new Bounds(
                    new Vector3(0f, 0f, fullD * 0.5f - 0.03f),
                    new Vector3(Models.RackSpecs.ServerEarWidth, Models.RackSpecs.UnitPitch * 0.78f, fullD));
            }
        }

        public override CanConstructInfo CanConstruct()
        {
            ApplyBoardCellBounds();

            // Guard against stale/destroyed PlacementBoard references left on persistent construction cursors
            // across scene reloads or when LibConstruct's UpdatePlacement returns early on an incompatible board!
            if (Board != null && Board.Origin == null)
                Board = null;

            PlacementBoard activeBoard = IsCursor ? PlacementBoard.CursorBoard : Board;
            if (activeBoard != null && activeBoard.Origin == null)
            {
                if (IsCursor && PlacementBoard.CursorBoard == activeBoard)
                    PlacementBoard.CursorBoard = null;
                activeBoard = null;
            }

            if (activeBoard is IMsrCustomMountBoard customBoard)
                return customBoard.ValidateMount(this);

            if (IsCursor)
                Board = activeBoard;

            return BoardStructureHooks.CanConstruct(this);
        }

        public override void OnRenamed()
        {
            base.OnRenamed();
            GetComponentInChildren<MsrLabellerNameplate>(includeInactive: true)?.RefreshText(force: true);
            MsrRack12U.BumpHardwareRevision();
        }

        public override DelayedActionInstance AttackWith(Attack attack, bool doAction = true)
        {
            if (UI.MsrLaptopBridge.TryHandleLaptopRackTap(this, attack, doAction, out DelayedActionInstance laptopAction))
                return laptopAction;
            if (!(this is MsrBlankingPlate) &&
                DiegeticLabelKit.TryHandleLabellerAttack(this, attack, doAction, out DelayedActionInstance labelAction))
            {
                return labelAction;
            }
            return base.AttackWith(attack, doAction);
        }

        protected override CanConstructInfo CanDeconstruct()
        {
            return CanConstructInfo.ValidPlacement;
        }

        public override void OnDeregistered()
        {
            if (Board != null)
                BoardStructureHooks.OnDeregistered(this);
            base.OnDeregistered();
        }

        public override void OnFinishedLoad()
        {
            base.OnFinishedLoad();
            InvalidateCapacityCache();
            if (!IsCursor)
            {
                if (Board != null)
                    OnMountedToBoard(Board);
                VanillaKitbash.ApplyMatteHullToThing(this);
            }
        }

        public virtual void OnMountedToBoard(PlacementBoard board)
        {
            InvalidateCapacityCache();
            MsrRack12U rack = board is RackRailBoard && board.Origin != null
                ? board.Origin.GetComponentInParent<MsrRack12U>()
                : null;
            bool lit = rack != null && rack.IsEffectivelyOnline;
            SetStatusVisuals(powerLit: lit, busyLit: false, warnLit: false);
            rack?.MarkLedsDirty();
            rack?.MarkShadowProxyDirty();
        }

        public virtual void OnUnmountedFromBoard(PlacementBoard board)
        {
            InvalidateCapacityCache();
            MsrLocateBeacon.ClearIfUnitRemoved(ReferenceId);
            SetStatusVisuals(powerLit: false, busyLit: false, warnLit: false);
            MsrRack12U rack = board is RackRailBoard && board.Origin != null
                ? board.Origin.GetComponentInParent<MsrRack12U>()
                : null;
            rack?.MarkShadowProxyDirty();
        }

        public override ThingSaveData SerializeSave()
        {
            ThingSaveData save = new MsrRackUnitSaveData();
            InitialiseSaveData(ref save);
            var data = (MsrRackUnitSaveData)save;
            if (Board != null)
                data.BoardPlacement = BoardStructureHooks.SerializeSave(this);
            data.GroupName = MsrServerGroups.CanBelongToGroup(this)
                ? MsrServerGroups.SanitizeGroupName(GroupName)
                : string.Empty;
            return data;
        }

        public override void DeserializeSave(ThingSaveData savedData)
        {
            base.DeserializeSave(savedData);
            if (savedData is MsrRackUnitSaveData unitData)
            {
                if (unitData.BoardPlacement != null)
                    BoardStructureHooks.DeserializeSave(this, unitData.BoardPlacement);
                GroupName = MsrServerGroups.CanBelongToGroup(this)
                    ? MsrServerGroups.SanitizeGroupName(unitData.GroupName)
                    : string.Empty;
            }
            InvalidateCapacityCache();
        }

        public override void SerializeOnJoin(RocketBinaryWriter writer)
        {
            base.SerializeOnJoin(writer);
            bool hasBoard = Board != null;
            writer.WriteBoolean(hasBoard);
            if (hasBoard)
                BoardStructureHooks.SerializeOnJoin(writer, this);
            writer.WriteString(MsrServerGroups.CanBelongToGroup(this)
                ? MsrServerGroups.SanitizeGroupName(GroupName)
                : string.Empty);
        }

        public override void DeserializeOnJoin(RocketBinaryReader reader)
        {
            base.DeserializeOnJoin(reader);
            if (reader.ReadBoolean())
                BoardStructureHooks.DeserializeOnJoin(reader, this);
            string grp = reader.ReadString();
            GroupName = MsrServerGroups.CanBelongToGroup(this)
                ? MsrServerGroups.SanitizeGroupName(grp)
                : string.Empty;
            InvalidateCapacityCache();
        }

        public override void BuildUpdate(RocketBinaryWriter writer, ushort networkUpdateType)
        {
            base.BuildUpdate(writer, networkUpdateType);
            if (IsNetworkUpdateRequired(NetFlagUnitGroup, networkUpdateType))
            {
                writer.WriteString(MsrServerGroups.CanBelongToGroup(this)
                    ? MsrServerGroups.SanitizeGroupName(GroupName)
                    : string.Empty);
            }
        }

        public override void ProcessUpdate(RocketBinaryReader reader, ushort networkUpdateType)
        {
            base.ProcessUpdate(reader, networkUpdateType);
            if (IsNetworkUpdateRequired(NetFlagUnitGroup, networkUpdateType))
            {
                string grp = reader.ReadString();
                GroupName = MsrServerGroups.CanBelongToGroup(this)
                    ? MsrServerGroups.SanitizeGroupName(grp)
                    : string.Empty;
            }
        }
    }

    // =========================================================================
    // 3. 1U BLANKING PLATE (Core Rack Airflow Filler)
    // =========================================================================
    public class MsrBlankingPlate : MsrRackUnit { }
}
