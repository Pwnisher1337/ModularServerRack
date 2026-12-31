using System;
using ProcMeshKit;
using static ProcMeshKit.IndustrialPrimitives;

namespace ModularServerRack.Models
{
    public enum BladeModelKind
    {
        Standard = 0, // S1: 1 CPU, 8 RAM, 0 GPU (Balanced Density)
        Heavy    = 1, // H2: 2 CPU, 16 RAM, 0 GPU (Tandem Dual-Socket Density Apex)
        Gpu      = 2  // G1: 1 CPU, 4 RAM, 1 GPU on 90-degree Horizontal PCIe x16 Riser
    }

    /// <summary>
    /// Twin-Node Hot-Swap Compute Blade cartridge (326mm W x 106mm H x 770mm D) shared across
    /// all 3 interchangeable blade architectures (S1 Standard, H2 Heavy, G1 GPU Riser).
    /// Industrial stealth grayscale aerospace-server styling: heavy flush-machined vertical
    /// cam-lock ejector lever (no spindly wire handle!), deep armored high-CFM intake scoops,
    /// and distinct structural grille silhouettes per blade class.
    /// Origin: Front bezel center at (0, 0, 0) facing -Z; chassis body extends +Z (0 .. +0.770m).
    /// </summary>
    public static class ComputeBladeModel
    {
        public const float GpuRiserRollDegrees = 90f; // +90 deg around Z: GPU shroud faces straight +Y up!

        private static readonly float[] Bank8RamXs =
        {
            -0.144f, -0.120f, -0.096f, -0.072f,
             0.072f,  0.096f,  0.120f,  0.144f
        };

        private static readonly float[] Bank4RamXs =
        {
            -0.120f, -0.082f,
             0.082f,  0.120f
        };

        public static Vec3[] GetCpuSlotPositions(BladeModelKind kind)
        {
            float y = RackSpecs.BladeFloorLocalY + 0.004f;
            switch (kind)
            {
                case BladeModelKind.Heavy:
                    return new[]
                    {
                        new Vec3(0f, y, 0.215f), // Front CPU 1
                        new Vec3(0f, y, 0.505f)  // Rear CPU 2
                    };
                case BladeModelKind.Gpu:
                    return new[] { new Vec3(0f, y, 0.205f) };
                case BladeModelKind.Standard:
                default:
                    return new[] { new Vec3(0f, y, 0.295f) };
            }
        }

        public static Vec3[] GetRamSlotPositions(BladeModelKind kind)
        {
            float y = RackSpecs.BladeFloorLocalY + 0.002f;
            switch (kind)
            {
                case BladeModelKind.Heavy:
                {
                    var arr = new Vec3[16];
                    for (int i = 0; i < 8; i++) arr[i] = new Vec3(Bank8RamXs[i], y, 0.215f);
                    for (int i = 0; i < 8; i++) arr[8 + i] = new Vec3(Bank8RamXs[i], y, 0.505f);
                    return arr;
                }
                case BladeModelKind.Gpu:
                {
                    var arr = new Vec3[4];
                    for (int i = 0; i < 4; i++) arr[i] = new Vec3(Bank4RamXs[i], y, 0.205f);
                    return arr;
                }
                case BladeModelKind.Standard:
                default:
                {
                    var arr = new Vec3[8];
                    for (int i = 0; i < 8; i++) arr[i] = new Vec3(Bank8RamXs[i], y, 0.295f);
                    return arr;
                }
            }
        }

        public static Vec3[] GetGpuSlotPositions(BladeModelKind kind)
        {
            if (kind != BladeModelKind.Gpu)
                return Array.Empty<Vec3>();

            // Riser PCB sits at X = +0.072; card rotated +90 deg around Z extends X in [-0.076 .. +0.068],
            // Y in [-0.032 .. +0.024] (12mm above floor, 26mm below closed top lid!), Z in [0.390 .. 0.700].
            return new[] { new Vec3(0.068f, RackSpecs.BladeFloorLocalY + 0.036f, 0.545f) };
        }

        /// <summary>
        /// Cohesive grayscale value-step metal tone per blade class (zero distracting neon/bright colors):
        ///   - S1 Standard: matte StationHull cool light steel
        ///   - G1 GPU Riser: machined BrushedMetal shroud armor
        ///   - H2 Heavy:    stealth DarkChassis deep gunmetal armor
        /// </summary>
        public static MaterialRole GetAccentRole(BladeModelKind kind)
        {
            switch (kind)
            {
                case BladeModelKind.Heavy: return MaterialRole.DarkChassis;
                case BladeModelKind.Gpu:   return MaterialRole.BrushedMetal;
                default:                   return MaterialRole.StationHull;
            }
        }

        public static MeshData Build(BladeModelKind kind, bool openLid = false, bool populatedHardware = false, int previewTier = 3)
        {
            string kindTag = kind == BladeModelKind.Heavy ? "H2" : (kind == BladeModelKind.Gpu ? "G1" : "S1");
            string name = openLid
                ? (populatedHardware ? $"Blade_{kindTag}_Open_Populated" : $"Blade_{kindTag}_Open")
                : $"Blade_{kindTag}_Closed";
            var mesh = new MeshData(name);

            float w = RackSpecs.BladeWidth;   // 0.326
            float h = RackSpecs.BladeHeight;  // 0.106
            float d = RackSpecs.BladeDepth;   // 0.770
            float hw = w * 0.5f;              // 0.163
            float hh = h * 0.5f;              // 0.053
            MaterialRole trimRole = GetAccentRole(kind);

            // ------------------------------------------------------------------
            // 1. Heavy Armored Front Bezel (Z = 0.000 .. 0.024)
            //    Stealth grayscale chassis + full-height machined cam-lock lever +
            //    deep-set aggressive high-CFM intake scoops (zero wire handles!).
            // ------------------------------------------------------------------
            const float bezelDepth = 0.024f;
            float bezelW = w - 0.004f; // 0.322
            float bezelH = h - 0.004f; // 0.102

            // Core armored bezel block (DarkChassis on H2 for extra stealth heft; StationSlate on S1/G1)
            MaterialRole bezelCore = kind == BladeModelKind.Heavy ? MaterialRole.DarkChassis : MaterialRole.StationSlate;
            AddChamferedBox(mesh, bezelCore,
                new Vec3(0f, 0f, bezelDepth * 0.5f), new Vec3(bezelW, bezelH, bezelDepth), 0.003f);

            // Upper & lower armored brow lips framing the deep intake face between left cam-lock & right bolster
            float spanMidX = 0.0055f; // exact midpoint between left cam-lock (-0.136) and right bolster (+0.147)
            float spanW    = 0.277f;  // -0.133 .. +0.144
            float topBarY  = hh - 0.017f; // +0.036
            float botLipY  = -hh + 0.007f; // -0.046
            AddChamferedBox(mesh, MaterialRole.DarkMetal,
                new Vec3(spanMidX, botLipY, -0.0018f), new Vec3(spanW + 0.002f, 0.008f, 0.009f), 0.0018f);

            // Subtle PaintableHull upper header strip tucked cleanly between both vertical armored rails (still Spray-Can paintable!)
            AddChamferedBox(mesh, MaterialRole.PaintableHull,
                new Vec3(spanMidX, topBarY, -0.0008f), new Vec3(spanW, 0.020f, 0.0075f), 0.002f);

            // Recessed silver-putty Labeller nameplate on upper-left of header rail
            AddBox(mesh, MaterialRole.LabelPlate,
                new Vec3(-0.048f, topBarY, -0.0052f), new Vec3(0.142f, 0.014f, 0.0032f));

            // Compact upper-right dark status pill snugged against right armored rail + 3 smooth domed Pilot Lamps
            AddBox(mesh, MaterialRole.DarkChassis,
                new Vec3(0.104f, topBarY, -0.0054f), new Vec3(0.078f, 0.017f, 0.0042f));
            AddPilotLamp(mesh, MaterialRole.DarkMetal, MaterialRole.LedGreen, new Vec3(0.082f, topBarY, -0.0076f), 0.0046f, RackSpecs.FrontSign, 10);
            AddPilotLamp(mesh, MaterialRole.DarkMetal, MaterialRole.LedCyan,  new Vec3(0.104f, topBarY, -0.0076f), 0.0046f, RackSpecs.FrontSign, 10);
            AddPilotLamp(mesh, MaterialRole.DarkMetal, MaterialRole.LedAmber, new Vec3(0.126f, topBarY, -0.0076f), 0.0046f, RackSpecs.FrontSign, 10);

            // ------------------------------------------------------------------
            // 1B. Full-Height Heavy Machined Cam-Lock Ejector Latch (Left Edge)
            //     + Full-Height Armored Bolted Locking Rail (Right Edge)
            //     Replaces the flimsy wire handle with an enterprise armored cam lever
            //     anchored top & bottom with hex pivot bolts + milled screwdriver release notch!
            // ------------------------------------------------------------------
            float camX = -hw + 0.016f; // -0.147
            // Heavy vertical lever body standing proud of bezel (Z = -0.0085 .. +0.0025)
            AddChamferedBox(mesh, MaterialRole.DarkMetal,
                new Vec3(camX, 0f, -0.0030f), new Vec3(0.022f, bezelH - 0.008f, 0.011f), 0.0025f);
            // Outer machined BrushedMetal grip spine along the lever's left knuckle
            AddChamferedBox(mesh, MaterialRole.BrushedMetal,
                new Vec3(camX - 0.0055f, 0f, -0.0068f), new Vec3(0.0075f, bezelH - 0.024f, 0.006f), 0.0015f);
            // Center screwdriver-release recessed lock barrel + mechanical latch claw
            AddBox(mesh, MaterialRole.RecessedDark,
                new Vec3(camX + 0.0030f, -0.006f, -0.0086f), new Vec3(0.009f, 0.020f, 0.0022f));
            AddBox(mesh, MaterialRole.BrushedMetal,
                new Vec3(camX + 0.0030f, -0.006f, -0.0098f), new Vec3(0.005f, 0.004f, 0.0020f));
            // Top & bottom hex cam-pivot bolts
            AddHexBolt(mesh, MaterialRole.BrushedMetal, new Vec3(camX + 0.003f,  0.036f, -0.0086f), Axis3.Z, -1f, 0.0042f, 0.0035f);
            AddHexBolt(mesh, MaterialRole.BrushedMetal, new Vec3(camX + 0.003f, -0.036f, -0.0086f), Axis3.Z, -1f, 0.0042f, 0.0035f);

            // Right-edge full-height armored locking bolster with twin aligned corner hex fasteners
            float rightEarX = hw - 0.0095f; // +0.1535 (spans +0.147 .. +0.160)
            AddChamferedBox(mesh, MaterialRole.DarkMetal,
                new Vec3(rightEarX, 0f, -0.0025f), new Vec3(0.013f, bezelH - 0.008f, 0.010f), 0.0020f);
            AddHexBolt(mesh, MaterialRole.BrushedMetal, new Vec3(rightEarX,  0.036f, -0.0076f), Axis3.Z, -1f, 0.0035f, 0.0030f);
            AddHexBolt(mesh, MaterialRole.BrushedMetal, new Vec3(rightEarX, -0.036f, -0.0076f), Axis3.Z, -1f, 0.0035f, 0.0030f);

            // ------------------------------------------------------------------
            // 1C. Aggressive Full-Width Armored High-CFM Intake Face (X = -0.133 .. +0.144)
            //     Each blade class has an unmistakable mean architectural silhouette
            //     in pure stealth grayscale (no bright distracting colors!).
            // ------------------------------------------------------------------
            float intakeMidX = spanMidX; // +0.0055 -> spans -0.133 .. +0.144 (277mm wide!)
            float intakeMidY = -0.011f;  // spans -0.039 .. +0.017 (56mm tall!)
            float intakeW    = spanW;
            float intakeH    = 0.056f;

            // Armored beveled intake cowling frame
            AddChamferedBox(mesh, MaterialRole.DarkMetal,
                new Vec3(intakeMidX, intakeMidY, -0.0016f), new Vec3(intakeW, intakeH, 0.007f), 0.0018f);
            // Deep dead-matte shadow air-intake cavity
            AddBox(mesh, MaterialRole.RecessedDark,
                new Vec3(intakeMidX, intakeMidY, -0.0042f), new Vec3(intakeW - 0.012f, intakeH - 0.010f, 0.0035f));

            if (kind == BladeModelKind.Standard)
            {
                // BLADE S1 (1C / 8R): Clean disciplined enterprise louver bank (AddBox saves 96 thin-chamfer tris!)
                for (int v = -1; v <= 1; v += 2)
                {
                    AddBox(mesh, MaterialRole.DarkChassis,
                        new Vec3(intakeMidX + v * 0.072f, intakeMidY, -0.0056f), new Vec3(0.010f, intakeH - 0.013f, 0.0032f));
                }
                for (int l = -1; l <= 1; l++)
                {
                    AddBox(mesh, MaterialRole.StationHull,
                        new Vec3(intakeMidX, intakeMidY + l * 0.014f, -0.0066f), new Vec3(intakeW - 0.016f, 0.0055f, 0.0038f));
                }
            }
            else if (kind == BladeModelKind.Heavy)
            {
                // BLADE H2 (2C / 16R): Heavy twin-core stealth monster!
                const float spineW = 0.028f;
                AddChamferedBox(mesh, MaterialRole.DarkChassis,
                    new Vec3(intakeMidX, intakeMidY, -0.0058f), new Vec3(spineW, intakeH + 0.002f, 0.0072f), 0.0020f);
                AddBox(mesh, MaterialRole.BrushedMetal,
                    new Vec3(intakeMidX, intakeMidY, -0.0098f), new Vec3(0.006f, intakeH - 0.012f, 0.0022f));
                AddHexBolt(mesh, MaterialRole.BrushedMetal, new Vec3(intakeMidX, intakeMidY + 0.017f, -0.0094f), Axis3.Z, -1f, 0.0035f, 0.0028f);
                AddHexBolt(mesh, MaterialRole.BrushedMetal, new Vec3(intakeMidX, intakeMidY - 0.017f, -0.0094f), Axis3.Z, -1f, 0.0035f, 0.0028f);

                // Twin flanking armored louver banks (crisp AddBox saves 256 invisible sub-5mm chamfer tris per H2 blade!)
                float bankW = (intakeW - spineW - 0.020f) * 0.5f;
                float bankOffset = (spineW + bankW) * 0.5f + 0.003f;
                for (int side = -1; side <= 1; side += 2)
                {
                    float bx = intakeMidX + side * bankOffset;
                    for (int l = -1; l <= 1; l++)
                    {
                        AddBox(mesh, MaterialRole.DarkMetal,
                            new Vec3(bx, intakeMidY + l * 0.014f, -0.0066f), new Vec3(bankW, 0.0068f, 0.0046f));
                    }
                    AddBox(mesh, MaterialRole.BrushedMetal,
                        new Vec3(bx, intakeMidY, -0.0092f), new Vec3(0.012f, intakeH - 0.010f, 0.0028f));
                }
            }
            else
            {
                // BLADE G1 (1C / 4R / 1G): Asymmetric GPU Turbo Scoop!
                float divX = -0.026f;
                AddChamferedBox(mesh, MaterialRole.BrushedMetal,
                    new Vec3(divX, intakeMidY, -0.0060f), new Vec3(0.012f, intakeH + 0.001f, 0.0068f), 0.0018f);

                // Left CPU slatted duct (AddBox saves 96 invisible sub-4mm chamfer tris!)
                float leftX = -0.079f;
                float leftW = 0.088f;
                for (int l = -1; l <= 1; l++)
                {
                    AddBox(mesh, MaterialRole.StationSlate,
                        new Vec3(leftX, intakeMidY + l * 0.014f, -0.0064f), new Vec3(leftW, 0.0055f, 0.0038f));
                }

                // Right Oversized GPU Turbo Intake Tunnel (X = -0.0165 .. +0.1335 -> center +0.0585, width 0.150)
                float gpuX = 0.0585f;
                float gpuW = 0.150f;
                AddChamferedBox(mesh, MaterialRole.BrushedMetal,
                    new Vec3(gpuX, intakeMidY + intakeH * 0.5f - 0.005f, -0.0064f), new Vec3(gpuW, 0.0065f, 0.0050f), 0.0012f);
                AddChamferedBox(mesh, MaterialRole.BrushedMetal,
                    new Vec3(gpuX, intakeMidY - intakeH * 0.5f + 0.005f, -0.0064f), new Vec3(gpuW, 0.0065f, 0.0050f), 0.0012f);
                AddCylinder(mesh, MaterialRole.DarkMetal,
                    new Vec3(gpuX, intakeMidY, -0.0054f), 0.018f, 0.0030f, Axis3.Z, 12);
                AddCylinder(mesh, MaterialRole.BrushedMetal,
                    new Vec3(gpuX, intakeMidY, -0.0072f), 0.007f, 0.0024f, Axis3.Z, 10);
                // Twin horizontal DarkMetal blast-splitter fins anchored cleanly into divider & right cowling wall!
                for (int sy = -1; sy <= 1; sy += 2)
                {
                    AddBox(mesh, MaterialRole.DarkMetal,
                        new Vec3(gpuX, intakeMidY + sy * 0.011f, -0.0070f), new Vec3(gpuW + 0.006f, 0.0042f, 0.0036f));
                }
            }

            // ------------------------------------------------------------------
            // 2. Chassis Body: Closed Cartridge (Rack/Hand) vs Open-Lid Tray (Workbench)
            // ------------------------------------------------------------------
            float bodyStartZ = bezelDepth;      // 0.024
            float bodyLen = d - bezelDepth;     // 0.746
            float bodyMidZ = bodyStartZ + bodyLen * 0.5f;

            if (!openLid)
            {
                // Matte StationHull closed blade body (102mm tall -> Y in [-0.051 .. +0.051], clears 90mm T4 CPU at +0.050!)
                AddChamferedBox(mesh, MaterialRole.StationHull,
                    new Vec3(0f, 0f, bodyMidZ), new Vec3(bezelW, bezelH, bodyLen), 0.004f);

                // Top dark StationSlate service panel (top at +0.0522, strictly clear of BladeChassis4U top rail!)
                AddBox(mesh, MaterialRole.StationSlate,
                    new Vec3(0f, hh - 0.0016f, bodyMidZ + 0.010f), new Vec3(bezelW - 0.028f, 0.0016f, bodyLen - 0.060f));

                // Subtle grayscale machined top-plate identification rib (value-stepped S1/G1/H2!)
                AddBox(mesh, trimRole,
                    new Vec3(0f, hh - 0.0005f, 0.085f), new Vec3(bezelW - 0.044f, 0.0014f, 0.022f));
            }
            else
            {
                // Open-lid tray: floor embedded 2mm into side walls & front bezel, stopping 2mm clear of rear bulkhead face (+Z = 0.770)!
                const float wallT = 0.006f;
                float trayFloorThick = 0.006f; // Y = -0.052 .. -0.046 (flush with side wall bottom -0.052!)
                AddBox(mesh, MaterialRole.StationHull,
                    new Vec3(0f, -0.052f + trayFloorThick * 0.5f, bodyMidZ - 0.002f),
                    new Vec3(bezelW - wallT * 2f + 0.004f, trayFloorThick, bodyLen));

                // Left & right slim sheet-metal side walls (Y = -0.052 .. +0.050 -> clears 90mm T4 CPU at +0.050!)
                for (int sx = -1; sx <= 1; sx += 2)
                {
                    AddBox(mesh, MaterialRole.StationHull,
                        new Vec3(sx * (bezelW * 0.5f - wallT * 0.5f), -0.001f, bodyMidZ),
                        new Vec3(wallT, bezelH, bodyLen));
                }

                // Rear bulkhead wall (Z = 0.758 .. 0.770)
                AddBox(mesh, MaterialRole.StationSlate,
                    new Vec3(0f, -0.001f, d - 0.006f), new Vec3(bezelW - wallT * 2f, bezelH - 0.006f, 0.012f));

                // Server Motherboard PCB resting 0.5mm into tray floor (top surface = BladeFloorLocalY = -0.044, wall-to-wall +-0.155!)
                float pcbTopY = RackSpecs.BladeFloorLocalY; // -0.044
                AddBox(mesh, MaterialRole.PcbGreen,
                    new Vec3(0f, pcbTopY - 0.00125f, bodyMidZ - 0.006f),
                    new Vec3(bezelW - wallT * 2f, 0.0025f, bodyLen - 0.026f));

                // Internal sockets & airflow baffles specific to S1 / H2 / G1
                BuildOpenInterior(mesh, kind, pcbTopY, populatedHardware, previewTier);
            }

            // Side precision rack-slide rails (within BladeWidth = 0.326 -> +-0.163)
            for (int sx = -1; sx <= 1; sx += 2)
            {
                AddBox(mesh, MaterialRole.BrushedMetal,
                    new Vec3(sx * (hw - 0.0018f), -0.004f, bodyMidZ), new Vec3(0.0034f, 0.014f, bodyLen - 0.030f));
            }

            // Rear blind-mate midplane connector block (kisses BladeChassis4U internal midplane at Z = 0.772!)
            AddChamferedBox(mesh, MaterialRole.DarkChassis,
                new Vec3(0f, -0.006f, d + 0.002f), new Vec3(0.118f, 0.032f, 0.008f), 0.0015f);
            AddBox(mesh, MaterialRole.GoldContact,
                new Vec3(-0.028f, -0.006f, d + 0.0065f), new Vec3(0.036f, 0.010f, 0.003f));
            AddBox(mesh, MaterialRole.DarkMetal,
                new Vec3(0.030f, -0.006f, d + 0.0065f), new Vec3(0.032f, 0.012f, 0.003f));

            return mesh;
        }

        private static void BuildOpenInterior(
            MeshData mesh, BladeModelKind kind, float pcbTopY, bool populatedHardware, int previewTier)
        {
            // 0. Internal Structural Side Rail Flanges tucked flush against side walls (+-0.153 -> clear of +-0.144 outer RAM!)
            for (int sx = -1; sx <= 1; sx += 2)
            {
                AddBox(mesh, MaterialRole.DarkMetal,
                    new Vec3(sx * 0.1530f, pcbTopY + 0.002f, 0.390f), new Vec3(0.004f, 0.004f, 0.690f));
            }

            // 1. CPU Sockets (machined DarkMetal LGA frame + GoldContact pin array + multi-phase VRM choke/cap bank)
            Vec3[] cpus = GetCpuSlotPositions(kind);
            for (int c = 0; c < cpus.Length; c++)
            {
                Vec3 cp = cpus[c];
                AddBox(mesh, MaterialRole.DarkMetal,
                    new Vec3(cp.X, pcbTopY + 0.002f, cp.Z), new Vec3(0.116f, 0.004f, 0.116f));
                AddBox(mesh, MaterialRole.GoldContact,
                    new Vec3(cp.X, pcbTopY + 0.0042f, cp.Z), new Vec3(0.094f, 0.001f, 0.094f));

                // Multi-phase VRM heatsink + discrete inductor chokes & brushed capacitor strip forward of each CPU
                float vrmZ = cp.Z - 0.074f;
                AddChamferedBox(mesh, MaterialRole.DarkChassis,
                    new Vec3(cp.X, pcbTopY + 0.011f, vrmZ), new Vec3(0.094f, 0.022f, 0.018f), 0.0018f);
                // 5 sculpted fin ridges across the VRM sink top
                for (int f = -2; f <= 2; f++)
                {
                    AddBox(mesh, MaterialRole.BrushedMetal,
                        new Vec3(cp.X + f * 0.018f, pcbTopY + 0.0235f, vrmZ), new Vec3(0.009f, 0.003f, 0.014f));
                }
                // Row of 5 dark SMD VRM power chokes directly between VRM sink and CPU socket
                for (int k = -2; k <= 2; k++)
                {
                    AddBox(mesh, MaterialRole.DarkMetal,
                        new Vec3(cp.X + k * 0.018f, pcbTopY + 0.0045f, cp.Z - 0.061f), new Vec3(0.011f, 0.009f, 0.007f));
                }

                // Copper power rail feeding the VRM bank
                AddBox(mesh, MaterialRole.CopperAccent,
                    new Vec3(cp.X, pcbTopY + 0.0015f, vrmZ - 0.013f), new Vec3(0.104f, 0.003f, 0.006f));

                if (populatedHardware)
                    mesh.Append(ComponentItemsModel.BuildCpu(true, previewTier), cp);
            }

            // 2. ECC RAM DIMM Slots (DarkChassis channel + PCB-grounded BrushedMetal ejector clips embedded 0.5mm into slot ends!)
            Vec3[] rams = GetRamSlotPositions(kind);
            for (int r = 0; r < rams.Length; r++)
            {
                Vec3 rp = rams[r];
                AddBox(mesh, MaterialRole.DarkChassis,
                    new Vec3(rp.X, pcbTopY + 0.0045f, rp.Z), new Vec3(0.011f, 0.009f, 0.180f));
                AddBox(mesh, MaterialRole.BrushedMetal,
                    new Vec3(rp.X, pcbTopY + 0.006f, rp.Z - 0.0920f), new Vec3(0.010f, 0.012f, 0.005f));
                AddBox(mesh, MaterialRole.BrushedMetal,
                    new Vec3(rp.X, pcbTopY + 0.006f, rp.Z + 0.0920f), new Vec3(0.010f, 0.012f, 0.005f));

                if (populatedHardware)
                    mesh.Append(ComponentItemsModel.BuildRamStick(previewTier), rp);
            }

            // 3. Variant-Specific Enterprise Blade Architecture (Front M.2/BMC, Real Fan Wall, Rear Power & Fabric Mezzanine)
            if (kind == BladeModelKind.Standard)
            {
                // A. Front Apron (Z = 0.042 .. 0.174, 25mm clear of RAM at 0.199):
                //    Left: Dual M.2 NVMe OS Boot Sleds with copper heatspreaders
                //    Right: BMC Management Controller IC + Front Telemetry Header + Copper Power Feed
                AddBladeM2Carrier(mesh, -0.072f, pcbTopY, 0.088f, width: 0.116f, depth: 0.040f);
                AddBladeM2Carrier(mesh, -0.072f, pcbTopY, 0.140f, width: 0.116f, depth: 0.040f);

                // Right BMC & Front-Panel I/O Telemetry Controller assembly
                AddFinnedChipsetSink(mesh, 0.074f, pcbTopY, 0.104f, width: 0.076f, height: 0.018f, depth: 0.068f, fins: 4);
                AddBox(mesh, MaterialRole.DarkMetal,
                    new Vec3(0.074f, pcbTopY + 0.005f, 0.048f), new Vec3(0.092f, 0.010f, 0.016f));
                AddBox(mesh, MaterialRole.GoldContact,
                    new Vec3(0.074f, pcbTopY + 0.0108f, 0.048f), new Vec3(0.072f, 0.0018f, 0.008f));
                // Copper bus traces tying front BMC & rear power zones along center-right PCB
                AddBox(mesh, MaterialRole.CopperAccent,
                    new Vec3(0.012f, pcbTopY + 0.0015f, 0.112f), new Vec3(0.008f, 0.003f, 0.110f));

                // B. Mid-Rear Zone (Z = 0.415 .. 0.520, 24mm clear of RAM at 0.391):
                //    Center PCH Chipset Heatsink + Dual Flanking Copper Power Busbars + Supercap Bank
                AddFinnedChipsetSink(mesh, 0f, pcbTopY, 0.464f, width: 0.098f, height: 0.022f, depth: 0.084f, fins: 5);
                for (int sx = -1; sx <= 1; sx += 2)
                {
                    // Copper DC busbar rails carrying power from rear DC-DC converter to front CPU VRM
                    AddBox(mesh, MaterialRole.CopperAccent,
                        new Vec3(sx * 0.095f, pcbTopY + 0.002f, 0.505f), new Vec3(0.010f, 0.004f, 0.190f));
                    // 3 discrete cylinder capacitors flanking PCH
                    for (int k = -1; k <= 1; k++)
                    {
                        AddCylinder(mesh, MaterialRole.BrushedMetal,
                            new Vec3(sx * 0.122f, pcbTopY + 0.008f, 0.464f + k * 0.024f), 0.007f, 0.016f, Axis3.Y, 10);
                    }
                }

                // C. 3-Unit High-Static-Pressure Exhaust Fan Wall (Z = 0.562, depth = 0.036 -> [0.544..0.580])
                AddBladeFanWall(mesh, pcbTopY, zCenter: 0.562f, fanCount: 3, fanWidth: 0.086f, fanHeight: 0.068f, fanDepth: 0.034f, pitch: 0.094f);

                // D. Rear Split Midplane Power & Dual-Port Fabric Mezzanine Bay (Z = 0.625 .. 0.742)
                AddRearPowerAndMezzanineBay(mesh, pcbTopY, zCenter: 0.684f, depth: 0.104f);
            }
            else if (kind == BladeModelKind.Heavy)
            {
                // A. Compact Front Apron (Z = 0.040 .. 0.100, 19mm clear of Bank 1 RAM at 0.119):
                //    Twin low-profile M.2 NVMe OS Boot Sleds + Center BMC & Front Telemetry Header
                AddBladeM2Carrier(mesh, -0.084f, pcbTopY, 0.068f, width: 0.104f, depth: 0.036f);
                AddBladeM2Carrier(mesh,  0.084f, pcbTopY, 0.068f, width: 0.104f, depth: 0.036f);
                AddBox(mesh, MaterialRole.DarkMetal,
                    new Vec3(0f, pcbTopY + 0.007f, 0.068f), new Vec3(0.038f, 0.014f, 0.034f));
                AddBox(mesh, MaterialRole.BrushedMetal,
                    new Vec3(0f, pcbTopY + 0.0155f, 0.068f), new Vec3(0.028f, 0.003f, 0.024f));

                // B. Mid-Chassis 3-Unit Inter-Bank Cooling Fan Wall (Z = 0.356, depth = 0.028 -> [0.342..0.370], clear of both banks!)
                AddBladeFanWall(mesh, pcbTopY, zCenter: 0.356f, fanCount: 3, fanWidth: 0.086f, fanHeight: 0.064f, fanDepth: 0.028f, pitch: 0.094f);

                // Side copper UPI/Power delivery busbars linking rear converter across both CPU banks
                for (int sx = -1; sx <= 1; sx += 2)
                {
                    AddBox(mesh, MaterialRole.CopperAccent,
                        new Vec3(sx * 0.060f, pcbTopY + 0.0018f, 0.356f), new Vec3(0.008f, 0.0036f, 0.082f));
                }

                // C. Rear Split Midplane Power & Optical Fabric Mezzanine Bay (Z = 0.630 .. 0.742, 29mm clear of Bank 2 RAM at 0.601)
                AddRearPowerAndMezzanineBay(mesh, pcbTopY, zCenter: 0.686f, depth: 0.098f);
            }
            else if (kind == BladeModelKind.Gpu)
            {
                Vec3 gpuPos = GetGpuSlotPositions(BladeModelKind.Gpu)[0];

                // A. Compact Front Apron (Z = 0.040 .. 0.096, 13mm clear of RAM at 0.109):
                //    Left M.2 OS Boot NVMe Sled + Right PCIe Gen5 Switch / BMC Heatsink
                AddBladeM2Carrier(mesh, -0.078f, pcbTopY, 0.068f, width: 0.114f, depth: 0.036f);
                AddFinnedChipsetSink(mesh, 0.078f, pcbTopY, 0.068f, width: 0.096f, height: 0.016f, depth: 0.044f, fins: 4);

                // B. Mid-Chassis 2-Fan High-Pressure GPU Blower Wall (Z = 0.342, depth = 0.030 -> [0.327..0.357], clear of RAM 0.301 & GPU 0.376!)
                AddBladeFanWall(mesh, pcbTopY, zCenter: 0.342f, fanCount: 2, fanWidth: 0.116f, fanHeight: 0.062f, fanDepth: 0.030f, pitch: 0.130f);

                // C. Open Architectural 90-Degree PCIe x16 Riser Cage on Right (anchored solidly into motherboard PCB!)
                AddBox(mesh, MaterialRole.PcbGreen,
                    new Vec3(0.084f, pcbTopY + 0.0245f, 0.530f), new Vec3(0.005f, 0.051f, 0.184f));
                AddChamferedBox(mesh, MaterialRole.DarkChassis,
                    new Vec3(0.074f, gpuPos.Y - 0.015f, 0.525f), new Vec3(0.015f, 0.015f, 0.146f), 0.0015f);
                AddBox(mesh, MaterialRole.GoldContact,
                    new Vec3(0.067f, gpuPos.Y - 0.015f, 0.525f), new Vec3(0.004f, 0.007f, 0.132f));

                // Machined BrushedMetal skeletal riser frame (widened base anchors riser PCB; top bridge inset 4mm -> zero coplanar ends!)
                AddChamferedBox(mesh, MaterialRole.DarkMetal,
                    new Vec3(0.111f, pcbTopY + 0.004f, 0.548f), new Vec3(0.058f, 0.008f, 0.284f), 0.0015f);
                AddChamferedBox(mesh, MaterialRole.BrushedMetal,
                    new Vec3(0.122f, pcbTopY + 0.030f, 0.422f), new Vec3(0.036f, 0.046f, 0.028f), 0.002f);
                AddChamferedBox(mesh, MaterialRole.BrushedMetal,
                    new Vec3(0.122f, pcbTopY + 0.030f, 0.674f), new Vec3(0.036f, 0.046f, 0.028f), 0.002f);
                AddChamferedBox(mesh, MaterialRole.BrushedMetal,
                    new Vec3(0.122f, pcbTopY + 0.055f, 0.548f), new Vec3(0.030f, 0.008f, 0.272f), 0.0015f);
                // 12VHPWR GPU Auxiliary Power Distribution Block seated 1mm into base rail (zero floating gap!)
                AddChamferedBox(mesh, MaterialRole.DarkChassis,
                    new Vec3(0.116f, pcbTopY + 0.022f, 0.548f), new Vec3(0.026f, 0.030f, 0.088f), 0.002f);
                AddBox(mesh, MaterialRole.CopperAccent,
                    new Vec3(0.101f, pcbTopY + 0.022f, 0.548f), new Vec3(0.006f, 0.012f, 0.072f));
                AddBox(mesh, MaterialRole.GoldContact,
                    new Vec3(0.116f, pcbTopY + 0.0385f, 0.548f), new Vec3(0.016f, 0.003f, 0.056f));

                // D. Left Sculpted GPU Aux-Power Regulator & Flow-Through Duct (X = -0.144 .. -0.094, Z = 0.398 .. 0.700)
                //    Stepped finned DC-DC power stage + discrete capacitors + rear airflow guide shroud
                AddChamferedBox(mesh, MaterialRole.StationSlate,
                    new Vec3(-0.118f, pcbTopY + 0.008f, 0.548f), new Vec3(0.044f, 0.016f, 0.292f), 0.002f);
                AddFinnedChipsetSink(mesh, -0.118f, pcbTopY + 0.016f, 0.470f, width: 0.036f, height: 0.032f, depth: 0.116f, fins: 3);
                // Copper DC power rail running along the regulator deck
                AddBox(mesh, MaterialRole.CopperAccent,
                    new Vec3(-0.095f, pcbTopY + 0.012f, 0.556f), new Vec3(0.004f, 0.006f, 0.260f));
                // Rear capacitor array & recessed exhaust duct hood
                for (int k = 0; k < 3; k++)
                {
                    AddCylinder(mesh, MaterialRole.BrushedMetal,
                        new Vec3(-0.118f, pcbTopY + 0.028f, 0.556f + k * 0.024f), 0.008f, 0.024f, Axis3.Y, 10);
                }
                AddChamferedBox(mesh, MaterialRole.DarkMetal,
                    new Vec3(-0.118f, pcbTopY + 0.036f, 0.656f), new Vec3(0.040f, 0.040f, 0.072f), 0.0025f);
                AddBox(mesh, MaterialRole.RecessedDark,
                    new Vec3(-0.118f, pcbTopY + 0.036f, 0.619f), new Vec3(0.028f, 0.026f, 0.003f));

                // E. Rear Midplane Fabric/Power Bridge Strip (Z = 0.736, clear of GPU rear at 0.714!)
                AddChamferedBox(mesh, MaterialRole.DarkChassis,
                    new Vec3(0f, pcbTopY + 0.014f, 0.736f), new Vec3(0.240f, 0.028f, 0.024f), 0.002f);
                AddBox(mesh, MaterialRole.GoldContact,
                    new Vec3(-0.056f, pcbTopY + 0.0295f, 0.736f), new Vec3(0.072f, 0.003f, 0.012f));
                AddBox(mesh, MaterialRole.CopperAccent,
                    new Vec3( 0.056f, pcbTopY + 0.0295f, 0.736f), new Vec3(0.072f, 0.003f, 0.012f));

                if (populatedHardware)
                {
                    mesh.AppendRotatedZ(ComponentItemsModel.BuildGpuCard(previewTier), gpuPos, GpuRiserRollDegrees);
                }
            }
        }

        private static void AddBladeM2Carrier(MeshData mesh, float cx, float pcbTopY, float cz, float width, float depth)
        {
            // Enterprise M.2 NVMe OS Boot carrier: dark carrier rail + dark PCB + brushed heatsink + copper thermal strip + rear gold key
            AddChamferedBox(mesh, MaterialRole.DarkChassis,
                new Vec3(cx, pcbTopY + 0.0045f, cz), new Vec3(width, 0.009f, depth), 0.0014f);
            AddBox(mesh, MaterialRole.StationSlate,
                new Vec3(cx, pcbTopY + 0.0102f, cz), new Vec3(width - 0.014f, 0.0024f, depth - 0.008f));
            AddBox(mesh, MaterialRole.CopperAccent,
                new Vec3(cx - 0.006f, pcbTopY + 0.0124f, cz), new Vec3(width - 0.036f, 0.0020f, 0.008f));
            // Left brushed tool-less retaining latch & right gold M.2 connector block
            AddBox(mesh, MaterialRole.BrushedMetal,
                new Vec3(cx - width * 0.5f + 0.008f, pcbTopY + 0.0115f, cz), new Vec3(0.010f, 0.005f, depth - 0.010f));
            AddBox(mesh, MaterialRole.DarkMetal,
                new Vec3(cx + width * 0.5f - 0.007f, pcbTopY + 0.008f, cz), new Vec3(0.012f, 0.012f, depth - 0.004f));
        }

        private static void AddFinnedChipsetSink(MeshData mesh, float cx, float baseY, float cz, float width, float height, float depth, int fins)
        {
            float baseH = height * 0.45f;
            float finH = height - baseH;
            AddChamferedBox(mesh, MaterialRole.DarkMetal,
                new Vec3(cx, baseY + baseH * 0.5f, cz), new Vec3(width, baseH, depth), 0.0015f);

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

        private static void AddBladeFanWall(
            MeshData mesh,
            float pcbTopY,
            float zCenter,
            int fanCount,
            float fanWidth,
            float fanHeight,
            float fanDepth,
            float pitch)
        {
            float totalW = (fanCount - 1) * pitch + fanWidth + 0.012f;
            // Lower steel mounting channel rail anchored cleanly onto PCB
            AddChamferedBox(mesh, MaterialRole.DarkMetal,
                new Vec3(0f, pcbTopY + 0.005f, zCenter), new Vec3(totalW, 0.010f, fanDepth + 0.006f), 0.0015f);

            float fanCy = pcbTopY + 0.008f + fanHeight * 0.5f;
            float startX = -(fanCount - 1) * pitch * 0.5f;
            float boreR = System.Math.Min(fanWidth, fanHeight) * 0.34f;
            float hubR = boreR * 0.36f;

            for (int i = 0; i < fanCount; i++)
            {
                float fx = startX + i * pitch;
                // Chamfered StationSlate fan housing frame
                AddChamferedBox(mesh, MaterialRole.StationSlate,
                    new Vec3(fx, fanCy, zCenter), new Vec3(fanWidth, fanHeight, fanDepth), 0.0025f);
                // Deep circular bore passing cleanly front-to-back (+2mm proud of housing to prevent Z-fighting!)
                AddCylinder(mesh, MaterialRole.RecessedDark,
                    new Vec3(fx, fanCy, zCenter), boreR, fanDepth + 0.003f, Axis3.Z, 12);
                // Brushed central rotor hub (0.7mm proud of stator cross-struts -> clean cap, zero strut poke-through!)
                AddCylinder(mesh, MaterialRole.BrushedMetal,
                    new Vec3(fx, fanCy, zCenter), hubR, fanDepth + 0.0092f, Axis3.Z, 10);
                for (int sz = -1; sz <= 1; sz += 2)
                {
                    float strutZ = zCenter + sz * (fanDepth * 0.5f + 0.0021f);
                    AddBox(mesh, MaterialRole.DarkMetal,
                        new Vec3(fx, fanCy, strutZ), new Vec3(boreR * 1.92f, 0.0045f, 0.0018f));
                    AddBox(mesh, MaterialRole.DarkMetal,
                        new Vec3(fx, fanCy, strutZ + sz * 0.0005f), new Vec3(0.0045f, boreR * 1.92f, 0.0018f));
                }
                // Sleek brushed-metal tool-less top latch bar (stealth grayscale, zero neon orange!)
                AddChamferedBox(mesh, MaterialRole.BrushedMetal,
                    new Vec3(fx, fanCy + fanHeight * 0.5f + 0.003f, zCenter),
                    new Vec3(fanWidth * 0.44f, 0.006f, fanDepth * 0.56f), 0.0012f);
            }
        }

        private static void AddRearPowerAndMezzanineBay(MeshData mesh, float pcbTopY, float zCenter, float depth)
        {
            // Left: Finned High-Current DC-DC Power Distribution Module (12V/48V blade midplane converter)
            AddChamferedBox(mesh, MaterialRole.DarkChassis,
                new Vec3(-0.072f, pcbTopY + 0.018f, zCenter), new Vec3(0.118f, 0.036f, depth), 0.0025f);
            AddFinnedChipsetSink(mesh, -0.072f, pcbTopY + 0.036f, zCenter, width: 0.104f, height: 0.014f, depth: depth - 0.016f, fins: 5);
            AddBox(mesh, MaterialRole.CopperAccent,
                new Vec3(-0.072f, pcbTopY + 0.018f, zCenter - depth * 0.5f - 0.003f), new Vec3(0.088f, 0.010f, 0.006f));

            // Right: Dual-Port 100G Optical Fabric Mezzanine Card (raised daughter PCB + aluminum ASIC heatsink + gold edge pins)
            AddChamferedBox(mesh, MaterialRole.DarkMetal,
                new Vec3(0.068f, pcbTopY + 0.008f, zCenter), new Vec3(0.128f, 0.016f, depth - 0.006f), 0.0018f);
            AddBox(mesh, MaterialRole.PcbGreen,
                new Vec3(0.068f, pcbTopY + 0.018f, zCenter), new Vec3(0.122f, 0.004f, depth - 0.014f));
            AddFinnedChipsetSink(mesh, 0.062f, pcbTopY + 0.020f, zCenter, width: 0.074f, height: 0.018f, depth: depth - 0.034f, fins: 4);
            AddBox(mesh, MaterialRole.GoldContact,
                new Vec3(0.068f, pcbTopY + 0.0215f, zCenter + depth * 0.5f - 0.012f), new Vec3(0.096f, 0.003f, 0.010f));
            // Machined BrushedMetal mezzanine locking thumb-latch
            AddChamferedBox(mesh, MaterialRole.BrushedMetal,
                new Vec3(0.116f, pcbTopY + 0.026f, zCenter), new Vec3(0.016f, 0.012f, 0.044f), 0.0015f);
        }
    }
}
