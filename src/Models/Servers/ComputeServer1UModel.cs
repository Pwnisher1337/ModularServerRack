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
            // 1. Flush Machined 1U Front Bezel, Rack Ears & Pull Handles
            //    Built around a true 10mm-deep inward recess (Z = 0.000 .. +0.010)
            //    instead of protruding boxes glued onto a flat wall.
            // ------------------------------------------------------------------
            float faceThick = 0.022f;
            float earSpanX = (earW - bodyW) * 0.5f + 0.010f; // 48mm total: 38mm exposed + 10mm tucked inside body
            for (int sx = -1; sx <= 1; sx += 2)
            {
                float earX = sx * (earW * 0.5f - earSpanX * 0.5f);
                AddChamferedBox(mesh, MaterialRole.BrushedMetal,
                    new Vec3(earX, 0f, RackSpecs.ServerEarCenterZ), new Vec3(earSpanX, h - 0.006f, RackSpecs.ServerEarDepth), 0.002f);

                AddHexBolt(mesh, MaterialRole.DarkMetal, new Vec3(sx * (earW * 0.5f - 0.018f),  0.032f, 0.001f), Axis3.Z, -1f, 0.0055f, 0.005f);
                AddHexBolt(mesh, MaterialRole.DarkMetal, new Vec3(sx * (earW * 0.5f - 0.018f), -0.032f, 0.001f), Axis3.Z, -1f, 0.0055f, 0.005f);

                // Slim 1U steel pull handle on left & right bezel stiles
                AddPullHandle(mesh, MaterialRole.BrushedMetal,
                    new Vec3(sx * (bodyW * 0.5f - 0.022f), -0.002f, 0f),
                    h * 0.64f, 0.028f, 0.011f, true, RackSpecs.FrontSign);
            }

            // Single-piece watertight StationSlate flush bezel surround (32 tris, zero corner chamfer clashes!) + inset backing plate
            const float stileW = 0.042f; // Left & right bezel stiles framing cavity X in [-0.306 .. +0.306]
            float innerSpanW = bodyW - stileW * 2f; // 0.612m
            AddHollowFrameZ(mesh, MaterialRole.StationSlate,
                outerMinX: -bodyW * 0.5f,          outerMaxX: bodyW * 0.5f,
                outerMinY: -h * 0.5f,              outerMaxY: h * 0.5f,
                innerMinX: -innerSpanW * 0.5f,     innerMaxX: innerSpanW * 0.5f,
                innerMinY: -0.044f,                innerMaxY: 0.036f,
                zFront: 0f,                        zBack: 0.012f);
            AddBox(mesh, MaterialRole.StationSlate,
                new Vec3(0f, 0f, 0.016f), new Vec3(bodyW - 0.004f, h - 0.004f, 0.012f));

            // Top PaintableHull accent rail + recessed LabelPlate (left) + Top-Right Status Pill (aligned to 2U & Network 1U!)
            float topRailY = 0.050f;
            AddChamferedBox(mesh, MaterialRole.PaintableHull,
                new Vec3(0f, topRailY, 0.0008f), new Vec3(bodyW - 0.068f, 0.018f, 0.0076f), 0.002f);
            AddBox(mesh, MaterialRole.LabelPlate,
                new Vec3(-0.220f, topRailY, -0.0035f), new Vec3(0.165f, 0.014f, 0.003f));

            AddBox(mesh, MaterialRole.DarkChassis,
                new Vec3(0.236f, topRailY, -0.0032f), new Vec3(0.136f, 0.016f, 0.0044f));
            AddChamferedBox(mesh, MaterialRole.BrushedMetal,
                new Vec3(0.188f, topRailY, -0.0056f), new Vec3(0.024f, 0.010f, 0.0056f), 0.0018f);
            AddPilotLamp(mesh, MaterialRole.DarkMetal, MaterialRole.LedGreen, new Vec3(0.234f, topRailY, -0.0054f), 0.0048f, RackSpecs.FrontSign, 12);
            AddPilotLamp(mesh, MaterialRole.DarkMetal, MaterialRole.LedCyan,  new Vec3(0.256f, topRailY, -0.0054f), 0.0048f, RackSpecs.FrontSign, 12);
            AddPilotLamp(mesh, MaterialRole.DarkMetal, MaterialRole.LedAmber, new Vec3(0.278f, topRailY, -0.0054f), 0.0048f, RackSpecs.FrontSign, 12);

            // Grounded DarkMetal lower bezel trim + single subtle enterprise asset tag (right)
            float botRailY = -0.054f;
            AddBox(mesh, MaterialRole.DarkMetal,
                new Vec3(0f, botRailY, 0.0008f), new Vec3(bodyW - 0.068f, 0.010f, 0.0056f));
            AddBox(mesh, MaterialRole.AccentOrange,
                new Vec3(0.236f, botRailY, -0.0024f), new Vec3(0.052f, 0.007f, 0.0040f));

            // ------------------------------------------------------------------
            // Flush Recessed Middle Band (Y = -0.004, H = 0.080m, Z = +0.001..+0.009):
            //   - Far Left: Flush 2.5" OS/Hypervisor Boot NVMe Bay (zero protruding stack)
            //   - Center-Right: Twin Wide Armored Horizontal Louver Intake Bays
            // ------------------------------------------------------------------
            float bandY = -0.004f;
            float cavH = 0.078f;

            // Deep dead-matte shadow cavity embedded 0.4mm into backing plate (0mm floating gap!)
            AddBox(mesh, MaterialRole.RecessedDark,
                new Vec3(0f, bandY, 0.0091f), new Vec3(innerSpanW - 0.004f, cavH - 0.004f, 0.0026f));

            // Structural vertical divider recessed 1mm behind Z=0 bezel frame (zero coplanar Z=0 T-junction!)
            const float bootDivX = -0.170f;
            AddBox(mesh, MaterialRole.StationSlate,
                new Vec3(bootDivX, bandY, 0.0058f), new Vec3(0.014f, cavH + 0.004f, 0.0096f));

            // Left Flush 2.5" OS Boot NVMe Carrier (X = -0.241, recessed cleanly inside flush front plane)
            float bootX = -0.241f;
            float bootW = 0.118f;
            float bootH = 0.062f;
            AddChamferedBox(mesh, MaterialRole.DarkChassis,
                new Vec3(bootX, bandY, 0.0048f), new Vec3(bootW, bootH, 0.0064f), 0.0020f);
            AddBox(mesh, MaterialRole.RecessedDark,
                new Vec3(bootX + 0.007f, bandY + 0.012f, 0.0022f), new Vec3(0.078f, 0.012f, 0.0032f));
            // Clean machined brushed-metal horizontal latch bar + compact left release tab (AddBox saves 64 thin-chamfer tris!)
            AddBox(mesh, MaterialRole.BrushedMetal,
                new Vec3(bootX + 0.007f, bandY - 0.014f, 0.0014f), new Vec3(0.078f, 0.009f, 0.0042f));
            AddBox(mesh, MaterialRole.DarkMetal,
                new Vec3(bootX - 0.044f, bandY, 0.0018f), new Vec3(0.012f, 0.044f, 0.0044f));

            // Center-Right Twin Wide Horizontal Louver Intake Bays (X in [-0.163 .. +0.306], symmetric 5mm reveals!)
            const float spineX = 0.070f;
            AddBox(mesh, MaterialRole.StationSlate,
                new Vec3(spineX, bandY, 0.0058f), new Vec3(0.018f, cavH + 0.004f, 0.0096f));
            AddBox(mesh, MaterialRole.BrushedMetal,
                new Vec3(spineX, bandY, 0.0005f), new Vec3(0.005f, cavH - 0.012f, 0.0024f));

            float[] bayXs = { -0.051f, 0.1925f };
            const float bayW = 0.214f;
            for (int b = 0; b < bayXs.Length; b++)
            {
                float bx = bayXs[b];
                AddBox(mesh, MaterialRole.DarkMetal,
                    new Vec3(bx, bandY, 0.0070f), new Vec3(0.010f, cavH - 0.008f, 0.0024f));

                // 3 bold flush horizontal armored louvers (AddBox saves 192 sub-5mm chamfer tris!)
                for (int l = -1; l <= 1; l++)
                {
                    AddBox(mesh, MaterialRole.StationHull,
                        new Vec3(bx, bandY + l * 0.020f, 0.0038f),
                        new Vec3(bayW, 0.0085f, 0.0046f));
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
                AddChamferedBox(mesh, MaterialRole.StationHull,
                    new Vec3(0f, 0f, bodyMidZ), new Vec3(bodyW, h - 0.006f, bodyLen), 0.005f);

                // Top removable service cover seam plate + flush machined steel quick-release latches
                AddBox(mesh, MaterialRole.StationSlate,
                    new Vec3(0f, h * 0.5f - 0.004f, bodyMidZ + 0.02f), new Vec3(bodyW - 0.05f, 0.005f, bodyLen - 0.08f));
                for (int sx = -1; sx <= 1; sx += 2)
                {
                    AddBox(mesh, MaterialRole.BrushedMetal,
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

            // Side 1U rack-slide guide rails along left & right exterior (outer |X| = 0.35325 < 0.3540 Rack opening!)
            for (int sx = -1; sx <= 1; sx += 2)
            {
                AddBox(mesh, MaterialRole.BrushedMetal,
                    new Vec3(sx * (bodyW * 0.5f + 0.0025f), 0f, bodyMidZ), new Vec3(0.0055f, 0.018f, bodyLen - 0.04f));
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
            float pcbY = MotherboardY;       // -0.044 (8mm thick: -0.048 .. -0.040)
            float pcbTopY = pcbY + 0.004f;   // -0.040

            // Main dark-green compact single-socket server motherboard PCB grounded 1mm into bottom pan (-0.050 .. -0.040!)
            AddChamferedBox(mesh, MaterialRole.PcbGreen,
                new Vec3(0f, pcbY - 0.001f, 0.465f), new Vec3(0.648f, 0.010f, 0.668f), 0.0015f);
            for (int sx = -1; sx <= 1; sx += 2)
            {
                AddBox(mesh, MaterialRole.DarkMetal,
                    new Vec3(sx * 0.321f, pcbTopY + 0.002f, 0.465f), new Vec3(0.006f, 0.004f, 0.654f));
            }
            AddBox(mesh, MaterialRole.DarkMetal,
                new Vec3(0f, pcbTopY + 0.002f, 0.796f), new Vec3(0.634f, 0.004f, 0.006f));

            // ------------------------------------------------------------------
            // 1. Front Internal Bay Assembly (Z = 0.022 .. 0.112, grounded 1mm into bottom pan!)
            // ------------------------------------------------------------------
            float bootCageX = -0.234f;
            float bootCageW = 0.130f;
            float bootCageD = 0.088f;
            float bootCageZ = 0.022f + bootCageD * 0.5f;
            AddChamferedBox(mesh, MaterialRole.StationSlate,
                new Vec3(bootCageX, -0.0035f, bootCageZ), new Vec3(bootCageW, 0.093f, bootCageD), 0.003f);
            // Machined brushed-metal lid with 3 recessed dark vent channels (AddBox saves 32 thin-chamfer tris!)
            AddBox(mesh, MaterialRole.BrushedMetal,
                new Vec3(bootCageX, 0.0450f, bootCageZ), new Vec3(bootCageW - 0.018f, 0.004f, bootCageD - 0.014f));
            for (int v = -1; v <= 1; v++)
            {
                AddBox(mesh, MaterialRole.RecessedDark,
                    new Vec3(bootCageX, 0.0478f, bootCageZ + v * 0.018f), new Vec3(bootCageW - 0.040f, 0.0020f, 0.007f));
            }
            // Rear mini NVMe backplane PCB + seated connector header + copper data feed onto motherboard
            AddBox(mesh, MaterialRole.PcbGreen,
                new Vec3(bootCageX, -0.004f, 0.111f), new Vec3(bootCageW - 0.018f, 0.068f, 0.005f));
            AddBox(mesh, MaterialRole.DarkChassis,
                new Vec3(bootCageX, pcbTopY + 0.0085f, 0.117f), new Vec3(0.058f, 0.019f, 0.012f));
            AddBox(mesh, MaterialRole.CopperAccent,
                new Vec3(bootCageX, pcbTopY + 0.002f, 0.136f), new Vec3(0.036f, 0.004f, 0.026f));

            // 5x Compact 1U High-RPM Modular Fan Bank (carrier grounded 1mm into bottom pan!)
            float fanCarrierX = 0.070f;
            float fanCarrierW = 0.464f;
            float fanZ = 0.086f;
            AddChamferedBox(mesh, MaterialRole.DarkMetal,
                new Vec3(fanCarrierX, -0.043f, fanZ), new Vec3(fanCarrierW, 0.014f, 0.046f), 0.002f);
            AddChamferedBox(mesh, MaterialRole.StationSlate,
                new Vec3(-0.164f, -0.002f, 0.068f), new Vec3(0.009f, 0.094f, 0.092f), 0.002f);

            for (int f = 0; f < 5; f++)
            {
                float fx = -0.114f + f * 0.092f;
                AddChamferedBox(mesh, MaterialRole.StationSlate,
                    new Vec3(fx, 0.002f, fanZ), new Vec3(0.082f, 0.088f, 0.042f), 0.003f);
                AddCylinder(mesh, MaterialRole.RecessedDark, new Vec3(fx, 0.002f, fanZ), 0.029f, 0.045f, Axis3.Z, 14);
                // Front & rear staggered stator cross-struts + proud brushed center hub
                for (int sz = -1; sz <= 1; sz += 2)
                {
                    float strutZ = fanZ + sz * 0.0235f;
                    AddBox(mesh, MaterialRole.DarkMetal, new Vec3(fx, 0.002f, strutZ), new Vec3(0.056f, 0.005f, 0.0018f));
                    AddBox(mesh, MaterialRole.DarkMetal, new Vec3(fx, 0.002f, strutZ + sz * 0.0005f), new Vec3(0.005f, 0.056f, 0.0018f));
                }
                AddCylinder(mesh, MaterialRole.BrushedMetal, new Vec3(fx, 0.002f, fanZ), 0.011f, 0.052f, Axis3.Z, 10);
                // Sleek machined brushed-metal hot-swap pull tab with recessed dark grip (replaces chunky orange block)
                AddChamferedBox(mesh, MaterialRole.BrushedMetal,
                    new Vec3(fx, 0.049f, fanZ), new Vec3(0.036f, 0.007f, 0.018f), 0.0016f);
                AddBox(mesh, MaterialRole.DarkMetal,
                    new Vec3(fx, 0.0535f, fanZ), new Vec3(0.020f, 0.0020f, 0.008f));
            }

            // ------------------------------------------------------------------
            // 2. Left & Right Motherboard Wings (fills previously empty 1U PCB zones!)
            //    Left Wing: Storage HBA Controller + Dual M.2 NVMe 2280 Sleds + Filter Caps
            //    Right Wing: BMC Management ASIC + Telemetry Header + CMOS Coin Battery + Low-Profile PCIe x16 Slot
            // ------------------------------------------------------------------
            // Left Wing (X in [-0.312 .. -0.186], Z in [0.145 .. 0.425])
            AddFinnedSink1U(mesh, -0.250f, pcbTopY, 0.178f, width: 0.078f, height: 0.020f, depth: 0.054f, fins: 4);
            AddM2Carrier1U(mesh, -0.250f, pcbTopY, 0.264f, width: 0.118f, depth: 0.040f);
            AddM2Carrier1U(mesh, -0.250f, pcbTopY, 0.326f, width: 0.118f, depth: 0.040f);
            AddBox(mesh, MaterialRole.CopperAccent,
                new Vec3(-0.188f, pcbTopY + 0.0018f, 0.295f), new Vec3(0.007f, 0.0036f, 0.150f));
            for (int k = 0; k < 4; k++)
            {
                AddCylinder(mesh, MaterialRole.BrushedMetal,
                    new Vec3(-0.298f + k * 0.026f, pcbTopY + 0.009f, 0.392f), 0.0075f, 0.018f, Axis3.Y, 10);
            }

            // Right Wing (X in [+0.186 .. +0.312], Z in [0.138 .. 0.425])
            AddBox(mesh, MaterialRole.DarkMetal,
                new Vec3(0.246f, pcbTopY + 0.005f, 0.142f), new Vec3(0.096f, 0.010f, 0.014f));
            AddBox(mesh, MaterialRole.GoldContact,
                new Vec3(0.246f, pcbTopY + 0.0110f, 0.142f), new Vec3(0.076f, 0.0020f, 0.007f));
            AddFinnedSink1U(mesh, 0.246f, pcbTopY, 0.194f, width: 0.080f, height: 0.020f, depth: 0.060f, fins: 4);
            // Iconic CR2032 CMOS lithium battery holder + TPM 2.0 security IC
            AddCylinder(mesh, MaterialRole.DarkChassis, new Vec3(0.284f, pcbTopY + 0.0045f, 0.272f), 0.020f, 0.009f, Axis3.Y, 14);
            AddCylinder(mesh, MaterialRole.BrushedMetal, new Vec3(0.284f, pcbTopY + 0.0105f, 0.272f), 0.015f, 0.003f, Axis3.Y, 14);
            AddChamferedBox(mesh, MaterialRole.DarkChassis,
                new Vec3(0.222f, pcbTopY + 0.006f, 0.272f), new Vec3(0.036f, 0.012f, 0.036f), 0.0015f);
            // Low-Profile Horizontal PCIe x16 Mezzanine/HBA Expansion Slot + grounded brushed steel side shield!
            AddChamferedBox(mesh, MaterialRole.DarkChassis,
                new Vec3(0.238f, pcbTopY + 0.008f, 0.362f), new Vec3(0.118f, 0.016f, 0.020f), 0.0018f);
            AddBox(mesh, MaterialRole.RecessedDark,
                new Vec3(0.238f, pcbTopY + 0.0156f, 0.362f), new Vec3(0.104f, 0.0020f, 0.007f));
            AddBox(mesh, MaterialRole.BrushedMetal,
                new Vec3(0.238f, pcbTopY + 0.007f, 0.3515f), new Vec3(0.114f, 0.014f, 0.003f));
            AddBox(mesh, MaterialRole.CopperAccent,
                new Vec3(0.188f, pcbTopY + 0.0018f, 0.295f), new Vec3(0.007f, 0.0036f, 0.150f));

            // ------------------------------------------------------------------
            // 3. Multi-Phase Front & Rear CPU VRM Arrays + Copper Power Distribution Busbar
            // ------------------------------------------------------------------
            // Front CPU VRM (between fan bank at Z=0.107 and CPU socket front at Z=0.244, inside X=[-0.072..+0.072])
            AddFinnedSink1U(mesh, 0f, pcbTopY, 0.186f, width: 0.124f, height: 0.024f, depth: 0.024f, fins: 6);
            for (int k = -2; k <= 2; k++)
            {
                AddBox(mesh, MaterialRole.DarkMetal,
                    new Vec3(k * 0.022f, pcbTopY + 0.0055f, 0.214f), new Vec3(0.014f, 0.011f, 0.012f));
                AddCylinder(mesh, MaterialRole.BrushedMetal,
                    new Vec3(k * 0.022f, pcbTopY + 0.0085f, 0.158f), 0.0065f, 0.017f, Axis3.Y, 10);
            }

            // Rear Main VRM Heatsink Wall + Discrete Power Chokes + Full-Width 12V Copper Busbar
            AddFinnedSink1U(mesh, 0f, pcbTopY, 0.452f, width: 0.296f, height: 0.028f, depth: 0.026f, fins: 11);
            for (int k = -5; k <= 5; k++)
            {
                AddBox(mesh, MaterialRole.DarkMetal,
                    new Vec3(k * 0.025f, pcbTopY + 0.0055f, 0.428f), new Vec3(0.014f, 0.011f, 0.011f));
            }
            AddBox(mesh, MaterialRole.CopperAccent,
                new Vec3(0f, pcbTopY + 0.0020f, 0.474f), new Vec3(0.560f, 0.004f, 0.012f));

            // ------------------------------------------------------------------
            // 4. Rear Center PCH Chipset + Split Power Distribution Bridge & OCP 3.0 Fabric Mezzanine
            // ------------------------------------------------------------------
            AddFinnedSink1U(mesh, 0f, pcbTopY, 0.568f, width: 0.124f, height: 0.026f, depth: 0.106f, fins: 6);
            for (int sx = -1; sx <= 1; sx += 2)
            {
                for (int k = -1; k <= 1; k++)
                {
                    AddCylinder(mesh, MaterialRole.BrushedMetal,
                        new Vec3(sx * 0.092f, pcbTopY + 0.009f, 0.568f + k * 0.030f), 0.0075f, 0.018f, Axis3.Y, 10);
                }
            }

            // Rear Left-Center Power Distribution Bridge (PDB) feeding the rear Blind-Mate Backplane Dock
            AddChamferedBox(mesh, MaterialRole.DarkChassis,
                new Vec3(-0.068f, pcbTopY + 0.014f, 0.718f), new Vec3(0.114f, 0.028f, 0.110f), 0.0025f);
            AddBox(mesh, MaterialRole.CopperAccent,
                new Vec3(-0.068f, pcbTopY + 0.0295f, 0.718f), new Vec3(0.088f, 0.0030f, 0.020f));
            AddBox(mesh, MaterialRole.CopperAccent,
                new Vec3(-0.068f, pcbTopY + 0.0295f, 0.752f), new Vec3(0.088f, 0.0030f, 0.016f));
            for (int k = -1; k <= 1; k++)
            {
                AddBox(mesh, MaterialRole.DarkMetal,
                    new Vec3(-0.068f + k * 0.030f, pcbTopY + 0.032f, 0.684f), new Vec3(0.018f, 0.008f, 0.018f));
            }

            // Rear Right-Center Elevated OCP 3.0 Dual-Port Fabric Mezzanine Card
            AddChamferedBox(mesh, MaterialRole.DarkMetal,
                new Vec3(0.068f, pcbTopY + 0.006f, 0.718f), new Vec3(0.114f, 0.012f, 0.110f), 0.0018f);
            AddBox(mesh, MaterialRole.PcbGreen,
                new Vec3(0.068f, pcbTopY + 0.014f, 0.718f), new Vec3(0.106f, 0.004f, 0.102f));
            AddFinnedSink1U(mesh, 0.068f, pcbTopY + 0.016f, 0.710f, width: 0.080f, height: 0.018f, depth: 0.068f, fins: 4);
            AddBox(mesh, MaterialRole.GoldContact,
                new Vec3(0.068f, pcbTopY + 0.0180f, 0.762f), new Vec3(0.084f, 0.004f, 0.010f));

            // ------------------------------------------------------------------
            // 5. Left & Right Low-Profile 1U Hot-Swap Redundant PSU Cages (Vented Enterprise Modules!)
            // ------------------------------------------------------------------
            for (int sx = -1; sx <= 1; sx += 2)
            {
                float px = sx * 0.230f;
                // Armored StationSlate PSU enclosure housing
                AddChamferedBox(mesh, MaterialRole.StationSlate,
                    new Vec3(px, pcbY + 0.042f, 0.665f), new Vec3(0.148f, 0.076f, 0.250f), 0.0035f);
                // Machined brushed-metal top cover plate + 4 recessed dark exhaust vent channels (AddBox saves 64 tris!)
                AddBox(mesh, MaterialRole.BrushedMetal,
                    new Vec3(px, pcbY + 0.0825f, 0.665f), new Vec3(0.126f, 0.005f, 0.224f));
                for (int v = 0; v < 4; v++)
                {
                    AddBox(mesh, MaterialRole.RecessedDark,
                        new Vec3(px, pcbY + 0.0860f, 0.592f + v * 0.048f), new Vec3(0.098f, 0.0020f, 0.016f));
                }
                // Sleek front-top brushed extraction bail latch (replaces toy orange sticker)
                AddChamferedBox(mesh, MaterialRole.DarkMetal,
                    new Vec3(px, pcbY + 0.074f, 0.538f), new Vec3(0.056f, 0.012f, 0.008f), 0.0018f);
                AddBox(mesh, MaterialRole.BrushedMetal,
                    new Vec3(px, pcbY + 0.074f, 0.532f), new Vec3(0.038f, 0.006f, 0.004f));
                // Front PCB Power Distribution Edge Header + Twin Heavy Copper 12V Busbars into VRM Rail
                AddChamferedBox(mesh, MaterialRole.DarkChassis,
                    new Vec3(px, pcbTopY + 0.012f, 0.532f), new Vec3(0.086f, 0.024f, 0.018f), 0.002f);
                AddBox(mesh, MaterialRole.GoldContact,
                    new Vec3(px, pcbTopY + 0.0255f, 0.532f), new Vec3(0.064f, 0.003f, 0.008f));
                AddBox(mesh, MaterialRole.CopperAccent,
                    new Vec3(px - 0.018f, pcbTopY + 0.0022f, 0.502f), new Vec3(0.014f, 0.0044f, 0.056f));
                AddBox(mesh, MaterialRole.CopperAccent,
                    new Vec3(px + 0.018f, pcbTopY + 0.0022f, 0.502f), new Vec3(0.014f, 0.0044f, 0.056f));
            }

            // ------------------------------------------------------------------
            // 6. 1x Center CPU Socket (Slot 0 — exact slot height preserved!)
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
            // 7. 4x ECC RAM DIMM Slots (Machined BrushedMetal Ejector Latches + flush dark channel!)
            // ------------------------------------------------------------------
            for (int r = 0; r < RamSlotPositions.Length; r++)
            {
                Vec3 rp = RamSlotPositions[r];
                AddChamferedBox(mesh, MaterialRole.DarkChassis,
                    new Vec3(rp.X, pcbY + 0.009f, rp.Z), new Vec3(0.018f, 0.014f, 0.194f), 0.002f);
                AddBox(mesh, MaterialRole.RecessedDark,
                    new Vec3(rp.X, pcbY + 0.0156f, rp.Z), new Vec3(0.006f, 0.0020f, 0.178f));
                AddBox(mesh, MaterialRole.BrushedMetal, new Vec3(rp.X, pcbY + 0.014f, rp.Z - 0.099f), new Vec3(0.014f, 0.016f, 0.008f));
                AddBox(mesh, MaterialRole.BrushedMetal, new Vec3(rp.X, pcbY + 0.014f, rp.Z + 0.099f), new Vec3(0.014f, 0.016f, 0.008f));
            }

            // Optional Populated Preview: drop 1 T4 CPU (tallest worst-case!) + 4 RAM sticks at exact runtime slot positions!
            if (populated)
            {
                MeshData cpuMesh = ComponentItemsModel.BuildCpu(true, tier: 4);
                mesh.Append(cpuMesh, cpu);

                MeshData ramMesh = ComponentItemsModel.BuildRamStick(tier: 2);
                for (int r = 0; r < RamSlotPositions.Length; r++)
                {
                    mesh.Append(ramMesh, RamSlotPositions[r]);
                }
            }
        }

        private static void AddFinnedSink1U(MeshData mesh, float cx, float baseY, float cz, float width, float height, float depth, int fins)
        {
            float baseH = height * 0.45f;
            float finH = height - baseH;
            AddChamferedBox(mesh, MaterialRole.DarkMetal,
                new Vec3(cx, baseY + baseH * 0.5f, cz), new Vec3(width, baseH, depth), 0.0018f);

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

        private static void AddM2Carrier1U(MeshData mesh, float cx, float pcbTopY, float cz, float width, float depth)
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
