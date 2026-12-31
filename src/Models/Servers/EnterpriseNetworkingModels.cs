using ProcMeshKit;
using static ProcMeshKit.IndustrialPrimitives;

namespace ModularServerRack.Models
{
    /// <summary>
    /// Procedural 3D models for the 4 dedicated Enterprise Networking &amp; Security Rack Appliances:
    ///   1. 1U Access Switch       (2 left LAN Module bays + right SFP+ uplink &amp; RJ45 switch fabric faceplate)
    ///   2. 2U Core Switch         (4 left 2x2 LAN Trunk bays + right 2U Spine Supervisor &amp; dual high-flow grilles)
    ///   3. 1U WAN Edge Router     (2 left WAN Module bays + right optical carrier/BGP/SatCom terminal faceplate)
    ///   4. 1U Firewall Appliance  (2 left Firewall/Crypto bays + right armored DMZ security enclave faceplate)
    ///
    /// Every unit aligns millimeter-for-millimeter with ComputeServer2U, StorageServer2U, and NetworkChassis1U:
    /// matte StationHull chassis, StationSlate front surround, single restrained PaintableHull top accent rail,
    /// left LabelPlate at X = -0.220, top-right status pill at X = +0.236 with 3 smooth domed Pilot Lamps,
    /// and clean blind-mate rear power/data dock at Z = +0.830.
    /// </summary>
    public static class EnterpriseNetworkingModels
    {
        private enum Appliance1UKind
        {
            AccessSwitch,
            WanRouter,
            FirewallAppliance
        }

        public static MeshData BuildAccessSwitch(bool populatedModules = true, int previewTier = 2) =>
            BuildAppliance1U(Appliance1UKind.AccessSwitch, populatedModules, previewTier);

        public static MeshData BuildWanRouter(bool populatedModules = true, int previewTier = 2) =>
            BuildAppliance1U(Appliance1UKind.WanRouter, populatedModules, previewTier);

        public static MeshData BuildFirewallAppliance(bool populatedModules = true, int previewTier = 2) =>
            BuildAppliance1U(Appliance1UKind.FirewallAppliance, populatedModules, previewTier);

        // =====================================================================
        // SHARED 1U ENTERPRISE APPLIANCE SHELL (2 Left Module Bays + Distinct Right Faceplate)
        // =====================================================================
        private static MeshData BuildAppliance1U(Appliance1UKind kind, bool populatedModules, int previewTier)
        {
            string baseName = kind == Appliance1UKind.AccessSwitch ? "AccessSwitch1U"
                            : kind == Appliance1UKind.WanRouter    ? "WanRouter1U"
                            : "FirewallAppliance1U";
            var mesh = new MeshData(populatedModules ? baseName : $"{baseName}_EmptyBays");

            float bodyW = RackSpecs.ServerBodyWidth;   // 0.696
            float earW = RackSpecs.ServerEarWidth;     // 0.772
            float h = RackSpecs.Unit1UHeight;          // 0.124
            float hh = h * 0.5f;                       // 0.062
            float depth = RackSpecs.NetworkUnitDepth;  // 0.830
            float cageDepth = 0.034f;
            float backplaneZ = 0.260f;
            float topRailY = 0.050f;
            float botRailY = -0.054f;

            MaterialRole tagAccent = kind == Appliance1UKind.AccessSwitch ? MaterialRole.AccentBlue
                                   : kind == Appliance1UKind.WanRouter    ? MaterialRole.AccentOrange
                                   : MaterialRole.AccentRed;

            // 1. Brushed Steel 1U Rack Ears & Hex Mounting Bolts
            float earSpanX = (earW - bodyW) * 0.5f + 0.010f;
            for (int sx = -1; sx <= 1; sx += 2)
            {
                float earX = sx * (earW * 0.5f - earSpanX * 0.5f);
                AddChamferedBox(mesh, MaterialRole.BrushedMetal,
                    new Vec3(earX, 0f, RackSpecs.ServerEarCenterZ), new Vec3(earSpanX, h - 0.006f, RackSpecs.ServerEarDepth), 0.002f);
                AddHexBolt(mesh, MaterialRole.DarkMetal, new Vec3(sx * (earW * 0.5f - 0.018f),  0.032f, 0.001f), Axis3.Z, -1f, 0.0055f, 0.005f);
                AddHexBolt(mesh, MaterialRole.DarkMetal, new Vec3(sx * (earW * 0.5f - 0.018f), -0.032f, 0.001f), Axis3.Z, -1f, 0.0055f, 0.005f);
            }

            // 2. Single-Piece Watertight Front Surround Frame, PaintableHull Top Rail, LabelPlate & Status Pill
            AddHollowFrameZ(mesh, MaterialRole.StationSlate,
                outerMinX: -bodyW * 0.5f, outerMaxX: bodyW * 0.5f,
                outerMinY: -hh,           outerMaxY: hh,
                innerMinX: -0.3095f,      innerMaxX: 0.3105f,
                innerMinY: -0.046f,       innerMaxY: 0.038f,
                zFront: 0f,               zBack: cageDepth);

            AddChamferedBox(mesh, MaterialRole.PaintableHull,
                new Vec3(0f, topRailY, 0.002f), new Vec3(bodyW - 0.024f, 0.018f, 0.010f), 0.0025f);
            AddBox(mesh, MaterialRole.LabelPlate,
                new Vec3(-0.220f, topRailY, -0.0035f), new Vec3(0.165f, 0.014f, 0.003f));

            AddBox(mesh, MaterialRole.StationSlate,
                new Vec3(0.236f, topRailY, -0.0035f), new Vec3(0.136f, 0.016f, 0.005f));
            AddChamferedBox(mesh, MaterialRole.BrushedMetal,
                new Vec3(0.188f, topRailY, -0.0062f), new Vec3(0.024f, 0.010f, 0.0065f), 0.002f);
            AddPilotLamp(mesh, MaterialRole.DarkMetal, MaterialRole.LedGreen, new Vec3(0.234f, topRailY, -0.0056f), 0.0048f, RackSpecs.FrontSign, 12);
            AddPilotLamp(mesh, MaterialRole.DarkMetal, MaterialRole.LedCyan,  new Vec3(0.256f, topRailY, -0.0056f), 0.0048f, RackSpecs.FrontSign, 12);
            AddPilotLamp(mesh, MaterialRole.DarkMetal, MaterialRole.LedAmber, new Vec3(0.278f, topRailY, -0.0056f), 0.0048f, RackSpecs.FrontSign, 12);

            // Lower DarkMetal trim + role-coded enterprise asset tag
            AddBox(mesh, MaterialRole.DarkMetal,
                new Vec3(0f, botRailY, 0.002f), new Vec3(bodyW - 0.024f, 0.010f, 0.008f));
            AddBox(mesh, tagAccent,
                new Vec3(0.236f, botRailY, -0.0028f), new Vec3(0.068f, 0.008f, 0.0055f));

            // 3. Left Half: 2 Hot-Swap Module Bays (X = -0.234, -0.078) + Recessed Center Bulkhead (1.5mm precision reveal!)
            AddBox(mesh, MaterialRole.DarkMetal,
                new Vec3(-0.156f, RackSpecs.NetworkModuleBayCenterY, 0.1305f),
                new Vec3(0.005f, 0.086f, 0.249f));
            AddBox(mesh, MaterialRole.StationSlate,
                new Vec3(0.0035f, RackSpecs.NetworkModuleBayCenterY, 0.017f),
                new Vec3(0.012f, 0.086f, 0.032f));

            // Recessed dark midplane wall behind the left 2 bays (seated module blades +0.243 mate 2.0mm into GoldContact!)
            AddBox(mesh, MaterialRole.RecessedDark,
                new Vec3(-0.1565f, RackSpecs.NetworkModuleBayCenterY, backplaneZ), new Vec3(0.319f, 0.094f, 0.014f));

            for (int bay = 0; bay < RackSpecs.Enterprise1UModuleBayCount; bay++)
            {
                Vec3 bayPos = RackSpecs.GetEnterprise1UModuleBayLocalPos(bay);
                AddBox(mesh, MaterialRole.PcbGreen,    new Vec3(bayPos.X, bayPos.Y, 0.2505f), new Vec3(0.118f, 0.056f, 0.006f));
                AddBox(mesh, MaterialRole.DarkChassis, new Vec3(bayPos.X, bayPos.Y, 0.2450f), new Vec3(0.084f, 0.024f, 0.006f));
                AddBox(mesh, MaterialRole.GoldContact, new Vec3(bayPos.X, bayPos.Y, 0.2450f), new Vec3(0.074f, 0.015f, 0.008f));

                if (populatedModules)
                {
                    int t = bay == 0 ? previewTier : (previewTier < 4 ? previewTier + 1 : 4);
                    MeshData mod = kind == Appliance1UKind.AccessSwitch ? ComponentItemsModel.BuildLanModule(true, t)
                                 : kind == Appliance1UKind.WanRouter    ? ComponentItemsModel.BuildWanModule(true, t)
                                 : ComponentItemsModel.BuildFirewallModule(true, t);
                    mesh.Append(mod, new Vec3(bayPos.X, bayPos.Y, 0.002f));
                }
            }

            // 4. Right Half Backing Plate (Z = +0.003..+0.035, embedded 2mm into bulkhead, cheek, top/bottom rails & right panels!)
            AddBox(mesh, MaterialRole.DarkChassis,
                new Vec3(0.160f, RackSpecs.NetworkModuleBayCenterY, 0.019f),
                new Vec3(0.306f, 0.087f, 0.032f));

            if (kind == Appliance1UKind.AccessSwitch)
                BuildAccessSwitchRightFace(mesh);
            else if (kind == Appliance1UKind.WanRouter)
                BuildWanRouterRightFace(mesh);
            else
                BuildFirewallApplianceRightFace(mesh);

            // 5. Single-Piece Asymmetric StationHull Sleeve (Solid Right Half + Hollow Left 2-Bay Cavity) + Dark Liner + Rear Core
            AddHollowFrameZ(mesh, MaterialRole.StationHull,
                outerMinX: -bodyW * 0.5f,  outerMaxX: bodyW * 0.5f,
                outerMinY: -(hh - 0.003f), outerMaxY: hh - 0.003f,
                innerMinX: -0.315f,        innerMaxX: 0.002f,
                innerMinY: -0.050f,        innerMaxY: 0.042f,
                zFront: cageDepth,         zBack: depth);

            // Watertight dark anodized bay cavity liner inside left 2 bays (zero coplanar seams, zero floating liners!)
            AddHollowFrameZ(mesh, MaterialRole.RecessedDark,
                outerMinX: -0.317f,  outerMaxX: 0.004f,
                outerMinY: -0.052f,  outerMaxY: 0.044f,
                innerMinX: -0.3105f, innerMaxX: -0.0035f,
                innerMinY: -0.047f,  innerMaxY: 0.039f,
                zFront: cageDepth - 0.002f, zBack: backplaneZ - 0.005f);

            // Solid rear core plugging the left cavity cleanly behind the backplane (Z = 0.265 .. 0.830)
            float rearStartZ = backplaneZ + 0.005f;
            float rearLen = depth - rearStartZ;
            AddBox(mesh, MaterialRole.StationHull,
                new Vec3(-0.1565f, RackSpecs.NetworkModuleBayCenterY, rearStartZ + rearLen * 0.5f),
                new Vec3(0.317f, 0.092f, rearLen));

            AddBox(mesh, MaterialRole.StationSlate,
                new Vec3(0f, hh - 0.004f, depth * 0.5f + 0.02f), new Vec3(bodyW - 0.05f, 0.006f, depth - 0.12f));

            AddRackSlideRailsAndRear1U(mesh, bodyW, depth);
            return mesh;
        }

        private static void BuildAccessSwitchRightFace(MeshData mesh)
        {
            float cy = RackSpecs.NetworkModuleBayCenterY;

            // Left sub-zone (X = +0.018..+0.206): 2x6 dense enterprise switch port bank (12 recessed RJ45 access jacks!)
            AddBox(mesh, MaterialRole.StationSlate, new Vec3(0.112f, cy, 0.002f), new Vec3(0.188f, 0.072f, 0.006f));
            AddBox(mesh, MaterialRole.RecessedDark, new Vec3(0.112f, cy, -0.0015f), new Vec3(0.176f, 0.060f, 0.0025f));

            for (int col = 0; col < 6; col++)
            {
                float px = 0.037f + col * 0.030f;
                for (int row = 0; row < 2; row++)
                {
                    float py = cy + (row == 0 ? 0.014f : -0.014f);
                    AddBox(mesh, MaterialRole.BrushedMetal, new Vec3(px, py, -0.0038f), new Vec3(0.022f, 0.020f, 0.0036f));
                    AddBox(mesh, MaterialRole.RecessedDark, new Vec3(px, py - 0.001f, -0.0058f), new Vec3(0.016f, 0.013f, 0.0016f));
                }
                // Crisp power-driven cyan link activity bar grounded 0.55mm into the RecessedDark cavity above each port pair
                AddBox(mesh, MaterialRole.LedCyan, new Vec3(px, cy + 0.0270f, -0.0033f), new Vec3(0.014f, 0.0026f, 0.0022f));
            }

            // Right sub-zone (X = +0.214..+0.308): Dual SFP+ Optical Trunk Uplink Cage + Cyan Identity Stripe
            AddChamferedBox(mesh, MaterialRole.StationSlate, new Vec3(0.261f, cy, 0.000f), new Vec3(0.088f, 0.072f, 0.010f), 0.002f);
            AddBox(mesh, MaterialRole.AccentBlue, new Vec3(0.261f, cy + 0.028f, -0.0056f), new Vec3(0.074f, 0.006f, 0.0022f));
            for (int u = 0; u < 2; u++)
            {
                float ux = 0.241f + u * 0.040f;
                AddBox(mesh, MaterialRole.BrushedMetal, new Vec3(ux, cy - 0.004f, -0.0062f), new Vec3(0.028f, 0.036f, 0.0046f));
                AddBox(mesh, MaterialRole.RecessedDark, new Vec3(ux, cy - 0.001f, -0.0088f), new Vec3(0.020f, 0.020f, 0.0018f));
                AddBox(mesh, MaterialRole.LedCyan,      new Vec3(ux, cy + 0.0115f, -0.0088f), new Vec3(0.014f, 0.0028f, 0.0018f));
                AddBox(mesh, MaterialRole.DarkMetal,    new Vec3(ux, cy - 0.018f, -0.0088f), new Vec3(0.022f, 0.0045f, 0.0030f));
            }
        }

        private static void BuildWanRouterRightFace(MeshData mesh)
        {
            float cy = RackSpecs.NetworkModuleBayCenterY;

            // Left sub-zone (X = +0.018..+0.184): Twin Armored Optical Carrier / SatCom Bulkhead Ports
            AddChamferedBox(mesh, MaterialRole.StationSlate, new Vec3(0.102f, cy, 0.000f), new Vec3(0.164f, 0.072f, 0.010f), 0.002f);
            AddBox(mesh, MaterialRole.GoldContact, new Vec3(0.102f, cy + 0.028f, -0.0056f), new Vec3(0.146f, 0.0055f, 0.0022f));
            for (int p = 0; p < 2; p++)
            {
                float cx = 0.062f + p * 0.080f;
                AddBox(mesh, MaterialRole.DarkMetal, new Vec3(cx, cy - 0.005f, -0.0058f), new Vec3(0.056f, 0.046f, 0.0034f));
                AddCylinder(mesh, MaterialRole.BrushedMetal, new Vec3(cx, cy - 0.006f, -0.0086f), 0.017f, 0.007f, Axis3.Z, 8);
                AddCylinder(mesh, MaterialRole.GoldContact,  new Vec3(cx, cy - 0.006f, -0.0124f), 0.012f, 0.003f, Axis3.Z, 8);
                AddCylinder(mesh, MaterialRole.RecessedDark, new Vec3(cx, cy - 0.006f, -0.0142f), 0.007f, 0.002f, Axis3.Z, 8);
                AddBox(mesh, MaterialRole.LedCyan, new Vec3(cx, cy + 0.015f, -0.0080f), new Vec3(0.020f, 0.0032f, 0.0020f));
            }

            // Right sub-zone (X = +0.194..+0.308): BGP Telemetry & SatCom RF Carrier Strip + Console Jack
            AddChamferedBox(mesh, MaterialRole.StationSlate, new Vec3(0.251f, cy, 0.000f), new Vec3(0.112f, 0.072f, 0.010f), 0.002f);
            AddBox(mesh, MaterialRole.AccentOrange, new Vec3(0.251f, cy + 0.028f, -0.0056f), new Vec3(0.096f, 0.0055f, 0.0022f));

            // 4-step RF Carrier Lock / BGP Sync indicator array
            AddBox(mesh, MaterialRole.RecessedDark, new Vec3(0.232f, cy - 0.004f, -0.0058f), new Vec3(0.054f, 0.042f, 0.0024f));
            AddBox(mesh, MaterialRole.LedGreen, new Vec3(0.214f, cy + 0.008f, -0.0074f), new Vec3(0.010f, 0.006f, 0.0018f));
            AddBox(mesh, MaterialRole.LedCyan,  new Vec3(0.228f, cy + 0.008f, -0.0074f), new Vec3(0.010f, 0.006f, 0.0018f));
            AddBox(mesh, MaterialRole.LedCyan,  new Vec3(0.242f, cy + 0.008f, -0.0074f), new Vec3(0.010f, 0.006f, 0.0018f));
            AddBox(mesh, MaterialRole.LedAmber, new Vec3(0.252f, cy - 0.010f, -0.0074f), new Vec3(0.010f, 0.006f, 0.0018f));
            for (int v = 0; v < 3; v++)
            {
                AddBox(mesh, MaterialRole.DarkMetal, new Vec3(0.214f + v * 0.011f, cy - 0.010f, -0.0074f), new Vec3(0.006f, 0.016f, 0.0018f));
            }

            // Shielded MGMT/Console port on far right
            AddBox(mesh, MaterialRole.BrushedMetal, new Vec3(0.284f, cy - 0.006f, -0.0062f), new Vec3(0.024f, 0.026f, 0.0044f));
            AddBox(mesh, MaterialRole.RecessedDark, new Vec3(0.284f, cy - 0.007f, -0.0086f), new Vec3(0.016f, 0.016f, 0.0018f));
        }

        private static void BuildFirewallApplianceRightFace(MeshData mesh)
        {
            float cy = RackSpecs.NetworkModuleBayCenterY;

            // Armored DMZ Security Enclave Vault Plate spanning right half with bold crimson perimeter bar
            AddChamferedBox(mesh, MaterialRole.StationSlate, new Vec3(0.162f, cy, 0.000f), new Vec3(0.290f, 0.072f, 0.010f), 0.002f);
            AddBox(mesh, MaterialRole.AccentRed, new Vec3(0.162f, cy + 0.028f, -0.0056f), new Vec3(0.270f, 0.0065f, 0.0024f));
            AddBox(mesh, MaterialRole.AccentRed, new Vec3(0.162f, cy - 0.028f, -0.0056f), new Vec3(0.270f, 0.0045f, 0.0022f));

            // Left: Master Hardware Key-Lock Cylinder & Tamper Latch
            AddBox(mesh, MaterialRole.DarkMetal, new Vec3(0.058f, cy, -0.0058f), new Vec3(0.056f, 0.040f, 0.0036f));
            AddCylinder(mesh, MaterialRole.BrushedMetal, new Vec3(0.058f, cy, -0.0088f), 0.0145f, 0.006f, Axis3.Z, 10);
            AddCylinder(mesh, MaterialRole.DarkMetal,    new Vec3(0.058f, cy, -0.0120f), 0.0095f, 0.003f, Axis3.Z, 10);
            AddBox(mesh, MaterialRole.GoldContact,       new Vec3(0.058f, cy, -0.0138f), new Vec3(0.0035f, 0.011f, 0.0018f));

            // Center: Crypto Accelerator Armored Shield & Waveguide Vents
            AddBox(mesh, MaterialRole.RecessedDark, new Vec3(0.164f, cy, -0.0058f), new Vec3(0.130f, 0.040f, 0.0024f));
            for (int v = 0; v < 7; v++)
            {
                float vx = 0.112f + v * 0.0175f;
                AddBox(mesh, MaterialRole.DarkMetal, new Vec3(vx, cy, -0.0076f), new Vec3(0.009f, 0.028f, 0.0026f));
            }

            // Right: Shielded MGMT RJ45 + Enclave Armed / Air-Gap Status Pips
            AddBox(mesh, MaterialRole.BrushedMetal, new Vec3(0.258f, cy, -0.0062f), new Vec3(0.024f, 0.026f, 0.0044f));
            AddBox(mesh, MaterialRole.RecessedDark, new Vec3(0.258f, cy - 0.001f, -0.0086f), new Vec3(0.016f, 0.016f, 0.0018f));
            AddPilotLamp(mesh, MaterialRole.DarkMetal, MaterialRole.LedGreen, new Vec3(0.288f, cy + 0.010f, -0.0056f), 0.0046f, RackSpecs.FrontSign, 10);
            AddPilotLamp(mesh, MaterialRole.DarkMetal, MaterialRole.LedAmber, new Vec3(0.288f, cy - 0.010f, -0.0056f), 0.0046f, RackSpecs.FrontSign, 10);
        }

        // =====================================================================
        // 2U CORE SWITCH SPINE FABRIC (4 Left 2x2 Trunk Bays + Heavy Right Spine Supervisor)
        // =====================================================================
        public static MeshData BuildCoreSwitch(bool populatedModules = true, int previewTier = 3)
        {
            var mesh = new MeshData(populatedModules ? "CoreSwitch2U" : "CoreSwitch2U_EmptyBays");

            float bodyW = RackSpecs.ServerBodyWidth;   // 0.696
            float earW = RackSpecs.ServerEarWidth;     // 0.772
            float h = RackSpecs.Unit2UHeight;          // 0.254
            float hh = h * 0.5f;                       // 0.127
            float depth = RackSpecs.NetworkUnitDepth;  // 0.830
            float cageDepth = 0.036f;
            float backplaneZ = 0.260f;
            float topRailY = 0.112f;   // Top rail Y = +0.097..+0.127 (aligns with ComputeServer2U & StorageServer2U!)
            float botRailY = -0.117f;  // Bottom rail Y = -0.127..-0.107

            // 1. Heavy 2U Brushed Steel Rack Ears, Hex Bolts & Grounded Front Pull Handles
            float earSpanX = (earW - bodyW) * 0.5f + 0.010f;
            for (int sx = -1; sx <= 1; sx += 2)
            {
                float earX = sx * (earW * 0.5f - earSpanX * 0.5f);
                AddChamferedBox(mesh, MaterialRole.BrushedMetal,
                    new Vec3(earX, 0f, RackSpecs.ServerEarCenterZ), new Vec3(earSpanX, h - 0.006f, RackSpecs.ServerEarDepth), 0.002f);
                AddHexBolt(mesh, MaterialRole.DarkMetal, new Vec3(sx * (earW * 0.5f - 0.018f),  h * 0.32f, 0.001f), Axis3.Z, -1f, 0.006f, 0.005f);
                AddHexBolt(mesh, MaterialRole.DarkMetal, new Vec3(sx * (earW * 0.5f - 0.018f), -h * 0.32f, 0.001f), Axis3.Z, -1f, 0.006f, 0.005f);

                // Enterprise U-shaped steel rack pull handle matching ComputeServer2U millimeter-for-millimeter!
                AddPullHandle(mesh, MaterialRole.BrushedMetal,
                    new Vec3(sx * (bodyW * 0.5f - 0.022f), 0f, 0f),
                    h * 0.66f, 0.032f, 0.012f, true, RackSpecs.FrontSign);
            }

            // 2. Single-Piece Watertight Front Surround (Precision 1.5mm reveal around 2x2 148x81mm trunk bays!)
            AddHollowFrameZ(mesh, MaterialRole.StationSlate,
                outerMinX: -bodyW * 0.5f, outerMaxX: bodyW * 0.5f,
                outerMinY: -hh,           outerMaxY: hh,
                innerMinX: -0.3095f,      innerMaxX: 0.3105f,
                innerMinY: -0.0985f,      innerMaxY: 0.0885f,
                zFront: 0f,               zBack: cageDepth);

            AddChamferedBox(mesh, MaterialRole.PaintableHull,
                new Vec3(0f, topRailY, 0.002f), new Vec3(bodyW - 0.070f, 0.020f, 0.010f), 0.0025f);
            AddBox(mesh, MaterialRole.LabelPlate,
                new Vec3(-0.220f, topRailY, -0.0035f), new Vec3(0.165f, 0.015f, 0.003f));

            AddBox(mesh, MaterialRole.StationSlate,
                new Vec3(0.236f, topRailY, -0.0035f), new Vec3(0.136f, 0.018f, 0.005f));
            AddChamferedBox(mesh, MaterialRole.BrushedMetal,
                new Vec3(0.188f, topRailY, -0.0062f), new Vec3(0.024f, 0.011f, 0.0065f), 0.002f);
            AddPilotLamp(mesh, MaterialRole.DarkMetal, MaterialRole.LedGreen, new Vec3(0.234f, topRailY, -0.0056f), 0.0050f, RackSpecs.FrontSign, 12);
            AddPilotLamp(mesh, MaterialRole.DarkMetal, MaterialRole.LedCyan,  new Vec3(0.256f, topRailY, -0.0056f), 0.0050f, RackSpecs.FrontSign, 12);
            AddPilotLamp(mesh, MaterialRole.DarkMetal, MaterialRole.LedAmber, new Vec3(0.278f, topRailY, -0.0056f), 0.0050f, RackSpecs.FrontSign, 12);

            AddBox(mesh, MaterialRole.DarkMetal,
                new Vec3(0f, botRailY, 0.002f), new Vec3(bodyW - 0.070f, 0.012f, 0.008f));
            AddBox(mesh, MaterialRole.AccentBlue,
                new Vec3(0.236f, botRailY, -0.0028f), new Vec3(0.082f, 0.009f, 0.0055f));

            // 3. Left Half (2x2 = 4 Trunk Bays at X=-0.234/-0.078, Y=+0.0465/-0.0565 -> 1.5mm reveal on all 4 sides!)
            // Structural 19mm horizontal center shelf aligned dead-level with the right-hand Brushed Supervisor Bar!
            AddBox(mesh, MaterialRole.DarkMetal,
                new Vec3(-0.157f, -0.005f, 0.1305f),
                new Vec3(0.314f, 0.019f, 0.249f));
            // Subtle machined front trim bar on the center shelf (recessed 1mm behind Z=0 matching center bulkhead!)
            AddBox(mesh, MaterialRole.StationSlate,
                new Vec3(-0.156f, -0.005f, 0.0040f),
                new Vec3(0.304f, 0.015f, 0.006f));
            // Split top/bottom vertical dividers (5mm wide -> 1.5mm reveal per side, recessed 1mm in Z!)
            AddBox(mesh, MaterialRole.DarkMetal,
                new Vec3(-0.156f, 0.0465f, 0.1310f),
                new Vec3(0.005f, 0.088f, 0.248f));
            AddBox(mesh, MaterialRole.DarkMetal,
                new Vec3(-0.156f, -0.0565f, 0.1310f),
                new Vec3(0.005f, 0.088f, 0.248f));
            // Heavy vertical center spine bulkhead recessed 1mm behind Z=0 (1.5mm reveal to Col 1 right edge!)
            AddBox(mesh, MaterialRole.StationSlate,
                new Vec3(0.0045f, -0.005f, 0.018f),
                new Vec3(0.014f, 0.191f, 0.034f));

            AddBox(mesh, MaterialRole.RecessedDark,
                new Vec3(-0.1565f, -0.005f, backplaneZ), new Vec3(0.319f, 0.197f, 0.014f));

            for (int bay = 0; bay < RackSpecs.CoreSwitchBayCount; bay++)
            {
                Vec3 bayPos = RackSpecs.GetCoreSwitchBayLocalPos(bay);
                AddBox(mesh, MaterialRole.PcbGreen,    new Vec3(bayPos.X, bayPos.Y, 0.2505f), new Vec3(0.118f, 0.056f, 0.006f));
                AddBox(mesh, MaterialRole.DarkChassis, new Vec3(bayPos.X, bayPos.Y, 0.2450f), new Vec3(0.084f, 0.024f, 0.006f));
                AddBox(mesh, MaterialRole.GoldContact, new Vec3(bayPos.X, bayPos.Y, 0.2450f), new Vec3(0.074f, 0.015f, 0.008f));

                if (populatedModules)
                {
                    int t = bay < 2 ? previewTier : (previewTier < 4 ? previewTier + 1 : 4);
                    mesh.Append(ComponentItemsModel.BuildLanModule(true, t), new Vec3(bayPos.X, bayPos.Y, 0.002f));
                }
            }

            // 4. Right Half Backing Plate (Z = +0.002..+0.036, grounds ALL right-half panels & supervisor bar!)
            AddBox(mesh, MaterialRole.DarkChassis,
                new Vec3(0.1610f, -0.005f, 0.019f),
                new Vec3(0.3030f, 0.191f, 0.034f));

            // Top Section: 4x QSFP-DD Spine Cross-Connect Cages + Blue Spine Trim Bar (level with Row 0 bays!)
            AddChamferedBox(mesh, MaterialRole.StationSlate, new Vec3(0.164f, 0.049f, 0.000f), new Vec3(0.286f, 0.072f, 0.010f), 0.002f);
            AddBox(mesh, MaterialRole.AccentBlue, new Vec3(0.164f, 0.076f, -0.0058f), new Vec3(0.268f, 0.007f, 0.0024f));
            for (int q = 0; q < 4; q++)
            {
                float qx = 0.068f + q * 0.064f;
                AddBox(mesh, MaterialRole.BrushedMetal, new Vec3(qx, 0.041f, -0.0064f), new Vec3(0.046f, 0.040f, 0.0050f));
                AddBox(mesh, MaterialRole.RecessedDark, new Vec3(qx, 0.041f, -0.0092f), new Vec3(0.034f, 0.024f, 0.0020f));
                AddBox(mesh, MaterialRole.LedCyan,      new Vec3(qx, 0.0570f, -0.0090f), new Vec3(0.024f, 0.0032f, 0.0020f));
                AddBox(mesh, MaterialRole.DarkMetal,    new Vec3(qx, 0.0240f, -0.0092f), new Vec3(0.036f, 0.0045f, 0.0030f));
            }

            // Middle Bar: Brushed Supervisor Plate with Dual Captive Thumbscrews & HA Fabric Indicators (level with center shelf!)
            AddChamferedBox(mesh, MaterialRole.BrushedMetal, new Vec3(0.164f, -0.005f, -0.001f), new Vec3(0.286f, 0.024f, 0.009f), 0.002f);
            for (int sx = -1; sx <= 1; sx += 2)
            {
                AddCylinder(mesh, MaterialRole.DarkMetal, new Vec3(0.164f + sx * 0.126f, -0.005f, -0.0072f), 0.0065f, 0.005f, Axis3.Z, 8);
            }
            AddBox(mesh, MaterialRole.DarkChassis, new Vec3(0.164f, -0.005f, -0.0060f), new Vec3(0.190f, 0.012f, 0.0024f));
            AddBox(mesh, MaterialRole.LedGreen,    new Vec3(0.095f, -0.005f, -0.0076f), new Vec3(0.018f, 0.0045f, 0.0018f));
            AddBox(mesh, MaterialRole.LedCyan,     new Vec3(0.164f, -0.005f, -0.0076f), new Vec3(0.044f, 0.0045f, 0.0018f));
            AddBox(mesh, MaterialRole.LedAmber,    new Vec3(0.233f, -0.005f, -0.0076f), new Vec3(0.018f, 0.0045f, 0.0018f));

            // Lower Section: Twin Heavy-Duty Spine Airflow Intake Grilles (level with Row 1 bays!)
            for (int g = 0; g < 2; g++)
            {
                float gx = 0.092f + g * 0.144f;
                AddChamferedBox(mesh, MaterialRole.StationSlate, new Vec3(gx, -0.059f, 0.000f), new Vec3(0.136f, 0.072f, 0.010f), 0.002f);
                AddBox(mesh, MaterialRole.RecessedDark, new Vec3(gx, -0.059f, -0.0056f), new Vec3(0.118f, 0.054f, 0.0024f));
                for (int r = -1; r <= 1; r++)
                {
                    AddBox(mesh, MaterialRole.DarkMetal, new Vec3(gx, -0.059f + r * 0.0155f, -0.0072f), new Vec3(0.112f, 0.0055f, 0.0022f));
                }
            }

            // 5. Single-Piece Asymmetric StationHull Sleeve (Solid Right Half + Hollow Left 2x2 Cavity) + Dark Liner + Rear Core
            AddHollowFrameZ(mesh, MaterialRole.StationHull,
                outerMinX: -bodyW * 0.5f,  outerMaxX: bodyW * 0.5f,
                outerMinY: -(hh - 0.003f), outerMaxY: hh - 0.003f,
                innerMinX: -0.315f,        innerMaxX: 0.002f,
                innerMinY: -0.1025f,       innerMaxY: 0.0925f,
                zFront: cageDepth,         zBack: depth);

            // Watertight dark anodized bay cavity liner inside left 2x2 bays (eliminates floating side liner & seams!)
            AddHollowFrameZ(mesh, MaterialRole.RecessedDark,
                outerMinX: -0.317f,  outerMaxX: 0.004f,
                outerMinY: -0.1045f, outerMaxY: 0.0945f,
                innerMinX: -0.3105f, innerMaxX: -0.0035f,
                innerMinY: -0.0995f, innerMaxY: 0.0895f,
                zFront: cageDepth - 0.002f, zBack: backplaneZ - 0.005f);

            // Solid rear core plugging the left cavity cleanly behind the backplane (Z = 0.265 .. 0.830)
            float rearStartZ = backplaneZ + 0.005f;
            float rearLen = depth - rearStartZ;
            AddBox(mesh, MaterialRole.StationHull,
                new Vec3(-0.1565f, -0.005f, rearStartZ + rearLen * 0.5f),
                new Vec3(0.317f, 0.195f, rearLen));

            AddBox(mesh, MaterialRole.StationSlate,
                new Vec3(0f, hh - 0.004f, depth * 0.5f + 0.02f), new Vec3(bodyW - 0.05f, 0.006f, depth - 0.12f));

            // Side rack-slide guide rails (outer |X| = 0.35325 < 0.3540 Rack opening -> zero U-rail clip!)
            for (int sx = -1; sx <= 1; sx += 2)
            {
                AddBox(mesh, MaterialRole.BrushedMetal,
                    new Vec3(sx * (bodyW * 0.5f + 0.0025f), 0f, depth * 0.5f + 0.01f), new Vec3(0.0055f, 0.028f, depth - 0.06f));
            }

            // Dual 2U Rear Exhaust Panels + Rear Blind-Mate Backplane Power/Data Dock
            for (int sx = -1; sx <= 1; sx += 2)
            {
                float gx = sx * 0.220f;
                AddBox(mesh, MaterialRole.DarkMetal,
                    new Vec3(gx, 0f, depth + 0.001f), new Vec3(0.190f, 0.170f, 0.003f));
                AddBox(mesh, MaterialRole.RecessedDark,
                    new Vec3(gx, 0f, depth + 0.0025f), new Vec3(0.168f, 0.146f, 0.002f));
            }
            AddChamferedBox(mesh, MaterialRole.DarkChassis,
                new Vec3(0f, -0.065f, depth + 0.0075f), new Vec3(0.16f, 0.048f, 0.015f), 0.003f);
            AddBox(mesh, MaterialRole.AccentOrange, new Vec3(-0.052f, -0.065f, depth + 0.0160f), new Vec3(0.042f, 0.014f, 0.004f));
            AddBox(mesh, MaterialRole.GoldContact,  new Vec3( 0.045f, -0.065f, depth + 0.0160f), new Vec3(0.055f, 0.012f, 0.004f));

            return mesh;
        }

        private static void AddRackSlideRailsAndRear1U(MeshData mesh, float bodyW, float depth)
        {
            // Outer |X| = 0.35325 < 0.3540 Rack U-rail opening -> zero U-rail clip!
            for (int sx = -1; sx <= 1; sx += 2)
            {
                AddBox(mesh, MaterialRole.BrushedMetal,
                    new Vec3(sx * (bodyW * 0.5f + 0.0025f), 0f, depth * 0.5f + 0.01f), new Vec3(0.0055f, 0.020f, depth - 0.06f));
            }
            for (int sx = -1; sx <= 1; sx += 2)
            {
                float gx = sx * 0.230f;
                AddBox(mesh, MaterialRole.DarkMetal,
                    new Vec3(gx, 0f, depth + 0.001f), new Vec3(0.175f, 0.072f, 0.003f));
                AddBox(mesh, MaterialRole.RecessedDark,
                    new Vec3(gx, 0f, depth + 0.0025f), new Vec3(0.155f, 0.054f, 0.002f));
            }
            AddChamferedBox(mesh, MaterialRole.DarkChassis,
                new Vec3(0f, 0f, depth + 0.0075f), new Vec3(0.16f, 0.048f, 0.015f), 0.003f);
            AddBox(mesh, MaterialRole.AccentOrange, new Vec3(-0.052f, 0f, depth + 0.0160f), new Vec3(0.042f, 0.014f, 0.004f));
            AddBox(mesh, MaterialRole.GoldContact,  new Vec3( 0.045f, 0f, depth + 0.0160f), new Vec3(0.055f, 0.012f, 0.004f));
        }
    }
}
