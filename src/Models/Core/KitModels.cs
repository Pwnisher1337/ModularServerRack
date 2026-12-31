using ProcMeshKit;
using static ProcMeshKit.IndustrialPrimitives;

namespace ModularServerRack.Models
{
    public enum KitVariant
    {
        /// <summary>Tall heavy datacenter freight crate with floor skids and side lift handles (12U Server Rack).</summary>
        RackCrate = 0,

        /// <summary>Wide industrial workshop equipment chest with base plinth and centered top handle (Assembly Workbench).</summary>
        WorkbenchChest = 1,

        /// <summary>Low-profile Pelican-style flight case with ribbed lid and front briefcase handle (Rack Servers).</summary>
        ServerFlightCase = 2
    }

    /// <summary>
    /// Station-Battery-matched industrial Construction Kit cases with distinct silhouettes and
    /// strictly non-emissive color-coded identification bands (AccentOrange / AccentRed / AccentBlue).
    /// Matte StationHull body, StationSlate corner armor, restrained PaintableHull lid plate,
    /// crisp chamfered BrushedMetal clasps, and clean axis-aligned industrial carry handles.
    /// </summary>
    public static class KitModels
    {
        public static MeshData BuildHardwareKit(string name, MaterialRole stripeColor, KitVariant variant)
        {
            var mesh = new MeshData(name);

            switch (variant)
            {
                case KitVariant.RackCrate:
                    BuildRackCrate(mesh, stripeColor);
                    break;
                case KitVariant.WorkbenchChest:
                    BuildWorkbenchChest(mesh, stripeColor);
                    break;
                case KitVariant.ServerFlightCase:
                default:
                    BuildServerFlightCase(mesh, stripeColor);
                    break;
            }

            return mesh;
        }

        private static void BuildRackCrate(MeshData mesh, MaterialRole stripeColor)
        {
            const float w = 0.32f;
            const float h = 0.28f;
            const float d = 0.25f;
            const float skidH = 0.020f;
            float bodyH = h - skidH + 0.004f;
            float seamY = h * 0.76f;

            // Twin bottom heavy pallet skids (grounding the tall freight crate cleanly on Y = 0)
            for (int sx = -1; sx <= 1; sx += 2)
            {
                AddChamferedBox(mesh, MaterialRole.StationSlate,
                    new Vec3(sx * (w * 0.5f - 0.036f), skidH * 0.5f, 0f),
                    new Vec3(0.048f, skidH, d - 0.010f), 0.003f);
            }

            // Matte StationHull rigid freight body
            AddChamferedBox(mesh, MaterialRole.StationHull,
                new Vec3(0f, skidH - 0.004f + bodyH * 0.5f, 0f), new Vec3(w, bodyH, d), 0.008f);

            // 4 tall StationSlate corner armor posts seated cleanly on top of pallet skids (no skid clash!)
            AddCornerArmor(mesh, w, h, d, bw: 0.044f, baseY: skidH - 0.002f, topOverhang: 0.004f);

            // Lid gasket seam collar
            AddChamferedBox(mesh, MaterialRole.DarkMetal,
                new Vec3(0f, seamY, 0f), new Vec3(w + 0.006f, 0.014f, d + 0.006f), 0.0025f);

            // Restrained PaintableHull top lid cap panel
            AddChamferedBox(mesh, MaterialRole.PaintableHull,
                new Vec3(0f, h + 0.003f, 0f), new Vec3(w - 0.076f, 0.008f, d - 0.076f), 0.0025f);

            // Front & rear bold non-emissive accent stripes + top lid center stripe
            for (int sz = -1; sz <= 1; sz += 2)
            {
                AddChamferedBox(mesh, stripeColor,
                    new Vec3(0f, h * 0.45f, sz * (d * 0.5f + 0.002f)),
                    new Vec3(w - 0.088f, 0.036f, 0.009f), 0.0025f);
            }
            AddChamferedBox(mesh, stripeColor,
                new Vec3(0f, h + 0.008f, 0f), new Vec3(w - 0.112f, 0.006f, 0.046f), 0.002f);

            // Anodized upper-left manifest badge on front lid
            AddBox(mesh, MaterialRole.LabelPlate,
                new Vec3(-0.068f, h * 0.88f, -d * 0.5f - 0.002f), new Vec3(0.076f, 0.022f, 0.0045f));

            // Twin crisp chamfered BrushedMetal clasps across front lid seam
            AddFrontClasps(mesh, w * 0.23f, seamY, -d * 0.5f - 0.005f, claspH: 0.044f);

            // Twin industrial side-lift bail handles on left & right walls (stackable clean top deck!)
            for (int sx = -1; sx <= 1; sx += 2)
            {
                AddSideLiftHandle(mesh, sx, xWall: sx * (w * 0.5f), yCenter: h * 0.54f, spanZ: 0.096f, protrusion: 0.016f);
            }
        }

        private static void BuildWorkbenchChest(MeshData mesh, MaterialRole stripeColor)
        {
            const float w = 0.40f;
            const float h = 0.20f;
            const float d = 0.25f;
            const float baseH = 0.026f;
            float bodyH = h - baseH + 0.004f;
            float seamY = h * 0.72f;

            // Solid StationSlate continuous base plinth (echoing the heavy Assembly Workbench base!)
            AddChamferedBox(mesh, MaterialRole.StationSlate,
                new Vec3(0f, baseH * 0.5f, 0f), new Vec3(w + 0.008f, baseH, d + 0.008f), 0.004f);

            // Wide StationHull workshop chest body
            AddChamferedBox(mesh, MaterialRole.StationHull,
                new Vec3(0f, baseH - 0.004f + bodyH * 0.5f, 0f), new Vec3(w, bodyH, d), 0.008f);

            // 4 rugged StationSlate corner armor guards seated cleanly atop continuous base plinth
            AddCornerArmor(mesh, w, h, d, bw: 0.044f, baseY: baseH - 0.002f, topOverhang: 0.004f);

            // Lid gasket seam collar + subtle lower tool-chest structural rib on front/back
            AddChamferedBox(mesh, MaterialRole.DarkMetal,
                new Vec3(0f, seamY, 0f), new Vec3(w + 0.006f, 0.014f, d + 0.006f), 0.0025f);
            AddBox(mesh, MaterialRole.DarkMetal,
                new Vec3(0f, h * 0.24f, -d * 0.5f - 0.001f), new Vec3(w - 0.084f, 0.008f, 0.005f));

            // Restrained PaintableHull top lid cap
            AddChamferedBox(mesh, MaterialRole.PaintableHull,
                new Vec3(0f, h + 0.003f, 0f), new Vec3(w - 0.080f, 0.008f, d - 0.076f), 0.0025f);

            // Bold front & rear workshop stripes + twin flanking top stripes (leaving dead-center clear for handle!)
            for (int sz = -1; sz <= 1; sz += 2)
            {
                AddChamferedBox(mesh, stripeColor,
                    new Vec3(0f, h * 0.45f, sz * (d * 0.5f + 0.002f)),
                    new Vec3(w - 0.092f, 0.032f, 0.009f), 0.0025f);
                AddChamferedBox(mesh, stripeColor,
                    new Vec3(0f, h + 0.008f, sz * 0.054f),
                    new Vec3(w - 0.116f, 0.006f, 0.024f), 0.0018f);
            }

            // Anodized center manifest badge on front lid cleanly framed between twin compression clasps!
            AddBox(mesh, MaterialRole.LabelPlate,
                new Vec3(0f, h * 0.875f, -d * 0.5f - 0.002f), new Vec3(0.096f, 0.018f, 0.0045f));

            // Twin front BrushedMetal compression clasps
            AddFrontClasps(mesh, w * 0.27f, seamY, -d * 0.5f - 0.005f, claspH: 0.040f);

            // Balanced centered top carry handle (+Y over center of mass!)
            AddTopCarryHandle(mesh, yBase: h + 0.006f, spanX: 0.132f, heightY: 0.026f);
        }

        private static void BuildServerFlightCase(MeshData mesh, MaterialRole stripeColor)
        {
            const float w = 0.38f;
            const float h = 0.135f;
            const float d = 0.29f;
            float seamY = h * 0.56f;

            // Low-profile Pelican-style matte StationHull equipment case
            AddChamferedBox(mesh, MaterialRole.StationHull,
                new Vec3(0f, h * 0.5f, 0f), new Vec3(w, h, d), 0.008f);

            // 4 protective low-profile StationSlate corner armor bumpers
            AddCornerArmor(mesh, w, h, d, bw: 0.044f, baseY: 0.002f, topOverhang: 0.004f);

            // Center clamshell gasket seal
            AddChamferedBox(mesh, MaterialRole.DarkMetal,
                new Vec3(0f, seamY, 0f), new Vec3(w + 0.006f, 0.013f, d + 0.006f), 0.0025f);

            // Restrained PaintableHull top lid shell
            AddChamferedBox(mesh, MaterialRole.PaintableHull,
                new Vec3(0f, h + 0.0025f, 0f), new Vec3(w - 0.080f, 0.007f, d - 0.080f), 0.002f);

            // 3 Pelican structural stiffening ribs across the lid (unmistakable flight-case silhouette!)
            for (int r = -1; r <= 1; r++)
            {
                AddChamferedBox(mesh, MaterialRole.StationSlate,
                    new Vec3(0f, h + 0.0075f, r * 0.062f),
                    new Vec3(w - 0.106f, 0.007f, 0.020f), 0.002f);
            }

            // Twin non-emissive accent stripes nestled cleanly between the 3 lid ribs + front/rear lid bands
            for (int sz = -1; sz <= 1; sz += 2)
            {
                AddChamferedBox(mesh, stripeColor,
                    new Vec3(0f, h + 0.0072f, sz * 0.031f),
                    new Vec3(w - 0.114f, 0.006f, 0.020f), 0.0016f);
                AddChamferedBox(mesh, stripeColor,
                    new Vec3(0f, h * 0.80f, sz * (d * 0.5f + 0.002f)),
                    new Vec3(w - 0.094f, 0.022f, 0.008f), 0.0022f);
            }

            // Twin BrushedMetal clamshell latches flanking the front briefcase handle
            AddFrontClasps(mesh, w * 0.30f, seamY, -d * 0.5f - 0.005f, claspH: 0.036f);

            // Front-edge industrial briefcase carry handle centered between clasps
            AddFrontBriefcaseHandle(mesh, yCenter: h * 0.36f, zWall: -d * 0.5f, spanX: 0.118f, protrusion: 0.024f);
        }

        // =====================================================================
        // SHARED CRISP HARDWARE PRIMITIVES (Chamfered, low-poly, zero clutter)
        // =====================================================================
        private static void AddCornerArmor(MeshData mesh, float w, float h, float d, float bw, float baseY, float topOverhang)
        {
            float colH = (h + topOverhang) - baseY;
            float colY = baseY + colH * 0.5f;
            for (int sx = -1; sx <= 1; sx += 2)
            {
                for (int sz = -1; sz <= 1; sz += 2)
                {
                    AddChamferedBox(mesh, MaterialRole.StationSlate,
                        new Vec3(sx * (w * 0.5f - bw * 0.34f), colY, sz * (d * 0.5f - bw * 0.34f)),
                        new Vec3(bw, colH, bw), 0.005f);
                }
            }
        }

        private static void AddFrontClasps(MeshData mesh, float offsetX, float seamY, float frontZ, float claspH)
        {
            for (int sx = -1; sx <= 1; sx += 2)
            {
                float x = sx * offsetX;
                AddChamferedBox(mesh, MaterialRole.BrushedMetal,
                    new Vec3(x, seamY, frontZ), new Vec3(0.028f, claspH, 0.014f), 0.003f);
                AddBox(mesh, MaterialRole.DarkMetal,
                    new Vec3(x, seamY - claspH * 0.28f, frontZ - 0.006f), new Vec3(0.018f, 0.008f, 0.004f));
            }
        }

        private static void AddTopCarryHandle(MeshData mesh, float yBase, float spanX, float heightY)
        {
            const float postW = 0.012f;
            const float postD = 0.012f;
            const float barH = 0.014f;
            const float barD = 0.016f;
            float postX = spanX * 0.5f - 0.012f; // 6mm inset from grip bar ends -> zero coplanar corner Z-fighting!
            float postH = heightY - 0.004f;      // embeds 3mm into grip bar bottom flat face

            for (int sx = -1; sx <= 1; sx += 2)
            {
                AddChamferedBox(mesh, MaterialRole.StationSlate,
                    new Vec3(sx * postX, yBase + 0.003f, 0f), new Vec3(0.024f, 0.008f, 0.024f), 0.002f);
                AddChamferedBox(mesh, MaterialRole.DarkMetal,
                    new Vec3(sx * postX, yBase + postH * 0.5f, 0f), new Vec3(postW, postH, postD), 0.0018f);
            }
            AddChamferedBox(mesh, MaterialRole.DarkMetal,
                new Vec3(0f, yBase + heightY, 0f), new Vec3(spanX, barH, barD), 0.0030f);
        }

        private static void AddSideLiftHandle(MeshData mesh, int sideSign, float xWall, float yCenter, float spanZ, float protrusion)
        {
            const float postT = 0.010f;
            const float barX = 0.013f;
            const float barY = 0.014f;
            float offsetZ = spanZ * 0.5f - 0.011f; // 6mm inset from grip bar Z ends -> zero coplanar Z-fighting!
            float xStart = xWall - sideSign * 0.004f;               // 4mm solid embed into crate wall!
            float xEnd = xWall + sideSign * (protrusion - 0.003f);  // 3.5mm embed into grip bar inner flat face!
            float postLenX = System.Math.Abs(xEnd - xStart);

            for (int sz = -1; sz <= 1; sz += 2)
            {
                AddChamferedBox(mesh, MaterialRole.DarkMetal,
                    new Vec3((xStart + xEnd) * 0.5f, yCenter, sz * offsetZ),
                    new Vec3(postLenX, postT, postT), 0.0015f);
            }
            AddChamferedBox(mesh, MaterialRole.DarkMetal,
                new Vec3(xWall + sideSign * protrusion, yCenter, 0f),
                new Vec3(barX, barY, spanZ), 0.0028f);
        }

        private static void AddFrontBriefcaseHandle(MeshData mesh, float yCenter, float zWall, float spanX, float protrusion)
        {
            const float postT = 0.010f;
            const float barY = 0.014f;
            const float barZ = 0.013f;
            float offsetX = spanX * 0.5f - 0.011f; // 6mm inset from grip bar X ends -> zero coplanar Z-fighting!
            float zStart = zWall + 0.004f;                // 4mm solid embed into case front wall!
            float zEnd = zWall - (protrusion - 0.003f);   // 3.5mm embed into grip bar inner flat face!
            float postLenZ = zStart - zEnd;

            for (int sx = -1; sx <= 1; sx += 2)
            {
                AddChamferedBox(mesh, MaterialRole.DarkMetal,
                    new Vec3(sx * offsetX, yCenter, (zStart + zEnd) * 0.5f),
                    new Vec3(postT, postT, postLenZ), 0.0015f);
            }
            AddChamferedBox(mesh, MaterialRole.DarkMetal,
                new Vec3(0f, yCenter, zWall - protrusion),
                new Vec3(spanX, barY, barZ), 0.0028f);
        }
    }
}
