using System;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.Genetics;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Items;
using Assets.Scripts.Objects.Pipes;
using HarmonyLib;
using ModularServerRack.Models;
using ProcMeshKit;
using UnityEngine;

namespace ModularServerRack
{
    /// <summary>
    /// Datacenter Servers submodule prefab builders (Assembly Workbench, 2U Compute/Storage Servers,
    /// 1U Modular Network Chassis, Portable Compute Server, T1..T4 components, Rack Control Motherboard)
    /// and strict per-slot hardware type filtering.
    /// </summary>
    public static partial class MsrPrefabFactory
    {
        private static void RegisterServerModulePrefabs(
            List<Thing> allPrefabs,
            Item wrench,
            Item angleGrinder,
            Thing tplLocker,
            Thing tplKitBattery,
            Thing tplCircuit,
            Thing tplMotherboard,
            out MultiConstructor kitServers,
            out Thing rackMobo)
        {
            // 1. Server Module Kits & Portable Assembled Compute Server
            MultiConstructor kitWorkbench = BuildKit(MsrPrefabNames.KitWorkbench,
                KitModels.BuildHardwareKit("ItemKitWorkbench", MaterialRole.AccentRed, KitVariant.WorkbenchChest), tplKitBattery);
            kitServers = BuildKit(MsrPrefabNames.KitServers,
                KitModels.BuildHardwareKit("ItemKitServers", MaterialRole.AccentBlue, KitVariant.ServerFlightCase), tplKitBattery);
            MsrPortableComputeServer portableCompute = BuildPortableComputeServer(tplKitBattery);

            // 2. Server Assembly Workbench (Angle Grinder to disassemble so Wrenching a server can never destroy the bench!)
            MsrWorkbench workbench = BuildWorkbench(kitWorkbench, angleGrinder ?? wrench, tplLocker);
            kitWorkbench.Constructables.Add(workbench);

            // 3. Rack-Mounted Datacenter Servers (2U Compute, 2U Storage, 1U Modular Network Chassis)
            MsrComputeServer computeServer = BuildComputeServer(portableCompute, wrench, tplCircuit);
            MsrStorageServer storageServer = BuildStorageServer(kitServers, wrench, tplCircuit);
            MsrNetworkChassis netChassis = BuildNetworkChassis(kitServers, wrench, tplCircuit);

            kitServers.Constructables.Add(storageServer);
            kitServers.Constructables.Add(netChassis);
            portableCompute.Constructables.Add(computeServer);

            allPrefabs.Add(kitWorkbench);
            allPrefabs.Add(kitServers);
            allPrefabs.Add(portableCompute);
            allPrefabs.Add(workbench);
            allPrefabs.Add(computeServer);
            allPrefabs.Add(storageServer);
            allPrefabs.Add(netChassis);

            // 4. Handheld Hardware Components (CPU / RAM / GPU / SSD / LAN / WAN — Tiers 1..4)
            for (int tier = 1; tier <= 4; tier++)
            {
                allPrefabs.Add(BuildComponentItem(MsrPrefabNames.Cpu(tier), MsrComponentKind.Cpu, tier,
                    ComponentItemsModel.BuildCpu(true, tier), invScale: 0.72f, mass: 0.8f, tplMotherboard));
                allPrefabs.Add(BuildComponentItem(MsrPrefabNames.Ram(tier), MsrComponentKind.Ram, tier,
                    ComponentItemsModel.BuildRamStick(tier), invScale: 0.75f, mass: 0.4f, tplMotherboard));
                allPrefabs.Add(BuildComponentItem(MsrPrefabNames.Gpu(tier), MsrComponentKind.Gpu, tier,
                    ComponentItemsModel.BuildGpuCard(tier), invScale: 0.56f, mass: 2.2f, tplMotherboard));
                allPrefabs.Add(BuildComponentItem(MsrPrefabNames.Drive(tier), MsrComponentKind.Drive, tier,
                    ComponentItemsModel.BuildStorageDrive(true, tier), invScale: 0.68f, mass: 1.4f, tplMotherboard));
                allPrefabs.Add(BuildComponentItem(MsrPrefabNames.LanModule(tier), MsrComponentKind.LanModule, tier,
                    ComponentItemsModel.BuildLanModule(true, tier), invScale: 0.65f, mass: 1.2f, tplMotherboard));
                allPrefabs.Add(BuildComponentItem(MsrPrefabNames.WanModule(tier), MsrComponentKind.WanModule, tier,
                    ComponentItemsModel.BuildWanModule(true, tier), invScale: 0.65f, mass: 1.2f, tplMotherboard));
            }

            // 4B. Hot-Swap Firewall & Management Security Module (unique configurable module, MaxQuantity = 1)
            allPrefabs.Add(BuildFirewallModuleItem(ComponentItemsModel.BuildFirewallModule(true), tplMotherboard));

            // 5. Rack Control Motherboard (cloned cleanly from vanilla Motherboard for Phase 2 UI)
            rackMobo = BuildRackControlMotherboard(tplMotherboard);
            if (rackMobo != null)
                allPrefabs.Add(rackMobo);
        }

        // =====================================================================
        // BUILDER: SERVER ASSEMBLY WORKBENCH (3x2 SmallGrid, Passive, 14 Typed Staging Slots)
        // =====================================================================
        private static MsrWorkbench BuildWorkbench(MultiConstructor kit, Item deconstructTool, Thing tplAudio)
        {
            MeshData data = WorkbenchModel.Build();
            Bounds bounds = UnityMeshBridge.ToUnityBounds(data.ComputeBounds(), Grid3x2Offset);

            var go = CreatePrefabGo(MsrPrefabNames.Workbench, tplAudio);
            var wb = go.AddComponent<MsrWorkbench>();
            InitCommonThing(wb, MsrPrefabNames.Workbench, bounds, tplAudio);

            wb.GridSize = 0.5f;
            wb.GridOffset = 0.25f;
            wb.RotationAxis = RotationAxis.Y;
            wb.AllowedRotations = AllowedRotations.All;
            wb.StructureCollisionType = CollisionType.BlockCustom;
            wb.SmallCollisionType = (SmallGridBlock)23;
            wb.BoundsGridRatio = 0.80f;
            wb.structureRenderMode = StructureRenderMode.Standard;

            wb.BuildStates = new List<BuildState>();
            wb.BrokenBuildStates = new List<BrokenBuildState>();
            wb.OpenEnds = new List<Connection>();
            wb.RepairTools = new ToolBasic();
            BlockingGridsField?.SetValue(wb, Array.Empty<Vector3>());

            MeshRenderer mr = UnityMeshBridge.AttachMesh(go, data, Grid3x2Offset, out Mesh bodyMesh);

            // Live Stationeers Labeller nameplate on the right side of the rear header rail (always visible above the tray!)
            float backZ = RackSpecs.WorkbenchDepth * 0.5f - 0.036f;
            float capY = RackSpecs.WorkbenchHeight + RackSpecs.WorkbenchBacksplashHeight - 0.019f;
            GameObject nameplateGo = DiegeticLabelKit.AttachLabellerNameplate(
                wb, go.transform, "BenchNameplate", "ASSEMBLY BENCH",
                new Vector3(Grid3x2Offset.x + RackSpecs.WorkbenchTrayCenterX, capY, Grid3x2Offset.z + backZ - 0.0455f),
                Quaternion.identity, 0.35f, 0.020f, Color.black, emissiveInk: false);

            var colliders = new List<Collider>();
            colliders.Add(UnityMeshBridge.AddBoxCollider(go, "ColTableBody",
                new Vector3(Grid3x2Offset.x, RackSpecs.WorkbenchHeight * 0.5f, Grid3x2Offset.z),
                new Vector3(RackSpecs.WorkbenchWidth, RackSpecs.WorkbenchHeight, RackSpecs.WorkbenchDepth)));
            colliders.Add(UnityMeshBridge.AddBoxCollider(go, "ColBackstop",
                new Vector3(Grid3x2Offset.x, RackSpecs.WorkbenchHeight + RackSpecs.WorkbenchBacksplashHeight * 0.5f, Grid3x2Offset.z + backZ - 0.004f),
                new Vector3(RackSpecs.WorkbenchWidth, RackSpecs.WorkbenchBacksplashHeight, 0.080f)));

            // LibConstruct MountOrigin positioned so a 2U Compute Server (with its +0.065m Unit2UOffset!)
            // sits flush on top of the dark ESD mat between the orange quick-lock clamps!
            var mountOriginGo = new GameObject("WorkbenchBoardOrigin");
            mountOriginGo.transform.SetParent(go.transform, worldPositionStays: false);
            float serverBottomY = RackSpecs.WorkbenchHeight + 0.007f;
            float serverLocalOriginY = serverBottomY + RackSpecs.Unit2UHeight * 0.5f - Unit2UOffset.y;
            float serverFrontZ = RackSpecs.WorkbenchServerCenterZ - RackSpecs.ComputeServerDepth * 0.5f;
            mountOriginGo.transform.localPosition = new Vector3(
                Grid3x2Offset.x + RackSpecs.WorkbenchServerCenterX,
                serverLocalOriginY,
                Grid3x2Offset.z + serverFrontZ);
            mountOriginGo.transform.localRotation = Quaternion.identity;
            mountOriginGo.layer = go.layer;

            // Thin click target resting flush on the ESD work mat (disabled automatically while a Server is mounted!)
            var matColGo = new GameObject("WorkbenchMountCollider");
            matColGo.transform.SetParent(mountOriginGo.transform, worldPositionStays: false);
            matColGo.layer = go.layer;
            var matCol = matColGo.AddComponent<BoxCollider>();
            matCol.isTrigger = false;
            matCol.center = new Vector3(0f, -0.025f, RackSpecs.ComputeServerDepth * 0.5f);
            matCol.size = new Vector3(0.76f, 0.075f, RackSpecs.ComputeServerDepth + 0.04f);
            colliders.Add(matCol);

            // 14 Typed Interactive ESD Staging Organizer Slots (matches 1 full 2U Compute Server build!):
            //   - Slots 0..3  (Top / Rear):    4x GPU Staging Cradles (94mm pitch)
            //   - Slots 4..11 (Middle):        8x RAM Staging Slots   (46mm pitch)
            //   - Slots 12..13 (Bottom/Front): 2x CPU Staging Pads    (190mm pitch)
            var trayInteractables = new List<Interactable>(MsrWorkbench.TotalStagingSlots);

            for (int g = 0; g < RackSpecs.WorkbenchGpuStagingCount; g++)
            {
                Vec3 gp = RackSpecs.GetWorkbenchGpuSlotPos(g);
                AddHardwareSlot(wb, trayInteractables, MsrWorkbench.SlotIndexGpuFirst + g,
                    $"WorkbenchGpuSlot{g + 1}", $"GPU Staging {g + 1}",
                    new Vector3(Grid3x2Offset.x + gp.X, gp.Y, Grid3x2Offset.z + gp.Z),
                    new Vector3(0.080f, 0.148f, 0.338f),
                    new Vector3(0.003f, 0.074f, 0.005f),
                    startOpen: true);
            }

            for (int r = 0; r < RackSpecs.WorkbenchRamStagingCount; r++)
            {
                Vec3 rp = RackSpecs.GetWorkbenchRamSlotPos(r);
                AddHardwareSlot(wb, trayInteractables, MsrWorkbench.SlotIndexRamFirst + r,
                    $"WorkbenchRamSlot{r + 1}", $"RAM Staging {r + 1}",
                    new Vector3(Grid3x2Offset.x + rp.X, rp.Y, Grid3x2Offset.z + rp.Z),
                    new Vector3(0.038f, 0.082f, 0.185f),
                    new Vector3(0f, 0.041f, 0f),
                    startOpen: true);
            }

            for (int c = 0; c < RackSpecs.WorkbenchCpuStagingCount; c++)
            {
                Vec3 cp = RackSpecs.GetWorkbenchCpuSlotPos(c);
                AddHardwareSlot(wb, trayInteractables, MsrWorkbench.SlotIndexCpuFirst + c,
                    $"WorkbenchCpuSlot{c + 1}", $"CPU Staging {c + 1}",
                    new Vector3(Grid3x2Offset.x + cp.X, cp.Y, Grid3x2Offset.z + cp.Z),
                    new Vector3(0.145f, 0.105f, 0.145f),
                    new Vector3(0f, 0.052f, 0f),
                    startOpen: true);
            }

            wb.MountOrigin = mountOriginGo.transform;
            wb.MountSurfaceCollider = matCol;

            BuildState bs = UnityMeshBridge.CreateSafeBuildState(mr, colliders, kit, deconstructTool);
            bs.Tool.ExitTime = 1.0f;
            bs.Interactables.AddRange(trayInteractables);
            if (nameplateGo != null) bs.LinkedGameObjects.Add(nameplateGo);
            wb.BuildStates.Add(bs);

            wb.Blueprint = DynamicVisualKit.BuildMergedBlueprint(MsrPrefabNames.Workbench, go, bounds, bodyMesh, _prefabRoot.transform);
            wb.BlueprintOrientVector = Vector3.zero;
            return wb;
        }

        // =====================================================================
        // BUILDER: 2U COMPUTE SERVER (Closed + Open-Lid + Dynamic LEDs + 14 Slots!)
        // =====================================================================
        private static MsrComputeServer BuildComputeServer(MultiConstructor kit, Item wrench, Thing tplAudio)
        {
            MeshData closedData = ComputeServerModel.Build(openLid: false);
            MeshData openData = ComputeServerModel.Build(openLid: true, populated: false);
            MeshData openBodyData = openData.FilterByRoles("ComputeServer2U_OpenBody", r => !MeshData.IsDynamicEmissive(r));

            var go = CreatePrefabGo(MsrPrefabNames.ComputeServer2U, tplAudio);
            var srv = go.AddComponent<MsrComputeServer>();
            srv.SpanUnits = 2;

            // Exact LibConstruct 2U cell reservation bounds: covers cell (0,0) and cell (0,10)!
            Bounds libBounds = new Bounds(new Vector3(0f, Unit2UOffset.y, 0f), new Vector3(0.08f, RackSpecs.UnitPitch * 1.80f, 0.08f));
            InitCommonThing(srv, MsrPrefabNames.ComputeServer2U, libBounds, tplAudio);
            InitRackUnitDefaults(srv);

            MeshRenderer mr = UnityMeshBridge.AttachModelWithDynamicLeds(
                go, closedData, Unit2UOffset, out Mesh closedMesh, out MsrDynamicLedGroup ledGroup, initialLit: false);
            Material[] closedMats = mr.sharedMaterials;
            Mesh openMesh = UnityMeshBridge.BuildUnityMesh(openBodyData, Unit2UOffset, out Material[] openMats);

            srv.ClosedMesh = closedMesh;
            srv.ClosedMaterials = closedMats;
            srv.OpenMesh = openMesh;
            srv.OpenMaterials = openMats;
            srv.LedGroup = ledGroup;

            // Live Labeller-reactive nameplate on recessed anodized LabelPlate inside top front bezel
            GameObject badgeGo = DiegeticLabelKit.AttachLabellerNameplate(
                srv, go.transform, "ModelBadge", "COMPUTE 2U",
                new Vector3(-0.220f, Unit2UOffset.y + 0.110f, -0.0058f),
                Quaternion.identity, 0.15f, 0.013f, Color.black, emissiveInk: false);

            var colliders = new List<Collider>();
            // Dedicated Left & Right Handle/Ear hitboxes protruding cleanly over the front pull handles (Z = -0.044 .. +0.040)
            colliders.Add(UnityMeshBridge.AddBoxCollider(go, "ColLeftHandle",
                new Vector3(-0.330f, Unit2UOffset.y, -0.002f), new Vector3(0.072f, RackSpecs.Unit2UHeight, 0.084f)));
            colliders.Add(UnityMeshBridge.AddBoxCollider(go, "ColRightHandle",
                new Vector3(0.330f, Unit2UOffset.y, -0.002f), new Vector3(0.072f, RackSpecs.Unit2UHeight, 0.084f)));
            // Center front faceplate collider (keeps top interior completely open for clicking all 14 motherboard slots on the Workbench!)
            colliders.Add(UnityMeshBridge.AddBoxCollider(go, "ColFrontFace",
                new Vector3(0f, Unit2UOffset.y, 0.014f), new Vector3(0.588f, RackSpecs.Unit2UHeight, 0.036f)));
            // Bottom chassis pan collider
            colliders.Add(UnityMeshBridge.AddBoxCollider(go, "ColBottomPan",
                new Vector3(0f, Unit2UOffset.y - RackSpecs.Unit2UHeight * 0.5f + 0.014f, RackSpecs.ComputeServerDepth * 0.5f),
                new Vector3(RackSpecs.ServerBodyWidth, 0.028f, RackSpecs.ComputeServerDepth)));

            // Build 14 physical internal motherboard Slots (2 CPU + 8 RAM + 4 GPU)
            var slotInteractables = new List<Interactable>(MsrComputeServer.TotalComponentSlots);
            float pcbSlotY = Unit2UOffset.y - 0.104f + 0.020f;

            // Slots 0..1: Dual CPU Sockets
            for (int c = 0; c < ComputeServerModel.CpuSlotPositions.Length; c++)
            {
                Vec3 cp = ComputeServerModel.CpuSlotPositions[c];
                AddHardwareSlot(srv, slotInteractables, MsrComputeServer.SlotIndexCpuFirst + c,
                    $"CpuSlot{c + 1}", $"CPU Socket {c + 1}",
                    new Vector3(cp.X, pcbSlotY, cp.Z),
                    new Vector3(0.140f, 0.105f, 0.140f), new Vector3(0f, 0.048f, 0f), startOpen: false);
            }

            // Slots 2..9: 8 RAM DIMMs (uniform 40mm pitch -> comfortable 34mm aim trigger!)
            for (int r = 0; r < ComputeServerModel.RamSlotPositions.Length; r++)
            {
                Vec3 rp = ComputeServerModel.RamSlotPositions[r];
                AddHardwareSlot(srv, slotInteractables, MsrComputeServer.SlotIndexRamFirst + r,
                    $"RamSlot{r + 1}", $"RAM Slot {r + 1}",
                    new Vector3(rp.X, pcbSlotY - 0.002f, rp.Z),
                    new Vector3(0.034f, 0.088f, 0.195f), new Vector3(0f, 0.036f, 0f), startOpen: false);
            }

            // Slots 10..13: 4 Dual-Slot PCIe GPUs (96mm pitch!)
            for (int g = 0; g < ComputeServerModel.GpuSlotPositions.Length; g++)
            {
                Vec3 gp = ComputeServerModel.GpuSlotPositions[g];
                AddHardwareSlot(srv, slotInteractables, MsrComputeServer.SlotIndexGpuFirst + g,
                    $"GpuSlot{g + 1}", $"GPU Bay {g + 1}",
                    new Vector3(gp.X, pcbSlotY - 0.004f, gp.Z),
                    new Vector3(0.075f, 0.145f, 0.330f), new Vector3(0f, 0.068f, 0f), startOpen: false);
            }

            BuildState bs = UnityMeshBridge.CreateSafeBuildState(mr, colliders, kit, wrench);
            bs.Interactables.AddRange(slotInteractables);
            if (ledGroup != null) bs.LinkedGameObjects.Add(ledGroup.gameObject);
            if (badgeGo != null) bs.LinkedGameObjects.Add(badgeGo);
            srv.BuildStates.Add(bs);

            Bounds visualBounds = UnityMeshBridge.ToUnityBounds(closedData.ComputeBounds(), Unit2UOffset);
            srv.Blueprint = DynamicVisualKit.BuildMergedBlueprint(MsrPrefabNames.ComputeServer2U, go, visualBounds, closedMesh, _prefabRoot.transform);
            return srv;
        }

        // =====================================================================
        // BUILDER: 2U ALL-FLASH STORAGE SERVER (8 Vertical Front Hot-Swap SSD Bays!)
        // =====================================================================
        private static MsrStorageServer BuildStorageServer(MultiConstructor kit, Item wrench, Thing tplAudio)
        {
            MeshData emptyData = StorageServerModel.Build(populatedDrives: false);

            var go = CreatePrefabGo(MsrPrefabNames.StorageServer2U, tplAudio);
            var srv = go.AddComponent<MsrStorageServer>();
            srv.SpanUnits = 2;

            Bounds libBounds = new Bounds(new Vector3(0f, Unit2UOffset.y, 0f), new Vector3(0.08f, RackSpecs.UnitPitch * 1.80f, 0.08f));
            InitCommonThing(srv, MsrPrefabNames.StorageServer2U, libBounds, tplAudio);
            InitRackUnitDefaults(srv);

            MeshRenderer mr = UnityMeshBridge.AttachModelWithDynamicLeds(
                go, emptyData, Unit2UOffset, out Mesh mesh, out MsrDynamicLedGroup ledGroup, initialLit: false);
            srv.LedGroup = ledGroup;

            // Live Labeller-reactive nameplate on recessed LabelPlate inside top front bezel (aligned with ComputeServer2U!)
            GameObject badgeGo = DiegeticLabelKit.AttachLabellerNameplate(
                srv, go.transform, "ModelBadge", "STORAGE 2U",
                new Vector3(-0.220f, Unit2UOffset.y + 0.110f, -0.0058f),
                Quaternion.identity, 0.15f, 0.013f, Color.black, emissiveInk: false);

            var colliders = new List<Collider>();
            // Dedicated Left & Right Handle/Ear hitboxes protruding cleanly over the front pull handles,
            // leaving all 8 front vertical SSD bays (X in [-0.296, +0.296]) 100% unobstructed for aiming!
            colliders.Add(UnityMeshBridge.AddBoxCollider(go, "ColLeftHandle",
                new Vector3(-0.333f, Unit2UOffset.y, -0.002f), new Vector3(0.064f, RackSpecs.Unit2UHeight, 0.084f)));
            colliders.Add(UnityMeshBridge.AddBoxCollider(go, "ColRightHandle",
                new Vector3(0.333f, Unit2UOffset.y, -0.002f), new Vector3(0.064f, RackSpecs.Unit2UHeight, 0.084f)));
            // Top & bottom bezel rail hitboxes + rear chassis body behind the 0.242m SSD bay depth
            colliders.Add(UnityMeshBridge.AddBoxCollider(go, "ColTopBezel",
                new Vector3(0f, Unit2UOffset.y + RackSpecs.Unit2UHeight * 0.5f - 0.019f, 0.016f), new Vector3(0.596f, 0.038f, 0.036f)));
            colliders.Add(UnityMeshBridge.AddBoxCollider(go, "ColBottomBezel",
                new Vector3(0f, Unit2UOffset.y - RackSpecs.Unit2UHeight * 0.5f + 0.019f, 0.016f), new Vector3(0.596f, 0.038f, 0.036f)));
            colliders.Add(UnityMeshBridge.AddBoxCollider(go, "ColRearBody",
                new Vector3(0f, Unit2UOffset.y, 0.244f + (RackSpecs.StorageServerDepth - 0.244f) * 0.5f),
                new Vector3(RackSpecs.ServerBodyWidth, RackSpecs.Unit2UHeight, RackSpecs.StorageServerDepth - 0.244f)));

            // 8 Front-Facing Single-Row Vertical Hot-Swap SSD Bays (74mm pitch -> 64mm x 168mm aim triggers!)
            var slotInteractables = new List<Interactable>(MsrStorageServer.DriveBayCount);
            for (int bay = 0; bay < MsrStorageServer.DriveBayCount; bay++)
            {
                Vec3 bayPos = RackSpecs.GetStorageDriveBayLocalPos(bay);
                AddHardwareSlot(srv, slotInteractables, bay,
                    $"SsdBay{bay + 1}", $"SSD Bay {bay + 1}",
                    new Vector3(bayPos.X, bayPos.Y + Unit2UOffset.y, 0.002f),
                    new Vector3(0.064f, 0.168f, 0.140f),
                    new Vector3(0f, 0f, 0.055f),
                    startOpen: true);
            }

            BuildState bs = UnityMeshBridge.CreateSafeBuildState(mr, colliders, kit, wrench);
            bs.Interactables.AddRange(slotInteractables);
            if (ledGroup != null) bs.LinkedGameObjects.Add(ledGroup.gameObject);
            if (badgeGo != null) bs.LinkedGameObjects.Add(badgeGo);
            srv.BuildStates.Add(bs);

            Bounds visualBounds = UnityMeshBridge.ToUnityBounds(emptyData.ComputeBounds(), Unit2UOffset);
            srv.Blueprint = DynamicVisualKit.BuildMergedBlueprint(MsrPrefabNames.StorageServer2U, go, visualBounds, mesh, _prefabRoot.transform);
            return srv;
        }

        // =====================================================================
        // BUILDER: 1U MODULAR NETWORK CHASSIS (4 Universal Front Hot-Swap Bays!)
        // =====================================================================
        private static MsrNetworkChassis BuildNetworkChassis(MultiConstructor kit, Item wrench, Thing tplAudio)
        {
            MeshData emptyData = NetworkChassisModel.Build(populatedModules: false);

            var go = CreatePrefabGo(MsrPrefabNames.NetworkChassis1U, tplAudio);
            var net = go.AddComponent<MsrNetworkChassis>();
            net.SpanUnits = 1;

            Bounds libBounds = new Bounds(Vector3.zero, new Vector3(0.08f, RackSpecs.UnitPitch * 0.78f, 0.08f));
            InitCommonThing(net, MsrPrefabNames.NetworkChassis1U, libBounds, tplAudio);
            InitRackUnitDefaults(net);

            MeshRenderer mr = UnityMeshBridge.AttachModelWithDynamicLeds(
                go, emptyData, Vector3.zero, out Mesh mesh, out MsrDynamicLedGroup ledGroup, initialLit: false);
            net.LedGroup = ledGroup;

            // Live Labeller-reactive nameplate on recessed LabelPlate inside top front rail (aligned with 2U servers!)
            GameObject badgeGo = DiegeticLabelKit.AttachLabellerNameplate(
                net, go.transform, "ModelBadge", "NETWORK 1U",
                new Vector3(-0.220f, 0.050f, -0.0056f),
                Quaternion.identity, 0.15f, 0.0115f, Color.black, emissiveInk: false);

            var colliders = new List<Collider>();
            // Dedicated Left & Right Ear hitboxes + top/bottom bezel + rear body leaving all 4 module bays
            // (X in [-0.316, +0.316], Y in [-0.046, +0.038]) 100% unobstructed for crisp first-person aiming!
            colliders.Add(UnityMeshBridge.AddBoxCollider(go, "ColLeftEar",
                new Vector3(-0.351f, 0f, 0.010f), new Vector3(0.070f, RackSpecs.Unit1UHeight, 0.044f)));
            colliders.Add(UnityMeshBridge.AddBoxCollider(go, "ColRightEar",
                new Vector3(0.351f, 0f, 0.010f), new Vector3(0.070f, RackSpecs.Unit1UHeight, 0.044f)));
            colliders.Add(UnityMeshBridge.AddBoxCollider(go, "ColTopBezel",
                new Vector3(0f, 0.050f, 0.017f), new Vector3(0.632f, 0.024f, 0.034f)));
            colliders.Add(UnityMeshBridge.AddBoxCollider(go, "ColBottomBezel",
                new Vector3(0f, -0.054f, 0.017f), new Vector3(0.632f, 0.016f, 0.034f)));
            colliders.Add(UnityMeshBridge.AddBoxCollider(go, "ColRearBody",
                new Vector3(0f, 0f, 0.244f + (RackSpecs.NetworkUnitDepth - 0.244f) * 0.5f),
                new Vector3(RackSpecs.ServerBodyWidth, RackSpecs.Unit1UHeight, RackSpecs.NetworkUnitDepth - 0.244f)));

            // 4 Universal Front Hot-Swap Network Module Bays (156mm pitch -> generous 148mm x 78mm aim triggers!)
            var slotInteractables = new List<Interactable>(MsrNetworkChassis.ModuleBayCount);
            for (int bay = 0; bay < MsrNetworkChassis.ModuleBayCount; bay++)
            {
                Vec3 bayPos = RackSpecs.GetNetworkModuleBayLocalPos(bay);
                AddHardwareSlot(net, slotInteractables, bay,
                    $"ModuleBay{bay + 1}", $"Module Bay {bay + 1}",
                    new Vector3(bayPos.X, bayPos.Y, 0.002f),
                    new Vector3(0.148f, 0.078f, 0.140f),
                    new Vector3(0f, 0f, 0.055f),
                    startOpen: true);
            }

            BuildState bs = UnityMeshBridge.CreateSafeBuildState(mr, colliders, kit, wrench);
            bs.Interactables.AddRange(slotInteractables);
            if (ledGroup != null) bs.LinkedGameObjects.Add(ledGroup.gameObject);
            if (badgeGo != null) bs.LinkedGameObjects.Add(badgeGo);
            net.BuildStates.Add(bs);

            Bounds visualBounds = UnityMeshBridge.ToUnityBounds(emptyData.ComputeBounds(), Vector3.zero);
            net.Blueprint = DynamicVisualKit.BuildMergedBlueprint(MsrPrefabNames.NetworkChassis1U, go, visualBounds, mesh, _prefabRoot.transform);
            return net;
        }

        // =====================================================================
        // BUILDERS: PORTABLE SERVER, COMPONENTS, MOTHERBOARD
        // =====================================================================
        private static MsrPortableComputeServer BuildPortableComputeServer(Thing tplKit)
        {
            // Uses the real 2U Compute Server mesh scaled cleanly in-hand so you literally carry the server to the Rack!
            MeshData data = ComputeServerModel.Build(openLid: false);
            Bounds bounds = UnityMeshBridge.ToUnityBounds(data.ComputeBounds(), Vector3.zero);

            var go = CreatePrefabGo(MsrPrefabNames.PortableComputeServer, tplKit);
            var item = go.AddComponent<MsrPortableComputeServer>();
            InitCommonThing(item, MsrPrefabNames.PortableComputeServer, bounds, tplKit);

            item.SlotType = Slot.Class.None;
            item.SortingClass = SortingClass.Kits;
            item.MaxQuantity = 1;
            item.InventoryScale = 0.45f;
            item.LocalOffSetInHand = new Vector3(0f, -0.04f, 0.08f);
            item.LocalRotationInHand = new Vector3(0f, 90f, 0f);
            item.Constructables = new List<Structure>();
            item.StackedGeneCollections = new List<GeneCollection>();

            // Attach with unlit LEDs so an unpowered server carried in-hand never glows,
            // plus a live Labeller nameplate on its front anodized LabelPlate (works on the floor & in-hand!)
            UnityMeshBridge.AttachModelWithDynamicLeds(go, data, Vector3.zero, out Mesh mesh, out _, initialLit: false);
            DiegeticLabelKit.AttachLabellerNameplate(
                item, go.transform, "ModelBadge", "COMPUTE 2U",
                new Vector3(-0.220f, 0.110f, -0.0058f),
                Quaternion.identity, 0.15f, 0.013f, Color.black, emissiveInk: false);
            UnityMeshBridge.AddBoxCollider(go, "ColPortable", bounds.center, bounds.size);
            AttachItemPhysics(item, mass: 12f);
            item.Blueprint = DynamicVisualKit.BuildMergedBlueprint(MsrPrefabNames.PortableComputeServer, go, bounds, mesh, _prefabRoot.transform);
            return item;
        }

        private static MsrComponentItem BuildComponentItem(
            string prefabName, MsrComponentKind kind, int tier, MeshData data, float invScale, float mass, Thing tplItem)
        {
            Bounds bounds = UnityMeshBridge.ToUnityBounds(data.ComputeBounds(), Vector3.zero);
            var go = CreatePrefabGo(prefabName, tplItem);
            var item = go.AddComponent<MsrComponentItem>();
            item.Kind = kind;
            item.Tier = tier;

            InitCommonThing(item, prefabName, bounds, tplItem);
            item.PaintableMaterial = null; // Hardware parts use locked T1-T4 metal/enamel colors (not Spray Can paintable)
            item.SlotType = Slot.Class.None;
            item.InventoryScale = invScale;
            item.MaxQuantity = (kind == MsrComponentKind.Ram || kind == MsrComponentKind.Drive) ? 16 : 8;
            item.StackedGeneCollections = new List<GeneCollection>();
            AddStackSplitInteractables(item);

            Mesh mesh;
            if (kind == MsrComponentKind.Drive || kind == MsrComponentKind.LanModule || kind == MsrComponentKind.WanModule)
            {
                // Power-driven hot-swap module/SSD activity LEDs: strictly unlit in-hand & unpowered,
                // light up automatically when slotted into a powered Storage Server or Network Chassis!
                UnityMeshBridge.AttachModelWithDynamicLeds(go, data, Vector3.zero, out mesh, out MsrDynamicLedGroup modLeds, initialLit: false);
                item.LedGroup = modLeds;
            }
            else
            {
                UnityMeshBridge.AttachMesh(go, data, Vector3.zero, out mesh);
            }
            UnityMeshBridge.AddBoxCollider(go, "ColItem", bounds.center, bounds.size);
            AttachItemPhysics(item, mass);
            item.Blueprint = UnityMeshBridge.CreateBlueprint(prefabName, bounds, mesh, _prefabRoot.transform);
            return item;
        }

        private static MsrFirewallModuleItem BuildFirewallModuleItem(MeshData data, Thing tplItem)
        {
            string prefabName = MsrPrefabNames.FirewallModule;
            Bounds bounds = UnityMeshBridge.ToUnityBounds(data.ComputeBounds(), Vector3.zero);
            var go = CreatePrefabGo(prefabName, tplItem);
            var item = go.AddComponent<MsrFirewallModuleItem>();
            item.Kind = MsrComponentKind.FirewallModule;
            item.Tier = 1;

            InitCommonThing(item, prefabName, bounds, tplItem);
            item.PaintableMaterial = null;
            item.SlotType = Slot.Class.None;
            item.InventoryScale = 0.65f;
            item.MaxQuantity = 1; // Each Firewall Module holds unique Network ID + PIN security state
            item.StackedGeneCollections = new List<GeneCollection>();

            UnityMeshBridge.AttachModelWithDynamicLeds(go, data, Vector3.zero, out Mesh mesh, out MsrDynamicLedGroup modLeds, initialLit: false);
            item.LedGroup = modLeds;

            UnityMeshBridge.AddBoxCollider(go, "ColItem", bounds.center, bounds.size);
            AttachItemPhysics(item, mass: 1.3f);
            item.Blueprint = UnityMeshBridge.CreateBlueprint(prefabName, bounds, mesh, _prefabRoot.transform);
            return item;
        }
    }

    // =========================================================================
    // SERVERS HARMONY HOOKS: STRICT PER-SLOT HARDWARE TYPE FILTERING
    // =========================================================================
    internal static class MsrSlotRules
    {
        /// <summary>
        /// Enforces strict per-slot hardware type filtering across Compute Servers, Storage Servers,
        /// Modular Network Chassis, and Workbench Parts Trays.
        /// Used by BOTH Slot.IsAllowedType (in-world clicking) and Slot.AllowMove (UI drag/transfer).
        /// </summary>
        public static bool IsAllowed(Slot destinationSlot, DynamicThing thing, bool allowMultiStack)
        {
            if (destinationSlot == null || thing == null) return false;

            if (destinationSlot.Parent is MsrComputeServer compute)
            {
                if (!compute.IsLidOpen) return false;
                int slotIdx = compute.Slots != null ? compute.Slots.IndexOf(destinationSlot) : -1;
                MsrComponentKind expected = MsrComputeServer.ExpectedKindForSlot(slotIdx);
                if (!(thing is MsrComponentItem comp) || comp.Kind != expected)
                    return false;
                if (!allowMultiStack && comp.Quantity > 1)
                    return false;
                return true;
            }

            if (destinationSlot.Parent is MsrStorageServer)
            {
                if (!(thing is MsrComponentItem comp) || comp.Kind != MsrComponentKind.Drive)
                    return false;
                if (!allowMultiStack && comp.Quantity > 1)
                    return false;
                return true;
            }

            if (destinationSlot.Parent is MsrNetworkChassis)
            {
                if (!(thing is MsrComponentItem comp) ||
                    (comp.Kind != MsrComponentKind.LanModule &&
                     comp.Kind != MsrComponentKind.WanModule &&
                     comp.Kind != MsrComponentKind.FirewallModule))
                    return false;
                if (!allowMultiStack && comp.Quantity > 1)
                    return false;
                return true;
            }

            if (destinationSlot.Parent is MsrWorkbench wb)
            {
                // Typed 14-slot ESD Staging Organizer (Top 4x GPU, Middle 8x RAM, Bottom 2x CPU; stacks allowed for batch prep!)
                int slotIdx = wb.Slots != null ? wb.Slots.IndexOf(destinationSlot) : -1;
                MsrComponentKind expected = MsrWorkbench.ExpectedKindForSlot(slotIdx);
                return thing is MsrComponentItem comp && expected != MsrComponentKind.None && comp.Kind == expected;
            }

            return true;
        }
    }

    [HarmonyPatch(typeof(Slot), nameof(Slot.IsAllowedType))]
    internal static class SlotIsAllowedTypePatch
    {
        [HarmonyPostfix]
        private static void Postfix(Slot __instance, DynamicThing dynamicThing, ref bool __result)
        {
            if (!__result || __instance == null || dynamicThing == null) return;
            // Allow holding a stack in-world so HandleHardwareSlotSwitch can pop 1 item off cleanly!
            if (!MsrSlotRules.IsAllowed(__instance, dynamicThing, allowMultiStack: true))
                __result = false;
        }
    }

    [HarmonyPatch(typeof(Slot), nameof(Slot.AllowMove))]
    internal static class SlotAllowMovePatch
    {
        [HarmonyPostfix]
        private static void Postfix(DynamicThing thing, Slot destinationSlot, ref bool __result)
        {
            if (!__result || destinationSlot == null || thing == null) return;
            if (!MsrSlotRules.IsAllowed(destinationSlot, thing, allowMultiStack: false))
                __result = false;
        }
    }
}
