using ProcMeshKit;
using static ProcMeshKit.IndustrialPrimitives;

namespace ModularServerRack.Models
{
    /// <summary>
    /// 1U Modular Enterprise Network Chassis with 4 universal front hot-swap module bays (4 cols x 1 row).
    /// Any bay accepts either a Hot-Swap LAN Switch Module (T1..T4) or a Hot-Swap WAN Uplink Module (T1..T4).
    /// Matches ComputeServer2U &amp; StorageServer2U's exact Station-Battery palette: matte StationHull shell,
    /// StationSlate bezel &amp; top service panel, single restrained PaintableHull top rail, left LabelPlate
    /// ("NETWORK 1U"), top-right status pill with 3 smooth domed Pilot Lamps, and clean rear exhaust panels.
    /// Local origin: Front faceplate at Z = 0 (facing -Z), chassis body extends +Z, vertically centered at Y = 0.
    /// </summary>
    public static class NetworkChassisModel
    {
        public enum PreviewPreset
        {
            MixedEnterprise = 0, // Bay 0..1: LAN T2/T3, Bay 2..3: WAN T2/T3
            LanCoreSwitch   = 1, // Bay 0..3: LAN T1..T4
            WanEdgeGateway  = 2, // Bay 0..3: WAN T1..T4
            SecurityEdge    = 3  // Bay 0: Firewall, Bay 1: LAN T3, Bay 2..3: WAN T3/T4
        }

        public static MeshData Build(bool populatedModules = true, PreviewPreset preset = PreviewPreset.MixedEnterprise)
        {
            string name = populatedModules ? "NetworkChassis1U" : "NetworkChassis1U_EmptyBays";
            var mesh = new MeshData(name);

            float bodyW = RackSpecs.ServerBodyWidth;   // 0.696
            float earW = RackSpecs.ServerEarWidth;     // 0.772
            float h = RackSpecs.Unit1UHeight;          // 0.124
            float depth = RackSpecs.NetworkUnitDepth;  // 0.830

            // ------------------------------------------------------------------
            // 1. Brushed Steel 1U Rack Ears & Hex Mounting Bolts (exact 772mm width, 1mm step behind bezel!)
            // ------------------------------------------------------------------
            float earSpanX = (earW - bodyW) * 0.5f + 0.010f;
            for (int sx = -1; sx <= 1; sx += 2)
            {
                float earX = sx * (earW * 0.5f - earSpanX * 0.5f);
                AddChamferedBox(mesh, MaterialRole.BrushedMetal,
                    new Vec3(earX, 0f, 0.009f), new Vec3(earSpanX, h - 0.006f, 0.016f), 0.003f);

                AddHexBolt(mesh, MaterialRole.DarkMetal, new Vec3(sx * (earW * 0.5f - 0.018f),  0.032f, 0.001f), Axis3.Z, -1f, 0.0055f, 0.005f);
                AddHexBolt(mesh, MaterialRole.DarkMetal, new Vec3(sx * (earW * 0.5f - 0.018f), -0.032f, 0.001f), Axis3.Z, -1f, 0.0055f, 0.005f);
            }

            // ------------------------------------------------------------------
            // 2. Front 4-Bay Cage Surround (Aligned to ComputeServer2U & StorageServer2U!)
            // ------------------------------------------------------------------
            float cageDepth = 0.034f;
            float topRailY = 0.050f;   // Top rail center (Y = +0.038 .. +0.062)
            float botRailY = -0.054f;  // Bottom rail center (Y = -0.062 .. -0.046)

            // Top & bottom dark StationSlate structural rails framing the 84mm module window
            AddChamferedBox(mesh, MaterialRole.StationSlate,
                new Vec3(0f, topRailY, cageDepth * 0.5f), new Vec3(bodyW, 0.024f, cageDepth), 0.0035f);
            AddChamferedBox(mesh, MaterialRole.StationSlate,
                new Vec3(0f, botRailY, cageDepth * 0.5f), new Vec3(bodyW, 0.016f, cageDepth), 0.0030f);

            // Left & right outer cheek pillars framing the 4-bay window (X = -0.316 .. +0.316)
            for (int sx = -1; sx <= 1; sx += 2)
            {
                AddChamferedBox(mesh, MaterialRole.StationSlate,
                    new Vec3(sx * 0.332f, RackSpecs.NetworkModuleBayCenterY, cageDepth * 0.5f),
                    new Vec3(0.032f, 0.088f, cageDepth), 0.0035f);
            }

            // Single restrained PaintableHull top bezel accent rail + recessed LabelPlate (left) + Top-Right Status Pill!
            AddChamferedBox(mesh, MaterialRole.PaintableHull,
                new Vec3(0f, topRailY, 0.002f), new Vec3(bodyW - 0.024f, 0.018f, 0.010f), 0.0025f);
            // Recessed anodized LabelPlate at X = -0.220 (vertical column match with COMPUTE 2U & STORAGE 2U!)
            AddBox(mesh, MaterialRole.LabelPlate,
                new Vec3(-0.220f, topRailY, -0.0035f), new Vec3(0.165f, 0.014f, 0.003f));

            // Top-right dark recessed status pill aligned millimeter-for-millimeter with ComputeServer2U & StorageServer2U!
            AddBox(mesh, MaterialRole.StationSlate,
                new Vec3(0.236f, topRailY, -0.0035f), new Vec3(0.136f, 0.016f, 0.005f));
            AddChamferedBox(mesh, MaterialRole.BrushedMetal,
                new Vec3(0.188f, topRailY, -0.0062f), new Vec3(0.024f, 0.010f, 0.0065f), 0.002f);
            AddPilotLamp(mesh, MaterialRole.DarkMetal, MaterialRole.LedGreen, new Vec3(0.234f, topRailY, -0.0056f), 0.0048f, RackSpecs.FrontSign, 12);
            AddPilotLamp(mesh, MaterialRole.DarkMetal, MaterialRole.LedCyan,  new Vec3(0.256f, topRailY, -0.0056f), 0.0048f, RackSpecs.FrontSign, 12);
            AddPilotLamp(mesh, MaterialRole.DarkMetal, MaterialRole.LedAmber, new Vec3(0.278f, topRailY, -0.0056f), 0.0048f, RackSpecs.FrontSign, 12);

            // Grounded DarkMetal lower trim + subtle enterprise pull-out orange asset tag (aligned at X = +0.236!)
            AddBox(mesh, MaterialRole.DarkMetal,
                new Vec3(0f, botRailY, 0.002f), new Vec3(bodyW - 0.024f, 0.010f, 0.008f));
            AddBox(mesh, MaterialRole.AccentOrange,
                new Vec3(0.236f, botRailY, -0.0028f), new Vec3(0.056f, 0.008f, 0.0055f));

            float backplaneZ = 0.242f;

            // 3 slim vertical guide dividers separating the 4 horizontal module bays (156mm pitch!)
            float divDepth = populatedModules ? (cageDepth - 0.004f) : (backplaneZ - 0.022f);
            for (int d = 0; d < RackSpecs.NetworkModuleBayCount - 1; d++)
            {
                float divX = (d - (RackSpecs.NetworkModuleBayCount - 2) * 0.5f) * RackSpecs.NetworkModuleBayPitchX;
                AddBox(mesh, MaterialRole.DarkMetal,
                    new Vec3(divX, RackSpecs.NetworkModuleBayCenterY, 0.006f + divDepth * 0.5f),
                    new Vec3(0.007f, 0.084f, divDepth));
            }

            // Recessed dark midplane wall + 4 horizontal green backplane PCBs & gold high-speed sockets (visible when empty!)
            AddBox(mesh, MaterialRole.RecessedDark,
                new Vec3(0f, 0f, backplaneZ), new Vec3(bodyW - 0.024f, h - 0.024f, 0.018f));

            for (int bay = 0; bay < RackSpecs.NetworkModuleBayCount; bay++)
            {
                Vec3 bayPos = RackSpecs.GetNetworkModuleBayLocalPos(bay);

                // Horizontal green midplane PCB riser + gold high-speed edge connector socket
                AddBox(mesh, MaterialRole.PcbGreen,
                    new Vec3(bayPos.X, bayPos.Y, backplaneZ - 0.011f), new Vec3(0.118f, 0.056f, 0.006f));
                AddBox(mesh, MaterialRole.GoldContact,
                    new Vec3(bayPos.X, bayPos.Y, backplaneZ - 0.016f), new Vec3(0.072f, 0.014f, 0.008f));

                if (populatedModules)
                {
                    MeshData mod = BuildPreviewModule(preset, bay);
                    mesh.Append(mod, new Vec3(bayPos.X, bayPos.Y, 0.002f));
                }
            }

            // ------------------------------------------------------------------
            // 3. Matte StationHull Outer Steel Body + Contrasting Rear Exhaust Panels + Blind-Mate Dock
            // ------------------------------------------------------------------
            float rearStartZ = populatedModules ? cageDepth : backplaneZ + 0.002f;
            float rearLen = depth - rearStartZ;
            AddChamferedBox(mesh, MaterialRole.StationHull,
                new Vec3(0f, 0f, rearStartZ + rearLen * 0.5f), new Vec3(bodyW, h - 0.006f, rearLen), 0.005f);

            // Top dark StationSlate service panel matching ComputeServer2U & StorageServer2U
            AddBox(mesh, MaterialRole.StationSlate,
                new Vec3(0f, h * 0.5f - 0.004f, depth * 0.5f + 0.02f), new Vec3(bodyW - 0.05f, 0.006f, depth - 0.12f));

            // When bays are empty, enclose outer StationHull walls AND line inner bay floor/sides dark
            // so empty card slots read cleanly as deep dark recessed bays from angled player viewpoints!
            if (!populatedModules)
            {
                float cageWallLen = rearStartZ - cageDepth;
                float cageMidZ = cageDepth + cageWallLen * 0.5f;
                AddBox(mesh, MaterialRole.StationHull, new Vec3(0f,  h * 0.5f - 0.008f, cageMidZ), new Vec3(bodyW, 0.010f, cageWallLen));
                AddBox(mesh, MaterialRole.StationHull, new Vec3(0f, -h * 0.5f + 0.008f, cageMidZ), new Vec3(bodyW, 0.010f, cageWallLen));
                for (int sx = -1; sx <= 1; sx += 2)
                {
                    AddBox(mesh, MaterialRole.StationHull, new Vec3(sx * (bodyW * 0.5f - 0.007f), 0f, cageMidZ), new Vec3(0.014f, h - 0.026f, cageWallLen));
                }

                // Dark anodized interior bay floor & ceiling liners (strictly clear of outer StationHull & side liners!)
                float innerStartZ = cageDepth + 0.002f;
                float innerEndZ = backplaneZ - 0.010f;
                float innerLen = innerEndZ - innerStartZ;
                float innerMidZ = (innerStartZ + innerEndZ) * 0.5f;
                AddBox(mesh, MaterialRole.RecessedDark, new Vec3(0f, -0.048f, innerMidZ), new Vec3(bodyW - 0.032f, 0.004f, innerLen));
                AddBox(mesh, MaterialRole.RecessedDark, new Vec3(0f,  0.041f, innerMidZ), new Vec3(bodyW - 0.032f, 0.004f, innerLen));
                for (int sx = -1; sx <= 1; sx += 2)
                {
                    AddBox(mesh, MaterialRole.DarkChassis, new Vec3(sx * 0.317f, RackSpecs.NetworkModuleBayCenterY, innerMidZ), new Vec3(0.005f, 0.084f, innerLen - 0.002f));
                }
            }

            // Brushed side rack-slide guide rails
            for (int sx = -1; sx <= 1; sx += 2)
            {
                AddBox(mesh, MaterialRole.BrushedMetal,
                    new Vec3(sx * (bodyW * 0.5f + 0.003f), 0f, depth * 0.5f + 0.01f), new Vec3(0.007f, 0.020f, depth - 0.06f));
            }

            // Clean low-poly contrasting rear exhaust panels (exact sibling of ComputeServer2U & StorageServer2U!)
            for (int sx = -1; sx <= 1; sx += 2)
            {
                float gx = sx * 0.230f;
                AddBox(mesh, MaterialRole.DarkMetal,
                    new Vec3(gx, 0f, depth + 0.001f), new Vec3(0.175f, 0.072f, 0.003f));
                AddBox(mesh, MaterialRole.RecessedDark,
                    new Vec3(gx, 0f, depth + 0.0025f), new Vec3(0.155f, 0.054f, 0.002f));
            }

            // Center Rear Blind-Mate Backplane Power/Data Dock (Y = 0 aligns with 1U Rack socket; pin front kisses +0.4160!)
            AddChamferedBox(mesh, MaterialRole.DarkChassis,
                new Vec3(0f, 0f, depth + 0.0075f), new Vec3(0.16f, 0.048f, 0.015f), 0.003f);
            AddBox(mesh, MaterialRole.AccentOrange, new Vec3(-0.052f, 0f, depth + 0.0160f), new Vec3(0.042f, 0.014f, 0.004f));
            AddBox(mesh, MaterialRole.GoldContact,  new Vec3( 0.045f, 0f, depth + 0.0160f), new Vec3(0.055f, 0.012f, 0.004f));

            return mesh;
        }

        private static MeshData BuildPreviewModule(PreviewPreset preset, int bay)
        {
            switch (preset)
            {
                case PreviewPreset.LanCoreSwitch:
                    return ComponentItemsModel.BuildLanModule(activeLed: true, tier: bay + 1);
                case PreviewPreset.WanEdgeGateway:
                    return ComponentItemsModel.BuildWanModule(activeLed: true, tier: bay + 1);
                case PreviewPreset.SecurityEdge:
                    if (bay == 0) return ComponentItemsModel.BuildFirewallModule(activeLed: true);
                    if (bay == 1) return ComponentItemsModel.BuildLanModule(activeLed: true, tier: 3);
                    if (bay == 2) return ComponentItemsModel.BuildWanModule(activeLed: true, tier: 3);
                    return ComponentItemsModel.BuildWanModule(activeLed: true, tier: 4);
                default:
                    // Mixed Enterprise default: 2x LAN Switch Modules (left) + 2x WAN Uplink Modules (right)
                    if (bay == 0) return ComponentItemsModel.BuildLanModule(activeLed: true, tier: 2);
                    if (bay == 1) return ComponentItemsModel.BuildLanModule(activeLed: true, tier: 3);
                    if (bay == 2) return ComponentItemsModel.BuildWanModule(activeLed: true, tier: 2);
                    return ComponentItemsModel.BuildWanModule(activeLed: true, tier: 3);
            }
        }
    }
}
