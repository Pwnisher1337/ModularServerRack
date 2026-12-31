using ProcMeshKit;
using static ProcMeshKit.IndustrialPrimitives;

namespace ModularServerRack.Models
{
    /// <summary>
    /// 2U All-Flash Enterprise Storage Server with 8 Front-Facing Vertical Hot-Swap SSD Bays (8 cols x 1 row).
    /// Matches the Compute Server's exact Station-Battery palette (matte StationHull shell + StationSlate frame +
    /// single restrained PaintableHull top rail + dark top-right status pill with 3 smooth domed Pilot Lamps).
    /// Local origin: Front faceplate at Z = 0 (facing -Z), chassis body extends +Z, vertically centered at Y = 0.
    /// </summary>
    public static class StorageServerModel
    {
        public static MeshData Build(bool populatedDrives = true, int previewDriveTier = 2)
        {
            string name = populatedDrives ? "StorageServer2U" : "StorageServer2U_EmptyBays";
            var mesh = new MeshData(name);

            float bodyW = RackSpecs.ServerBodyWidth;     // 0.696
            float earW = RackSpecs.ServerEarWidth;       // 0.772
            float h = RackSpecs.Unit2UHeight;            // 0.254
            float depth = RackSpecs.StorageServerDepth;  // 0.830

            // ------------------------------------------------------------------
            // 1. Brushed Rack Ears, Hex Bolts & Dual Pull Handles (exact 772mm width, 1mm step behind bezel!)
            // ------------------------------------------------------------------
            float earSpanX = (earW - bodyW) * 0.5f + 0.010f;
            for (int sx = -1; sx <= 1; sx += 2)
            {
                float earX = sx * (earW * 0.5f - earSpanX * 0.5f);
                AddChamferedBox(mesh, MaterialRole.BrushedMetal,
                    new Vec3(earX, 0f, RackSpecs.ServerEarCenterZ), new Vec3(earSpanX, h - 0.006f, RackSpecs.ServerEarDepth), 0.002f);

                AddHexBolt(mesh, MaterialRole.DarkMetal, new Vec3(sx * (earW * 0.5f - 0.018f), h * 0.32f, 0.001f), Axis3.Z, -1f, 0.006f, 0.005f);
                AddHexBolt(mesh, MaterialRole.DarkMetal, new Vec3(sx * (earW * 0.5f - 0.018f), -h * 0.32f, 0.001f), Axis3.Z, -1f, 0.006f, 0.005f);

                AddPullHandle(mesh, MaterialRole.BrushedMetal,
                    new Vec3(sx * (bodyW * 0.5f - 0.022f), 0f, 0f),
                    h * 0.66f, 0.036f, 0.013f, true, RackSpecs.FrontSign);
            }

            // ------------------------------------------------------------------
            // 2. Front SSD Cage Surround (Single-Piece AddHollowFrameZ + Paintable Top Rail + Status Pill!)
            // ------------------------------------------------------------------
            float hh = h * 0.5f;                 // 0.127
            float cageDepth = 0.034f;
            float topRailY = hh - 0.017f;        // +0.110 (exact match to ComputeServer2U!)
            float botRailY = -hh + 0.016f;       // -0.111 (exact match to ComputeServer2U!)

            // Single-piece watertight StationSlate front surround (32 tris; precision 1.5mm perimeter reveal
            // around all 8 seated 64x171mm NVMe SSD sleds on top, bottom, cheeks, and dividers!)
            AddHollowFrameZ(mesh, MaterialRole.StationSlate,
                outerMinX: -bodyW * 0.5f, outerMaxX: bodyW * 0.5f,
                outerMinY: -hh,           outerMaxY: hh,
                innerMinX: -0.2925f,      innerMaxX: 0.2925f,
                innerMinY: -0.087f,       innerMaxY: 0.087f,
                zFront: 0f,               zBack: cageDepth);

            // Single restrained PaintableHull top bezel accent rail + recessed LabelPlate (left) + Top-Right Status Pill!
            AddChamferedBox(mesh, MaterialRole.PaintableHull,
                new Vec3(0f, topRailY, 0.002f), new Vec3(bodyW - 0.070f, 0.022f, 0.010f), 0.003f);
            AddBox(mesh, MaterialRole.LabelPlate,
                new Vec3(-0.220f, topRailY, -0.0035f), new Vec3(0.165f, 0.016f, 0.003f));

            // Top-right dark recessed status pill aligned millimeter-for-millimeter with ComputeServer2U!
            AddBox(mesh, MaterialRole.StationSlate,
                new Vec3(0.236f, topRailY, -0.0035f), new Vec3(0.136f, 0.018f, 0.005f));
            AddChamferedBox(mesh, MaterialRole.BrushedMetal,
                new Vec3(0.188f, topRailY, -0.0065f), new Vec3(0.024f, 0.012f, 0.007f), 0.002f);
            AddPilotLamp(mesh, MaterialRole.DarkMetal, MaterialRole.LedGreen, new Vec3(0.234f, topRailY, -0.0058f), 0.0056f, RackSpecs.FrontSign, 12);
            AddPilotLamp(mesh, MaterialRole.DarkMetal, MaterialRole.LedCyan,  new Vec3(0.256f, topRailY, -0.0058f), 0.0056f, RackSpecs.FrontSign, 12);
            AddPilotLamp(mesh, MaterialRole.DarkMetal, MaterialRole.LedAmber, new Vec3(0.278f, topRailY, -0.0058f), 0.0056f, RackSpecs.FrontSign, 12);

            // Grounded DarkMetal lower bezel trim + subtle orange enterprise pull-out asset tag (right)
            AddBox(mesh, MaterialRole.DarkMetal,
                new Vec3(0f, botRailY, 0.002f), new Vec3(bodyW - 0.070f, 0.016f, 0.008f));
            AddBox(mesh, MaterialRole.AccentOrange,
                new Vec3(0.236f, botRailY, -0.0030f), new Vec3(0.056f, 0.010f, 0.006f));

            // Recessed dark NVMe drive bay backplane wall (Z = 0.253..0.267) + 8 vertical U.2/NVMe sockets!
            // Seated drive rear gold blades end at Z = +0.2430 and mate cleanly 2.0mm into the GoldContact socket (+0.2410..+0.2490).
            float backplaneZ = 0.260f;

            // 7 full-depth slim vertical guide dividers separating the 8 SSD bays (anchored top/bottom & into backplane!)
            for (int d = 0; d < RackSpecs.StorageDriveBayCount - 1; d++)
            {
                float divX = (d - (RackSpecs.StorageDriveBayCount - 2) * 0.5f) * RackSpecs.StorageDriveBayPitchX;
                AddBox(mesh, MaterialRole.DarkMetal,
                    new Vec3(divX, 0f, 0.1305f), new Vec3(0.007f, 0.178f, 0.249f));
            }

            AddBox(mesh, MaterialRole.RecessedDark,
                new Vec3(0f, 0f, backplaneZ), new Vec3(0.598f, 0.184f, 0.014f));

            for (int bay = 0; bay < RackSpecs.StorageDriveBayCount; bay++)
            {
                Vec3 bayPos = RackSpecs.GetStorageDriveBayLocalPos(bay);
                // Vertical green NVMe backplane riser + dark U.2 receptacle shroud + gold socket contacts
                AddBox(mesh, MaterialRole.PcbGreen,    new Vec3(bayPos.X, 0f, 0.2505f), new Vec3(0.048f, 0.144f, 0.006f));
                AddBox(mesh, MaterialRole.DarkChassis, new Vec3(bayPos.X, 0f, 0.2450f), new Vec3(0.022f, 0.086f, 0.006f));
                AddBox(mesh, MaterialRole.GoldContact, new Vec3(bayPos.X, 0f, 0.2450f), new Vec3(0.013f, 0.074f, 0.008f));

                if (populatedDrives)
                {
                    int previewTier = previewDriveTier == 0 ? ((bay / 2) + 1) : previewDriveTier;
                    mesh.Append(ComponentItemsModel.BuildStorageDrive(activeLed: true, tier: previewTier),
                        new Vec3(bayPos.X, bayPos.Y, 0.002f));
                }
            }

            // ------------------------------------------------------------------
            // 3. Single-Piece Seamless StationHull Outer Sleeve + Dark Bay Liner + Rear Core & Dock
            //    Eliminates swallowed drive meshes, bright hull peeking through bezel gaps, stacked seams & Z=0.244 V-trench!
            // ------------------------------------------------------------------
            AddHollowFrameZ(mesh, MaterialRole.StationHull,
                outerMinX: -bodyW * 0.5f, outerMaxX: bodyW * 0.5f,
                outerMinY: -(hh - 0.003f), outerMaxY: hh - 0.003f,
                innerMinX: -0.298f,        innerMaxX: 0.298f,
                innerMinY: -0.091f,        innerMaxY: 0.091f,
                zFront: cageDepth,         zBack: depth);

            // Watertight dark anodized bay cavity liner (1mm recessed behind bezel opening, 2mm embedded into hull & backplane!)
            AddHollowFrameZ(mesh, MaterialRole.RecessedDark,
                outerMinX: -0.300f,  outerMaxX: 0.300f,
                outerMinY: -0.093f,  outerMaxY: 0.093f,
                innerMinX: -0.2935f, innerMaxX: 0.2935f,
                innerMinY: -0.088f,  innerMaxY: 0.088f,
                zFront: cageDepth - 0.002f, zBack: backplaneZ - 0.005f);

            // Solid rear core plugging the sleeve cleanly behind the backplane (Z = 0.265 .. 0.830)
            float rearStartZ = backplaneZ + 0.005f;
            float rearLen = depth - rearStartZ;
            AddBox(mesh, MaterialRole.StationHull,
                new Vec3(0f, 0f, rearStartZ + rearLen * 0.5f), new Vec3(0.596f, 0.182f, rearLen));

            // Top dark StationSlate service panel matching ComputeServer2U
            AddBox(mesh, MaterialRole.StationSlate,
                new Vec3(0f, hh - 0.004f, depth * 0.5f + 0.02f), new Vec3(bodyW - 0.05f, 0.006f, depth - 0.12f));

            // Side rack-slide guide rails (outer |X| = 0.35325 < 0.3540 Rack opening -> zero U-rail clip!)
            for (int sx = -1; sx <= 1; sx += 2)
            {
                AddBox(mesh, MaterialRole.BrushedMetal,
                    new Vec3(sx * (bodyW * 0.5f + 0.0025f), 0f, depth * 0.5f + 0.01f), new Vec3(0.0055f, 0.024f, depth - 0.06f));
            }

            // Clean low-poly contrasting rear exhaust panels (exact sibling of ComputeServer2U!)
            for (int sx = -1; sx <= 1; sx += 2)
            {
                float gx = sx * 0.230f;
                AddBox(mesh, MaterialRole.DarkMetal,
                    new Vec3(gx, -0.010f, depth + 0.001f), new Vec3(0.175f, 0.118f, 0.003f));
                AddBox(mesh, MaterialRole.RecessedDark,
                    new Vec3(gx, -0.010f, depth + 0.0025f), new Vec3(0.155f, 0.098f, 0.002f));
            }
            for (int p = -1; p <= 1; p += 2)
            {
                float px = p * 0.056f;
                AddBox(mesh, MaterialRole.DarkMetal,
                    new Vec3(px, -0.052f, depth + 0.001f), new Vec3(0.088f, 0.072f, 0.003f));
                AddBox(mesh, MaterialRole.RecessedDark,
                    new Vec3(px, -0.052f, depth + 0.0025f), new Vec3(0.072f, 0.056f, 0.002f));
            }

            // Center Rear Blind-Mate Backplane Power/Data Dock aligned cleanly with the U+1 Rack Backplane Socket!
            float dockY = RackSpecs.UnitPitch * 0.5f; // +0.065
            AddChamferedBox(mesh, MaterialRole.DarkChassis,
                new Vec3(0f, dockY, depth + 0.0075f), new Vec3(0.16f, 0.048f, 0.015f), 0.003f);
            AddBox(mesh, MaterialRole.AccentOrange, new Vec3(-0.052f, dockY, depth + 0.0160f), new Vec3(0.042f, 0.014f, 0.004f));
            AddBox(mesh, MaterialRole.GoldContact,  new Vec3( 0.045f, dockY, depth + 0.0160f), new Vec3(0.055f, 0.012f, 0.004f));

            return mesh;
        }
    }
}
