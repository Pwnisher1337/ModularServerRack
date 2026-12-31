using ProcMeshKit;
using static ProcMeshKit.IndustrialPrimitives;

namespace ModularServerRack.Models
{
    /// <summary>
    /// Procedural 3D model for ItemMsrDiagnosticCartridge (~0.11 m x 0.14 m x 0.024 m).
    /// Matches Stationeers' handheld cartridge silhouette with MSR ribbed anodized grip,
    /// recessed faceplate, cyan/orange stripe accents, micro status window, and gold pins.
    /// Zero UnityEngine dependencies.
    /// </summary>
    public static class DiagnosticCartridgeModel
    {
        public static MeshData Build()
        {
            var mesh = new MeshData("ItemMsrDiagnosticCartridge");

            // Main anodized dark-slate cartridge shell (0.110 m wide x 0.136 m tall x 0.022 m thick)
            // Centered vertically so edge connector sits cleanly at bottom (-Y)
            AddChamferedBox(
                mesh,
                MaterialRole.DarkChassis,
                new Vec3(0f, 0.004f, 0f),
                new Vec3(0.110f, 0.128f, 0.022f),
                0.003f);

            // Top ergonomic pull-grip flange & 3 raised anodized ribs for easy belt/slot visual ID
            AddChamferedBox(
                mesh,
                MaterialRole.DarkMetal,
                new Vec3(0f, 0.068f, 0f),
                new Vec3(0.114f, 0.014f, 0.025f),
                0.0025f);

            for (int r = -1; r <= 1; r++)
            {
                float rz = r * 0.0055f;
                AddBox(
                    mesh,
                    MaterialRole.BrushedMetal,
                    new Vec3(0f, 0.0755f, rz),
                    new Vec3(0.088f, 0.0024f, 0.0026f));
            }

            // Side alignment guide rails
            for (int sx = -1; sx <= 1; sx += 2)
            {
                AddBox(
                    mesh,
                    MaterialRole.RecessedDark,
                    new Vec3(sx * 0.0555f, -0.002f, 0f),
                    new Vec3(0.003f, 0.106f, 0.012f));
            }

            // Recessed front diagnostic faceplate (clear of shell Z = -0.011 -> proud at -0.0118)
            AddBox(
                mesh,
                MaterialRole.LabelPlate,
                new Vec3(0f, -0.002f, -0.0115f),
                new Vec3(0.088f, 0.096f, 0.0020f));

            // Back rear spec plate (subtle symmetric finish when held / dropped)
            AddBox(
                mesh,
                MaterialRole.LightChassis,
                new Vec3(0f, 0.002f, +0.0115f),
                new Vec3(0.084f, 0.088f, 0.0016f));

            // MSR Signature Cyan-Blue + Industrial Orange top accent header bars on faceplate (exact 2mm symmetric margins!)
            AddBox(
                mesh,
                MaterialRole.AccentBlue,
                new Vec3(-0.0115f, 0.039f, -0.0128f),
                new Vec3(0.061f, 0.008f, 0.0014f));
            AddBox(
                mesh,
                MaterialRole.AccentOrange,
                new Vec3(+0.0310f, 0.039f, -0.0128f),
                new Vec3(0.022f, 0.008f, 0.0014f));

            // Recessed micro-diagnostic LCD window on upper-middle faceplate
            AddBox(
                mesh,
                MaterialRole.ScreenDark,
                new Vec3(0f, 0.012f, -0.0128f),
                new Vec3(0.072f, 0.032f, 0.0014f));

            // Crisp miniature bargraph graphic bars inside the micro-window (non-emissive MaterialRoles)
            AddBox(mesh, MaterialRole.LedCyan,      new Vec3(-0.016f, 0.017f, -0.0138f), new Vec3(0.032f, 0.0036f, 0.0008f));
            AddBox(mesh, MaterialRole.AccentOrange, new Vec3(-0.020f, 0.010f, -0.0138f), new Vec3(0.024f, 0.0036f, 0.0008f));
            AddBox(mesh, MaterialRole.LedGreen,     new Vec3(-0.013f, 0.003f, -0.0138f), new Vec3(0.038f, 0.0036f, 0.0008f));

            // Lower technical pinstripe bars
            for (int row = 0; row < 3; row++)
            {
                AddBox(
                    mesh,
                    MaterialRole.DarkMetal,
                    new Vec3(0f, -0.016f - row * 0.009f, -0.0128f),
                    new Vec3(0.070f, 0.0032f, 0.0012f));
            }

            // Corner hex fastener details seated 0.1mm into rear plate (+0.0123 -> +0.0122, zero air gap!)
            for (int sx = -1; sx <= 1; sx += 2)
            {
                for (int sy = -1; sy <= 1; sy += 2)
                {
                    AddHexBolt(
                        mesh,
                        MaterialRole.BrushedMetal,
                        new Vec3(sx * 0.036f, 0.002f + sy * 0.038f, +0.0122f),
                        Axis3.Z,
                        1f,
                        0.0022f,
                        0.0018f);
                }
            }

            // Bottom edge-connector tongue + gold contact pins
            AddBox(
                mesh,
                MaterialRole.RecessedDark,
                new Vec3(0f, -0.064f, 0f),
                new Vec3(0.074f, 0.012f, 0.012f));

            const int pinCount = 7;
            for (int p = 0; p < pinCount; p++)
            {
                float px = -0.027f + p * 0.009f;
                AddBox(
                    mesh,
                    MaterialRole.GoldContact,
                    new Vec3(px, -0.066f, 0f),
                    new Vec3(0.0046f, 0.010f, 0.0132f));
            }

            return mesh;
        }
    }
}
