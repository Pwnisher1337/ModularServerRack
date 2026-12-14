using ProcMeshKit;
using static ProcMeshKit.IndustrialPrimitives;

namespace ModularServerRack.Models
{
    /// <summary>
    /// Pure mechanical Stationeers-scaled Server Assembly Workbench (3x2 SmallGrid = 1.46m x 0.98m, zero overhang).
    /// Depth matches the 12U Server Rack (0.98m) so benches align flush beside racks.
    /// Floor-aware legs and elevated lower shelf (Y = 0.256m) clear 0.145m Stationeers Composite Floor Grating,
    /// with matte Station-Battery palette (StationSlate frame + StationHull decks + restrained PaintableHull trim),
    /// ESD server clamp bay on the left, and a 14-slot typed ESD Component Staging Organizer on the right
    /// (Top: 4 GPU cradles, Middle: 8 RAM DIMM slots, Bottom: 2 CPU pads — matching a full 2U Compute Server). No lights.
    /// </summary>
    public static class WorkbenchModel
    {
        public static MeshData Build()
        {
            var mesh = new MeshData("ServerWorkbench");

            float w = RackSpecs.WorkbenchWidth;             // 1.46
            float d = RackSpecs.WorkbenchDepth;             // 0.98
            float h = RackSpecs.WorkbenchHeight;            // 0.44
            float backH = RackSpecs.WorkbenchBacksplashHeight; // 0.12
            float hw = w * 0.5f;                            // 0.73
            float hd = d * 0.5f;                            // 0.49

            // ------------------------------------------------------------------
            // 1. Floor-Aware Heavy Steel Legs, Seating Collars & Elevated Shelf
            //    (Lower crossbeams & shelf start at Y = 0.183m, cleanly above 0.145m floor grating!)
            // ------------------------------------------------------------------
            float legW = 0.072f;
            float tableThick = 0.048f;
            float topBottomY = h - tableThick;              // 0.392
            float legX = hw - 0.058f;                       // 0.672
            float legZ = hd - 0.058f;                       // 0.432

            for (int sx = -1; sx <= 1; sx += 2)
            {
                for (int sz = -1; sz <= 1; sz += 2)
                {
                    float lx = sx * legX;
                    float lz = sz * legZ;

                    // Main leg column descending to bare Iron Frame level (Y = 0.020 .. 0.392)
                    AddChamferedBox(mesh, MaterialRole.StationSlate,
                        new Vec3(lx, (0.020f + topBottomY) * 0.5f, lz),
                        new Vec3(legW, topBottomY - 0.020f, legW), 0.006f);

                    // Subfloor anchor footplate (Y = 0.000 .. 0.022)
                    AddChamferedBox(mesh, MaterialRole.DarkMetal,
                        new Vec3(lx, 0.011f, lz), new Vec3(0.094f, 0.022f, 0.094f), 0.004f);

                    // Above-floor seating collar flange sitting flush on 0.145m Composite Floor Grating
                    float collarH = 0.028f;
                    float collarY = RackSpecs.SubfloorHeight + collarH * 0.5f; // 0.159 (0.145..0.173)
                    AddChamferedBox(mesh, MaterialRole.DarkMetal,
                        new Vec3(lx, collarY, lz), new Vec3(0.096f, collarH, 0.096f), 0.005f);
                    AddHexBolt(mesh, MaterialRole.BrushedMetal,
                        new Vec3(lx, collarY, lz + sz * 0.0485f), Axis3.Z, sz, 0.0065f, 0.005f);
                    AddHexBolt(mesh, MaterialRole.BrushedMetal,
                        new Vec3(lx + sx * 0.0485f, collarY, lz), Axis3.X, sx, 0.0065f, 0.005f);

                    // Upper leg-to-worktop seam-straddling corner tie-plate (matches Rack Option 1 brackets!)
                    float tieY = topBottomY - 0.010f; // 0.382 (0.350..0.414)
                    AddChamferedBox(mesh, MaterialRole.DarkMetal,
                        new Vec3(lx, tieY, lz), new Vec3(0.088f, 0.064f, 0.088f), 0.005f);
                    AddHexBolt(mesh, MaterialRole.BrushedMetal,
                        new Vec3(lx, tieY - 0.014f, lz + sz * 0.0445f), Axis3.Z, sz, 0.0065f, 0.005f);
                    AddHexBolt(mesh, MaterialRole.BrushedMetal,
                        new Vec3(lx + sx * 0.0445f, tieY - 0.014f, lz), Axis3.X, sx, 0.0065f, 0.005f);
                }

                // Side lower crossbeams (Y = 0.183 .. 0.217 — cleanly above 0.145m floor grating & 0.173m collars!)
                AddChamferedBox(mesh, MaterialRole.StationSlate,
                    new Vec3(sx * legX, 0.200f, 0f), new Vec3(0.040f, 0.034f, legZ * 2f - legW), 0.004f);
            }

            // Rear and front lower perimeter crossbeams + elevated matte StationHull lower storage shelf
            AddChamferedBox(mesh, MaterialRole.StationSlate,
                new Vec3(0f, 0.200f, legZ), new Vec3(legX * 2f - legW, 0.034f, 0.040f), 0.004f);
            AddChamferedBox(mesh, MaterialRole.StationSlate,
                new Vec3(0f, 0.200f, -legZ), new Vec3(legX * 2f - legW, 0.034f, 0.040f), 0.004f);
            AddChamferedBox(mesh, MaterialRole.StationHull,
                new Vec3(0f, 0.214f, 0f), new Vec3(w - 0.14f, 0.022f, d - 0.14f), 0.004f);

            // ------------------------------------------------------------------
            // 2. Flush Under-Desk Tool Drawer (Right Side, beneath Parts Tray)
            // ------------------------------------------------------------------
            float drawerX = RackSpecs.WorkbenchTrayCenterX; // +0.45
            float drawerY = topBottomY - 0.056f;            // 0.336 (10.2cm tall -> 0.285..0.387, clear of 0.225 shelf!)
            AddChamferedBox(mesh, MaterialRole.StationSlate,
                new Vec3(drawerX, drawerY, -0.025f), new Vec3(0.46f, 0.102f, 0.78f), 0.005f);
            // Flush PaintableHull drawer face aligned with front leg plane
            float drawerFrontZ = -hd + 0.058f;              // -0.432
            AddChamferedBox(mesh, MaterialRole.PaintableHull,
                new Vec3(drawerX, drawerY, drawerFrontZ), new Vec3(0.435f, 0.086f, 0.024f), 0.004f);
            AddPullHandle(mesh, MaterialRole.BrushedMetal,
                new Vec3(drawerX, drawerY, drawerFrontZ - 0.012f), 0.16f, 0.024f, 0.011f, false, RackSpecs.FrontSign);

            // ------------------------------------------------------------------
            // 3. Heavy Matte StationHull Worktop + Recessed ESD Server Work Zone
            // ------------------------------------------------------------------
            float topCenterY = h - tableThick * 0.5f;       // 0.592
            AddChamferedBox(mesh, MaterialRole.StationHull,
                new Vec3(0f, topCenterY, 0f), new Vec3(w, tableThick, d), 0.008f);

            // Subtle Stationeers industrial orange front bumper strip marking the server bay edge
            float sxCenter = RackSpecs.WorkbenchServerCenterX; // -0.23
            float szCenter = RackSpecs.WorkbenchServerCenterZ; // -0.015
            AddChamferedBox(mesh, MaterialRole.AccentOrange,
                new Vec3(sxCenter, topCenterY, -hd - 0.002f), new Vec3(0.78f, 0.022f, 0.014f), 0.004f);

            // Dark Rubber ESD Anti-Static Mat on Server Work Zone (Left/Center)
            AddChamferedBox(mesh, MaterialRole.RubberMat,
                new Vec3(sxCenter, h + 0.003f, szCenter), new Vec3(0.84f, 0.008f, RackSpecs.ComputeServerDepth + 0.04f), 0.002f);

            // Server Chassis Alignment Guide Rails & Mechanical Quick-Lock Clamps
            float clampHalfW = RackSpecs.ServerBodyWidth * 0.5f + 0.014f;
            float railLen = RackSpecs.ComputeServerDepth - 0.03f;
            for (int sx = -1; sx <= 1; sx += 2)
            {
                AddChamferedBox(mesh, MaterialRole.BrushedMetal,
                    new Vec3(sxCenter + sx * clampHalfW, h + 0.016f, szCenter),
                    new Vec3(0.022f, 0.024f, railLen), 0.003f);
                AddRoundedBox(mesh, MaterialRole.AccentOrange,
                    new Vec3(sxCenter + sx * (clampHalfW + 0.012f), h + 0.020f, szCenter - 0.27f),
                    new Vec3(0.024f, 0.022f, 0.052f), 0.004f);
                AddRoundedBox(mesh, MaterialRole.AccentOrange,
                    new Vec3(sxCenter + sx * (clampHalfW + 0.012f), h + 0.020f, szCenter + 0.27f),
                    new Vec3(0.024f, 0.022f, 0.052f), 0.004f);
            }

            // Pure mechanical rear chassis alignment stop block with rubber bumper pads (no power dock)
            float stopZ = szCenter + RackSpecs.ComputeServerDepth * 0.5f + 0.018f; // +0.418
            AddChamferedBox(mesh, MaterialRole.DarkMetal,
                new Vec3(sxCenter, h + 0.024f, stopZ), new Vec3(0.48f, 0.048f, 0.032f), 0.004f);
            for (int bx = -1; bx <= 1; bx += 2)
            {
                AddChamferedBox(mesh, MaterialRole.RubberMat,
                    new Vec3(sxCenter + bx * 0.14f, h + 0.024f, stopZ - 0.017f),
                    new Vec3(0.11f, 0.028f, 0.006f), 0.002f);
            }

            // ------------------------------------------------------------------
            // 4. Right-Side 14-Slot Typed ESD Component Staging Organizer
            //    Top (+Z): 4x GPU Cradles  |  Middle: 8x RAM Slots  |  Bottom (-Z): 2x CPU Pads
            // ------------------------------------------------------------------
            float trayX = RackSpecs.WorkbenchTrayCenterX; // +0.45
            float trayZ = RackSpecs.WorkbenchTrayCenterZ; // -0.010
            float trayW = RackSpecs.WorkbenchTrayWidth;   // 0.44
            float trayD = RackSpecs.WorkbenchTrayDepth;   // 0.84
            float trayRimH = 0.032f;
            float trayRimThick = 0.016f;
            float innerW = trayW - trayRimThick * 2f;     // 0.408
            float innerD = trayD - trayRimThick * 2f;     // 0.808

            // Solid tray bottom floor pad tucked strictly inside outer rim walls (Y = h .. h + 0.016)
            AddChamferedBox(mesh, MaterialRole.StationSlate,
                new Vec3(trayX, h + 0.008f, trayZ), new Vec3(innerW + 0.002f, 0.016f, innerD + 0.002f), 0.002f);

            // Outer raised tray walls (true recessed wells so placed parts nestle cleanly inside!)
            AddChamferedBox(mesh, MaterialRole.StationSlate,
                new Vec3(trayX - trayW * 0.5f + trayRimThick * 0.5f, h + trayRimH * 0.5f, trayZ),
                new Vec3(trayRimThick, trayRimH, trayD), 0.003f);
            AddChamferedBox(mesh, MaterialRole.StationSlate,
                new Vec3(trayX + trayW * 0.5f - trayRimThick * 0.5f, h + trayRimH * 0.5f, trayZ),
                new Vec3(trayRimThick, trayRimH, trayD), 0.003f);
            AddChamferedBox(mesh, MaterialRole.StationSlate,
                new Vec3(trayX, h + trayRimH * 0.5f, trayZ - trayD * 0.5f + trayRimThick * 0.5f),
                new Vec3(innerW, trayRimH, trayRimThick), 0.003f);
            AddChamferedBox(mesh, MaterialRole.StationSlate,
                new Vec3(trayX, h + trayRimH * 0.5f, trayZ + trayD * 0.5f - trayRimThick * 0.5f),
                new Vec3(innerW, trayRimH, trayRimThick), 0.003f);

            // Two horizontal DarkMetal divider ribs separating Top GPU / Middle RAM / Bottom CPU zones
            float[] dividerZs = { 0.016f, -0.210f };
            for (int i = 0; i < dividerZs.Length; i++)
            {
                AddChamferedBox(mesh, MaterialRole.DarkMetal,
                    new Vec3(trayX, h + 0.023f, dividerZs[i]), new Vec3(innerW - 0.004f, 0.014f, 0.016f), 0.0025f);
            }

            // Three anti-static dark rubber ESD liner mats (top surface = WorkbenchTrayMatTopY = h + 0.0185)
            float matCenterY = RackSpecs.WorkbenchTrayMatTopY - 0.0015f;
            float matTopY = RackSpecs.WorkbenchTrayMatTopY;
            float matW = innerW - 0.012f; // 0.396
            AddBox(mesh, MaterialRole.RubberMat, new Vec3(trayX, matCenterY, RackSpecs.WorkbenchGpuZoneZ), new Vec3(matW, 0.003f, 0.358f));
            AddBox(mesh, MaterialRole.RubberMat, new Vec3(trayX, matCenterY, RackSpecs.WorkbenchRamZoneZ), new Vec3(matW, 0.003f, 0.198f));
            AddBox(mesh, MaterialRole.RubberMat, new Vec3(trayX, matCenterY, RackSpecs.WorkbenchCpuZoneZ), new Vec3(matW, 0.003f, 0.184f));

            // Zone 1 (Top / Rear +Z): 4x Machined PCIe GPU Staging Cradles (94mm pitch)
            for (int g = 0; g < RackSpecs.WorkbenchGpuStagingCount; g++)
            {
                Vec3 gp = RackSpecs.GetWorkbenchGpuSlotPos(g);
                float railX = gp.X - 0.015f; // exact GPU PCB & gold edge finger plane
                AddChamferedBox(mesh, MaterialRole.DarkChassis,
                    new Vec3(railX, matTopY + 0.005f, gp.Z - 0.020f), new Vec3(0.018f, 0.012f, 0.160f), 0.002f);
                AddBox(mesh, MaterialRole.RecessedDark,
                    new Vec3(railX, matTopY + 0.0115f, gp.Z - 0.020f), new Vec3(0.006f, 0.003f, 0.144f));
                // Subtle orange alignment stop tab cleanly in front of GPU front edge (-0.164 -> tab at -0.171)
                AddBox(mesh, MaterialRole.AccentOrange,
                    new Vec3(gp.X, matTopY + 0.0045f, gp.Z - 0.171f), new Vec3(0.028f, 0.009f, 0.006f));
            }

            // Zone 2 (Middle): 8x Machined ECC RAM DIMM Staging Channels (46mm pitch)
            for (int r = 0; r < RackSpecs.WorkbenchRamStagingCount; r++)
            {
                Vec3 rp = RackSpecs.GetWorkbenchRamSlotPos(r);
                AddChamferedBox(mesh, MaterialRole.DarkChassis,
                    new Vec3(rp.X, matTopY + 0.004f, rp.Z), new Vec3(0.016f, 0.010f, 0.184f), 0.0018f);
                AddBox(mesh, MaterialRole.RecessedDark,
                    new Vec3(rp.X, matTopY + 0.0095f, rp.Z), new Vec3(0.006f, 0.003f, 0.176f));
                // Compact brushed-metal end retention guides cleanly outside the 175mm RAM stick (±0.0875 -> ±0.094)
                AddBox(mesh, MaterialRole.BrushedMetal,
                    new Vec3(rp.X, matTopY + 0.0065f, rp.Z - 0.095f), new Vec3(0.014f, 0.013f, 0.007f));
                AddBox(mesh, MaterialRole.BrushedMetal,
                    new Vec3(rp.X, matTopY + 0.0065f, rp.Z + 0.095f), new Vec3(0.014f, 0.013f, 0.007f));
            }

            // Zone 3 (Bottom / Front -Z): 2x Machined LGA CPU Staging Pads (190mm pitch)
            for (int c = 0; c < RackSpecs.WorkbenchCpuStagingCount; c++)
            {
                Vec3 cp = RackSpecs.GetWorkbenchCpuSlotPos(c);
                // Recessed DarkMetal carrier tray + ESD inner pad (top at matTopY + 0.0085, 1.0mm below CPU base!)
                AddChamferedBox(mesh, MaterialRole.DarkMetal,
                    new Vec3(cp.X, matTopY + 0.003f, cp.Z), new Vec3(0.128f, 0.008f, 0.128f), 0.002f);
                AddBox(mesh, MaterialRole.RecessedDark,
                    new Vec3(cp.X, matTopY + 0.0075f, cp.Z), new Vec3(0.106f, 0.002f, 0.106f));
                // 4 corner alignment bumper pins cleanly outside the 110x110mm CPU substrate (±0.055 -> ±0.060)
                for (int sx = -1; sx <= 1; sx += 2)
                {
                    for (int sz = -1; sz <= 1; sz += 2)
                    {
                        MaterialRole cornerMat = (sx == -1 && sz == -1) ? MaterialRole.AccentOrange : MaterialRole.BrushedMetal;
                        AddBox(mesh, cornerMat,
                            new Vec3(cp.X + sx * 0.060f, matTopY + 0.010f, cp.Z + sz * 0.060f),
                            new Vec3(0.008f, 0.010f, 0.008f));
                    }
                }
            }

            // ------------------------------------------------------------------
            // 5. Low Clean Mechanical Rear Backsplash & Paintable Header Rail (NO LIGHTS!)
            // ------------------------------------------------------------------
            float backZ = hd - 0.036f;              // +0.454 (flush with rear edge)
            float backTopY = h + backH;             // 0.760m total height
            float postH = backH - 0.032f;

            for (int sx = -1; sx <= 1; sx += 2)
            {
                float px = sx * (hw - 0.058f);
                AddChamferedBox(mesh, MaterialRole.StationSlate,
                    new Vec3(px, h + postH * 0.5f, backZ), new Vec3(0.068f, postH, 0.056f), 0.005f);
                AddHexBolt(mesh, MaterialRole.BrushedMetal,
                    new Vec3(px, h + postH * 0.5f, backZ + 0.0285f), Axis3.Z, 1f, 0.007f, 0.005f);
            }

            // Matte StationHull rear backstop inset panel
            AddChamferedBox(mesh, MaterialRole.StationHull,
                new Vec3(0f, h + postH * 0.48f, backZ + 0.008f), new Vec3(w - 0.16f, postH * 0.88f, 0.020f), 0.004f);

            // Restrained PaintableHull top cap rail (echoes the 12U Rack's Paintable Top Header Cap!)
            float capY = backTopY - 0.019f;         // 0.741
            AddChamferedBox(mesh, MaterialRole.PaintableHull,
                new Vec3(0f, capY, backZ - 0.004f), new Vec3(w - 0.02f, 0.038f, 0.072f), 0.006f);

            // Live Stationeers Labeller nameplate on the right side (over the parts tray so a mounted server never blocks it!)
            AddChamferedBox(mesh, MaterialRole.StationSlate,
                new Vec3(trayX, capY, backZ - 0.041f), new Vec3(0.42f, 0.030f, 0.004f), 0.001f);
            AddChamferedBox(mesh, MaterialRole.LabelPlate,
                new Vec3(trayX, capY, backZ - 0.043f), new Vec3(0.38f, 0.024f, 0.003f), 0.001f);

            return mesh;
        }
    }
}
