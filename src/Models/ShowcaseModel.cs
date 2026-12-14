using ProcMeshKit;
using static ProcMeshKit.IndustrialPrimitives;

namespace ModularServerRack.Models
{
    /// <summary>
    /// Composite Datacenter Showcase scenes so you can inspect proportions, alignment,
    /// and Stationeers visual cohesion across the full ecosystem in a single .glb!
    /// </summary>
    public static class ShowcaseModel
    {
        /// <summary>
        /// Fully populated 12U Server Rack (all 12 U-slots filled cleanly):
        ///   U11      (1U): Modular Network Chassis (WAN Edge Gateway — 4x WAN T1..T4)
        ///   U10      (1U): Modular Network Chassis (LAN Core Switch  — 4x LAN T1..T4)
        ///   U8..U9   (2U): Compute Server #1
        ///   U6..U7   (2U): Compute Server #2
        ///   U4..U5   (2U): Compute Server #3
        ///   U2..U3   (2U): Storage Server #1 (8 vertical hot-swap SSDs)
        ///   U0..U1   (2U): Storage Server #2 (8 vertical hot-swap SSDs)
        /// </summary>
        public static MeshData BuildPopulatedRack()
        {
            var mesh = new MeshData("Showcase_PopulatedRack12U");

            mesh.Append(ServerRackModel.Build(), Vec3.Zero);
            mesh.Append(NetworkChassisModel.Build(populatedModules: true, NetworkChassisModel.PreviewPreset.WanEdgeGateway),
                RackSpecs.GetRackMountOrigin(11, 1));
            mesh.Append(NetworkChassisModel.Build(populatedModules: true, NetworkChassisModel.PreviewPreset.LanCoreSwitch),
                RackSpecs.GetRackMountOrigin(10, 1));

            var compute = ComputeServerModel.Build(openLid: false);
            mesh.Append(compute, RackSpecs.GetRackMountOrigin(8, 2));
            mesh.Append(compute, RackSpecs.GetRackMountOrigin(6, 2));
            mesh.Append(compute, RackSpecs.GetRackMountOrigin(4, 2));

            var storage = StorageServerModel.Build(populatedDrives: true);
            mesh.Append(storage, RackSpecs.GetRackMountOrigin(2, 2));
            mesh.Append(storage, RackSpecs.GetRackMountOrigin(0, 2));

            return mesh;
        }

        /// <summary>
        /// Server Assembly Workbench holding an Open-Lid 2U Compute Server (with CPU + 4 RAM + 2 GPUs installed)
        /// plus spare parts resting cleanly in the right-side organizer tray!
        /// </summary>
        public static MeshData BuildWorkbenchWithServer()
        {
            var mesh = new MeshData("Showcase_WorkbenchAssembly");

            mesh.Append(WorkbenchModel.Build(), Vec3.Zero);

            // Drop the Open-Lid Populated 2U Compute Server straight onto the ESD mat between the clamps!
            var openServer = ComputeServerModel.Build(openLid: true, populated: true);
            float serverCenterY = RackSpecs.WorkbenchHeight + 0.007f + RackSpecs.Unit2UHeight * 0.5f;
            float serverFrontZ = RackSpecs.WorkbenchServerCenterZ - RackSpecs.ComputeServerDepth * 0.5f;
            mesh.Append(openServer, new Vec3(RackSpecs.WorkbenchServerCenterX, serverCenterY, serverFrontZ));

            // Prepped full-server staging kit resting cleanly in the 14 right-side organizer slots:
            // Top: 4 GPUs (T1..T4 showcase), Middle: 8 ECC RAM DIMMs (T2/T3), Bottom: 2 CPUs (T3)
            for (int g = 0; g < RackSpecs.WorkbenchGpuStagingCount; g++)
                mesh.Append(ComponentItemsModel.BuildGpuCard(g + 1), RackSpecs.GetWorkbenchGpuSlotPos(g));
            for (int r = 0; r < RackSpecs.WorkbenchRamStagingCount; r++)
                mesh.Append(ComponentItemsModel.BuildRamStick((r / 2) + 1), RackSpecs.GetWorkbenchRamSlotPos(r));
            for (int c = 0; c < RackSpecs.WorkbenchCpuStagingCount; c++)
                mesh.Append(ComponentItemsModel.BuildCpu(true, c == 0 ? 2 : 3), RackSpecs.GetWorkbenchCpuSlotPos(c));

            return mesh;
        }

        /// <summary>
        /// Full Datacenter Diorama: Populated 12U Server Rack standing flush beside the 3x2 Assembly Workbench!
        /// </summary>
        public static MeshData BuildFullDatacenterDiorama()
        {
            var mesh = new MeshData("Showcase_DatacenterDiorama");
            mesh.Append(BuildPopulatedRack(), new Vec3(-0.76f, 0f, 0f));
            mesh.Append(BuildWorkbenchWithServer(), new Vec3(0.52f, 0f, 0f));
            return mesh;
        }

        /// <summary>
        /// Widescreen 16:9 Steam Workshop Hero Scene:
        ///   - 3 distinct populated 12U Server Racks aligned on exact 1.00m Stationeers SmallGrid pitch:
        ///       Left   (X = -1.75): All-Flash SAN Storage Rack (T1..T4 vertical SSD progression)
        ///       Center (X = -0.75): Core Network &amp; Hybrid Rack (Firewall + LAN/WAN + Compute + Storage)
        ///       Right  (X = +0.25): High-Density Compute Rack (Network + 1U Blanking Plate + 5x 2U Compute)
        ///   - Server Assembly Workbench flush beside Rack 3 (X = +1.50) with Open-Lid Populated 2U Compute Server
        ///     and all 14 staged GPU/RAM/CPU components on the right ESD tray.
        ///   - Grounded on a beveled Stationeers industrial floor deck (top at Y = 0.143m, 2mm below the 0.145m
        ///     above-floor seating collars so subfloor vaults &amp; leg anchors sit recessed realistically).
        /// </summary>
        public static MeshData BuildWorkshopHeroScene()
        {
            var mesh = new MeshData("Workshop_HeroPreview");

            // 1. Disjoint 3D-grooved Stationeers Composite Floor Deck plinth (hides 0..0.145 subfloor vaults with zero Z-fighting!)
            //    Outer DarkChassis plinth stops at Y = 0.138m; disjoint StationSlate tiles & AccentOrange stripe sit at Y = 0.136..0.1435m
            //    (5.5mm proud of the plinth, 1.5mm below the 0.145m Rack/Workbench collars, separated by real 4-14mm recessed grooves!).
            const float deckW = 4.96f;
            const float deckD = 1.54f;
            const float deckMinY = -0.015f;
            const float plinthTopY = 0.138f;
            const float tileMinY = 0.136f;
            const float tileTopY = 0.1435f;
            const float tileH = tileTopY - tileMinY;
            const float tileCenterY = (tileMinY + tileTopY) * 0.5f;
            const float deckCenterZ = -0.06f; // Slight 34cm front aisle walkway apron in front of racks & bench

            AddChamferedBox(mesh, MaterialRole.DarkChassis,
                new Vec3(0f, (deckMinY + plinthTopY) * 0.5f, deckCenterZ),
                new Vec3(deckW, plinthTopY - deckMinY, deckD), 0.010f);

            // 4 disjoint equipment bay spans along X (real 14mm recessed dark channels at X = -1.25, -0.25, +0.75)
            (float x0, float x1)[] baySpans =
            {
                (-2.445f, -1.257f),
                (-1.243f, -0.257f),
                (-0.243f,  0.743f),
                ( 0.757f,  2.445f),
            };
            for (int i = 0; i < baySpans.Length; i++)
            {
                // Rear equipment bay tiles (under the 3 Racks & Workbench)
                AddFloorTile(mesh, MaterialRole.StationSlate, baySpans[i].x0, baySpans[i].x1, -0.538f, 0.675f, tileCenterY, tileH);
                // Inner front walkway tiles (separated from bays by a 14mm groove at Z = -0.552..-0.538)
                AddFloorTile(mesh, MaterialRole.StationSlate, baySpans[i].x0, baySpans[i].x1, -0.710f, -0.552f, tileCenterY, tileH);
            }

            // Disjoint burnt-orange Stationeers safety hazard stripe (Z = -0.738..-0.714) flanked by matching endcaps
            AddFloorTile(mesh, MaterialRole.AccentOrange, -2.390f,  2.390f, -0.738f, -0.714f, tileCenterY, tileH);
            AddFloorTile(mesh, MaterialRole.StationSlate, -2.445f, -2.394f, -0.738f, -0.714f, tileCenterY, tileH);
            AddFloorTile(mesh, MaterialRole.StationSlate,  2.394f,  2.445f, -0.738f, -0.714f, tileCenterY, tileH);

            // Outer front walkway curb strip (Z = -0.795..-0.742)
            AddFloorTile(mesh, MaterialRole.StationSlate, -2.445f,  2.445f, -0.795f, -0.742f, tileCenterY, tileH);

            // Shared reusable hardware sub-meshes
            MeshData rackFrame = ServerRackModel.Build();
            MeshData computeClosed = ComputeServerModel.Build(openLid: false);
            MeshData blankingPlate = BlankingPlateModel.Build();
            MeshData storageT1 = StorageServerModel.Build(populatedDrives: true, previewDriveTier: 1);
            MeshData storageT2 = StorageServerModel.Build(populatedDrives: true, previewDriveTier: 2);
            MeshData storageT3 = StorageServerModel.Build(populatedDrives: true, previewDriveTier: 3);
            MeshData storageT4 = StorageServerModel.Build(populatedDrives: true, previewDriveTier: 4);
            MeshData netSecurity = NetworkChassisModel.Build(populatedModules: true, NetworkChassisModel.PreviewPreset.SecurityEdge);
            MeshData netLan = NetworkChassisModel.Build(populatedModules: true, NetworkChassisModel.PreviewPreset.LanCoreSwitch);
            MeshData netMixed = NetworkChassisModel.Build(populatedModules: true, NetworkChassisModel.PreviewPreset.MixedEnterprise);

            // 2. Rack 1 (Left, X = -1.75): All-Flash SAN Storage Rack (T1 -> T4 SSD visual progression!)
            Vec3 r1 = new Vec3(-1.75f, 0f, 0f);
            mesh.Append(rackFrame, r1);
            mesh.Append(storageT4, r1 + RackSpecs.GetRackMountOrigin(10, 2));
            mesh.Append(storageT3, r1 + RackSpecs.GetRackMountOrigin(8, 2));
            mesh.Append(storageT3, r1 + RackSpecs.GetRackMountOrigin(6, 2));
            mesh.Append(storageT2, r1 + RackSpecs.GetRackMountOrigin(4, 2));
            mesh.Append(storageT2, r1 + RackSpecs.GetRackMountOrigin(2, 2));
            mesh.Append(storageT1, r1 + RackSpecs.GetRackMountOrigin(0, 2));

            // 3. Rack 2 (Center, X = -0.75): Core Network, Security & Hybrid Rack
            Vec3 r2 = new Vec3(-0.75f, 0f, 0f);
            mesh.Append(rackFrame, r2);
            mesh.Append(netSecurity, r2 + RackSpecs.GetRackMountOrigin(11, 1));
            mesh.Append(netLan,      r2 + RackSpecs.GetRackMountOrigin(10, 1));
            mesh.Append(computeClosed, r2 + RackSpecs.GetRackMountOrigin(8, 2));
            mesh.Append(computeClosed, r2 + RackSpecs.GetRackMountOrigin(6, 2));
            mesh.Append(storageT4,     r2 + RackSpecs.GetRackMountOrigin(4, 2));
            mesh.Append(storageT3,     r2 + RackSpecs.GetRackMountOrigin(2, 2));
            mesh.Append(storageT2,     r2 + RackSpecs.GetRackMountOrigin(0, 2));

            // 4. Rack 3 (Right-Center, X = +0.25): High-Density Compute Cluster Rack
            Vec3 r3 = new Vec3(0.25f, 0f, 0f);
            mesh.Append(rackFrame, r3);
            mesh.Append(netMixed,      r3 + RackSpecs.GetRackMountOrigin(11, 1));
            mesh.Append(blankingPlate, r3 + RackSpecs.GetRackMountOrigin(10, 1));
            mesh.Append(computeClosed, r3 + RackSpecs.GetRackMountOrigin(8, 2));
            mesh.Append(computeClosed, r3 + RackSpecs.GetRackMountOrigin(6, 2));
            mesh.Append(computeClosed, r3 + RackSpecs.GetRackMountOrigin(4, 2));
            mesh.Append(computeClosed, r3 + RackSpecs.GetRackMountOrigin(2, 2));
            mesh.Append(computeClosed, r3 + RackSpecs.GetRackMountOrigin(0, 2));

            // 5. Server Assembly Workbench (Right, X = +1.50): Open-Lid 2U Compute Server + 14 Staged Parts
            mesh.Append(BuildWorkbenchWithServer(), new Vec3(1.50f, 0f, 0f));

            return mesh;
        }

        private static void AddFloorTile(MeshData target, MaterialRole role, float x0, float x1, float z0, float z1, float cy, float h)
        {
            AddBox(target, role, new Vec3((x0 + x1) * 0.5f, cy, (z0 + z1) * 0.5f), new Vec3(x1 - x0, h, z1 - z0));
        }

        /// <summary>
        /// Side-by-side T1 -> T4 visual progression lineup for CPUs, RAM, GPUs, and Hot-Swap Drives.
        /// </summary>
        public static MeshData BuildComponentTiersShowcase()
        {
            var mesh = new MeshData("Showcase_ComponentTiers");
            for (int tier = 1; tier <= 4; tier++)
            {
                float x = (tier - 2.5f) * 0.24f;
                mesh.Append(ComponentItemsModel.BuildCpu(true, tier), new Vec3(x, 0f, -0.32f));
                mesh.Append(ComponentItemsModel.BuildRamStick(tier), new Vec3(x, 0f, -0.10f));
                mesh.Append(ComponentItemsModel.BuildGpuCard(tier), new Vec3(x, 0f, 0.20f));
                mesh.Append(ComponentItemsModel.BuildStorageDrive(true, tier), new Vec3(x, 0.082f, 0.50f));
            }
            return mesh;
        }
        /// <summary>
        /// Side-by-side close-up of T1 -> T4 Enterprise ECC Server RAM sticks showing chip-count & color progression.
        /// </summary>
        public static MeshData BuildRamTiersShowcase()
        {
            var mesh = new MeshData("Showcase_RamTiers");
            for (int tier = 1; tier <= 4; tier++)
            {
                // Rotate 90 deg so the broad chip-populated face directly faces the front camera!
                float z = (tier - 2.5f) * 0.048f;
                mesh.Append(ComponentItemsModel.BuildRamStick(tier), new Vec3(0f, 0f, z), 90f);
            }
            return mesh;
        }
        /// <summary>
        /// Side-by-side close-up of T1 -> T4 Enterprise Server CPUs showing fin height, heatpipes & metal tier coding.
        /// </summary>
        public static MeshData BuildCpuTiersShowcase()
        {
            var mesh = new MeshData("Showcase_CpuTiers");
            for (int tier = 1; tier <= 4; tier++)
            {
                float x = (tier - 2.5f) * 0.140f;
                mesh.Append(ComponentItemsModel.BuildCpu(true, tier), new Vec3(x, 0f, 0f));
            }
            return mesh;
        }
        /// <summary>
        /// Side-by-side close-up of T1 -> T4 Enterprise Datacenter PCIe GPUs (Black -> Gray -> Copper -> Gold).
        /// </summary>
        public static MeshData BuildGpuTiersShowcase()
        {
            var mesh = new MeshData("Showcase_GpuTiers");
            for (int tier = 1; tier <= 4; tier++)
            {
                // Orient broad shroud face toward the front camera with clean spacing!
                float z = (tier - 2.5f) * 0.092f;
                mesh.Append(ComponentItemsModel.BuildGpuCard(tier), new Vec3(0f, 0f, z), 90f);
            }
            return mesh;
        }
        /// <summary>
        /// Side-by-side close-up of T1 -> T4 Vertical Enterprise All-Flash SSD Blades (Black -> Gray -> Copper -> Gold).
        /// </summary>
        public static MeshData BuildDriveTiersShowcase()
        {
            var mesh = new MeshData("Showcase_DriveTiers");
            for (int tier = 1; tier <= 4; tier++)
            {
                float x = (tier - 2.5f) * 0.082f;
                mesh.Append(ComponentItemsModel.BuildStorageDrive(true, tier), new Vec3(x, 0.082f, 0f));
            }
            return mesh;
        }

        /// <summary>
        /// Side-by-side close-up of T1 -> T4 Hot-Swap Enterprise LAN Switch Modules (Black -> Gray -> Copper -> Gold).
        /// </summary>
        public static MeshData BuildLanModuleTiersShowcase()
        {
            var mesh = new MeshData("Showcase_LanModuleTiers");
            for (int tier = 1; tier <= 4; tier++)
            {
                float x = (tier - 2.5f) * 0.168f;
                mesh.Append(ComponentItemsModel.BuildLanModule(true, tier), new Vec3(x, 0.038f, 0f));
            }
            return mesh;
        }

        /// <summary>
        /// Side-by-side close-up of T1 -> T4 Hot-Swap Enterprise WAN Uplink Modules (Black -> Gray -> Copper -> Gold).
        /// </summary>
        public static MeshData BuildWanModuleTiersShowcase()
        {
            var mesh = new MeshData("Showcase_WanModuleTiers");
            for (int tier = 1; tier <= 4; tier++)
            {
                float x = (tier - 2.5f) * 0.168f;
                mesh.Append(ComponentItemsModel.BuildWanModule(true, tier), new Vec3(x, 0.038f, 0f));
            }
            return mesh;
        }

        /// <summary>
        /// Side-by-side lineup of all 3 industrial Construction Kits:
        /// Left: Kit (12U Server Rack) [Orange Freight Crate],
        /// Center: Kit (Server Assembly Workbench) [Red Workshop Chest],
        /// Right: Kit (Rack Servers) [Blue Pelican Flight Case].
        /// </summary>
        public static MeshData BuildKitsShowcase()
        {
            var mesh = new MeshData("Showcase_Kits");
            mesh.Append(KitModels.BuildHardwareKit("ItemKitRack12U", MaterialRole.AccentOrange, KitVariant.RackCrate), new Vec3(-0.44f, 0f, 0f));
            mesh.Append(KitModels.BuildHardwareKit("ItemKitWorkbench", MaterialRole.AccentRed, KitVariant.WorkbenchChest), new Vec3(0.00f, 0f, 0f));
            mesh.Append(KitModels.BuildHardwareKit("ItemKitServers", MaterialRole.AccentBlue, KitVariant.ServerFlightCase), new Vec3(0.46f, 0f, 0f));
            return mesh;
        }
    }
}
