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
                // BLADE S1 (1C / 8R): Clean disciplined enterprise louver bank —
                // 3 heavy beveled horizontal StationHull armored intake vanes + 2 recessed vertical structural mullions
                for (int v = -1; v <= 1; v += 2)
                {
                    AddBox(mesh, MaterialRole.DarkChassis,
                        new Vec3(intakeMidX + v * 0.072f, intakeMidY, -0.0056f), new Vec3(0.010f, intakeH - 0.013f, 0.0032f));
                }
                for (int l = -1; l <= 1; l++)
                {
                    AddChamferedBox(mesh, MaterialRole.StationHull,
                        new Vec3(intakeMidX, intakeMidY + l * 0.014f, -0.0066f), new Vec3(intakeW - 0.016f, 0.0055f, 0.0038f), 0.0010f);
                }
            }
            else if (kind == BladeModelKind.Heavy)
            {
                // BLADE H2 (2C / 16R): Heavy twin-core stealth monster!
                // Thick armored DarkChassis central ballistic spine with dual hex bolts splitting
                // twin deep-set DarkMetal ram-air ducts + heavy BrushedMetal blast guard rails!
                const float spineW = 0.028f;
                AddChamferedBox(mesh, MaterialRole.DarkChassis,
                    new Vec3(intakeMidX, intakeMidY, -0.0058f), new Vec3(spineW, intakeH + 0.002f, 0.0072f), 0.0020f);
                AddBox(mesh, MaterialRole.BrushedMetal,
                    new Vec3(intakeMidX, intakeMidY, -0.0098f), new Vec3(0.006f, intakeH - 0.012f, 0.0022f));
                AddHexBolt(mesh, MaterialRole.BrushedMetal, new Vec3(intakeMidX, intakeMidY + 0.017f, -0.0096f), Axis3.Z, -1f, 0.0035f, 0.0028f);
                AddHexBolt(mesh, MaterialRole.BrushedMetal, new Vec3(intakeMidX, intakeMidY - 0.017f, -0.0096f), Axis3.Z, -1f, 0.0035f, 0.0028f);

                // Twin flanking armored louver banks (left core + right core) with bold dark stepped blades
                float bankW = (intakeW - spineW - 0.020f) * 0.5f; // ~0.1145m each
                float bankOffset = (spineW + bankW) * 0.5f + 0.003f;
                for (int side = -1; side <= 1; side += 2)
                {
                    float bx = intakeMidX + side * bankOffset;
                    // Heavy top & bottom DarkMetal scoop shrouds inside each duct
                    for (int l = -1; l <= 1; l++)
                    {
                        AddChamferedBox(mesh, MaterialRole.DarkMetal,
                            new Vec3(bx, intakeMidY + l * 0.014f, -0.0066f), new Vec3(bankW, 0.0068f, 0.0046f), 0.0012f);
                    }
                    // Heavy BrushedMetal armor cross-brace locking the twin louver bank
                    AddChamferedBox(mesh, MaterialRole.BrushedMetal,
                        new Vec3(bx, intakeMidY, -0.0092f), new Vec3(0.012f, intakeH - 0.010f, 0.0028f), 0.0008f);
                }
            }
            else
            {
                // BLADE G1 (1C / 4R / 1G): Asymmetric GPU Turbo Scoop!
                // Left third: compact slatted CPU intake; Right two-thirds: wide BrushedMetal-shrouded
                // deep turbine duct with visible recessed dark blower hub & twin heavy blast deflectors!
                float divX = -0.026f;
                AddChamferedBox(mesh, MaterialRole.BrushedMetal,
                    new Vec3(divX, intakeMidY, -0.0060f), new Vec3(0.012f, intakeH + 0.001f, 0.0068f), 0.0018f);

                // Left CPU slatted duct (X = -0.123 .. -0.035 -> center -0.079, width 0.088)
                float leftX = -0.079f;
                float leftW = 0.088f;
                for (int l = -1; l <= 1; l++)
                {
                    AddChamferedBox(mesh, MaterialRole.StationSlate,
                        new Vec3(leftX, intakeMidY + l * 0.014f, -0.0064f), new Vec3(leftW, 0.0055f, 0.0038f), 0.0010f);
                }

                // Right Oversized GPU Turbo Intake Tunnel (X = -0.0165 .. +0.1335 -> center +0.0585, width 0.150)
                float gpuX = 0.0585f;
                float gpuW = 0.150f;
                // Bold chamfered BrushedMetal intake shroud collar framing the GPU air tunnel
                AddChamferedBox(mesh, MaterialRole.BrushedMetal,
                    new Vec3(gpuX, intakeMidY + intakeH * 0.5f - 0.005f, -0.0064f), new Vec3(gpuW, 0.0065f, 0.0050f), 0.0012f);
                AddChamferedBox(mesh, MaterialRole.BrushedMetal,
                    new Vec3(gpuX, intakeMidY - intakeH * 0.5f + 0.005f, -0.0064f), new Vec3(gpuW, 0.0065f, 0.0050f), 0.0012f);
                // Recessed dark turbine shroud ring + center hub inside the deep tunnel
                AddCylinder(mesh, MaterialRole.DarkMetal,
                    new Vec3(gpuX, intakeMidY, -0.0054f), 0.018f, 0.0030f, Axis3.Z, 12);
                AddCylinder(mesh, MaterialRole.BrushedMetal,
                    new Vec3(gpuX, intakeMidY, -0.0072f), 0.007f, 0.0024f, Axis3.Z, 10);
                // Twin heavy horizontal DarkMetal intake blast-splitter fins flanking the hub
                for (int sy = -1; sy <= 1; sy += 2)
                {
                    AddChamferedBox(mesh, MaterialRole.DarkMetal,
                        new Vec3(gpuX, intakeMidY + sy * 0.011f, -0.0076f), new Vec3(gpuW - 0.010f, 0.0042f, 0.0036f), 0.0008f);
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
                // Matte StationHull closed blade body (102mm tall, leaving 2mm clearance below top service plate)
                AddChamferedBox(mesh, MaterialRole.StationHull,
                    new Vec3(0f, -0.0005f, bodyMidZ), new Vec3(bezelW, bezelH - 0.002f, bodyLen), 0.004f);

                // Top dark StationSlate service panel (sits strictly inside +-0.0525 height!)
                AddBox(mesh, MaterialRole.StationSlate,
                    new Vec3(0f, hh - 0.0022f, bodyMidZ + 0.010f), new Vec3(bezelW - 0.028f, 0.003f, bodyLen - 0.060f));

                // Subtle grayscale machined top-plate identification rib (value-stepped S1/G1/H2!)
                AddBox(mesh, trimRole,
                    new Vec3(0f, hh - 0.0006f, 0.085f), new Vec3(bezelW - 0.044f, 0.0018f, 0.022f));
            }
            else
            {
                // Open-lid tray: recessed floor + slim outer left/right/rear walls + green server motherboard PCB!
                const float wallT = 0.006f;
                float trayFloorThick = 0.007f; // Y = -0.052 .. -0.045
                AddBox(mesh, MaterialRole.StationHull,
                    new Vec3(0f, -hh + 0.001f + trayFloorThick * 0.5f, bodyMidZ),
                    new Vec3(bezelW - wallT * 2f - 0.002f, trayFloorThick, bodyLen - 0.004f));

                // Left & right slim sheet-metal side walls (full height -0.052 .. +0.050, open top!)
                for (int sx = -1; sx <= 1; sx += 2)
                {
                    AddBox(mesh, MaterialRole.StationHull,
                        new Vec3(sx * (bezelW * 0.5f - wallT * 0.5f), -0.001f, bodyMidZ),
                        new Vec3(wallT, bezelH - 0.002f, bodyLen));
                }

                // Rear bulkhead wall (Z = 0.758 .. 0.770)
                AddBox(mesh, MaterialRole.StationSlate,
                    new Vec3(0f, -0.001f, d - 0.006f), new Vec3(bezelW - wallT * 2f, bezelH - 0.006f, 0.012f));

                // Server Motherboard PCB resting cleanly on tray floor (top surface = BladeFloorLocalY = -0.042)
                float pcbTopY = RackSpecs.BladeFloorLocalY; // -0.042
                AddBox(mesh, MaterialRole.PcbGreen,
                    new Vec3(0f, pcbTopY - 0.0018f, bodyMidZ - 0.006f),
                    new Vec3(bezelW - 0.020f, 0.0036f, bodyLen - 0.026f));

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
            // 1. CPU Sockets (machined DarkMetal LGA frame + GoldContact pin array)
            Vec3[] cpus = GetCpuSlotPositions(kind);
            for (int c = 0; c < cpus.Length; c++)
            {
                Vec3 cp = cpus[c];
                AddChamferedBox(mesh, MaterialRole.DarkMetal,
                    new Vec3(cp.X, pcbTopY + 0.002f, cp.Z), new Vec3(0.116f, 0.004f, 0.116f), 0.001f);
                AddBox(mesh, MaterialRole.GoldContact,
                    new Vec3(cp.X, pcbTopY + 0.0042f, cp.Z), new Vec3(0.094f, 0.001f, 0.094f));

                // Compact VRM power-delivery choke bank directly forward of each CPU socket
                AddBox(mesh, MaterialRole.DarkChassis,
                    new Vec3(cp.X, pcbTopY + 0.010f, cp.Z - 0.072f), new Vec3(0.092f, 0.018f, 0.018f));
                AddBox(mesh, MaterialRole.BrushedMetal,
                    new Vec3(cp.X, pcbTopY + 0.020f, cp.Z - 0.072f), new Vec3(0.084f, 0.003f, 0.012f));

                if (populatedHardware)
                    mesh.Append(ComponentItemsModel.BuildCpu(true, previewTier), cp);
            }

            // 2. ECC RAM DIMM Slots (DarkChassis channel + BrushedMetal ejector clips)
            Vec3[] rams = GetRamSlotPositions(kind);
            for (int r = 0; r < rams.Length; r++)
            {
                Vec3 rp = rams[r];
                AddBox(mesh, MaterialRole.DarkChassis,
                    new Vec3(rp.X, pcbTopY + 0.0045f, rp.Z), new Vec3(0.011f, 0.009f, 0.180f));
                AddBox(mesh, MaterialRole.BrushedMetal,
                    new Vec3(rp.X, pcbTopY + 0.007f, rp.Z - 0.093f), new Vec3(0.010f, 0.012f, 0.005f));
                AddBox(mesh, MaterialRole.BrushedMetal,
                    new Vec3(rp.X, pcbTopY + 0.007f, rp.Z + 0.093f), new Vec3(0.010f, 0.012f, 0.005f));

                if (populatedHardware)
                    mesh.Append(ComponentItemsModel.BuildRamStick(previewTier), rp);
            }

            // 3. Variant-Specific Rear Cooling / Tandem Bulkhead / 90-Degree PCIe x16 Riser Cage
            if (kind == BladeModelKind.Standard)
            {
                for (int sx = -1; sx <= 1; sx += 2)
                {
                    AddChamferedBox(mesh, MaterialRole.DarkChassis,
                        new Vec3(sx * 0.072f, pcbTopY + 0.036f, 0.560f), new Vec3(0.118f, 0.068f, 0.038f), 0.003f);
                    AddBox(mesh, MaterialRole.RecessedDark,
                        new Vec3(sx * 0.072f, pcbTopY + 0.036f, 0.539f), new Vec3(0.094f, 0.052f, 0.003f));
                }
                AddChamferedBox(mesh, MaterialRole.StationSlate,
                    new Vec3(0f, pcbTopY + 0.022f, 0.670f), new Vec3(0.260f, 0.042f, 0.090f), 0.003f);
            }
            else if (kind == BladeModelKind.Heavy)
            {
                // Mid-chassis slim twin high-pressure inter-bank cooling fans at Z = 0.355 (stealth BrushedMetal cap!)
                for (int sx = -1; sx <= 1; sx += 2)
                {
                    AddChamferedBox(mesh, MaterialRole.DarkChassis,
                        new Vec3(sx * 0.076f, pcbTopY + 0.034f, 0.355f), new Vec3(0.124f, 0.064f, 0.028f), 0.0025f);
                    AddBox(mesh, MaterialRole.BrushedMetal,
                        new Vec3(sx * 0.076f, pcbTopY + 0.067f, 0.355f), new Vec3(0.090f, 0.003f, 0.016f));
                }
                AddChamferedBox(mesh, MaterialRole.DarkMetal,
                    new Vec3(0f, pcbTopY + 0.022f, 0.675f), new Vec3(0.270f, 0.042f, 0.074f), 0.003f);
            }
            else if (kind == BladeModelKind.Gpu)
            {
                // 90-Degree Horizontal PCIe x16 Riser Cage on the Right (X = +0.076 .. +0.112, Z = 0.545)
                Vec3 gpuPos = GetGpuSlotPositions(BladeModelKind.Gpu)[0];

                AddBox(mesh, MaterialRole.PcbGreen,
                    new Vec3(0.082f, pcbTopY + 0.026f, 0.525f), new Vec3(0.005f, 0.048f, 0.164f));
                AddChamferedBox(mesh, MaterialRole.DarkChassis,
                    new Vec3(0.072f, gpuPos.Y - 0.015f, 0.525f), new Vec3(0.016f, 0.016f, 0.146f), 0.0015f);
                AddBox(mesh, MaterialRole.GoldContact,
                    new Vec3(0.065f, gpuPos.Y - 0.015f, 0.525f), new Vec3(0.004f, 0.007f, 0.132f));

                // Machined BrushedMetal & DarkMetal GPU support stanchion (cohesive stealth grayscale!)
                AddChamferedBox(mesh, MaterialRole.BrushedMetal,
                    new Vec3(0.118f, pcbTopY + 0.028f, 0.545f), new Vec3(0.044f, 0.052f, 0.280f), 0.003f);
                AddBox(mesh, MaterialRole.DarkMetal,
                    new Vec3(0.118f, pcbTopY + 0.0555f, 0.545f), new Vec3(0.024f, 0.003f, 0.240f));

                // Dedicated Left-Side GPU Flow-Through Cooling Duct & Front Blower
                AddChamferedBox(mesh, MaterialRole.StationSlate,
                    new Vec3(-0.116f, pcbTopY + 0.032f, 0.545f), new Vec3(0.046f, 0.060f, 0.300f), 0.003f);
                AddBox(mesh, MaterialRole.RecessedDark,
                    new Vec3(-0.116f, pcbTopY + 0.032f, 0.394f), new Vec3(0.034f, 0.044f, 0.003f));

                AddChamferedBox(mesh, MaterialRole.DarkChassis,
                    new Vec3(0f, pcbTopY + 0.032f, 0.352f), new Vec3(0.160f, 0.060f, 0.026f), 0.0025f);

                if (populatedHardware)
                {
                    mesh.AppendRotatedZ(ComponentItemsModel.BuildGpuCard(previewTier), gpuPos, GpuRiserRollDegrees);
                }
            }
        }
    }
}
