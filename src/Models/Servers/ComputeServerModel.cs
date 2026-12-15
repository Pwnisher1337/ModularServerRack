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
        // Shared local slot coordinates inside the 2U chassis (reused verbatim by Unity Slots!)
        public static readonly Vec3[] CpuSlotPositions =
        {
            new Vec3(-0.160f, -0.095f, 0.252f),
            new Vec3( 0.160f, -0.095f, 0.252f)
        };

        public static readonly Vec3[] RamSlotPositions =
        {
            // CPU 1 (Left) — 4 DIMMs (uniform 40mm pitch including the center gap between Bank 1 & Bank 2!)
            new Vec3(-0.300f, -0.095f, 0.252f),
            new Vec3(-0.260f, -0.095f, 0.252f),
            new Vec3(-0.060f, -0.095f, 0.252f),
            new Vec3(-0.020f, -0.095f, 0.252f),
            // CPU 2 (Right) — 4 DIMMs (exact mirror symmetry, uniform 40mm pitch across all 4 center DIMMs)
            new Vec3( 0.020f, -0.095f, 0.252f),
            new Vec3( 0.060f, -0.095f, 0.252f),
            new Vec3( 0.260f, -0.095f, 0.252f),
            new Vec3( 0.300f, -0.095f, 0.252f)
        };

        public static readonly Vec3[] GpuSlotPositions =
        {
            // Rear Left GPU Pair (96mm pitch)
            new Vec3(-0.278f, -0.095f, 0.600f),
            new Vec3(-0.182f, -0.095f, 0.600f),
            // Rear Right GPU Pair (96mm pitch, flanking dual center PSUs)
            new Vec3( 0.182f, -0.095f, 0.600f),
            new Vec3( 0.278f, -0.095f, 0.600f)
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
            // 1. Front Bezel, Bolted Rack Ears & Dual Heavy Pull Handles
            //    (Matches Rack StationSlate frame + restrained PaintableHull top trim!)
            // ------------------------------------------------------------------
            float faceThick = 0.022f;
            float faceZ = faceThick * 0.5f;

            // Brushed metal rack ears extending left & right to bolt onto U-rails (exact 772mm total width;
            // recessed 1mm behind StationSlate faceplate front at Z=+0.001 -> zero coplanar -Z=0 overlap!)
            float earSpanX = (earW - bodyW) * 0.5f + 0.010f; // 48mm total: 38mm exposed + 10mm tucked inside body
            for (int sx = -1; sx <= 1; sx += 2)
            {
                float earX = sx * (earW * 0.5f - earSpanX * 0.5f); // outer face at exact +-earW/2 = +-0.386m!
                AddChamferedBox(mesh, MaterialRole.BrushedMetal,
                    new Vec3(earX, 0f, 0.009f), new Vec3(earSpanX, h - 0.006f, 0.016f), 0.003f);

                // Mounting hex bolts top & bottom
                AddHexBolt(mesh, MaterialRole.DarkMetal, new Vec3(sx * (earW * 0.5f - 0.018f), h * 0.32f, 0.001f), Axis3.Z, -1f, 0.006f, 0.005f);
                AddHexBolt(mesh, MaterialRole.DarkMetal, new Vec3(sx * (earW * 0.5f - 0.018f), -h * 0.32f, 0.001f), Axis3.Z, -1f, 0.006f, 0.005f);

                // Chunky U-shaped steel rack pull handle on left & right of faceplate
                AddPullHandle(mesh, MaterialRole.BrushedMetal,
                    new Vec3(sx * (bodyW * 0.5f - 0.022f), 0f, 0f),
                    h * 0.66f, 0.036f, 0.013f, true, RackSpecs.FrontSign);
            }

            // Main chamfered dark StationSlate front faceplate
            AddChamferedBox(mesh, MaterialRole.StationSlate,
                new Vec3(0f, 0f, faceZ), new Vec3(bodyW, h, faceThick), 0.005f);

            // Top restrained PaintableHull accent rail + recessed LabelPlate (left) + Top-Right Status LEDs (matching Storage Server!)
            float topRailY = h * 0.5f - 0.017f; // +0.110
            AddChamferedBox(mesh, MaterialRole.PaintableHull,
                new Vec3(0f, topRailY, 0.002f), new Vec3(bodyW - 0.070f, 0.022f, 0.010f), 0.003f);
            // Recessed anodized LabelPlate backing for "COMPUTE 2U" so black ink reads cleanly over ANY paint color
            AddBox(mesh, MaterialRole.LabelPlate,
                new Vec3(-0.220f, topRailY, -0.0035f), new Vec3(0.165f, 0.016f, 0.003f));

            // Top-right dark recessed status pill: brushed power button + 3 smooth domed Pilot Lamps (PWR / BUSY / WARN)
            AddBox(mesh, MaterialRole.StationSlate,
                new Vec3(0.236f, topRailY, -0.0035f), new Vec3(0.136f, 0.018f, 0.005f));
            AddChamferedBox(mesh, MaterialRole.BrushedMetal,
                new Vec3(0.188f, topRailY, -0.0065f), new Vec3(0.024f, 0.012f, 0.007f), 0.002f);
            AddPilotLamp(mesh, MaterialRole.DarkMetal, MaterialRole.LedGreen, new Vec3(0.234f, topRailY, -0.0058f), 0.0056f, RackSpecs.FrontSign, 12);
            AddPilotLamp(mesh, MaterialRole.DarkMetal, MaterialRole.LedCyan,  new Vec3(0.256f, topRailY, -0.0058f), 0.0056f, RackSpecs.FrontSign, 12);
            AddPilotLamp(mesh, MaterialRole.DarkMetal, MaterialRole.LedAmber, new Vec3(0.278f, topRailY, -0.0058f), 0.0056f, RackSpecs.FrontSign, 12);

            // Grounded DarkMetal lower bezel trim + subtle enterprise pull-out orange asset tag (right)
            float botRailY = -h * 0.5f + 0.016f; // -0.111
            AddBox(mesh, MaterialRole.DarkMetal,
                new Vec3(0f, botRailY, 0.002f), new Vec3(bodyW - 0.070f, 0.016f, 0.008f));
            AddBox(mesh, MaterialRole.AccentOrange,
                new Vec3(0.236f, botRailY, -0.0030f), new Vec3(0.056f, 0.010f, 0.006f));

            // ------------------------------------------------------------------
            // Blended Real-World Enterprise Faceplate (Style A + Style C, ZERO thin shimmering grating!):
            //   - Far Left: 2x Compact 2.5" OS/Hypervisor Boot NVMe Bays (Style C)
            //   - Center-Right: 4x Modular Hot-Swap Front Cooling Cartridges (Style A, matching the 4 internal fans!)
            // ------------------------------------------------------------------
            float bootX = -0.234f;
            float bootW = 0.124f;
            for (int row = 0; row < 2; row++)
            {
                float by = (row == 0 ? 0.043f : -0.043f);
                // Outer dark bay bezel
                AddChamferedBox(mesh, MaterialRole.DarkMetal,
                    new Vec3(bootX, by, -0.003f), new Vec3(bootW, 0.076f, 0.016f), 0.003f);
                // Matte StationHull compact NVMe sled face
                AddChamferedBox(mesh, MaterialRole.StationHull,
                    new Vec3(bootX + 0.006f, by, -0.010f), new Vec3(bootW - 0.026f, 0.060f, 0.008f), 0.0025f);
                // Compact orange release latch button on left + brushed swing pull lever
                AddChamferedBox(mesh, MaterialRole.AccentOrange,
                    new Vec3(bootX - 0.046f, by, -0.011f), new Vec3(0.015f, 0.046f, 0.010f), 0.0025f);
                AddBox(mesh, MaterialRole.BrushedMetal,
                    new Vec3(bootX + 0.008f, by - 0.016f, -0.014f), new Vec3(0.074f, 0.010f, 0.006f));
                // Clean recessed dark grip / vent notch (no extra face LEDs — all status lamps live cleanly on top bar!)
                AddBox(mesh, MaterialRole.RecessedDark,
                    new Vec3(bootX + 0.008f, by + 0.011f, -0.0135f), new Vec3(0.074f, 0.015f, 0.004f));
            }

            // 4x Modular Hot-Swap Front Cooling Cartridges (X = -0.105 .. +0.243, exact symmetry with left boot bays!)
            for (int c = 0; c < 4; c++)
            {
                float cx = -0.105f + c * 0.116f;
                float cw = 0.106f;
                float ch = 0.166f;

                // Recessed dark cartridge cavity + sturdy StationHull cassette frame (Z = -0.011 .. +0.002, embedded 2mm into faceplate!)
                AddRecessedBay(mesh, MaterialRole.StationHull, MaterialRole.RecessedDark,
                    new Vec3(cx, 0f, -0.011f), cw, ch, 0.011f, 0.014f, 0.013f, 0.0030f, RackSpecs.FrontSign);

                // Top quick-release pull latch seated solidly into the top cartridge rail (zero air gap!)
                AddBox(mesh, MaterialRole.BrushedMetal,
                    new Vec3(cx - 0.008f, 0.075f, -0.0115f), new Vec3(0.056f, 0.010f, 0.007f));
                AddChamferedBox(mesh, MaterialRole.AccentOrange,
                    new Vec3(cx + 0.026f, 0.075f, -0.0125f), new Vec3(0.018f, 0.012f, 0.008f), 0.002f);

                // Recessed circular turbine shroud & cross-guard bars seated cleanly inside the -0.011..-0.001 bay pocket
                AddCylinder(mesh, MaterialRole.DarkMetal,
                    new Vec3(cx, 0f, -0.0035f), 0.036f, 0.005f, Axis3.Z, 12);
                AddCylinder(mesh, MaterialRole.RecessedDark,
                    new Vec3(cx, 0f, -0.0040f), 0.028f, 0.005f, Axis3.Z, 12);
                AddBox(mesh, MaterialRole.StationSlate,
                    new Vec3(cx, 0f, -0.0075f), new Vec3(cw - 0.016f, 0.012f, 0.0046f));
                AddBox(mesh, MaterialRole.StationSlate,
                    new Vec3(cx, 0f, -0.0072f), new Vec3(0.012f, ch - 0.022f, 0.0038f));

                // Lower brushed cassette alignment key seated solidly into the bottom cartridge rail
                AddBox(mesh, MaterialRole.BrushedMetal,
                    new Vec3(cx, -0.076f, -0.0110f), new Vec3(0.032f, 0.007f, 0.006f));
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

                // Top removable service cover seam plate + flush orange quick-release thumb latches
                AddBox(mesh, MaterialRole.StationSlate,
                    new Vec3(0f, h * 0.5f - 0.004f, bodyMidZ + 0.02f), new Vec3(bodyW - 0.05f, 0.006f, bodyLen - 0.08f));
                for (int sx = -1; sx <= 1; sx += 2)
                {
                    AddBox(mesh, MaterialRole.AccentOrange,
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

            // Side rack-slide guide rails along left & right exterior
            for (int sx = -1; sx <= 1; sx += 2)
            {
                AddBox(mesh, MaterialRole.BrushedMetal,
                    new Vec3(sx * (bodyW * 0.5f + 0.003f), 0f, bodyMidZ), new Vec3(0.007f, 0.024f, bodyLen - 0.04f));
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
            float pcbY = -0.104f; // sits just above bottom steel pan (-0.127 + 0.012 = -0.115)

            // Main dark-green full-depth dual-socket server motherboard PCB
            AddChamferedBox(mesh, MaterialRole.PcbGreen,
                new Vec3(0f, pcbY, 0.465f), new Vec3(0.648f, 0.014f, 0.670f), 0.002f);

            // Mid-board VRM heatsinks & copper power distribution busbar separating CPU/RAM row from GPU/PSU row
            AddChamferedBox(mesh, MaterialRole.DarkMetal,
                new Vec3(-0.160f, pcbY + 0.022f, 0.382f), new Vec3(0.240f, 0.032f, 0.024f), 0.003f);
            AddChamferedBox(mesh, MaterialRole.DarkMetal,
                new Vec3( 0.160f, pcbY + 0.022f, 0.382f), new Vec3(0.240f, 0.032f, 0.024f), 0.003f);
            AddBox(mesh, MaterialRole.CopperAccent,
                new Vec3(0f, pcbY + 0.009f, 0.382f), new Vec3(0.610f, 0.004f, 0.012f));

            // Center Rear Dual Hot-Swap Redundant PSU Cages (feeding straight into rear Blind-Mate Dock!)
            for (int p = -1; p <= 1; p += 2)
            {
                float px = p * 0.056f;
                AddChamferedBox(mesh, MaterialRole.DarkMetal,
                    new Vec3(px, pcbY + 0.052f, 0.695f), new Vec3(0.096f, 0.090f, 0.210f), 0.004f);
                AddChamferedBox(mesh, MaterialRole.BrushedMetal,
                    new Vec3(px, pcbY + 0.099f, 0.695f), new Vec3(0.080f, 0.006f, 0.185f), 0.002f);
                AddBox(mesh, MaterialRole.AccentOrange,
                    new Vec3(px, pcbY + 0.088f, 0.590f), new Vec3(0.044f, 0.012f, 0.006f));
                // Copper power feed trace forward from each PSU to the center VRM busbar
                AddBox(mesh, MaterialRole.CopperAccent,
                    new Vec3(px, pcbY + 0.009f, 0.486f), new Vec3(0.016f, 0.004f, 0.200f));
            }
            // Center PCIe switch / chipset heatsink between PSUs and CPU/RAM aisle (embedded 1mm into PCB -> zero coplanar trace seam!)
            AddChamferedBox(mesh, MaterialRole.DarkChassis,
                new Vec3(0f, pcbY + 0.021f, 0.485f), new Vec3(0.110f, 0.032f, 0.110f), 0.003f);
            AddBox(mesh, MaterialRole.BrushedMetal,
                new Vec3(0f, pcbY + 0.038f, 0.485f), new Vec3(0.082f, 0.004f, 0.082f));

            // ------------------------------------------------------------------
            // Front Internal Bay Assembly (Z = 0.022 .. 0.114) — 1-to-1 match with Front Faceplate!
            //   - Far Left (X = -0.234): Internal 2x 2.5" OS Boot NVMe Drive Cage + Rear Backplane PCB
            //   - Center-Right (X = -0.105, +0.011, +0.127, +0.243): 4x Aligned Hot-Swap Fan Modules!
            // ------------------------------------------------------------------
            // Left Internal OS Boot Drive Cage directly behind the 2 front 2.5" NVMe bays
            float bootCageX = -0.234f;
            float bootCageW = 0.130f;
            float bootCageD = 0.088f;
            float bootCageZ = 0.022f + bootCageD * 0.5f; // 0.066 (spans 0.022 .. 0.110)
            AddChamferedBox(mesh, MaterialRole.StationSlate,
                new Vec3(bootCageX, -0.014f, bootCageZ), new Vec3(bootCageW, 0.184f, bootCageD), 0.004f);
            AddChamferedBox(mesh, MaterialRole.BrushedMetal,
                new Vec3(bootCageX, 0.080f, bootCageZ), new Vec3(bootCageW - 0.022f, 0.006f, bootCageD - 0.018f), 0.002f);
            // Rear mini NVMe backplane PCB + copper cable header facing the motherboard
            AddBox(mesh, MaterialRole.PcbGreen,
                new Vec3(bootCageX, -0.018f, 0.111f), new Vec3(bootCageW - 0.018f, 0.140f, 0.006f));
            AddBox(mesh, MaterialRole.CopperAccent,
                new Vec3(bootCageX, -0.095f, 0.122f), new Vec3(0.044f, 0.006f, 0.022f));

            // Center-Right 4x Modular Hot-Swap Fan Bank (aligned concentrically behind all 4 front cooling cartridges!)
            float fanCarrierX = 0.069f; // midpoint of -0.105 .. +0.243
            float fanCarrierW = 0.464f; // spans -0.163 .. +0.301
            float fanZ = 0.086f;        // spans 0.064 .. 0.108 (clean plenum behind front bezel + 40mm clear of RAM!)
            // Lower carrier tray & rear frame rail tying the 4 hot-swap fan modules together
            AddChamferedBox(mesh, MaterialRole.DarkMetal,
                new Vec3(fanCarrierX, -0.100f, fanZ), new Vec3(fanCarrierW, 0.018f, 0.048f), 0.003f);
            AddChamferedBox(mesh, MaterialRole.StationSlate,
                new Vec3(-0.164f, -0.010f, 0.068f), new Vec3(0.010f, 0.205f, 0.092f), 0.002f); // divider wall next to boot cage

            for (int f = 0; f < 4; f++)
            {
                float fx = -0.105f + f * 0.116f; // EXACT 1-to-1 X alignment with the 4 front cartridges!
                // Individual modular hot-swap fan housing block (108mm wide x 194mm tall x 44mm thick)
                AddChamferedBox(mesh, MaterialRole.StationSlate,
                    new Vec3(fx, -0.006f, fanZ), new Vec3(0.108f, 0.194f, 0.044f), 0.004f);
                // Recessed circular fan bore + staggered stator crossbars + proud center rotor hub (zero coplanar flicker!)
                AddCylinder(mesh, MaterialRole.RecessedDark, new Vec3(fx, -0.006f, fanZ), 0.044f, 0.046f, Axis3.Z, 16);
                AddBox(mesh, MaterialRole.DarkMetal, new Vec3(fx, -0.006f, fanZ + 0.0240f), new Vec3(0.086f, 0.007f, 0.0020f));
                AddBox(mesh, MaterialRole.DarkMetal, new Vec3(fx, -0.006f, fanZ + 0.0242f), new Vec3(0.007f, 0.086f, 0.0022f));
                AddCylinder(mesh, MaterialRole.BrushedMetal, new Vec3(fx, -0.006f, fanZ), 0.016f, 0.053f, Axis3.Z, 12);
                // Top quick-swap orange pull handle matching the front cartridge latch
                AddRoundedBox(mesh, MaterialRole.AccentOrange,
                    new Vec3(fx, 0.096f, fanZ), new Vec3(0.036f, 0.012f, 0.024f), 0.003f);
            }

            // ------------------------------------------------------------------
            // 2x CPU Socket Bays (Front Row, Left & Right)
            // ------------------------------------------------------------------
            for (int c = 0; c < CpuSlotPositions.Length; c++)
            {
                Vec3 cpu = CpuSlotPositions[c];
                // Socket base top = pcbY + 0.0175; gold pin bed top = pcbY + 0.0190 (1.0mm cleanly below seated CPU at pcbY + 0.0200 -> zero Z-fighting!)
                AddChamferedBox(mesh, MaterialRole.DarkMetal,
                    new Vec3(cpu.X, pcbY + 0.0115f, cpu.Z), new Vec3(0.132f, 0.012f, 0.132f), 0.003f);
                AddBox(mesh, MaterialRole.GoldContact,
                    new Vec3(cpu.X, pcbY + 0.0175f, cpu.Z), new Vec3(0.104f, 0.0030f, 0.104f));
                // Socket retention clamp rails
                AddBox(mesh, MaterialRole.BrushedMetal,
                    new Vec3(cpu.X - 0.066f, pcbY + 0.020f, cpu.Z), new Vec3(0.010f, 0.008f, 0.128f));
                AddBox(mesh, MaterialRole.BrushedMetal,
                    new Vec3(cpu.X + 0.066f, pcbY + 0.020f, cpu.Z), new Vec3(0.010f, 0.008f, 0.128f));
            }

            // ------------------------------------------------------------------
            // 8x RAM DIMM Slots (4 flanking each CPU at generous 38mm pitch!)
            // ------------------------------------------------------------------
            for (int r = 0; r < RamSlotPositions.Length; r++)
            {
                Vec3 rp = RamSlotPositions[r];
                AddChamferedBox(mesh, MaterialRole.DarkChassis,
                    new Vec3(rp.X, pcbY + 0.014f, rp.Z), new Vec3(0.018f, 0.018f, 0.194f), 0.002f);
                AddBox(mesh, MaterialRole.RecessedDark,
                    new Vec3(rp.X, pcbY + 0.022f, rp.Z), new Vec3(0.006f, 0.006f, 0.178f));
                // Orange DIMM retention latches at both ends
                AddBox(mesh, MaterialRole.AccentOrange, new Vec3(rp.X, pcbY + 0.020f, rp.Z - 0.098f), new Vec3(0.016f, 0.022f, 0.012f));
                AddBox(mesh, MaterialRole.AccentOrange, new Vec3(rp.X, pcbY + 0.020f, rp.Z + 0.098f), new Vec3(0.016f, 0.022f, 0.012f));
            }

            // ------------------------------------------------------------------
            // 4x Dual-Slot PCIe GPU Bays (Rear Left & Right Pairs at 96mm pitch!)
            // ------------------------------------------------------------------
            for (int g = 0; g < GpuSlotPositions.Length; g++)
            {
                Vec3 gp = GpuSlotPositions[g];
                // PCIe x16 reinforced brushed-metal slot
                AddChamferedBox(mesh, MaterialRole.BrushedMetal,
                    new Vec3(gp.X - 0.015f, pcbY + 0.014f, gp.Z - 0.02f), new Vec3(0.018f, 0.018f, 0.155f), 0.002f);
                AddBox(mesh, MaterialRole.RecessedDark,
                    new Vec3(gp.X - 0.015f, pcbY + 0.022f, gp.Z - 0.02f), new Vec3(0.006f, 0.006f, 0.140f));
                // GPU front-end support bracket & orange lock clip
                AddChamferedBox(mesh, MaterialRole.DarkMetal,
                    new Vec3(gp.X, pcbY + 0.032f, gp.Z - 0.172f), new Vec3(0.064f, 0.052f, 0.014f), 0.002f);
                AddBox(mesh, MaterialRole.AccentOrange,
                    new Vec3(gp.X, pcbY + 0.060f, gp.Z - 0.172f), new Vec3(0.038f, 0.010f, 0.016f));
            }

            // Optional Populated Preview: drop 2 CPUs, 8 RAM sticks, and 4 GPUs right into the sockets!
            if (populated)
            {
                MeshData cpuMesh = ComponentItemsModel.BuildCpu(true);
                for (int c = 0; c < CpuSlotPositions.Length; c++)
                {
                    Vec3 cpu = CpuSlotPositions[c];
                    mesh.Append(cpuMesh, new Vec3(cpu.X, pcbY + 0.020f, cpu.Z));
                }

                MeshData ramMesh = ComponentItemsModel.BuildRamStick();
                for (int r = 0; r < RamSlotPositions.Length; r++)
                {
                    Vec3 rp = RamSlotPositions[r];
                    mesh.Append(ramMesh, new Vec3(rp.X, pcbY + 0.018f, rp.Z));
                }

                MeshData gpuMesh = ComponentItemsModel.BuildGpuCard();
                for (int g = 0; g < GpuSlotPositions.Length; g++)
                {
                    Vec3 gp = GpuSlotPositions[g];
                    mesh.Append(gpuMesh, new Vec3(gp.X, pcbY + 0.016f, gp.Z));
                }
            }
        }
    }
}
