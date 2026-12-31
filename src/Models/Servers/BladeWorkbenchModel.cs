using ProcMeshKit;
using static ProcMeshKit.IndustrialPrimitives;

namespace ModularServerRack.Models
{
    /// <summary>
    /// Precision Blade Assembly Workbench (3x2 SmallGrid = 1.46m x 0.98m, matches MsrWorkbench height &amp; depth).
    /// Left ESD Blade Cradle (-0.44m) locks any S1 / H2 / G1 Twin-Node Blade flat with AccentBlue quick-cam clamps;
    /// Right 19-Slot Typed ESD Organizer Tray (+0.24m) stages a full Blade H2 or G1 build:
    ///   - Top-Left:  2x LGA CPU Pads (200mm pitch)
    ///   - Top-Right: 1x Upright PCIe GPU Cradle
    ///   - Middle + Front: 2 rows x 8 ECC RAM DIMM Holsters (16 total, spacious 90mm pitch)
    /// Strictly manual 1-at-a-time assembly — zero lights.
    /// </summary>
    public static class BladeWorkbenchModel
    {
        public static MeshData Build(bool populatedPreview = false, BladeModelKind previewBlade = BladeModelKind.Heavy)
        {
            var mesh = new MeshData(populatedPreview ? "BladeWorkbench_Populated" : "BladeWorkbench");

            float w = RackSpecs.WorkbenchWidth;             // 1.46
            float d = RackSpecs.WorkbenchDepth;             // 0.98
            float h = RackSpecs.WorkbenchHeight;            // 0.44
            float backH = 0.135f;
            float hw = w * 0.5f;                            // 0.73
            float hd = d * 0.5f;                            // 0.49

            // ------------------------------------------------------------------
            // 1. Floor-Aware Heavy Steel Legs, Seating Collars & Elevated Shelf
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

                    AddChamferedBox(mesh, MaterialRole.StationSlate,
                        new Vec3(lx, (0.020f + topBottomY) * 0.5f, lz),
                        new Vec3(legW, topBottomY - 0.020f, legW), 0.006f);
                    AddChamferedBox(mesh, MaterialRole.DarkMetal,
                        new Vec3(lx, 0.011f, lz), new Vec3(0.094f, 0.022f, 0.094f), 0.004f);

                    float collarH = 0.028f;
                    float collarY = RackSpecs.SubfloorHeight + collarH * 0.5f; // 0.159
                    AddChamferedBox(mesh, MaterialRole.DarkMetal,
                        new Vec3(lx, collarY, lz), new Vec3(0.096f, collarH, 0.096f), 0.005f);
                    AddHexBolt(mesh, MaterialRole.BrushedMetal,
                        new Vec3(lx, collarY, lz + sz * 0.0478f), Axis3.Z, sz, 0.0065f, 0.005f);
                    AddHexBolt(mesh, MaterialRole.BrushedMetal,
                        new Vec3(lx + sx * 0.0478f, collarY, lz), Axis3.X, sx, 0.0065f, 0.005f);

                    float tieY = topBottomY - 0.010f;
                    AddChamferedBox(mesh, MaterialRole.DarkMetal,
                        new Vec3(lx, tieY, lz), new Vec3(0.088f, 0.064f, 0.088f), 0.005f);
                    AddHexBolt(mesh, MaterialRole.BrushedMetal,
                        new Vec3(lx, tieY - 0.014f, lz + sz * 0.0438f), Axis3.Z, sz, 0.0065f, 0.005f);
                    AddHexBolt(mesh, MaterialRole.BrushedMetal,
                        new Vec3(lx + sx * 0.0438f, tieY - 0.014f, lz), Axis3.X, sx, 0.0065f, 0.005f);
                }

                AddChamferedBox(mesh, MaterialRole.StationSlate,
                    new Vec3(sx * legX, 0.200f, 0f), new Vec3(0.040f, 0.034f, legZ * 2f - legW + 0.012f), 0.004f);
            }

            AddChamferedBox(mesh, MaterialRole.StationSlate,
                new Vec3(0f, 0.200f, legZ), new Vec3(legX * 2f - legW + 0.012f, 0.034f, 0.040f), 0.004f);
            AddChamferedBox(mesh, MaterialRole.StationSlate,
                new Vec3(0f, 0.200f, -legZ), new Vec3(legX * 2f - legW + 0.012f, 0.034f, 0.040f), 0.004f);
            AddChamferedBox(mesh, MaterialRole.StationHull,
                new Vec3(0f, 0.214f, 0f), new Vec3(w - 0.14f, 0.022f, d - 0.14f), 0.004f);

            // ------------------------------------------------------------------
            // 2. Twin Flush Under-Desk Precision Parts Drawers (Anchored 2mm into worktop, strictly clear of right leg!)
            // ------------------------------------------------------------------
            float drawerY = topBottomY - 0.051f; // 0.341 -> 0.288..0.394 (2mm embedded into worktop underside!)
            float drawerFrontZ = -0.430f;        // [-0.442 .. -0.418], embedded 2mm into drawer box front (-0.420)!
            float[] drawerXs = { 0.020f, 0.416f }; // right drawer max X = +0.604 (24mm clear of +0.628 right tie-plate!)
            for (int i = 0; i < drawerXs.Length; i++)
            {
                float dx = drawerXs[i];
                AddChamferedBox(mesh, MaterialRole.StationSlate,
                    new Vec3(dx, drawerY, -0.028f), new Vec3(0.376f, 0.106f, 0.784f), 0.005f);
                AddChamferedBox(mesh, MaterialRole.PaintableHull,
                    new Vec3(dx, drawerY, drawerFrontZ), new Vec3(0.352f, 0.086f, 0.024f), 0.004f);
                AddPullHandle(mesh, MaterialRole.BrushedMetal,
                    new Vec3(dx, drawerY, drawerFrontZ - 0.011f), 0.13f, 0.024f, 0.011f, false, RackSpecs.FrontSign);
            }

            // ------------------------------------------------------------------
            // 3. Heavy Matte StationHull Worktop + Left Precision Blade ESD Cradle
            // ------------------------------------------------------------------
            float topCenterY = h - tableThick * 0.5f;
            AddChamferedBox(mesh, MaterialRole.StationHull,
                new Vec3(0f, topCenterY, 0f), new Vec3(w, tableThick, d), 0.008f);

            // Distinctive AccentBlue industrial front bumper strip marking the Blade Assembly Station!
            float bxCenter = RackSpecs.BladeWorkbenchCradleCenterX; // -0.44
            float bzCenter = RackSpecs.BladeWorkbenchCradleCenterZ; // -0.015
            AddChamferedBox(mesh, MaterialRole.AccentBlue,
                new Vec3(bxCenter, topCenterY, -hd - 0.002f), new Vec3(0.46f, 0.022f, 0.014f), 0.004f);

            // Dark Rubber ESD Anti-Static Blade Cradle Mat (top = h + 0.008 = 0.448 -> exact flush seat for open-lid blade tray!)
            AddChamferedBox(mesh, MaterialRole.RubberMat,
                new Vec3(bxCenter, h + 0.0035f, bzCenter),
                new Vec3(0.44f, 0.009f, RackSpecs.BladeDepth + 0.05f), 0.002f);

            // Precision Blade Guide Rails + AccentBlue Quick-Cam Retention Clamps
            float clampHalfW = RackSpecs.BladeWidth * 0.5f + 0.014f; // 0.177
            float railLen = RackSpecs.BladeDepth - 0.04f;            // 0.730
            for (int sx = -1; sx <= 1; sx += 2)
            {
                AddChamferedBox(mesh, MaterialRole.BrushedMetal,
                    new Vec3(bxCenter + sx * clampHalfW, h + 0.015f, bzCenter),
                    new Vec3(0.020f, 0.022f, railLen), 0.003f);
                AddChamferedBox(mesh, MaterialRole.AccentBlue,
                    new Vec3(bxCenter + sx * (clampHalfW + 0.011f), h + 0.019f, bzCenter - 0.24f),
                    new Vec3(0.022f, 0.020f, 0.048f), 0.004f);
                AddChamferedBox(mesh, MaterialRole.AccentBlue,
                    new Vec3(bxCenter + sx * (clampHalfW + 0.011f), h + 0.019f, bzCenter + 0.24f),
                    new Vec3(0.022f, 0.020f, 0.048f), 0.004f);
            }

            // Rear mechanical blade alignment bumper block (rubber pad at +0.378 -> 2mm clear of seated blade rear connector +0.376!)
            float stopZ = bzCenter + RackSpecs.BladeDepth * 0.5f + 0.026f; // +0.396
            AddChamferedBox(mesh, MaterialRole.DarkMetal,
                new Vec3(bxCenter, h + 0.022f, stopZ), new Vec3(0.32f, 0.044f, 0.028f), 0.004f);
            AddChamferedBox(mesh, MaterialRole.RubberMat,
                new Vec3(bxCenter, h + 0.022f, stopZ - 0.015f), new Vec3(0.22f, 0.024f, 0.006f), 0.002f);

            // ------------------------------------------------------------------
            // 4. Right-Side 19-Slot Typed ESD Blade Component Organizer Tray
            //    Top-Left: 2x CPU | Top-Right: 1x GPU | Middle + Front: 2x8 RAM (16 total)
            // ------------------------------------------------------------------
            float trayX = RackSpecs.BladeWorkbenchTrayCenterX; // +0.24
            float trayZ = RackSpecs.BladeWorkbenchTrayCenterZ; // -0.010
            float trayW = RackSpecs.BladeWorkbenchTrayWidth;   // 0.86
            float trayD = RackSpecs.BladeWorkbenchTrayDepth;   // 0.84
            float trayRimH = 0.032f;
            float trayRimThick = 0.016f;
            float innerW = trayW - trayRimThick * 2f;          // 0.828
            float innerD = trayD - trayRimThick * 2f;          // 0.808

            // Solid tray floor tucked inside single-piece mitered rim frame (zero corner V-grooves!)
            AddBox(mesh, MaterialRole.StationSlate,
                new Vec3(trayX, h + 0.008f, trayZ), new Vec3(innerW + 0.004f, 0.016f, innerD + 0.004f));

            AddHollowFrameY(mesh, MaterialRole.StationSlate,
                outerMinX: trayX - trayW * 0.5f,          outerMaxX: trayX + trayW * 0.5f,
                outerMinZ: trayZ - trayD * 0.5f,          outerMaxZ: trayZ + trayD * 0.5f,
                innerMinX: trayX - innerW * 0.5f,         innerMaxX: trayX + innerW * 0.5f,
                innerMinZ: trayZ - innerD * 0.5f,         innerMaxZ: trayZ + innerD * 0.5f,
                yBot: h,                                  yTop: h + trayRimH);

            // Two horizontal DarkMetal zone divider ribs embedded 2mm into inner tray walls
            float[] horizDivZs = { 0.036f, -0.180f };
            for (int i = 0; i < horizDivZs.Length; i++)
            {
                AddChamferedBox(mesh, MaterialRole.DarkMetal,
                    new Vec3(trayX, h + 0.023f, horizDivZs[i]), new Vec3(innerW + 0.004f, 0.014f, 0.016f), 0.0025f);
            }
            // Vertical divider rib in Top Zone anchored cleanly into Divider 1 (+0.036) and rear tray wall (+0.398)!
            AddChamferedBox(mesh, MaterialRole.DarkMetal,
                new Vec3(0.340f, h + 0.023f, 0.217f), new Vec3(0.016f, 0.014f, 0.362f), 0.0025f);

            // Symmetric ESD rubber liner mats (top = WorkbenchTrayMatTopY = h + 0.0185, cleanly inside dividers!)
            float matCenterY = RackSpecs.WorkbenchTrayMatTopY - 0.0015f;
            float matTopY = RackSpecs.WorkbenchTrayMatTopY;
            AddBox(mesh, MaterialRole.RubberMat, new Vec3(0.079f, matCenterY, 0.219f), new Vec3(0.494f, 0.003f, 0.340f)); // CPU mat
            AddBox(mesh, MaterialRole.RubberMat, new Vec3(0.501f, matCenterY, 0.219f), new Vec3(0.294f, 0.003f, 0.340f)); // GPU mat
            AddBox(mesh, MaterialRole.RubberMat, new Vec3(trayX, matCenterY, RackSpecs.BladeWbRamRowAZ), new Vec3(innerW - 0.012f, 0.003f, 0.192f));
            AddBox(mesh, MaterialRole.RubberMat, new Vec3(trayX, matCenterY, RackSpecs.BladeWbRamRowBZ), new Vec3(innerW - 0.012f, 0.003f, 0.200f));

            // Slots 0..1: 2x Machined LGA CPU Pads (134mm tray cleanly holds all 4 corner alignment pins!)
            for (int c = 0; c < RackSpecs.BladeWorkbenchCpuCount; c++)
            {
                Vec3 cp = RackSpecs.GetBladeWorkbenchCpuSlotPos(c);
                AddChamferedBox(mesh, MaterialRole.DarkMetal,
                    new Vec3(cp.X, matTopY + 0.003f, cp.Z), new Vec3(0.134f, 0.008f, 0.134f), 0.002f);
                AddBox(mesh, MaterialRole.RecessedDark,
                    new Vec3(cp.X, matTopY + 0.0075f, cp.Z), new Vec3(0.106f, 0.002f, 0.106f));
                for (int sx = -1; sx <= 1; sx += 2)
                {
                    for (int sz = -1; sz <= 1; sz += 2)
                    {
                        MaterialRole cornerMat = (sx == -1 && sz == -1) ? MaterialRole.AccentBlue : MaterialRole.BrushedMetal;
                        AddBox(mesh, cornerMat,
                            new Vec3(cp.X + sx * 0.0605f, matTopY + 0.010f, cp.Z + sz * 0.0605f),
                            new Vec3(0.008f, 0.010f, 0.008f));
                    }
                }
                if (populatedPreview)
                    mesh.Append(ComponentItemsModel.BuildCpu(true, 3), cp);
            }

            // Slot 2: 1x Machined PCIe GPU Staging Cradle (ends at gp.Z + 0.050 -> 4mm clear of rear PCB hook!)
            Vec3 gp = RackSpecs.GetBladeWorkbenchGpuSlotPos();
            float railX = gp.X - 0.015f;
            AddChamferedBox(mesh, MaterialRole.DarkChassis,
                new Vec3(railX, matTopY + 0.005f, gp.Z - 0.025f), new Vec3(0.018f, 0.012f, 0.150f), 0.002f);
            AddBox(mesh, MaterialRole.RecessedDark,
                new Vec3(railX, matTopY + 0.0115f, gp.Z - 0.025f), new Vec3(0.006f, 0.003f, 0.140f));
            AddBox(mesh, MaterialRole.CopperAccent,
                new Vec3(gp.X, matTopY + 0.0045f, gp.Z - 0.166f), new Vec3(0.032f, 0.009f, 0.006f));
            if (populatedPreview)
                mesh.Append(ComponentItemsModel.BuildGpuCard(3), gp);

            // Slots 3..18: 16x Machined ECC RAM DIMM Staging Channels (2 rows x 8 cols, 90mm pitch!)
            for (int r = 0; r < RackSpecs.BladeWorkbenchRamCount; r++)
            {
                Vec3 rp = RackSpecs.GetBladeWorkbenchRamSlotPos(r);
                AddChamferedBox(mesh, MaterialRole.DarkChassis,
                    new Vec3(rp.X, matTopY + 0.004f, rp.Z), new Vec3(0.016f, 0.010f, 0.184f), 0.0018f);
                AddBox(mesh, MaterialRole.RecessedDark,
                    new Vec3(rp.X, matTopY + 0.0090f, rp.Z), new Vec3(0.006f, 0.003f, 0.176f));
                AddBox(mesh, MaterialRole.BrushedMetal,
                    new Vec3(rp.X, matTopY + 0.0065f, rp.Z - 0.095f), new Vec3(0.014f, 0.013f, 0.007f));
                AddBox(mesh, MaterialRole.BrushedMetal,
                    new Vec3(rp.X, matTopY + 0.0065f, rp.Z + 0.095f), new Vec3(0.014f, 0.013f, 0.007f));
                if (populatedPreview)
                    mesh.Append(ComponentItemsModel.BuildRamStick(3), rp);
            }

            if (populatedPreview)
            {
                // Preview open-lid blade seated flat in the left ESD cradle (center Y = h + 0.007 + BladeHeight * 0.5)
                float bladeMountY = h + 0.007f + RackSpecs.BladeHeight * 0.5f;
                float bladeFrontZ = bzCenter - RackSpecs.BladeDepth * 0.5f;
                mesh.Append(ComputeBladeModel.Build(previewBlade, openLid: true, populatedHardware: true, previewTier: 3),
                    new Vec3(bxCenter, bladeMountY, bladeFrontZ));
            }

            // ------------------------------------------------------------------
            // 5. Rear Precision Backsplash + Paintable Cap + AccentBlue Blade-Station Stripe + Labeller
            // ------------------------------------------------------------------
            float backZ = hd - 0.036f;
            float backTopY = h + backH;
            float postH = backH - 0.032f;

            for (int sx = -1; sx <= 1; sx += 2)
            {
                float px = sx * (hw - 0.058f);
                AddChamferedBox(mesh, MaterialRole.StationSlate,
                    new Vec3(px, h + postH * 0.5f, backZ), new Vec3(0.068f, postH, 0.056f), 0.005f);
                AddHexBolt(mesh, MaterialRole.BrushedMetal,
                    new Vec3(px, h + postH * 0.5f, backZ + 0.0278f), Axis3.Z, 1f, 0.007f, 0.005f);
            }

            float panelBotY = h - 0.002f;
            float panelTopY = backTopY - 0.035f;
            AddChamferedBox(mesh, MaterialRole.StationHull,
                new Vec3(0f, (panelBotY + panelTopY) * 0.5f, backZ + 0.008f),
                new Vec3(w - 0.116f, panelTopY - panelBotY, 0.020f), 0.004f);

            // Distinctive AccentBlue precision trim strip across the backsplash face (distinguishes from standard bench!)
            AddChamferedBox(mesh, MaterialRole.AccentBlue,
                new Vec3(bxCenter, h + postH * 0.52f, backZ - 0.004f), new Vec3(0.42f, 0.018f, 0.008f), 0.002f);

            float capY = backTopY - 0.019f;
            AddChamferedBox(mesh, MaterialRole.PaintableHull,
                new Vec3(0f, capY, backZ - 0.004f), new Vec3(w - 0.02f, 0.038f, 0.072f), 0.006f);

            // Live Stationeers Labeller nameplate (26mm fits inside cap flat face; front stays exact backZ - 0.0445!)
            AddBox(mesh, MaterialRole.StationSlate,
                new Vec3(trayX, capY, backZ - 0.0405f), new Vec3(0.44f, 0.026f, 0.005f));
            AddBox(mesh, MaterialRole.LabelPlate,
                new Vec3(trayX, capY, backZ - 0.0435f), new Vec3(0.40f, 0.022f, 0.002f));

            return mesh;
        }
    }
}
