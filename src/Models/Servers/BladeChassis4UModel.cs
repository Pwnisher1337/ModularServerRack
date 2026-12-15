using ProcMeshKit;
using static ProcMeshKit.IndustrialPrimitives;

namespace ModularServerRack.Models
{
    /// <summary>
    /// 4U Twin-Node Blade Enclosure (696mm W x 514mm H x 830mm D, SpanUnits = 4).
    /// Houses 8 universal horizontal front hot-swap Blade bays (2 cols x 4 rows, B1..B8) over a
    /// lower 62mm shared redundant PSU + 4-port integrated midplane fabric switch bar.
    /// Origin: Front faceplate center at (0, 0, 0) facing -Z, body extends +Z (0 .. +0.830m).
    /// </summary>
    public static class BladeChassis4UModel
    {
        public static MeshData Build(bool populatedBlades = true)
        {
            string name = populatedBlades ? "BladeChassis4U" : "BladeChassis4U_EmptyBays";
            var mesh = new MeshData(name);

            float bodyW = RackSpecs.ServerBodyWidth;   // 0.696
            float earW  = RackSpecs.ServerEarWidth;    // 0.772
            float h     = RackSpecs.Unit4UHeight;      // 0.514 (-0.257 .. +0.257)
            float depth = RackSpecs.BladeChassisDepth; // 0.830
            float hh    = h * 0.5f;                    // 0.257

            // ------------------------------------------------------------------
            // 1. 4U Brushed Rack Ears, 4 Hex Bolts/Side & Twin Full-Height Pull Handles
            // ------------------------------------------------------------------
            float earSpanX = (earW - bodyW) * 0.5f + 0.010f;
            float[] boltYs = { 0.195f, 0.065f, -0.065f, -0.195f }; // Exact U+3, U+2, U+1, U+0 alignment!
            for (int sx = -1; sx <= 1; sx += 2)
            {
                float earX = sx * (earW * 0.5f - earSpanX * 0.5f);
                AddChamferedBox(mesh, MaterialRole.BrushedMetal,
                    new Vec3(earX, 0f, 0.009f), new Vec3(earSpanX, h - 0.006f, 0.016f), 0.003f);

                for (int b = 0; b < boltYs.Length; b++)
                {
                    AddHexBolt(mesh, MaterialRole.DarkMetal,
                        new Vec3(sx * (earW * 0.5f - 0.018f), boltYs[b], 0.001f), Axis3.Z, -1f, 0.006f, 0.005f);
                }

                AddPullHandle(mesh, MaterialRole.BrushedMetal,
                    new Vec3(sx * (bodyW * 0.5f - 0.006f), 0.012f, 0f),
                    h * 0.72f, 0.032f, 0.009f, true, RackSpecs.FrontSign);
            }

            // ------------------------------------------------------------------
            // 2. Front Cage Surround + Lower 62mm Shared Redundant PSU / Midplane Fabric Bar
            // ------------------------------------------------------------------
            const float cageDepth = 0.034f;
            const float topRailH = 0.010f;  // +0.247 .. +0.257
            const float botBarH  = 0.062f;  // -0.257 .. -0.195
            float botBarCenterY  = -hh + botBarH * 0.5f; // -0.226
            float cageSpanH      = h - topRailH - botBarH; // 0.442 (-0.195 .. +0.247)
            float cageMidY       = -hh + botBarH + cageSpanH * 0.5f; // +0.026

            // Top structural cage header bar (+0.247 .. +0.257)
            AddChamferedBox(mesh, MaterialRole.StationSlate,
                new Vec3(0f, hh - topRailH * 0.5f, cageDepth * 0.5f), new Vec3(bodyW, topRailH, cageDepth), 0.002f);

            // Lower 62mm Shared Redundant PSU & 4-Port Midplane Fabric Switch Control Bar (-0.257 .. -0.195)
            AddChamferedBox(mesh, MaterialRole.StationSlate,
                new Vec3(0f, botBarCenterY, cageDepth * 0.5f), new Vec3(bodyW, botBarH, cageDepth), 0.004f);

            // Restrained Spray-Can PaintableHull accent fascia along lower control bar
            AddChamferedBox(mesh, MaterialRole.PaintableHull,
                new Vec3(0f, botBarCenterY + 0.009f, 0.001f), new Vec3(bodyW - 0.072f, 0.024f, 0.009f), 0.0025f);

            // Left Labeller nameplate recessed into the PaintableHull rail
            AddBox(mesh, MaterialRole.LabelPlate,
                new Vec3(-0.205f, botBarCenterY + 0.009f, -0.0040f), new Vec3(0.180f, 0.017f, 0.003f));

            // Center 4-Port Integrated Midplane Fabric armor plate (stealth DarkMetal/BrushedMetal, zero distracting color!)
            AddChamferedBox(mesh, MaterialRole.DarkMetal,
                new Vec3(0.015f, botBarCenterY + 0.009f, -0.0044f), new Vec3(0.112f, 0.015f, 0.0042f), 0.0012f);
            for (int p = 0; p < 4; p++)
            {
                float px = -0.021f + p * 0.024f;
                AddBox(mesh, MaterialRole.RecessedDark,
                    new Vec3(px, botBarCenterY + 0.009f, -0.0068f), new Vec3(0.014f, 0.009f, 0.0020f));
            }
            for (int p = -1; p <= 1; p += 2)
            {
                float px = p * 0.145f;
                AddBox(mesh, MaterialRole.DarkMetal,
                    new Vec3(px, botBarCenterY - 0.014f, -0.0015f), new Vec3(0.118f, 0.014f, 0.006f));
                AddBox(mesh, MaterialRole.RecessedDark,
                    new Vec3(px, botBarCenterY - 0.014f, -0.0038f), new Vec3(0.104f, 0.008f, 0.003f));
            }

            // Right-side dark status pill with 3 smooth domed Pilot Lamps (aligned with Compute/Storage!)
            AddBox(mesh, MaterialRole.StationSlate,
                new Vec3(0.236f, botBarCenterY + 0.009f, -0.0042f), new Vec3(0.136f, 0.018f, 0.005f));
            AddChamferedBox(mesh, MaterialRole.BrushedMetal,
                new Vec3(0.188f, botBarCenterY + 0.009f, -0.0072f), new Vec3(0.024f, 0.012f, 0.007f), 0.002f);
            AddPilotLamp(mesh, MaterialRole.DarkMetal, MaterialRole.LedGreen, new Vec3(0.234f, botBarCenterY + 0.009f, -0.0066f), 0.0056f, RackSpecs.FrontSign, 12);
            AddPilotLamp(mesh, MaterialRole.DarkMetal, MaterialRole.LedCyan,  new Vec3(0.256f, botBarCenterY + 0.009f, -0.0066f), 0.0056f, RackSpecs.FrontSign, 12);
            AddPilotLamp(mesh, MaterialRole.DarkMetal, MaterialRole.LedAmber, new Vec3(0.278f, botBarCenterY + 0.009f, -0.0066f), 0.0056f, RackSpecs.FrontSign, 12);

            // Outer left & right cheek walls (12mm each) + central vertical steel bulkhead spine (10mm at X = 0)
            for (int sx = -1; sx <= 1; sx += 2)
            {
                AddBox(mesh, MaterialRole.StationSlate,
                    new Vec3(sx * (bodyW * 0.5f - 0.006f), cageMidY, cageDepth * 0.5f),
                    new Vec3(0.012f, cageSpanH - 0.002f, cageDepth));
            }
            AddBox(mesh, MaterialRole.DarkMetal,
                new Vec3(0f, cageMidY, 0.390f), new Vec3(0.010f, cageSpanH - 0.002f, 0.772f));

            // 3 Horizontal Blade Guide Shelf Dividers separating the 4 rows (extending 760mm deep!)
            for (int r = 0; r < RackSpecs.BladeBayRows - 1; r++)
            {
                float shelfY = RackSpecs.BladeCageCenterY + (1.0f - r) * RackSpecs.BladeBayPitchY;
                for (int col = -1; col <= 1; col += 2)
                {
                    AddBox(mesh, MaterialRole.DarkMetal,
                        new Vec3(col * RackSpecs.BladeBayHalfSpanX, shelfY, 0.390f),
                        new Vec3(0.328f, 0.0036f, 0.768f));
                }
            }

            // ------------------------------------------------------------------
            // 3. Internal Midplane Backplane (Z = 0.774) with 8 Horizontal Gold Blade Sockets
            // ------------------------------------------------------------------
            const float midplaneZ = 0.776f;
            AddBox(mesh, MaterialRole.RecessedDark,
                new Vec3(0f, cageMidY, midplaneZ), new Vec3(bodyW - 0.024f, cageSpanH - 0.004f, 0.012f));

            for (int bay = 0; bay < RackSpecs.BladeBayCount; bay++)
            {
                Vec3 bp = RackSpecs.GetBladeBayLocalPos(bay);
                // Horizontal green midplane PCB riser + gold blind-mate socket (clearly visible when bay is empty!)
                AddBox(mesh, MaterialRole.PcbGreen,
                    new Vec3(bp.X, bp.Y, midplaneZ - 0.008f), new Vec3(0.240f, 0.068f, 0.005f));
                AddBox(mesh, MaterialRole.DarkChassis,
                    new Vec3(bp.X, bp.Y - 0.006f, midplaneZ - 0.0125f), new Vec3(0.128f, 0.036f, 0.006f));
                AddBox(mesh, MaterialRole.GoldContact,
                    new Vec3(bp.X - 0.028f, bp.Y - 0.006f, midplaneZ - 0.0158f), new Vec3(0.038f, 0.012f, 0.003f));
                AddBox(mesh, MaterialRole.AccentOrange,
                    new Vec3(bp.X + 0.030f, bp.Y - 0.006f, midplaneZ - 0.0158f), new Vec3(0.034f, 0.014f, 0.003f));

                if (populatedBlades)
                {
                    // Rich mixed showcase: Top row S1 (Standard), 2nd row G1 (GPU Riser), Bottom 2 rows H2 (Heavy)!
                    BladeModelKind k = bay < 2 ? BladeModelKind.Standard
                                     : bay < 4 ? BladeModelKind.Gpu
                                     : BladeModelKind.Heavy;
                    mesh.Append(ComputeBladeModel.Build(k, openLid: false, populatedHardware: false),
                        new Vec3(bp.X, bp.Y, 0.001f));
                }
            }

            // ------------------------------------------------------------------
            // 4. Outer Matte StationHull Enclosure Walls, Rear Redundant PSU Plenum & Dual Blind-Mate Docks
            // ------------------------------------------------------------------
            // Rear solid PSU + exhaust plenum (Z = 0.782 .. 0.830)
            float rearStartZ = midplaneZ + 0.006f; // 0.782
            float rearLen = depth - rearStartZ;    // 0.048
            AddChamferedBox(mesh, MaterialRole.StationHull,
                new Vec3(0f, 0f, rearStartZ + rearLen * 0.5f), new Vec3(bodyW, h - 0.004f, rearLen), 0.004f);

            // Outer top, bottom, left, right enclosure skin spanning cageDepth .. rearStartZ (zero coplanar seams!)
            float skinLen = rearStartZ - cageDepth; // 0.748
            float skinMidZ = cageDepth + skinLen * 0.5f;
            AddBox(mesh, MaterialRole.StationHull, new Vec3(0f,  hh - 0.005f, skinMidZ), new Vec3(bodyW, 0.010f, skinLen));
            AddBox(mesh, MaterialRole.StationHull, new Vec3(0f, -hh + 0.031f, skinMidZ), new Vec3(bodyW, 0.062f, skinLen));
            for (int sx = -1; sx <= 1; sx += 2)
            {
                AddBox(mesh, MaterialRole.StationHull,
                    new Vec3(sx * (bodyW * 0.5f - 0.006f), cageMidY, skinMidZ),
                    new Vec3(0.012f, cageSpanH, skinLen));
            }

            // Top dark StationSlate service panel
            AddBox(mesh, MaterialRole.StationSlate,
                new Vec3(0f, hh - 0.0005f, depth * 0.5f + 0.015f), new Vec3(bodyW - 0.052f, 0.003f, depth - 0.110f));

            // Heavy twin side rack-slide guide rails (upper & lower pair for 4U weight!)
            for (int sx = -1; sx <= 1; sx += 2)
            {
                for (int sy = -1; sy <= 1; sy += 2)
                {
                    AddBox(mesh, MaterialRole.BrushedMetal,
                        new Vec3(sx * (bodyW * 0.5f + 0.003f), sy * 0.130f, depth * 0.5f + 0.01f),
                        new Vec3(0.007f, 0.024f, depth - 0.06f));
                }
            }

            // Rear exhaust fan array (4 big low-poly contrasting fan bays flanking the twin blind-mate docks!)
            for (int sx = -1; sx <= 1; sx += 2)
            {
                for (int sy = -1; sy <= 1; sy += 2)
                {
                    float gx = sx * 0.228f;
                    float gy = sy * 0.120f;
                    AddBox(mesh, MaterialRole.DarkMetal,
                        new Vec3(gx, gy, depth + 0.001f), new Vec3(0.180f, 0.175f, 0.003f));
                    AddBox(mesh, MaterialRole.RecessedDark,
                        new Vec3(gx, gy, depth + 0.0025f), new Vec3(0.158f, 0.154f, 0.002f));
                }
            }

            // Triple Heavy Redundant Blind-Mate Backplane Docks aligned cleanly with U+0, U+1 & U+2 Rack Sockets!
            float[] dockYs = { -RackSpecs.UnitPitch * 1.5f, -RackSpecs.UnitPitch * 0.5f, RackSpecs.UnitPitch * 0.5f }; // -0.195, -0.065, +0.065
            for (int dIdx = 0; dIdx < dockYs.Length; dIdx++)
            {
                float dockY = dockYs[dIdx];
                AddChamferedBox(mesh, MaterialRole.DarkChassis,
                    new Vec3(0f, dockY, depth + 0.0075f), new Vec3(0.16f, 0.048f, 0.015f), 0.003f);
                AddBox(mesh, MaterialRole.AccentOrange, new Vec3(-0.052f, dockY, depth + 0.0160f), new Vec3(0.042f, 0.014f, 0.004f));
                AddBox(mesh, MaterialRole.GoldContact,  new Vec3( 0.045f, dockY, depth + 0.0160f), new Vec3(0.055f, 0.012f, 0.004f));
            }

            return mesh;
        }
    }
}
