using System;
using System.Collections.Generic;
using System.Text;

namespace ProcMeshKit
{
    /// <summary>
    /// Unity-independent multi-submesh geometry container using Unity's left-handed convention:
    /// +X = Right, +Y = Up, +Z = Forward (Vec3.Forward). Rack models face the player along -Z, so +Z is their rear.
    /// Front-facing triangles satisfy Dot(Cross(v1 - v0, v2 - v0), outwardNormal) > 0 (CW from outside).
    /// </summary>
    public sealed class MeshData
    {
        public string Name { get; }
        public List<Vec3> Vertices { get; } = new List<Vec3>();
        public List<Vec3> Normals { get; } = new List<Vec3>();
        public List<Vec2> Uvs { get; } = new List<Vec2>();

        private readonly Dictionary<MaterialRole, List<int>> _submeshes = new Dictionary<MaterialRole, List<int>>();
        private readonly List<MaterialRole> _roleOrder = new List<MaterialRole>();

        public MeshData(string name)
        {
            Name = name;
        }

        public IReadOnlyList<MaterialRole> MaterialRoles => _roleOrder;

        public List<int> GetOrCreateSubmesh(MaterialRole role)
        {
            if (!_submeshes.TryGetValue(role, out List<int> list))
            {
                list = new List<int>();
                _submeshes[role] = list;
                _roleOrder.Add(role);
            }
            return list;
        }

        public IReadOnlyList<int> GetTriangles(MaterialRole role) => _submeshes[role];

        public int TotalTriangleCount
        {
            get
            {
                int total = 0;
                for (int i = 0; i < _roleOrder.Count; i++)
                    total += _submeshes[_roleOrder[i]].Count / 3;
                return total;
            }
        }

        public int AddVertex(Vec3 pos, Vec3 normal, Vec2 uv)
        {
            int idx = Vertices.Count;
            Vertices.Add(pos);
            Normals.Add(normal.Normalized);
            Uvs.Add(uv);
            return idx;
        }

        public int AddVertex(Vec3 pos, Vec3 normal)
        {
            Vec3 n = normal.Normalized;
            // Deterministic box-projected UVs (great default; overridden for PaintableMaterial in Unity)
            float ax = Math.Abs(n.X);
            float ay = Math.Abs(n.Y);
            float az = Math.Abs(n.Z);
            Vec2 uv;
            if (ay >= ax && ay >= az)
                uv = new Vec2(pos.X, pos.Z);
            else if (ax >= ay && ax >= az)
                uv = new Vec2(pos.Z, pos.Y);
            else
                uv = new Vec2(pos.X, pos.Y);
            return AddVertex(pos, n, uv);
        }

        /// <summary>
        /// Adds a triangle whose winding is automatically verified against the desired outward normal
        /// (Unity left-handed convention: Dot(Cross(b - a, c - a), expectedNormal) > 0).
        /// </summary>
        public void AddOrientedTri(MaterialRole role, int i0, int i1, int i2, Vec3 expectedNormal)
        {
            Vec3 geo = Vec3.Cross(Vertices[i1] - Vertices[i0], Vertices[i2] - Vertices[i0]);
            var tris = GetOrCreateSubmesh(role);
            if (Vec3.Dot(geo, expectedNormal) >= 0f)
            {
                tris.Add(i0);
                tris.Add(i1);
                tris.Add(i2);
            }
            else
            {
                tris.Add(i0);
                tris.Add(i2);
                tris.Add(i1);
            }
        }

        /// <summary>
        /// Adds a flat-shaded quad (4 vertices in perimeter order p0->p1->p2->p3) with exact flat normal.
        /// Winding is verified automatically against expectedNormal so it can never be inside-out.
        /// </summary>
        public void AddFlatQuad(MaterialRole role, Vec3 p0, Vec3 p1, Vec3 p2, Vec3 p3, Vec3 expectedNormal)
        {
            Vec3 n = expectedNormal.Normalized;
            int i0 = AddVertex(p0, n);
            int i1 = AddVertex(p1, n);
            int i2 = AddVertex(p2, n);
            int i3 = AddVertex(p3, n);

            Vec3 geo = Vec3.Cross(p1 - p0, p2 - p0);
            var tris = GetOrCreateSubmesh(role);
            if (Vec3.Dot(geo, n) >= 0f)
            {
                tris.Add(i0); tris.Add(i1); tris.Add(i2);
                tris.Add(i0); tris.Add(i2); tris.Add(i3);
            }
            else
            {
                tris.Add(i0); tris.Add(i2); tris.Add(i1);
                tris.Add(i0); tris.Add(i3); tris.Add(i2);
            }
        }

        /// <summary>
        /// Adds a flat-shaded triangle with auto-verified winding.
        /// </summary>
        public void AddFlatTri(MaterialRole role, Vec3 p0, Vec3 p1, Vec3 p2, Vec3 expectedNormal)
        {
            Vec3 n = expectedNormal.Normalized;
            int i0 = AddVertex(p0, n);
            int i1 = AddVertex(p1, n);
            int i2 = AddVertex(p2, n);
            AddOrientedTri(role, i0, i1, i2, n);
        }

        /// <summary>
        /// Appends another MeshData into this one with an offset and optional Y-axis rotation (degrees).
        /// </summary>
        public void Append(MeshData source, Vec3 offset, float yawDegrees = 0f)
        {
            int baseIndex = Vertices.Count;
            float rad = yawDegrees * (float)(Math.PI / 180.0);
            bool rotate = Math.Abs(yawDegrees) > 1e-4f;

            for (int i = 0; i < source.Vertices.Count; i++)
            {
                Vec3 v = source.Vertices[i];
                Vec3 n = source.Normals[i];
                if (rotate)
                {
                    v = Vec3.RotateY(v, rad);
                    n = Vec3.RotateY(n, rad);
                }
                Vertices.Add(v + offset);
                Normals.Add(n.Normalized);
                Uvs.Add(source.Uvs[i]);
            }

            for (int r = 0; r < source._roleOrder.Count; r++)
            {
                MaterialRole role = source._roleOrder[r];
                var srcTris = source._submeshes[role];
                var dstTris = GetOrCreateSubmesh(role);
                for (int t = 0; t < srcTris.Count; t++)
                    dstTris.Add(baseIndex + srcTris[t]);
            }
        }

        /// <summary>
        /// Appends another MeshData with an offset and Z-axis roll rotation matching Unity's Quaternion.Euler(0, 0, rollDegrees).
        /// (e.g. +90 deg lays a vertical PCIe GPU card flat with its cooling shroud facing +Y up!)
        /// </summary>
        public void AppendRotatedZ(MeshData source, Vec3 offset, float rollDegrees)
        {
            int baseIndex = Vertices.Count;
            float rad = rollDegrees * (float)(Math.PI / 180.0);
            float c = (float)Math.Cos(rad);
            float s = (float)Math.Sin(rad);

            for (int i = 0; i < source.Vertices.Count; i++)
            {
                Vec3 v = source.Vertices[i];
                Vec3 n = source.Normals[i];
                Vec3 rv = new Vec3(v.X * c - v.Y * s, v.X * s + v.Y * c, v.Z);
                Vec3 rn = new Vec3(n.X * c - n.Y * s, n.X * s + n.Y * c, n.Z);
                Vertices.Add(rv + offset);
                Normals.Add(rn.Normalized);
                Uvs.Add(source.Uvs[i]);
            }

            for (int r = 0; r < source._roleOrder.Count; r++)
            {
                MaterialRole role = source._roleOrder[r];
                var srcTris = source._submeshes[role];
                var dstTris = GetOrCreateSubmesh(role);
                for (int t = 0; t < srcTris.Count; t++)
                    dstTris.Add(baseIndex + srcTris[t]);
            }
        }

        public Bounds3 ComputeBounds()
        {
            if (Vertices.Count == 0)
                return new Bounds3(Vec3.Zero, Vec3.Zero);

            Vec3 min = Vertices[0];
            Vec3 max = Vertices[0];
            for (int i = 1; i < Vertices.Count; i++)
            {
                min = Vec3.Min(min, Vertices[i]);
                max = Vec3.Max(max, Vertices[i]);
            }
            return new Bounds3(min, max);
        }

        /// <summary>
        /// Returns true for MaterialRoles that act as power-driven dynamic emissive indicators (LEDs).
        /// </summary>
        public static bool IsDynamicEmissive(MaterialRole role) =>
            role == MaterialRole.LedGreen ||
            role == MaterialRole.LedAmber ||
            role == MaterialRole.LedRed ||
            role == MaterialRole.LedCyan;

        /// <summary>
        /// Extracts a new compacted MeshData containing only submeshes matching the predicate.
        /// Lets models author one unified Build() method while Unity splits static chassis vs dynamic LEDs automatically!
        /// </summary>
        public MeshData FilterByRoles(string newName, Func<MaterialRole, bool> predicate)
        {
            var result = new MeshData(newName);
            var remap = new Dictionary<int, int>();

            for (int r = 0; r < _roleOrder.Count; r++)
            {
                MaterialRole role = _roleOrder[r];
                if (!predicate(role)) continue;

                var srcTris = _submeshes[role];
                if (srcTris.Count == 0) continue;

                var dstTris = result.GetOrCreateSubmesh(role);
                for (int t = 0; t < srcTris.Count; t++)
                {
                    int srcIdx = srcTris[t];
                    if (!remap.TryGetValue(srcIdx, out int dstIdx))
                    {
                        dstIdx = result.AddVertex(Vertices[srcIdx], Normals[srcIdx], Uvs[srcIdx]);
                        remap[srcIdx] = dstIdx;
                    }
                    dstTris.Add(dstIdx);
                }
            }

            return result;
        }

        /// <summary>
        /// Audits every vertex and triangle for NaNs, zero normals, and inverted triangle winding.
        /// </summary>
        public bool Validate(out string report)
        {
            int nanVerts = 0;
            int badNormals = 0;
            int flippedTris = 0;
            int degenerateTris = 0;

            for (int i = 0; i < Vertices.Count; i++)
            {
                Vec3 v = Vertices[i];
                if (float.IsNaN(v.X) || float.IsNaN(v.Y) || float.IsNaN(v.Z) ||
                    float.IsInfinity(v.X) || float.IsInfinity(v.Y) || float.IsInfinity(v.Z))
                    nanVerts++;

                Vec3 n = Normals[i];
                if (float.IsNaN(n.X) || n.SqrLength < 0.5f)
                    badNormals++;
            }

            for (int r = 0; r < _roleOrder.Count; r++)
            {
                var tris = _submeshes[_roleOrder[r]];
                for (int t = 0; t < tris.Count; t += 3)
                {
                    Vec3 a = Vertices[tris[t]];
                    Vec3 b = Vertices[tris[t + 1]];
                    Vec3 c = Vertices[tris[t + 2]];
                    Vec3 geo = Vec3.Cross(b - a, c - a);
                    if (geo.SqrLength < 1e-14f)
                    {
                        degenerateTris++;
                        continue;
                    }
                    Vec3 avgN = Normals[tris[t]] + Normals[tris[t + 1]] + Normals[tris[t + 2]];
                    if (Vec3.Dot(geo, avgN) < 0f)
                        flippedTris++;
                }
            }

            Bounds3 bounds = ComputeBounds();
            var sb = new StringBuilder();
            sb.Append($"{Name}: {Vertices.Count} verts, {TotalTriangleCount} tris, {_roleOrder.Count} mats, ");
            sb.Append($"size={bounds.Size.X:F3}x{bounds.Size.Y:F3}x{bounds.Size.Z:F3}m");
            if (nanVerts > 0 || badNormals > 0 || flippedTris > 0)
            {
                sb.Append($" [FAIL: nan={nanVerts}, badN={badNormals}, flipped={flippedTris}, degen={degenerateTris}]");
                report = sb.ToString();
                return false;
            }
            if (degenerateTris > 0)
                sb.Append($" (degen={degenerateTris})");

            report = sb.ToString();
            return true;
        }
    }
}
