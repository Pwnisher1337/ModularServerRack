using System;
using System.Collections.Generic;
using System.Reflection;
using Assets.Scripts;
using Assets.Scripts.Genetics;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Items;
using Assets.Scripts.Objects.Pipes;
using Assets.Scripts.Sound;
using HarmonyLib;
using ModularServerRack.Models;
using ProcMeshKit;
using UnityEngine;
using UnityEngine.Rendering;

namespace ModularServerRack
{
    /// <summary>
    /// Core prefab registration entry point (12U Server Rack, Rack Kit, 1U Blanking Plate, shared builders,
    /// thumbnails, and Stationpedia visibility). Optional submodules extend this partial class
    /// (e.g., Servers/MsrPrefabFactory.Servers.cs, and future Logic/MsrPrefabFactory.Logic.cs).
    /// </summary>
    public static partial class MsrPrefabFactory
    {
        private static bool _registered;
        private static GameObject _prefabRoot;

        // 2x2 SmallGrid offset matching StructureBatteryLarge (12U Rack)
        private static readonly Vector3 Grid2x2Offset = new Vector3(0.25f, 0f, 0.25f);
        // 3x2 SmallGrid offset matching KitchenTableTall (3 cells centered at X=0; 2 cells at Z=+0.25 -> flush with 12U Rack!)
        private static readonly Vector3 Grid3x2Offset = new Vector3(0f, 0f, 0.25f);
        // 2U / 4U unit vertical offsets so local Y=0 sits at the lowest U-cell center and spans upward!
        private static readonly Vector3 Unit2UOffset = new Vector3(0f, RackSpecs.UnitPitch * 0.5f, 0f);
        private static readonly Vector3 Unit4UOffset = new Vector3(0f, RackSpecs.UnitPitch * 1.5f, 0f);

        private static readonly FieldInfo BlockingGridsField =
            typeof(Structure).GetField("blockingGrids", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo WreckagePrefabsField =
            typeof(Device).GetField("wreckagePrefabs", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo SwitchOnOffField =
            typeof(Thing).GetField("switchOnOff", BindingFlags.Instance | BindingFlags.NonPublic);

        public static void EnsureRegistered()
        {
            if (_registered) return;

            var world = WorldManager.Instance;
            if (world == null || world.SourcePrefabs == null || world.SourcePrefabs.Count == 0)
            {
                Debug.LogWarning("[ModularServerRack] WorldManager.SourcePrefabs not ready yet.");
                return;
            }

            var swTotal = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                var swStage = System.Diagnostics.Stopwatch.StartNew();
                VanillaKitbash.Initialize(world.SourcePrefabs);
                long kitbashMs = swStage.ElapsedMilliseconds;
                swStage.Restart();

                UnityMeshBridge.BeginMeshRegistrationCache();

                if (_prefabRoot == null)
                {
                    _prefabRoot = new GameObject("~ModularServerRack_V2_Prefabs");
                    UnityEngine.Object.DontDestroyOnLoad(_prefabRoot);
                    _prefabRoot.SetActive(false); // Keeps Awake() dormant on prefab templates!
                }

                Item wrench = VanillaKitbash.FindPrefab(world.SourcePrefabs, "ItemWrench") as Item;
                Item ironSheets = VanillaKitbash.FindPrefab(world.SourcePrefabs, "ItemIronSheets") as Item;
                Item angleGrinder = VanillaKitbash.FindPrefab(world.SourcePrefabs, "ItemAngleGrinder") as Item;
                Item screwdriver = VanillaKitbash.FindPrefab(world.SourcePrefabs, "ItemScrewdriver") as Item;
                Thing tplBatteryLarge = VanillaKitbash.FindPrefab(world.SourcePrefabs, "StructureBatteryLarge");
                Thing tplLocker = VanillaKitbash.FindPrefab(world.SourcePrefabs, "StructureStorageLocker");
                Thing tplKitBattery = VanillaKitbash.FindPrefab(world.SourcePrefabs, "ItemKitBatteryLarge");
                Thing tplCircuit = VanillaKitbash.FindPrefab(world.SourcePrefabs, "StructureCircuitHousing");
                Thing tplMotherboard = VanillaKitbash.FindPrefab(world.SourcePrefabs, "MotherboardComms")
                    ?? VanillaKitbash.FindPrefab(world.SourcePrefabs, "MotherboardLogic")
                    ?? VanillaKitbash.FindPrefab(world.SourcePrefabs, "ItemMotherboard");
                Thing tplMoboMonitor = VanillaKitbash.FindPrefab(world.SourcePrefabs, "MotherboardLogic")
                    ?? tplMotherboard;
                Thing tplMoboOps = VanillaKitbash.FindPrefab(world.SourcePrefabs, "MotherboardManufacturing")
                    ?? VanillaKitbash.FindPrefab(world.SourcePrefabs, "MotherboardMissionControl")
                    ?? tplMotherboard;
                Thing tplCartridge = VanillaKitbash.FindPrefab(world.SourcePrefabs, "ItemCartridgeConfiguration")
                    ?? VanillaKitbash.FindPrefab(world.SourcePrefabs, "ItemCartridgeAtmos")
                    ?? VanillaKitbash.FindPrefab(world.SourcePrefabs, "ItemCartridgeElectronicReader");

                var allPrefabs = new List<Thing>(40);

                // ------------------------------------------------------------------
                // 1. Core Rack Platform (12U Server Rack + Rack Kit)
                // ------------------------------------------------------------------
                MultiConstructor kitRack = BuildKit(MsrPrefabNames.KitRack12U,
                    KitModels.BuildHardwareKit("ItemKitRack12U", MaterialRole.AccentOrange, KitVariant.RackCrate), tplKitBattery);
                MsrRack12U rack12U = BuildRack12U(world.SourcePrefabs, kitRack, wrench, ironSheets, angleGrinder, tplBatteryLarge, tplLocker);
                kitRack.Constructables.Add(rack12U);

                allPrefabs.Add(kitRack);
                allPrefabs.Add(rack12U);

                // ------------------------------------------------------------------
                // 2. Datacenter Servers Module (Workbench, Compute/Storage/Network, T1..T4 Parts)
                //    Always registered in memory so existing saves stay 100% safe even if disabled;
                //    recipes & F1 Stationpedia visibility follow MsrConfig.EnableDatacenterServers.
                // ------------------------------------------------------------------
                RegisterServerModulePrefabs(
                    allPrefabs,
                    wrench,
                    angleGrinder,
                    screwdriver,
                    tplLocker,
                    tplKitBattery,
                    tplCircuit,
                    tplMotherboard,
                    tplMoboMonitor,
                    tplMoboOps,
                    out MultiConstructor kitServers,
                    out Thing rackMobo);

                // ------------------------------------------------------------------
                // 3. Core 1U Blanking Plate (own stackable item, always available even if Servers off!
                //    Also attached to legacy KitServers so existing pre-overhaul kits keep working.)
                // ------------------------------------------------------------------
                MeshData blankingData = BlankingPlateModel.Build();
                MultiConstructor itemBlankingPlate = BuildStackableRackUnitItem(
                    MsrPrefabNames.ItemBlankingPlate1U,
                    blankingData,
                    maxQuantity: 10,
                    invScale: 0.45f,
                    mass: 1.5f,
                    handOffset: new Vector3(0f, -0.02f, 0.08f),
                    tplKitBattery);
                MsrBlankingPlate blankingPlate = BuildSimpleRackUnit<MsrBlankingPlate>(
                    MsrPrefabNames.BlankingPlate1U, blankingData, spanU: 1, itemBlankingPlate, wrench, tplCircuit);
                itemBlankingPlate.Constructables.Add(blankingPlate);
                kitServers?.Constructables.Add(blankingPlate);
                allPrefabs.Add(itemBlankingPlate);
                allPrefabs.Add(blankingPlate);

                // ------------------------------------------------------------------
                // 3B. Server Diagnostic Tablet Cartridge (Handheld Tablet / AdvancedTablet)
                // ------------------------------------------------------------------
                Thing diagCartridge = BuildDiagnosticCartridge(tplCartridge);
                if (diagCartridge != null)
                    allPrefabs.Add(diagCartridge);

                int sharedMeshes = UnityMeshBridge.SharedMeshCacheHits;
                UnityMeshBridge.EndMeshRegistrationCache();
                long prefabsMs = swStage.ElapsedMilliseconds;
                swStage.Restart();

                // ------------------------------------------------------------------
                // 4. Render crisp 256x256 (4x MSAA) 3D thumbnails in a single shared studio,
                //    sharing identical sprites between matching handheld Item <-> Structure pairs!
                // ------------------------------------------------------------------
                var thumbShareSourceByTarget = new Dictionary<Thing, Thing>(16);
                for (int i = 0; i < allPrefabs.Count; i++)
                {
                    Thing p = allPrefabs[i];
                    if (p is MultiConstructor mc &&
                        (p is MsrStackableRackUnitKit || p is MsrPortableComputeServer || p is MsrPortableComputeServer1U || p is MsrComputeBladeItem) &&
                        mc.Constructables != null && mc.Constructables.Count == 1 && mc.Constructables[0] != null)
                    {
                        thumbShareSourceByTarget[mc.Constructables[0]] = mc;
                    }
                }

                int thumbsRendered = 0;
                int thumbsShared = 0;
                VanillaKitbash.BeginThumbnailBatch();
                try
                {
                    for (int i = 0; i < allPrefabs.Count; i++)
                    {
                        Thing p = allPrefabs[i];
                        if (p == null) continue;

                        p.HideInStationpedia = !MsrConfig.IsPrefabModuleEnabled(p.PrefabName) ||
                                               (p is MsrBladeAssemblyUnit) ||
                                               string.Equals(p.PrefabName, MsrPrefabNames.KitServers, StringComparison.Ordinal);

                        if ((p != rackMobo && !(p is UI.MsrRackControlMotherboard)) || p.Thumbnail == null)
                        {
                            Sprite thumb = null;
                            if (thumbShareSourceByTarget.TryGetValue(p, out Thing srcThing) && srcThing != null && srcThing.Thumbnail != null)
                            {
                                thumb = srcThing.Thumbnail;
                                thumbsShared++;
                            }
                            else
                            {
                                bool isWorkbench = p.PrefabName == MsrPrefabNames.Workbench || p.PrefabName == MsrPrefabNames.BladeWorkbench;
                                float yaw = p is MsrRack12U ? 30f : (isWorkbench ? 34f : 28f);
                                float pitch = p is MsrRack12U ? 14f : (isWorkbench ? 28f : 22f);
                                thumb = VanillaKitbash.RenderThumbnail(p.gameObject, yaw, pitch);
                                thumbsRendered++;
                            }

                            AssignThumbnail(p, thumb);
                            if (p is Structure st && st.BuildStates != null)
                            {
                                for (int b = 0; b < st.BuildStates.Count; b++)
                                    if (st.BuildStates[b] != null) st.BuildStates[b].Thumbnail = thumb;
                            }
                        }

                        AddIfMissing(world.SourcePrefabs, p);
                    }
                }
                finally
                {
                    VanillaKitbash.EndThumbnailBatch();
                }

                long thumbsMs = swStage.ElapsedMilliseconds;
                swTotal.Stop();

                Prefab.OnPrefabsLoaded += RunStartupAudit;
                _registered = true;
                Debug.Log(
                    $"[ModularServerRack] Registered {allPrefabs.Count} pure-C# procedural prefabs in {swTotal.ElapsedMilliseconds} ms " +
                    $"(kitbash={kitbashMs} ms, prefabs={prefabsMs} ms, thumbs={thumbsMs} ms [{thumbsRendered} rendered, {thumbsShared} shared], " +
                    $"sharedMeshes={sharedMeshes}, ServersEnabled={MsrConfig.EnableDatacenterServers})!");
            }
            catch (Exception ex)
            {
                UnityMeshBridge.EndMeshRegistrationCache();
                VanillaKitbash.EndThumbnailBatch();
                Debug.LogError($"[ModularServerRack] Prefab registration failed: {ex}");
            }
        }

        // =====================================================================
        // CORE BUILDER: 12U FULL SERVER RACK (2-Stage Construction + Live Nameplate + Dynamic LEDs)
        // =====================================================================
        private static MsrRack12U BuildRack12U(
            IReadOnlyList<Thing> sourcePrefabs,
            MultiConstructor kit,
            Item wrench,
            Item ironSheets,
            Item angleGrinder,
            Thing tplBattery,
            Thing tplAudio)
        {
            MeshData data = ServerRackModel.Build();
            MeshData skeletonData = ServerRackModel.BuildSkeleton();
            Bounds bounds = UnityMeshBridge.ToUnityBounds(data.ComputeBounds(), Grid2x2Offset);

            var go = CreatePrefabGo(MsrPrefabNames.Rack12U, tplBattery);
            var rack = go.AddComponent<MsrRack12U>();
            InitCommonThing(rack, MsrPrefabNames.Rack12U, bounds, tplAudio ?? tplBattery);

            // Match StructureBatteryLarge 2x2 SmallGrid floor placement & horizontal-only Y rotation
            // (AllowedRotations MUST include Wall bit on upright Grid structures so InventoryManager never pitches it -90° onto its face!)
            rack.GridSize = 0.5f;
            rack.GridOffset = 0.25f;
            rack.RotationAxis = RotationAxis.Y;
            rack.AllowedRotations = AllowedRotations.All;
            rack.StructureCollisionType = CollisionType.BlockCustom;
            rack.SmallCollisionType = (SmallGridBlock)23;
            rack.BoundsGridRatio = 0.78f;
            rack.BoundsGridAddHeight = 0.4f;
            rack.structureRenderMode = StructureRenderMode.Standard;
            rack.UsedPower = 25f; // Phase 1 standby indicator draw (dynamic VM watts come in Phase 2)

            rack.BuildStates = new List<BuildState>();
            rack.BrokenBuildStates = new List<BrokenBuildState>();
            rack.OpenEnds = new List<Connection>();
            rack.RepairTools = new ToolBasic();
            BlockingGridsField?.SetValue(rack, Array.Empty<Vector3>());
            WreckagePrefabsField?.SetValue(rack, Array.Empty<Wreckage>());

            // Stage 0 Skeleton child (inactive on prefab so RenderThumbnail & BuildMergedBlueprint show completed Rack!)
            var skeletonGo = new GameObject("BuildState00");
            skeletonGo.transform.SetParent(go.transform, worldPositionStays: false);
            skeletonGo.layer = go.layer;
            MeshRenderer skeletonMr = UnityMeshBridge.AttachMesh(skeletonGo, skeletonData, Grid2x2Offset, out _);
            skeletonGo.SetActive(false);

            // Stage 1 Completed chassis (ShadowCastingMode.Off; lightweight 60-tri ShadowProxy casts exact silhouette!)
            MeshRenderer completedMr = UnityMeshBridge.AttachModelWithDynamicLeds(
                go, data, Grid2x2Offset, out Mesh bodyMesh, out MsrDynamicLedGroup rackLeds,
                initialLit: false, bodyShadowMode: ShadowCastingMode.Off);
            rack.LedGroup = rackLeds;

            // Structural outer shell colliders derived from RackSpecs (exact corner post width so Server ears & handles are never blocked!)
            float colBottom = RackSpecs.BaseDeckTopY;
            float colTop = RackSpecs.RackHeight - RackSpecs.TopCapHeight;
            float colH = colTop - colBottom;
            float colMidY = (colBottom + colTop) * 0.5f;
            float capMidY = RackSpecs.RackHeight - RackSpecs.TopCapHeight * 0.5f;
            float hw = RackSpecs.RackWidth * 0.5f;
            float hd = RackSpecs.RackDepth * 0.5f;
            float postColW = RackSpecs.PostWidth - 0.004f; // Inner face stays clear outside +-0.386m server ears

            // Single-submesh GPU-instanced ShadowsOnly hull (starts with empty-rack mask 0; MsrRack12U swaps in
            // the cached occupancy-matched mesh automatically as servers/blanking plates are mounted or removed!)
            Mesh emptyShadowMesh = UnityMeshBridge.GetOrCreateRackShadowProxyMesh(0L, Grid2x2Offset);
            GameObject shadowProxyGo = UnityMeshBridge.AttachShadowProxyMesh(go, emptyShadowMesh);

            Collider boxBase = UnityMeshBridge.AddBoxCollider(go, "ColBase", new Vector3(0.25f, RackSpecs.BaseDeckTopY * 0.5f, 0.25f), new Vector3(RackSpecs.RackWidth, RackSpecs.BaseDeckTopY, 0.88f));
            Collider boxTop = UnityMeshBridge.AddBoxCollider(go, "ColTop", new Vector3(0.25f, capMidY, 0.25f), new Vector3(RackSpecs.RackWidth, RackSpecs.TopCapHeight, RackSpecs.RackDepth));
            Collider boxLeft = UnityMeshBridge.AddBoxCollider(go, "ColLeft", new Vector3(0.25f - (hw - postColW * 0.5f), colMidY, 0.25f), new Vector3(postColW, colH, RackSpecs.RackDepth));
            Collider boxRight = UnityMeshBridge.AddBoxCollider(go, "ColRight", new Vector3(0.25f + (hw - postColW * 0.5f), colMidY, 0.25f), new Vector3(postColW, colH, RackSpecs.RackDepth));
            Collider boxRear = UnityMeshBridge.AddBoxCollider(go, "ColRear", new Vector3(0.25f, colMidY, 0.25f + hd - 0.03f), new Vector3(RackSpecs.RackWidth - postColW * 2f, colH, 0.06f));

            var frameColliders = new List<Collider> { boxBase, boxLeft, boxRight, boxRear };
            var completedColliders = new List<Collider> { boxBase, boxTop, boxLeft, boxRight, boxRear };

            // LibConstruct 12U Rail PlacementBoard Origin (local Y=0 = center of U0!)
            var boardOriginGo = new GameObject("RailBoardOrigin");
            boardOriginGo.transform.SetParent(go.transform, worldPositionStays: false);
            boardOriginGo.transform.localPosition = new Vector3(
                Grid2x2Offset.x,
                RackSpecs.RailBottomY + RackSpecs.UnitPitch * 0.5f,
                Grid2x2Offset.z + RackSpecs.ServerFrontFaceZ);
            boardOriginGo.transform.localRotation = Quaternion.identity;
            boardOriginGo.layer = go.layer;

            // Front 12U click target surface recessed 2.5cm behind mounted server faceplates so mounted
            // servers & handles ALWAYS win raycasts over empty rail slots behind them!
            var railColGo = new GameObject("RailSurfaceCollider");
            railColGo.transform.SetParent(boardOriginGo.transform, worldPositionStays: false);
            railColGo.layer = go.layer;
            var railCol = railColGo.AddComponent<BoxCollider>();
            railCol.isTrigger = false;
            railCol.center = new Vector3(0f, (RackSpecs.TotalUnits - 1) * RackSpecs.UnitPitch * 0.5f, 0.065f);
            railCol.size = new Vector3(RackSpecs.RailOpeningWidth, RackSpecs.TotalUnits * RackSpecs.UnitPitch - 0.006f, 0.08f);
            completedColliders.Add(railCol);

            rack.RailOrigin = boardOriginGo.transform;
            rack.RailSurfaceCollider = railCol;

            var frameLinkedObjects = new List<GameObject> { skeletonGo };
            var completedLinkedObjects = new List<GameObject>();
            if (rackLeds != null) completedLinkedObjects.Add(rackLeds.gameObject);
            if (shadowProxyGo != null) completedLinkedObjects.Add(shadowProxyGo);

            // Native Stationeers glowing animated Power Switch (cloned live from BatteryLarge / TransformerSmall)
            // Mounted horizontally inside the right side of the 0.748m recessed fascia:
            // SwitchBaseNoShadow back sits at localY = -0.01002 (* 0.64 = +6.41mm into +Z), so Z = -hd - 0.0105f
            // embeds the bezel back 0.9mm cleanly into the -hd - 0.0050 dark cavity backing (zero air gap!)
            // while aligning the bezel front (-hd - 0.0097) flush with the nameplate & pilot lamp collars.
            float fasciaY = capMidY - 0.002f;
            const float switchLocalZOffset = -0.0105f;
            BoxCollider swCol;
            if (VanillaKitbash.TryCloneVanillaPowerSwitch(
                    sourcePrefabs,
                    rack,
                    new Vector3(Grid2x2Offset.x + 0.295f, fasciaY, Grid2x2Offset.z - hd + switchLocalZOffset),
                    Quaternion.AngleAxis(90f, Vector3.forward) * Quaternion.Euler(90f, 180f, 0f),
                    Vector3.one * 0.64f,
                    out Objects.SwitchOnOff clonedSwitch,
                    out BoxCollider clonedCol))
            {
                SwitchOnOffField?.SetValue(rack, clonedSwitch);
                swCol = clonedCol;
                completedLinkedObjects.Add(clonedSwitch.gameObject);
            }
            else
            {
                // Headless / fallback trigger collider
                var swGo = new GameObject("SwitchOnOff");
                swGo.transform.SetParent(go.transform, worldPositionStays: false);
                swGo.transform.localPosition = new Vector3(Grid2x2Offset.x + 0.295f, fasciaY, Grid2x2Offset.z - hd + switchLocalZOffset);
                swGo.layer = go.layer;
                swCol = swGo.AddComponent<BoxCollider>();
                swCol.isTrigger = true;
                swCol.center = Vector3.zero;
                swCol.size = new Vector3(0.06f, 0.065f, 0.05f);
                completedLinkedObjects.Add(swGo);
            }

            // Live Stationeers Labeller Nameplate mounted on the anodized LabelPlate inside the recessed top fascia!
            GameObject headerNameplateGo = DiegeticLabelKit.AttachLabellerNameplate(
                rack, go.transform, "HeaderNameplate", "RACK 12U",
                new Vector3(Grid2x2Offset.x - 0.175f, fasciaY + 0.005f, Grid2x2Offset.z - hd - 0.0110f),
                Quaternion.identity, 0.27f, 0.021f, Color.black, emissiveInk: false);
            if (headerNameplateGo != null) completedLinkedObjects.Add(headerNameplateGo);

            // Above-floor rear base silkscreen port legends ("PWR" / "DATA") visible in both Stage 0 and Stage 1
            float plateY = (RackSpecs.SubfloorHeight + RackSpecs.BaseDeckTopY) * 0.5f;
            float rearLabelZ = Grid2x2Offset.z + 0.4946f;
            GameObject rearPwrLabel = DiegeticLabelKit.AttachStaticText(
                go.transform, go.layer, "RearPwrLabel", "PWR",
                new Vector3(Grid2x2Offset.x - 0.25f, plateY, rearLabelZ),
                Quaternion.Euler(0f, 180f, 0f), 0.095f, 0.016f, Color.black, emissiveInk: false);
            if (rearPwrLabel != null) { frameLinkedObjects.Add(rearPwrLabel); completedLinkedObjects.Add(rearPwrLabel); }

            GameObject rearDataLabel = DiegeticLabelKit.AttachStaticText(
                go.transform, go.layer, "RearDataLabel", "DATA",
                new Vector3(Grid2x2Offset.x + 0.25f, plateY, rearLabelZ),
                Quaternion.Euler(0f, 180f, 0f), 0.095f, 0.016f, Color.black, emissiveInk: false);
            if (rearDataLabel != null) { frameLinkedObjects.Add(rearDataLabel); completedLinkedObjects.Add(rearDataLabel); }

            // Wire full vanilla Device OnOff + Powered + Error state interactables so clicking the switch
            // toggles power, animates/glows green when powered, plays click audio, and updates logic networks!
            var swInter = new Interactable
            {
                StringKey = "OnOff",
                StringHash = Interactable.OnOffState,
                Parent = rack,
                ParentInteractableIndex = -1,
                Collider = swCol,
                Bounds = new Bounds(swCol.center, swCol.size),
                Action = InteractableType.OnOff,
                JoinInProgressSync = true,
                CanKeyInteract = true
            };
            var poweredInter = new Interactable
            {
                StringKey = "Powered",
                StringHash = Interactable.PoweredState,
                Parent = rack,
                ParentInteractableIndex = -1,
                Collider = null,
                Bounds = default,
                Action = InteractableType.Powered,
                JoinInProgressSync = true,
                Layer = 1,
                CanKeyInteract = false
            };
            var errorInter = new Interactable
            {
                StringKey = "Error",
                StringHash = Interactable.ErrorState,
                Parent = rack,
                ParentInteractableIndex = -1,
                Collider = null,
                Bounds = default,
                Action = InteractableType.Error,
                JoinInProgressSync = true,
                Layer = 0,
                CanKeyInteract = false
            };
            rack.Interactables.Add(swInter);
            rack.Interactables.Add(poweredInter);
            rack.Interactables.Add(errorInter);
            rack.CacheStates(cacheInteractables: true);

            // Live-cropped native Stationeers Power Connector (StructureAreaPowerControl) & Logic/Data Connector
            // (StructureCableAnalysizer), aligned millimeter-flush to floor cables at Y=0, Z=0.750!
            GameObject powerLugGo = VanillaKitbash.TryAttachVanillaPowerConnector(
                sourcePrefabs, go.transform, go.layer, new Vector3(0.0f, 0.0f, 0.750f), Quaternion.identity);
            if (powerLugGo != null) { frameLinkedObjects.Add(powerLugGo); completedLinkedObjects.Add(powerLugGo); }

            GameObject dataLugGo = VanillaKitbash.TryAttachVanillaDataConnector(
                sourcePrefabs, go.transform, go.layer, new Vector3(0.5f, 0.0f, 0.750f), Quaternion.identity);
            if (dataLugGo != null) { frameLinkedObjects.Add(dataLugGo); completedLinkedObjects.Add(dataLugGo); }

            // Two distinct SmallGrid rear cable connections (matching StructureBatteryLarge rear row):
            //   Rear-Left  (0.0, 0, 0.824): Heavy Power Input
            //   Rear-Right (0.5, 0, 0.824): Data / Logic Network Port
            Connection pwrConn = UnityMeshBridge.AddExternalCablePort(
                rack, "PowerConnection",
                new Vector3(0.0f, 0.0f, 0.824f), Vector3.back,
                0.12f,
                NetworkType.Power, ConnectionRole.Input, completedColliders);
            if (pwrConn?.Collider != null) frameColliders.Add(pwrConn.Collider);

            Connection dataConn = UnityMeshBridge.AddExternalCablePort(
                rack, "DataConnection",
                new Vector3(0.5f, 0.0f, 0.824f), Vector3.back,
                0.12f,
                NetworkType.Data, ConnectionRole.None, completedColliders);
            if (dataConn?.Collider != null) frameColliders.Add(dataConn.Collider);

            // 2-Stage Stationeers Construction:
            //   Stage 0: Kit -> Bare structural frame + floor pedestal + rear lugs (Wrench to pack back up)
            //   Stage 1: 2x Iron Sheets -> Full enclosed cabinet, top header, backplane, switch & U-rails (Angle Grinder to strip)
            if (ironSheets != null)
            {
                BuildState bs0 = UnityMeshBridge.CreateSafeBuildState(skeletonMr, frameColliders, kit, wrench);
                bs0.LinkedGameObjects.AddRange(frameLinkedObjects);
                rack.BuildStates.Add(bs0);

                BuildState bs1 = UnityMeshBridge.CreateSafeBuildState(completedMr, completedColliders, ironSheets, angleGrinder ?? wrench);
                bs1.Tool.EntryQuantity = 2;
                bs1.Tool.EntryTime = 0.75f;
                bs1.Tool.ExitTime = 1.0f;
                // NOTE: Do NOT duplicate swInter/poweredInter/errorInter into bs1.Interactables!
                // Unity deep-clones BuildState.Interactables separately from Thing.Interactables, so
                // Structure.UpdateStateVisualizer() on load would overwrite deserialized OnOff/Powered states with 0!
                // Switch visibility & clickability during Stage 0 is already gated by bs1.LinkedGameObjects + completedColliders.
                bs1.LinkedGameObjects.AddRange(completedLinkedObjects);
                rack.BuildStates.Add(bs1);
            }
            else
            {
                BuildState bs = UnityMeshBridge.CreateSafeBuildState(completedMr, completedColliders, kit, wrench);
                bs.LinkedGameObjects.AddRange(completedLinkedObjects);
                rack.BuildStates.Add(bs);
            }

            // Full-assembly 1:1 merged Blueprint hologram (includes chassis + horizontal SwitchOnOff + rear vanilla Power/Data lugs!)
            rack.Blueprint = DynamicVisualKit.BuildMergedBlueprint(MsrPrefabNames.Rack12U, go, bounds, bodyMesh, _prefabRoot.transform);
            rack.BlueprintOrientVector = Vector3.zero; // Matches StructureBatteryLarge (no giant floating arrow)
            return rack;
        }

        // =====================================================================
        // CORE BUILDER: SIMPLE 1U RACK UNITS (Blanking Plate, future simple rack trays)
        // =====================================================================
        private static T BuildSimpleRackUnit<T>(
            string prefabName,
            MeshData data,
            int spanU,
            MultiConstructor kit,
            Item wrench,
            Thing tplAudio,
            string badgeText = null,
            Vector3 badgePos = default,
            Vector2 badgeSize = default)
            where T : MsrRackUnit
        {
            var go = CreatePrefabGo(prefabName, tplAudio);
            var unit = go.AddComponent<T>();
            unit.SpanUnits = spanU;

            Bounds libBounds = new Bounds(Vector3.zero, new Vector3(0.08f, RackSpecs.UnitPitch * 0.78f, 0.08f));
            InitCommonThing(unit, prefabName, libBounds, tplAudio);
            InitRackUnitDefaults(unit);

            MeshRenderer mr = UnityMeshBridge.AttachModelWithDynamicLeds(
                go, data, Vector3.zero, out Mesh mesh, out MsrDynamicLedGroup ledGroup,
                initialLit: false, bodyShadowMode: ShadowCastingMode.Off);
            unit.LedGroup = ledGroup;

            GameObject badgeGo = null;
            if (!string.IsNullOrEmpty(badgeText))
            {
                badgeGo = DiegeticLabelKit.AttachStaticText(
                    go.transform, go.layer, "ModelBadge", badgeText,
                    badgePos, Quaternion.identity, badgeSize.x, badgeSize.y, Color.black, emissiveInk: false);
            }

            Bounds visualBounds = UnityMeshBridge.ToUnityBounds(data.ComputeBounds(), Vector3.zero);
            var colliders = new List<Collider>
            {
                UnityMeshBridge.AddBoxCollider(go, "ColFrontEars", new Vector3(0f, 0f, -0.004f), new Vector3(RackSpecs.ServerEarWidth, RackSpecs.Unit1UHeight, 0.048f)),
                UnityMeshBridge.AddBoxCollider(go, "ColBody", visualBounds.center, visualBounds.size)
            };

            BuildState bs = UnityMeshBridge.CreateSafeBuildState(mr, colliders, kit, wrench);
            if (ledGroup != null) bs.LinkedGameObjects.Add(ledGroup.gameObject);
            if (badgeGo != null) bs.LinkedGameObjects.Add(badgeGo);
            unit.BuildStates.Add(bs);

            unit.Blueprint = DynamicVisualKit.BuildMergedBlueprint(prefabName, go, visualBounds, mesh, _prefabRoot.transform);
            return unit;
        }

        private static MultiConstructor BuildKit(string prefabName, MeshData data, Thing tplKit)
        {
            Bounds bounds = UnityMeshBridge.ToUnityBounds(data.ComputeBounds(), Vector3.zero);
            var go = CreatePrefabGo(prefabName, tplKit);
            var kit = go.AddComponent<MultiConstructor>();
            InitCommonThing(kit, prefabName, bounds, tplKit);

            kit.SlotType = Slot.Class.None;
            kit.SortingClass = SortingClass.Kits;
            kit.MaxQuantity = 10;
            kit.InventoryScale = 0.85f;
            kit.Constructables = new List<Structure>();
            kit.StackedGeneCollections = new List<GeneCollection>();
            AddStackSplitInteractables(kit);

            UnityMeshBridge.AttachMesh(go, data, Vector3.zero, out Mesh mesh);
            UnityMeshBridge.AddBoxCollider(go, "ColKit", bounds.center, bounds.size);
            AttachItemPhysics(kit, mass: 6f);
            kit.Blueprint = UnityMeshBridge.CreateBlueprint(prefabName, bounds, mesh, _prefabRoot.transform);
            return kit;
        }

        /// <summary>
        /// Builds a stackable handheld rack-direct hardware item displaying its actual 3D chassis model
        /// (unlit LEDs, matte hull, optional front nameplate) with zero scroll-wheel kit clutter.
        /// </summary>
        private static MsrStackableRackUnitKit BuildStackableRackUnitItem(
            string prefabName,
            MeshData data,
            int maxQuantity,
            float invScale,
            float mass,
            Vector3 handOffset,
            Thing tplKit,
            string badgeText = null,
            Vector3 badgePos = default,
            Vector2 badgeSize = default)
        {
            Bounds bounds = UnityMeshBridge.ToUnityBounds(data.ComputeBounds(), Vector3.zero);
            var go = CreatePrefabGo(prefabName, tplKit);
            var kit = go.AddComponent<MsrStackableRackUnitKit>();
            InitCommonThing(kit, prefabName, bounds, tplKit);

            kit.SlotType = Slot.Class.None;
            kit.SortingClass = SortingClass.Kits;
            kit.MaxQuantity = maxQuantity;
            kit.InventoryScale = invScale;
            kit.LocalOffSetInHand = handOffset;
            kit.LocalRotationInHand = new Vector3(0f, 90f, 0f);
            kit.Constructables = new List<Structure>();
            kit.StackedGeneCollections = new List<GeneCollection>();
            AddStackSplitInteractables(kit);

            UnityMeshBridge.AttachModelWithDynamicLeds(go, data, Vector3.zero, out Mesh mesh, out _, initialLit: false);
            if (!string.IsNullOrEmpty(badgeText))
            {
                DiegeticLabelKit.AttachStaticText(
                    go.transform, go.layer, "ModelBadge", badgeText,
                    badgePos, Quaternion.identity, badgeSize.x, badgeSize.y, Color.black, emissiveInk: false);
            }
            UnityMeshBridge.AddBoxCollider(go, "ColKit", bounds.center, bounds.size);
            AttachItemPhysics(kit, mass);
            kit.Blueprint = DynamicVisualKit.BuildMergedBlueprint(prefabName, go, bounds, mesh, _prefabRoot.transform);
            return kit;
        }

        // =====================================================================
        // SHARED PREFAB HELPERS (Used by Core, Servers, and future Logic modules)
        // =====================================================================
        private static void AddHardwareSlot(
            Structure owner,
            List<Interactable> outInteractables,
            int index,
            string slotName,
            string displayLabel,
            Vector3 localPos,
            Vector3 triggerSize,
            Vector3 triggerCenter,
            bool startOpen,
            Quaternion? localRot = null)
        {
            var slotGo = new GameObject(slotName);
            slotGo.transform.SetParent(owner.transform, worldPositionStays: false);
            slotGo.transform.localPosition = localPos;
            slotGo.transform.localRotation = localRot ?? Quaternion.identity;
            slotGo.layer = owner.gameObject.layer;

            var trigger = slotGo.AddComponent<BoxCollider>();
            trigger.isTrigger = true;
            trigger.center = triggerCenter;
            trigger.size = triggerSize;
            trigger.enabled = startOpen;

            InteractableType action = (InteractableType)((int)InteractableType.Slot1 + index);

            var slot = new Slot
            {
                StringKey = slotName,
                StringHash = Animator.StringToHash(slotName),
                Type = Slot.Class.None,
                Parent = owner,
                Location = slotGo.transform,
                Collider = trigger,
                Action = action,
                RealWorldScale = true, // Keeps CPU/RAM/GPU/Drive at exact 1:1 physical scale inside the chassis!
                ScaleMultiplier = 1f,
                OccupantCastsShadows = true,
                HidesOccupant = !startOpen,
                IsInteractable = startOpen,
                IsSwappable = true,
                AllowDragging = true,
                OccupantAlwaysVisible = startOpen
            };
            owner.Slots.Add(slot);

            var inter = new Interactable
            {
                StringKey = slotName,
                StringHash = Animator.StringToHash(slotName),
                Parent = owner,
                Collider = trigger,
                Bounds = new Bounds(trigger.center, trigger.size),
                Action = action
            };
            owner.Interactables.Add(inter);
            outInteractables.Add(inter);
        }

        private static void AddStackSplitInteractables(Stackable stackable)
        {
            if (stackable == null || stackable.MaxQuantity <= 1) return;
            if (stackable.Interactables == null)
                stackable.Interactables = new List<Interactable>();

            stackable.Interactables.Add(new Interactable
            {
                Parent = stackable,
                StringKey = "SplitOne",
                StringHash = Animator.StringToHash("SplitOne"),
                Action = InteractableType.Button1,
                ParentInteractableIndex = -1,
                CanKeyInteract = true,
                Layer = 0
            });
            stackable.Interactables.Add(new Interactable
            {
                Parent = stackable,
                StringKey = "SplitHalf",
                StringHash = Animator.StringToHash("SplitHalf"),
                Action = InteractableType.Button2,
                ParentInteractableIndex = -1,
                CanKeyInteract = true,
                Layer = 0
            });
            stackable.CacheStates(cacheInteractables: true);
        }

        private static GameObject CreatePrefabGo(string name, Thing layerSource)
        {
            var go = new GameObject(name);
            go.transform.SetParent(_prefabRoot.transform, worldPositionStays: false);
            go.layer = layerSource != null ? layerSource.gameObject.layer : 0;
            return go;
        }

        private static void InitCommonThing(Thing thing, string prefabName, Bounds bounds, Thing audioSource)
        {
            thing.name = prefabName;
            thing.PrefabName = prefabName;
            thing.PrefabHash = Animator.StringToHash(prefabName);
            thing.ThingTransform = thing.transform;
            thing.Bounds = bounds;
            thing.Thumbnails = Array.Empty<Sprite>();
            thing.PaintableMaterial = VanillaKitbash.PaintableMaterial;
            try
            {
                ColorSwatch defaultGray = GameManager.GetColorSwatch(1); // Official Stationeers industrial Gray
                if (defaultGray != null) thing.CustomColor = defaultGray;
            }
            catch { }

            thing.Slots = new List<Slot>();
            thing.Interactables = new List<Interactable>();
            thing.Renderers = new List<ThingRenderer>();
            thing.Lights = new List<ThingLight>();
            thing.lodFlares = new List<LensFlare>();
            thing.AudioSources = new List<GameAudioSource>();
            thing.AudioEvents = audioSource != null && audioSource.AudioEvents != null
                ? new List<GameAudioEvent>(audioSource.AudioEvents)
                : new List<GameAudioEvent>();
            thing.DamageState = new IndestructableDamageState(thing, thing.ThingHealth);
        }

        private static void InitRackUnitDefaults(MsrRackUnit unit)
        {
            unit.PlacementType = (PlacementSnap)(-1);
            unit.GridSize = RackSpecs.UnitPitch;
            unit.GridOffset = 0f;
            unit.RotationAxis = RotationAxis.Y;
            unit.AllowedRotations = AllowedRotations.All;
            unit.StructureCollisionType = CollisionType.BlockCustom;
            unit.SelectionDisplay = SelectionHighlightMethod.Bounds;
            unit.structureRenderMode = StructureRenderMode.Standard;
            unit.BuildStates = new List<BuildState>();
            unit.BrokenBuildStates = new List<BrokenBuildState>();
            unit.RepairTools = new ToolBasic();
            BlockingGridsField?.SetValue(unit, Array.Empty<Vector3>());
        }

        private static void AttachItemPhysics(DynamicThing item, float mass)
        {
            var rb = item.gameObject.GetComponent<Rigidbody>() ?? item.gameObject.AddComponent<Rigidbody>();
            rb.mass = mass;
            rb.drag = 0.25f;
            rb.angularDrag = 0.5f;
            rb.useGravity = true;
            rb.isKinematic = false;
            item.RigidBody = rb;
        }

        private static void AssignThumbnail(Thing thing, Sprite sprite)
        {
            thing.Thumbnail = sprite;
            thing.Thumbnails = sprite != null ? new[] { sprite } : Array.Empty<Sprite>();
        }

        private static void AddIfMissing(List<Thing> list, Thing prefab)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i] != null && string.Equals(list[i].PrefabName, prefab.PrefabName, StringComparison.Ordinal))
                    return;
            }
            list.Add(prefab);
        }

        private static void RunStartupAudit()
        {
            int ok = 0;
            int missing = 0;
            foreach (string name in MsrPrefabNames.AllPrefabNames())
            {
                if (Prefab.TryFind(name, out Thing t) && t != null && t.Thumbnail != null)
                    ok++;
                else
                {
                    missing++;
                    Debug.LogWarning($"[ModularServerRack] Audit warning: prefab '{name}' missing or missing thumbnail.");
                }
            }
            Debug.Log($"[ModularServerRack] Startup Prefab Audit complete: {ok} verified, {missing} warnings.");
        }
    }

    // =========================================================================
    // STACKABLE RACK-DIRECT HARDWARE ITEM (Real 3D Chassis in Hand, Matte Hull)
    // =========================================================================
    public class MsrStackableRackUnitKit : MultiConstructor
    {
        public override string GetStationpediaCategoryKey() => MsrRack12U.StationpediaCategoryKey;
        public override string GetStationpediaCategory() => MsrRack12U.ResolveStationpediaCategory();

        public override void Awake()
        {
            base.Awake();
            VanillaKitbash.ApplyMatteHullToThing(this);
        }

        public override void OnFinishedLoad()
        {
            base.OnFinishedLoad();
            if (!IsCursor)
                VanillaKitbash.ApplyMatteHullToThing(this);
        }

        public override bool CanCacheRenderer(Renderer selectedRenderer)
        {
            if (selectedRenderer != null && selectedRenderer.gameObject.name == "DynamicLeds")
                return false;
            return base.CanCacheRenderer(selectedRenderer);
        }
    }

    // =========================================================================
    // CORE HARMONY HOOKS: PREFAB REGISTRATION & LOCALIZED DISPLAY NAMES
    // =========================================================================
    [HarmonyPatch(typeof(Prefab), nameof(Prefab.LoadAll))]
    internal static class PrefabLoadAllPatch
    {
        [HarmonyPrefix]
        private static void Prefix()
        {
            MsrPrefabFactory.EnsureRegistered();
        }
    }

    [HarmonyPatch(typeof(Thing), nameof(Thing.DisplayName), MethodType.Getter)]
    internal static class ThingDisplayNamePatch
    {
        private static Dictionary<int, string> _displayNamesByHash;

        private static Dictionary<int, string> GetHashLookup()
        {
            if (_displayNamesByHash != null) return _displayNamesByHash;
            var map = new Dictionary<int, string>(MsrPrefabNames.DisplayNames.Count * 2);
            foreach (var kv in MsrPrefabNames.DisplayNames)
                map[Animator.StringToHash(kv.Key)] = kv.Value;
            _displayNamesByHash = map;
            return map;
        }

        [HarmonyPostfix]
        [HarmonyWrapSafe]
        private static void Postfix(Thing __instance, ref string __result)
        {
            if (__instance == null) return;
            int hash = __instance.PrefabHash;
            if (hash == 0) return;
            if (GetHashLookup().TryGetValue(hash, out string fallbackPretty))
            {
                bool hasLocalized = !string.IsNullOrEmpty(__result) &&
                    !__result.StartsWith("ERROR", StringComparison.OrdinalIgnoreCase);
                string baseName = hasLocalized ? __result : fallbackPretty;

                if (__instance is IMsrCustomDisplayNameThing customFormatter)
                {
                    __result = customFormatter.FormatDisplayName(baseName);
                }
                else if (DiegeticLabelKit.TryGetCustomLabel(__instance, out string custom))
                {
                    __result = custom;
                }
                else
                {
                    __result = baseName;
                }
            }
        }
    }
}
