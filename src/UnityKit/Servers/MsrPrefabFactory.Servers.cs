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
using UnityEngine.Rendering;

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
            Item screwdriver,
            Thing tplLocker,
            Thing tplKitBattery,
            Thing tplCircuit,
            Thing tplMotherboard,
            Thing tplMoboMonitor,
            Thing tplMoboOps,
            out MultiConstructor kitServers,
            out Thing rackMobo)
        {
            // 1. Server Module Kits, Individual Stackable Rack-Direct Parts, Portable Servers & Hot-Swap Blades
            MultiConstructor kitWorkbench = BuildKit(MsrPrefabNames.KitWorkbench,
                KitModels.BuildHardwareKit("ItemKitWorkbench", MaterialRole.AccentRed, KitVariant.WorkbenchChest), tplKitBattery);
            MultiConstructor kitBladeWorkbench = BuildKit(MsrPrefabNames.KitBladeWorkbench,
                KitModels.BuildHardwareKit("ItemKitBladeWorkbench", MaterialRole.AccentBlue, KitVariant.WorkbenchChest), tplKitBattery);
            // Sunset legacy ItemMsrKitServers: kept registered in memory (hidden/unprintable) for 100% old-save safety!
            kitServers = BuildKit(MsrPrefabNames.KitServers,
                KitModels.BuildHardwareKit("ItemKitServers", MaterialRole.AccentBlue, KitVariant.ServerFlightCase), tplKitBattery);
            MultiConstructor kitBladeChassis = BuildKit(MsrPrefabNames.KitBladeChassis4U,
                KitModels.BuildHardwareKit("ItemKitBladeChassis4U", MaterialRole.AccentBlue, KitVariant.RackCrate), tplKitBattery);

            // Individual Stackable Rack-Direct Hardware (real 3D chassis in hand, single shared MeshData per pair!)
            MeshData storageEmptyData = StorageServerModel.Build(populatedDrives: false);
            MeshData netChassisEmptyData = NetworkChassisModel.Build(populatedModules: false);
            MeshData accessSwitchEmptyData = EnterpriseNetworkingModels.BuildAccessSwitch(populatedModules: false);
            MeshData coreSwitchEmptyData = EnterpriseNetworkingModels.BuildCoreSwitch(populatedModules: false);
            MeshData wanRouterEmptyData = EnterpriseNetworkingModels.BuildWanRouter(populatedModules: false);
            MeshData firewallAppEmptyData = EnterpriseNetworkingModels.BuildFirewallAppliance(populatedModules: false);

            MultiConstructor itemStorageServer = BuildStackableRackUnitItem(
                MsrPrefabNames.ItemStorageServer2U, storageEmptyData,
                maxQuantity: 4, invScale: 0.45f, mass: 11f, handOffset: new Vector3(0f, -0.04f, 0.08f), tplKitBattery,
                badgeText: "STORAGE 2U", badgePos: new Vector3(-0.220f, 0.110f, -0.0058f), badgeSize: new Vector2(0.15f, 0.013f));
            MultiConstructor itemNetworkChassis = BuildStackableRackUnitItem(
                MsrPrefabNames.ItemNetworkChassis1U, netChassisEmptyData,
                maxQuantity: 4, invScale: 0.45f, mass: 6.5f, handOffset: new Vector3(0f, -0.02f, 0.08f), tplKitBattery,
                badgeText: "STARTER NET", badgePos: new Vector3(-0.220f, 0.050f, -0.0056f), badgeSize: new Vector2(0.15f, 0.0115f));
            MultiConstructor itemAccessSwitch = BuildStackableRackUnitItem(
                MsrPrefabNames.ItemAccessSwitch1U, accessSwitchEmptyData,
                maxQuantity: 4, invScale: 0.45f, mass: 6.5f, handOffset: new Vector3(0f, -0.02f, 0.08f), tplKitBattery,
                badgeText: "ACCESS SW 1U", badgePos: new Vector3(-0.220f, 0.050f, -0.0056f), badgeSize: new Vector2(0.15f, 0.0115f));
            MultiConstructor itemCoreSwitch = BuildStackableRackUnitItem(
                MsrPrefabNames.ItemCoreSwitch2U, coreSwitchEmptyData,
                maxQuantity: 4, invScale: 0.45f, mass: 12f, handOffset: new Vector3(0f, -0.04f, 0.08f), tplKitBattery,
                badgeText: "CORE SW 2U", badgePos: new Vector3(-0.220f, 0.112f, -0.0058f), badgeSize: new Vector2(0.15f, 0.013f));
            MultiConstructor itemWanRouter = BuildStackableRackUnitItem(
                MsrPrefabNames.ItemWanRouter1U, wanRouterEmptyData,
                maxQuantity: 4, invScale: 0.45f, mass: 6.8f, handOffset: new Vector3(0f, -0.02f, 0.08f), tplKitBattery,
                badgeText: "WAN RTR 1U", badgePos: new Vector3(-0.220f, 0.050f, -0.0056f), badgeSize: new Vector2(0.15f, 0.0115f));
            MultiConstructor itemFirewallAppliance = BuildStackableRackUnitItem(
                MsrPrefabNames.ItemFirewallAppliance1U, firewallAppEmptyData,
                maxQuantity: 4, invScale: 0.45f, mass: 7.0f, handOffset: new Vector3(0f, -0.02f, 0.08f), tplKitBattery,
                badgeText: "FIREWALL 1U", badgePos: new Vector3(-0.220f, 0.050f, -0.0056f), badgeSize: new Vector2(0.15f, 0.0115f));

            MsrPortableComputeServer portableCompute = BuildPortableComputeServer(tplKitBattery);
            MsrPortableComputeServer1U portableCompute1U = BuildPortableComputeServer1U(tplKitBattery);
            MsrComputeBladeItem bladeS1 = BuildComputeBladeItem(BladeModelKind.Standard, tplKitBattery);
            MsrComputeBladeItem bladeH2 = BuildComputeBladeItem(BladeModelKind.Heavy, tplKitBattery);
            MsrComputeBladeItem bladeG1 = BuildComputeBladeItem(BladeModelKind.Gpu, tplKitBattery);

            // 2. Assembly Workbenches (Angle Grinder to disassemble so Wrenching a server/blade never destroys the bench!)
            MsrWorkbench workbench = BuildWorkbench(kitWorkbench, angleGrinder ?? wrench, tplLocker);
            kitWorkbench.Constructables.Add(workbench);
            MsrBladeWorkbench bladeWorkbench = BuildBladeWorkbench(kitBladeWorkbench, angleGrinder ?? wrench, tplLocker);
            kitBladeWorkbench.Constructables.Add(bladeWorkbench);

            // 3. Rack-Mounted Datacenter Servers & Enterprise Networking Appliances
            MsrComputeServer1U computeServer1U = BuildComputeServer1U(portableCompute1U, wrench, tplCircuit);
            MsrComputeServer computeServer = BuildComputeServer(portableCompute, wrench, tplCircuit);
            Item bladeTool = screwdriver ?? wrench;
            MsrBladeChassis4U bladeChassis4U = BuildBladeChassis4U(kitBladeChassis, wrench, tplCircuit);
            MsrBladeAssemblyUnit bladeAsmS1 = BuildBladeAssemblyUnit(BladeModelKind.Standard, bladeS1, bladeTool, tplCircuit);
            MsrBladeAssemblyUnit bladeAsmH2 = BuildBladeAssemblyUnit(BladeModelKind.Heavy, bladeH2, bladeTool, tplCircuit);
            MsrBladeAssemblyUnit bladeAsmG1 = BuildBladeAssemblyUnit(BladeModelKind.Gpu, bladeG1, bladeTool, tplCircuit);
            // Deconstructing StorageServer2U & NetworkChassis1U now drops their new individual stackable items!
            MsrStorageServer storageServer = BuildStorageServer(storageEmptyData, itemStorageServer, wrench, tplCircuit);
            MsrNetworkChassis netChassis = BuildNetworkChassis(netChassisEmptyData, itemNetworkChassis, wrench, tplCircuit);
            MsrAccessSwitch accessSwitch = BuildEnterprise1UAppliance<MsrAccessSwitch>(
                MsrPrefabNames.AccessSwitch1U, accessSwitchEmptyData,
                "ACCESS SW 1U", itemAccessSwitch, wrench, tplCircuit);
            MsrCoreSwitch coreSwitch = BuildCoreSwitch(coreSwitchEmptyData, itemCoreSwitch, wrench, tplCircuit);
            MsrWanRouter wanRouter = BuildEnterprise1UAppliance<MsrWanRouter>(
                MsrPrefabNames.WanRouter1U, wanRouterEmptyData,
                "WAN RTR 1U", itemWanRouter, wrench, tplCircuit);
            MsrFirewallAppliance firewallAppliance = BuildEnterprise1UAppliance<MsrFirewallAppliance>(
                MsrPrefabNames.FirewallAppliance1U, firewallAppEmptyData,
                "FIREWALL 1U", itemFirewallAppliance, wrench, tplCircuit);

            itemStorageServer.Constructables.Add(storageServer);
            itemNetworkChassis.Constructables.Add(netChassis);
            itemAccessSwitch.Constructables.Add(accessSwitch);
            itemCoreSwitch.Constructables.Add(coreSwitch);
            itemWanRouter.Constructables.Add(wanRouter);
            itemFirewallAppliance.Constructables.Add(firewallAppliance);
            // Keep legacy ItemMsrKitServers constructables intact so old saves with leftover kits work cleanly
            kitServers.Constructables.Add(storageServer);
            kitServers.Constructables.Add(netChassis);
            kitBladeChassis.Constructables.Add(bladeChassis4U);
            portableCompute.Constructables.Add(computeServer);
            portableCompute1U.Constructables.Add(computeServer1U);
            bladeS1.Constructables.Add(bladeAsmS1);
            bladeH2.Constructables.Add(bladeAsmH2);
            bladeG1.Constructables.Add(bladeAsmG1);

            allPrefabs.Add(kitWorkbench);
            allPrefabs.Add(kitBladeWorkbench);
            allPrefabs.Add(kitServers);
            allPrefabs.Add(kitBladeChassis);
            allPrefabs.Add(itemStorageServer);
            allPrefabs.Add(itemNetworkChassis);
            allPrefabs.Add(itemAccessSwitch);
            allPrefabs.Add(itemCoreSwitch);
            allPrefabs.Add(itemWanRouter);
            allPrefabs.Add(itemFirewallAppliance);
            allPrefabs.Add(portableCompute);
            allPrefabs.Add(portableCompute1U);
            allPrefabs.Add(bladeS1);
            allPrefabs.Add(bladeH2);
            allPrefabs.Add(bladeG1);
            allPrefabs.Add(workbench);
            allPrefabs.Add(bladeWorkbench);
            allPrefabs.Add(computeServer1U);
            allPrefabs.Add(computeServer);
            allPrefabs.Add(bladeChassis4U);
            allPrefabs.Add(bladeAsmS1);
            allPrefabs.Add(bladeAsmH2);
            allPrefabs.Add(bladeAsmG1);
            allPrefabs.Add(storageServer);
            allPrefabs.Add(netChassis);
            allPrefabs.Add(accessSwitch);
            allPrefabs.Add(coreSwitch);
            allPrefabs.Add(wanRouter);
            allPrefabs.Add(firewallAppliance);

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
                    ComponentItemsModel.BuildStorageDrive(true, tier, includeDynamicFaultLeds: true), invScale: 0.68f, mass: 1.4f, tplMotherboard));
                allPrefabs.Add(BuildComponentItem(MsrPrefabNames.LanModule(tier), MsrComponentKind.LanModule, tier,
                    ComponentItemsModel.BuildLanModule(true, tier), invScale: 0.65f, mass: 1.2f, tplMotherboard));
                allPrefabs.Add(BuildComponentItem(MsrPrefabNames.WanModule(tier), MsrComponentKind.WanModule, tier,
                    ComponentItemsModel.BuildWanModule(true, tier), invScale: 0.65f, mass: 1.2f, tplMotherboard));
            }

            // 4B. Hot-Swap Firewall & Crypto Modules (T1 keeps unique legacy MsrFirewallModuleItem for Starter Chassis;
            //     T2-T4 are stackable up to 4 for dedicated 1U Firewall Appliances!)
            allPrefabs.Add(BuildFirewallModuleItem(ComponentItemsModel.BuildFirewallModule(true, tier: 1), tplMotherboard));
            for (int tier = 2; tier <= 4; tier++)
            {
                allPrefabs.Add(BuildComponentItem(MsrPrefabNames.FirewallModuleTier(tier), MsrComponentKind.FirewallModule, tier,
                    ComponentItemsModel.BuildFirewallModule(true, tier), invScale: 0.65f, mass: 1.3f, tplMotherboard));
            }

            // 5. NOC Wallboard & Control Motherboards (ItemMsrRackControlMotherboard keeps its exact PrefabHash!)
            rackMobo = BuildRackControlMotherboard(tplMotherboard);
            if (rackMobo != null)
                allPrefabs.Add(rackMobo);

            Thing monitorMobo = BuildMonitoringMotherboard(tplMoboMonitor ?? tplMotherboard);
            if (monitorMobo != null)
                allPrefabs.Add(monitorMobo);

            Thing opsMobo = BuildOperationsMotherboard(tplMoboOps ?? tplMotherboard);
            if (opsMobo != null)
                allPrefabs.Add(opsMobo);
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

            MeshRenderer mr = UnityMeshBridge.AttachMesh(go, data, Grid3x2Offset, out Mesh bodyMesh, ShadowCastingMode.Off);

            // Live Stationeers Labeller nameplate on the right side of the rear header rail (always visible above the tray!)
            float backZ = RackSpecs.WorkbenchDepth * 0.5f - 0.036f;
            float capY = RackSpecs.WorkbenchHeight + RackSpecs.WorkbenchBacksplashHeight - 0.019f;
            float legH = RackSpecs.WorkbenchHeight - 0.08f;
            GameObject shadowProxyGo = UnityMeshBridge.AttachShadowProxy(
                go,
                "Workbench_ShadowProxy",
                new[]
                {
                    new Bounds(new Vector3(0f, RackSpecs.WorkbenchHeight - 0.045f, 0f), new Vector3(RackSpecs.WorkbenchWidth - 0.028f, 0.062f, RackSpecs.WorkbenchDepth - 0.028f)),
                    new Bounds(new Vector3(-RackSpecs.WorkbenchWidth * 0.5f + 0.068f, legH * 0.5f, 0f), new Vector3(0.092f, legH - 0.020f, RackSpecs.WorkbenchDepth - 0.068f)),
                    new Bounds(new Vector3( RackSpecs.WorkbenchWidth * 0.5f - 0.068f, legH * 0.5f, 0f), new Vector3(0.092f, legH - 0.020f, RackSpecs.WorkbenchDepth - 0.068f)),
                    new Bounds(new Vector3(0f, RackSpecs.WorkbenchHeight + RackSpecs.WorkbenchBacksplashHeight * 0.5f, backZ - 0.004f), new Vector3(RackSpecs.WorkbenchWidth - 0.028f, RackSpecs.WorkbenchBacksplashHeight - 0.024f, 0.052f))
                },
                Grid3x2Offset);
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
            if (shadowProxyGo != null) bs.LinkedGameObjects.Add(shadowProxyGo);
            wb.BuildStates.Add(bs);

            wb.Blueprint = DynamicVisualKit.BuildMergedBlueprint(MsrPrefabNames.Workbench, go, bounds, bodyMesh, _prefabRoot.transform);
            wb.BlueprintOrientVector = Vector3.zero;
            return wb;
        }

        // =====================================================================
        // BUILDER: BLADE ASSEMBLY WORKBENCH (3x2 SmallGrid, Left Blade Cradle + 19 Staging Slots)
        // =====================================================================
        private static MsrBladeWorkbench BuildBladeWorkbench(MultiConstructor kit, Item deconstructTool, Thing tplAudio)
        {
            MeshData data = BladeWorkbenchModel.Build(populatedPreview: false);
            Bounds bounds = UnityMeshBridge.ToUnityBounds(data.ComputeBounds(), Grid3x2Offset);

            var go = CreatePrefabGo(MsrPrefabNames.BladeWorkbench, tplAudio);
            var wb = go.AddComponent<MsrBladeWorkbench>();
            InitCommonThing(wb, MsrPrefabNames.BladeWorkbench, bounds, tplAudio);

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

            MeshRenderer mr = UnityMeshBridge.AttachMesh(go, data, Grid3x2Offset, out Mesh bodyMesh, ShadowCastingMode.Off);

            float backZ = RackSpecs.WorkbenchDepth * 0.5f - 0.036f;
            float backH = 0.135f;
            float capY = RackSpecs.WorkbenchHeight + backH - 0.019f;
            float legH = RackSpecs.WorkbenchHeight - 0.08f;
            GameObject shadowProxyGo = UnityMeshBridge.AttachShadowProxy(
                go,
                "BladeWorkbench_ShadowProxy",
                new[]
                {
                    new Bounds(new Vector3(0f, RackSpecs.WorkbenchHeight - 0.045f, 0f), new Vector3(RackSpecs.WorkbenchWidth - 0.028f, 0.062f, RackSpecs.WorkbenchDepth - 0.028f)),
                    new Bounds(new Vector3(-RackSpecs.WorkbenchWidth * 0.5f + 0.068f, legH * 0.5f, 0f), new Vector3(0.092f, legH - 0.020f, RackSpecs.WorkbenchDepth - 0.068f)),
                    new Bounds(new Vector3( RackSpecs.WorkbenchWidth * 0.5f - 0.068f, legH * 0.5f, 0f), new Vector3(0.092f, legH - 0.020f, RackSpecs.WorkbenchDepth - 0.068f)),
                    new Bounds(new Vector3(0f, RackSpecs.WorkbenchHeight + backH * 0.5f, backZ - 0.004f), new Vector3(RackSpecs.WorkbenchWidth - 0.028f, backH - 0.024f, 0.052f))
                },
                Grid3x2Offset);
            GameObject nameplateGo = DiegeticLabelKit.AttachLabellerNameplate(
                wb, go.transform, "BladeBenchNameplate", "BLADE BENCH",
                new Vector3(Grid3x2Offset.x + RackSpecs.BladeWorkbenchTrayCenterX, capY, Grid3x2Offset.z + backZ - 0.0455f),
                Quaternion.identity, 0.37f, 0.020f, Color.black, emissiveInk: false);

            var colliders = new List<Collider>();
            colliders.Add(UnityMeshBridge.AddBoxCollider(go, "ColTableBody",
                new Vector3(Grid3x2Offset.x, RackSpecs.WorkbenchHeight * 0.5f, Grid3x2Offset.z),
                new Vector3(RackSpecs.WorkbenchWidth, RackSpecs.WorkbenchHeight, RackSpecs.WorkbenchDepth)));
            colliders.Add(UnityMeshBridge.AddBoxCollider(go, "ColBackstop",
                new Vector3(Grid3x2Offset.x, RackSpecs.WorkbenchHeight + backH * 0.5f, Grid3x2Offset.z + backZ - 0.004f),
                new Vector3(RackSpecs.WorkbenchWidth, backH, 0.080f)));

            // LibConstruct BladeWorkbenchBoardOrigin: Blade sits flat on the ESD rubber mat (Y = WorkbenchHeight + 0.007 + BladeHeight/2)
            var mountOriginGo = new GameObject("BladeWorkbenchBoardOrigin");
            mountOriginGo.transform.SetParent(go.transform, worldPositionStays: false);
            float bladeMountY = RackSpecs.WorkbenchHeight + 0.007f + RackSpecs.BladeHeight * 0.5f;
            float bladeFrontZ = RackSpecs.BladeWorkbenchCradleCenterZ - RackSpecs.BladeDepth * 0.5f;
            mountOriginGo.transform.localPosition = new Vector3(
                Grid3x2Offset.x + RackSpecs.BladeWorkbenchCradleCenterX,
                bladeMountY,
                Grid3x2Offset.z + bladeFrontZ);
            mountOriginGo.transform.localRotation = Quaternion.identity;
            mountOriginGo.layer = go.layer;

            var matColGo = new GameObject("BladeWorkbenchMountCollider");
            matColGo.transform.SetParent(mountOriginGo.transform, worldPositionStays: false);
            matColGo.layer = go.layer;
            var matCol = matColGo.AddComponent<BoxCollider>();
            matCol.isTrigger = false;
            matCol.center = new Vector3(0f, -0.025f, RackSpecs.BladeDepth * 0.5f);
            matCol.size = new Vector3(0.42f, 0.070f, RackSpecs.BladeDepth + 0.04f);
            colliders.Add(matCol);

            // 19 Typed Interactive ESD Staging Organizer Slots:
            //   - Slots 0..1  (Top-Left):  2x CPU Staging Pads
            //   - Slot  2     (Top-Right): 1x GPU Staging Cradle
            //   - Slots 3..18 (Mid+Front): 16x RAM Staging Holsters (2 rows x 8 cols)
            var trayInteractables = new List<Interactable>(MsrBladeWorkbench.TotalStagingSlots);

            for (int c = 0; c < RackSpecs.BladeWorkbenchCpuCount; c++)
            {
                Vec3 cp = RackSpecs.GetBladeWorkbenchCpuSlotPos(c);
                AddHardwareSlot(wb, trayInteractables, MsrBladeWorkbench.SlotIndexCpuFirst + c,
                    $"BladeWbCpuSlot{c + 1}", $"CPU Staging {c + 1}",
                    new Vector3(Grid3x2Offset.x + cp.X, cp.Y, Grid3x2Offset.z + cp.Z),
                    new Vector3(0.145f, 0.105f, 0.145f),
                    new Vector3(0f, 0.052f, 0f),
                    startOpen: true);
            }

            {
                Vec3 gp = RackSpecs.GetBladeWorkbenchGpuSlotPos();
                AddHardwareSlot(wb, trayInteractables, MsrBladeWorkbench.SlotIndexGpuFirst,
                    "BladeWbGpuSlot1", "GPU Staging 1",
                    new Vector3(Grid3x2Offset.x + gp.X, gp.Y, Grid3x2Offset.z + gp.Z),
                    new Vector3(0.088f, 0.148f, 0.338f),
                    new Vector3(0.003f, 0.074f, 0.005f),
                    startOpen: true);
            }

            for (int r = 0; r < RackSpecs.BladeWorkbenchRamCount; r++)
            {
                Vec3 rp = RackSpecs.GetBladeWorkbenchRamSlotPos(r);
                AddHardwareSlot(wb, trayInteractables, MsrBladeWorkbench.SlotIndexRamFirst + r,
                    $"BladeWbRamSlot{r + 1}", $"RAM Staging {r + 1}",
                    new Vector3(Grid3x2Offset.x + rp.X, rp.Y, Grid3x2Offset.z + rp.Z),
                    new Vector3(0.068f, 0.082f, 0.185f),
                    new Vector3(0f, 0.041f, 0f),
                    startOpen: true);
            }

            wb.MountOrigin = mountOriginGo.transform;
            wb.MountSurfaceCollider = matCol;

            BuildState bs = UnityMeshBridge.CreateSafeBuildState(mr, colliders, kit, deconstructTool);
            bs.Tool.ExitTime = 1.0f;
            bs.Interactables.AddRange(trayInteractables);
            if (nameplateGo != null) bs.LinkedGameObjects.Add(nameplateGo);
            if (shadowProxyGo != null) bs.LinkedGameObjects.Add(shadowProxyGo);
            wb.BuildStates.Add(bs);

            wb.Blueprint = DynamicVisualKit.BuildMergedBlueprint(MsrPrefabNames.BladeWorkbench, go, bounds, bodyMesh, _prefabRoot.transform);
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
                go, closedData, Unit2UOffset, out Mesh closedMesh, out MsrDynamicLedGroup ledGroup,
                initialLit: false, bodyShadowMode: ShadowCastingMode.Off);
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
        // BUILDER: 1U COMPACT COMPUTE SERVER (Closed + Open-Lid + Dynamic LEDs + 5 Slots: 1 CPU, 4 RAM!)
        // =====================================================================
        private static MsrComputeServer1U BuildComputeServer1U(MultiConstructor kit, Item wrench, Thing tplAudio)
        {
            MeshData closedData = ComputeServer1UModel.Build(openLid: false);
            MeshData openData = ComputeServer1UModel.Build(openLid: true, populated: false);
            MeshData openBodyData = openData.FilterByRoles("ComputeServer1U_OpenBody", r => !MeshData.IsDynamicEmissive(r));

            var go = CreatePrefabGo(MsrPrefabNames.ComputeServer1U, tplAudio);
            var srv = go.AddComponent<MsrComputeServer1U>();
            srv.SpanUnits = 1;

            // Exact LibConstruct 1U cell reservation bounds: covers cell (0,0) and aligns bottom flush at Y = -0.062m on both Rack & Workbench!
            Bounds libBounds = new Bounds(Vector3.zero, new Vector3(0.08f, RackSpecs.UnitPitch * 0.78f, 0.08f));
            InitCommonThing(srv, MsrPrefabNames.ComputeServer1U, libBounds, tplAudio);
            InitRackUnitDefaults(srv);

            MeshRenderer mr = UnityMeshBridge.AttachModelWithDynamicLeds(
                go, closedData, Vector3.zero, out Mesh closedMesh, out MsrDynamicLedGroup ledGroup,
                initialLit: false, bodyShadowMode: ShadowCastingMode.Off);
            Material[] closedMats = mr.sharedMaterials;
            Mesh openMesh = UnityMeshBridge.BuildUnityMesh(openBodyData, Vector3.zero, out Material[] openMats);

            srv.ClosedMesh = closedMesh;
            srv.ClosedMaterials = closedMats;
            srv.OpenMesh = openMesh;
            srv.OpenMaterials = openMats;
            srv.LedGroup = ledGroup;

            // Live Labeller-reactive nameplate aligned with Compute 2U & Network 1U top rail
            GameObject badgeGo = DiegeticLabelKit.AttachLabellerNameplate(
                srv, go.transform, "ModelBadge", "COMPUTE 1U",
                new Vector3(-0.220f, 0.050f, -0.0058f),
                Quaternion.identity, 0.15f, 0.012f, Color.black, emissiveInk: false);

            var colliders = new List<Collider>();
            colliders.Add(UnityMeshBridge.AddBoxCollider(go, "ColLeftHandle",
                new Vector3(-0.330f, 0f, -0.002f), new Vector3(0.072f, RackSpecs.Unit1UHeight, 0.080f)));
            colliders.Add(UnityMeshBridge.AddBoxCollider(go, "ColRightHandle",
                new Vector3(0.330f, 0f, -0.002f), new Vector3(0.072f, RackSpecs.Unit1UHeight, 0.080f)));
            colliders.Add(UnityMeshBridge.AddBoxCollider(go, "ColFrontFace",
                new Vector3(0f, 0f, 0.014f), new Vector3(0.588f, RackSpecs.Unit1UHeight, 0.036f)));
            colliders.Add(UnityMeshBridge.AddBoxCollider(go, "ColBottomPan",
                new Vector3(0f, -RackSpecs.Unit1UHeight * 0.5f + 0.011f, RackSpecs.ComputeServerDepth * 0.5f),
                new Vector3(RackSpecs.ServerBodyWidth, 0.022f, RackSpecs.ComputeServerDepth)));

            // Build 5 physical internal motherboard Slots (1 CPU + 4 RAM)
            var slotInteractables = new List<Interactable>(MsrComputeServer1U.Total1UComponentSlots);

            Vec3 cp = ComputeServer1UModel.CpuSlotPositions[0];
            AddHardwareSlot(srv, slotInteractables, MsrComputeServer1U.Slot1UCpuFirst,
                "CpuSlot1", "CPU Socket 1",
                new Vector3(cp.X, cp.Y, cp.Z),
                new Vector3(0.140f, 0.100f, 0.140f), new Vector3(0f, 0.046f, 0f), startOpen: false);

            for (int r = 0; r < ComputeServer1UModel.RamSlotPositions.Length; r++)
            {
                Vec3 rp = ComputeServer1UModel.RamSlotPositions[r];
                AddHardwareSlot(srv, slotInteractables, MsrComputeServer1U.Slot1URamFirst + r,
                    $"RamSlot{r + 1}", $"RAM Slot {r + 1}",
                    new Vector3(rp.X, rp.Y, rp.Z),
                    new Vector3(0.036f, 0.084f, 0.195f), new Vector3(0f, 0.036f, 0f), startOpen: false);
            }

            BuildState bs = UnityMeshBridge.CreateSafeBuildState(mr, colliders, kit, wrench);
            bs.Interactables.AddRange(slotInteractables);
            if (ledGroup != null) bs.LinkedGameObjects.Add(ledGroup.gameObject);
            if (badgeGo != null) bs.LinkedGameObjects.Add(badgeGo);
            srv.BuildStates.Add(bs);

            Bounds visualBounds = UnityMeshBridge.ToUnityBounds(closedData.ComputeBounds(), Vector3.zero);
            srv.Blueprint = DynamicVisualKit.BuildMergedBlueprint(MsrPrefabNames.ComputeServer1U, go, visualBounds, closedMesh, _prefabRoot.transform);
            return srv;
        }

        // =====================================================================
        // BUILDER: 4U TWIN-NODE BLADE ENCLOSURE (SpanUnits = 4, 8 Front Hot-Swap Bays!)
        // =====================================================================
        private static MsrBladeChassis4U BuildBladeChassis4U(MultiConstructor kit, Item wrench, Thing tplAudio)
        {
            MeshData emptyData = BladeChassis4UModel.Build(populatedBlades: false);

            var go = CreatePrefabGo(MsrPrefabNames.BladeChassis4U, tplAudio);
            var chassis = go.AddComponent<MsrBladeChassis4U>();
            chassis.SpanUnits = 4;

            Bounds libBounds = new Bounds(new Vector3(0f, Unit4UOffset.y, 0f), new Vector3(0.08f, RackSpecs.UnitPitch * 3.78f, 0.08f));
            InitCommonThing(chassis, MsrPrefabNames.BladeChassis4U, libBounds, tplAudio);
            InitRackUnitDefaults(chassis);

            MeshRenderer mr = UnityMeshBridge.AttachModelWithDynamicLeds(
                go, emptyData, Unit4UOffset, out Mesh mesh, out MsrDynamicLedGroup ledGroup,
                initialLit: false, bodyShadowMode: ShadowCastingMode.Off);
            chassis.LedGroup = ledGroup;

            // Live Labeller-reactive nameplate recessed on lower shared PSU/midplane control bar
            float botBarCenterY = -RackSpecs.Unit4UHeight * 0.5f + 0.031f;
            GameObject badgeGo = DiegeticLabelKit.AttachLabellerNameplate(
                chassis, go.transform, "ModelBadge", "BLADE 4U",
                new Vector3(-0.205f, Unit4UOffset.y + botBarCenterY + 0.009f, -0.0062f),
                Quaternion.identity, 0.165f, 0.014f, Color.black, emissiveInk: false);

            var colliders = new List<Collider>();
            // Left & Right ear/handle hitboxes + lower 62mm control bar + top 10mm rail + rear plenum
            // leaving all 8 front horizontal blade bays (X in [-0.336, +0.336], Y in [-0.195, +0.247]) 100% unobstructed!
            colliders.Add(UnityMeshBridge.AddBoxCollider(go, "ColLeftEar",
                new Vector3(-0.362f, Unit4UOffset.y, 0.002f), new Vector3(0.050f, RackSpecs.Unit4UHeight, 0.072f)));
            colliders.Add(UnityMeshBridge.AddBoxCollider(go, "ColRightEar",
                new Vector3(0.362f, Unit4UOffset.y, 0.002f), new Vector3(0.050f, RackSpecs.Unit4UHeight, 0.072f)));
            colliders.Add(UnityMeshBridge.AddBoxCollider(go, "ColLowerControlBar",
                new Vector3(0f, Unit4UOffset.y + botBarCenterY, 0.016f), new Vector3(RackSpecs.ServerBodyWidth, 0.062f, 0.036f)));
            colliders.Add(UnityMeshBridge.AddBoxCollider(go, "ColTopRail",
                new Vector3(0f, Unit4UOffset.y + RackSpecs.Unit4UHeight * 0.5f - 0.006f, 0.016f), new Vector3(RackSpecs.ServerBodyWidth, 0.012f, 0.036f)));
            colliders.Add(UnityMeshBridge.AddBoxCollider(go, "ColRearPlenum",
                new Vector3(0f, Unit4UOffset.y, 0.778f + (RackSpecs.BladeChassisDepth - 0.778f) * 0.5f),
                new Vector3(RackSpecs.ServerBodyWidth, RackSpecs.Unit4UHeight, RackSpecs.BladeChassisDepth - 0.778f)));

            // 8 Native Hot-Swap Blade Slots (B1..B8, 2 cols x 4 rows):
            // Occupants remain 100% visible flush inside their bays, while direct bare-hand Slot clicks are disabled
            // so blades install via hologram snap-placement (BladeEnclosureBoard) and eject deliberately with a Screwdriver!
            var slotInteractables = new List<Interactable>(MsrBladeChassis4U.BayCount);
            for (int bay = 0; bay < MsrBladeChassis4U.BayCount; bay++)
            {
                Vec3 bp = RackSpecs.GetBladeBayLocalPos(bay);
                AddHardwareSlot(chassis, slotInteractables, bay,
                    $"BladeBay{bay + 1}", $"Blade Bay B{bay + 1}",
                    new Vector3(bp.X, bp.Y + Unit4UOffset.y, 0.001f),
                    new Vector3(0.316f, 0.100f, 0.160f),
                    new Vector3(0f, 0f, 0.065f),
                    startOpen: false);
                Slot s = chassis.Slots[chassis.Slots.Count - 1];
                s.IsInteractable = false;
                s.HidesOccupant = false;
                s.OccupantAlwaysVisible = true;
                if (s.Collider != null) s.Collider.enabled = false;
            }

            // Virtual PlacementBoard origin & front bay face collider for hologram snap-placement + Screwdriver eject
            var bayBoardOriginGo = new GameObject("BladeBayBoardOrigin");
            bayBoardOriginGo.transform.SetParent(go.transform, worldPositionStays: false);
            bayBoardOriginGo.transform.localPosition = Unit4UOffset;
            bayBoardOriginGo.transform.localRotation = Quaternion.identity;
            bayBoardOriginGo.layer = go.layer;

            var bayFaceColGo = new GameObject("BladeBaySurfaceCollider");
            bayFaceColGo.transform.SetParent(bayBoardOriginGo.transform, worldPositionStays: false);
            bayFaceColGo.layer = go.layer;
            var bayFaceCol = bayFaceColGo.AddComponent<BoxCollider>();
            bayFaceCol.isTrigger = false;
            bayFaceCol.center = new Vector3(0f, RackSpecs.BladeCageCenterY, 0.004f);
            bayFaceCol.size = new Vector3(0.672f, 0.444f, 0.044f);
            colliders.Add(bayFaceCol);

            chassis.BayBoardOrigin = bayBoardOriginGo.transform;
            chassis.BaySurfaceCollider = bayFaceCol;

            BuildState bs = UnityMeshBridge.CreateSafeBuildState(mr, colliders, kit, wrench);
            // Intentionally do NOT add slotInteractables to BuildState.Interactables so Stationeers never
            // re-enables disabled bay Slot trigger colliders in front of BladeBaySurfaceCollider!
            if (ledGroup != null) bs.LinkedGameObjects.Add(ledGroup.gameObject);
            if (badgeGo != null) bs.LinkedGameObjects.Add(badgeGo);
            chassis.BuildStates.Add(bs);

            Bounds visualBounds = UnityMeshBridge.ToUnityBounds(emptyData.ComputeBounds(), Unit4UOffset);
            chassis.Blueprint = DynamicVisualKit.BuildMergedBlueprint(MsrPrefabNames.BladeChassis4U, go, visualBounds, mesh, _prefabRoot.transform);
            return chassis;
        }

        // =====================================================================
        // BUILDER: OPEN-LID BLADE WORKBENCH ASSEMBLY UNITS (S1 / H2 / G1)
        // =====================================================================
        private static MsrBladeAssemblyUnit BuildBladeAssemblyUnit(
            BladeModelKind kind, MsrComputeBladeItem bladeKit, Item wrench, Thing tplAudio)
        {
            string prefabName = kind == BladeModelKind.Heavy ? MsrPrefabNames.BladeAssemblyHeavy
                              : kind == BladeModelKind.Gpu   ? MsrPrefabNames.BladeAssemblyGpu
                              : MsrPrefabNames.BladeAssemblyStandard;
            string badgeText  = kind == BladeModelKind.Heavy ? "BLADE H2"
                              : kind == BladeModelKind.Gpu   ? "BLADE G1"
                              : "BLADE S1";

            MeshData closedData = ComputeBladeModel.Build(kind, openLid: false);
            MeshData openData = ComputeBladeModel.Build(kind, openLid: true, populatedHardware: false);
            MeshData openBodyData = openData.FilterByRoles($"{prefabName}_OpenBody", r => !MeshData.IsDynamicEmissive(r));

            var go = CreatePrefabGo(prefabName, tplAudio);
            var unit = go.AddComponent<MsrBladeAssemblyUnit>();
            unit.BladeKind = kind;
            unit.SpanUnits = 1;

            Bounds libBounds = new Bounds(Vector3.zero, new Vector3(0.08f, 0.08f, 0.08f));
            InitCommonThing(unit, prefabName, libBounds, tplAudio);
            InitRackUnitDefaults(unit);

            MeshRenderer mr = UnityMeshBridge.AttachModelWithDynamicLeds(
                go, closedData, Vector3.zero, out Mesh closedMesh, out MsrDynamicLedGroup ledGroup,
                initialLit: false, bodyShadowMode: ShadowCastingMode.Off);
            Material[] closedMats = mr.sharedMaterials;
            Mesh openMesh = UnityMeshBridge.BuildUnityMesh(openBodyData, Vector3.zero, out Material[] openMats);

            unit.ClosedMesh = closedMesh;
            unit.ClosedMaterials = closedMats;
            unit.OpenMesh = openMesh;
            unit.OpenMaterials = openMats;
            unit.LedGroup = ledGroup;

            float topBarY = RackSpecs.BladeHeight * 0.5f - 0.017f;
            GameObject badgeGo = DiegeticLabelKit.AttachLabellerNameplate(
                unit, go.transform, "ModelBadge", badgeText,
                new Vector3(-0.048f, topBarY, -0.0075f),
                Quaternion.identity, 0.130f, 0.012f, Color.black, emissiveInk: false);

            // Front bezel & bottom floor colliders keep top interior 100% open for clicking every CPU/RAM/GPU socket!
            var colliders = new List<Collider>();
            colliders.Add(UnityMeshBridge.AddBoxCollider(go, "ColFrontBezel",
                new Vector3(0f, 0f, 0.010f), new Vector3(RackSpecs.BladeWidth, RackSpecs.BladeHeight, 0.028f)));
            colliders.Add(UnityMeshBridge.AddBoxCollider(go, "ColBottomPan",
                new Vector3(0f, -RackSpecs.BladeHeight * 0.5f + 0.006f, RackSpecs.BladeDepth * 0.5f),
                new Vector3(RackSpecs.BladeWidth, 0.012f, RackSpecs.BladeDepth)));

            var slotInteractables = new List<Interactable>(unit.ComponentSlotCount);
            int slotIdx = 0;

            Vec3[] cpus = ComputeBladeModel.GetCpuSlotPositions(kind);
            for (int c = 0; c < cpus.Length; c++)
            {
                Vec3 cp = cpus[c];
                AddHardwareSlot(unit, slotInteractables, slotIdx++,
                    $"CpuSlot{c + 1}", $"CPU Socket {c + 1}",
                    new Vector3(cp.X, cp.Y, cp.Z),
                    new Vector3(0.124f, 0.095f, 0.124f), new Vector3(0f, 0.044f, 0f), startOpen: false);
            }

            Vec3[] rams = ComputeBladeModel.GetRamSlotPositions(kind);
            float ramTriggerW = kind == BladeModelKind.Gpu ? 0.032f : 0.021f;
            for (int r = 0; r < rams.Length; r++)
            {
                Vec3 rp = rams[r];
                AddHardwareSlot(unit, slotInteractables, slotIdx++,
                    $"RamSlot{r + 1}", $"RAM Slot {r + 1}",
                    new Vector3(rp.X, rp.Y, rp.Z),
                    new Vector3(ramTriggerW, 0.076f, 0.184f), new Vector3(0f, 0.036f, 0f), startOpen: false);
            }

            Vec3[] gpus = ComputeBladeModel.GetGpuSlotPositions(kind);
            for (int g = 0; g < gpus.Length; g++)
            {
                Vec3 gp = gpus[g];
                // Axis-aligned horizontal trigger covering the flat +90 deg PCIe riser GPU card!
                AddHardwareSlot(unit, slotInteractables, slotIdx++,
                    $"GpuSlot{g + 1}", $"GPU Riser {g + 1}",
                    new Vector3(gp.X, gp.Y, gp.Z),
                    new Vector3(0.152f, 0.064f, 0.320f), new Vector3(-0.072f, 0.002f, 0f), startOpen: false);
            }

            BuildState bs = UnityMeshBridge.CreateSafeBuildState(mr, colliders, bladeKit, wrench);
            bs.Interactables.AddRange(slotInteractables);
            if (ledGroup != null) bs.LinkedGameObjects.Add(ledGroup.gameObject);
            if (badgeGo != null) bs.LinkedGameObjects.Add(badgeGo);
            unit.BuildStates.Add(bs);

            Bounds visualBounds = UnityMeshBridge.ToUnityBounds(closedData.ComputeBounds(), Vector3.zero);
            unit.Blueprint = DynamicVisualKit.BuildMergedBlueprint(prefabName, go, visualBounds, closedMesh, _prefabRoot.transform);
            return unit;
        }

        private static MsrComputeBladeItem BuildComputeBladeItem(BladeModelKind kind, Thing tplKit)
        {
            string prefabName = kind == BladeModelKind.Heavy ? MsrPrefabNames.BladeHeavy
                              : kind == BladeModelKind.Gpu   ? MsrPrefabNames.BladeGpu
                              : MsrPrefabNames.BladeStandard;
            string badgeText  = kind == BladeModelKind.Heavy ? "BLADE H2"
                              : kind == BladeModelKind.Gpu   ? "BLADE G1"
                              : "BLADE S1";

            MeshData data = ComputeBladeModel.Build(kind, openLid: false);
            Bounds bounds = UnityMeshBridge.ToUnityBounds(data.ComputeBounds(), Vector3.zero);

            var go = CreatePrefabGo(prefabName, tplKit);
            var item = go.AddComponent<MsrComputeBladeItem>();
            item.BladeKind = kind;
            InitCommonThing(item, prefabName, bounds, tplKit);

            item.SlotType = Slot.Class.None;
            item.SortingClass = SortingClass.Kits;
            item.MaxQuantity = 1;
            item.InventoryScale = 0.52f;
            item.LocalOffSetInHand = new Vector3(0f, -0.02f, 0.12f);
            item.LocalRotationInHand = new Vector3(0f, 90f, 0f);
            item.Constructables = new List<Structure>();
            item.StackedGeneCollections = new List<GeneCollection>();

            UnityMeshBridge.AttachModelWithDynamicLeds(
                go, data, Vector3.zero, out Mesh mesh, out MsrDynamicLedGroup ledGroup,
                initialLit: false, bodyShadowMode: ShadowCastingMode.Off);
            item.LedGroup = ledGroup;

            float topBarY = RackSpecs.BladeHeight * 0.5f - 0.017f;
            DiegeticLabelKit.AttachLabellerNameplate(
                item, go.transform, "ModelBadge", badgeText,
                new Vector3(-0.048f, topBarY, -0.0075f),
                Quaternion.identity, 0.130f, 0.012f, Color.black, emissiveInk: false);

            UnityMeshBridge.AddBoxCollider(go, "ColBlade", bounds.center, bounds.size);
            AttachItemPhysics(item, mass: kind == BladeModelKind.Heavy ? 5.5f : 4.2f);
            item.Blueprint = DynamicVisualKit.BuildMergedBlueprint(prefabName, go, bounds, mesh, _prefabRoot.transform);
            return item;
        }

        // =====================================================================
        // BUILDER: 2U ALL-FLASH STORAGE SERVER (8 Vertical Front Hot-Swap SSD Bays!)
        // =====================================================================
        private static MsrStorageServer BuildStorageServer(MeshData emptyData, MultiConstructor kit, Item wrench, Thing tplAudio)
        {
            var go = CreatePrefabGo(MsrPrefabNames.StorageServer2U, tplAudio);
            var srv = go.AddComponent<MsrStorageServer>();
            srv.SpanUnits = 2;

            Bounds libBounds = new Bounds(new Vector3(0f, Unit2UOffset.y, 0f), new Vector3(0.08f, RackSpecs.UnitPitch * 1.80f, 0.08f));
            InitCommonThing(srv, MsrPrefabNames.StorageServer2U, libBounds, tplAudio);
            InitRackUnitDefaults(srv);

            MeshRenderer mr = UnityMeshBridge.AttachModelWithDynamicLeds(
                go, emptyData, Unit2UOffset, out Mesh mesh, out MsrDynamicLedGroup ledGroup,
                initialLit: false, bodyShadowMode: ShadowCastingMode.Off);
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
        private static MsrNetworkChassis BuildNetworkChassis(MeshData emptyData, MultiConstructor kit, Item wrench, Thing tplAudio)
        {
            var go = CreatePrefabGo(MsrPrefabNames.NetworkChassis1U, tplAudio);
            var net = go.AddComponent<MsrNetworkChassis>();
            net.SpanUnits = 1;

            Bounds libBounds = new Bounds(Vector3.zero, new Vector3(0.08f, RackSpecs.UnitPitch * 0.78f, 0.08f));
            InitCommonThing(net, MsrPrefabNames.NetworkChassis1U, libBounds, tplAudio);
            InitRackUnitDefaults(net);

            MeshRenderer mr = UnityMeshBridge.AttachModelWithDynamicLeds(
                go, emptyData, Vector3.zero, out Mesh mesh, out MsrDynamicLedGroup ledGroup,
                initialLit: false, bodyShadowMode: ShadowCastingMode.Off);
            net.LedGroup = ledGroup;

            // Live Labeller-reactive nameplate on recessed LabelPlate inside top front rail (aligned with 2U servers!)
            GameObject badgeGo = DiegeticLabelKit.AttachLabellerNameplate(
                net, go.transform, "ModelBadge", "STARTER NET",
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
        // BUILDERS: 4 DEDICATED ENTERPRISE NETWORKING & SECURITY APPLIANCES
        // =====================================================================
        private static T BuildEnterprise1UAppliance<T>(
            string prefabName,
            MeshData emptyData,
            string defaultBadge,
            MultiConstructor kit,
            Item wrench,
            Thing tplAudio)
            where T : MsrNetworkApplianceBase
        {
            var go = CreatePrefabGo(prefabName, tplAudio);
            var app = go.AddComponent<T>();
            app.SpanUnits = 1;

            Bounds libBounds = new Bounds(Vector3.zero, new Vector3(0.08f, RackSpecs.UnitPitch * 0.78f, 0.08f));
            InitCommonThing(app, prefabName, libBounds, tplAudio);
            InitRackUnitDefaults(app);

            MeshRenderer mr = UnityMeshBridge.AttachModelWithDynamicLeds(
                go, emptyData, Vector3.zero, out Mesh mesh, out MsrDynamicLedGroup ledGroup,
                initialLit: false, bodyShadowMode: ShadowCastingMode.Off);
            app.LedGroup = ledGroup;

            GameObject badgeGo = DiegeticLabelKit.AttachLabellerNameplate(
                app, go.transform, "ModelBadge", defaultBadge,
                new Vector3(-0.220f, 0.050f, -0.0056f),
                Quaternion.identity, 0.15f, 0.0115f, Color.black, emissiveInk: false);

            var colliders = new List<Collider>();
            // Left ear + right faceplate/ear + top/bottom bezel over left 2 bays + rear body,
            // leaving both left hot-swap bays (X in [-0.316, -0.004], Y in [-0.046, +0.038]) 100% unobstructed!
            colliders.Add(UnityMeshBridge.AddBoxCollider(go, "ColLeftEar",
                new Vector3(-0.351f, 0f, 0.010f), new Vector3(0.070f, RackSpecs.Unit1UHeight, 0.044f)));
            colliders.Add(UnityMeshBridge.AddBoxCollider(go, "ColRightFace",
                new Vector3(0.193f, 0f, 0.010f), new Vector3(0.386f, RackSpecs.Unit1UHeight, 0.044f)));
            colliders.Add(UnityMeshBridge.AddBoxCollider(go, "ColTopBezel",
                new Vector3(-0.158f, 0.050f, 0.017f), new Vector3(0.316f, 0.024f, 0.034f)));
            colliders.Add(UnityMeshBridge.AddBoxCollider(go, "ColBottomBezel",
                new Vector3(-0.158f, -0.054f, 0.017f), new Vector3(0.316f, 0.016f, 0.034f)));
            colliders.Add(UnityMeshBridge.AddBoxCollider(go, "ColRearBody",
                new Vector3(0f, 0f, 0.244f + (RackSpecs.NetworkUnitDepth - 0.244f) * 0.5f),
                new Vector3(RackSpecs.ServerBodyWidth, RackSpecs.Unit1UHeight, RackSpecs.NetworkUnitDepth - 0.244f)));

            var slotInteractables = new List<Interactable>(RackSpecs.Enterprise1UModuleBayCount);
            for (int bay = 0; bay < RackSpecs.Enterprise1UModuleBayCount; bay++)
            {
                Vec3 bayPos = RackSpecs.GetEnterprise1UModuleBayLocalPos(bay);
                AddHardwareSlot(app, slotInteractables, bay,
                    $"ModuleBay{bay + 1}", $"Module Bay {bay + 1}",
                    new Vector3(bayPos.X, bayPos.Y, 0.002f),
                    new Vector3(0.146f, 0.078f, 0.140f),
                    new Vector3(0f, 0f, 0.055f),
                    startOpen: true);
            }

            BuildState bs = UnityMeshBridge.CreateSafeBuildState(mr, colliders, kit, wrench);
            bs.Interactables.AddRange(slotInteractables);
            if (ledGroup != null) bs.LinkedGameObjects.Add(ledGroup.gameObject);
            if (badgeGo != null) bs.LinkedGameObjects.Add(badgeGo);
            app.BuildStates.Add(bs);

            Bounds visualBounds = UnityMeshBridge.ToUnityBounds(emptyData.ComputeBounds(), Vector3.zero);
            app.Blueprint = DynamicVisualKit.BuildMergedBlueprint(prefabName, go, visualBounds, mesh, _prefabRoot.transform);
            return app;
        }

        private static MsrCoreSwitch BuildCoreSwitch(MeshData emptyData, MultiConstructor kit, Item wrench, Thing tplAudio)
        {
            var go = CreatePrefabGo(MsrPrefabNames.CoreSwitch2U, tplAudio);
            var core = go.AddComponent<MsrCoreSwitch>();
            core.SpanUnits = 2;

            Bounds libBounds = new Bounds(new Vector3(0f, Unit2UOffset.y, 0f), new Vector3(0.08f, RackSpecs.UnitPitch * 1.80f, 0.08f));
            InitCommonThing(core, MsrPrefabNames.CoreSwitch2U, libBounds, tplAudio);
            InitRackUnitDefaults(core);

            MeshRenderer mr = UnityMeshBridge.AttachModelWithDynamicLeds(
                go, emptyData, Unit2UOffset, out Mesh mesh, out MsrDynamicLedGroup ledGroup,
                initialLit: false, bodyShadowMode: ShadowCastingMode.Off);
            core.LedGroup = ledGroup;

            GameObject badgeGo = DiegeticLabelKit.AttachLabellerNameplate(
                core, go.transform, "ModelBadge", "CORE SW 2U",
                new Vector3(-0.220f, Unit2UOffset.y + 0.112f, -0.0058f),
                Quaternion.identity, 0.15f, 0.013f, Color.black, emissiveInk: false);

            var colliders = new List<Collider>();
            // Left handle/ear + right Spine Supervisor/handle + top/bottom bezel over left 2x2 trunk bays + rear body,
            // leaving all 4 front trunk bays (X in [-0.316, -0.004]) 100% unobstructed for aiming!
            colliders.Add(UnityMeshBridge.AddBoxCollider(go, "ColLeftHandle",
                new Vector3(-0.351f, Unit2UOffset.y, -0.002f), new Vector3(0.070f, RackSpecs.Unit2UHeight, 0.084f)));
            colliders.Add(UnityMeshBridge.AddBoxCollider(go, "ColRightFace",
                new Vector3(0.193f, Unit2UOffset.y, -0.002f), new Vector3(0.386f, RackSpecs.Unit2UHeight, 0.084f)));
            colliders.Add(UnityMeshBridge.AddBoxCollider(go, "ColTopBezel",
                new Vector3(-0.158f, Unit2UOffset.y + 0.112f, 0.018f), new Vector3(0.316f, 0.030f, 0.036f)));
            colliders.Add(UnityMeshBridge.AddBoxCollider(go, "ColBottomBezel",
                new Vector3(-0.158f, Unit2UOffset.y - 0.117f, 0.018f), new Vector3(0.316f, 0.020f, 0.036f)));
            colliders.Add(UnityMeshBridge.AddBoxCollider(go, "ColRearBody",
                new Vector3(0f, Unit2UOffset.y, 0.244f + (RackSpecs.NetworkUnitDepth - 0.244f) * 0.5f),
                new Vector3(RackSpecs.ServerBodyWidth, RackSpecs.Unit2UHeight, RackSpecs.NetworkUnitDepth - 0.244f)));

            var slotInteractables = new List<Interactable>(MsrCoreSwitch.ModuleBayCount);
            for (int bay = 0; bay < MsrCoreSwitch.ModuleBayCount; bay++)
            {
                Vec3 bayPos = RackSpecs.GetCoreSwitchBayLocalPos(bay);
                AddHardwareSlot(core, slotInteractables, bay,
                    $"ModuleBay{bay + 1}", $"Module Bay {bay + 1}",
                    new Vector3(bayPos.X, bayPos.Y + Unit2UOffset.y, 0.002f),
                    new Vector3(0.146f, 0.078f, 0.140f),
                    new Vector3(0f, 0f, 0.055f),
                    startOpen: true);
            }

            BuildState bs = UnityMeshBridge.CreateSafeBuildState(mr, colliders, kit, wrench);
            bs.Interactables.AddRange(slotInteractables);
            if (ledGroup != null) bs.LinkedGameObjects.Add(ledGroup.gameObject);
            if (badgeGo != null) bs.LinkedGameObjects.Add(badgeGo);
            core.BuildStates.Add(bs);

            Bounds visualBounds = UnityMeshBridge.ToUnityBounds(emptyData.ComputeBounds(), Unit2UOffset);
            core.Blueprint = DynamicVisualKit.BuildMergedBlueprint(MsrPrefabNames.CoreSwitch2U, go, visualBounds, mesh, _prefabRoot.transform);
            return core;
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

        private static MsrPortableComputeServer1U BuildPortableComputeServer1U(Thing tplKit)
        {
            MeshData data = ComputeServer1UModel.Build(openLid: false);
            Bounds bounds = UnityMeshBridge.ToUnityBounds(data.ComputeBounds(), Vector3.zero);

            var go = CreatePrefabGo(MsrPrefabNames.PortableComputeServer1U, tplKit);
            var item = go.AddComponent<MsrPortableComputeServer1U>();
            InitCommonThing(item, MsrPrefabNames.PortableComputeServer1U, bounds, tplKit);

            item.SlotType = Slot.Class.None;
            item.SortingClass = SortingClass.Kits;
            item.MaxQuantity = 1;
            item.InventoryScale = 0.45f;
            item.LocalOffSetInHand = new Vector3(0f, -0.02f, 0.08f);
            item.LocalRotationInHand = new Vector3(0f, 90f, 0f);
            item.Constructables = new List<Structure>();
            item.StackedGeneCollections = new List<GeneCollection>();

            UnityMeshBridge.AttachModelWithDynamicLeds(go, data, Vector3.zero, out Mesh mesh, out _, initialLit: false);
            DiegeticLabelKit.AttachLabellerNameplate(
                item, go.transform, "ModelBadge", "COMPUTE 1U",
                new Vector3(-0.220f, 0.050f, -0.0058f),
                Quaternion.identity, 0.15f, 0.012f, Color.black, emissiveInk: false);
            UnityMeshBridge.AddBoxCollider(go, "ColPortable", bounds.center, bounds.size);
            AttachItemPhysics(item, mass: 7.5f);
            item.Blueprint = DynamicVisualKit.BuildMergedBlueprint(MsrPrefabNames.PortableComputeServer1U, go, bounds, mesh, _prefabRoot.transform);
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
            item.MaxQuantity = (kind == MsrComponentKind.Ram || kind == MsrComponentKind.Drive) ? 16
                             : (kind == MsrComponentKind.FirewallModule ? 4 : 8);
            item.StackedGeneCollections = new List<GeneCollection>();
            AddStackSplitInteractables(item);

            Mesh mesh;
            if (kind == MsrComponentKind.Drive ||
                kind == MsrComponentKind.LanModule ||
                kind == MsrComponentKind.WanModule ||
                kind == MsrComponentKind.FirewallModule)
            {
                // Power-driven hot-swap module/SSD activity LEDs: strictly unlit in-hand & unpowered,
                // light up automatically when slotted into a powered Storage Server or Network Chassis!
                UnityMeshBridge.AttachModelWithDynamicLeds(
                    go, data, Vector3.zero, out mesh, out MsrDynamicLedGroup modLeds,
                    initialLit: false, bodyShadowMode: ShadowCastingMode.Off);
                item.LedGroup = modLeds;
            }
            else
            {
                UnityMeshBridge.AttachMesh(go, data, Vector3.zero, out mesh, ShadowCastingMode.Off);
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

            UnityMeshBridge.AttachModelWithDynamicLeds(
                go, data, Vector3.zero, out Mesh mesh, out MsrDynamicLedGroup modLeds,
                initialLit: false, bodyShadowMode: ShadowCastingMode.Off);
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
                MsrComponentKind expected = compute.GetExpectedKindForSlot(slotIdx);
                if (!(thing is MsrComponentItem comp) || comp.Kind != expected)
                    return false;
                if (!allowMultiStack && comp.Quantity > 1)
                    return false;
                return true;
            }

            if (destinationSlot.Parent is MsrStorageServer)
            {
                if (!(thing is MsrComponentItem comp) || comp.Kind != MsrComponentKind.Drive || comp.IsDriveFailed)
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
                     !(comp is MsrFirewallModuleItem)))
                    return false;
                if (!allowMultiStack && comp.Quantity > 1)
                    return false;
                return true;
            }

            if (destinationSlot.Parent is MsrNetworkApplianceBase appliance)
            {
                if (!(thing is MsrComponentItem comp) || comp.Kind != appliance.AcceptedComponentKind)
                    return false;
                if (!allowMultiStack && comp.Quantity > 1)
                    return false;
                return true;
            }

            if (destinationSlot.Parent is MsrBladeChassis4U)
            {
                if (!(thing is MsrComputeBladeItem))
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

            if (destinationSlot.Parent is MsrBladeWorkbench bwb)
            {
                // Typed 19-slot Blade ESD Staging Organizer (Top-Left 2x CPU, Top-Right 1x GPU, Mid+Front 16x RAM)
                int slotIdx = bwb.Slots != null ? bwb.Slots.IndexOf(destinationSlot) : -1;
                MsrComponentKind expected = MsrBladeWorkbench.ExpectedKindForSlot(slotIdx);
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
