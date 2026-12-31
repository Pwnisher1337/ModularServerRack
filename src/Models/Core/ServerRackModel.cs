using ProcMeshKit;
using static ProcMeshKit.IndustrialPrimitives;

namespace ModularServerRack.Models
{
    /// <summary>
    /// 12U Full Server Rack (1.852m tall, 2x2 SmallGrid footprint).
    /// Chunky 45° chamfered Stationeers industrial frame, flush solid side armor panels,
    /// seam-straddling bolted corner tie-plates, chunky U-rails with 2U slide channels &amp; recessed index notches,
    /// rear vertical power/data backplane spine, and Station-Battery-matched floor base.
    /// </summary>
    public static class ServerRackModel
    {
        public static MeshData Build()
        {
            var mesh = new MeshData("ServerRack12U");

            float w = RackSpecs.RackWidth;   // 0.98
            float d = RackSpecs.RackDepth;   // 0.98
            float h = RackSpecs.RackHeight;  // 1.852
            float hw = w * 0.5f;             // 0.49
            float hd = d * 0.5f;             // 0.49
            float post = RackSpecs.PostWidth;// 0.098
            float chFrame = 0.008f;

            // ------------------------------------------------------------------
            // 1. Station-Battery-Style Floor-Aware Base Pedestal (Y = 0 .. 0.185)
            //    Dark StationSlate (#464646) frame deck; only the Top Header Cap takes Spray Can paint!
            // ------------------------------------------------------------------
            float deckTopY = RackSpecs.BaseDeckTopY;        // 0.185
            AddStationeersFloorBase(
                mesh, Vec3.Zero, w, d, 0.98f, 0.98f,
                RackSpecs.SubfloorHeight, RackSpecs.BaseCollarTopY, deckTopY,
                addFrontVent: false, frontSign: RackSpecs.FrontSign, addCornerBolts: false,
                deckRole: MaterialRole.StationSlate);

            AddRearTerminalBulkheadsAndPortPlates(mesh, hd);

            // ------------------------------------------------------------------
            // 2. Top Industrial Header Cap + True Recessed Status Fascia
            //    Compact 104mm cap (Y = 1.748..1.852) clearing 1.870m Stationeers ceilings with an 18mm gap!
            //    Sized to outerW = 0.748m (+-0.374m) so it stays 14mm clear of the +-0.388m top corner tie-plates.
            // ------------------------------------------------------------------
            float capH = RackSpecs.TopCapHeight; // 0.104
            float capY = h - capH * 0.5f;        // 1.800
            AddChamferedBox(mesh, MaterialRole.PaintableHull,
                new Vec3(0f, capY, 0f), new Vec3(w, capH, d), 0.010f);

            // True physical walled recessed fascia aperture + rear mounting adapter anchoring 3mm into the top cap (0mm air gap!)
            float fasciaY = capY - 0.002f;
            AddBox(mesh, MaterialRole.DarkChassis,
                new Vec3(0f, fasciaY, -hd), new Vec3(0.742f, 0.066f, 0.006f));
            AddRecessedAperture(
                mesh, MaterialRole.DarkChassis, MaterialRole.RecessedDark,
                new Vec3(0f, fasciaY, -hd - 0.006f),
                outerW: 0.748f, outerH: 0.072f,
                rimThick: 0.010f, protrusion: 0.008f, cavityDepth: 0.005f,
                frontSign: RackSpecs.FrontSign);

            // Anodized silver-putty Labeller nameplate backing + sleek Stationeers burnt-orange underline bar
            // (front surface at Z = -hd - 0.010; DiegeticLabelKit renders crisp jet-black ink at Z = -hd - 0.011!)
            AddChamferedBox(mesh, MaterialRole.LabelPlate,
                new Vec3(-0.175f, fasciaY + 0.005f, -hd - 0.0075f), new Vec3(0.30f, 0.030f, 0.005f), 0.0015f);
            AddBox(mesh, MaterialRole.AccentOrange,
                new Vec3(-0.175f, fasciaY - 0.016f, -hd - 0.0080f), new Vec3(0.30f, 0.0065f, 0.006f));

            // 3 Smooth Industrial Pilot Lamps (Door-LED style: single beveled bezel + continuous smooth domed lens!)
            //   - Cyan  (left):   Busy / Active Workload
            //   - Amber (middle): Thermal Warning
            //   - Red   (right):  Error / Fault
            // Each role auto-splits into its own submesh channel in MsrDynamicLedGroup for independent Phase 2 logic!
            // Leaves X = +0.295 clear for the cloned horizontal vanilla SwitchOnOff rocker.
            AddPilotLamp(mesh, MaterialRole.BrushedMetal, MaterialRole.LedCyan,  new Vec3(0.062f, fasciaY, -hd - 0.0050f), 0.0115f, RackSpecs.FrontSign, 16);
            AddPilotLamp(mesh, MaterialRole.BrushedMetal, MaterialRole.LedAmber, new Vec3(0.112f, fasciaY, -hd - 0.0050f), 0.0115f, RackSpecs.FrontSign, 16);
            AddPilotLamp(mesh, MaterialRole.BrushedMetal, MaterialRole.LedRed,   new Vec3(0.162f, fasciaY, -hd - 0.0050f), 0.0115f, RackSpecs.FrontSign, 16);

            // ------------------------------------------------------------------
            // 3. Four Chunky 45° Chamfered Corner Structural Columns
            // ------------------------------------------------------------------
            float colBottom = deckTopY;                 // 0.185
            float colTop = h - capH;                    // 1.748
            float colH = colTop - colBottom;            // 1.563
            float colMidY = (colBottom + colTop) * 0.5f;

            for (int sx = -1; sx <= 1; sx += 2)
            {
                for (int sz = -1; sz <= 1; sz += 2)
                {
                    float px = sx * (hw - post * 0.5f);
                    float pz = sz * (hd - post * 0.5f);
                    // Main structural post (dark Station Battery slate frame; only Top Header Cap is paintable!)
                    AddChamferedBox(mesh, MaterialRole.StationSlate,
                        new Vec3(px, colMidY, pz), new Vec3(post, colH + 0.012f, post), chFrame);

                    // True load-bearing corner tie-plates straddling the exact Top Cap (colTop) and Base Deck (colBottom) seams
                    // Compact 88mm height keeps bottom tie-plate safely 6mm above 0.145m floor grating!
                    float brW = post + 0.008f;
                    float brH = 0.088f;
                    AddChamferedBox(mesh, MaterialRole.DarkChassis,
                        new Vec3(px, colBottom + 0.010f, pz), new Vec3(brW, brH, brW), 0.004f);
                    AddChamferedBox(mesh, MaterialRole.DarkChassis,
                        new Vec3(px, colTop - 0.010f, pz), new Vec3(brW, brH, brW), 0.004f);

                    if (sz < 0)
                    {
                        // Embedded 0.2mm into tie-plate front face (-hd - 0.0040 -> -hd - 0.0038, zero air gap!)
                        float bz = -hd - 0.0038f;
                        AddHexBolt(mesh, MaterialRole.BrushedMetal, new Vec3(px, colBottom + 0.032f, bz), Axis3.Z, -1f, 0.0062f, 0.005f);
                        AddHexBolt(mesh, MaterialRole.BrushedMetal, new Vec3(px, colBottom - 0.014f, bz), Axis3.Z, -1f, 0.0062f, 0.005f);
                        AddHexBolt(mesh, MaterialRole.BrushedMetal, new Vec3(px, colTop - 0.032f, bz), Axis3.Z, -1f, 0.0062f, 0.005f);
                        AddHexBolt(mesh, MaterialRole.BrushedMetal, new Vec3(px, colTop + 0.014f, bz), Axis3.Z, -1f, 0.0062f, 0.005f);
                    }
                    // Matching side bolts embedded 0.2mm into tie-plate side faces
                    float bx = sx * (hw + 0.0038f);
                    AddHexBolt(mesh, MaterialRole.BrushedMetal, new Vec3(bx, colBottom + 0.032f, pz), Axis3.X, sx, 0.0062f, 0.005f);
                    AddHexBolt(mesh, MaterialRole.BrushedMetal, new Vec3(bx, colBottom - 0.014f, pz), Axis3.X, sx, 0.0062f, 0.005f);
                    AddHexBolt(mesh, MaterialRole.BrushedMetal, new Vec3(bx, colTop - 0.032f, pz), Axis3.X, sx, 0.0062f, 0.005f);
                    AddHexBolt(mesh, MaterialRole.BrushedMetal, new Vec3(bx, colTop + 0.014f, pz), Axis3.X, sx, 0.0062f, 0.005f);
                }
            }

            // ------------------------------------------------------------------
            // 4. Clean Recessed Solid Side Armor Panels (outer face at +-0.479, strictly inside deck/cap/post chamfers!)
            // ------------------------------------------------------------------
            float sideSpanZ = d - post * 2f;
            float sidePanelThick = 0.024f;
            for (int sx = -1; sx <= 1; sx += 2)
            {
                float panelX = sx * (hw - sidePanelThick * 0.5f - 0.011f); // outer |X| = 0.479 < 0.480 flat deck/cap/post bevel!
                AddChamferedBox(mesh, MaterialRole.StationHull,
                    new Vec3(panelX, colMidY, 0f), new Vec3(sidePanelThick, colH + 0.006f, sideSpanZ + 0.010f), 0.003f);
            }

            // ------------------------------------------------------------------
            // 5. Internal U-Rails (Anchored 3mm into base deck & top cap, embedded solidly into all 4 corner posts!)
            //    Front face sits dead-flush at ServerFrontFaceZ + ServerEarFrontOffsetZ + ServerEarDepth (-0.4210m),
            //    so every mounted server's 10mm mounting ear (-0.4310..-0.4210m) bolts cleanly ONTO the U-rail with
            //    0.0mm interpenetration and 0.0mm air gap, while rail rear (-0.3930m) stays inside the corner post (-0.3920m)!
            // ------------------------------------------------------------------
            float railThickX = 0.044f; // inner 0.354 (exact RailOpeningWidth/2) .. outer 0.398 (embeds 6mm into corner posts!)
            float railDepthZ = 0.028f; // -0.4210 .. -0.3930 (1mm strictly inside front corner post rear -0.3920!)
            float railCenterX = RackSpecs.RailOpeningWidth * 0.5f + railThickX * 0.5f; // 0.376
            float railFrontFaceZ = RackSpecs.ServerFrontFaceZ + RackSpecs.ServerEarFrontOffsetZ + RackSpecs.ServerEarDepth; // -0.4210
            float frontRailZ = railFrontFaceZ + railDepthZ * 0.5f;                      // -0.4070
            float rearRailZ = RackSpecs.BackplaneFrontZ - 0.029f;                       // +0.391 (+0.376..+0.406, embeds into rear post!)

            for (int sx = -1; sx <= 1; sx += 2)
            {
                // Single unified chunky chamfered front (BrushedMetal) & rear (DarkMetal) vertical rails (floor-to-ceiling anchor!)
                AddChamferedBox(mesh, MaterialRole.BrushedMetal,
                    new Vec3(sx * railCenterX, colMidY, frontRailZ), new Vec3(railThickX, colH + 0.006f, railDepthZ), 0.003f);
                AddChamferedBox(mesh, MaterialRole.DarkMetal,
                    new Vec3(sx * railCenterX, colMidY, rearRailZ), new Vec3(railThickX, colH + 0.006f, railDepthZ), 0.004f);

                // Chunky chamfered 22mm-tall horizontal C-channel slide brackets every 2U (heavy-duty Stationeers scale!)
                float spanZ = rearRailZ - frontRailZ;
                for (int u = 0; u < RackSpecs.TotalUnits; u += 2)
                {
                    float guideY = RackSpecs.RailBottomY + u * RackSpecs.UnitPitch + 0.012f;
                    AddChamferedBox(mesh, MaterialRole.DarkChassis,
                        new Vec3(sx * (railCenterX - 0.006f), guideY, (frontRailZ + rearRailZ) * 0.5f),
                        new Vec3(0.028f, 0.022f, spanZ), 0.004f);
                }

                // Low-profile 2U mounting index notches seated cleanly on the front rail face (-0.4210),
                // staying 8.8mm behind mounted server ear fronts (-0.4310) while remaining crisp on empty rack bays!
                for (int u = 0; u < RackSpecs.TotalUnits; u += 2)
                {
                    float cy = RackSpecs.GetUnitCenterY(u, 2);
                    AddBox(mesh, MaterialRole.DarkChassis,
                        new Vec3(sx * (railCenterX - 0.006f), cy, railFrontFaceZ - 0.0002f),
                        new Vec3(0.022f, 0.016f, 0.0008f));
                    AddBox(mesh, MaterialRole.RecessedDark,
                        new Vec3(sx * (railCenterX - 0.006f), cy, railFrontFaceZ - 0.0009f),
                        new Vec3(0.014f, 0.008f, 0.0006f));
                }
            }

            // ------------------------------------------------------------------
            // 6. Rear Vertical Power/Data Backplane Spine + Blind-Mate Docks
            //    Socket contact front sits at Z = +0.4160, kissing every mounted server's rear dock
            //    (ServerFrontFaceZ -0.432 + depth 0.830 + dock 0.018 = +0.4160) with 0.0mm overlap!
            // ------------------------------------------------------------------
            float bpZ = RackSpecs.BackplaneFrontZ + 0.026f; // +0.446 (rear face +0.461, clear of +0.464 crossbeam!)
            AddChamferedBox(mesh, MaterialRole.DarkChassis,
                new Vec3(0f, colMidY, bpZ), new Vec3(0.26f, colH - 0.03f, 0.030f), 0.004f);

            // Twin vertical heavy Copper Power Busbars running down the backplane
            AddChamferedBox(mesh, MaterialRole.CopperAccent,
                new Vec3(-0.072f, colMidY, bpZ - 0.016f), new Vec3(0.020f, colH - 0.08f, 0.008f), 0.002f);
            AddChamferedBox(mesh, MaterialRole.CopperAccent,
                new Vec3(-0.036f, colMidY, bpZ - 0.016f), new Vec3(0.020f, colH - 0.08f, 0.008f), 0.002f);

            // Vertical high-speed data trunk busbar (PCB green + gold pins)
            AddChamferedBox(mesh, MaterialRole.PcbGreen,
                new Vec3(0.056f, colMidY, bpZ - 0.0155f), new Vec3(0.048f, colH - 0.08f, 0.007f), 0.002f);

            // 12 individual blind-mate docking sockets (1 per U; contact face at bpZ - 0.030 = +0.4160!)
            for (int u = 0; u < RackSpecs.TotalUnits; u++)
            {
                float cy = RackSpecs.GetUnitCenterY(u, 1);
                AddChamferedBox(mesh, MaterialRole.DarkMetal,
                    new Vec3(0f, cy, bpZ - 0.021f), new Vec3(0.18f, 0.032f, 0.014f), 0.003f);
                AddBox(mesh, MaterialRole.GoldContact,
                    new Vec3(0.045f, cy, bpZ - 0.0285f), new Vec3(0.055f, 0.012f, 0.003f));
                AddBox(mesh, MaterialRole.AccentOrange,
                    new Vec3(-0.052f, cy, bpZ - 0.0285f), new Vec3(0.042f, 0.014f, 0.003f));
            }

            // ------------------------------------------------------------------
            // 7. Clean Open Rear Structural Frame (backplane spine braced top & bottom)
            // ------------------------------------------------------------------
            float rearZ = hd - 0.014f;
            float[] rearCrossYs = { colBottom + 0.035f, colTop - 0.035f };
            float braceLenZ = rearZ - bpZ;
            for (int i = 0; i < rearCrossYs.Length; i++)
            {
                AddChamferedBox(mesh, MaterialRole.DarkChassis,
                    new Vec3(0f, rearCrossYs[i], rearZ), new Vec3(w - post * 2f + 0.01f, 0.046f, 0.024f), 0.004f);
                if (braceLenZ > 0.02f)
                {
                    for (int sx = -1; sx <= 1; sx += 2)
                    {
                        AddChamferedBox(mesh, MaterialRole.DarkMetal,
                            new Vec3(sx * 0.11f, rearCrossYs[i], bpZ + braceLenZ * 0.5f),
                            new Vec3(0.028f, 0.032f, braceLenZ), 0.003f);
                    }
                }
            }

            return mesh;
        }

        /// <summary>
        /// BuildState 0 (Unfinished Construction Frame): bare steel skeleton resting on the floor-aware
        /// pedestal with rear terminal bulkheads, 4 corner structural posts, internal U-rails, and an
        /// open perimeter top beam ring — awaiting Iron Sheets cladding to complete the enclosure.
        /// </summary>
        public static MeshData BuildSkeleton()
        {
            var mesh = new MeshData("ServerRack12U_Skeleton");

            float w = RackSpecs.RackWidth;   // 0.98
            float d = RackSpecs.RackDepth;   // 0.98
            float h = RackSpecs.RackHeight;  // 1.852
            float hw = w * 0.5f;             // 0.49
            float hd = d * 0.5f;             // 0.49
            float post = RackSpecs.PostWidth * 0.84f; // Slightly slimmer bare frame posts
            float deckTopY = RackSpecs.BaseDeckTopY;
            float beamY = h - 0.030f;                 // 1.822
            float beamH = 0.044f;
            float beamT = 0.044f;
            float beamBottomY = beamY - beamH * 0.5f; // 1.800
            float beamTopY = beamY + beamH * 0.5f;    // 1.844
            float colBottom = deckTopY - 0.002f;      // embeds 2mm into base deck!
            float colTop = beamTopY;                  // full-height corner posts -> top beams embed cleanly between posts!
            float colH = colTop - colBottom;
            float colMidY = (colBottom + colTop) * 0.5f;

            // Floor-aware base pedestal + rear terminal bulkheads (cables can be wired during framing!)
            AddStationeersFloorBase(
                mesh, Vec3.Zero, w, d, 0.98f, 0.98f,
                RackSpecs.SubfloorHeight, RackSpecs.BaseCollarTopY, deckTopY,
                addFrontVent: false, frontSign: RackSpecs.FrontSign,
                deckRole: MaterialRole.StationSlate);
            AddRearTerminalBulkheadsAndPortPlates(mesh, hd);

            // 4 bare full-height corner structural steel frame posts + grounded corner gussets (zero floating gaps!)
            for (int sx = -1; sx <= 1; sx += 2)
            {
                for (int sz = -1; sz <= 1; sz += 2)
                {
                    float px = sx * (hw - post * 0.5f);
                    float pz = sz * (hd - post * 0.5f);
                    AddChamferedBox(mesh, MaterialRole.DarkMetal,
                        new Vec3(px, colMidY, pz), new Vec3(post, colH, post), 0.006f);
                    AddChamferedBox(mesh, MaterialRole.StationHull,
                        new Vec3(px, deckTopY + 0.034f, pz), new Vec3(post + 0.008f, 0.072f, post + 0.008f), 0.004f);
                    AddChamferedBox(mesh, MaterialRole.StationHull,
                        new Vec3(px, beamBottomY - 0.028f, pz), new Vec3(post + 0.008f, 0.068f, post + 0.008f), 0.004f);
                }
            }

            // Open top perimeter beam ring recessed cleanly between the 4 corner posts (6mm embed, zero coplanar clash!)
            float topBeamSpanW = w - post * 2f + 0.012f;
            float topBeamSpanD = d - post * 2f + 0.012f;
            float topBeamOffset = hw - post * 0.5f; // centered dead-on corner post axis!
            AddChamferedBox(mesh, MaterialRole.DarkMetal,
                new Vec3(0f, beamY, -topBeamOffset), new Vec3(topBeamSpanW, beamH, beamT), 0.005f);
            AddChamferedBox(mesh, MaterialRole.DarkMetal,
                new Vec3(0f, beamY, +topBeamOffset), new Vec3(topBeamSpanW, beamH, beamT), 0.005f);
            AddChamferedBox(mesh, MaterialRole.DarkMetal,
                new Vec3(-topBeamOffset, beamY, 0f), new Vec3(beamT, beamH, topBeamSpanD), 0.005f);
            AddChamferedBox(mesh, MaterialRole.DarkMetal,
                new Vec3(+topBeamOffset, beamY, 0f), new Vec3(beamT, beamH, topBeamSpanD), 0.005f);

            // Mid-height side & rear bracing struts (6mm embedded into corner posts -> zero V-notch butt seams!)
            float midBraceY = (deckTopY + beamBottomY) * 0.5f;
            for (int sx = -1; sx <= 1; sx += 2)
            {
                AddChamferedBox(mesh, MaterialRole.DarkChassis,
                    new Vec3(sx * (hw - 0.022f), midBraceY, 0f), new Vec3(0.024f, 0.042f, d - post * 2f + 0.012f), 0.004f);
            }
            AddChamferedBox(mesh, MaterialRole.DarkChassis,
                new Vec3(0f, deckTopY + 0.035f, hd - 0.014f), new Vec3(w - post * 2f + 0.012f, 0.042f, 0.024f), 0.004f);
            AddChamferedBox(mesh, MaterialRole.DarkChassis,
                new Vec3(0f, midBraceY, hd - 0.014f), new Vec3(w - post * 2f + 0.012f, 0.042f, 0.024f), 0.004f);

            // Exposed bare brushed-metal vertical U-rails anchored into base deck, top beam, and front corner posts!
            float railThickX = 0.038f;
            float railDepthZ = 0.028f;
            float railCenterX = RackSpecs.RailOpeningWidth * 0.5f + railThickX * 0.5f; // 0.373 (outer 0.392)
            float railFrontFaceZ = RackSpecs.ServerFrontFaceZ + RackSpecs.ServerEarFrontOffsetZ + RackSpecs.ServerEarDepth; // -0.4210
            float frontRailZ = railFrontFaceZ + railDepthZ * 0.5f; // -0.4070 (-0.4210 .. -0.3930)
            float railBotY = deckTopY - 0.002f;
            float railTopY = beamY; // embeds solidly up into front top beam!
            float railH = railTopY - railBotY;
            float railMidY = (railBotY + railTopY) * 0.5f;
            float[] tabYs = { deckTopY + 0.036f, midBraceY, beamBottomY - 0.030f };
            for (int sx = -1; sx <= 1; sx += 2)
            {
                AddChamferedBox(mesh, MaterialRole.BrushedMetal,
                    new Vec3(sx * railCenterX, railMidY, frontRailZ), new Vec3(railThickX, railH, railDepthZ), 0.003f);
                // 3 horizontal steel mounting brackets bolting the U-rail (-0.421..-0.393) into the front corner post (-0.490..-0.408)
                for (int t = 0; t < tabYs.Length; t++)
                {
                    AddBox(mesh, MaterialRole.DarkChassis,
                        new Vec3(sx * 0.402f, tabYs[t], -0.414f), new Vec3(0.032f, 0.028f, 0.020f));
                }
            }

            return mesh;
        }

        private static void AddRearTerminalBulkheadsAndPortPlates(MeshData mesh, float hd)
        {
            // Rear subfloor port zone (X = -0.25 Power / +0.25 Data, Y = 0..0.125, Z = +0.450..+0.500)
            // is intentionally kept flush on the 0.90m subfloor vault wall so live-cropped Station Battery
            // Power Input (3D lightning bolt) and Data (3D logic icon) ports emerge with zero overlap/Z-fighting!

            // Above-floor anodized port legend plates centered on rear unified base deck (crisp AddBox saves 64 invisible chamfer tris!)
            float plateY = (RackSpecs.SubfloorHeight + RackSpecs.BaseDeckTopY) * 0.5f;
            float rearCollarZ = 0.98f * 0.5f + 0.0015f; // 0.4915 (sits flush on rear of 0.98m base deck)
            AddBox(mesh, MaterialRole.LabelPlate,
                new Vec3(-0.25f, plateY, rearCollarZ), new Vec3(0.110f, 0.022f, 0.004f));
            AddBox(mesh, MaterialRole.LabelPlate,
                new Vec3(0.25f, plateY, rearCollarZ), new Vec3(0.110f, 0.022f, 0.004f));
        }
    }
}
