using ProcMeshKit;
using static ProcMeshKit.IndustrialPrimitives;

namespace ModularServerRack.Models
{
    /// <summary>
    /// Curated 16:9 Steam Workshop &amp; Store Gallery showcase dioramas highlighting every piece of hardware
    /// in Modular Server Rack on matching dark Stationeers studio display plinths.
    /// </summary>
    public static class StoreGalleryModel
    {
        /// <summary>
        /// Helper: builds a sleek dark Stationeers beveled studio plinth with a subtle burnt-orange front trim stripe.
        /// Top surface sits cleanly at `topY` (so placed hardware rests flush with zero Z-fighting).
        /// </summary>
        private static void AddStudioPlinth(MeshData mesh, float width, float depth, float topY, float thickness = 0.045f, float centerZ = 0f, bool orangeStripe = true)
        {
            float baseTop = topY - 0.004f;
            float minY = topY - thickness;
            AddChamferedBox(mesh, MaterialRole.DarkChassis,
                new Vec3(0f, (minY + baseTop) * 0.5f, centerZ),
                new Vec3(width, baseTop - minY, depth), 0.008f);

            float tileMin = baseTop - 0.002f;
            float tileH = topY - tileMin;
            float tileCy = (tileMin + topY) * 0.5f;
            float frontZ = centerZ - depth * 0.5f;
            float rearZ = centerZ + depth * 0.5f;

            if (orangeStripe && depth >= 0.45f)
            {
                float stripeFront = frontZ + 0.036f;
                float stripeRear = stripeFront + 0.018f;
                AddBox(mesh, MaterialRole.StationSlate,
                    new Vec3(0f, tileCy, (stripeRear + 0.006f + rearZ - 0.016f) * 0.5f),
                    new Vec3(width - 0.032f, tileH, (rearZ - 0.016f) - (stripeRear + 0.006f)));
                AddBox(mesh, MaterialRole.AccentOrange,
                    new Vec3(0f, tileCy, (stripeFront + stripeRear) * 0.5f),
                    new Vec3(width - 0.056f, tileH, stripeRear - stripeFront));
                AddBox(mesh, MaterialRole.StationSlate,
                    new Vec3(0f, tileCy, (frontZ + 0.016f + stripeFront - 0.006f) * 0.5f),
                    new Vec3(width - 0.032f, tileH, (stripeFront - 0.006f) - (frontZ + 0.016f)));
            }
            else
            {
                AddBox(mesh, MaterialRole.StationSlate,
                    new Vec3(0f, tileCy, centerZ),
                    new Vec3(width - 0.028f, tileH, depth - 0.028f));
            }
        }

        private static void AddFloorDeck(MeshData mesh, float deckW, float deckD, float deckCenterZ, (float x0, float x1)[] baySpans)
        {
            const float deckMinY = -0.015f;
            const float plinthTopY = 0.138f;
            const float tileMinY = 0.136f;
            const float tileTopY = 0.1435f;
            const float tileH = tileTopY - tileMinY;
            const float tileCy = (tileMinY + tileTopY) * 0.5f;

            AddChamferedBox(mesh, MaterialRole.DarkChassis,
                new Vec3(0f, (deckMinY + plinthTopY) * 0.5f, deckCenterZ),
                new Vec3(deckW, plinthTopY - deckMinY, deckD), 0.010f);

            float halfW = deckW * 0.5f - 0.035f;
            float rearZ = deckCenterZ + deckD * 0.5f - 0.035f;
            float frontZ = deckCenterZ - deckD * 0.5f + 0.035f;

            for (int i = 0; i < baySpans.Length; i++)
            {
                AddFloorTile(mesh, MaterialRole.StationSlate, baySpans[i].x0, baySpans[i].x1, -0.538f, rearZ, tileCy, tileH);
                AddFloorTile(mesh, MaterialRole.StationSlate, baySpans[i].x0, baySpans[i].x1, -0.710f, -0.552f, tileCy, tileH);
            }

            AddFloorTile(mesh, MaterialRole.AccentOrange, -halfW + 0.055f, halfW - 0.055f, -0.738f, -0.714f, tileCy, tileH);
            AddFloorTile(mesh, MaterialRole.StationSlate, -halfW, -halfW + 0.051f, -0.738f, -0.714f, tileCy, tileH);
            AddFloorTile(mesh, MaterialRole.StationSlate, halfW - 0.051f, halfW, -0.738f, -0.714f, tileCy, tileH);
            AddFloorTile(mesh, MaterialRole.StationSlate, -halfW, halfW, frontZ, -0.742f, tileCy, tileH);
        }

        private static void AddFloorTile(MeshData target, MaterialRole role, float x0, float x1, float z0, float z1, float cy, float h)
        {
            AddBox(target, role, new Vec3((x0 + x1) * 0.5f, cy, (z0 + z1) * 0.5f), new Vec3(x1 - x0, h, z1 - z0));
        }

        // =====================================================================
        // SHOT 01: COMPLETE DATACENTER HERO (All-Flash SAN + Hybrid 1U/2U + 24-Blade 4U Rack + Server Workbench)
        // =====================================================================
        public static MeshData BuildGallery01DatacenterHero()
        {
            var mesh = new MeshData("01_Datacenter_Hero");

            AddFloorDeck(mesh, 4.96f, 1.54f, -0.06f, new[]
            {
                (-2.445f, -1.257f),
                (-1.243f, -0.257f),
                (-0.243f,  0.743f),
                ( 0.757f,  2.445f),
            });

            MeshData rackFrame = ServerRackModel.Build();
            MeshData compute1U = ComputeServer1UModel.Build(openLid: false);
            MeshData compute2U = ComputeServerModel.Build(openLid: false);
            MeshData storageT1 = StorageServerModel.Build(populatedDrives: true, previewDriveTier: 1);
            MeshData storageT2 = StorageServerModel.Build(populatedDrives: true, previewDriveTier: 2);
            MeshData storageT3 = StorageServerModel.Build(populatedDrives: true, previewDriveTier: 3);
            MeshData storageT4 = StorageServerModel.Build(populatedDrives: true, previewDriveTier: 4);
            MeshData wanRouter = EnterpriseNetworkingModels.BuildWanRouter(populatedModules: true, previewTier: 4);
            MeshData fwApp = EnterpriseNetworkingModels.BuildFirewallAppliance(populatedModules: true, previewTier: 3);
            MeshData coreSwitch = EnterpriseNetworkingModels.BuildCoreSwitch(populatedModules: true, previewTier: 3);
            MeshData accessSwitch = EnterpriseNetworkingModels.BuildAccessSwitch(populatedModules: true, previewTier: 2);
            MeshData bladeChassis = BladeChassis4UModel.Build(populatedBlades: true);

            // Rack 1 (Left): All-Flash SAN Storage Rack (T1 -> T4 vertical SSD progression)
            Vec3 r1 = new Vec3(-1.75f, 0f, 0f);
            mesh.Append(rackFrame, r1);
            mesh.Append(storageT4, r1 + RackSpecs.GetRackMountOrigin(10, 2));
            mesh.Append(storageT3, r1 + RackSpecs.GetRackMountOrigin(8, 2));
            mesh.Append(storageT3, r1 + RackSpecs.GetRackMountOrigin(6, 2));
            mesh.Append(storageT2, r1 + RackSpecs.GetRackMountOrigin(4, 2));
            mesh.Append(storageT2, r1 + RackSpecs.GetRackMountOrigin(2, 2));
            mesh.Append(storageT1, r1 + RackSpecs.GetRackMountOrigin(0, 2));

            // Rack 2 (Center): Enterprise 5-Layer Network (WAN/FW/Core/Access) + Compute + Hybrid SAN Rack
            Vec3 r2 = new Vec3(-0.75f, 0f, 0f);
            mesh.Append(rackFrame, r2);
            mesh.Append(wanRouter,    r2 + RackSpecs.GetRackMountOrigin(11, 1));
            mesh.Append(fwApp,        r2 + RackSpecs.GetRackMountOrigin(10, 1));
            mesh.Append(coreSwitch,   r2 + RackSpecs.GetRackMountOrigin(8, 2));
            mesh.Append(accessSwitch, r2 + RackSpecs.GetRackMountOrigin(7, 1));
            mesh.Append(compute1U,    r2 + RackSpecs.GetRackMountOrigin(6, 1));
            mesh.Append(compute2U,    r2 + RackSpecs.GetRackMountOrigin(4, 2));
            mesh.Append(storageT4,    r2 + RackSpecs.GetRackMountOrigin(2, 2));
            mesh.Append(storageT3,    r2 + RackSpecs.GetRackMountOrigin(0, 2));

            // Rack 3 (Right-Center): 24-Node 4U Twin-Node Blade Supercomputer Rack!
            Vec3 r3 = new Vec3(0.25f, 0f, 0f);
            mesh.Append(rackFrame, r3);
            mesh.Append(bladeChassis, r3 + RackSpecs.GetRackMountOrigin(8, 4));
            mesh.Append(bladeChassis, r3 + RackSpecs.GetRackMountOrigin(4, 4));
            mesh.Append(bladeChassis, r3 + RackSpecs.GetRackMountOrigin(0, 4));

            // Right: Server Assembly Workbench with Open-Lid 2U Compute + 14 Staged Parts
            mesh.Append(ShowcaseModel.BuildWorkbenchWithServer(), new Vec3(1.50f, 0f, 0f));

            return mesh;
        }

        // =====================================================================
        // SHOT 02: 4U TWIN-NODE BLADE ECOSYSTEM (4U Blade Rack + 19-Slot Blade Assembly Workbench)
        // =====================================================================
        public static MeshData BuildGallery02BladeEcosystem()
        {
            var mesh = new MeshData("02_Blade_Ecosystem");

            AddFloorDeck(mesh, 2.94f, 1.54f, -0.06f, new[]
            {
                (-1.435f, -0.257f),
                (-0.243f,  1.435f),
            });

            // Left: 12U Rack with 2x Populated 4U Blade Enclosures + 1x Partially Populated (showing green/gold midplane!)
            Vec3 rPos = new Vec3(-0.76f, 0f, 0f);
            mesh.Append(ServerRackModel.Build(), rPos);

            // Top 4U: Empty top row exposing midplane sockets + seated S1/G1/H2 below
            MeshData topEnc = BladeChassis4UModel.Build(populatedBlades: false);
            for (int bay = 2; bay < RackSpecs.BladeBayCount; bay++)
            {
                Vec3 bp = RackSpecs.GetBladeBayLocalPos(bay);
                BladeModelKind k = bay < 4 ? BladeModelKind.Standard : (bay < 6 ? BladeModelKind.Gpu : BladeModelKind.Heavy);
                topEnc.Append(ComputeBladeModel.Build(k, openLid: false), new Vec3(bp.X, bp.Y, 0.001f));
            }
            mesh.Append(topEnc, rPos + RackSpecs.GetRackMountOrigin(8, 4));

            // Middle & Bottom 4U: Fully populated 8-bay enclosures
            MeshData fullEnc = BladeChassis4UModel.Build(populatedBlades: true);
            mesh.Append(fullEnc, rPos + RackSpecs.GetRackMountOrigin(4, 4));
            mesh.Append(fullEnc, rPos + RackSpecs.GetRackMountOrigin(0, 4));

            // Right: Blade Assembly Workbench with Open-Lid Blade H2 (2C/16R) + all 19 staged parts!
            mesh.Append(BladeWorkbenchModel.Build(populatedPreview: true, previewBlade: BladeModelKind.Heavy), new Vec3(0.52f, 0f, 0f));

            return mesh;
        }

        // =====================================================================
        // SHOT 03: STEALTH COMPUTE BLADES S1 / G1 / H2 (Closed Fronts + Stepped Open-Lid Interiors)
        // =====================================================================
        public static MeshData BuildGallery03ComputeBlades()
        {
            var mesh = new MeshData("03_Compute_Blades_S1_G1_H2");

            // Main lower display table for closed stealth cartridges (front row)
            const float frontTopY = 0.045f;
            AddStudioPlinth(mesh, 1.46f, 1.92f, frontTopY, thickness: 0.055f, centerZ: 0.42f, orangeStripe: true);

            // Stepped rear riser platform elevating the open-lid interiors cleanly above the closed front row!
            const float rearTopY = 0.215f;
            AddChamferedBox(mesh, MaterialRole.DarkChassis,
                new Vec3(0f, (frontTopY + rearTopY - 0.006f) * 0.5f, 0.84f),
                new Vec3(1.36f, rearTopY - frontTopY - 0.006f, 0.90f), 0.008f);
            AddBox(mesh, MaterialRole.StationSlate,
                new Vec3(0f, rearTopY - 0.004f, 0.84f),
                new Vec3(1.33f, 0.008f, 0.87f));

            BladeModelKind[] kinds = { BladeModelKind.Standard, BladeModelKind.Gpu, BladeModelKind.Heavy };
            int[] openTiers = { 3, 4, 4 };
            float[] xs = { -0.43f, 0f, 0.43f };

            for (int i = 0; i < 3; i++)
            {
                // Front Row: Closed stealth grayscale armored blade (Z = -0.42 .. +0.35)
                mesh.Append(ComputeBladeModel.Build(kinds[i], openLid: false),
                    new Vec3(xs[i], frontTopY + RackSpecs.BladeHeight * 0.5f, -0.42f));

                // Rear Stepped Row: Open-Lid Populated blade showing internal CPU/RAM/90-deg GPU layout (Z = +0.44 .. +1.21)
                mesh.Append(ComputeBladeModel.Build(kinds[i], openLid: true, populatedHardware: true, previewTier: openTiers[i]),
                    new Vec3(xs[i], rearTopY + RackSpecs.BladeHeight * 0.5f, 0.44f));
            }

            return mesh;
        }

        // =====================================================================
        // SHOT 04: COMPLETE RACK SERVER & ENTERPRISE NETWORKING LINEUP (1U / 2U / 4U Units)
        // =====================================================================
        public static MeshData BuildGallery04RackServers()
        {
            var mesh = new MeshData("04_Rack_Servers_Catalog");

            const float baseTopY = 0.055f;
            AddStudioPlinth(mesh, 3.60f, 2.18f, baseTopY, thickness: 0.065f, centerZ: 0.46f, orangeStripe: true);

            // Rear stepped riser for tall & open-lid hero units
            const float rearTopY = 0.270f;
            AddChamferedBox(mesh, MaterialRole.DarkChassis,
                new Vec3(0f, (baseTopY + rearTopY - 0.006f) * 0.5f, 0.96f),
                new Vec3(3.48f, rearTopY - baseTopY - 0.006f, 1.00f), 0.008f);
            AddBox(mesh, MaterialRole.StationSlate,
                new Vec3(0f, rearTopY - 0.004f, 0.96f),
                new Vec3(3.44f, 0.008f, 0.96f));

            float col1 = -1.29f;
            float col2 = -0.43f;
            float col3 =  0.43f;
            float col4 =  1.29f;

            // Rear Elevated Row (Z = +0.52 .. +1.35):
            //   Col 1: Open-Lid Populated 2U Compute Server (2 CPU, 8 RAM, 4 GPU)
            //   Col 2: 4U Twin-Node Blade Enclosure (8 mixed stealth blades)
            //   Col 3: 2U All-Flash Storage Server (8 vertical hot-swap T4 SSDs)
            //   Col 4: 2U Core Switch (T3) + 1U WAN Edge Router (T4) stacked cleanly on top
            mesh.Append(ComputeServerModel.Build(openLid: true, populated: true),
                new Vec3(col1, rearTopY + RackSpecs.Unit2UHeight * 0.5f, 0.52f));
            mesh.Append(BladeChassis4UModel.Build(populatedBlades: true),
                new Vec3(col2, rearTopY + RackSpecs.Unit4UHeight * 0.5f, 0.52f));
            mesh.Append(StorageServerModel.Build(populatedDrives: true, previewDriveTier: 4),
                new Vec3(col3, rearTopY + RackSpecs.Unit2UHeight * 0.5f, 0.52f));
            mesh.Append(EnterpriseNetworkingModels.BuildCoreSwitch(populatedModules: true, previewTier: 3),
                new Vec3(col4, rearTopY + RackSpecs.Unit2UHeight * 0.5f, 0.52f));
            mesh.Append(EnterpriseNetworkingModels.BuildWanRouter(populatedModules: true, previewTier: 4),
                new Vec3(col4, rearTopY + RackSpecs.Unit2UHeight + 0.006f + RackSpecs.Unit1UHeight * 0.5f, 0.52f));

            // Front Lower Row (Z = -0.50 .. +0.33):
            //   Col 1: Open-Lid Populated 1U Compute Server (1 CPU, 4 RAM)
            //   Col 2: Closed 2U Compute Server (front cooling cartridges + OS boot bays)
            //   Col 3: 1U Access Switch (T2) + 1U Firewall Appliance (T3) stacked cleanly on top
            //   Col 4: 1U Starter Network Chassis + 1U Blanking Plate stacked cleanly on top
            mesh.Append(ComputeServer1UModel.Build(openLid: true, populated: true),
                new Vec3(col1, baseTopY + RackSpecs.Unit1UHeight * 0.5f, -0.50f));
            mesh.Append(ComputeServerModel.Build(openLid: false),
                new Vec3(col2, baseTopY + RackSpecs.Unit2UHeight * 0.5f, -0.50f));
            mesh.Append(EnterpriseNetworkingModels.BuildAccessSwitch(populatedModules: true, previewTier: 2),
                new Vec3(col3, baseTopY + RackSpecs.Unit1UHeight * 0.5f, -0.50f));
            mesh.Append(EnterpriseNetworkingModels.BuildFirewallAppliance(populatedModules: true, previewTier: 3),
                new Vec3(col3, baseTopY + RackSpecs.Unit1UHeight + 0.006f + RackSpecs.Unit1UHeight * 0.5f, -0.50f));
            mesh.Append(NetworkChassisModel.Build(populatedModules: true, NetworkChassisModel.PreviewPreset.SecurityEdge),
                new Vec3(col4, baseTopY + RackSpecs.Unit1UHeight * 0.5f, -0.50f));
            mesh.Append(BlankingPlateModel.Build(),
                new Vec3(col4, baseTopY + RackSpecs.Unit1UHeight + 0.006f + RackSpecs.Unit1UHeight * 0.5f, -0.50f));

            return mesh;
        }

        // =====================================================================
        // SHOT 05: COMPLETE T1 -> T4 HARDWARE MATRIX (ALL 7 FAMILIES) + CONSTRUCTION KITS
        //          Stepped multi-tier risers guarantee 100% unobstructed front faces on every module!
        // =====================================================================
        public static MeshData BuildGallery05ComponentsAndKits()
        {
            var mesh = new MeshData("05_Components_T1_to_T4");

            const float topY = 0.045f;
            AddStudioPlinth(mesh, 2.66f, 1.88f, topY, thickness: 0.055f, centerZ: 0.22f, orangeStripe: true);

            // Subtle ESD mat inset for Left Internal Compute Block (X in [-1.24 .. -0.05])
            AddBox(mesh, MaterialRole.RubberMat, new Vec3(-0.645f, topY + 0.0015f, 0.22f), new Vec3(1.19f, 0.003f, 1.66f));
            // Subtle ESD mat inset for Right Hot-Swap Modules Block (X in [+0.05 .. +1.24])
            AddBox(mesh, MaterialRole.RubberMat, new Vec3( 0.645f, topY + 0.0015f, 0.22f), new Vec3(1.19f, 0.003f, 1.66f));

            float matY = topY + 0.003f;

            // --- LEFT BLOCK: Internal Compute Components (T1 Black -> T2 Gray -> T3 Copper -> T4 Gold) + Rear Kits ---
            float kitRiserY = matY + 0.165f;
            AddChamferedBox(mesh, MaterialRole.DarkChassis,
                new Vec3(-0.645f, (matY + kitRiserY - 0.004f) * 0.5f, 0.78f),
                new Vec3(1.14f, kitRiserY - matY - 0.004f, 0.36f), 0.006f);
            AddBox(mesh, MaterialRole.StationSlate,
                new Vec3(-0.645f, kitRiserY - 0.003f, 0.78f), new Vec3(1.11f, 0.006f, 0.33f));

            mesh.Append(KitModels.BuildHardwareKit("GalKitRack", MaterialRole.AccentOrange, KitVariant.RackCrate),
                new Vec3(-0.99f, kitRiserY, 0.78f));
            mesh.Append(KitModels.BuildHardwareKit("GalKitBench", MaterialRole.AccentRed, KitVariant.WorkbenchChest),
                new Vec3(-0.61f, kitRiserY, 0.78f));
            mesh.Append(KitModels.BuildHardwareKit("GalKitBlade", MaterialRole.AccentBlue, KitVariant.RackCrate),
                new Vec3(-0.23f, kitRiserY, 0.78f));

            for (int tier = 1; tier <= 4; tier++)
            {
                float x = -1.01f + (tier - 1) * 0.245f;

                // Mid-Rear Row (Z = +0.34): Enterprise Compute GPU Accelerators
                mesh.Append(ComponentItemsModel.BuildGpuCard(tier), new Vec3(x, matY, 0.34f));

                // Mid-Front Row (Z = -0.06): Server CPUs (growing fin stacks + copper/gold cores)
                mesh.Append(ComponentItemsModel.BuildCpu(true, tier), new Vec3(x, matY, -0.06f));

                // Front Row (Z = -0.42): ECC RAM Sticks rotated broadside (4/6/8/12 chips)
                mesh.Append(ComponentItemsModel.BuildRamStick(tier), new Vec3(x, matY, -0.42f), 90f);
            }

            // --- RIGHT BLOCK: 4 Stepped Risers for Hot-Swap Rack Modules (WAN, LAN, Firewall/Crypto, SSD — T1..T4!) ---
            // Tier 1 (Front, Y = matY, Z = -0.56): 4x Hot-Swap WAN Uplink Modules (T1 -> T4)
            for (int tier = 1; tier <= 4; tier++)
            {
                float wx = 0.24f + (tier - 1) * 0.265f;
                mesh.Append(ComponentItemsModel.BuildWanModule(true, tier), new Vec3(wx, matY + 0.038f, -0.56f));
            }

            // Tier 2 (Stepped Riser #1, Y = matY + 0.090, Z = -0.22): 4x Hot-Swap LAN Switch Modules (T1 -> T4)
            float lanRiserY = matY + 0.090f;
            AddChamferedBox(mesh, MaterialRole.DarkChassis,
                new Vec3(0.645f, (matY + lanRiserY - 0.004f) * 0.5f, -0.09f),
                new Vec3(1.14f, lanRiserY - matY - 0.004f, 0.32f), 0.006f);
            AddBox(mesh, MaterialRole.StationSlate,
                new Vec3(0.645f, lanRiserY - 0.003f, -0.09f), new Vec3(1.11f, 0.006f, 0.29f));

            for (int tier = 1; tier <= 4; tier++)
            {
                float lx = 0.24f + (tier - 1) * 0.265f;
                mesh.Append(ComponentItemsModel.BuildLanModule(true, tier), new Vec3(lx, lanRiserY + 0.038f, -0.22f));
            }

            // Tier 3 (Stepped Riser #2, Y = matY + 0.180, Z = +0.16): 4x Hot-Swap Firewall & Crypto Modules (T1 -> T4)
            float fwRiserY = matY + 0.180f;
            AddChamferedBox(mesh, MaterialRole.DarkChassis,
                new Vec3(0.645f, (matY + fwRiserY - 0.004f) * 0.5f, 0.29f),
                new Vec3(1.14f, fwRiserY - matY - 0.004f, 0.32f), 0.006f);
            AddBox(mesh, MaterialRole.StationSlate,
                new Vec3(0.645f, fwRiserY - 0.003f, 0.29f), new Vec3(1.11f, 0.006f, 0.29f));

            for (int tier = 1; tier <= 4; tier++)
            {
                float fx = 0.24f + (tier - 1) * 0.265f;
                mesh.Append(ComponentItemsModel.BuildFirewallModule(true, tier), new Vec3(fx, fwRiserY + 0.038f, 0.16f));
            }

            // Tier 4 (Stepped Riser #3, Y = matY + 0.270, Z = +0.72): 4x Vertical Hot-Swap Enterprise SSDs (T1 -> T4)
            float ssdRiserY = matY + 0.270f;
            AddChamferedBox(mesh, MaterialRole.DarkChassis,
                new Vec3(0.645f, (matY + ssdRiserY - 0.004f) * 0.5f, 0.72f),
                new Vec3(1.14f, ssdRiserY - matY - 0.004f, 0.42f), 0.006f);
            AddBox(mesh, MaterialRole.StationSlate,
                new Vec3(0.645f, ssdRiserY - 0.003f, 0.72f), new Vec3(1.11f, 0.006f, 0.39f));

            for (int tier = 1; tier <= 4; tier++)
            {
                float sx = 0.29f + (tier - 1) * 0.235f;
                mesh.Append(ComponentItemsModel.BuildStorageDrive(true, tier), new Vec3(sx, ssdRiserY + 0.082f, 0.66f));
            }

            return mesh;
        }

        // =====================================================================
        // STEAM DESCRIPTION BANNERS (Ultrawide Panoramic ~3:1 Studio Strips)
        // =====================================================================

        /// <summary>
        /// Description Banner 1: Ultrawide panoramic Tiered Parts showcase (all 7 families T1 Black -> T2 Gray -> T3 Copper -> T4 Gold).
        /// Front row: 4x ECC RAM | 4x Server CPUs | 4x WAN Uplinks | 4x Firewall &amp; Crypto Modules.
        /// Rear stepped row: 4x Compute GPUs | 4x All-Flash SSDs | 4x LAN Switches.
        /// </summary>
        public static MeshData BuildBanner01TieredParts()
        {
            var mesh = new MeshData("Banner_01_Tiered_Parts");

            const float topY = 0.040f;
            AddStudioPlinth(mesh, 3.88f, 0.94f, topY, thickness: 0.048f, centerZ: 0.04f, orangeStripe: true);
            AddBox(mesh, MaterialRole.RubberMat, new Vec3(0f, topY + 0.0015f, 0.04f), new Vec3(3.74f, 0.003f, 0.76f));

            float matY = topY + 0.003f;

            // Continuous clean rear stepped shelf elevating GPUs, SSDs & LAN switches cleanly above the front row
            float rearY = matY + 0.095f;
            AddChamferedBox(mesh, MaterialRole.DarkChassis,
                new Vec3(0f, (matY + rearY - 0.004f) * 0.5f, 0.21f),
                new Vec3(3.68f, rearY - matY - 0.004f, 0.40f), 0.006f);
            AddBox(mesh, MaterialRole.StationSlate,
                new Vec3(0f, rearY - 0.003f, 0.21f), new Vec3(3.64f, 0.006f, 0.37f));

            // --- FRONT ROW (4 families x T1..T4): ECC RAM | Server CPUs | WAN Uplinks | Firewall & Crypto ---
            for (int tier = 1; tier <= 4; tier++)
            {
                float ramX = -1.70f + (tier - 1) * 0.215f;
                float cpuX = -0.74f + (tier - 1) * 0.175f;
                float wanX =  0.04f + (tier - 1) * 0.205f;
                float fwX  =  1.00f + (tier - 1) * 0.205f;

                mesh.Append(ComponentItemsModel.BuildRamStick(tier), new Vec3(ramX, matY, -0.20f), 90f);
                mesh.Append(ComponentItemsModel.BuildCpu(true, tier), new Vec3(cpuX, matY, -0.20f));
                mesh.Append(ComponentItemsModel.BuildWanModule(true, tier), new Vec3(wanX, matY + 0.038f, -0.26f));
                mesh.Append(ComponentItemsModel.BuildFirewallModule(true, tier), new Vec3(fwX, matY + 0.038f, -0.26f));
            }

            // --- REAR RISER (3 families x T1..T4): Compute GPUs | All-Flash SSDs | LAN Switches ---
            for (int tier = 1; tier <= 4; tier++)
            {
                float gpuX = -1.62f + (tier - 1) * 0.285f;
                float ssdX = -0.34f + (tier - 1) * 0.220f;
                float lanX =  0.76f + (tier - 1) * 0.265f;

                mesh.Append(ComponentItemsModel.BuildGpuCard(tier), new Vec3(gpuX, rearY, 0.21f));
                mesh.Append(ComponentItemsModel.BuildStorageDrive(true, tier), new Vec3(ssdX, rearY + 0.082f, 0.21f));
                mesh.Append(ComponentItemsModel.BuildLanModule(true, tier), new Vec3(lanX, rearY + 0.038f, 0.09f));
            }

            return mesh;
        }

        /// <summary>
        /// Description Banner 2: Symmetrical Datacenter Floor —
        /// [Server Assembly Workbench]  |  [12U Enterprise Network/Compute/SAN Rack]  [12U 4U-Blade Rack]  |  [Blade Assembly Workbench]
        /// </summary>
        public static MeshData BuildBanner02WorkbenchesAndRacks()
        {
            var mesh = new MeshData("Banner_02_Workbenches_And_Racks");

            // Symmetrical 5.50m wide grooved Stationeers industrial floor deck
            AddFloorDeck(mesh, 5.50f, 1.54f, -0.06f, new[]
            {
                (-2.715f, -1.007f),
                (-0.993f, -0.007f),
                ( 0.007f,  0.993f),
                ( 1.007f,  2.715f),
            });

            // Far-Left: Server Assembly Workbench (Open-Lid 2U Compute + 14 staged GPU/RAM/CPU parts)
            mesh.Append(ShowcaseModel.BuildWorkbenchWithServer(), new Vec3(-1.86f, 0f, 0f));

            // Center-Left: 12U Enterprise 5-Layer Network (WAN/FW/Core/Access) + Compute + SAN Storage Rack
            Vec3 rLeft = new Vec3(-0.50f, 0f, 0f);
            mesh.Append(ServerRackModel.Build(), rLeft);
            mesh.Append(EnterpriseNetworkingModels.BuildWanRouter(populatedModules: true, previewTier: 4),
                rLeft + RackSpecs.GetRackMountOrigin(11, 1));
            mesh.Append(EnterpriseNetworkingModels.BuildFirewallAppliance(populatedModules: true, previewTier: 3),
                rLeft + RackSpecs.GetRackMountOrigin(10, 1));
            mesh.Append(EnterpriseNetworkingModels.BuildCoreSwitch(populatedModules: true, previewTier: 3),
                rLeft + RackSpecs.GetRackMountOrigin(8, 2));
            mesh.Append(EnterpriseNetworkingModels.BuildAccessSwitch(populatedModules: true, previewTier: 2),
                rLeft + RackSpecs.GetRackMountOrigin(7, 1));
            mesh.Append(ComputeServer1UModel.Build(openLid: false), rLeft + RackSpecs.GetRackMountOrigin(6, 1));
            mesh.Append(ComputeServerModel.Build(openLid: false),   rLeft + RackSpecs.GetRackMountOrigin(4, 2));
            mesh.Append(StorageServerModel.Build(populatedDrives: true, previewDriveTier: 4), rLeft + RackSpecs.GetRackMountOrigin(2, 2));
            mesh.Append(StorageServerModel.Build(populatedDrives: true, previewDriveTier: 3), rLeft + RackSpecs.GetRackMountOrigin(0, 2));

            // Center-Right: 12U 24-Node 4U Twin-Node Blade Supercomputer Rack
            Vec3 rRight = new Vec3(0.50f, 0f, 0f);
            mesh.Append(ServerRackModel.Build(), rRight);
            MeshData topBladeEnc = BladeChassis4UModel.Build(populatedBlades: false);
            for (int bay = 2; bay < RackSpecs.BladeBayCount; bay++)
            {
                Vec3 bp = RackSpecs.GetBladeBayLocalPos(bay);
                BladeModelKind k = bay < 4 ? BladeModelKind.Standard : (bay < 6 ? BladeModelKind.Gpu : BladeModelKind.Heavy);
                topBladeEnc.Append(ComputeBladeModel.Build(k, openLid: false), new Vec3(bp.X, bp.Y, 0.001f));
            }
            MeshData fullBladeEnc = BladeChassis4UModel.Build(populatedBlades: true);
            mesh.Append(topBladeEnc,  rRight + RackSpecs.GetRackMountOrigin(8, 4));
            mesh.Append(fullBladeEnc, rRight + RackSpecs.GetRackMountOrigin(4, 4));
            mesh.Append(fullBladeEnc, rRight + RackSpecs.GetRackMountOrigin(0, 4));

            // Far-Right: Blade Assembly Workbench (Open-Lid Blade H2 + 19 staged CPU/GPU/RAM parts)
            mesh.Append(BladeWorkbenchModel.Build(populatedPreview: true, previewBlade: BladeModelKind.Heavy),
                new Vec3(1.86f, 0f, 0f));

            return mesh;
        }

        /// <summary>
        /// Description Banner 3: Ultrawide panoramic Rack Servers, Enterprise Networking Appliances &amp; Stealth Compute Blades showcase.
        /// Rear stepped row: 2U Compute (Open) | 2U Storage (8x SSD) | 4U Blade Enclosure | 2U Core + 1U WAN | Open Blades S1 / G1 / H2.
        /// Front row: 1U Compute (Open) | 2U Compute (Closed) | 1U Access + 1U Firewall | 1U Starter Net + Blanking | Closed Stealth Blades S1 / G1 / H2.
        /// </summary>
        public static MeshData BuildBanner03ServersAndBlades()
        {
            var mesh = new MeshData("Banner_03_Servers_And_Blades");

            const float baseTopY = 0.050f;
            AddStudioPlinth(mesh, 4.96f, 2.08f, baseTopY, thickness: 0.060f, centerZ: 0.44f, orangeStripe: true);

            // Rear stepped riser spanning full width
            const float rearTopY = 0.270f;
            AddChamferedBox(mesh, MaterialRole.DarkChassis,
                new Vec3(0f, (baseTopY + rearTopY - 0.006f) * 0.5f, 0.94f),
                new Vec3(4.84f, rearTopY - baseTopY - 0.006f, 0.98f), 0.008f);
            AddBox(mesh, MaterialRole.StationSlate,
                new Vec3(0f, rearTopY - 0.004f, 0.94f),
                new Vec3(4.80f, 0.008f, 0.94f));

            // --- LEFT & CENTER: 1U, 2U & 4U Rack Servers + Enterprise Networking Stack ---
            float x1 = -1.94f;
            float x2 = -1.08f;
            float x3 = -0.22f;
            float x4 =  0.64f;

            // Front Row (Z = -0.46)
            mesh.Append(ComputeServer1UModel.Build(openLid: true, populated: true),
                new Vec3(x1, baseTopY + RackSpecs.Unit1UHeight * 0.5f, -0.46f));
            mesh.Append(ComputeServerModel.Build(openLid: false),
                new Vec3(x2, baseTopY + RackSpecs.Unit2UHeight * 0.5f, -0.46f));
            mesh.Append(EnterpriseNetworkingModels.BuildAccessSwitch(populatedModules: true, previewTier: 2),
                new Vec3(x3, baseTopY + RackSpecs.Unit1UHeight * 0.5f, -0.46f));
            mesh.Append(EnterpriseNetworkingModels.BuildFirewallAppliance(populatedModules: true, previewTier: 3),
                new Vec3(x3, baseTopY + RackSpecs.Unit1UHeight + 0.006f + RackSpecs.Unit1UHeight * 0.5f, -0.46f));
            mesh.Append(NetworkChassisModel.Build(populatedModules: true, NetworkChassisModel.PreviewPreset.SecurityEdge),
                new Vec3(x4, baseTopY + RackSpecs.Unit1UHeight * 0.5f, -0.46f));
            mesh.Append(BlankingPlateModel.Build(),
                new Vec3(x4, baseTopY + RackSpecs.Unit1UHeight + 0.006f + RackSpecs.Unit1UHeight * 0.5f, -0.46f));

            // Rear Stepped Row (Z = +0.52)
            mesh.Append(ComputeServerModel.Build(openLid: true, populated: true),
                new Vec3(x1, rearTopY + RackSpecs.Unit2UHeight * 0.5f, 0.52f));
            mesh.Append(StorageServerModel.Build(populatedDrives: true, previewDriveTier: 4),
                new Vec3(x2, rearTopY + RackSpecs.Unit2UHeight * 0.5f, 0.52f));
            mesh.Append(BladeChassis4UModel.Build(populatedBlades: true),
                new Vec3(x3, rearTopY + RackSpecs.Unit4UHeight * 0.5f, 0.52f));
            mesh.Append(EnterpriseNetworkingModels.BuildCoreSwitch(populatedModules: true, previewTier: 3),
                new Vec3(x4, rearTopY + RackSpecs.Unit2UHeight * 0.5f, 0.52f));
            mesh.Append(EnterpriseNetworkingModels.BuildWanRouter(populatedModules: true, previewTier: 4),
                new Vec3(x4, rearTopY + RackSpecs.Unit2UHeight + 0.006f + RackSpecs.Unit1UHeight * 0.5f, 0.52f));

            // --- RIGHT: All 3 Stealth Compute Blades (S1, G1, H2) — Closed Front + Open-Lid Stepped Rear ---
            BladeModelKind[] bKinds = { BladeModelKind.Standard, BladeModelKind.Gpu, BladeModelKind.Heavy };
            int[] bTiers = { 3, 4, 4 };
            float[] bXs = { 1.40f, 1.79f, 2.18f };
            for (int i = 0; i < 3; i++)
            {
                mesh.Append(ComputeBladeModel.Build(bKinds[i], openLid: false),
                    new Vec3(bXs[i], baseTopY + RackSpecs.BladeHeight * 0.5f, -0.44f));
                mesh.Append(ComputeBladeModel.Build(bKinds[i], openLid: true, populatedHardware: true, previewTier: bTiers[i]),
                    new Vec3(bXs[i], rearTopY + RackSpecs.BladeHeight * 0.5f, 0.54f));
            }

            return mesh;
        }
    }
}
