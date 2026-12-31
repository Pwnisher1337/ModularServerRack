using ProcMeshKit;

namespace ModularServerRack.Models
{
    /// <summary>
    /// Composite Datacenter Showcase scenes so you can inspect proportions, alignment,
    /// and Stationeers visual cohesion across the full ecosystem in a single .glb!
    /// </summary>
    public static class ShowcaseModel
    {
        /// <summary>
        /// Fully populated 12U Server Rack (all 12 U-slots filled cleanly with the v0.11.0 5-layer enterprise stack):
        ///   U11      (1U): WAN Edge Router (T4 WAN uplinks)
        ///   U10      (1U): Firewall Appliance (T3 Firewall/Crypto)
        ///   U8..U9   (2U): Core Switch (T3 Spine-Leaf trunks)
        ///   U7       (1U): Access Switch (T2 ToR/EoR ports)
        ///   U6       (1U): 1U Compute Server
        ///   U4..U5   (2U): 2U Compute Server
        ///   U2..U3   (2U): Storage Server #1 (8 vertical hot-swap T4 SSDs)
        ///   U0..U1   (2U): Storage Server #2 (8 vertical hot-swap T3 SSDs)
        /// </summary>
        public static MeshData BuildPopulatedRack()
        {
            var mesh = new MeshData("Showcase_PopulatedRack12U");

            mesh.Append(ServerRackModel.Build(), Vec3.Zero);
            mesh.Append(EnterpriseNetworkingModels.BuildWanRouter(populatedModules: true, previewTier: 4),
                RackSpecs.GetRackMountOrigin(11, 1));
            mesh.Append(EnterpriseNetworkingModels.BuildFirewallAppliance(populatedModules: true, previewTier: 3),
                RackSpecs.GetRackMountOrigin(10, 1));
            mesh.Append(EnterpriseNetworkingModels.BuildCoreSwitch(populatedModules: true, previewTier: 3),
                RackSpecs.GetRackMountOrigin(8, 2));
            mesh.Append(EnterpriseNetworkingModels.BuildAccessSwitch(populatedModules: true, previewTier: 2),
                RackSpecs.GetRackMountOrigin(7, 1));
            mesh.Append(ComputeServer1UModel.Build(openLid: false),
                RackSpecs.GetRackMountOrigin(6, 1));
            mesh.Append(ComputeServerModel.Build(openLid: false),
                RackSpecs.GetRackMountOrigin(4, 2));

            mesh.Append(StorageServerModel.Build(populatedDrives: true, previewDriveTier: 4),
                RackSpecs.GetRackMountOrigin(2, 2));
            mesh.Append(StorageServerModel.Build(populatedDrives: true, previewDriveTier: 3),
                RackSpecs.GetRackMountOrigin(0, 2));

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
            MeshData hero = StoreGalleryModel.BuildGallery01DatacenterHero();
            var named = new MeshData("Workshop_HeroPreview");
            named.Append(hero, Vec3.Zero);
            return named;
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
                mesh.Append(ComponentItemsModel.BuildStorageDrive(true, tier), new Vec3(x, 0.0855f, 0.50f));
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
                mesh.Append(ComponentItemsModel.BuildStorageDrive(true, tier), new Vec3(x, 0.0855f, 0f));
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
                mesh.Append(ComponentItemsModel.BuildLanModule(true, tier), new Vec3(x, 0.0405f, 0f));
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
                mesh.Append(ComponentItemsModel.BuildWanModule(true, tier), new Vec3(x, 0.0405f, 0f));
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
