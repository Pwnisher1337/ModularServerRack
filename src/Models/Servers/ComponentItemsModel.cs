using System;
using ProcMeshKit;
using static ProcMeshKit.IndustrialPrimitives;

namespace ModularServerRack.Models
{
    /// <summary>
    /// Detailed 3D models for all 4 handheld/swappable hardware items with T1..T4 visual distinction:
    ///   - ItemServerCpu   (substrate + gold contacts + IHS + tier-scaled cooler fins/heatpipes)
    ///   - ItemServerRam   (PCB + gold edge fingers + tier-styled heatspreader & LED crest)
    ///   - ItemServerGpu   (dual-fan industrial accelerator shroud + tier heatpipes & trim)
    ///   - ItemServerDrive (front-loading 3.5" enterprise hot-swap caddy with tier latch & LEDs)
    /// </summary>
    public static class ComponentItemsModel
    {
        public static MaterialRole GetTierTrim(int tier)
        {
            switch (tier)
            {
                case 1: return MaterialRole.BrushedMetal;
                case 2: return MaterialRole.AccentOrange;
                case 3: return MaterialRole.CopperAccent;
                default: return MaterialRole.GoldContact;
            }
        }

        public static MaterialRole GetTierLed(int tier)
        {
            switch (tier)
            {
                case 1: return MaterialRole.LedGreen;
                case 2: return MaterialRole.LedAmber;
                case 3: return MaterialRole.LedCyan;
                default: return MaterialRole.LedCyan;
            }
        }

        /// <summary>
        /// Authentic 2U Enterprise Server CPU + Progressive 5-Fin Passive Heatsink (zero emissives!).
        /// Constant 0.080 x 0.084m footprint growing strictly vertically in height (26 -> 36 -> 46 -> 56mm),
        /// featuring a flush square center vapor-chamber thermal core, slim base thermal gasket, and 4 matching
        /// corner hold-down bolts colored by tier (Black -> Gray -> Bronze/Copper -> Gold).
        /// </summary>
        public static MeshData BuildCpu(bool includeHeatsinkFinBlock = true, int tier = 1)
        {
            var mesh = new MeshData($"ItemServerCpu_T{tier}");

            // Bottom gold LGA contact array (Y = 0.0000 .. 0.0030) cleanly underneath PcbGreen (Y = 0.0020 .. 0.0110) -> 2.0mm clearance, zero Z-fighting!
            AddBox(mesh, MaterialRole.GoldContact, new Vec3(0f, 0.0015f, 0f), new Vec3(0.094f, 0.0030f, 0.094f));
            AddChamferedBox(mesh, MaterialRole.PcbGreen, new Vec3(0f, 0.0065f, 0f), new Vec3(0.110f, 0.0090f, 0.110f), 0.002f);

            // Pin-1 alignment marker tucked cleanly on the outer PCB corner
            AddBox(mesh, MaterialRole.GoldContact, new Vec3(-0.0485f, 0.0112f, -0.0485f), new Vec3(0.010f, 0.002f, 0.010f));

            // Stepped brushed-metal Integrated Heat Spreader (IHS)
            AddChamferedBox(mesh, MaterialRole.BrushedMetal, new Vec3(0f, 0.0155f, 0f), new Vec3(0.082f, 0.010f, 0.082f), 0.0025f);

            if (includeHeatsinkFinBlock)
            {
                // Unified tier accent color (matches RAM exactly: T1 Black, T2 Gray, T3 Copper, T4 Gold!)
                MaterialRole tierMat = tier == 1 ? MaterialRole.RecessedDark
                                     : tier == 2 ? MaterialRole.BrushedMetal
                                     : tier == 3 ? MaterialRole.CopperAccent
                                     : MaterialRole.GoldContact;

                // Base hold-down flange with 4 tier-colored corner Torx/hex socket mounting screws
                AddBox(mesh, MaterialRole.DarkMetal, new Vec3(0f, 0.0215f, 0f), new Vec3(0.098f, 0.004f, 0.098f));
                for (int sx = -1; sx <= 1; sx += 2)
                {
                    for (int sz = -1; sz <= 1; sz += 2)
                    {
                        AddHexBolt(mesh, tierMat,
                            new Vec3(sx * 0.044f, 0.0235f, sz * 0.044f), Axis3.Y, 1f, 0.0042f, 0.0048f);
                    }
                }

                // Consistent footprint across all tiers — grows strictly in height as higher tiers shed more heat!
                const float blockW = 0.080f;
                const float blockD = 0.084f;
                float finH = tier == 1 ? 0.026f : (tier == 2 ? 0.036f : (tier == 3 ? 0.046f : 0.056f));

                // Consistent T1 DarkMetal coldplate + slim tier-colored base thermal gasket band (+2.2mm clear of flange top!)
                float coldplateTopY = 0.031f;
                AddChamferedBox(mesh, MaterialRole.DarkMetal,
                    new Vec3(0f, 0.0265f, 0f), new Vec3(blockW + 0.004f, 0.009f, blockD + 0.004f), 0.002f);
                AddBox(mesh, tierMat,
                    new Vec3(0f, 0.0245f, 0f), new Vec3(blockW + 0.006f, 0.0024f, blockD + 0.006f));

                // 5 chunky AA-friendly StationSlate airflow fins
                const int fins = 5;
                float finThick = 0.0076f;
                float spanX = blockW - finThick;
                for (int i = 0; i < fins; i++)
                {
                    float fx = -spanX * 0.5f + (spanX * i) / (fins - 1);
                    AddBox(mesh, MaterialRole.StationSlate,
                        new Vec3(fx, coldplateTopY + finH * 0.5f, 0f), new Vec3(finThick, finH, blockD));
                }

                // Option 3: Flush machined square tier-colored center thermal core rising cleanly inside the fin block!
                AddChamferedBox(mesh, tierMat,
                    new Vec3(0f, coldplateTopY + (finH + 0.003f) * 0.5f, 0f),
                    new Vec3(0.036f, finH + 0.003f, 0.036f), 0.0025f);
            }

            return mesh;
        }

        /// <summary>
        /// Authentic bare-PCB Enterprise ECC Server RDIMM/LRDIMM (zero gamer RGB or spiky heatspreaders!).
        /// Visually encodes tier via physical DRAM chip count, row stacking, and industrial IC package caps:
        ///   - T1:  4 chips/side (1x4) — plain black silicon ICs on bare green PCB
        ///   - T2:  6 chips/side (1x6) — dark slate ICs with brushed-steel RCD & silver top bus
        ///   - T3:  8 chips/side (2x4) — taller dual-row LRDIMM with copper thermal IC caps & copper top bus
        ///   - T4: 12 chips/side (2x6) — max-density dual-row LRDIMM with gold-lidded ceramic IC caps & gold top bus
        /// </summary>
        public static MeshData BuildRamStick(int tier = 1)
        {
            var mesh = new MeshData($"ItemServerRam_T{tier}");

            float len = 0.175f;
            float pcbThick = 0.0044f;
            float h = tier <= 1 ? 0.056f : (tier == 2 ? 0.058f : (tier == 3 ? 0.064f : 0.068f));

            // Bottom gold DIMM edge-connector fingers split by the authentic center alignment key notch
            AddBox(mesh, MaterialRole.GoldContact, new Vec3(0f, 0.0045f, -0.044f), new Vec3(0.0052f, 0.009f, 0.076f));
            AddBox(mesh, MaterialRole.GoldContact, new Vec3(0f, 0.0045f,  0.044f), new Vec3(0.0052f, 0.009f, 0.076f));

            // Clean bare green server PCB with REAL physical side DIMM latch cutout notches (no protruding bumps!)
            float notchBotY = 0.021f;
            float notchTopY = 0.028f;
            AddBox(mesh, MaterialRole.PcbGreen, new Vec3(0f, (0.008f + notchBotY) * 0.5f, 0f), new Vec3(pcbThick, notchBotY - 0.008f, len));
            AddBox(mesh, MaterialRole.PcbGreen, new Vec3(0f, (notchBotY + notchTopY) * 0.5f, 0f), new Vec3(pcbThick, notchTopY - notchBotY, len - 0.008f));
            AddBox(mesh, MaterialRole.PcbGreen, new Vec3(0f, (notchTopY + h) * 0.5f, 0f), new Vec3(pcbThick, h - notchTopY, len));

            // Tier-specific DRAM chip count, row stacking, and solid single-color industrial IC package (NO border, NO emissive LEDs!)
            int rows = tier >= 3 ? 2 : 1;
            int colsPerHalf = (tier == 1 || tier == 3) ? 2 : 3; // T1=4/side, T2=6/side, T3=8/side, T4=12/side
            MaterialRole chipRole = tier == 1 ? MaterialRole.RecessedDark
                                  : tier == 2 ? MaterialRole.BrushedMetal
                                  : tier == 3 ? MaterialRole.CopperAccent
                                  : MaterialRole.GoldContact;
            // Consistent DarkMetal gray center RCD/PMIC controller chip across all 4 tiers
            MaterialRole rcdRole = MaterialRole.DarkMetal;

            // Central Registering Clock Driver (RCD) / PMIC controller IC + white ECC spec sticker strip
            float rcdY = 0.014f + (h - 0.018f) * 0.48f;
            float rcdH = rows == 2 ? 0.024f : 0.020f;
            for (int sx = -1; sx <= 1; sx += 2)
            {
                float faceX = sx * (pcbThick * 0.5f + 0.0016f);
                AddBox(mesh, rcdRole, new Vec3(faceX, rcdY, 0f), new Vec3(0.0032f, rcdH, 0.014f));
                // Non-emissive Stationeers industrial red ECC spec/capacitor tag on lower-center PCB
                AddBox(mesh, MaterialRole.AccentRed,
                    new Vec3(sx * (pcbThick * 0.5f + 0.0007f), 0.0145f, 0f), new Vec3(0.0014f, 0.0055f, 0.024f));
            }

            // Solid single-color DRAM silicon packages arrayed symmetrically on BOTH sides of the PCB
            float chipW = colsPerHalf == 2 ? 0.022f : 0.017f;
            float chipH = rows == 1 ? 0.024f : 0.0175f;
            float chipDepth = 0.0032f;
            float halfStartZ = 0.021f;
            float halfEndZ = len * 0.5f - 0.010f; // 0.0775

            for (int row = 0; row < rows; row++)
            {
                float cy = rows == 1
                    ? 0.034f
                    : (row == 0 ? 0.027f : 0.0495f);

                for (int sideZ = -1; sideZ <= 1; sideZ += 2)
                {
                    for (int col = 0; col < colsPerHalf; col++)
                    {
                        float t = colsPerHalf == 1 ? 0.5f : (col + 0.5f) / colsPerHalf;
                        float cz = sideZ * (halfStartZ + t * (halfEndZ - halfStartZ));

                        for (int sx = -1; sx <= 1; sx += 2)
                        {
                            float cx = sx * (pcbThick * 0.5f + chipDepth * 0.5f);
                            AddBox(mesh, chipRole, new Vec3(cx, cy, cz), new Vec3(chipDepth, chipH, chipW));
                        }
                    }
                }
            }

            // Full-length non-emissive top edge stiffener rail matching each tier's chip color (readable top-down too!)
            AddBox(mesh, chipRole, new Vec3(0f, h + 0.0011f, 0f), new Vec3(pcbThick + 0.0016f, 0.0022f, len));

            return mesh;
        }

        /// <summary>
        /// Authentic Enterprise Datacenter PCIe Accelerator GPU (NVIDIA A100/H100 / Tesla passive flow-through style).
        /// Zero consumer dual-fan gaming shrouds and zero emissive RGB LEDs!
        /// Uses our unified T1..T4 industrial metal tier language (Black -> Gray -> Bronze/Copper -> Gold)
        /// plus progressive card thickness (slim 1-slot T1 up to heavy dual-slot flagship T4) while keeping
        /// the PCB & gold PCIe x16 edge connector locked at X = -0.015m for exact motherboard slot alignment.
        /// </summary>
        public static MeshData BuildGpuCard(int tier = 2)
        {
            var mesh = new MeshData($"ItemServerGpu_T{tier}");

            // Unified tier accent color (matches RAM & CPU: T1 Black, T2 Gray, T3 Bronze/Copper, T4 Gold!)
            MaterialRole tierMat = tier == 1 ? MaterialRole.RecessedDark
                                 : tier == 2 ? MaterialRole.BrushedMetal
                                 : tier == 3 ? MaterialRole.CopperAccent
                                 : MaterialRole.GoldContact;

            const float len = 0.310f;
            const float h = 0.124f;
            const float baseY = 0.012f; // clears the gold PCIe x16 edge connector fingers cleanly
            float midY = baseY + h * 0.5f;
            float topY = baseY + h;

            // Lock PCIe PCB at X = -0.015m so every tier drops dead-center into ComputeServerModel's PCIe x16 slot!
            const float pcbX = -0.015f;
            const float backplateX = pcbX - 0.0055f; // -0.0205
            float shroudDepthX = tier == 1 ? 0.024f : (tier == 2 ? 0.032f : (tier == 3 ? 0.038f : 0.044f));
            float shroudMinX = pcbX + 0.0025f;
            float shroudCenterX = shroudMinX + shroudDepthX * 0.5f;
            float shroudOuterX = shroudMinX + shroudDepthX;

            // ------------------------------------------------------------------
            // 1. Structural Backplate (-X side) with Machined Ribbing & Tier Stripe
            // ------------------------------------------------------------------
            AddChamferedBox(mesh, MaterialRole.DarkMetal,
                new Vec3(backplateX, midY, 0f), new Vec3(0.0055f, h - 0.004f, len), 0.0018f);
            // Machined backplate stiffener ribs & central GPU die retention X-plate detail (visible from left!)
            AddBox(mesh, MaterialRole.StationSlate,
                new Vec3(backplateX - 0.0032f, midY, -0.020f), new Vec3(0.0016f, 0.052f, 0.052f));
            AddBox(mesh, tierMat,
                new Vec3(backplateX - 0.0042f, midY, -0.020f), new Vec3(0.0012f, 0.024f, 0.024f));
            // Clean horizontal tier accent band along upper backplate
            AddBox(mesh, tierMat,
                new Vec3(backplateX - 0.0032f, topY - 0.018f, 0f), new Vec3(0.0014f, 0.009f, len - 0.026f));

            // ------------------------------------------------------------------
            // 2. Green Server PCB + Gold PCIe x16 Edge Fingers
            // ------------------------------------------------------------------
            AddBox(mesh, MaterialRole.PcbGreen,
                new Vec3(pcbX, midY, 0f), new Vec3(0.005f, h - 0.008f, len - 0.008f));
            AddBox(mesh, MaterialRole.GoldContact,
                new Vec3(pcbX, 0.006f, -0.020f), new Vec3(0.005f, 0.012f, 0.136f));
            // Small rear-key PCIe retention hook behind the gold edge connector
            AddBox(mesh, MaterialRole.PcbGreen,
                new Vec3(pcbX, 0.007f, 0.062f), new Vec3(0.005f, 0.010f, 0.016f));

            // ------------------------------------------------------------------
            // 3. Monolithic Passive Flow-Through Enterprise Shroud (+X side)
            //    (Clean anodized StationSlate armor + recessed airflow channel + bold tier trim!)
            // ------------------------------------------------------------------
            AddChamferedBox(mesh, MaterialRole.StationSlate,
                new Vec3(shroudCenterX, midY, 0f), new Vec3(shroudDepthX, h - 0.004f, len), 0.0055f);

            // Front (-Z) & Rear (+Z) dark open flow-through cooling tunnel openings (server fans blow air straight through!)
            float intakeW = Math.Max(0.012f, shroudDepthX - 0.010f);
            AddBox(mesh, MaterialRole.RecessedDark,
                new Vec3(shroudCenterX, midY, -len * 0.5f - 0.0008f), new Vec3(intakeW, h - 0.026f, 0.003f));
            // Subtle horizontal heatsink baffle lines inside the front intake tunnel
            for (int b = -1; b <= 1; b++)
            {
                AddBox(mesh, MaterialRole.DarkMetal,
                    new Vec3(shroudCenterX, midY + b * 0.024f, -len * 0.5f - 0.0018f), new Vec3(intakeW - 0.002f, 0.006f, 0.002f));
            }

            // Outer +X Enterprise Sculpted Side Panel: dark recessed heatsink window + bold tier-colored chassis trim!
            AddBox(mesh, MaterialRole.RecessedDark,
                new Vec3(shroudOuterX + 0.0005f, midY, 0f), new Vec3(0.002f, h - 0.044f, len - 0.056f));
            // Chunky exposed internal cooling ribs inside side recessed window (AA-friendly, 4 bold dark plates)
            for (int r = -1; r <= 1; r++)
            {
                AddBox(mesh, MaterialRole.DarkMetal,
                    new Vec3(shroudOuterX + 0.0014f, midY + r * 0.022f, 0f), new Vec3(0.0018f, 0.007f, len - 0.068f));
            }

            // Signature Enterprise Side Armor Trim: upper & lower tier-colored machined accent bars + front/rear end-caps!
            AddChamferedBox(mesh, tierMat,
                new Vec3(shroudOuterX + 0.0012f, topY - 0.015f, 0f), new Vec3(0.004f, 0.012f, len - 0.024f), 0.0012f);
            AddChamferedBox(mesh, tierMat,
                new Vec3(shroudOuterX + 0.0012f, baseY + 0.015f, 0f), new Vec3(0.004f, 0.010f, len - 0.024f), 0.0012f);
            // Center vertical structural bridge clasp across the side shroud (scales boldest on T3/T4!)
            float claspW = tier >= 3 ? 0.052f : 0.036f;
            AddChamferedBox(mesh, MaterialRole.DarkChassis,
                new Vec3(shroudOuterX + 0.0018f, midY, -0.010f), new Vec3(0.005f, h - 0.036f, claspW), 0.0015f);
            AddBox(mesh, tierMat,
                new Vec3(shroudOuterX + 0.0045f, midY, -0.010f), new Vec3(0.0015f, h - 0.056f, claspW - 0.016f));

            // ------------------------------------------------------------------
            // 4. Top Edge (+Y) — High-Visibility Tier Spine & Enterprise Interconnects
            //    (Makes all 4 GPU tiers immediately readable straight top-down inside the Compute Server!)
            // ------------------------------------------------------------------
            float topSpineW = Math.Max(0.014f, shroudDepthX - 0.008f);
            AddChamferedBox(mesh, tierMat,
                new Vec3(shroudCenterX, topY + 0.0015f, 0f), new Vec3(topSpineW, 0.006f, len - 0.022f), 0.0015f);

            // Top enterprise high-speed NVLink / fabric bridge headers on T3 & T4 (non-emissive!)
            if (tier >= 3)
            {
                int bridges = tier >= 4 ? 2 : 1;
                for (int b = 0; b < bridges; b++)
                {
                    float bz = bridges == 1 ? -0.075f : (-0.095f + b * 0.052f);
                    AddChamferedBox(mesh, MaterialRole.DarkChassis,
                        new Vec3(pcbX + 0.004f, topY + 0.0055f, bz), new Vec3(0.014f, 0.010f, 0.036f), 0.0015f);
                    AddBox(mesh, tierMat,
                        new Vec3(pcbX + 0.004f, topY + 0.011f, bz), new Vec3(0.010f, 0.002f, 0.026f));
                }
            }

            // Enterprise EPS-12V 8-pin power header mounted cleanly at the FRONT-TOP/TAIL edge (real datacenter style!)
            AddChamferedBox(mesh, MaterialRole.RecessedDark,
                new Vec3(shroudCenterX, topY - 0.018f, -len * 0.5f - 0.004f), new Vec3(0.016f, 0.016f, 0.010f), 0.0015f);

            // ------------------------------------------------------------------
            // 5. Vented Full-Height Enterprise L-Shaped PCIe Rear I/O Bracket (+Z end)
            // ------------------------------------------------------------------
            float bracketW = (shroudOuterX - backplateX) + 0.008f;
            float bracketCenterX = (shroudOuterX + backplateX) * 0.5f;
            AddChamferedBox(mesh, MaterialRole.BrushedMetal,
                new Vec3(bracketCenterX, midY, len * 0.5f + 0.004f), new Vec3(bracketW, h + 0.006f, 0.007f), 0.0015f);
            // Authentic PCIe top L-mounting flange tab
            AddBox(mesh, MaterialRole.BrushedMetal,
                new Vec3(bracketCenterX, topY + 0.005f, len * 0.5f + 0.012f), new Vec3(bracketW, 0.005f, 0.014f));
            // Recessed dark rear airflow exhaust vent opening on the I/O bracket (real headless datacenter GPU!)
            AddBox(mesh, MaterialRole.RecessedDark,
                new Vec3(shroudCenterX, midY, len * 0.5f + 0.0072f), new Vec3(intakeW, h - 0.028f, 0.0025f));
            for (int b = -1; b <= 1; b++)
            {
                AddBox(mesh, MaterialRole.BrushedMetal,
                    new Vec3(shroudCenterX, midY + b * 0.024f, len * 0.5f + 0.0084f), new Vec3(intakeW + 0.001f, 0.005f, 0.0015f));
            }

            return mesh;
        }

        /// <summary>
        /// Vertical Enterprise All-Flash Hot-Swap NVMe SSD Blade (faces -Z front, extends into +Z depth).
        /// Fits 8-across vertically inside the 2U All-Flash Storage Server (62 x 164mm blade face).
        /// Uses our unified T1..T4 tier language (Black -> Gray -> Bronze/Copper -> Gold) + progressive
        /// vertical cooling fin density, zero thin shimmering horizontal grating, and a single smooth domed
        /// top activity LED (power-driven in-game: off in-hand/unpowered, lit when slotted in a powered Rack!).
        /// </summary>
        public static MeshData BuildStorageDrive(bool activeLed = true, int tier = 2, bool includeDynamicFaultLeds = false)
        {
            var mesh = new MeshData($"ItemServerDrive_T{tier}");

            // Unified tier accent color (matches RAM, CPU & GPU: T1 Black, T2 Gray, T3 Bronze/Copper, T4 Gold!)
            MaterialRole tierMat = tier == 1 ? MaterialRole.RecessedDark
                                 : tier == 2 ? MaterialRole.BrushedMetal
                                 : tier == 3 ? MaterialRole.CopperAccent
                                 : MaterialRole.GoldContact;

            const float faceW = 0.062f;
            const float faceH = 0.164f;
            const float sledDepth = 0.226f;

            // ------------------------------------------------------------------
            // 1. Sleek Vertical Enterprise NVMe SSD Enclosure & Guide Rails (+Z)
            // ------------------------------------------------------------------
            AddChamferedBox(mesh, MaterialRole.StationSlate,
                new Vec3(0f, 0f, sledDepth * 0.5f + 0.014f), new Vec3(faceW - 0.012f, faceH - 0.018f, sledDepth - 0.016f), 0.003f);

            // Top & bottom brushed aluminum sled slide rails
            for (int sy = -1; sy <= 1; sy += 2)
            {
                AddBox(mesh, MaterialRole.BrushedMetal,
                    new Vec3(0f, sy * (faceH * 0.5f - 0.006f), sledDepth * 0.5f + 0.008f),
                    new Vec3(faceW - 0.008f, 0.007f, sledDepth - 0.004f));
            }

            // Rear vertical gold U.2/NVMe backplane connector blade
            AddBox(mesh, MaterialRole.GoldContact, new Vec3(0f, 0f, sledDepth + 0.010f), new Vec3(0.010f, 0.068f, 0.010f));

            // ------------------------------------------------------------------
            // 2. Vertical Front Blade Face (Zero Thin Shimmering Grating!)
            // ------------------------------------------------------------------
            // Outer dark chamfered carrier bezel
            AddChamferedBox(mesh, MaterialRole.DarkChassis,
                new Vec3(0f, 0f, 0.009f), new Vec3(faceW, faceH, 0.018f), 0.003f);

            // Top tier-colored speed/capacity header bar + activity lamp + stacked SMART Amber/Red fault pips
            AddBox(mesh, tierMat,
                new Vec3(-0.013f, 0.068f, -0.0012f), new Vec3(0.024f, 0.014f, 0.004f));
            AddPilotLamp(mesh, MaterialRole.DarkMetal,
                activeLed ? MaterialRole.LedCyan : MaterialRole.RecessedDark,
                new Vec3(0.0095f, 0.068f, 0.000f), 0.0038f, RackSpecs.FrontSign, 10);
            AddPilotLamp(mesh, MaterialRole.DarkMetal,
                (activeLed && includeDynamicFaultLeds) ? MaterialRole.LedAmber : MaterialRole.RecessedDark,
                new Vec3(0.0215f, 0.0722f, 0.000f), 0.0020f, RackSpecs.FrontSign, 8);
            AddPilotLamp(mesh, MaterialRole.DarkMetal,
                (activeLed && includeDynamicFaultLeds) ? MaterialRole.LedRed : MaterialRole.RecessedDark,
                new Vec3(0.0215f, 0.0638f, 0.000f), 0.0020f, RackSpecs.FrontSign, 8);

            // Refined Option 1: Tall sculpted dark-slate armor blade framed in a crisp recessed shadow reveal
            // (zero redundant lower bars; high contrast for T1 Black, T2 Gray, T3 Copper & T4 Gold!)
            AddBox(mesh, MaterialRole.RecessedDark,
                new Vec3(0f, 0f, -0.001f), new Vec3(faceW - 0.010f, 0.112f, 0.004f));
            AddChamferedBox(mesh, MaterialRole.StationSlate,
                new Vec3(0f, 0f, -0.003f), new Vec3(faceW - 0.016f, 0.104f, 0.006f), 0.0028f);

            // Bottom quick-release tier indicator / thumb latch (Black -> Gray -> Bronze/Copper -> Gold)
            AddChamferedBox(mesh, tierMat,
                new Vec3(0f, -0.068f, -0.0045f), new Vec3(faceW - 0.014f, 0.016f, 0.010f), 0.0025f);

            return mesh;
        }

        /// <summary>
        /// Hot-Swap Enterprise LAN Switch Module (T1..T4) for the 1U Modular Network Chassis.
        /// Fits a 146mm x 76mm horizontal front line-card bay and scales internal fabric capacity both visually
        /// and by our unified tier palette (T1 Black -> T2 Gray -> T3 Copper -> T4 Gold):
        ///   - T1 (Black):  4x chunky 1G RJ45 copper ports
        ///   - T2 (Gray):   8x 10G RJ45 copper ports (2 rows x 4)
        ///   - T3 (Copper): Hybrid 6x RJ45 + 2x SFP+ optical cages with copper pull-bails
        ///   - T4 (Gold):   4x high-density QSFP28 optical fabric spine cages with gold pull-bails
        /// Power-driven smooth domed GREEN activity LED (unlit in-hand / unpowered).
        /// Local origin: center of front faceplate at Z = 0 (facing -Z), sled extends +Z.
        /// </summary>
        public static MeshData BuildLanModule(bool activeLed = true, int tier = 2)
        {
            var mesh = new MeshData($"ItemNetworkLan_T{tier}");
            MaterialRole tierMat = TierMaterial(tier);

            BuildNetworkModuleShell(mesh, tierMat, activeLed, MaterialRole.LedGreen, keyingBadgeMat: null);

            // Center recessed dark port bay: X in [-0.046, +0.044], Y in [-0.026, +0.013], front backplate at Z = -0.0056
            if (tier == 1)
            {
                // T1 (Black): 1 centered row of 4 chunky 1G RJ45 copper ports
                for (int c = 0; c < 4; c++)
                {
                    float px = -0.0325f + c * 0.0210f;
                    AddRj45Port(mesh, px, -0.0065f, 0.0175f, 0.0175f);
                }
            }
            else if (tier == 2)
            {
                // T2 (Gray): 2 rows x 4 cols = 8x 10G RJ45 ports
                float[] rowYs = { 0.0025f, -0.0155f };
                for (int r = 0; r < 2; r++)
                {
                    for (int c = 0; c < 4; c++)
                    {
                        float px = -0.0325f + c * 0.0210f;
                        AddRj45Port(mesh, px, rowYs[r], 0.0175f, 0.0145f);
                    }
                }
            }
            else if (tier == 3)
            {
                // T3 (Copper): Hybrid 6x RJ45 copper bank (left) + 2x vertical SFP+ optical uplink cages (right)
                float[] rowYs = { 0.0025f, -0.0155f };
                for (int r = 0; r < 2; r++)
                {
                    for (int c = 0; c < 3; c++)
                    {
                        float px = -0.0355f + c * 0.0178f;
                        AddRj45Port(mesh, px, rowYs[r], 0.0148f, 0.0145f);
                    }
                }

                // 2x Vertical SFP+ optical cages with copper pull-bail latches
                for (int s = 0; s < 2; s++)
                {
                    float sx = 0.0195f + s * 0.0170f;
                    AddBox(mesh, MaterialRole.BrushedMetal, new Vec3(sx, -0.0065f, -0.0072f), new Vec3(0.0138f, 0.032f, 0.0055f));
                    AddBox(mesh, MaterialRole.RecessedDark, new Vec3(sx, -0.0040f, -0.0102f), new Vec3(0.0086f, 0.019f, 0.0020f));
                    AddBox(mesh, MaterialRole.CopperAccent, new Vec3(sx, -0.0185f, -0.0108f), new Vec3(0.0118f, 0.0048f, 0.0040f));
                }
            }
            else
            {
                // T4 (Gold): 4x High-Density QSFP28 Optical Spine Cages with gold pull-bails
                for (int q = 0; q < 4; q++)
                {
                    float qx = -0.03325f + q * 0.0215f;
                    AddBox(mesh, MaterialRole.BrushedMetal, new Vec3(qx, -0.0065f, -0.0074f), new Vec3(0.0175f, 0.033f, 0.0060f));
                    AddBox(mesh, MaterialRole.RecessedDark, new Vec3(qx, -0.0035f, -0.0106f), new Vec3(0.0120f, 0.019f, 0.0022f));
                    // Subtle center twin-lane optical septum inside QSFP socket
                    AddBox(mesh, MaterialRole.DarkMetal, new Vec3(qx, -0.0035f, -0.0110f), new Vec3(0.0022f, 0.019f, 0.0016f));
                    // Gold enterprise bail latch along bottom of each QSFP28 transceiver
                    AddBox(mesh, MaterialRole.GoldContact, new Vec3(qx, -0.0190f, -0.0114f), new Vec3(0.0155f, 0.0052f, 0.0045f));
                }
            }

            return mesh;
        }

        /// <summary>
        /// Hot-Swap Enterprise WAN Uplink Module (T1..T4) for the 1U Modular Network Chassis.
        /// Shares the exact 146mm x 76mm horizontal hot-swap line-card shell with LAN Modules, distinguished by
        /// armored optical carrier transceivers, a crisp orange carrier keying tag, and a power-driven CYAN activity LED:
        ///   - T1 (Black):  1x armored optical WAN bulkhead coupler + bolted expansion blank plate
        ///   - T2 (Gray):   2x dual redundant armored optical WAN bulkhead couplers
        ///   - T3 (Copper): 4x quad optical fiber carrier cages with copper locking bails
        ///   - T4 (Gold):   4x flagship dual-lane (8-channel) OSFP optical carrier transceivers with gold bails
        /// Local origin: center of front faceplate at Z = 0 (facing -Z), sled extends +Z.
        /// </summary>
        public static MeshData BuildWanModule(bool activeLed = true, int tier = 2)
        {
            var mesh = new MeshData($"ItemNetworkWan_T{tier}");
            MaterialRole tierMat = TierMaterial(tier);
            MaterialRole linkBarMat = activeLed ? MaterialRole.LedCyan : MaterialRole.RecessedDark;

            BuildNetworkModuleShell(mesh, tierMat, activeLed, MaterialRole.LedCyan, keyingBadgeMat: MaterialRole.AccentOrange);

            if (tier == 1)
            {
                // T1 (Black): Single armored optical WAN bulkhead coupler (left) + bolted blank plate (right)
                AddArmoredOpticalPort(mesh, -0.022f, -0.0085f, linkBarMat);

                AddChamferedBox(mesh, MaterialRole.StationSlate,
                    new Vec3(0.019f, -0.0065f, -0.0068f), new Vec3(0.041f, 0.032f, 0.0048f), 0.0018f);
                AddHexBolt(mesh, MaterialRole.DarkMetal, new Vec3(0.005f, -0.0065f, -0.0092f), Axis3.Z, -1f, 0.0028f, 0.0024f);
                AddHexBolt(mesh, MaterialRole.DarkMetal, new Vec3(0.033f, -0.0065f, -0.0092f), Axis3.Z, -1f, 0.0028f, 0.0024f);
            }
            else if (tier == 2)
            {
                // T2 (Gray): Dual symmetric armored optical WAN bulkhead couplers
                AddArmoredOpticalPort(mesh, -0.023f, -0.0085f, linkBarMat);
                AddArmoredOpticalPort(mesh,  0.021f, -0.0085f, linkBarMat);
            }
            else if (tier == 3)
            {
                // T3 (Copper): 4x Enterprise optical fiber carrier cages with copper locking bails
                for (int c = 0; c < 4; c++)
                {
                    float cx = -0.03325f + c * 0.0215f;
                    AddBox(mesh, MaterialRole.DarkMetal, new Vec3(cx, -0.0065f, -0.0072f), new Vec3(0.0178f, 0.033f, 0.0056f));
                    // Brushed machined optical barrel + dark fiber aperture
                    AddCylinder(mesh, MaterialRole.BrushedMetal, new Vec3(cx, -0.0065f, -0.0108f), 0.0062f, 0.0050f, Axis3.Z, 8);
                    AddCylinder(mesh, MaterialRole.RecessedDark, new Vec3(cx, -0.0065f, -0.0132f), 0.0036f, 0.0022f, Axis3.Z, 8);
                    // Top subtle cyan carrier link indicator + bottom copper locking bail
                    AddBox(mesh, linkBarMat, new Vec3(cx, 0.0072f, -0.0104f), new Vec3(0.0110f, 0.0028f, 0.0020f));
                    AddBox(mesh, MaterialRole.CopperAccent, new Vec3(cx, -0.0195f, -0.0110f), new Vec3(0.0150f, 0.0046f, 0.0042f));
                }
            }
            else
            {
                // T4 (Gold): 4x Flagship dual-lane OSFP optical carrier transceivers (8 optical channels!)
                for (int c = 0; c < 4; c++)
                {
                    float cx = -0.03325f + c * 0.0215f;
                    AddBox(mesh, MaterialRole.BrushedMetal, new Vec3(cx, -0.0065f, -0.0076f), new Vec3(0.0184f, 0.034f, 0.0066f));
                    // Twin stacked optical fiber apertures (2 channels per transceiver = 8 total!)
                    for (int lane = 0; lane < 2; lane++)
                    {
                        float ly = lane == 0 ? -0.0012f : -0.0124f;
                        AddCylinder(mesh, MaterialRole.DarkMetal,    new Vec3(cx, ly, -0.0112f), 0.0048f, 0.0036f, Axis3.Z, 8);
                        AddCylinder(mesh, MaterialRole.RecessedDark, new Vec3(cx, ly, -0.0128f), 0.0028f, 0.0018f, Axis3.Z, 8);
                    }
                    // Top power-driven cyan optical link bar + bottom gold locking crossbar
                    AddBox(mesh, linkBarMat, new Vec3(cx, 0.0080f, -0.0112f), new Vec3(0.0125f, 0.0030f, 0.0020f));
                    AddBox(mesh, MaterialRole.GoldContact, new Vec3(cx, -0.0200f, -0.0118f), new Vec3(0.0162f, 0.0050f, 0.0048f));
                }
            }

            return mesh;
        }

        /// <summary>
        /// Hot-Swap Firewall &amp; Crypto Security Module (T1..T4, fits 1U Starter Network Chassis &amp; 1U Firewall Appliance).
        /// Tier 1 keeps the iconic crimson ejector for legacy/starter clarity while T2..T4 adopt our unified
        /// metal tier language (T2 Gray, T3 Copper, T4 Gold) paired with the crimson DMZ keying badge &amp; crypto vents.
        /// </summary>
        public static MeshData BuildFirewallModule(bool activeLed = true, int tier = 1)
        {
            string name = tier <= 1 ? "ItemNetworkFirewall" : $"ItemNetworkFirewall_T{tier}";
            var mesh = new MeshData(name);
            MaterialRole greenPip = activeLed ? MaterialRole.LedGreen : MaterialRole.RecessedDark;
            MaterialRole amberPip = activeLed ? MaterialRole.LedAmber : MaterialRole.RecessedDark;
            MaterialRole tierMat = tier <= 1 ? MaterialRole.AccentRed : TierMaterial(tier);

            BuildNetworkModuleShell(mesh, tierMat, activeLed, MaterialRole.LedAmber, keyingBadgeMat: MaterialRole.AccentRed);

            // Left: Shielded Console / Management RJ45 port + upper amber activity bar
            AddRj45Port(mesh, -0.032f, -0.0085f, 0.0165f, 0.0165f);
            AddBox(mesh, amberPip, new Vec3(-0.032f, 0.0055f, -0.0070f), new Vec3(0.0125f, 0.0028f, 0.0024f));

            // Center-Left: Machined physical hardware key-lock cylinder (visual cue for PIN / Security lock)
            AddCylinder(mesh, MaterialRole.BrushedMetal, new Vec3(-0.011f, -0.0065f, -0.0076f), 0.0080f, 0.0052f, Axis3.Z, 10);
            AddCylinder(mesh, MaterialRole.DarkMetal,    new Vec3(-0.011f, -0.0065f, -0.0094f), 0.0052f, 0.0032f, Axis3.Z, 10);
            AddBox(mesh, tier >= 3 ? tierMat : MaterialRole.GoldContact, new Vec3(-0.011f, -0.0065f, -0.0113f), new Vec3(0.0022f, 0.0064f, 0.0014f));

            // Right: Armored encryption & crypto accelerator shield plate (proud of -0.0056 cavity)
            AddChamferedBox(mesh, MaterialRole.StationSlate,
                new Vec3(0.0195f, -0.0065f, -0.0074f), new Vec3(0.0385f, 0.0325f, 0.0052f), 0.0014f);

            // Progressive RF / crypto heatsink slots (3 on T1-T2, 4 tighter machined slots on T3-T4)
            int vents = tier >= 3 ? 4 : 3;
            for (int v = 0; v < vents; v++)
            {
                float vx = vents == 3 ? (0.0080f + v * 0.0072f) : (0.0065f + v * 0.0056f);
                AddBox(mesh, tier >= 4 ? MaterialRole.GoldContact : MaterialRole.DarkMetal,
                    new Vec3(vx, 0.0005f, -0.0106f), new Vec3(vents == 3 ? 0.0036f : 0.0028f, 0.0115f, 0.0018f));
            }

            // Dual power-driven crypto / wireless status pips on upper right of shield plate
            AddBox(mesh, greenPip, new Vec3(0.0315f,  0.0040f, -0.0106f), new Vec3(0.0046f, 0.0030f, 0.0018f));
            AddBox(mesh, amberPip, new Vec3(0.0315f, -0.0020f, -0.0106f), new Vec3(0.0046f, 0.0030f, 0.0018f));

            // Lower security stripe (crimson core + tier accent pip on T2..T4)
            AddBox(mesh, MaterialRole.AccentRed, new Vec3(0.0195f, -0.0135f, -0.0106f), new Vec3(0.0295f, 0.0046f, 0.0018f));
            if (tier >= 2)
            {
                AddBox(mesh, tierMat, new Vec3(0.0195f, 0.0075f, -0.0106f), new Vec3(0.0295f, 0.0024f, 0.0016f));
            }

            return mesh;
        }

        private static MaterialRole TierMaterial(int tier)
        {
            return tier <= 1 ? MaterialRole.RecessedDark
                 : tier == 2 ? MaterialRole.BrushedMetal
                 : tier == 3 ? MaterialRole.CopperAccent
                 : MaterialRole.GoldContact;
        }

        private static void BuildNetworkModuleShell(
            MeshData mesh, MaterialRole tierMat, bool activeLed, MaterialRole activeLedRole, MaterialRole? keyingBadgeMat = null)
        {
            const float faceW = 0.146f;
            const float faceH = 0.076f;
            const float sledDepth = 0.226f;

            // 1. Sleek Horizontal Hot-Swap Line-Card Aluminum Enclosure & Side Guide Rails (+Z)
            AddChamferedBox(mesh, MaterialRole.StationSlate,
                new Vec3(0f, 0f, sledDepth * 0.5f + 0.014f), new Vec3(faceW - 0.014f, faceH - 0.014f, sledDepth - 0.016f), 0.003f);

            for (int sx = -1; sx <= 1; sx += 2)
            {
                AddBox(mesh, MaterialRole.BrushedMetal,
                    new Vec3(sx * (faceW * 0.5f - 0.006f), 0f, sledDepth * 0.5f + 0.008f),
                    new Vec3(0.006f, 0.016f, sledDepth - 0.006f));
            }

            // Rear horizontal gold high-speed midplane connector blade
            AddBox(mesh, MaterialRole.GoldContact, new Vec3(0f, 0f, sledDepth + 0.010f), new Vec3(0.068f, 0.012f, 0.010f));

            // 2. Enterprise Hot-Swap Front Faceplate (Z = 0, facing -Z)
            // Outer dark chamfered carrier bezel
            AddChamferedBox(mesh, MaterialRole.DarkChassis,
                new Vec3(0f, 0f, 0.009f), new Vec3(faceW, faceH, 0.018f), 0.003f);
            // Sculpted StationSlate inner faceplate (high contrast for T1 Black, T2 Gray, T3 Copper, T4 Gold!)
            AddBox(mesh, MaterialRole.StationSlate,
                new Vec3(0f, 0f, -0.001f), new Vec3(faceW - 0.010f, faceH - 0.010f, 0.004f));

            // Left vertical tier-colored quick-release ejector lever + dark pivot collar
            AddChamferedBox(mesh, tierMat,
                new Vec3(-0.060f, 0.002f, -0.0055f), new Vec3(0.012f, 0.052f, 0.009f), 0.002f);
            AddBox(mesh, MaterialRole.DarkMetal,
                new Vec3(-0.060f, -0.025f, -0.0045f), new Vec3(0.014f, 0.008f, 0.008f));

            // Top horizontal tier-identification stripe above the center port bay
            AddBox(mesh, tierMat,
                new Vec3(-0.001f, 0.0255f, -0.0040f), new Vec3(0.098f, 0.0075f, 0.0032f));

            // Center recessed dark port bay frame & cavity (front cavity plane at Z = -0.0056)
            AddBox(mesh, MaterialRole.DarkMetal,
                new Vec3(-0.001f, -0.0065f, -0.0032f), new Vec3(0.098f, 0.046f, 0.0032f));
            AddBox(mesh, MaterialRole.RecessedDark,
                new Vec3(-0.001f, -0.0065f, -0.0045f), new Vec3(0.090f, 0.039f, 0.0022f));

            // Right status & captive-thumbscrew column (X = +0.059, seated flush on Z = -0.0030 faceplate)
            AddPilotLamp(mesh, MaterialRole.DarkMetal,
                activeLed ? activeLedRole : MaterialRole.RecessedDark,
                new Vec3(0.059f, 0.018f, -0.0030f), 0.0040f, RackSpecs.FrontSign, 10);

            // Subtle keying badge on WAN (orange) and Firewall (crimson) modules so roles read apart even unpowered!
            if (keyingBadgeMat.HasValue)
            {
                AddBox(mesh, keyingBadgeMat.Value,
                    new Vec3(0.059f, 0.001f, -0.0042f), new Vec3(0.011f, 0.007f, 0.0035f));
            }

            // Captive machined thumbscrew on right edge
            AddCylinder(mesh, MaterialRole.BrushedMetal,
                new Vec3(0.059f, -0.016f, -0.0060f), 0.0060f, 0.0075f, Axis3.Z, 8);
            AddBox(mesh, MaterialRole.DarkMetal,
                new Vec3(0.059f, -0.016f, -0.0100f), new Vec3(0.0072f, 0.0020f, 0.0014f));
        }

        private static void AddRj45Port(MeshData mesh, float cx, float cy, float w, float h)
        {
            // Brushed metallic RJ45 port shield + recessed dark socket opening + upper retention notch
            AddBox(mesh, MaterialRole.BrushedMetal, new Vec3(cx, cy, -0.0068f), new Vec3(w, h, 0.0048f));
            AddBox(mesh, MaterialRole.RecessedDark, new Vec3(cx, cy - 0.0008f, -0.0094f), new Vec3(w - 0.0046f, h - 0.0052f, 0.0018f));
            AddBox(mesh, MaterialRole.DarkMetal,    new Vec3(cx, cy + h * 0.34f, -0.0095f), new Vec3(w * 0.34f, 0.0024f, 0.0016f));
        }

        private static void AddArmoredOpticalPort(MeshData mesh, float cx, float cy, MaterialRole linkBarMat)
        {
            // Grounded enterprise octagonal optical bulkhead collar + inner ferrule + dark fiber bore + subtle link bar
            AddCylinder(mesh, MaterialRole.BrushedMetal, new Vec3(cx, cy, -0.0080f), 0.0132f, 0.0072f, Axis3.Z, 8);
            AddCylinder(mesh, MaterialRole.DarkMetal,    new Vec3(cx, cy, -0.0116f), 0.0090f, 0.0048f, Axis3.Z, 8);
            AddCylinder(mesh, MaterialRole.RecessedDark, new Vec3(cx, cy, -0.0138f), 0.0054f, 0.0022f, Axis3.Z, 8);
            AddBox(mesh, linkBarMat, new Vec3(cx, cy + 0.0155f, -0.0068f), new Vec3(0.0130f, 0.0032f, 0.0022f));
        }
    }
}
