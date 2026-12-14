namespace ProcMeshKit
{
    /// <summary>
    /// Semantic Stationeers material slots calibrated directly against vanilla Stationeers'
    /// official master palette (spaceships_dif.png + Color*Emissive.mat).
    /// In-game (Phase 1+), PaintableHull maps to live StructureAreaPowerControl.PaintableMaterial
    /// for native Spray Can painting, and LEDs match vanilla Color*Emissive curves.
    /// </summary>
    public enum MaterialRole
    {
        PaintableHull = 0,
        LightChassis = 1,
        DarkChassis = 2,
        BrushedMetal = 3,
        DarkMetal = 4,
        RecessedDark = 5,
        AccentOrange = 6,
        PcbGreen = 7,
        CopperAccent = 8,
        RubberMat = 9,
        GlassWindow = 10,
        LedGreen = 11,
        LedAmber = 12,
        LedRed = 13,
        LedCyan = 14,
        GoldContact = 15,
        ScreenDark = 16,
        LabelPlate = 17,
        StationHull = 18,
        StationSlate = 19,
        AccentRed = 20,
        AccentBlue = 21
    }

    public readonly struct MaterialAppearance
    {
        public readonly string Name;
        public readonly ColorRgba BaseColor;
        public readonly float Metallic;
        public readonly float Roughness;
        public readonly ColorRgba Emissive;
        public readonly bool Transparent;

        public MaterialAppearance(
            string name,
            ColorRgba baseColor,
            float metallic,
            float roughness,
            ColorRgba emissive = default,
            bool transparent = false)
        {
            Name = name;
            BaseColor = baseColor;
            Metallic = metallic;
            Roughness = roughness;
            Emissive = emissive;
            Transparent = transparent;
        }

        public static MaterialAppearance GetDefault(MaterialRole role)
        {
            // Exact hex swatches sampled directly from Stationeers' spaceships_dif.png master atlas
            switch (role)
            {
                case MaterialRole.PaintableHull:
                    // spaceships_dif Row 0 Col 0 (#C3C7C8) — matte industrial painted hull (Spray Can paintable in-game)
                    return new MaterialAppearance("PaintableHull", ColorRgba.FromHex(0xC3C7C8), 0.08f, 0.78f);
                case MaterialRole.LightChassis:
                    // spaceships_dif Row 4 Col 0 (#CDC5B8) — iconic Stationeers NASA warm putty/beige casing
                    return new MaterialAppearance("LightChassis", ColorRgba.FromHex(0xCDC5B8), 0.10f, 0.72f);
                case MaterialRole.DarkChassis:
                    // spaceships_dif Row 0 Col 3 (#363331) — Stationeers warm dark charcoal gunmetal
                    return new MaterialAppearance("DarkChassis", ColorRgba.FromHex(0x363331), 0.22f, 0.70f);
                case MaterialRole.BrushedMetal:
                    // spaceships_dif Row 3 Col 5 (#899291) — Stationeers sage-steel brushed metal (Computers/Lockers/Frames)
                    return new MaterialAppearance("BrushedMetal", ColorRgba.FromHex(0x899291), 0.68f, 0.46f);
                case MaterialRole.DarkMetal:
                    // spaceships_dif Row 0 Col 2 (#3F3E3C) — Stationeers weathered warm dark steel
                    return new MaterialAppearance("DarkMetal", ColorRgba.FromHex(0x3F3E3C), 0.58f, 0.54f);
                case MaterialRole.RecessedDark:
                    // Deep dead-matte shadow cavity (fakes crisp AO inside slots, vents, and recessed apertures)
                    return new MaterialAppearance("RecessedDark", ColorRgba.FromHex(0x141210), 0.00f, 0.98f);
                case MaterialRole.AccentOrange:
                    // spaceships_dif Row 2 Col 2 (#C64100) — official Stationeers burnt industrial rust-orange
                    return new MaterialAppearance("AccentOrange", ColorRgba.FromHex(0xC64100), 0.10f, 0.58f);
                case MaterialRole.PcbGreen:
                    // spaceships_dif Row 3 Col 1 (#166D10) — Stationeers classic circuit-board PCB green
                    return new MaterialAppearance("PcbGreen", ColorRgba.FromHex(0x166D10), 0.08f, 0.56f);
                case MaterialRole.CopperAccent:
                    // spaceships_dif Row 3 Col 3 (#A95D35) — Stationeers weathered industrial copper
                    return new MaterialAppearance("CopperAccent", ColorRgba.FromHex(0xA95D35), 0.78f, 0.38f);
                case MaterialRole.RubberMat:
                    // spaceships_dif Row 1 Col 1 (#2E2F2E) — Stationeers matte charcoal ESD rubber
                    return new MaterialAppearance("RubberMat", ColorRgba.FromHex(0x2E2F2E), 0.02f, 0.92f);
                case MaterialRole.GlassWindow:
                    // spaceships_dif Row 3 Col 6 (#5F797B) — muted Stationeers industrial glass tint
                    return new MaterialAppearance("GlassWindow", ColorRgba.FromHex(0x5F797B, 0.34f), 0.05f, 0.16f, default, true);
                case MaterialRole.LedGreen:
                    // Matches ColorGreenEmissive.mat (warm yellow-green Stationeers diode)
                    return new MaterialAppearance("LedGreen", ColorRgba.FromHex(0x38D418), 0.02f, 0.25f, ColorRgba.FromHex(0x32C810));
                case MaterialRole.LedAmber:
                    // Matches ColorOrangeEmissive.mat + spaceships_dif Row 2 Col 0 (#DEA605)
                    return new MaterialAppearance("LedAmber", ColorRgba.FromHex(0xDEA605), 0.02f, 0.25f, ColorRgba.FromHex(0xE8B410));
                case MaterialRole.LedRed:
                    // Matches ColorRedEmissive.mat + spaceships_dif Row 2 Col 4 (#A43231)
                    return new MaterialAppearance("LedRed", ColorRgba.FromHex(0xD8281C), 0.02f, 0.25f, ColorRgba.FromHex(0xE02014));
                case MaterialRole.LedCyan:
                    // Matches Stationeers petroleum console blue (spaceships_dif Row 2 Col 5 #205E8C + ColorBlueEmissive)
                    return new MaterialAppearance("LedCyan", ColorRgba.FromHex(0x2478B4), 0.02f, 0.25f, ColorRgba.FromHex(0x2282CC));
                case MaterialRole.GoldContact:
                    // spaceships_dif Row 2 Col 0 (#DEA605) — Stationeers industrial ochre-brass / gold pins
                    return new MaterialAppearance("GoldContact", ColorRgba.FromHex(0xDEA605), 0.80f, 0.34f);
                case MaterialRole.ScreenDark:
                    // spaceships_dif Row 2 Col 7 (#26313C) — Stationeers muted dark console screen glass
                    return new MaterialAppearance("ScreenDark", ColorRgba.FromHex(0x1C2630), 0.08f, 0.28f, ColorRgba.FromHex(0x0E2232));
                case MaterialRole.LabelPlate:
                    // Anodized light silver-putty riveted nameplate backing for high-contrast black silkscreen/Labeller ink
                    return new MaterialAppearance("LabelPlate", ColorRgba.FromHex(0xD6D9DC), 0.12f, 0.78f);
                case MaterialRole.StationHull:
                    // Exact Station Battery front-panel matte sage-gray (StructureBatteryLarge uv=(0.354,0.284) = #899291, Metallic=0)
                    return new MaterialAppearance("StationHull", ColorRgba.FromHex(0x899291), 0.00f, 0.88f);
                case MaterialRole.StationSlate:
                    // Exact Station Battery (StructureBatteryLarge #464646) non-paintable cool charcoal-slate side armor
                    return new MaterialAppearance("StationSlate", ColorRgba.FromHex(0x464646), 0.08f, 0.84f);
                case MaterialRole.AccentRed:
                    // spaceships_dif Row 2 Col 4 (#A43231) — official non-emissive Stationeers industrial red accent
                    return new MaterialAppearance("AccentRed", ColorRgba.FromHex(0xA43231), 0.08f, 0.60f);
                case MaterialRole.AccentBlue:
                    // spaceships_dif Row 2 Col 5 (#205E8C) — official non-emissive Stationeers petroleum tech blue accent
                    return new MaterialAppearance("AccentBlue", ColorRgba.FromHex(0x205E8C), 0.08f, 0.60f);
                default:
                    return new MaterialAppearance("Fallback", ColorRgba.FromHex(0x899291), 0.2f, 0.7f);
            }
        }
    }
}
