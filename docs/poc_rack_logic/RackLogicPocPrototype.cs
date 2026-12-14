using System;
using System.IO;
using ModularServerRack.MeshPreview;
using ModularServerRack.Models;
using ProcMeshKit;
using static ProcMeshKit.IndustrialPrimitives;

internal static class Program
{
    private static void Main()
    {
        string artDir = Path.Combine("docs", "poc_rack_logic", "renders");
        Directory.CreateDirectory(artDir);

        MeshData ic10 = BuildIc10Housing1U(populatedChip: true);
        RenderAndValidate(ic10, Path.Combine(artDir, "Poc_LogicIc10_1U.png"));

        MeshData proc = BuildLogicProcessor1U();
        RenderAndValidate(proc, Path.Combine(artDir, "Poc_LogicProcessor_1U.png"));

        MeshData mem = BuildLogicMemory1U();
        RenderAndValidate(mem, Path.Combine(artDir, "Poc_LogicMemory_1U.png"));

        // Side-by-side / stacked lineup of the 3 logic blades for direct comparison
        var stack = new MeshData("Poc_LogicLineup");
        stack.Append(ic10, new Vec3(0f,  0.130f, 0f));
        stack.Append(proc, new Vec3(0f,  0.000f, 0f));
        stack.Append(mem,  new Vec3(0f, -0.130f, 0f));
        RenderAndValidate(stack, Path.Combine(artDir, "Poc_LogicLineup.png"));

        // Hybrid 12U Rack showing Logic Blades integrated with existing Network, Compute, Storage & Blanking Plate!
        var rack = new MeshData("Poc_HybridRack12U");
        rack.Append(ServerRackModel.Build(), Vec3.Zero);
        rack.Append(NetworkChassisModel.Build(true, NetworkChassisModel.PreviewPreset.MixedEnterprise), RackSpecs.GetRackMountOrigin(11, 1));
        rack.Append(ic10, RackSpecs.GetRackMountOrigin(10, 1));
        rack.Append(ic10, RackSpecs.GetRackMountOrigin(9, 1));
        rack.Append(proc, RackSpecs.GetRackMountOrigin(8, 1));
        rack.Append(mem,  RackSpecs.GetRackMountOrigin(7, 1));
        rack.Append(BlankingPlateModel.Build(), RackSpecs.GetRackMountOrigin(6, 1));
        var compute = ComputeServerModel.Build(openLid: false);
        rack.Append(compute, RackSpecs.GetRackMountOrigin(4, 2));
        rack.Append(compute, RackSpecs.GetRackMountOrigin(2, 2));
        rack.Append(StorageServerModel.Build(true), RackSpecs.GetRackMountOrigin(0, 2));
        RenderAndValidate(rack, Path.Combine(artDir, "Poc_HybridRack12U.png"));
    }

    private static void RenderAndValidate(MeshData mesh, string pngPath)
    {
        if (!mesh.Validate(out string report))
            throw new Exception("Validation failed: " + report);
        Console.WriteLine("[OK] " + report);
        SoftwareRenderer.RenderContactSheet(mesh, pngPath, 1120, 880, false);
    }

    // =========================================================================
    // SHARED 1U ENTERPRISE LOGIC BLADE SHELL (Exact millimeter match to NetworkChassis1U!)
    // =========================================================================
    private static void BuildLogic1UShell(
        MeshData mesh,
        MaterialRole accentRole,
        MaterialRole led0 = MaterialRole.LedGreen,
        MaterialRole led1 = MaterialRole.LedCyan,
        MaterialRole led2 = MaterialRole.LedAmber)
    {
        float bodyW = RackSpecs.ServerBodyWidth;   // 0.696
        float earW  = RackSpecs.ServerEarWidth;    // 0.772
        float h     = RackSpecs.Unit1UHeight;      // 0.124
        float depth = RackSpecs.NetworkUnitDepth;  // 0.830
        float cageDepth = 0.034f;
        float topRailY = 0.050f;
        float botRailY = -0.054f;
        float centerY  = -0.004f;

        // 1. Brushed Steel 1U Rack Ears & Hex Bolts
        float earSpanX = (earW - bodyW) * 0.5f + 0.010f;
        for (int sx = -1; sx <= 1; sx += 2)
        {
            float earX = sx * (bodyW * 0.5f + (earW - bodyW) * 0.25f);
            AddChamferedBox(mesh, MaterialRole.BrushedMetal,
                new Vec3(earX, 0f, 0.008f), new Vec3(earSpanX, h - 0.006f, 0.016f), 0.003f);
            AddHexBolt(mesh, MaterialRole.DarkMetal, new Vec3(sx * (earW * 0.5f - 0.018f),  0.032f, 0f), Axis3.Z, -1f, 0.0055f, 0.005f);
            AddHexBolt(mesh, MaterialRole.DarkMetal, new Vec3(sx * (earW * 0.5f - 0.018f), -0.032f, 0f), Axis3.Z, -1f, 0.0055f, 0.005f);
        }

        // 2. StationSlate Recessed Front Surround (aligned to NetworkChassis1U & BlankingPlate1U)
        AddChamferedBox(mesh, MaterialRole.StationSlate,
            new Vec3(0f, topRailY, cageDepth * 0.5f), new Vec3(bodyW, 0.024f, cageDepth), 0.0035f);
        AddChamferedBox(mesh, MaterialRole.StationSlate,
            new Vec3(0f, botRailY, cageDepth * 0.5f), new Vec3(bodyW, 0.016f, cageDepth), 0.0030f);
        for (int sx = -1; sx <= 1; sx += 2)
        {
            AddChamferedBox(mesh, MaterialRole.StationSlate,
                new Vec3(sx * 0.332f, centerY, cageDepth * 0.5f), new Vec3(0.032f, 0.088f, cageDepth), 0.0035f);
        }

        // Restrained PaintableHull top bezel rail + left anodized LabelPlate (X = -0.220) + top-right status pill (X = +0.236)
        AddChamferedBox(mesh, MaterialRole.PaintableHull,
            new Vec3(0f, topRailY, 0.002f), new Vec3(bodyW - 0.024f, 0.018f, 0.010f), 0.0025f);
        AddBox(mesh, MaterialRole.LabelPlate,
            new Vec3(-0.220f, topRailY, -0.0035f), new Vec3(0.165f, 0.014f, 0.003f));

        AddBox(mesh, MaterialRole.StationSlate,
            new Vec3(0.236f, topRailY, -0.0035f), new Vec3(0.136f, 0.016f, 0.005f));
        AddChamferedBox(mesh, MaterialRole.BrushedMetal,
            new Vec3(0.188f, topRailY, -0.0062f), new Vec3(0.024f, 0.010f, 0.0065f), 0.002f);
        AddPilotLamp(mesh, MaterialRole.DarkMetal, led0, new Vec3(0.234f, topRailY, -0.0056f), 0.0048f, RackSpecs.FrontSign, 12);
        AddPilotLamp(mesh, MaterialRole.DarkMetal, led1, new Vec3(0.256f, topRailY, -0.0056f), 0.0048f, RackSpecs.FrontSign, 12);
        AddPilotLamp(mesh, MaterialRole.DarkMetal, led2, new Vec3(0.278f, topRailY, -0.0056f), 0.0048f, RackSpecs.FrontSign, 12);

        // Grounded DarkMetal lower trim + category-coded subtle enterprise asset tag at X = +0.236
        AddBox(mesh, MaterialRole.DarkMetal,
            new Vec3(0f, botRailY, 0.002f), new Vec3(bodyW - 0.024f, 0.010f, 0.008f));
        AddBox(mesh, accentRole,
            new Vec3(0.236f, botRailY, -0.0028f), new Vec3(0.056f, 0.008f, 0.0055f));

        // Recessed front operator deck backing (Z = +0.006 front surface inside the 0.632 x 0.084 opening)
        AddBox(mesh, MaterialRole.DarkChassis,
            new Vec3(0f, centerY, 0.016f), new Vec3(bodyW - 0.028f, 0.088f, 0.020f));

        // 3. Full-Depth Matte StationHull Logic Blade Body (+Z = 0.032 .. 0.830)
        //    Houses the "chip / electronics" section deeply inside the Rack + rear blind-mate backplane dock!
        float rearBodyD = depth - 0.032f;
        AddChamferedBox(mesh, MaterialRole.StationHull,
            new Vec3(0f, 0f, 0.032f + rearBodyD * 0.5f), new Vec3(bodyW, h - 0.006f, rearBodyD), 0.004f);

        // Top dark service cover + subtle embossed chip-heatspreader inspection deck on top of the blade
        AddBox(mesh, MaterialRole.StationSlate,
            new Vec3(0f, h * 0.5f - 0.0025f, 0.032f + rearBodyD * 0.5f), new Vec3(bodyW - 0.056f, 0.004f, rearBodyD - 0.056f));
        // Subtle matte PCB/controller deck detail visible on top when sliding blade in/out
        AddChamferedBox(mesh, MaterialRole.DarkMetal,
            new Vec3(0f, h * 0.5f + 0.0005f, 0.43f), new Vec3(0.26f, 0.004f, 0.34f), 0.0015f);

        // Rear contrasting dark exhaust panels flanking blind-mate backplane power/data dock (+Z)
        for (int sx = -1; sx <= 1; sx += 2)
        {
            AddBox(mesh, MaterialRole.DarkMetal,
                new Vec3(sx * 0.218f, 0f, depth - 0.001f), new Vec3(0.190f, h - 0.034f, 0.006f));
            AddBox(mesh, MaterialRole.RecessedDark,
                new Vec3(sx * 0.218f, 0f, depth + 0.002f), new Vec3(0.168f, h - 0.050f, 0.004f));
        }

        // Blind-mate rear dock matching the Rack's vertical busbar spine
        AddChamferedBox(mesh, MaterialRole.DarkMetal,
            new Vec3(0f, 0f, depth + 0.010f), new Vec3(0.165f, 0.058f, 0.022f), 0.003f);
        AddBox(mesh, MaterialRole.GoldContact,
            new Vec3(0.038f, 0f, depth + 0.022f), new Vec3(0.050f, 0.016f, 0.006f));
        AddBox(mesh, MaterialRole.AccentOrange,
            new Vec3(-0.044f, 0f, depth + 0.022f), new Vec3(0.038f, 0.018f, 0.006f));
    }

    // =========================================================================
    // REUSABLE FRONT CONFIG PANEL PRIMITIVES (Screwdriver Dials, Switch, Readout)
    // =========================================================================

    /// <summary>
    /// Chunky enterprise rotary screwdriver selector dial (30mm brushed metal screw head
    /// with deep diagonal flathead slot, dark bezel collar, index pip, and top anodized label pad).
    /// Designed for effortless first-person Screwdriver targeting!
    /// </summary>
    private static void AddScrewdriverDial(
        MeshData mesh,
        float cx,
        float cy,
        MaterialRole collarRole,
        MaterialRole indexRole,
        float screwRadius = 0.0145f,
        float slotAngleDeg = 35f,
        bool includeTopTag = true)
    {
        // Individual recessed module pocket framing the dial cleanly
        AddChamferedBox(mesh, MaterialRole.StationSlate,
            new Vec3(cx, cy, 0.0035f), new Vec3(0.054f, 0.072f, 0.008f), 0.002f);

        // Top silkscreen legend backing (e.g. "d0".."d5", "IN 1", "OUT", "MODE")
        if (includeTopTag)
        {
            AddBox(mesh, MaterialRole.LabelPlate,
                new Vec3(cx, cy + 0.025f, -0.0012f), new Vec3(0.038f, 0.012f, 0.0025f));
        }

        float dialY = includeTopTag ? (cy - 0.008f) : cy;

        // Outer beveled retaining bezel + subtle top index marker pip
        AddCylinder(mesh, collarRole, new Vec3(cx, dialY, -0.0025f), screwRadius * 1.24f, 0.0055f, Axis3.Z, 12);
        AddBox(mesh, indexRole, new Vec3(cx, dialY + screwRadius * 1.18f, -0.0048f), new Vec3(0.0045f, 0.0055f, 0.0028f));

        // Machined brushed-steel rotary screw head
        AddCylinder(mesh, MaterialRole.BrushedMetal, new Vec3(cx, dialY, -0.0055f), screwRadius, 0.0055f, Axis3.Z, 12);

        // Deep flathead screwdriver slot across the face (rotated subtly for authentic machined look!)
        AddRotatedSlotBar(mesh, MaterialRole.RecessedDark, new Vec3(cx, dialY, -0.0082f),
            screwRadius * 1.62f, screwRadius * 0.28f, 0.0028f, slotAngleDeg);
    }

    private static void AddRotatedSlotBar(MeshData mesh, MaterialRole role, Vec3 center, float len, float thick, float depth, float deg)
    {
        float rad = (float)(deg * Math.PI / 180.0);
        float c = (float)Math.Cos(rad);
        float s = (float)Math.Sin(rad);
        Vec3 u = new Vec3(c, s, 0f) * (len * 0.5f);
        Vec3 v = new Vec3(-s, c, 0f) * (thick * 0.5f);
        Vec3 w = new Vec3(0f, 0f, depth * 0.5f);

        Vec3 p000 = center - u - v - w;
        Vec3 p100 = center + u - v - w;
        Vec3 p110 = center + u + v - w;
        Vec3 p010 = center - u + v - w;
        Vec3 p001 = center - u - v + w;
        Vec3 p101 = center + u - v + w;
        Vec3 p111 = center + u + v + w;
        Vec3 p011 = center - u + v + w;

        Vec3 nFront = Vec3.Back;  // -Z
        Vec3 nBack  = Vec3.Forward;
        Vec3 nU     = new Vec3(c, s, 0f);
        Vec3 nV     = new Vec3(-s, c, 0f);

        mesh.AddFlatQuad(role, p000, p010, p110, p100, nFront);
        mesh.AddFlatQuad(role, p101, p111, p011, p001, nBack);
        mesh.AddFlatQuad(role, p010, p011, p111, p110, nV);
        mesh.AddFlatQuad(role, p100, p101, p001, p000, -nV);
        mesh.AddFlatQuad(role, p100, p110, p111, p101, nU);
        mesh.AddFlatQuad(role, p010, p000, p001, p011, -nU);
    }

    /// <summary>
    /// Compact industrial per-blade Power/Run toggle switch column on the far right (X = +0.282).
    /// </summary>
    private static void AddBladePowerSwitch(MeshData mesh, float cx, float cy, bool poweredOn = true)
    {
        AddChamferedBox(mesh, MaterialRole.StationSlate,
            new Vec3(cx, cy, 0.0035f), new Vec3(0.052f, 0.072f, 0.008f), 0.002f);
        AddBox(mesh, MaterialRole.RecessedDark,
            new Vec3(cx, cy - 0.004f, -0.0010f), new Vec3(0.028f, 0.044f, 0.003f));
        // Rocker paddle (green/red emissive pip + matte dark body)
        AddChamferedBox(mesh, poweredOn ? MaterialRole.LedGreen : MaterialRole.AccentRed,
            new Vec3(cx, cy - 0.004f, -0.0055f), new Vec3(0.022f, 0.034f, 0.009f), 0.002f);
        AddBox(mesh, MaterialRole.DarkMetal,
            new Vec3(cx, cy + 0.025f, -0.0012f), new Vec3(0.032f, 0.007f, 0.0025f));
    }

    /// <summary>
    /// Recessed dark OLED/numeric status display bay (hosts live DiegeticLabelKit text in-game).
    /// </summary>
    private static void AddNumericReadoutBay(MeshData mesh, float cx, float cy, float w, float h)
    {
        AddChamferedBox(mesh, MaterialRole.StationSlate,
            new Vec3(cx, cy, 0.0035f), new Vec3(w + 0.014f, h + 0.016f, 0.008f), 0.0025f);
        AddBox(mesh, MaterialRole.DarkMetal,
            new Vec3(cx, cy, -0.0010f), new Vec3(w + 0.006f, h + 0.008f, 0.004f));
        AddBox(mesh, MaterialRole.ScreenDark,
            new Vec3(cx, cy, -0.0026f), new Vec3(w, h, 0.003f));
    }

    // =========================================================================
    // 1. HERO POC: 1U IC10 PROGRAMMABLE CONTROLLER BLADE
    //    Left: Recessed horizontal IC10 Chip Cartridge Slot (+ seated IC10 chip!)
    //    Center: 6 chunky Screwdriver Pin Dials (d0..d5) in 1 clean row (62mm pitch!)
    //    Right: Per-blade Power / Run toggle switch
    // =========================================================================
    private static MeshData BuildIc10Housing1U(bool populatedChip = true)
    {
        var mesh = new MeshData("Poc_LogicIc10_1U");
        BuildLogic1UShell(mesh, MaterialRole.AccentOrange, MaterialRole.LedGreen, MaterialRole.LedCyan, MaterialRole.LedRed);

        float cy = -0.004f;

        // Left Zone (X = -0.232, width = 152mm): Horizontal IC10 Chip Cartridge Dock!
        float dockX = -0.232f;
        AddChamferedBox(mesh, MaterialRole.StationSlate,
            new Vec3(dockX, cy, 0.0035f), new Vec3(0.152f, 0.072f, 0.008f), 0.0025f);
        // Deep dark recessed slot throat
        AddBox(mesh, MaterialRole.RecessedDark,
            new Vec3(dockX + 0.006f, cy - 0.004f, 0.0010f), new Vec3(0.118f, 0.044f, 0.012f));
        // Top "IC10 SLOT" anodized legend strip
        AddBox(mesh, MaterialRole.LabelPlate,
            new Vec3(dockX + 0.006f, cy + 0.025f, -0.0012f), new Vec3(0.096f, 0.011f, 0.0025f));
        // Left spring-loaded brushed-metal chip eject lever + orange thumb tip
        AddChamferedBox(mesh, MaterialRole.BrushedMetal,
            new Vec3(dockX - 0.064f, cy - 0.004f, -0.0035f), new Vec3(0.012f, 0.046f, 0.009f), 0.002f);
        AddBox(mesh, MaterialRole.AccentOrange,
            new Vec3(dockX - 0.064f, cy + 0.013f, -0.0075f), new Vec3(0.012f, 0.010f, 0.003f));

        if (populatedChip)
        {
            // Seated IC10 DIP chip cartridge visible snugly inside the horizontal dock!
            float chipX = dockX + 0.006f;
            float chipY = cy - 0.004f;
            // Green PCB carrier tongue + matte black IC10 silicon package + brushed contact legs
            AddBox(mesh, MaterialRole.PcbGreen,
                new Vec3(chipX, chipY, -0.0015f), new Vec3(0.106f, 0.032f, 0.006f));
            AddChamferedBox(mesh, MaterialRole.DarkChassis,
                new Vec3(chipX, chipY, -0.0050f), new Vec3(0.092f, 0.024f, 0.008f), 0.002f);
            // Gold pin-1 index notch + ceramic stripe on the IC10 chip face
            AddBox(mesh, MaterialRole.GoldContact,
                new Vec3(chipX - 0.036f, chipY, -0.0092f), new Vec3(0.008f, 0.012f, 0.0018f));
            AddBox(mesh, MaterialRole.BrushedMetal,
                new Vec3(chipX + 0.010f, chipY, -0.0092f), new Vec3(0.058f, 0.006f, 0.0016f));
            // Upper & lower rows of tiny brushed DIP pin shoulders (bold 5mm spacing, zero shimmer!)
            for (int p = -3; p <= 3; p++)
            {
                float px = chipX + p * 0.012f;
                for (int sy = -1; sy <= 1; sy += 2)
                {
                    AddBox(mesh, MaterialRole.BrushedMetal,
                        new Vec3(px, chipY + sy * 0.014f, -0.0038f), new Vec3(0.005f, 0.004f, 0.004f));
                }
            }
        }

        // Center-Right Zone (X = -0.118 .. +0.202): 6 chunky rotary screwdriver dials (d0..d5) at 64mm pitch!
        float[] angles = { 25f, -40f, 70f, 10f, -65f, 45f };
        for (int i = 0; i < 6; i++)
        {
            float dx = -0.118f + i * 0.062f; // -0.118, -0.056, +0.006, +0.068, +0.130, +0.192
            AddScrewdriverDial(mesh, dx, cy, MaterialRole.DarkMetal, MaterialRole.AccentOrange,
                screwRadius: 0.0145f, slotAngleDeg: angles[i], includeTopTag: true);
        }

        // Far-Right Zone (X = +0.280): Per-blade Power/Run toggle switch
        AddBladePowerSwitch(mesh, 0.280f, cy, poweredOn: true);

        return mesh;
    }

    // =========================================================================
    // 2. POC: 1U LOGIC PROCESSOR BLADE (Math / Compare / Select / PID / Reader / Writer)
    //    Left: In 1 + In 2 Screwdriver Dials
    //    Center: Operation/Mode Dial (Blue accent ring) + Digital Telemetry Window
    //    Right: Out Screwdriver Dial + Power toggle
    // =========================================================================
    private static MeshData BuildLogicProcessor1U()
    {
        var mesh = new MeshData("Poc_LogicProcessor_1U");
        BuildLogic1UShell(mesh, MaterialRole.AccentBlue, MaterialRole.LedGreen, MaterialRole.LedCyan, MaterialRole.LedAmber);

        float cy = -0.004f;

        // Left: In 1 & In 2 device selector screws
        AddScrewdriverDial(mesh, -0.278f, cy, MaterialRole.DarkMetal, MaterialRole.AccentBlue, 0.015f, -30f);
        AddScrewdriverDial(mesh, -0.214f, cy, MaterialRole.DarkMetal, MaterialRole.AccentBlue, 0.015f,  45f);

        // Center-Left: Operation / Mode selector screw (distinct burnt-orange collar ring!)
        AddScrewdriverDial(mesh, -0.134f, cy, MaterialRole.AccentOrange, MaterialRole.GoldContact, 0.015f, 0f);

        // Center-Right: Live recessed digital mode & result readout window (190mm x 54mm!)
        AddNumericReadoutBay(mesh, 0.018f, cy, 0.196f, 0.054f);
        // Subtle green telemetry bar graphic hint inside the screen
        AddBox(mesh, MaterialRole.LedCyan, new Vec3(-0.040f, cy + 0.012f, -0.0044f), new Vec3(0.056f, 0.009f, 0.0012f));
        AddBox(mesh, MaterialRole.LedGreen, new Vec3(0.025f, cy - 0.010f, -0.0044f), new Vec3(0.110f, 0.012f, 0.0012f));

        // Right: Output / Target device selector screw + Power switch
        AddScrewdriverDial(mesh, 0.194f, cy, MaterialRole.DarkMetal, MaterialRole.AccentOrange, 0.015f, 60f);
        AddBladePowerSwitch(mesh, 0.280f, cy, poweredOn: true);

        return mesh;
    }

    // =========================================================================
    // 3. POC: 1U LOGIC MEMORY / SETPOINT BLADE
    //    Left: Wide high-visibility live numeric readout display
    //    Center-Right: Precision Value Screwdriver Encoder Dial + Sign/Mode trim
    //    Right: Per-blade Power toggle
    // =========================================================================
    private static MeshData BuildLogicMemory1U()
    {
        var mesh = new MeshData("Poc_LogicMemory_1U");
        BuildLogic1UShell(mesh, MaterialRole.AccentRed, MaterialRole.LedGreen, MaterialRole.LedCyan, MaterialRole.LedAmber);

        float cy = -0.004f;

        // Left-Center: Wide high-visibility digital value display (340mm x 56mm!)
        AddNumericReadoutBay(mesh, -0.128f, cy, 0.340f, 0.056f);
        AddBox(mesh, MaterialRole.LedAmber, new Vec3(-0.180f, cy, -0.0044f), new Vec3(0.140f, 0.016f, 0.0012f));

        // Center-Right: Precision Value Screwdriver Encoder Dial (slightly larger 17mm machined dial!)
        AddChamferedBox(mesh, MaterialRole.StationSlate,
            new Vec3(0.140f, cy, 0.0035f), new Vec3(0.148f, 0.072f, 0.008f), 0.0025f);
        AddBox(mesh, MaterialRole.LabelPlate,
            new Vec3(0.100f, cy + 0.016f, -0.0012f), new Vec3(0.054f, 0.016f, 0.0025f));
        AddBox(mesh, MaterialRole.AccentRed,
            new Vec3(0.100f, cy - 0.012f, -0.0012f), new Vec3(0.054f, 0.012f, 0.0025f));

        // Prominent precision rotary screw on right half of the encoder block
        float sx = 0.172f;
        AddCylinder(mesh, MaterialRole.DarkMetal,    new Vec3(sx, cy, -0.0028f), 0.022f, 0.006f, Axis3.Z, 16);
        AddCylinder(mesh, MaterialRole.BrushedMetal, new Vec3(sx, cy, -0.0060f), 0.018f, 0.006f, Axis3.Z, 16);
        AddBox(mesh, MaterialRole.AccentRed,         new Vec3(sx, cy + 0.021f, -0.0052f), new Vec3(0.005f, 0.006f, 0.003f));
        AddRotatedSlotBar(mesh, MaterialRole.RecessedDark, new Vec3(sx, cy, -0.0090f), 0.029f, 0.005f, 0.003f, 20f);

        // Far-Right: Per-blade Power toggle
        AddBladePowerSwitch(mesh, 0.280f, cy, poweredOn: true);

        return mesh;
    }
}
