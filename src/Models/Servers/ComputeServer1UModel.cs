using ProcMeshKit;
using static ProcMeshKit.IndustrialPrimitives;

namespace ModularServerRack.Models
{
    /// <summary>
    /// 1U Single-Socket Compact Compute Server — supports both Closed (Rack-Mounted) and Open-Lid
    /// (Workbench Assembly) builds. Matches ComputeServer2U and NetworkChassis1U's exact vertical column
    /// alignment (LabelPlate, status pill, 3 domed Pilot Lamps, 772mm brushed steel rack ears, matte StationHull).
    /// Internal motherboard features 5 physical hardware sockets:
    ///   - 1x Center CPU Socket (clears T1..T4 heatsinks up to 90mm tall inside 104mm 1U interior!)
    ///   - 4x ECC RAM DIMM Slots (2 left + 2 right at generous 44mm pitch)
    ///   - 0x GPU Bays (rear zone houses slim 1U dual redundant PSUs + onboard fabric chipset)
    /// Local origin: Front faceplate at Z = 0 (facing -Z), chassis body extends +Z, vertically centered at Y = 0.
    /// </summary>
    public static class ComputeServer1UModel
    {
        public const float MotherboardY = -0.044f; // 8mm PCB top at -0.040 (clears 90mm T4 CPU -> +0.058 < +0.062!)

        // Shared local slot coordinates inside the 1U chassis (reused verbatim by Unity Slots!)
        public static readonly Vec3[] CpuSlotPositions =
        {
            new Vec3(0.000f, MotherboardY + 0.012f, 0.310f)
        };

        public static readonly Vec3[] RamSlotPositions =
        {
            // Left pair (44mm pitch, clear of CPU clamp rails at +-0.071)
            new Vec3(-0.156f, MotherboardY + 0.010f, 0.310f),
            new Vec3(-0.112f, MotherboardY + 0.010f, 0.310f),
            // Right pair (exact mirror symmetry)
            new Vec3( 0.112f, MotherboardY + 0.010f, 0.310f),
            new Vec3( 0.156f, MotherboardY + 0.010f, 0.310f)
        };

        public static MeshData Build(bool openLid = false, bool populated = false)
        {
            string name = openLid
                ? (populated ? "ComputeServer1U_OpenPopulated" : "ComputeServer1U_OpenEmpty")
                : "ComputeServer1U";
            var mesh = new MeshData(name);

            float bodyW = RackSpecs.ServerBodyWidth;     // 0.696
            float earW = RackSpecs.ServerEarWidth;       // 0.772
            float h = RackSpecs.Unit1UHeight;            // 0.124
            float depth = RackSpecs.ComputeServerDepth;  // 0.830
            float wall = 0.010f;

            // ------------------------------------------------------------------
            // 1. Front Bezel, 1U Brushed Steel Rack Ears & Compact Pull Handles
            // ------------------------------------------------------------------
            float faceThick = 0.022f;
            float faceZ = faceThick * 0.5f;

            float earSpanX = (earW - bodyW) * 0.5f + 0.010f; // 48mm total: 38mm exposed + 10mm tucked inside body
            for (int sx = -1; sx <= 1; sx += 2)
            {
                float earX = sx * (earW * 0.5f - earSpanX * 0.5f);
                AddChamferedBox(mesh, MaterialRole.BrushedMetal,
                    new Vec3(earX, 0f, 0.009f), new Vec3(earSpanX, h - 0.006f, 0.016f), 0.003f);

                AddHexBolt(mesh, MaterialRole.DarkMetal, new Vec3(sx * (earW * 0.5f - 0.018f),  0.032f, 0.001f), Axis3.Z, -1f, 0.0055f, 0.005f);
                AddHexBolt(mesh, MaterialRole.DarkMetal, new Vec3(sx * (earW * 0.5f - 0.018f), -0.032f, 0.001f), Axis3.Z, -1f, 0.0055f, 0.005f);

                // Slim 1U steel pull handle on left & right of faceplate
                AddPullHandle(mesh, MaterialRole.BrushedMetal,
                    new Vec3(sx * (bodyW * 0.5f - 0.022f), -0.002f, 0f),
                    h * 0.64f, 0.030f, 0.011f, true, RackSpecs.FrontSign);
            }

            // Main chamfered dark StationSlate 1U front faceplate
            AddChamferedBox(mesh, MaterialRole.StationSlate,
                new Vec3(0f, 0f, faceZ), new Vec3(bodyW, h, faceThick), 0.004f);

            // Top PaintableHull accent rail + recessed LabelPlate (left) + Top-Right Status Pill (aligned to 2U & Network 1U!)
            float topRailY = 0.050f;
            AddChamferedBox(mesh, MaterialRole.PaintableHull,
                new Vec3(0f, topRailY, 0.002f), new Vec3(bodyW - 0.068f, 0.018f, 0.010f), 0.0025f);
            AddBox(mesh, MaterialRole.LabelPlate,
                new Vec3(-0.220f, topRailY, -0.0035f), new Vec3(0.165f, 0.014f, 0.003f));

            AddBox(mesh, MaterialRole.StationSlate,
                new Vec3(0.236f, topRailY, -0.0035f), new Vec3(0.136f, 0.016f, 0.005f));
            AddChamferedBox(mesh, MaterialRole.BrushedMetal,
                new Vec3(0.188f, topRailY, -0.0062f), new Vec3(0.024f, 0.010f, 0.0065f), 0.002f);
            AddPilotLamp(mesh, MaterialRole.DarkMetal, MaterialRole.LedGreen, new Vec3(0.234f, topRailY, -0.0056f), 0.0048f, RackSpecs.FrontSign, 12);
            AddPilotLamp(mesh, MaterialRole.DarkMetal, MaterialRole.LedCyan,  new Vec3(0.256f, topRailY, -0.0056f), 0.0048f, RackSpecs.FrontSign, 12);
            AddPilotLamp(mesh, MaterialRole.DarkMetal, MaterialRole.LedAmber, new Vec3(0.278f, topRailY, -0.0056f), 0.0048f, RackSpecs.FrontSign, 12);

            // Grounded DarkMetal lower trim + subtle orange pull-out asset tag
            float botRailY = -0.054f;
            AddBox(mesh, MaterialRole.DarkMetal,
                new Vec3(0f, botRailY, 0.002f), new Vec3(bodyW - 0.068f, 0.010f, 0.008f));
            AddBox(mesh, MaterialRole.AccentOrange,
                new Vec3(0.236f, botRailY, -0.0028f), new Vec3(0.056f, 0.008f, 0.0055f));

            // ------------------------------------------------------------------
            // Middle Functional Band (Y = -0.004, height ~0.072m):
            //   - Far Left: 1x Compact 2.5" OS/Hypervisor Boot NVMe Sled
            //   - Center-Right: 5x Slim 1U Hot-Swap High-RPM Cooling Intake Cartridges
            // ------------------------------------------------------------------
            float bandY = -0.004f;
            float bootX = -0.234f;
            float bootW = 0.124f;
            AddChamferedBox(mesh, MaterialRole.DarkMetal,
                new Vec3(bootX, bandY, -0.003f), new Vec3(bootW, 0.068f, 0.016f), 0.003f);
            AddChamferedBox(mesh, MaterialRole.StationHull,
                new Vec3(bootX + 0.006f, bandY, -0.010f), new Vec3(bootW - 0.026f, 0.052f, 0.008f), 0.0025f);
            AddChamferedBox(mesh, MaterialRole.AccentOrange,
                new Vec3(bootX - 0.046f, bandY, -0.0115f), new Vec3(0.015f, 0.040f, 0.009f), 0.002f);
            AddBox(mesh, MaterialRole.BrushedMetal,
                new Vec3(bootX + 0.008f, bandY - 0.013f, -0.014f), new Vec3(0.074f, 0.009f, 0.006f));
            AddBox(mesh, MaterialRole.RecessedDark,
                new Vec3(bootX + 0.008f, bandY + 0.009f, -0.0135f), new Vec3(0.074f, 0.013f, 0.004f));

            // 5x Compact 1U High-RPM Cooling Cartridges (X = -0.114 .. +0.254 at 92mm pitch)
            for (int c = 0; c < 5; c++)
            {
                float cx = -0.114f + c * 0.092f;
                float cw = 0.084f;
                float ch = 0.072f;

                // Recessed dark cartridge cavity + sturdy StationHull cassette frame (Z = -0.011 .. +0.002, embedded 2mm into faceplate!)
                AddRecessedBay(mesh, MaterialRole.StationHull, MaterialRole.RecessedDark,
                    new Vec3(cx, bandY, -0.011f), cw, ch, 0.008f, 0.010f, 0.013f, 0.0025f, RackSpecs.FrontSign);

                // Compact top quick-release latch seated solidly into the top cartridge rail (zero air gap!)
                AddBox(mesh, MaterialRole.BrushedMetal,
                    new Vec3(cx - 0.007f, bandY + 0.031f, -0.0115f), new Vec3(0.042f, 0.007f, 0.007f));
                AddChamferedBox(mesh, MaterialRole.AccentOrange,
                    new Vec3(cx + 0.018f, bandY + 0.031f, -0.0125f), new Vec3(0.014f, 0.0085f, 0.008f), 0.0018f);

                // Recessed circular 1U turbine bore & cross-guard bars seated cleanly inside the -0.011..-0.001 bay pocket
                AddCylinder(mesh, MaterialRole.DarkMetal,
                    new Vec3(cx, bandY, -0.0035f), 0.021f, 0.005f, Axis3.Z, 12);
                AddCylinder(mesh, MaterialRole.RecessedDark,
                    new Vec3(cx, bandY, -0.0040f), 0.016f, 0.005f, Axis3.Z, 12);
                AddBox(mesh, MaterialRole.StationSlate,
                    new Vec3(cx, bandY, -0.0075f), new Vec3(cw - 0.012f, 0.008f, 0.0046f));
                AddBox(mesh, MaterialRole.StationSlate,
                    new Vec3(cx, bandY, -0.0072f), new Vec3(0.008f, ch - 0.016f, 0.0038f));
            }

            // ------------------------------------------------------------------
            // 2. Main Chassis Shell (Closed Matte StationHull vs Open-Lid Workbench Cavity!)
            // ------------------------------------------------------------------
            float bodyStartZ = faceThick;
            float bodyLen = depth - faceThick;
            float bodyMidZ = bodyStartZ + bodyLen * 0.5f;

            if (!openLid)
            {
                AddChamferedBox(mesh, MaterialRole.StationHull,
                    new Vec3(0f, 0f, bodyMidZ), new Vec3(bodyW, h - 0.006f, bodyLen), 0.005f);

                // Top removable service cover seam plate + flush orange quick-release thumb latches
                AddBox(mesh, MaterialRole.StationSlate,
                    new Vec3(0f, h * 0.5f - 0.004f, bodyMidZ + 0.02f), new Vec3(bodyW - 0.05f, 0.005f, bodyLen - 0.08f));
                for (int sx = -1; sx <= 1; sx += 2)
                {
                    AddBox(mesh, MaterialRole.AccentOrange,
                        new Vec3(sx * 0.24f, h * 0.5f - 0.002f, bodyStartZ + 0.06f), new Vec3(0.044f, 0.0035f, 0.024f));
                }
            }
            else
            {
                // Open-Top 1U Chassis Shell (bottom pan strictly inside side & rear walls -> zero coplanar flicker!)
                float bottomY = -h * 0.5f + wall * 0.5f + 0.003f; // -0.054 (top at -0.049)
                AddChamferedBox(mesh, MaterialRole.DarkMetal,
                    new Vec3(0f, bottomY, bodyStartZ + (bodyLen - wall) * 0.5f),
                    new Vec3(bodyW - wall * 2f + 0.002f, wall, bodyLen - wall + 0.002f), 0.002f);

                for (int sx = -1; sx <= 1; sx += 2)
                {
                    AddChamferedBox(mesh, MaterialRole.StationHull,
                        new Vec3(sx * (bodyW * 0.5f - wall * 0.5f), 0f, bodyMidZ), new Vec3(wall, h - 0.006f, bodyLen), 0.0025f);
                }
                AddChamferedBox(mesh, MaterialRole.StationSlate,
                    new Vec3(0f, 0f, depth - wall * 0.5f), new Vec3(bodyW - wall * 2f + 0.002f, h - 0.006f, wall), 0.0025f);

                BuildInternalMotherboard(mesh, populated);
            }

            // Side 1U rack-slide guide rails along left & right exterior
            for (int sx = -1; sx <= 1; sx += 2)
            {
                AddBox(mesh, MaterialRole.BrushedMetal,
                    new Vec3(sx * (bodyW * 0.5f + 0.003f), 0f, bodyMidZ), new Vec3(0.007f, 0.018f, bodyLen - 0.04f));
            }

            // ------------------------------------------------------------------
            // 3. Rear Exhaust Bulkhead & 1U Blind-Mate Backplane Dock (Y = 0!)
            // ------------------------------------------------------------------
            for (int sx = -1; sx <= 1; sx += 2)
            {
                float px = sx * 0.230f;
                AddBox(mesh, MaterialRole.DarkMetal,
                    new Vec3(px, -0.004f, depth + 0.001f), new Vec3(0.145f, 0.068f, 0.003f));
                AddBox(mesh, MaterialRole.RecessedDark,
                    new Vec3(px, -0.004f, depth + 0.0025f), new Vec3(0.125f, 0.050f, 0.002f));
            }

            // Center Rear Blind-Mate Backplane Dock aligned cleanly at Y = 0 (1U backplane socket!)
            // Pin tip at depth + 0.018 = +0.4160 in Rack Z, kissing Rack socket with 0.0mm overlap!
            AddChamferedBox(mesh, MaterialRole.DarkChassis,
                new Vec3(0f, 0f, depth + 0.0075f), new Vec3(0.16f, 0.048f, 0.015f), 0.003f);
            AddBox(mesh, MaterialRole.AccentOrange, new Vec3(-0.052f, 0f, depth + 0.0160f), new Vec3(0.042f, 0.014f, 0.004f));
            AddBox(mesh, MaterialRole.GoldContact,  new Vec3( 0.045f, 0f, depth + 0.0160f), new Vec3(0.055f, 0.012f, 0.004f));

            return mesh;
        }

        private static void BuildInternalMotherboard(MeshData mesh, bool populated)
        {
            float pcbY = MotherboardY; // -0.044 (8mm thick: -0.048 .. -0.040)

            // Main dark-green compact single-socket server motherboard PCB
            AddChamferedBox(mesh, MaterialRole.PcbGreen,
                new Vec3(0f, pcbY, 0.465f), new Vec3(0.648f, 0.008f, 0.668f), 0.0015f);

            // Front Internal Bay Assembly (Z = 0.022 .. 0.112) — 1-to-1 match with Front Faceplate!
            float bootCageX = -0.234f;
            float bootCageW = 0.130f;
            float bootCageD = 0.088f;
            float bootCageZ = 0.022f + bootCageD * 0.5f;
            AddChamferedBox(mesh, MaterialRole.StationSlate,
                new Vec3(bootCageX, -0.002f, bootCageZ), new Vec3(bootCageW, 0.088f, bootCageD), 0.003f);
            AddChamferedBox(mesh, MaterialRole.BrushedMetal,
                new Vec3(bootCageX, 0.044f, bootCageZ), new Vec3(bootCageW - 0.022f, 0.005f, bootCageD - 0.018f), 0.0015f);
            AddBox(mesh, MaterialRole.PcbGreen,
                new Vec3(bootCageX, -0.004f, 0.111f), new Vec3(bootCageW - 0.018f, 0.068f, 0.005f));
            AddBox(mesh, MaterialRole.CopperAccent,
                new Vec3(bootCageX, pcbY + 0.006f, 0.122f), new Vec3(0.044f, 0.004f, 0.022f));

            // 5x Compact 1U High-RPM Fan Modules (aligned concentrically behind the 5 front cooling cartridges!)
            float fanCarrierX = 0.070f;
            float fanCarrierW = 0.464f;
            float fanZ = 0.086f;
            AddChamferedBox(mesh, MaterialRole.DarkMetal,
                new Vec3(fanCarrierX, -0.041f, fanZ), new Vec3(fanCarrierW, 0.012f, 0.046f), 0.002f);
            AddChamferedBox(mesh, MaterialRole.StationSlate,
                new Vec3(-0.164f, -0.002f, 0.068f), new Vec3(0.009f, 0.094f, 0.092f), 0.002f);

            for (int f = 0; f < 5; f++)
            {
                float fx = -0.114f + f * 0.092f;
                AddChamferedBox(mesh, MaterialRole.StationSlate,
                    new Vec3(fx, 0.002f, fanZ), new Vec3(0.082f, 0.088f, 0.042f), 0.003f);
                AddCylinder(mesh, MaterialRole.RecessedDark, new Vec3(fx, 0.002f, fanZ), 0.028f, 0.044f, Axis3.Z, 14);
                AddBox(mesh, MaterialRole.DarkMetal, new Vec3(fx, 0.002f, fanZ + 0.0230f), new Vec3(0.054f, 0.006f, 0.0020f));
                AddBox(mesh, MaterialRole.DarkMetal, new Vec3(fx, 0.002f, fanZ + 0.0232f), new Vec3(0.006f, 0.054f, 0.0022f));
                AddCylinder(mesh, MaterialRole.BrushedMetal, new Vec3(fx, 0.002f, fanZ), 0.011f, 0.050f, Axis3.Z, 10);
                AddRoundedBox(mesh, MaterialRole.AccentOrange,
                    new Vec3(fx, 0.049f, fanZ), new Vec3(0.028f, 0.008f, 0.020f), 0.002f);
            }

            // VRM power delivery bar & dual slim 1U rear redundant PSUs (left & right, cleanly framing center fabric chipset)
            AddChamferedBox(mesh, MaterialRole.DarkMetal,
                new Vec3(0f, pcbY + 0.017f, 0.445f), new Vec3(0.320f, 0.026f, 0.024f), 0.0025f);
            AddBox(mesh, MaterialRole.CopperAccent,
                new Vec3(0f, pcbY + 0.006f, 0.445f), new Vec3(0.580f, 0.0035f, 0.010f));

            // Center Rear PCH Chipset + Onboard Fabric Mezzanine Card
            AddChamferedBox(mesh, MaterialRole.DarkChassis,
                new Vec3(0f, pcbY + 0.016f, 0.595f), new Vec3(0.130f, 0.024f, 0.130f), 0.003f);
            AddBox(mesh, MaterialRole.BrushedMetal,
                new Vec3(0f, pcbY + 0.029f, 0.595f), new Vec3(0.096f, 0.004f, 0.096f));
            AddChamferedBox(mesh, MaterialRole.DarkMetal,
                new Vec3(0f, pcbY + 0.014f, 0.735f), new Vec3(0.140f, 0.020f, 0.070f), 0.0025f);

            // Left & Right Low-Profile Slim 1U Redundant PSU Modules (visual 1U density cue — zero GPU bays!)
            for (int sx = -1; sx <= 1; sx += 2)
            {
                float px = sx * 0.230f;
                AddChamferedBox(mesh, MaterialRole.DarkMetal,
                    new Vec3(px, pcbY + 0.042f, 0.665f), new Vec3(0.148f, 0.076f, 0.250f), 0.0035f);
                AddChamferedBox(mesh, MaterialRole.BrushedMetal,
                    new Vec3(px, pcbY + 0.082f, 0.665f), new Vec3(0.126f, 0.005f, 0.220f), 0.002f);
                AddBox(mesh, MaterialRole.AccentOrange,
                    new Vec3(px, pcbY + 0.070f, 0.540f), new Vec3(0.048f, 0.010f, 0.006f));
                AddBox(mesh, MaterialRole.CopperAccent,
                    new Vec3(px, pcbY + 0.006f, 0.492f), new Vec3(0.016f, 0.0035f, 0.100f));
            }

            // ------------------------------------------------------------------
            // 1x Center CPU Socket (Slot 0)
            // ------------------------------------------------------------------
            Vec3 cpu = CpuSlotPositions[0];
            AddChamferedBox(mesh, MaterialRole.DarkMetal,
                new Vec3(cpu.X, pcbY + 0.0070f, cpu.Z), new Vec3(0.132f, 0.008f, 0.132f), 0.0025f);
            AddBox(mesh, MaterialRole.GoldContact,
                new Vec3(cpu.X, pcbY + 0.0110f, cpu.Z), new Vec3(0.104f, 0.0020f, 0.104f));
            AddBox(mesh, MaterialRole.BrushedMetal,
                new Vec3(cpu.X - 0.066f, pcbY + 0.013f, cpu.Z), new Vec3(0.010f, 0.006f, 0.128f));
            AddBox(mesh, MaterialRole.BrushedMetal,
                new Vec3(cpu.X + 0.066f, pcbY + 0.013f, cpu.Z), new Vec3(0.010f, 0.006f, 0.128f));

            // ------------------------------------------------------------------
            // 4x ECC RAM DIMM Slots (2 left + 2 right at generous 44mm pitch!)
            // ------------------------------------------------------------------
            for (int r = 0; r < RamSlotPositions.Length; r++)
            {
                Vec3 rp = RamSlotPositions[r];
                AddChamferedBox(mesh, MaterialRole.DarkChassis,
                    new Vec3(rp.X, pcbY + 0.009f, rp.Z), new Vec3(0.018f, 0.014f, 0.194f), 0.002f);
                AddBox(mesh, MaterialRole.RecessedDark,
                    new Vec3(rp.X, pcbY + 0.015f, rp.Z), new Vec3(0.006f, 0.005f, 0.178f));
                AddBox(mesh, MaterialRole.AccentOrange, new Vec3(rp.X, pcbY + 0.014f, rp.Z - 0.098f), new Vec3(0.016f, 0.018f, 0.012f));
                AddBox(mesh, MaterialRole.AccentOrange, new Vec3(rp.X, pcbY + 0.014f, rp.Z + 0.098f), new Vec3(0.016f, 0.018f, 0.012f));
            }

            // Optional Populated Preview: drop 1 T4 CPU (tallest worst-case!) + 4 RAM sticks into the sockets!
            if (populated)
            {
                MeshData cpuMesh = ComponentItemsModel.BuildCpu(true, tier: 4);
                mesh.Append(cpuMesh, new Vec3(cpu.X, cpu.Y + 0.001f, cpu.Z));

                MeshData ramMesh = ComponentItemsModel.BuildRamStick(tier: 2);
                for (int r = 0; r < RamSlotPositions.Length; r++)
                {
                    Vec3 rp = RamSlotPositions[r];
                    mesh.Append(ramMesh, new Vec3(rp.X, rp.Y + 0.001f, rp.Z));
                }
            }
        }
    }
}
