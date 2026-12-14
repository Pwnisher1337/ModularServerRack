using ProcMeshKit;
using static ProcMeshKit.IndustrialPrimitives;

namespace ModularServerRack.Models
{
    /// <summary>
    /// 1U Enterprise Airflow Blanking Panel for sealing unused U-slots in a 12U Server Rack.
    /// Aligns millimeter-for-millimeter with NetworkChassis1U, ComputeServer2U, and StorageServer2U:
    /// StationSlate recessed bezel surround, single restrained PaintableHull top accent rail,
    /// DarkMetal bottom grounding strip, twin sculpted airflow baffle armor plates, and tool-less
    /// brushed-metal pinch-release latches (zero emissives, zero shimmering thin louvers).
    /// Local origin: Front faceplate at Z = 0 (facing -Z), extends slightly +Z, vertically centered at Y = 0.
    /// </summary>
    public static class BlankingPlateModel
    {
        public static MeshData Build()
        {
            var mesh = new MeshData("BlankingPlate1U");

            float bodyW = RackSpecs.ServerBodyWidth; // 0.696
            float earW = RackSpecs.ServerEarWidth;   // 0.772
            float h = RackSpecs.Unit1UHeight;        // 0.124
            float frameDepth = 0.024f;

            // ------------------------------------------------------------------
            // 1. Brushed Steel 1U Rack Ears & Hex Mounting Bolts (exact 772mm width, 1mm step behind bezel!)
            // ------------------------------------------------------------------
            float earSpanX = (earW - bodyW) * 0.5f + 0.010f;
            for (int sx = -1; sx <= 1; sx += 2)
            {
                float earX = sx * (earW * 0.5f - earSpanX * 0.5f);
                AddChamferedBox(mesh, MaterialRole.BrushedMetal,
                    new Vec3(earX, 0f, 0.009f), new Vec3(earSpanX, h - 0.006f, 0.016f), 0.003f);
                AddHexBolt(mesh, MaterialRole.DarkMetal, new Vec3(sx * (earW * 0.5f - 0.018f),  0.032f, 0.001f), Axis3.Z, -1f, 0.0055f, 0.005f);
                AddHexBolt(mesh, MaterialRole.DarkMetal, new Vec3(sx * (earW * 0.5f - 0.018f), -0.032f, 0.001f), Axis3.Z, -1f, 0.0055f, 0.005f);
            }

            // ------------------------------------------------------------------
            // 2. StationSlate Recessed Surround Frame (Exact rack-family rail alignment)
            // ------------------------------------------------------------------
            float topRailY = 0.050f;
            float botRailY = -0.054f;
            float centerY = -0.004f;

            // Top & bottom StationSlate structural rails
            AddChamferedBox(mesh, MaterialRole.StationSlate,
                new Vec3(0f, topRailY, frameDepth * 0.5f), new Vec3(bodyW, 0.024f, frameDepth), 0.0035f);
            AddChamferedBox(mesh, MaterialRole.StationSlate,
                new Vec3(0f, botRailY, frameDepth * 0.5f), new Vec3(bodyW, 0.016f, frameDepth), 0.0030f);

            // Left & right cheek pillars framing the 632mm x 84mm recessed baffle window
            for (int sx = -1; sx <= 1; sx += 2)
            {
                AddChamferedBox(mesh, MaterialRole.StationSlate,
                    new Vec3(sx * 0.332f, centerY, frameDepth * 0.5f), new Vec3(0.032f, 0.088f, frameDepth), 0.0035f);
            }

            // Single restrained PaintableHull top accent rail (matches NetworkChassis1U / ComputeServer2U!)
            AddChamferedBox(mesh, MaterialRole.PaintableHull,
                new Vec3(0f, topRailY, 0.002f), new Vec3(bodyW - 0.024f, 0.018f, 0.010f), 0.0025f);

            // Grounded DarkMetal lower trim strip
            AddBox(mesh, MaterialRole.DarkMetal,
                new Vec3(0f, botRailY, 0.002f), new Vec3(bodyW - 0.024f, 0.010f, 0.008f));

            // ------------------------------------------------------------------
            // 3. Recessed Shadow Trough + Twin Stamped Enterprise Airflow Baffle Plates
            // ------------------------------------------------------------------
            // Dead-matte RecessedDark backing inside the surround for crisp physical shadow reveal
            AddBox(mesh, MaterialRole.RecessedDark,
                new Vec3(0f, centerY, 0.015f), new Vec3(bodyW - 0.028f, 0.090f, 0.016f));

            // Twin symmetric sculpted StationSlate baffle armor panels with bold horizontal DarkMetal stiffener rib
            for (int sx = -1; sx <= 1; sx += 2)
            {
                float panelX = sx * 0.136f;
                AddChamferedBox(mesh, MaterialRole.StationSlate,
                    new Vec3(panelX, centerY, 0.0045f), new Vec3(0.258f, 0.068f, 0.011f), 0.0035f);
                AddBox(mesh, MaterialRole.DarkMetal,
                    new Vec3(panelX, centerY, -0.0012f), new Vec3(0.228f, 0.014f, 0.0035f));

                // Tool-less snap-in brushed-metal pinch-release latches at left & right edges
                float latchX = sx * 0.292f;
                AddChamferedBox(mesh, MaterialRole.BrushedMetal,
                    new Vec3(latchX, centerY, 0.004f), new Vec3(0.022f, 0.056f, 0.012f), 0.0025f);
                AddBox(mesh, MaterialRole.DarkMetal,
                    new Vec3(latchX, centerY, -0.0022f), new Vec3(0.010f, 0.024f, 0.003f));
            }

            // ------------------------------------------------------------------
            // 4. Clean Matte Rear Airflow-Seal Stamping (matches server rear palette)
            // ------------------------------------------------------------------
            AddChamferedBox(mesh, MaterialRole.StationHull,
                new Vec3(0f, 0f, frameDepth + 0.009f), new Vec3(bodyW - 0.016f, h - 0.014f, 0.018f), 0.003f);
            AddBox(mesh, MaterialRole.StationSlate,
                new Vec3(0f, 0f, frameDepth + 0.019f), new Vec3(bodyW - 0.080f, h - 0.038f, 0.004f));

            return mesh;
        }
    }
}
