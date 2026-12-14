using System;
using System.IO;
using System.IO.Compression;
using System.Threading.Tasks;
using ProcMeshKit;

namespace ModularServerRack.MeshPreview
{
    /// <summary>
    /// Fast zero-dependency Z-buffered perspective software renderer (Unity LH coordinates)
    /// with 3x3 (9x) Linear-HDR Supersampling Anti-Aliasing (SSAA) for crisp studio contact sheets.
    /// </summary>
    public static class SoftwareRenderer
    {
        public static void RenderContactSheet(
            MeshData mesh,
            string outputPngPath,
            int panelW = 1120,
            int panelH = 880,
            bool topDownFocus = false,
            int ssaa = 3)
        {
            int fullW = panelW * 2;
            int fullH = panelH * 2;
            byte[] fullRgb = new byte[fullW * fullH * 3];

            Bounds3 b = mesh.ComputeBounds();
            Vec3 center = b.Center;
            float radius = Math.Max(0.05f, b.Size.Length * 0.5f);
            float fovYRad = 38f * (float)(Math.PI / 180.0);
            float aspect = (float)panelW / panelH;
            float tanHalfY = (float)Math.Tan(fovYRad * 0.5f);
            float tanHalfX = tanHalfY * aspect;
            // Guarantee the entire bounding sphere fits comfortably inside both X and Y axes
            float fitDist = Math.Max(radius / tanHalfY, radius / tanHalfX) * 1.18f;

            // 4 camera angles (yaw around Y in degrees where 0° = straight front -Z, elevation pitch in degrees)
            (float yaw, float pitch, float distScale)[] views = topDownFocus
                ? new[]
                {
                    (-34f, 34f, 0.92f),  // Top-left: Front-Left 3/4 Elevated
                    ( 34f, 44f, 0.90f),  // Top-right: Front-Right High Look-Down
                    (  0f, 68f, 0.88f),  // Bottom-left: Near Top-Down Workbench View
                    (148f, 26f, 0.96f),  // Bottom-right: Rear 3/4
                }
                : new[]
                {
                    (-32f, 16f, 0.96f),  // Top-left: Front-Left 3/4 Hero
                    ( 32f, 20f, 0.96f),  // Top-right: Front-Right 3/4
                    (  0f,  4f, 0.92f),  // Bottom-left: Straight Front Elevation
                    (145f, 18f, 1.00f),  // Bottom-right: Rear 3/4 (shows backplane & cooling)
                };

            int samples = Math.Clamp(ssaa, 1, 4);
            byte[][] panels = new byte[4][];
            Parallel.For(0, 4, v =>
            {
                panels[v] = RenderViewSsaa(
                    mesh, center, fitDist * views[v].distScale,
                    views[v].yaw, views[v].pitch, panelW, panelH, samples);
            });

            for (int v = 0; v < 4; v++)
            {
                byte[] panel = panels[v];
                int ox = (v % 2) * panelW;
                int oy = (v / 2) * panelH;
                for (int y = 0; y < panelH; y++)
                {
                    int srcRow = y * panelW * 3;
                    int dstRow = ((oy + y) * fullW + ox) * 3;
                    Buffer.BlockCopy(panel, srcRow, fullRgb, dstRow, panelW * 3);
                }
            }

            // Crisp dark divider lines between the 4 panels (scales with resolution)
            int halfDiv = Math.Max(1, panelW / 560);
            for (int x = 0; x < fullW; x++)
            {
                for (int d = -halfDiv; d < halfDiv; d++)
                    SetPx(fullRgb, fullW, x, panelH + d, 14, 17, 22);
            }
            for (int y = 0; y < fullH; y++)
            {
                for (int d = -halfDiv; d < halfDiv; d++)
                    SetPx(fullRgb, fullW, panelW + d, y, 14, 17, 22);
            }

            WritePng(outputPngPath, fullW, fullH, fullRgb, optimizeSize: false);
        }

        /// <summary>
        /// Renders a single widescreen (16:9) Steam Workshop / Stationeers Mod Menu Hero shot
        /// with exact vertex-projected tight framing, subtle radial studio vignette, 4x SSAA,
        /// and PNG Sub-filter SmallestSize compression (&lt; 1 MB for Steam Workshop).
        /// </summary>
        public static void RenderHeroFrame(
            MeshData mesh,
            string outputPngPath,
            int outW = 1280,
            int outH = 720,
            float yawDeg = 24f,
            float pitchDeg = 17f,
            float fovYDeg = 32f,
            float fillX = 0.88f,
            float fillY = 0.84f,
            int ssaa = 4)
        {
            float yaw = yawDeg * (float)(Math.PI / 180.0);
            float pitch = pitchDeg * (float)(Math.PI / 180.0);
            float cp = (float)Math.Cos(pitch);
            float sp = (float)Math.Sin(pitch);
            float cy = (float)Math.Cos(yaw);
            float sy = (float)Math.Sin(yaw);

            Vec3 camDir = new Vec3(sy * cp, sp, -cy * cp).Normalized; // Target -> Eye
            Vec3 forward = camDir * -1f;                              // Eye -> Target
            Vec3 right = Vec3.Cross(Vec3.Up, forward).Normalized;
            Vec3 up = Vec3.Cross(forward, right).Normalized;

            float fovYRad = fovYDeg * (float)(Math.PI / 180.0);
            float aspect = (float)outW / outH;
            float tanHalfY = (float)Math.Tan(fovYRad * 0.5f);
            float tanHalfX = tanHalfY * aspect;

            Bounds3 b = mesh.ComputeBounds();
            Vec3 target = b.Center;
            var verts = mesh.Vertices;
            float dist = Math.Max(0.5f, b.Size.Length * 1.2f);

            // Iteratively solve tight perspective distance + exact projected screen-space centering
            for (int iter = 0; iter < 5; iter++)
            {
                float reqDist = 0.25f;
                for (int i = 0; i < verts.Count; i++)
                {
                    Vec3 d = verts[i] - target;
                    float cx = Vec3.Dot(d, right);
                    float cyv = Vec3.Dot(d, up);
                    float cz = Vec3.Dot(d, forward);

                    float dx = Math.Abs(cx) / (fillX * tanHalfX) - cz;
                    float dy = Math.Abs(cyv) / (fillY * tanHalfY) - cz;
                    if (dx > reqDist) reqDist = dx;
                    if (dy > reqDist) reqDist = dy;
                    if (-cz + 0.25f > reqDist) reqDist = -cz + 0.25f;
                }
                dist = reqDist;

                Vec3 eye = target + camDir * dist;
                float minNx = float.MaxValue, maxNx = float.MinValue;
                float minNy = float.MaxValue, maxNy = float.MinValue;
                for (int i = 0; i < verts.Count; i++)
                {
                    Vec3 c = ToCam(verts[i], eye, right, up, forward);
                    if (c.Z <= 0.02f) continue;
                    float nx = c.X / (c.Z * tanHalfX);
                    float ny = c.Y / (c.Z * tanHalfY);
                    if (nx < minNx) minNx = nx;
                    if (nx > maxNx) maxNx = nx;
                    if (ny < minNy) minNy = ny;
                    if (ny > maxNy) maxNy = ny;
                }

                float centerNx = 0.5f * (minNx + maxNx);
                float centerNy = 0.5f * (minNy + maxNy);
                target = target
                    + right * (centerNx * tanHalfX * dist * 0.85f)
                    + up * (centerNy * tanHalfY * dist * 0.85f);
            }

            // Final exact distance pass for the converged target
            float finalDist = 0.25f;
            for (int i = 0; i < verts.Count; i++)
            {
                Vec3 d = verts[i] - target;
                float cx = Vec3.Dot(d, right);
                float cyv = Vec3.Dot(d, up);
                float cz = Vec3.Dot(d, forward);
                float dx = Math.Abs(cx) / (fillX * tanHalfX) - cz;
                float dy = Math.Abs(cyv) / (fillY * tanHalfY) - cz;
                if (dx > finalDist) finalDist = dx;
                if (dy > finalDist) finalDist = dy;
                if (-cz + 0.25f > finalDist) finalDist = -cz + 0.25f;
            }

            int samples = Math.Clamp(ssaa, 1, 4);
            byte[] rgb = RenderViewSsaa(mesh, target, finalDist, yawDeg, pitchDeg, outW, outH, samples, fovYDeg, heroBackdrop: true);
            WritePng(outputPngPath, outW, outH, rgb, optimizeSize: true);
        }

        private static byte[] RenderViewSsaa(
            MeshData mesh, Vec3 target, float distance, float yawDeg, float pitchDeg, int outW, int outH, int ssaa,
            float fovYDeg = 38f, bool heroBackdrop = false)
        {
            int w = outW * ssaa;
            int h = outH * ssaa;
            // Linear HDR framebuffer so edge blending & highlights resolve cleanly before tone-mapping
            float[] hdr = new float[w * h * 3];
            float[] zbuf = new float[w * h];
            Array.Fill(zbuf, float.MaxValue);

            if (heroBackdrop)
            {
                // Clean dark Stationeers studio backdrop with subtle radial center glow & smooth vignette
                float invW = 1f / w;
                float invH = 1f / h;
                for (int y = 0; y < h; y++)
                {
                    float ny = (y * invH - 0.52f) * 2f;
                    float grad = 1f - y * invH; // Slightly lighter toward upper studio ceiling
                    int row = y * w * 3;
                    for (int x = 0; x < w; x++)
                    {
                        float nx = (x * invW - 0.50f) * 2f;
                        float r2 = Math.Min(1.6f, nx * nx * 0.72f + ny * ny * 1.10f);
                        float glow = Math.Max(0f, 1f - r2 * 0.62f);

                        float sr = (18f + glow * 24f + grad * 8f) / 255f;
                        float sg = (22f + glow * 28f + grad * 10f) / 255f;
                        float sb = (29f + glow * 36f + grad * 13f) / 255f;

                        int o = row + x * 3;
                        hdr[o]     = InvToneMap(sr);
                        hdr[o + 1] = InvToneMap(sg);
                        hdr[o + 2] = InvToneMap(sb);
                    }
                }
            }
            else
            {
                // Subtle dark studio gradient background (pre-inverted into linear HDR space to match ToneMap output)
                for (int y = 0; y < h; y++)
                {
                    float t = (float)y / h;
                    float bgR = InvToneMap((30f + (1f - t) * 16f) / 255f);
                    float bgG = InvToneMap((35f + (1f - t) * 18f) / 255f);
                    float bgB = InvToneMap((43f + (1f - t) * 22f) / 255f);
                    int row = y * w * 3;
                    for (int x = 0; x < w; x++)
                    {
                        int o = row + x * 3;
                        hdr[o] = bgR;
                        hdr[o + 1] = bgG;
                        hdr[o + 2] = bgB;
                    }
                }
            }

            float yaw = yawDeg * (float)(Math.PI / 180.0);
            float pitch = pitchDeg * (float)(Math.PI / 180.0);

            // Camera sits at -Z when yaw=0, pitch=0 (facing the Front of our Unity LH models!)
            float cp = (float)Math.Cos(pitch);
            float sp = (float)Math.Sin(pitch);
            float cy = (float)Math.Cos(yaw);
            float sy = (float)Math.Sin(yaw);

            Vec3 camOffset = new Vec3(sy * cp, sp, -cy * cp) * distance;
            Vec3 eye = target + camOffset;

            // Unity LH LookAt basis: forward = (target - eye).Normalized, right = Cross(Up, forward)
            Vec3 forward = (target - eye).Normalized;
            Vec3 right = Vec3.Cross(Vec3.Up, forward).Normalized;
            Vec3 up = Vec3.Cross(forward, right).Normalized;

            float fovY = fovYDeg * (float)(Math.PI / 180.0);
            float focal = (h * 0.5f) / (float)Math.Tan(fovY * 0.5f);
            float halfW = w * 0.5f;
            float halfH = h * 0.5f;

            // 3-point studio lighting directions (pointing FROM surface TOWARD light)
            Vec3 keyDir = new Vec3(-0.48f, 0.72f, -0.58f).Normalized;
            Vec3 fillDir = new Vec3(0.68f, 0.30f, -0.52f).Normalized;
            Vec3 rimDir = new Vec3(0.22f, 0.60f, 0.78f).Normalized;

            var verts = mesh.Vertices;
            var norms = mesh.Normals;

            for (int m = 0; m < mesh.MaterialRoles.Count; m++)
            {
                MaterialRole role = mesh.MaterialRoles[m];
                MaterialAppearance app = MaterialAppearance.GetDefault(role);
                var tris = mesh.GetTriangles(role);

                float baseR = app.BaseColor.R;
                float baseG = app.BaseColor.G;
                float baseB = app.BaseColor.B;
                float emisR = app.Emissive.R * 0.95f;
                float emisG = app.Emissive.G * 0.95f;
                float emisB = app.Emissive.B * 0.95f;
                float shininess = 8f + (1f - app.Roughness) * 72f;
                float specStrength = (0.14f + app.Metallic * 0.72f) * (1.15f - app.Roughness);
                float specTint = 0.35f + 0.65f * (1f - app.Metallic);
                float specColorR = specTint + (1f - specTint) * baseR;
                float specColorG = specTint + (1f - specTint) * baseG;
                float specColorB = specTint + (1f - specTint) * baseB;

                for (int t = 0; t < tris.Count; t += 3)
                {
                    int i0 = tris[t];
                    int i1 = tris[t + 1];
                    int i2 = tris[t + 2];

                    Vec3 w0 = verts[i0];
                    Vec3 w1 = verts[i1];
                    Vec3 w2 = verts[i2];

                    // Unity LH backface cull: front-facing when Dot(Cross(w1-w0, w2-w0), eye-w0) > 0
                    Vec3 geo = Vec3.Cross(w1 - w0, w2 - w0);
                    if (Vec3.Dot(geo, eye - w0) <= 0f)
                        continue;

                    Vec3 c0 = ToCam(w0, eye, right, up, forward);
                    Vec3 c1 = ToCam(w1, eye, right, up, forward);
                    Vec3 c2 = ToCam(w2, eye, right, up, forward);

                    if (c0.Z <= 0.02f || c1.Z <= 0.02f || c2.Z <= 0.02f)
                        continue;

                    float invZ0 = 1f / c0.Z;
                    float invZ1 = 1f / c1.Z;
                    float invZ2 = 1f / c2.Z;

                    float sx0 = halfW + c0.X * invZ0 * focal;
                    float sy0 = halfH - c0.Y * invZ0 * focal;
                    float sx1 = halfW + c1.X * invZ1 * focal;
                    float sy1 = halfH - c1.Y * invZ1 * focal;
                    float sx2 = halfW + c2.X * invZ2 * focal;
                    float sy2 = halfH - c2.Y * invZ2 * focal;

                    int minX = Math.Max(0, (int)Math.Floor(Math.Min(sx0, Math.Min(sx1, sx2))));
                    int maxX = Math.Min(w - 1, (int)Math.Ceiling(Math.Max(sx0, Math.Max(sx1, sx2))));
                    int minY = Math.Max(0, (int)Math.Floor(Math.Min(sy0, Math.Min(sy1, sy2))));
                    int maxY = Math.Min(h - 1, (int)Math.Ceiling(Math.Max(sy0, Math.Max(sy1, sy2))));
                    if (minX > maxX || minY > maxY) continue;

                    float area = Edge(sx0, sy0, sx1, sy1, sx2, sy2);
                    if (Math.Abs(area) < 1e-4f) continue;
                    float invArea = 1f / area;

                    Vec3 n0 = norms[i0];
                    Vec3 n1 = norms[i1];
                    Vec3 n2 = norms[i2];

                    // Incremental normalized barycentric edge steps (avoids recomputing Edge() per sample)
                    float de0dx = (sy2 - sy1) * invArea;
                    float de0dy = (sx1 - sx2) * invArea;
                    float de1dx = (sy0 - sy2) * invArea;
                    float de1dy = (sx2 - sx0) * invArea;
                    float de2dx = (sy1 - sy0) * invArea;
                    float de2dy = (sx0 - sx1) * invArea;

                    float startX = minX + 0.5f;
                    float startY = minY + 0.5f;
                    float rowE0 = Edge(sx1, sy1, sx2, sy2, startX, startY) * invArea;
                    float rowE1 = Edge(sx2, sy2, sx0, sy0, startX, startY) * invArea;
                    float rowE2 = Edge(sx0, sy0, sx1, sy1, startX, startY) * invArea;

                    for (int py = minY; py <= maxY; py++)
                    {
                        float e0 = rowE0;
                        float e1 = rowE1;
                        float e2 = rowE2;
                        int rowIdx = py * w;

                        for (int px = minX; px <= maxX; px++)
                        {
                            if (e0 >= -1e-4f && e1 >= -1e-4f && e2 >= -1e-4f)
                            {
                                float invZ = e0 * invZ0 + e1 * invZ1 + e2 * invZ2;
                                float depth = 1f / invZ;
                                int idx = rowIdx + px;
                                if (depth < zbuf[idx])
                                {
                                    zbuf[idx] = depth;

                                    // Perspective-correct barycentric weights
                                    float pw0 = e0 * invZ0 * depth;
                                    float pw1 = e1 * invZ1 * depth;
                                    float pw2 = e2 * invZ2 * depth;

                                    Vec3 n = (n0 * pw0 + n1 * pw1 + n2 * pw2).Normalized;
                                    Vec3 wp = w0 * pw0 + w1 * pw1 + w2 * pw2;
                                    Vec3 viewDir = (eye - wp).Normalized;

                                    float hemi = 0.24f + 0.14f * (n.Y * 0.5f + 0.5f);
                                    float ndlKey = Math.Max(0f, Vec3.Dot(n, keyDir));
                                    float ndlFill = Math.Max(0f, Vec3.Dot(n, fillDir));
                                    float ndlRim = Math.Max(0f, Vec3.Dot(n, rimDir));

                                    Vec3 hKey = (keyDir + viewDir).Normalized;
                                    float ndh = Math.Max(0f, Vec3.Dot(n, hKey));
                                    float specKey = ndh > 0f ? (float)Math.Pow(ndh, shininess) * specStrength : 0f;

                                    float diffuse = hemi + ndlKey * 0.72f + ndlFill * 0.26f + ndlRim * 0.20f;

                                    int o = idx * 3;
                                    hdr[o] = baseR * diffuse + specKey * specColorR + emisR;
                                    hdr[o + 1] = baseG * diffuse + specKey * specColorG + emisG;
                                    hdr[o + 2] = baseB * diffuse + specKey * specColorB + emisB;
                                }
                            }

                            e0 += de0dx;
                            e1 += de1dx;
                            e2 += de2dx;
                        }

                        rowE0 += de0dy;
                        rowE1 += de1dy;
                        rowE2 += de2dy;
                    }
                }
            }

            // Downsample linear HDR supersamples -> crisp anti-aliased RGB8 output
            byte[] outRgb = new byte[outW * outH * 3];
            float invCount = 1f / (ssaa * ssaa);

            for (int oy = 0; oy < outH; oy++)
            {
                int syBase = oy * ssaa;
                int outRow = oy * outW * 3;
                for (int ox = 0; ox < outW; ox++)
                {
                    int sxBase = ox * ssaa;
                    float sumR = 0f, sumG = 0f, sumB = 0f;
                    for (int dy = 0; dy < ssaa; dy++)
                    {
                        int srcRow = ((syBase + dy) * w + sxBase) * 3;
                        for (int dx = 0; dx < ssaa; dx++)
                        {
                            int s = srcRow + dx * 3;
                            sumR += hdr[s];
                            sumG += hdr[s + 1];
                            sumB += hdr[s + 2];
                        }
                    }

                    int dst = outRow + ox * 3;
                    outRgb[dst] = ToByte(ToneMap(sumR * invCount));
                    outRgb[dst + 1] = ToByte(ToneMap(sumG * invCount));
                    outRgb[dst + 2] = ToByte(ToneMap(sumB * invCount));
                }
            }

            return outRgb;
        }

        private static Vec3 ToCam(Vec3 world, Vec3 eye, Vec3 right, Vec3 up, Vec3 forward)
        {
            Vec3 d = world - eye;
            return new Vec3(Vec3.Dot(d, right), Vec3.Dot(d, up), Vec3.Dot(d, forward));
        }

        private static float Edge(float ax, float ay, float bx, float by, float cx, float cy) =>
            (cx - ax) * (by - ay) - (cy - ay) * (bx - ax);

        private static float ToneMap(float v)
        {
            if (v <= 0f) return 0f;
            float mapped = v / (1f + v * 0.35f);
            return (float)Math.Pow(Math.Min(1f, mapped), 1.0 / 1.12);
        }

        private static float InvToneMap(float s)
        {
            if (s <= 0f) return 0f;
            float mapped = (float)Math.Pow(Math.Min(0.999f, s), 1.12);
            return mapped / Math.Max(1e-4f, 1f - mapped * 0.35f);
        }

        private static byte ToByte(float v) => (byte)Math.Clamp((int)(v * 255f + 0.5f), 0, 255);

        private static void SetPx(byte[] rgb, int w, int x, int y, byte r, byte g, byte b)
        {
            int o = (y * w + x) * 3;
            rgb[o] = r;
            rgb[o + 1] = g;
            rgb[o + 2] = b;
        }

        // ------------------------------------------------------------------
        // Minimal self-contained RGB PNG writer using built-in ZLibStream
        // ------------------------------------------------------------------
        private static void WritePng(string path, int width, int height, byte[] rgb, bool optimizeSize = false)
        {
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            int stride = width * 3;
            using var raw = new MemoryStream(height * (1 + stride));
            if (optimizeSize)
            {
                byte[] filtered = new byte[stride];
                for (int y = 0; y < height; y++)
                {
                    int rowOff = y * stride;
                    raw.WriteByte(1); // PNG filter type 1: Sub (dramatically improves deflate ratio on gradients/panels)
                    for (int i = 0; i < stride; i++)
                    {
                        byte cur = rgb[rowOff + i];
                        byte left = i >= 3 ? rgb[rowOff + i - 3] : (byte)0;
                        filtered[i] = unchecked((byte)(cur - left));
                    }
                    raw.Write(filtered, 0, stride);
                }
            }
            else
            {
                for (int y = 0; y < height; y++)
                {
                    raw.WriteByte(0); // filter type None
                    raw.Write(rgb, y * stride, stride);
                }
            }

            byte[] compressed;
            using (var ms = new MemoryStream())
            {
                var level = optimizeSize ? CompressionLevel.SmallestSize : CompressionLevel.Fastest;
                using (var z = new ZLibStream(ms, level, true))
                    z.Write(raw.GetBuffer(), 0, (int)raw.Length);
                compressed = ms.ToArray();
            }

            using var fs = new FileStream(path, FileMode.Create, FileAccess.Write);
            fs.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });

            byte[] ihdr = new byte[13];
            WriteBE32(ihdr, 0, width);
            WriteBE32(ihdr, 4, height);
            ihdr[8] = 8; // bit depth
            ihdr[9] = 2; // truecolor RGB
            WriteChunk(fs, "IHDR", ihdr);
            WriteChunk(fs, "IDAT", compressed);
            WriteChunk(fs, "IEND", Array.Empty<byte>());
        }

        private static void WriteChunk(Stream s, string type, byte[] data)
        {
            byte[] len = new byte[4];
            WriteBE32(len, 0, data.Length);
            s.Write(len, 0, 4);

            byte[] typeBytes = System.Text.Encoding.ASCII.GetBytes(type);
            s.Write(typeBytes, 0, 4);
            if (data.Length > 0) s.Write(data, 0, data.Length);

            uint crc = Crc32(typeBytes, data);
            byte[] crcBytes = new byte[4];
            WriteBE32(crcBytes, 0, (int)crc);
            s.Write(crcBytes, 0, 4);
        }

        private static void WriteBE32(byte[] buf, int off, int val)
        {
            buf[off + 0] = (byte)((val >> 24) & 0xFF);
            buf[off + 1] = (byte)((val >> 16) & 0xFF);
            buf[off + 2] = (byte)((val >> 8) & 0xFF);
            buf[off + 3] = (byte)(val & 0xFF);
        }

        private static uint Crc32(byte[] a, byte[] b)
        {
            uint crc = 0xFFFFFFFFu;
            crc = UpdateCrc(crc, a);
            crc = UpdateCrc(crc, b);
            return crc ^ 0xFFFFFFFFu;
        }

        private static uint UpdateCrc(uint crc, byte[] buf)
        {
            for (int i = 0; i < buf.Length; i++)
            {
                crc ^= buf[i];
                for (int k = 0; k < 8; k++)
                    crc = (crc & 1) != 0 ? (0xEDB88320u ^ (crc >> 1)) : (crc >> 1);
            }
            return crc;
        }
    }
}
