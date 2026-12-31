using System;

namespace ProcMeshKit
{
    /// <summary>
    /// Stationeers-styled procedural 3D primitives with exact analytic normals.
    /// Every primitive is original geometry math built for crisp industrial silhouettes:
    /// - AddChamferedBox: 1-step 45° machined metal bevels + dead-flat faces (Stationeers signature look).
    /// - AddRoundedBox:   Clamped inner-core smooth rounded edges (molded plastic / buttons / grips).
    /// - AddBeveledPanel: Rounded-corner flat plates with crisp lip bevels.
    /// - AddRecessedBay:  Chunky chamfered frame surrounding a real 3D recessed pocket.
    /// - AddVentGrille:   Recessed cavity populated with angled physical louver slats.
    /// - AddCylinder / AddHexBolt / AddPullHandle / AddLedDot.
    /// </summary>
    public static class IndustrialPrimitives
    {
        /// <summary>
        /// Sharp 6-face axis-aligned box (12 tris). Best for hidden backings, tiny pins, or deep pocket interiors.
        /// </summary>
        public static void AddBox(MeshData mesh, MaterialRole role, Vec3 center, Vec3 size)
        {
            float hx = size.X * 0.5f;
            float hy = size.Y * 0.5f;
            float hz = size.Z * 0.5f;
            if (hx <= 1e-6f || hy <= 1e-6f || hz <= 1e-6f) return;

            Vec3 p000 = new Vec3(center.X - hx, center.Y - hy, center.Z - hz);
            Vec3 p100 = new Vec3(center.X + hx, center.Y - hy, center.Z - hz);
            Vec3 p110 = new Vec3(center.X + hx, center.Y + hy, center.Z - hz);
            Vec3 p010 = new Vec3(center.X - hx, center.Y + hy, center.Z - hz);
            Vec3 p001 = new Vec3(center.X - hx, center.Y - hy, center.Z + hz);
            Vec3 p101 = new Vec3(center.X + hx, center.Y - hy, center.Z + hz);
            Vec3 p111 = new Vec3(center.X + hx, center.Y + hy, center.Z + hz);
            Vec3 p011 = new Vec3(center.X - hx, center.Y + hy, center.Z + hz);

            mesh.AddFlatQuad(role, p000, p010, p110, p100, Vec3.Back);
            mesh.AddFlatQuad(role, p101, p111, p011, p001, Vec3.Forward);
            mesh.AddFlatQuad(role, p001, p011, p010, p000, Vec3.Left);
            mesh.AddFlatQuad(role, p100, p110, p111, p101, Vec3.Right);
            mesh.AddFlatQuad(role, p010, p011, p111, p110, Vec3.Up);
            mesh.AddFlatQuad(role, p001, p000, p100, p101, Vec3.Down);
        }

        /// <summary>
        /// Chunky Stationeers 45° chamfered industrial metal block:
        /// 6 dead-flat main faces + 12 crisp 45° beveled edges + 8 corner facets,
        /// each with exact face normals so flat metal panels stay razor-flat while edges catch bright metallic glints.
        /// </summary>
        public static void AddChamferedBox(MeshData mesh, MaterialRole role, Vec3 center, Vec3 size, float chamfer)
        {
            float hx = size.X * 0.5f;
            float hy = size.Y * 0.5f;
            float hz = size.Z * 0.5f;
            float minHalf = Math.Min(hx, Math.Min(hy, hz));
            if (minHalf <= 1e-6f) return;

            float c = Vec3.ClampF(chamfer, 0f, minHalf * 0.45f);
            if (c < 1e-5f)
            {
                AddBox(mesh, role, center, size);
                return;
            }

            float ix = hx - c;
            float iy = hy - c;
            float iz = hz - c;

            Vec3 P(float dx, float dy, float dz) => new Vec3(center.X + dx, center.Y + dy, center.Z + dz);

            // 6 Main Flat Faces
            // +Z (Front)
            mesh.AddFlatQuad(role, P(-ix, -iy, hz), P(-ix, iy, hz), P(ix, iy, hz), P(ix, -iy, hz), Vec3.Forward);
            // -Z (Back)
            mesh.AddFlatQuad(role, P(ix, -iy, -hz), P(ix, iy, -hz), P(-ix, iy, -hz), P(-ix, -iy, -hz), Vec3.Back);
            // +X (Right)
            mesh.AddFlatQuad(role, P(hx, -iy, -iz), P(hx, iy, -iz), P(hx, iy, iz), P(hx, -iy, iz), Vec3.Right);
            // -X (Left)
            mesh.AddFlatQuad(role, P(-hx, -iy, iz), P(-hx, iy, iz), P(-hx, iy, -iz), P(-hx, -iy, -iz), Vec3.Left);
            // +Y (Top)
            mesh.AddFlatQuad(role, P(-ix, hy, -iz), P(-ix, hy, iz), P(ix, hy, iz), P(ix, hy, -iz), Vec3.Up);
            // -Y (Bottom)
            mesh.AddFlatQuad(role, P(-ix, -hy, iz), P(-ix, -hy, -iz), P(ix, -hy, -iz), P(ix, -hy, iz), Vec3.Down);

            // 12 Chamfered Edges (exact 45° diagonal normals)
            // 4 edges parallel to X (±Y, ±Z)
            for (int sy = -1; sy <= 1; sy += 2)
            {
                for (int sz = -1; sz <= 1; sz += 2)
                {
                    Vec3 n = new Vec3(0f, sy, sz).Normalized;
                    Vec3 a = P(-ix, sy * hy, sz * iz);
                    Vec3 b = P(ix, sy * hy, sz * iz);
                    Vec3 d = P(ix, sy * iy, sz * hz);
                    Vec3 e = P(-ix, sy * iy, sz * hz);
                    mesh.AddFlatQuad(role, a, b, d, e, n);
                }
            }

            // 4 edges parallel to Y (±X, ±Z)
            for (int sx = -1; sx <= 1; sx += 2)
            {
                for (int sz = -1; sz <= 1; sz += 2)
                {
                    Vec3 n = new Vec3(sx, 0f, sz).Normalized;
                    Vec3 a = P(sx * hx, -iy, sz * iz);
                    Vec3 b = P(sx * hx, iy, sz * iz);
                    Vec3 d = P(sx * ix, iy, sz * hz);
                    Vec3 e = P(sx * ix, -iy, sz * hz);
                    mesh.AddFlatQuad(role, a, b, d, e, n);
                }
            }

            // 4 edges parallel to Z (±X, ±Y)
            for (int sx = -1; sx <= 1; sx += 2)
            {
                for (int sy = -1; sy <= 1; sy += 2)
                {
                    Vec3 n = new Vec3(sx, sy, 0f).Normalized;
                    Vec3 a = P(sx * hx, sy * iy, -iz);
                    Vec3 b = P(sx * hx, sy * iy, iz);
                    Vec3 d = P(sx * ix, sy * hy, iz);
                    Vec3 e = P(sx * ix, sy * hy, -iz);
                    mesh.AddFlatQuad(role, a, b, d, e, n);
                }
            }

            // 8 Corner Triangular Facets (±X, ±Y, ±Z)
            for (int sx = -1; sx <= 1; sx += 2)
            {
                for (int sy = -1; sy <= 1; sy += 2)
                {
                    for (int sz = -1; sz <= 1; sz += 2)
                    {
                        Vec3 n = new Vec3(sx, sy, sz).Normalized;
                        Vec3 px = P(sx * hx, sy * iy, sz * iz);
                        Vec3 py = P(sx * ix, sy * hy, sz * iz);
                        Vec3 pz = P(sx * ix, sy * iy, sz * hz);
                        mesh.AddFlatTri(role, px, py, pz, n);
                    }
                }
            }
        }

        /// <summary>
        /// Smooth rounded box using clamped inner-core projection and exact analytic surface normals.
        /// Flat face centers remain 100% planar while corners/edges curve smoothly across `arcSteps` steps.
        /// Ideal for molded plastic parts, drive latches, buttons, and rubberized grips.
        /// </summary>
        public static void AddRoundedBox(MeshData mesh, MaterialRole role, Vec3 center, Vec3 size, float radius, int arcSteps = 1)
        {
            Vec3 half = size * 0.5f;
            float minHalf = Math.Min(half.X, Math.Min(half.Y, half.Z));
            if (minHalf <= 1e-6f) return;

            float r = Vec3.ClampF(radius, 0f, minHalf * 0.85f);
            if (r < 1e-5f)
            {
                AddBox(mesh, role, center, size);
                return;
            }

            arcSteps = Math.Max(1, arcSteps);
            Vec3 core = new Vec3(half.X - r, half.Y - r, half.Z - r);

            Vec3[] faceNormals =
            {
                Vec3.Right, Vec3.Left, Vec3.Up, Vec3.Down, Vec3.Forward, Vec3.Back
            };

            for (int f = 0; f < 6; f++)
            {
                Vec3 fn = faceNormals[f];
                Vec3 uAxis = Math.Abs(fn.Y) > 0.5f ? Vec3.Right : Vec3.Up;
                Vec3 vAxis = Vec3.Cross(fn, uAxis);

                float nHalf = AxisExtent(fn, half);
                float uHalf = AxisExtent(uAxis, half);
                float vHalf = AxisExtent(vAxis, half);

                float[] uSamples = BuildBorderSamples(uHalf, r, arcSteps);
                float[] vSamples = BuildBorderSamples(vHalf, r, arcSteps);

                int baseVert = mesh.Vertices.Count;
                for (int iv = 0; iv < vSamples.Length; iv++)
                {
                    for (int iu = 0; iu < uSamples.Length; iu++)
                    {
                        Vec3 outer = fn * nHalf + uAxis * uSamples[iu] + vAxis * vSamples[iv];
                        Vec3 clamped = Vec3.Clamp(outer, -core, core);
                        Vec3 normal = (outer - clamped).Normalized;
                        if (normal.SqrLength < 0.5f) normal = fn;
                        Vec3 pos = center + clamped + normal * r;
                        mesh.AddVertex(pos, normal);
                    }
                }

                int cols = uSamples.Length;
                for (int iv = 0; iv < vSamples.Length - 1; iv++)
                {
                    for (int iu = 0; iu < cols - 1; iu++)
                    {
                        int i00 = baseVert + iv * cols + iu;
                        int i10 = i00 + 1;
                        int i11 = i10 + cols;
                        int i01 = i00 + cols;

                        Vec3 avgN = (mesh.Normals[i00] + mesh.Normals[i10] + mesh.Normals[i11] + mesh.Normals[i01]).Normalized;
                        mesh.AddOrientedTri(role, i00, i10, i11, avgN);
                        mesh.AddOrientedTri(role, i00, i11, i01, avgN);
                    }
                }
            }
        }

        /// <summary>
        /// Flat plate in X/Y with rounded X/Y corners and crisp chamfered front/back lip along Z.
        /// Great for industrial faceplates, ESD mats, nameplates, and door windows.
        /// </summary>
        public static void AddBeveledPanel(
            MeshData mesh,
            MaterialRole role,
            Vec3 center,
            Vec3 size,
            float cornerRadius,
            float lipBevel,
            int cornerSteps = 4)
        {
            float hx = size.X * 0.5f;
            float hy = size.Y * 0.5f;
            float hz = size.Z * 0.5f;
            if (hx <= 1e-6f || hy <= 1e-6f || hz <= 1e-6f) return;

            float r = Vec3.ClampF(cornerRadius, 0.0005f, Math.Min(hx, hy) * 0.48f);
            float b = Vec3.ClampF(lipBevel, 0f, Math.Min(hz * 0.45f, r * 0.6f));
            cornerSteps = Math.Max(2, cornerSteps);

            int ringCount = 4 * (cornerSteps + 1);
            var dirs = new Vec2[ringCount];
            var baseXY = new Vec2[ringCount];

            int idx = 0;
            for (int q = 0; q < 4; q++)
            {
                float cx = (q == 0 || q == 3) ? (hx - r) : -(hx - r);
                float cy = (q < 2) ? (hy - r) : -(hy - r);
                float startDeg = q * 90f;
                for (int s = 0; s <= cornerSteps; s++)
                {
                    float ang = (startDeg + (90f * s) / cornerSteps) * (float)(Math.PI / 180.0);
                    float dx = (float)Math.Cos(ang);
                    float dy = (float)Math.Sin(ang);
                    dirs[idx] = new Vec2(dx, dy);
                    baseXY[idx] = new Vec2(cx, cy);
                    idx++;
                }
            }

            // 4 Z-profile rings: BackCap (-hz, r-b), BackShoulder (-hz+b, r), FrontShoulder (+hz-b, r), FrontCap (+hz, r-b)
            float[] zProfile = { -hz, -hz + b, hz - b, hz };
            float[] rProfile = { r - b, r, r, r - b };

            Vec3 RingPt(int ring, int i)
            {
                float rad = rProfile[ring];
                return new Vec3(
                    center.X + baseXY[i].X + dirs[i].X * rad,
                    center.Y + baseXY[i].Y + dirs[i].Y * rad,
                    center.Z + zProfile[ring]);
            }

            // Side strips between rings
            for (int ring = 0; ring < 3; ring++)
            {
                float zn = (ring == 0) ? -0.7071f : (ring == 2 ? 0.7071f : 0f);
                float rn = (ring == 1) ? 1f : 0.7071f;

                for (int i = 0; i < ringCount; i++)
                {
                    int next = (i + 1) % ringCount;
                    Vec3 p0 = RingPt(ring, i);
                    Vec3 p1 = RingPt(ring, next);
                    Vec3 p2 = RingPt(ring + 1, next);
                    Vec3 p3 = RingPt(ring + 1, i);

                    Vec3 n0 = new Vec3(dirs[i].X * rn, dirs[i].Y * rn, zn).Normalized;
                    Vec3 n1 = new Vec3(dirs[next].X * rn, dirs[next].Y * rn, zn).Normalized;
                    Vec3 avgN = (n0 + n1).Normalized;

                    int v0 = mesh.AddVertex(p0, n0);
                    int v1 = mesh.AddVertex(p1, n1);
                    int v2 = mesh.AddVertex(p2, n1);
                    int v3 = mesh.AddVertex(p3, n0);
                    mesh.AddOrientedTri(role, v0, v1, v2, avgN);
                    mesh.AddOrientedTri(role, v0, v2, v3, avgN);
                }
            }

            // Front (+Z) and Back (-Z) flat caps
            for (int side = 0; side < 2; side++)
            {
                int capRing = side == 0 ? 0 : 3;
                Vec3 capN = side == 0 ? Vec3.Back : Vec3.Forward;
                int cIdx = mesh.AddVertex(new Vec3(center.X, center.Y, center.Z + zProfile[capRing]), capN);
                int first = mesh.Vertices.Count;
                for (int i = 0; i < ringCount; i++)
                    mesh.AddVertex(RingPt(capRing, i), capN);

                for (int i = 0; i < ringCount; i++)
                {
                    int a = first + i;
                    int bIdx = first + (i + 1) % ringCount;
                    mesh.AddOrientedTri(role, cIdx, a, bIdx, capN);
                }
            }
        }

        /// <summary>
        /// Builds a real 3D recessed rectangular bay facing +Z (front) or -Z (back):
        /// 4 chamfered outer frame rails surrounding an inset dark recessed cavity.
        /// </summary>
        public static void AddRecessedBay(
            MeshData mesh,
            MaterialRole frameRole,
            MaterialRole pocketRole,
            Vec3 frontCenter,
            float outerW,
            float outerH,
            float borderX,
            float borderY,
            float pocketDepth,
            float chamfer,
            float frontSign = 1f)
        {
            float innerW = Math.Max(0.002f, outerW - borderX * 2f);
            float innerH = Math.Max(0.002f, outerH - borderY * 2f);
            float backWallThick = Math.Min(0.004f, pocketDepth * 0.25f);
            float zMid = frontCenter.Z - frontSign * (pocketDepth * 0.5f);

            // Top & bottom chamfered rails (full outerW)
            AddChamferedBox(mesh, frameRole,
                new Vec3(frontCenter.X, frontCenter.Y + (innerH + borderY) * 0.5f, zMid),
                new Vec3(outerW, borderY, pocketDepth), chamfer);
            AddChamferedBox(mesh, frameRole,
                new Vec3(frontCenter.X, frontCenter.Y - (innerH + borderY) * 0.5f, zMid),
                new Vec3(outerW, borderY, pocketDepth), chamfer);

            // Left & right chamfered rails (between top and bottom rails)
            AddChamferedBox(mesh, frameRole,
                new Vec3(frontCenter.X - (innerW + borderX) * 0.5f, frontCenter.Y, zMid),
                new Vec3(borderX, innerH, pocketDepth), chamfer);
            AddChamferedBox(mesh, frameRole,
                new Vec3(frontCenter.X + (innerW + borderX) * 0.5f, frontCenter.Y, zMid),
                new Vec3(borderX, innerH, pocketDepth), chamfer);

            // Recessed dark backplate sitting at the bottom of the pocket
            float backZ = frontCenter.Z - frontSign * (pocketDepth - backWallThick * 0.5f);
            AddBox(mesh, pocketRole,
                new Vec3(frontCenter.X, frontCenter.Y, backZ),
                new Vec3(innerW + 0.001f, innerH + 0.001f, backWallThick));
        }

        /// <summary>
        /// Surface-mounted industrial vent grille: sits on top of a faceplate at `frontCenter.Z`,
        /// protruding slightly toward `frontSign` (+Z or -Z) with a dark recessed backing,
        /// 4 chamfered bezel rails, and proud metallic louver slats that never clip into the faceplate behind it.
        /// </summary>
        public static void AddVentGrille(
            MeshData mesh,
            MaterialRole frameRole,
            MaterialRole slatRole,
            MaterialRole pocketRole,
            Vec3 frontCenter,
            float width,
            float height,
            float depth,
            int slatCount,
            bool horizontal = true,
            float frontSign = 1f)
        {
            float border = Math.Min(0.007f, Math.Min(width, height) * 0.11f);
            float protrude = Math.Min(depth, 0.010f);
            float innerW = Math.Max(0.002f, width - border * 2f);
            float innerH = Math.Max(0.002f, height - border * 2f);

            // Outer bezel rails protrude forward from frontCenter.Z by `protrude`
            float frameMidZ = frontCenter.Z + frontSign * (protrude * 0.5f);
            float ch = border * 0.28f;
            AddChamferedBox(mesh, frameRole,
                new Vec3(frontCenter.X, frontCenter.Y + (innerH + border) * 0.5f, frameMidZ),
                new Vec3(width, border, protrude), ch);
            AddChamferedBox(mesh, frameRole,
                new Vec3(frontCenter.X, frontCenter.Y - (innerH + border) * 0.5f, frameMidZ),
                new Vec3(width, border, protrude), ch);
            AddChamferedBox(mesh, frameRole,
                new Vec3(frontCenter.X - (innerW + border) * 0.5f, frontCenter.Y, frameMidZ),
                new Vec3(border, innerH, protrude), ch);
            AddChamferedBox(mesh, frameRole,
                new Vec3(frontCenter.X + (innerW + border) * 0.5f, frontCenter.Y, frameMidZ),
                new Vec3(border, innerH, protrude), ch);

            // Deep shadowed intake cavity sitting cleanly just in front of the faceplate (zero Z-fighting)
            float backThick = Math.Max(0.0018f, protrude * 0.22f);
            float backZ = frontCenter.Z + frontSign * (backThick * 0.5f + 0.0005f);
            AddBox(mesh, pocketRole,
                new Vec3(frontCenter.X, frontCenter.Y, backZ),
                new Vec3(innerW + 0.001f, innerH + 0.001f, backThick));

            slatCount = Math.Max(2, slatCount);
            float slatThickZ = Math.Max(0.003f, protrude * 0.52f);
            float slatZ = frontCenter.Z + frontSign * (backThick + slatThickZ * 0.5f + 0.0008f);

            if (horizontal)
            {
                float step = innerH / (slatCount + 1);
                float slatH = Math.Min(0.0042f, step * 0.42f);
                for (int i = 1; i <= slatCount; i++)
                {
                    float y = frontCenter.Y - innerH * 0.5f + step * i;
                    AddBox(mesh, slatRole, new Vec3(frontCenter.X, y, slatZ), new Vec3(innerW - 0.001f, slatH, slatThickZ));
                }
            }
            else
            {
                float step = innerW / (slatCount + 1);
                float slatW = Math.Min(0.0042f, step * 0.42f);
                for (int i = 1; i <= slatCount; i++)
                {
                    float x = frontCenter.X - innerW * 0.5f + step * i;
                    AddBox(mesh, slatRole, new Vec3(x, frontCenter.Y, slatZ), new Vec3(slatW, innerH - 0.001f, slatThickZ));
                }
            }
        }

        /// <summary>
        /// Smooth-walled cylinder aligned along X, Y, or Z with crisp flat end caps.
        /// </summary>
        public static void AddCylinder(
            MeshData mesh,
            MaterialRole role,
            Vec3 center,
            float radius,
            float length,
            Axis3 axis,
            int segments = 12,
            bool capped = true)
        {
            if (radius <= 1e-6f || length <= 1e-6f) return;
            segments = Math.Max(3, segments);
            float halfLen = length * 0.5f;

            Vec3 aDir, uDir, vDir;
            switch (axis)
            {
                case Axis3.X: aDir = Vec3.Right; uDir = Vec3.Up; vDir = Vec3.Forward; break;
                case Axis3.Y: aDir = Vec3.Up; uDir = Vec3.Right; vDir = Vec3.Forward; break;
                default: aDir = Vec3.Forward; uDir = Vec3.Right; vDir = Vec3.Up; break;
            }

            // Curved wall
            int wallBase = mesh.Vertices.Count;
            for (int i = 0; i <= segments; i++)
            {
                float ang = (float)(2.0 * Math.PI * i / segments);
                float c = (float)Math.Cos(ang);
                float s = (float)Math.Sin(ang);
                Vec3 radial = (uDir * c + vDir * s).Normalized;
                Vec3 offset = radial * radius;

                mesh.AddVertex(center - aDir * halfLen + offset, radial);
                mesh.AddVertex(center + aDir * halfLen + offset, radial);
            }

            for (int i = 0; i < segments; i++)
            {
                int i0 = wallBase + i * 2;
                int i1 = i0 + 1;
                int i2 = i0 + 2;
                int i3 = i0 + 3;
                Vec3 avgN = (mesh.Normals[i0] + mesh.Normals[i2]).Normalized;
                mesh.AddOrientedTri(role, i0, i1, i3, avgN);
                mesh.AddOrientedTri(role, i0, i3, i2, avgN);
            }

            if (!capped) return;

            // End caps (-aDir and +aDir)
            for (int end = -1; end <= 1; end += 2)
            {
                Vec3 capN = aDir * end;
                Vec3 capCenter = center + capN * halfLen;
                int cIdx = mesh.AddVertex(capCenter, capN);
                int ringStart = mesh.Vertices.Count;
                for (int i = 0; i < segments; i++)
                {
                    float ang = (float)(2.0 * Math.PI * i / segments);
                    Vec3 radial = uDir * (float)Math.Cos(ang) + vDir * (float)Math.Sin(ang);
                    mesh.AddVertex(capCenter + radial * radius, capN);
                }
                for (int i = 0; i < segments; i++)
                {
                    int a = ringStart + i;
                    int b = ringStart + (i + 1) % segments;
                    mesh.AddOrientedTri(role, cIdx, a, b, capN);
                }
            }
        }

        /// <summary>
        /// Six-sided industrial hex bolt protruding from a surface along axis.
        /// </summary>
        public static void AddHexBolt(MeshData mesh, MaterialRole role, Vec3 basePos, Axis3 axis, float sign, float radius = 0.0055f, float height = 0.0045f)
        {
            Vec3 dir = axis == Axis3.X ? Vec3.Right * sign : (axis == Axis3.Y ? Vec3.Up * sign : Vec3.Forward * sign);
            AddCylinder(mesh, role, basePos + dir * (height * 0.5f), radius, height, axis, 6, true);
        }

        /// <summary>
        /// Chunky U-shaped rack pull handle protruding forward (+Z) or backward (-Z).
        /// Uses smooth analytic rounded-box bars so close-up handles catch soft specular highlights.
        /// </summary>
        public static void AddPullHandle(
            MeshData mesh,
            MaterialRole role,
            Vec3 mountCenter,
            float span,
            float protrusion,
            float barThickness,
            bool vertical = true,
            float frontSign = 1f)
        {
            float postOffset = (span - barThickness) * 0.5f;
            float zPost = mountCenter.Z + frontSign * (protrusion * 0.5f);
            float zGrip = mountCenter.Z + frontSign * (protrusion - barThickness * 0.5f);
            float r = barThickness * 0.34f;

            if (vertical)
            {
                AddRoundedBox(mesh, role, new Vec3(mountCenter.X, mountCenter.Y + postOffset, zPost), new Vec3(barThickness, barThickness, protrusion), r, 1);
                AddRoundedBox(mesh, role, new Vec3(mountCenter.X, mountCenter.Y - postOffset, zPost), new Vec3(barThickness, barThickness, protrusion), r, 1);
                AddRoundedBox(mesh, role, new Vec3(mountCenter.X, mountCenter.Y, zGrip), new Vec3(barThickness, span, barThickness), r, 1);
            }
            else
            {
                AddRoundedBox(mesh, role, new Vec3(mountCenter.X - postOffset, mountCenter.Y, zPost), new Vec3(barThickness, barThickness, protrusion), r, 1);
                AddRoundedBox(mesh, role, new Vec3(mountCenter.X + postOffset, mountCenter.Y, zPost), new Vec3(barThickness, barThickness, protrusion), r, 1);
                AddRoundedBox(mesh, role, new Vec3(mountCenter.X, mountCenter.Y, zGrip), new Vec3(span, barThickness, barThickness), r, 1);
            }
        }

        /// <summary>
        /// Recessed dark bezel + glowing circular LED indicator protruding along +Z or -Z.
        /// </summary>
        public static void AddLedDot(MeshData mesh, MaterialRole bezelRole, MaterialRole ledRole, Vec3 surfacePos, float radius = 0.0045f, float frontSign = 1f)
        {
            AddCylinder(mesh, bezelRole, surfacePos + Vec3.Forward * (frontSign * 0.0012f), radius * 1.45f, 0.0024f, Axis3.Z, 10, true);
            AddCylinder(mesh, ledRole, surfacePos + Vec3.Forward * (frontSign * 0.0024f), radius, 0.0032f, Axis3.Z, 10, true);
        }

        /// <summary>
        /// Simple, low-profile smooth industrial panel-mount pilot lamp:
        /// one single tapered retaining collar (embedded back into the panel so it never floats)
        /// + one smooth low-dome LED lens with analytic curved normals and radius-proportional depth.
        /// </summary>
        public static void AddPilotLamp(
            MeshData mesh,
            MaterialRole bezelRole,
            MaterialRole ledRole,
            Vec3 surfacePos,
            float lensRadius = 0.0125f,
            float frontSign = -1f,
            int segments = 16)
        {
            if (lensRadius <= 1e-5f) return;
            segments = Math.Max(8, segments);

            var dx = new float[segments];
            var dy = new float[segments];
            for (int i = 0; i < segments; i++)
            {
                float ang = (float)(2.0 * Math.PI * i / segments);
                dx[i] = (float)Math.Cos(ang);
                dy[i] = (float)Math.Sin(ang);
            }

            // Radius-proportional low-profile depth + guaranteed back-embed into mounting panel (zero air gaps!)
            float backEmbed = Math.Max(0.0022f, lensRadius * 0.25f);
            float collarH = lensRadius * 0.34f;
            float zBack = surfacePos.Z - frontSign * backEmbed;
            float zRim = surfacePos.Z + frontSign * collarH;

            // 1. Single clean tapered retaining collar (meets lens base ring watertight at zRim — zero Z-fighting/clipping!)
            float collarOuterR = lensRadius * 1.32f;
            float collarInnerR = lensRadius;
            float slopeLen = (float)Math.Sqrt((collarOuterR - collarInnerR) * (collarOuterR - collarInnerR) + (collarH + backEmbed) * (collarH + backEmbed));
            float nrCollar = (collarH + backEmbed) / Math.Max(1e-6f, slopeLen);
            float nzCollar = (collarOuterR - collarInnerR) / Math.Max(1e-6f, slopeLen);

            int cRing0 = mesh.Vertices.Count;
            for (int i = 0; i < segments; i++)
            {
                Vec3 nCol = new Vec3(dx[i] * nrCollar, dy[i] * nrCollar, frontSign * nzCollar).Normalized;
                mesh.AddVertex(new Vec3(surfacePos.X + dx[i] * collarOuterR, surfacePos.Y + dy[i] * collarOuterR, zBack), nCol);
                mesh.AddVertex(new Vec3(surfacePos.X + dx[i] * collarInnerR, surfacePos.Y + dy[i] * collarInnerR, zRim), nCol);
            }
            for (int i = 0; i < segments; i++)
            {
                int next = (i + 1) % segments;
                int a0 = cRing0 + i * 2, a1 = a0 + 1;
                int b0 = cRing0 + next * 2, b1 = b0 + 1;
                Vec3 avgN = (mesh.Normals[a0] + mesh.Normals[b0]).Normalized;
                mesh.AddOrientedTri(bezelRole, a0, b0, b1, avgN);
                mesh.AddOrientedTri(bezelRole, a0, b1, a1, avgN);
            }

            // 2. Simple smooth low-profile domed LED lens (2 smooth rings + apex, analytic normals)
            float zLensBase = zRim;
            float domeH = lensRadius * 0.32f;
            float[] phiDeg = { 0f, 48f };

            var ringStart = new int[phiDeg.Length];
            for (int rIdx = 0; rIdx < phiDeg.Length; rIdx++)
            {
                float phi = (float)(phiDeg[rIdx] * Math.PI / 180.0);
                float cp = (float)Math.Cos(phi);
                float sp = (float)Math.Sin(phi);
                float rad = lensRadius * cp;
                float z = zLensBase + frontSign * domeH * sp;
                float nr = cp / lensRadius;
                float nz = sp / domeH;

                ringStart[rIdx] = mesh.Vertices.Count;
                for (int i = 0; i < segments; i++)
                {
                    Vec3 n = new Vec3(dx[i] * nr, dy[i] * nr, frontSign * nz).Normalized;
                    mesh.AddVertex(new Vec3(surfacePos.X + dx[i] * rad, surfacePos.Y + dy[i] * rad, z), n);
                }
            }

            // Stitch smooth shoulder strip
            for (int r = 0; r < phiDeg.Length - 1; r++)
            {
                int r0 = ringStart[r];
                int r1 = ringStart[r + 1];
                for (int i = 0; i < segments; i++)
                {
                    int next = (i + 1) % segments;
                    int a0 = r0 + i, b0 = r0 + next;
                    int a1 = r1 + i, b1 = r1 + next;
                    Vec3 avgN = (mesh.Normals[a0] + mesh.Normals[b0] + mesh.Normals[a1] + mesh.Normals[b1]).Normalized;
                    mesh.AddOrientedTri(ledRole, a0, b0, b1, avgN);
                    mesh.AddOrientedTri(ledRole, a0, b1, a1, avgN);
                }
            }

            // Smooth apex fan closing the dome
            Vec3 apexN = Vec3.Forward * frontSign;
            int apexIdx = mesh.AddVertex(new Vec3(surfacePos.X, surfacePos.Y, zLensBase + frontSign * domeH), apexN);
            int topRing = ringStart[phiDeg.Length - 1];
            for (int i = 0; i < segments; i++)
            {
                int next = (i + 1) % segments;
                mesh.AddOrientedTri(ledRole, topRing + i, topRing + next, apexIdx, apexN);
            }
        }

        /// <summary>
        /// 8-sided chamfered rectangular frustum tapering smoothly from (bottomW x bottomD) at baseCenter.Y
        /// up to (topW x topD) at baseCenter.Y + height. Ideal for Stationeers beveled machine pedestals.
        /// </summary>
        public static void AddChamferedFrustum(
            MeshData mesh,
            MaterialRole role,
            Vec3 baseCenter,
            float bottomW,
            float bottomD,
            float topW,
            float topD,
            float height,
            float cornerChamfer)
        {
            if (height <= 1e-5f) return;

            float bhx = bottomW * 0.5f, bhz = bottomD * 0.5f;
            float thx = topW * 0.5f, thz = topD * 0.5f;
            float bc = Vec3.ClampF(cornerChamfer, 0.001f, Math.Min(bhx, bhz) * 0.45f);
            float tc = Vec3.ClampF(cornerChamfer, 0.001f, Math.Min(thx, thz) * 0.45f);

            float y0 = baseCenter.Y;
            float y1 = baseCenter.Y + height;
            float cx = baseCenter.X;
            float cz = baseCenter.Z;

            Vec3[] BuildRing(float y, float hx, float hz, float c)
            {
                float ix = hx - c;
                float iz = hz - c;
                return new[]
                {
                    new Vec3(cx - hx, y, cz - iz),
                    new Vec3(cx - ix, y, cz - hz),
                    new Vec3(cx + ix, y, cz - hz),
                    new Vec3(cx + hx, y, cz - iz),
                    new Vec3(cx + hx, y, cz + iz),
                    new Vec3(cx + ix, y, cz + hz),
                    new Vec3(cx - ix, y, cz + hz),
                    new Vec3(cx - hx, y, cz + iz),
                };
            }

            Vec3[] bot = BuildRing(y0, bhx, bhz, bc);
            Vec3[] top = BuildRing(y1, thx, thz, tc);
            Vec3 midCenter = new Vec3(cx, y0 + height * 0.5f, cz);

            // 8 sloped perimeter faces (4 main walls + 4 chamfered corners)
            for (int i = 0; i < 8; i++)
            {
                int next = (i + 1) % 8;
                Vec3 a = bot[i];
                Vec3 b = bot[next];
                Vec3 c = top[next];
                Vec3 d = top[i];
                Vec3 faceCenter = (a + b + c + d) * 0.25f;
                Vec3 n = Vec3.Cross(b - a, d - a);
                if (Vec3.Dot(n, faceCenter - midCenter) < 0f) n = -n;
                mesh.AddFlatQuad(role, a, b, c, d, n.Normalized);
            }

            // Bottom & top caps (fan triangles)
            Vec3 botC = new Vec3(cx, y0, cz);
            Vec3 topC = new Vec3(cx, y1, cz);
            for (int i = 0; i < 8; i++)
            {
                int next = (i + 1) % 8;
                mesh.AddFlatTri(role, topC, top[i], top[next], Vec3.Up);
                mesh.AddFlatTri(role, botC, bot[next], bot[i], Vec3.Down);
            }
        }

        /// <summary>
        /// True physical recessed aperture: proud chamfered bezel frame surrounding an actual walled
        /// recessed opening + deep dead-matte back cavity (zero flat-sticker Z-fighting, real parallax!).
        /// frontFaceCenter sits on the outer front face (facing frontSign along Z).
        /// </summary>
        public static void AddRecessedAperture(
            MeshData mesh,
            MaterialRole frameRole,
            MaterialRole cavityRole,
            Vec3 frontFaceCenter,
            float outerW,
            float outerH,
            float rimThick,
            float protrusion,
            float cavityDepth,
            float frontSign = -1f)
        {
            float innerW = Math.Max(0.004f, outerW - rimThick * 2f);
            float innerH = Math.Max(0.004f, outerH - rimThick * 2f);
            float totalD = protrusion + cavityDepth;
            float midZ = frontFaceCenter.Z + frontSign * (protrusion - totalD * 0.5f);
            float ch = Math.Min(rimThick * 0.28f, protrusion * 0.35f);

            // 4 proud outer bezel rails forming a genuine open aperture
            AddChamferedBox(mesh, frameRole,
                new Vec3(frontFaceCenter.X, frontFaceCenter.Y + (innerH + rimThick) * 0.5f, midZ),
                new Vec3(outerW, rimThick, totalD), ch);
            AddChamferedBox(mesh, frameRole,
                new Vec3(frontFaceCenter.X, frontFaceCenter.Y - (innerH + rimThick) * 0.5f, midZ),
                new Vec3(outerW, rimThick, totalD), ch);
            AddChamferedBox(mesh, frameRole,
                new Vec3(frontFaceCenter.X - (innerW + rimThick) * 0.5f, frontFaceCenter.Y, midZ),
                new Vec3(rimThick, innerH + 0.002f, totalD), ch);
            AddChamferedBox(mesh, frameRole,
                new Vec3(frontFaceCenter.X + (innerW + rimThick) * 0.5f, frontFaceCenter.Y, midZ),
                new Vec3(rimThick, innerH + 0.002f, totalD), ch);

            // Recessed dead-black cavity backing wall inside the aperture
            float backZ = frontFaceCenter.Z - frontSign * (cavityDepth - 0.002f);
            AddBox(mesh, cavityRole,
                new Vec3(frontFaceCenter.X, frontFaceCenter.Y, backZ),
                new Vec3(innerW + 0.002f, innerH + 0.002f, 0.004f));
        }

        /// <summary>
        /// Reusable Station-Battery-style floor-aware machine pedestal:
        ///   - Y = 0.000 .. subfloorH (default 0.145m): recessed dark subfloor foundation vault + corner pilasters
        ///     that sit flush on Iron Frames and tuck cleanly inside Stationeers Composite Floor Grating / Flat Flooring!
        ///   - Y = subfloorH .. collarTopY: flared paintable floor-seating collar with bolted dark corner bumpers.
        ///   - Y = collarTopY .. deckTopY: 45° beveled frustum apron tapering cleanly into (bodyW x bodyD).
        /// </summary>
        public static void AddStationeersFloorBase(
            MeshData mesh,
            Vec3 centerXZ,
            float bodyW,
            float bodyD,
            float collarW,
            float collarD,
            float subfloorH = 0.145f,
            float collarTopY = 0.190f,
            float deckTopY = 0.232f,
            bool addFrontVent = true,
            float frontSign = -1f,
            bool addCornerBolts = true,
            MaterialRole deckRole = MaterialRole.PaintableHull)
        {
            float cx = centerXZ.X;
            float cz = centerXZ.Z;
            // Match Station Battery's subfloor vault so cropped Station Battery ports (back face at Z_grid = +0.7073)
            // embed cleanly (~8mm) into the rear subfloor wall with zero air gap from top to bottom!
            float subW = Math.Max(bodyW, collarW - 0.046f);
            float subD = Math.Max(bodyD, collarD - 0.046f);
            float collarH = collarTopY - subfloorH;

            // 1. Subfloor foundation vault (Y = 0 .. subfloorH) + corner pilasters inset 1mm top/bottom (zero coplanar overlap!)
            AddChamferedBox(mesh, MaterialRole.DarkChassis,
                new Vec3(cx, subfloorH * 0.5f, cz), new Vec3(subW, subfloorH, subD), 0.004f);

            // Corner pilasters tucked strictly inside SmallGrid 1.00m footprint (+-0.492m = 2mm proud of vault, 8mm inside grid!)
            float pilX = subW * 0.5f - 0.034f;
            float pilZ = subD * 0.5f - 0.034f;
            for (int sx = -1; sx <= 1; sx += 2)
            {
                for (int sz = -1; sz <= 1; sz += 2)
                {
                    AddChamferedBox(mesh, MaterialRole.DarkMetal,
                        new Vec3(cx + sx * pilX, subfloorH * 0.5f, cz + sz * pilZ),
                        new Vec3(0.072f, subfloorH - 0.002f, 0.072f), 0.005f);
                }
            }

            // 2. Above-floor seating deck (Y = subfloorH .. deckTopY):
            //    - Straight monolithic cabinet (body ≈ collar): ONE unified solid PaintableHull base deck
            //      matching the top header cap (eliminates stacked light/dark stripe clutter!).
            //    - Narrower upper cabinet (body < collar): flared PaintableHull seating collar + 45° beveled frustum apron.
            bool straightMonolithic = Math.Abs(collarW - bodyW) < 0.015f && Math.Abs(collarD - bodyD) < 0.015f;
            if (straightMonolithic)
            {
                float baseH = deckTopY - subfloorH;
                float baseMidY = subfloorH + baseH * 0.5f;

                AddChamferedBox(mesh, deckRole,
                    new Vec3(cx, baseMidY, cz), new Vec3(collarW, baseH, collarD), 0.010f);

                // Subtle stainless anchor bolts at the 4 base corners (skip when cabinet adds seam-straddling corner tie-plates)
                if (addCornerBolts)
                {
                    for (int sx = -1; sx <= 1; sx += 2)
                    {
                        for (int sz = -1; sz <= 1; sz += 2)
                        {
                            float bx = cx + sx * (collarW * 0.5f - 0.049f);
                            AddHexBolt(mesh, MaterialRole.BrushedMetal,
                                new Vec3(bx, baseMidY, cz + sz * (collarD * 0.5f - 0.0005f)),
                                Axis3.Z, sz, 0.007f, 0.005f);
                        }
                    }
                }

                // Centered recessed front intake vent (mirrors the recessed top header fascia!)
                if (addFrontVent)
                {
                    float ventW = Math.Max(0.28f, collarW - 0.40f);
                    AddVentGrille(mesh, MaterialRole.DarkChassis, MaterialRole.BrushedMetal, MaterialRole.RecessedDark,
                        new Vec3(cx, baseMidY, cz + frontSign * (collarD * 0.5f + 0.0005f)),
                        ventW, Math.Min(0.040f, baseH * 0.48f), 0.014f, 3, true, frontSign);
                }
            }
            else
            {
                AddChamferedBox(mesh, deckRole,
                    new Vec3(cx, subfloorH + collarH * 0.5f, cz), new Vec3(collarW, collarH, collarD), 0.009f);

                for (int sx = -1; sx <= 1; sx += 2)
                {
                    for (int sz = -1; sz <= 1; sz += 2)
                    {
                        float bx = cx + sx * (collarW * 0.5f - 0.042f);
                        float bz = cz + sz * (collarD * 0.5f - 0.042f);
                        AddChamferedBox(mesh, MaterialRole.DarkChassis,
                            new Vec3(bx, subfloorH + collarH * 0.5f + 0.002f, bz),
                            new Vec3(0.092f, collarH + 0.004f, 0.092f), 0.006f);
                        AddHexBolt(mesh, MaterialRole.BrushedMetal,
                            new Vec3(bx, subfloorH + collarH * 0.5f, cz + sz * (collarD * 0.5f + 0.003f)),
                            Axis3.Z, sz, 0.007f, 0.006f);
                    }
                }

                float plinthH = deckTopY - (collarTopY - 0.002f);
                AddChamferedFrustum(mesh, MaterialRole.DarkChassis,
                    new Vec3(cx, collarTopY - 0.002f, cz),
                    collarW - 0.016f, collarD - 0.016f,
                    bodyW, bodyD,
                    plinthH,
                    0.022f);

                if (addFrontVent)
                {
                    float ventW = Math.Max(0.24f, collarW - 0.43f);
                    AddVentGrille(mesh, MaterialRole.DarkMetal, MaterialRole.BrushedMetal, MaterialRole.RecessedDark,
                        new Vec3(cx, subfloorH + collarH * 0.5f, cz + frontSign * (collarD * 0.5f + 0.001f)),
                        ventW, Math.Min(0.028f, collarH * 0.65f), 0.018f, 2, true, frontSign);
                }
            }
        }

        /// <summary>
        /// Single-piece watertight 2-manifold plate extruded along X with symmetric side latch cutouts on ±Z.
        /// Eliminates the T-junctions, internal hidden faces, and horizontal seams created by stacking 3 separate boxes.
        /// Every flat side face (+X / -X) shares its 12 boundary vertices across 10 manifold triangles (44 tris total).
        /// </summary>
        public static void AddNotchedPlateX(
            MeshData mesh,
            MaterialRole role,
            float centerX,
            float thicknessX,
            float halfLenZ,
            float botY,
            float topY,
            float notchBotY,
            float notchTopY,
            float notchDepthZ)
        {
            float hx = thicknessX * 0.5f;
            if (hx <= 1e-6f || halfLenZ <= notchDepthZ + 1e-5f || topY <= notchTopY || notchTopY <= notchBotY || notchBotY <= botY)
                return;

            float xNeg = centerX - hx;
            float xPos = centerX + hx;
            float z0 = -halfLenZ;
            float z1 = -halfLenZ + notchDepthZ;
            float z2 =  halfLenZ - notchDepthZ;
            float z3 =  halfLenZ;
            float y0 = botY;
            float y1 = notchBotY;
            float y2 = notchTopY;
            float y3 = topY;

            // 12 boundary vertices in CCW order in the (Z, Y) plane
            (float z, float y)[] poly =
            {
                (z0, y0), // 0: bottom-left
                (z3, y0), // 1: bottom-right
                (z3, y1), // 2: right notch bottom outer
                (z2, y1), // 3: right notch bottom inner
                (z2, y2), // 4: right notch top inner
                (z3, y2), // 5: right notch top outer
                (z3, y3), // 6: top-right
                (z0, y3), // 7: top-left
                (z0, y2), // 8: left notch top outer
                (z1, y2), // 9: left notch top inner
                (z1, y1), // 10: left notch bottom inner
                (z0, y1), // 11: left notch bottom outer
            };

            // Exact 10-triangle manifold triangulation using ONLY the 12 shared boundary vertices (zero T-junctions!)
            int[] faceTris =
            {
                0, 11, 10,
                0, 10,  3,
                0,  3,  1,
                1,  3,  2,
                10, 9,  4,
                10, 4,  3,
                8,  7,  9,
                9,  7,  6,
                9,  6,  4,
                4,  6,  5,
            };

            // +X and -X flat faces (all triangles on a face share the exact same 12 welded vertices!)
            var vPos = new int[12];
            var vNeg = new int[12];
            for (int i = 0; i < 12; i++)
            {
                vPos[i] = mesh.AddVertex(new Vec3(xPos, poly[i].y, poly[i].z), Vec3.Right);
                vNeg[i] = mesh.AddVertex(new Vec3(xNeg, poly[i].y, poly[i].z), Vec3.Left);
            }

            for (int t = 0; t < faceTris.Length; t += 3)
            {
                int a = faceTris[t], b = faceTris[t + 1], c = faceTris[t + 2];
                mesh.AddOrientedTri(role, vPos[a], vPos[b], vPos[c], Vec3.Right);
                mesh.AddOrientedTri(role, vNeg[a], vNeg[b], vNeg[c], Vec3.Left);
            }

            // 12 perimeter rim quads matching the 12 face boundary edges 1-to-1
            for (int i = 0; i < 12; i++)
            {
                int j = (i + 1) % 12;
                float dz = poly[j].z - poly[i].z;
                float dy = poly[j].y - poly[i].y;
                Vec3 rimNormal = new Vec3(0f, -dz, dy).Normalized;

                Vec3 aNeg = new Vec3(xNeg, poly[i].y, poly[i].z);
                Vec3 bNeg = new Vec3(xNeg, poly[j].y, poly[j].z);
                Vec3 bPos = new Vec3(xPos, poly[j].y, poly[j].z);
                Vec3 aPos = new Vec3(xPos, poly[i].y, poly[i].z);
                mesh.AddFlatQuad(role, aNeg, bNeg, bPos, aPos, rimNormal);
            }
        }

        /// <summary>
        /// Single-piece watertight 2-manifold bent sheet-metal L-bracket extruded along X (20 tris total).
        /// Vertical stem spans Y in [botY..topY] and Z in [zInner..zInner+thickness]; top horizontal flange
        /// extends cleanly from the bend out to zFlange in Y in [topY-thickness..topY]. Zero overlapping boxes!
        /// </summary>
        public static void AddLBracketX(
            MeshData mesh,
            MaterialRole role,
            float centerX,
            float widthX,
            float botY,
            float topY,
            float zInner,
            float zFlange,
            float thickness)
        {
            float hx = widthX * 0.5f;
            float yUnder = topY - thickness;
            float zOuter = zInner + thickness;
            if (hx <= 1e-6f || thickness <= 1e-6f || yUnder <= botY || zFlange <= zOuter)
                return;

            float xNeg = centerX - hx;
            float xPos = centerX + hx;

            // 6 boundary vertices in CCW order in the (Z, Y) plane
            (float z, float y)[] poly =
            {
                (zInner,  botY),   // 0: bottom-inner
                (zOuter,  botY),   // 1: bottom-outer
                (zOuter,  yUnder), // 2: inner corner under L-bend
                (zFlange, yUnder), // 3: flange tip bottom
                (zFlange, topY),   // 4: flange tip top
                (zInner,  topY),   // 5: top-inner bend corner
            };

            // Exact 4-triangle manifold triangulation sharing the 6 boundary vertices (zero T-junctions!)
            int[] faceTris =
            {
                0, 1, 2,
                0, 2, 5,
                5, 2, 3,
                5, 3, 4,
            };

            var vPos = new int[6];
            var vNeg = new int[6];
            for (int i = 0; i < 6; i++)
            {
                vPos[i] = mesh.AddVertex(new Vec3(xPos, poly[i].y, poly[i].z), Vec3.Right);
                vNeg[i] = mesh.AddVertex(new Vec3(xNeg, poly[i].y, poly[i].z), Vec3.Left);
            }

            for (int t = 0; t < faceTris.Length; t += 3)
            {
                int a = faceTris[t], b = faceTris[t + 1], c = faceTris[t + 2];
                mesh.AddOrientedTri(role, vPos[a], vPos[b], vPos[c], Vec3.Right);
                mesh.AddOrientedTri(role, vNeg[a], vNeg[b], vNeg[c], Vec3.Left);
            }

            // 6 perimeter rim quads matching the 6 face boundary edges 1-to-1
            for (int i = 0; i < 6; i++)
            {
                int j = (i + 1) % 6;
                float dz = poly[j].z - poly[i].z;
                float dy = poly[j].y - poly[i].y;
                Vec3 rimNormal = new Vec3(0f, -dz, dy).Normalized;

                Vec3 aNeg = new Vec3(xNeg, poly[i].y, poly[i].z);
                Vec3 bNeg = new Vec3(xNeg, poly[j].y, poly[j].z);
                Vec3 bPos = new Vec3(xPos, poly[j].y, poly[j].z);
                Vec3 aPos = new Vec3(xPos, poly[i].y, poly[i].z);
                mesh.AddFlatQuad(role, aNeg, bNeg, bPos, aPos, rimNormal);
            }
        }

        /// <summary>
        /// Single-piece watertight 2-manifold rectangular bezel/frame extruded along Z (32 tris total).
        /// Replaces 4 overlapping rail/cheek boxes so corners are clean mitered joints with zero chamfer
        /// V-notches, zero T-junctions, and zero coplanar same-material Z-fighting.
        /// Supports asymmetric top/bottom rail thicknesses (e.g. thicker 1U/2U top status rail).
        /// </summary>
        public static void AddHollowFrameZ(
            MeshData mesh,
            MaterialRole role,
            float outerMinX, float outerMaxX,
            float outerMinY, float outerMaxY,
            float innerMinX, float innerMaxX,
            float innerMinY, float innerMaxY,
            float zFront, float zBack)
        {
            if (outerMaxX <= innerMaxX || innerMinX <= outerMinX ||
                outerMaxY <= innerMaxY || innerMinY <= outerMinY ||
                zBack <= zFront)
                return;

            // 4 outer & 4 inner 2D corners (CCW in XY: BL, BR, TR, TL)
            (float x, float y)[] outer =
            {
                (outerMinX, outerMinY),
                (outerMaxX, outerMinY),
                (outerMaxX, outerMaxY),
                (outerMinX, outerMaxY),
            };
            (float x, float y)[] inner =
            {
                (innerMinX, innerMinY),
                (innerMaxX, innerMinY),
                (innerMaxX, innerMaxY),
                (innerMinX, innerMaxY),
            };

            // Front (-Z) and Back (+Z) flat mitered faces with welded vertices per face (zero corner seams!)
            var fOut = new int[4];
            var fIn  = new int[4];
            var bOut = new int[4];
            var bIn  = new int[4];
            for (int i = 0; i < 4; i++)
            {
                fOut[i] = mesh.AddVertex(new Vec3(outer[i].x, outer[i].y, zFront), Vec3.Back);
                fIn[i]  = mesh.AddVertex(new Vec3(inner[i].x, inner[i].y, zFront), Vec3.Back);
                bOut[i] = mesh.AddVertex(new Vec3(outer[i].x, outer[i].y, zBack),  Vec3.Forward);
                bIn[i]  = mesh.AddVertex(new Vec3(inner[i].x, inner[i].y, zBack),  Vec3.Forward);
            }

            Vec3[] outerNormals = { Vec3.Down, Vec3.Right, Vec3.Up, Vec3.Left };
            Vec3[] innerNormals = { Vec3.Up, Vec3.Left, Vec3.Down, Vec3.Right };

            for (int i = 0; i < 4; i++)
            {
                int j = (i + 1) % 4;

                // Front mitered trapezoid (2 tris)
                mesh.AddOrientedTri(role, fOut[i], fOut[j], fIn[j], Vec3.Back);
                mesh.AddOrientedTri(role, fOut[i], fIn[j],  fIn[i], Vec3.Back);

                // Back mitered trapezoid (2 tris)
                mesh.AddOrientedTri(role, bOut[i], bIn[j],  bOut[j], Vec3.Forward);
                mesh.AddOrientedTri(role, bOut[i], bIn[i],  bIn[j],  Vec3.Forward);

                // Outer perimeter wall quad (2 tris)
                mesh.AddFlatQuad(role,
                    new Vec3(outer[i].x, outer[i].y, zFront),
                    new Vec3(outer[j].x, outer[j].y, zFront),
                    new Vec3(outer[j].x, outer[j].y, zBack),
                    new Vec3(outer[i].x, outer[i].y, zBack),
                    outerNormals[i]);

                // Inner tunnel wall quad (2 tris)
                mesh.AddFlatQuad(role,
                    new Vec3(inner[i].x, inner[i].y, zFront),
                    new Vec3(inner[i].x, inner[i].y, zBack),
                    new Vec3(inner[j].x, inner[j].y, zBack),
                    new Vec3(inner[j].x, inner[j].y, zFront),
                    innerNormals[i]);
            }
        }

        /// <summary>
        /// Single-piece watertight 2-manifold rectangular rim/tray frame extruded along Y (32 tris total).
        /// Replaces 4 separate tray rim boxes so corners are crisp mitered joints with zero chamfer V-grooves or seams.
        /// </summary>
        public static void AddHollowFrameY(
            MeshData mesh,
            MaterialRole role,
            float outerMinX, float outerMaxX,
            float outerMinZ, float outerMaxZ,
            float innerMinX, float innerMaxX,
            float innerMinZ, float innerMaxZ,
            float yBot, float yTop)
        {
            if (outerMaxX <= innerMaxX || innerMinX <= outerMinX ||
                outerMaxZ <= innerMaxZ || innerMinZ <= outerMinZ ||
                yTop <= yBot)
                return;

            // 4 outer & 4 inner corners in XZ (BL, BR, TR, TL)
            (float x, float z)[] outer =
            {
                (outerMinX, outerMinZ),
                (outerMaxX, outerMinZ),
                (outerMaxX, outerMaxZ),
                (outerMinX, outerMaxZ),
            };
            (float x, float z)[] inner =
            {
                (innerMinX, innerMinZ),
                (innerMaxX, innerMinZ),
                (innerMaxX, innerMaxZ),
                (innerMinX, innerMaxZ),
            };

            var tOut = new int[4];
            var tIn  = new int[4];
            var bOut = new int[4];
            var bIn  = new int[4];
            for (int i = 0; i < 4; i++)
            {
                tOut[i] = mesh.AddVertex(new Vec3(outer[i].x, yTop, outer[i].z), Vec3.Up);
                tIn[i]  = mesh.AddVertex(new Vec3(inner[i].x, yTop, inner[i].z), Vec3.Up);
                bOut[i] = mesh.AddVertex(new Vec3(outer[i].x, yBot, outer[i].z), Vec3.Down);
                bIn[i]  = mesh.AddVertex(new Vec3(inner[i].x, yBot, inner[i].z), Vec3.Down);
            }

            Vec3[] outerNormals = { Vec3.Back, Vec3.Right, Vec3.Forward, Vec3.Left };
            Vec3[] innerNormals = { Vec3.Forward, Vec3.Left, Vec3.Back, Vec3.Right };

            for (int i = 0; i < 4; i++)
            {
                int j = (i + 1) % 4;

                mesh.AddOrientedTri(role, tOut[i], tIn[j],  tOut[j], Vec3.Up);
                mesh.AddOrientedTri(role, tOut[i], tIn[i],  tIn[j],  Vec3.Up);

                mesh.AddOrientedTri(role, bOut[i], bOut[j], bIn[j], Vec3.Down);
                mesh.AddOrientedTri(role, bOut[i], bIn[j],  bIn[i], Vec3.Down);

                mesh.AddFlatQuad(role,
                    new Vec3(outer[i].x, yBot, outer[i].z),
                    new Vec3(outer[i].x, yTop, outer[i].z),
                    new Vec3(outer[j].x, yTop, outer[j].z),
                    new Vec3(outer[j].x, yBot, outer[j].z),
                    outerNormals[i]);

                mesh.AddFlatQuad(role,
                    new Vec3(inner[i].x, yBot, inner[i].z),
                    new Vec3(inner[j].x, yBot, inner[j].z),
                    new Vec3(inner[j].x, yTop, inner[j].z),
                    new Vec3(inner[i].x, yTop, inner[i].z),
                    innerNormals[i]);
            }
        }

        private static float AxisExtent(Vec3 axis, Vec3 half) =>
            Math.Abs(axis.X) * half.X + Math.Abs(axis.Y) * half.Y + Math.Abs(axis.Z) * half.Z;

        private static float[] BuildBorderSamples(float half, float r, int arcSteps)
        {
            // Layout: [-half ... -half + r] (arcSteps+1 pts) and [half - r ... half] (arcSteps+1 pts)
            int total = (arcSteps + 1) * 2;
            var arr = new float[total];
            for (int i = 0; i <= arcSteps; i++)
            {
                float t = (float)i / arcSteps;
                arr[i] = -half + r * t;
                arr[total - 1 - i] = half - r * t;
            }
            return arr;
        }
    }
}
