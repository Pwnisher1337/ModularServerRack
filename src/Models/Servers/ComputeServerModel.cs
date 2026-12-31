using ProcMeshKit;
using static ProcMeshKit.IndustrialPrimitives;

namespace ModularServerRack.Models
{
    /// <summary>
    /// 2U Dual-Socket 4-GPU Compute Server — supports both Closed (Rack-Mounted) and Open-Lid (Workbench Assembly) builds.
    /// Bilateral enterprise motherboard layout with 14 physical hardware sockets:
    ///   - 2x CPU Sockets (Front Row, Left & Right)
    ///   - 8x RAM DIMM Slots (4 flanking each CPU at generous 38mm spacing)
    ///   - 4x Dual-Slot PCIe GPU Bays (Rear Row, Left & Right pairs at 96mm pitch, flanking dual center hot-swap PSUs)
    /// Local origin: Front faceplate at Z = 0 (facing -Z), chassis body extends +Z, vertically centered at Y = 0.
    /// </summary>
    public static class ComputeServerModel
    {
        public const float MotherboardY = -0.104f; // PCB center, just above the bottom steel pan

        // Seated part origins: each part sits at a slightly different depth in its socket
        private const float CpuSeatY = MotherboardY + 0.020f; // -0.084
        private const float RamSeatY = MotherboardY + 0.018f; // -0.086
        private const float GpuSeatY = MotherboardY + 0.016f; // -0.088

        // Shared local slot coordinates inside the 2U chassis (reused verbatim by Unity Slots!)
        public static readonly Vec3[] CpuSlotPositions =
        {
            new Vec3(-0.160f, CpuSeatY, 0.252f),
            new Vec3( 0.160f, CpuSeatY, 0.252f)
        };

        public static readonly Vec3[] RamSlotPositions =
        {
            // CPU 1 (Left) — 4 DIMMs (uniform 40mm pitch including the center gap between Bank 1 & Bank 2!)
            new Vec3(-0.300f, RamSeatY, 0.252f),
            new Vec3(-0.260f, RamSeatY, 0.252f),
            new Vec3(-0.060f, RamSeatY, 0.252f),
            new Vec3(-0.020f, RamSeatY, 0.252f),
            // CPU 2 (Right) — 4 DIMMs (exact mirror symmetry, uniform 40mm pitch across all 4 center DIMMs)
            new Vec3( 0.020f, RamSeatY, 0.252f),
            new Vec3( 0.060f, RamSeatY, 0.252f),
            new Vec3( 0.260f, RamSeatY, 0.252f),
            new Vec3( 0.300f, RamSeatY, 0.252f)
        };

        public static readonly Vec3[] GpuSlotPositions =
        {
            // Rear Left GPU Pair (96mm pitch)
            new Vec3(-0.278f, GpuSeatY, 0.600f),
            new Vec3(-0.182f, GpuSeatY, 0.600f),
            // Rear Right GPU Pair (96mm pitch, flanking dual center PSUs)
            new Vec3( 0.182f, GpuSeatY, 0.600f),
            new Vec3( 0.278f, GpuSeatY, 0.600f)
        };

        public static MeshData Build(bool openLid = false, bool populated = false)
        {
            string name = openLid
                ? (populated ? "ComputeServer2U_OpenPopulated" : "ComputeServer2U_OpenEmpty")
                : "ComputeServer2U";
            var mesh = new MeshData(name);

            float bodyW = RackSpecs.ServerBodyWidth;     // 0.696
            float earW = RackSpecs.ServerEarWidth;       // 0.772
            float h = RackSpecs.Unit2UHeight;            // 0.254
            float depth = RackSpecs.ComputeServerDepth;  // 0.830
            float wall = 0.012f;

            // ------------------------------------------------------------------
            // 1. Flush Machined 2U Front Bezel, Rack Ears & Pull Handles
            //    Built around a true 10mm-deep inward recess (Z = 0.000 .. +0.010)
            //    matching BladeChassis4U / CoreSwitch2U's sleek flush architecture.
            // ------------------------------------------------------------------
            float faceThick = 0.022f;

            // Brushed metal rack ears extending left & right to bolt onto U-rails (exact 772mm total width)
            float earSpanX = (earW - bodyW) * 0.5f + 0.010f; // 48mm total: 38mm exposed + 10mm tucked inside body
            for (int sx = -1; sx <= 1; sx += 2)
            {
                float earX = sx * (earW * 0.5f - earSpanX * 0.5f); // outer face at exact +-earW/2 = +-0.386m!
                AddChamferedBox(mesh, MaterialRole.BrushedMetal,
                    new Vec3(earX, 0f, RackSpecs.ServerEarCenterZ), new Vec3(earSpanX, h - 0.006f, RackSpecs.ServerEarDepth), 0.002f);

                // Mounting hex bolts top & bottom
                AddHexBolt(mesh, MaterialRole.DarkMetal, new Vec3(sx * (earW * 0.5f - 0.018f),  h * 0.32f, 0.001f), Axis3.Z, -1f, 0.006f, 0.005f);
                AddHexBolt(mesh, MaterialRole.DarkMetal, new Vec3(sx * (earW * 0.5f - 0.018f), -h * 0.32f, 0.001f), Axis3.Z, -1f, 0.006f, 0.005f);

                // Enterprise U-shaped steel rack pull handle on left & right bezel stiles
                AddPullHandle(mesh, MaterialRole.BrushedMetal,
                    new Vec3(sx * (bodyW * 0.5f - 0.022f), 0f, 0f),
                    h * 0.66f, 0.032f, 0.012f, true, RackSpecs.FrontSign);
            }

            // Single-piece watertight StationSlate flush bezel surround (32 tris, zero corner chamfer clashes!) + inset backing plate
            const float stileW = 0.042f; // Left & right bezel stiles framing cavity X in [-0.306 .. +0.306]
            float innerSpanW = bodyW - stileW * 2f; // 0.612m
            AddHollowFrameZ(mesh, MaterialRole.StationSlate,
                outerMinX: -bodyW * 0.5f,          outerMaxX: bodyW * 0.5f,
                outerMinY: -h * 0.5f,              outerMaxY: h * 0.5f,
                innerMinX: -innerSpanW * 0.5f,     innerMaxX: innerSpanW * 0.5f,
                innerMinY: -0.094f,                innerMaxY: 0.090f,
                zFront: 0f,                        zBack: 0.012f);
            AddBox(mesh, MaterialRole.StationSlate,
                new Vec3(0f, 0f, 0.016f), new Vec3(bodyW - 0.004f, h - 0.004f, 0.012f));

            // Top restrained PaintableHull accent rail + recessed LabelPlate (left) + Top-Right Status LEDs (matching Storage Server!)
            float topRailY = h * 0.5f - 0.017f; // +0.110
            AddChamferedBox(mesh, MaterialRole.PaintableHull,
                new Vec3(0f, topRailY, 0.0008f), new Vec3(bodyW - 0.070f, 0.022f, 0.0076f), 0.0025f);
            // Recessed anodized LabelPlate backing for "COMPUTE 2U" so black ink reads cleanly over ANY paint color
            AddBox(mesh, MaterialRole.LabelPlate,
                new Vec3(-0.220f, topRailY, -0.0035f), new Vec3(0.165f, 0.016f, 0.003f));

            // Top-right dark recessed status pill: brushed power button + 3 smooth domed Pilot Lamps (PWR / BUSY / WARN)
            AddBox(mesh, MaterialRole.DarkChassis,
                new Vec3(0.236f, topRailY, -0.0032f), new Vec3(0.136f, 0.018f, 0.0044f));
            AddChamferedBox(mesh, MaterialRole.BrushedMetal,
                new Vec3(0.188f, topRailY, -0.0056f), new Vec3(0.024f, 0.012f, 0.0058f), 0.0018f);
            AddPilotLamp(mesh, MaterialRole.DarkMetal, MaterialRole.LedGreen, new Vec3(0.234f, topRailY, -0.0056f), 0.0056f, RackSpecs.FrontSign, 12);
            AddPilotLamp(mesh, MaterialRole.DarkMetal, MaterialRole.LedCyan,  new Vec3(0.256f, topRailY, -0.0056f), 0.0056f, RackSpecs.FrontSign, 12);
            AddPilotLamp(mesh, MaterialRole.DarkMetal, MaterialRole.LedAmber, new Vec3(0.278f, topRailY, -0.0056f), 0.0056f, RackSpecs.FrontSign, 12);

            // Grounded DarkMetal lower bezel trim + single subtle enterprise pull-out orange asset tag (right)
            float botRailY = -h * 0.5f + 0.016f; // -0.111
            AddBox(mesh, MaterialRole.DarkMetal,
                new Vec3(0f, botRailY, 0.0008f), new Vec3(bodyW - 0.070f, 0.016f, 0.0056f));
            AddBox(mesh, MaterialRole.AccentOrange,
                new Vec3(0.236f, botRailY, -0.0024f), new Vec3(0.056f, 0.010f, 0.0042f));

            // ------------------------------------------------------------------
            // Flush Recessed Enterprise 2U Faceplate (Y = -0.002, H = 0.184m, Z = +0.001..+0.009):
            //   - Far Left: Twin Flush 2.5" OS/Hypervisor Boot NVMe Bays (RAID-1 mirror)
            //   - Center-Right: Twin Wide Dual-Socket Armored Horizontal Louver Intake Bays
            // ------------------------------------------------------------------
            float bandY = -0.002f;
            float cavH = 0.182f;

            // Deep dead-matte shadow cavity embedded 0.4mm into backing plate (0mm floating gap!)
            AddBox(mesh, MaterialRole.RecessedDark,
                new Vec3(0f, bandY, 0.0091f), new Vec3(innerSpanW - 0.004f, cavH - 0.004f, 0.0026f));

            // Structural vertical divider recessed 1mm behind Z=0 bezel frame (zero coplanar Z=0 T-junction!)
            const float bootDivX = -0.170f;
            AddBox(mesh, MaterialRole.StationSlate,
                new Vec3(bootDivX, bandY, 0.0058f), new Vec3(0.014f, cavH + 0.004f, 0.0096f));

            // Twin Flush Stacked 2.5" OS Boot NVMe Carriers (X = -0.241) + anchored horizontal shelf divider!
            float bootX = -0.241f;
            float bootW = 0.118f;
            float bootH = 0.076f;
            AddBox(mesh, MaterialRole.StationSlate,
                new Vec3(bootX, bandY, 0.0058f), new Vec3(0.138f, 0.010f, 0.0096f));

            for (int row = 0; row < 2; row++)
            {
                float by = bandY + (row == 0 ? 0.046f : -0.046f);
                AddChamferedBox(mesh, MaterialRole.DarkChassis,
                    new Vec3(bootX, by, 0.0048f), new Vec3(bootW, bootH, 0.0064f), 0.0022f);
                AddBox(mesh, MaterialRole.RecessedDark,
                    new Vec3(bootX + 0.007f, by + 0.014f, 0.0022f), new Vec3(0.078f, 0.014f, 0.0032f));
                // Sleek machined brushed-metal horizontal latch bar + compact dark left release button (AddBox saves 128 tris!)
                AddBox(mesh, MaterialRole.BrushedMetal,
                    new Vec3(bootX + 0.007f, by - 0.016f, 0.0014f), new Vec3(0.078f, 0.010f, 0.0042f));
                AddBox(mesh, MaterialRole.DarkMetal,
                    new Vec3(bootX - 0.044f, by, 0.0018f), new Vec3(0.012f, 0.054f, 0.0044f));
            }

            // Center-Right Twin Wide Dual-Socket Armored Horizontal Louver Intake Bays (symmetric 5mm reveals!)
            const float spineX = 0.070f;
            AddBox(mesh, MaterialRole.StationSlate,
                new Vec3(spineX, bandY, 0.0058f), new Vec3(0.022f, cavH + 0.004f, 0.0096f));
            AddBox(mesh, MaterialRole.BrushedMetal,
                new Vec3(spineX, bandY, 0.0005f), new Vec3(0.006f, cavH - 0.018f, 0.0024f));

            float[] bayXs = { -0.052f, 0.1935f };
            const float bayW = 0.212f;
            for (int b = 0; b < bayXs.Length; b++)
            {
                float bx = bayXs[b];
                AddBox(mesh, MaterialRole.DarkMetal,
                    new Vec3(bx, bandY, 0.0070f), new Vec3(0.012f, cavH - 0.010f, 0.0024f));

                // 5 bold flush horizontal armored louvers (AddBox saves 320 sub-5mm chamfer tris!)
                for (int l = -2; l <= 2; l++)
                {
                    AddBox(mesh, MaterialRole.StationHull,
                        new Vec3(bx, bandY + l * 0.031f, 0.0038f),
                        new Vec3(bayW, 0.0110f, 0.0048f));
                }
            }

            // ------------------------------------------------------------------
            // 2. Main Chassis Shell (Closed Matte StationHull vs Open-Lid Workbench Cavity!)
            // ------------------------------------------------------------------
            float bodyStartZ = faceThick;
            float bodyLen = depth - faceThick;
            float bodyMidZ = bodyStartZ + bodyLen * 0.5f;

            if (!openLid)
            {
                // Solid chamfered outer steel chassis matching the Rack/Workbench matte StationHull finish
                AddChamferedBox(mesh, MaterialRole.StationHull,
                    new Vec3(0f, 0f, bodyMidZ), new Vec3(bodyW, h - 0.006f, bodyLen), 0.006f);

                // Top removable service cover seam plate + flush machined steel quick-release thumb latches
                AddBox(mesh, MaterialRole.StationSlate,
                    new Vec3(0f, h * 0.5f - 0.004f, bodyMidZ + 0.02f), new Vec3(bodyW - 0.05f, 0.006f, bodyLen - 0.08f));
                for (int sx = -1; sx <= 1; sx += 2)
                {
                    AddBox(mesh, MaterialRole.BrushedMetal,
                        new Vec3(sx * 0.24f, h * 0.5f - 0.002f, bodyStartZ + 0.06f), new Vec3(0.044f, 0.004f, 0.026f));
                }
            }
            else
            {
                // Open-Top Chassis Shell (Bottom pan tucked strictly inside Left/Right/Rear walls -> zero coplanar side flicker!)
                float bottomY = -h * 0.5f + wall * 0.5f + 0.003f;
                AddChamferedBox(mesh, MaterialRole.DarkMetal,
                    new Vec3(0f, bottomY, bodyStartZ + (bodyLen - wall) * 0.5f),
                    new Vec3(bodyW - wall * 2f + 0.002f, wall, bodyLen - wall + 0.002f), 0.002f);

                // Left & Right side walls in matte StationHull (unbroken exterior matching closed chassis)
                for (int sx = -1; sx <= 1; sx += 2)
                {
                    AddChamferedBox(mesh, MaterialRole.StationHull,
                        new Vec3(sx * (bodyW * 0.5f - wall * 0.5f), 0f, bodyMidZ), new Vec3(wall, h - 0.006f, bodyLen), 0.003f);
                }
                // Rear exhaust bulkhead wall (tucked cleanly between left & right side walls)
                AddChamferedBox(mesh, MaterialRole.StationSlate,
                    new Vec3(0f, 0f, depth - wall * 0.5f), new Vec3(bodyW - wall * 2f + 0.002f, h - 0.006f, wall), 0.003f);

                // Internal Dual-Socket 4-GPU Motherboard + 4-Fan Wall + Dual Center PSUs
                BuildInternalMotherboard(mesh, populated);
            }

            // Side rack-slide guide rails along left & right exterior (outer |X| = 0.35325 < 0.3540 Rack opening!)
            for (int sx = -1; sx <= 1; sx += 2)
            {
                AddBox(mesh, MaterialRole.BrushedMetal,
                    new Vec3(sx * (bodyW * 0.5f + 0.0025f), 0f, bodyMidZ), new Vec3(0.0055f, 0.024f, bodyLen - 0.04f));
            }

            // ------------------------------------------------------------------
            // 3. Rear Exhaust Bulkhead (Simple Contrasting Exhaust Panels) & Blind-Mate Dock (+Z face)
            // ------------------------------------------------------------------
            // Left & Right GPU rear exhaust outlet panels (clean low-poly suggestion of exhaust vents!)
            for (int sx = -1; sx <= 1; sx += 2)
            {
                float gx = sx * 0.230f;
                AddBox(mesh, MaterialRole.DarkMetal,
                    new Vec3(gx, -0.010f, depth + 0.001f), new Vec3(0.175f, 0.118f, 0.003f));
                AddBox(mesh, MaterialRole.RecessedDark,
                    new Vec3(gx, -0.010f, depth + 0.0025f), new Vec3(0.155f, 0.098f, 0.002f));
            }

            // Dual Center Hot-Swap PSU rear exhaust panels (cleanly below the blind-mate dock!)
            for (int p = -1; p <= 1; p += 2)
            {
                float px = p * 0.056f;
                AddBox(mesh, MaterialRole.DarkMetal,
                    new Vec3(px, -0.052f, depth + 0.001f), new Vec3(0.088f, 0.072f, 0.003f));
                AddBox(mesh, MaterialRole.RecessedDark,
                    new Vec3(px, -0.052f, depth + 0.0025f), new Vec3(0.072f, 0.056f, 0.002f));
            }

            // Center Rear Blind-Mate Backplane Power/Data Dock aligned cleanly with the U+1 Rack Backplane Socket!
            // (Y = +0.065m = UnitPitch/2; pin front at depth + 0.018 = +0.4160 in Rack Z, kissing socket with 0.0mm overlap!)
            float dockY = RackSpecs.UnitPitch * 0.5f; // +0.065
            AddChamferedBox(mesh, MaterialRole.DarkChassis,
                new Vec3(0f, dockY, depth + 0.0075f), new Vec3(0.16f, 0.048f, 0.015f), 0.003f);
            AddBox(mesh, MaterialRole.AccentOrange, new Vec3(-0.052f, dockY, depth + 0.0160f), new Vec3(0.042f, 0.014f, 0.004f));
            AddBox(mesh, MaterialRole.GoldContact,  new Vec3( 0.045f, dockY, depth + 0.0160f), new Vec3(0.055f, 0.012f, 0.004f));

            return mesh;
        }

        private static void BuildInternalMotherboard(MeshData mesh, bool populated)
        {
            float pcbY = MotherboardY;       // -0.104 (14mm thick: -0.111 .. -0.097)
            float pcbTopY = pcbY + 0.007f;   // -0.097

            // Main dark-green full-depth dual-socket server motherboard PCB grounded 1mm into bottom pan (-0.113 .. -0.097!)
            AddChamferedBox(mesh, MaterialRole.PcbGreen,
                new Vec3(0f, pcbY - 0.001f, 0.465f), new Vec3(0.648f, 0.016f, 0.670f), 0.002f);
            for (int sx = -1; sx <= 1; sx += 2)
            {
                AddBox(mesh, MaterialRole.DarkMetal,
                    new Vec3(sx * 0.321f, pcbTopY + 0.0025f, 0.465f), new Vec3(0.006f, 0.005f, 0.656f));
            }
            AddBox(mesh, MaterialRole.DarkMetal,
                new Vec3(0f, pcbTopY + 0.0025f, 0.796f), new Vec3(0.634f, 0.005f, 0.006f));

            // ------------------------------------------------------------------
            // 1. Mid-Board Dual-Socket Finned VRM Wall, UPI Bridge & Copper 12V Power Highway
            // ------------------------------------------------------------------
            for (int sx = -1; sx <= 1; sx += 2)
            {
                float vx = sx * 0.160f;
                // Sculpted 9-fin extruded VRM heatsink behind each CPU socket
                AddFinnedSink2U(mesh, vx, pcbTopY, 0.386f, width: 0.236f, height: 0.032f, depth: 0.024f, fins: 9);
                // Discrete SMD power choke row along the front edge of each VRM bank (clear of RAM latches at Z=0.357!)
                for (int k = -3; k <= 3; k++)
                {
                    AddBox(mesh, MaterialRole.DarkMetal,
                        new Vec3(vx + k * 0.028f, pcbTopY + 0.006f, 0.366f), new Vec3(0.015f, 0.012f, 0.011f));
                }
                // Front-of-CPU auxiliary VRM choke & solid-state capacitor strip (Z=0.160, clear of fan wall 0.108 & CPU 0.186!)
                for (int k = -2; k <= 2; k++)
                {
                    AddBox(mesh, MaterialRole.DarkMetal,
                        new Vec3(vx + k * 0.022f, pcbTopY + 0.006f, 0.166f), new Vec3(0.014f, 0.012f, 0.012f));
                    AddCylinder(mesh, MaterialRole.BrushedMetal,
                        new Vec3(vx + k * 0.022f, pcbTopY + 0.009f, 0.146f), 0.0065f, 0.018f, Axis3.Y, 10);
                }
            }
            // Center CPU-to-CPU UPI Interconnect Bridge + continuous 12V copper power distribution rail
            AddChamferedBox(mesh, MaterialRole.DarkChassis,
                new Vec3(0f, pcbTopY + 0.008f, 0.386f), new Vec3(0.062f, 0.016f, 0.028f), 0.002f);
            AddBox(mesh, MaterialRole.GoldContact,
                new Vec3(0f, pcbTopY + 0.0175f, 0.386f), new Vec3(0.044f, 0.003f, 0.014f));
            AddBox(mesh, MaterialRole.CopperAccent,
                new Vec3(0f, pcbTopY + 0.0022f, 0.408f), new Vec3(0.610f, 0.0044f, 0.012f));

            // ------------------------------------------------------------------
            // 2. Center Rear Corridor: Finned PCIe Gen5 Switch + Dual M.2 NVMe Sleds + Armored CRPS PSUs
            // ------------------------------------------------------------------
            // Sculpted Finned PCIe Gen5 Switch / PCH Chipset Heatsink + Flanking Solid-State Capacitors (cleanly clear of Z=0.476 lane!)
            AddFinnedSink2U(mesh, 0f, pcbTopY, 0.476f, width: 0.114f, height: 0.034f, depth: 0.100f, fins: 6);
            for (int sx = -1; sx <= 1; sx += 2)
            {
                for (int k = -1; k <= 1; k += 2)
                {
                    AddCylinder(mesh, MaterialRole.BrushedMetal,
                        new Vec3(sx * 0.082f, pcbTopY + 0.010f, 0.476f + k * 0.026f), 0.008f, 0.020f, Axis3.Y, 10);
                }
                // Copper PCIe Gen5 lane feeds branching cleanly between the upper & lower flanking capacitors!
                AddBox(mesh, MaterialRole.CopperAccent,
                    new Vec3(sx * 0.102f, pcbTopY + 0.0020f, 0.476f), new Vec3(0.072f, 0.004f, 0.010f));
                // Main twin 12V copper power rails running cleanly outside M.2 sleds from rear PSUs to VRM busbar
                AddBox(mesh, MaterialRole.CopperAccent,
                    new Vec3(sx * 0.124f, pcbTopY + 0.0022f, 0.506f), new Vec3(0.012f, 0.0044f, 0.186f));
            }

            // Dual Parallel M.2 NVMe Boot/Cache Sleds tucked between PCH (0.526) and PSU fronts (0.588)
            AddM2Carrier2U(mesh, -0.060f, pcbTopY, 0.556f, width: 0.102f, depth: 0.034f);
            AddM2Carrier2U(mesh,  0.060f, pcbTopY, 0.556f, width: 0.102f, depth: 0.034f);

            // Center Rear Dual Hot-Swap Redundant CRPS PSU Cages (vented machined tops + front PDB power headers)
            for (int p = -1; p <= 1; p += 2)
            {
                float px = p * 0.056f;
                AddChamferedBox(mesh, MaterialRole.StationSlate,
                    new Vec3(px, pcbY + 0.052f, 0.695f), new Vec3(0.096f, 0.090f, 0.210f), 0.004f);
                // Brushed top cover plate + 3 recessed dark exhaust vent slots (AddBox saves 64 thin-chamfer tris!)
                AddBox(mesh, MaterialRole.BrushedMetal,
                    new Vec3(px, pcbY + 0.0995f, 0.695f), new Vec3(0.080f, 0.005f, 0.186f));
                for (int v = -1; v <= 1; v++)
                {
                    AddBox(mesh, MaterialRole.RecessedDark,
                        new Vec3(px, pcbY + 0.1030f, 0.695f + v * 0.048f), new Vec3(0.056f, 0.0020f, 0.016f));
                }
                // Sleek top-front brushed hot-swap bail latch (replaces toy orange block)
                AddChamferedBox(mesh, MaterialRole.DarkMetal,
                    new Vec3(px, pcbY + 0.088f, 0.588f), new Vec3(0.048f, 0.014f, 0.008f), 0.002f);
                AddBox(mesh, MaterialRole.BrushedMetal,
                    new Vec3(px, pcbY + 0.088f, 0.582f), new Vec3(0.032f, 0.007f, 0.004f));
                // Lower Power Distribution Board (PDB) high-current busbar header + short copper bridge out to rail
                AddChamferedBox(mesh, MaterialRole.DarkChassis,
                    new Vec3(px, pcbTopY + 0.014f, 0.586f), new Vec3(0.068f, 0.028f, 0.016f), 0.002f);
                AddBox(mesh, MaterialRole.GoldContact,
                    new Vec3(px, pcbTopY + 0.0295f, 0.586f), new Vec3(0.048f, 0.003f, 0.008f));
                AddBox(mesh, MaterialRole.CopperAccent,
                    new Vec3(p * 0.102f, pcbTopY + 0.0022f, 0.594f), new Vec3(0.044f, 0.0044f, 0.014f));
            }

            // ------------------------------------------------------------------
            // 3. Front Internal Bay Assembly (Z = 0.022 .. 0.114) — 1-to-1 match with Front Faceplate!
            //    - Far Left (X = -0.234): Internal 2x 2.5" OS Boot NVMe Drive Cage + Rear Backplane PCB
            //    - Center-Right (X = -0.105, +0.011, +0.127, +0.243): 4x Aligned Hot-Swap Fan Modules!
            // ------------------------------------------------------------------
            float bootCageX = -0.234f;
            float bootCageW = 0.130f;
            float bootCageD = 0.088f;
            float bootCageZ = 0.022f + bootCageD * 0.5f; // 0.066 (spans 0.022 .. 0.110)
            // Grounded 1mm into bottom pan (-0.113 .. +0.079!)
            AddChamferedBox(mesh, MaterialRole.StationSlate,
                new Vec3(bootCageX, -0.017f, bootCageZ), new Vec3(bootCageW, 0.192f, bootCageD), 0.004f);
            // Machined brushed-metal top cover with 3 recessed vent slots (AddBox saves 32 thin-chamfer tris!)
            AddBox(mesh, MaterialRole.BrushedMetal,
                new Vec3(bootCageX, 0.0810f, bootCageZ), new Vec3(bootCageW - 0.018f, 0.004f, bootCageD - 0.014f));
            for (int v = -1; v <= 1; v++)
            {
                AddBox(mesh, MaterialRole.RecessedDark,
                    new Vec3(bootCageX, 0.0840f, bootCageZ + v * 0.018f), new Vec3(bootCageW - 0.040f, 0.0020f, 0.007f));
            }
            // Rear dual-bay NVMe backplane PCB + seated connector header + copper data feed onto motherboard
            AddBox(mesh, MaterialRole.PcbGreen,
                new Vec3(bootCageX, -0.018f, 0.111f), new Vec3(bootCageW - 0.018f, 0.140f, 0.006f));
            AddBox(mesh, MaterialRole.DarkChassis,
                new Vec3(bootCageX, pcbTopY + 0.011f, 0.118f), new Vec3(0.062f, 0.022f, 0.012f));
            AddBox(mesh, MaterialRole.CopperAccent,
                new Vec3(bootCageX, pcbTopY + 0.0025f, 0.134f), new Vec3(0.040f, 0.005f, 0.020f));

            // Center-Right 4x Modular Hot-Swap Fan Bank (carrier grounded 1mm into bottom pan!)
            float fanCarrierX = 0.069f;
            float fanCarrierW = 0.464f;
            float fanZ = 0.086f;
            AddChamferedBox(mesh, MaterialRole.DarkMetal,
                new Vec3(fanCarrierX, -0.103f, fanZ), new Vec3(fanCarrierW, 0.020f, 0.048f), 0.003f);
            AddChamferedBox(mesh, MaterialRole.StationSlate,
                new Vec3(-0.164f, -0.010f, 0.068f), new Vec3(0.010f, 0.205f, 0.092f), 0.002f);

            for (int f = 0; f < 4; f++)
            {
                float fx = -0.105f + f * 0.116f;
                AddChamferedBox(mesh, MaterialRole.StationSlate,
                    new Vec3(fx, -0.006f, fanZ), new Vec3(0.108f, 0.194f, 0.044f), 0.004f);
                AddCylinder(mesh, MaterialRole.RecessedDark, new Vec3(fx, -0.006f, fanZ), 0.044f, 0.047f, Axis3.Z, 16);
                for (int sz = -1; sz <= 1; sz += 2)
                {
                    float strutZ = fanZ + sz * 0.0245f;
                    AddBox(mesh, MaterialRole.DarkMetal, new Vec3(fx, -0.006f, strutZ), new Vec3(0.086f, 0.006f, 0.0018f));
                    AddBox(mesh, MaterialRole.DarkMetal, new Vec3(fx, -0.006f, strutZ + sz * 0.0005f), new Vec3(0.006f, 0.086f, 0.0018f));
                }
                AddCylinder(mesh, MaterialRole.BrushedMetal, new Vec3(fx, -0.006f, fanZ), 0.016f, 0.054f, Axis3.Z, 12);
                // Sleek machined brushed-metal hot-swap pull handle anchored 1mm into fan top (+0.0900..+0.0990, zero gap!)
                AddChamferedBox(mesh, MaterialRole.BrushedMetal,
                    new Vec3(fx, 0.0945f, fanZ), new Vec3(0.046f, 0.009f, 0.022f), 0.002f);
                AddBox(mesh, MaterialRole.DarkMetal,
                    new Vec3(fx, 0.0998f, fanZ), new Vec3(0.026f, 0.0020f, 0.010f));
            }

            // ------------------------------------------------------------------
            // 4. 2x CPU Socket Bays (Front Row, Left & Right — exact slot heights preserved!)
            // ------------------------------------------------------------------
            for (int c = 0; c < CpuSlotPositions.Length; c++)
            {
                Vec3 cpu = CpuSlotPositions[c];
                // Socket base top = pcbY + 0.0175; gold pin bed top = pcbY + 0.0200 (flush kiss with seated CPU at pcbY + 0.0200!)
                AddChamferedBox(mesh, MaterialRole.DarkMetal,
                    new Vec3(cpu.X, pcbY + 0.0115f, cpu.Z), new Vec3(0.132f, 0.012f, 0.132f), 0.003f);
                AddBox(mesh, MaterialRole.GoldContact,
                    new Vec3(cpu.X, pcbY + 0.0185f, cpu.Z), new Vec3(0.104f, 0.0030f, 0.104f));
                AddBox(mesh, MaterialRole.BrushedMetal,
                    new Vec3(cpu.X - 0.066f, pcbY + 0.020f, cpu.Z), new Vec3(0.010f, 0.008f, 0.128f));
                AddBox(mesh, MaterialRole.BrushedMetal,
                    new Vec3(cpu.X + 0.066f, pcbY + 0.020f, cpu.Z), new Vec3(0.010f, 0.008f, 0.128f));
            }

            // ------------------------------------------------------------------
            // 5. 8x RAM DIMM Slots (Machined BrushedMetal Ejector Latches + flush dark channel!)
            // ------------------------------------------------------------------
            for (int r = 0; r < RamSlotPositions.Length; r++)
            {
                Vec3 rp = RamSlotPositions[r];
                AddChamferedBox(mesh, MaterialRole.DarkChassis,
                    new Vec3(rp.X, pcbY + 0.014f, rp.Z), new Vec3(0.018f, 0.018f, 0.194f), 0.002f);
                AddBox(mesh, MaterialRole.RecessedDark,
                    new Vec3(rp.X, pcbY + 0.0226f, rp.Z), new Vec3(0.006f, 0.0020f, 0.178f));
                AddBox(mesh, MaterialRole.BrushedMetal, new Vec3(rp.X, pcbY + 0.020f, rp.Z - 0.099f), new Vec3(0.014f, 0.020f, 0.008f));
                AddBox(mesh, MaterialRole.BrushedMetal, new Vec3(rp.X, pcbY + 0.020f, rp.Z + 0.099f), new Vec3(0.014f, 0.020f, 0.008f));
            }

            // ------------------------------------------------------------------
            // 6. 4x Dual-Slot PCIe GPU Bays (Reinforced x16 Slots + Inter-Bay Dual-Port 12VHPWR Headers + Rear Retainers!)
            // ------------------------------------------------------------------
            for (int g = 0; g < GpuSlotPositions.Length; g++)
            {
                Vec3 gp = GpuSlotPositions[g];
                // PCIe x16 reinforced brushed-metal slot + flush dark channel
                AddChamferedBox(mesh, MaterialRole.BrushedMetal,
                    new Vec3(gp.X - 0.015f, pcbY + 0.014f, gp.Z - 0.02f), new Vec3(0.018f, 0.018f, 0.155f), 0.002f);
                AddBox(mesh, MaterialRole.RecessedDark,
                    new Vec3(gp.X - 0.015f, pcbY + 0.0226f, gp.Z - 0.02f), new Vec3(0.006f, 0.0020f, 0.140f));
                // GPU front-end support bracket + machined brushed-metal tool-less retention clip
                AddChamferedBox(mesh, MaterialRole.DarkMetal,
                    new Vec3(gp.X, pcbY + 0.032f, gp.Z - 0.172f), new Vec3(0.064f, 0.052f, 0.014f), 0.002f);
                AddChamferedBox(mesh, MaterialRole.BrushedMetal,
                    new Vec3(gp.X, pcbY + 0.060f, gp.Z - 0.172f), new Vec3(0.044f, 0.009f, 0.016f), 0.0018f);
                // Rear GPU exhaust guide lug tucked cleanly behind card L-bracket (Z = 0.784, clear of GPU rear at 0.774!)
                AddChamferedBox(mesh, MaterialRole.DarkMetal,
                    new Vec3(gp.X, pcbTopY + 0.016f, 0.784f), new Vec3(0.052f, 0.032f, 0.012f), 0.002f);
            }

            // Dual-Port 12VHPWR GPU Aux-Power Distribution Blocks centered in the 40mm clear corridors between each GPU pair
            // (X = -0.226 between Left pair [-0.278/-0.182], X = +0.234 between Right pair [+0.182/+0.278] -> >= 8mm clear of T4 GPUs!)
            float[] gpuPowerCorridorXs = { -0.226f, 0.234f };
            for (int p = 0; p < gpuPowerCorridorXs.Length; p++)
            {
                float gx = gpuPowerCorridorXs[p];
                AddChamferedBox(mesh, MaterialRole.DarkChassis,
                    new Vec3(gx, pcbTopY + 0.011f, 0.464f), new Vec3(0.022f, 0.022f, 0.040f), 0.002f);
                AddBox(mesh, MaterialRole.GoldContact,
                    new Vec3(gx, pcbTopY + 0.0235f, 0.454f), new Vec3(0.014f, 0.003f, 0.012f));
                AddBox(mesh, MaterialRole.GoldContact,
                    new Vec3(gx, pcbTopY + 0.0235f, 0.474f), new Vec3(0.014f, 0.003f, 0.012f));
                // Copper 12V feeder trace linking the dual-GPU power block cleanly forward to the Z=0.408 main busbar
                AddBox(mesh, MaterialRole.CopperAccent,
                    new Vec3(gx, pcbTopY + 0.0020f, 0.428f), new Vec3(0.010f, 0.004f, 0.036f));
            }

            // Optional Populated Preview: drop 2 CPUs, 8 RAM sticks, and 4 GPUs right into the sockets!
            if (populated)
            {
                MeshData cpuMesh = ComponentItemsModel.BuildCpu(true);
                for (int c = 0; c < CpuSlotPositions.Length; c++)
                {
                    Vec3 cpu = CpuSlotPositions[c];
                    mesh.Append(cpuMesh, cpu);
                }

                MeshData ramMesh = ComponentItemsModel.BuildRamStick();
                for (int r = 0; r < RamSlotPositions.Length; r++)
                {
                    Vec3 rp = RamSlotPositions[r];
                    mesh.Append(ramMesh, rp);
                }

                MeshData gpuMesh = ComponentItemsModel.BuildGpuCard();
                for (int g = 0; g < GpuSlotPositions.Length; g++)
                {
                    Vec3 gp = GpuSlotPositions[g];
                    mesh.Append(gpuMesh, gp);
                }
            }
        }

        private static void AddFinnedSink2U(MeshData mesh, float cx, float baseY, float cz, float width, float height, float depth, int fins)
        {
            float baseH = height * 0.42f;
            float finH = height - baseH;
            AddChamferedBox(mesh, MaterialRole.DarkMetal,
                new Vec3(cx, baseY + baseH * 0.5f, cz), new Vec3(width, baseH, depth), 0.002f);

            float usableW = width - 0.008f;
            float pitch = fins > 1 ? usableW / fins : usableW;
            float finW = pitch * 0.48f;
            float startX = cx - (fins - 1) * pitch * 0.5f;
            for (int i = 0; i < fins; i++)
            {
                AddBox(mesh, MaterialRole.BrushedMetal,
                    new Vec3(startX + i * pitch, baseY + baseH + finH * 0.5f, cz),
                    new Vec3(finW, finH, depth - 0.006f));
            }
        }

        private static void AddM2Carrier2U(MeshData mesh, float cx, float pcbTopY, float cz, float width, float depth)
        {
            AddChamferedBox(mesh, MaterialRole.DarkChassis,
                new Vec3(cx, pcbTopY + 0.0045f, cz), new Vec3(width, 0.009f, depth), 0.0014f);
            AddBox(mesh, MaterialRole.StationSlate,
                new Vec3(cx, pcbTopY + 0.0102f, cz), new Vec3(width - 0.014f, 0.0024f, depth - 0.008f));
            AddBox(mesh, MaterialRole.CopperAccent,
                new Vec3(cx - 0.006f, pcbTopY + 0.0124f, cz), new Vec3(width - 0.036f, 0.0020f, 0.008f));
            AddBox(mesh, MaterialRole.BrushedMetal,
                new Vec3(cx - width * 0.5f + 0.008f, pcbTopY + 0.0115f, cz), new Vec3(0.010f, 0.005f, depth - 0.010f));
            AddBox(mesh, MaterialRole.DarkMetal,
                new Vec3(cx + width * 0.5f - 0.007f, pcbTopY + 0.008f, cz), new Vec3(0.012f, 0.012f, depth - 0.004f));
        }
    }
}
