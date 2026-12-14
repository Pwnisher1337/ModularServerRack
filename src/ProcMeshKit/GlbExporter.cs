using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace ProcMeshKit
{
    /// <summary>
    /// Zero-dependency binary glTF 2.0 (.glb) exporter.
    /// Converts Unity left-handed (+X right, +Y up, +Z front) to glTF right-handed
    /// by negating Z on positions/normals and flipping triangle winding so models open
    /// cleanly facing the viewer in Windows 3D Viewer, Blender, and web viewers.
    /// </summary>
    public static class GlbExporter
    {
        public static void Export(MeshData mesh, string outputPath)
        {
            string dir = Path.GetDirectoryName(outputPath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            using var binStream = new MemoryStream();
            using var binWriter = new BinaryWriter(binStream);

            var bufferViews = new List<string>();
            var accessors = new List<string>();
            var materials = new List<string>();
            var primitives = new List<string>();

            var ic = CultureInfo.InvariantCulture;

            int AddBufferView(byte[] data, int target)
            {
                // 4-byte align
                while (binStream.Length % 4 != 0) binWriter.Write((byte)0);
                int byteOffset = (int)binStream.Length;
                binWriter.Write(data);
                int byteLength = data.Length;
                while (binStream.Length % 4 != 0) binWriter.Write((byte)0);

                int idx = bufferViews.Count;
                bufferViews.Add($"{{\"buffer\":0,\"byteOffset\":{byteOffset},\"byteLength\":{byteLength},\"target\":{target}}}");
                return idx;
            }

            // Write shared vertex attributes (POSITION, NORMAL, TEXCOORD_0)
            int vCount = mesh.Vertices.Count;
            byte[] posBytes = new byte[vCount * 12];
            byte[] normBytes = new byte[vCount * 12];
            byte[] uvBytes = new byte[vCount * 8];

            float minX = float.MaxValue, minY = float.MaxValue, minZ = float.MaxValue;
            float maxX = float.MinValue, maxY = float.MinValue, maxZ = float.MinValue;

            for (int i = 0; i < vCount; i++)
            {
                Vec3 p = mesh.Vertices[i];
                Vec3 n = mesh.Normals[i];
                Vec2 uv = mesh.Uvs[i];

                // Unity LH -> glTF RH: negate Z
                float gx = p.X;
                float gy = p.Y;
                float gz = -p.Z;

                if (gx < minX) minX = gx; if (gx > maxX) maxX = gx;
                if (gy < minY) minY = gy; if (gy > maxY) maxY = gy;
                if (gz < minZ) minZ = gz; if (gz > maxZ) maxZ = gz;

                Buffer.BlockCopy(BitConverter.GetBytes(gx), 0, posBytes, i * 12 + 0, 4);
                Buffer.BlockCopy(BitConverter.GetBytes(gy), 0, posBytes, i * 12 + 4, 4);
                Buffer.BlockCopy(BitConverter.GetBytes(gz), 0, posBytes, i * 12 + 8, 4);

                Buffer.BlockCopy(BitConverter.GetBytes(n.X), 0, normBytes, i * 12 + 0, 4);
                Buffer.BlockCopy(BitConverter.GetBytes(n.Y), 0, normBytes, i * 12 + 4, 4);
                Buffer.BlockCopy(BitConverter.GetBytes(-n.Z), 0, normBytes, i * 12 + 8, 4);

                Buffer.BlockCopy(BitConverter.GetBytes(uv.X), 0, uvBytes, i * 8 + 0, 4);
                Buffer.BlockCopy(BitConverter.GetBytes(uv.Y), 0, uvBytes, i * 8 + 4, 4);
            }

            if (vCount == 0)
            {
                minX = minY = minZ = maxX = maxY = maxZ = 0f;
            }

            int posBv = AddBufferView(posBytes, 34962);  // ARRAY_BUFFER
            int normBv = AddBufferView(normBytes, 34962);
            int uvBv = AddBufferView(uvBytes, 34962);

            int posAcc = accessors.Count;
            accessors.Add(string.Format(ic,
                "{{\"bufferView\":{0},\"componentType\":5126,\"count\":{1},\"type\":\"VEC3\",\"min\":[{2:R},{3:R},{4:R}],\"max\":[{5:R},{6:R},{7:R}]}}",
                posBv, vCount, minX, minY, minZ, maxX, maxY, maxZ));

            int normAcc = accessors.Count;
            accessors.Add(string.Format(ic,
                "{{\"bufferView\":{0},\"componentType\":5126,\"count\":{1},\"type\":\"VEC3\"}}",
                normBv, vCount));

            int uvAcc = accessors.Count;
            accessors.Add(string.Format(ic,
                "{{\"bufferView\":{0},\"componentType\":5126,\"count\":{1},\"type\":\"VEC2\"}}",
                uvBv, vCount));

            // Per-material submesh index buffers & glTF PBR materials
            for (int m = 0; m < mesh.MaterialRoles.Count; m++)
            {
                MaterialRole role = mesh.MaterialRoles[m];
                var tris = mesh.GetTriangles(role);
                if (tris.Count == 0) continue;

                MaterialAppearance app = MaterialAppearance.GetDefault(role);
                int matIndex = materials.Count;

                string alphaPart = app.Transparent ? ",\"alphaMode\":\"BLEND\"" : "";
                string emissivePart = (app.Emissive.R > 0.001f || app.Emissive.G > 0.001f || app.Emissive.B > 0.001f)
                    ? string.Format(ic, ",\"emissiveFactor\":[{0:F4},{1:F4},{2:F4}]", app.Emissive.R, app.Emissive.G, app.Emissive.B)
                    : "";

                materials.Add(string.Format(ic,
                    "{{\"name\":\"{0}\",\"pbrMetallicRoughness\":{{\"baseColorFactor\":[{1:F4},{2:F4},{3:F4},{4:F4}],\"metallicFactor\":{5:F4},\"roughnessFactor\":{6:F4}}}{7}{8}}}",
                    EscapeJson(app.Name),
                    app.BaseColor.R, app.BaseColor.G, app.BaseColor.B, app.BaseColor.A,
                    app.Metallic, app.Roughness, emissivePart, alphaPart));

                // Flip winding (i0, i2, i1) to match negated-Z right-handed space
                byte[] idxBytes = new byte[tris.Count * 4];
                for (int t = 0; t < tris.Count; t += 3)
                {
                    uint i0 = (uint)tris[t];
                    uint i1 = (uint)tris[t + 2];
                    uint i2 = (uint)tris[t + 1];
                    Buffer.BlockCopy(BitConverter.GetBytes(i0), 0, idxBytes, (t + 0) * 4, 4);
                    Buffer.BlockCopy(BitConverter.GetBytes(i1), 0, idxBytes, (t + 1) * 4, 4);
                    Buffer.BlockCopy(BitConverter.GetBytes(i2), 0, idxBytes, (t + 2) * 4, 4);
                }

                int idxBv = AddBufferView(idxBytes, 34963); // ELEMENT_ARRAY_BUFFER
                int idxAcc = accessors.Count;
                accessors.Add(string.Format(ic,
                    "{{\"bufferView\":{0},\"componentType\":5125,\"count\":{1},\"type\":\"SCALAR\"}}",
                    idxBv, tris.Count));

                primitives.Add(string.Format(ic,
                    "{{\"attributes\":{{\"POSITION\":{0},\"NORMAL\":{1},\"TEXCOORD_0\":{2}}},\"indices\":{3},\"material\":{4}}}",
                    posAcc, normAcc, uvAcc, idxAcc, matIndex));
            }

            byte[] binChunk = binStream.ToArray();

            var json = new StringBuilder();
            json.Append("{");
            json.Append("\"asset\":{\"version\":\"2.0\",\"generator\":\"ModularServerRack ProcMeshKit\"},");
            json.Append("\"scene\":0,\"scenes\":[{\"nodes\":[0]}],");
            json.AppendFormat("\"nodes\":[{{\"mesh\":0,\"name\":\"{0}\"}}],", EscapeJson(mesh.Name));
            json.AppendFormat("\"meshes\":[{{\"name\":\"{0}\",\"primitives\":[{1}]}}],", EscapeJson(mesh.Name), string.Join(",", primitives));
            json.AppendFormat("\"materials\":[{0}],", string.Join(",", materials));
            json.AppendFormat("\"buffers\":[{{\"byteLength\":{0}}}],", binChunk.Length);
            json.AppendFormat("\"bufferViews\":[{0}],", string.Join(",", bufferViews));
            json.AppendFormat("\"accessors\":[{0}]", string.Join(",", accessors));
            json.Append("}");

            byte[] jsonRaw = Encoding.UTF8.GetBytes(json.ToString());
            int jsonPad = (4 - (jsonRaw.Length % 4)) % 4;
            int jsonChunkLen = jsonRaw.Length + jsonPad;
            int totalLength = 12 + 8 + jsonChunkLen + 8 + binChunk.Length;

            using var fs = new FileStream(outputPath, FileMode.Create, FileAccess.Write);
            using var w = new BinaryWriter(fs);

            // GLB Header
            w.Write(0x46546C67u); // "glTF"
            w.Write(2u);          // version 2
            w.Write((uint)totalLength);

            // JSON chunk
            w.Write((uint)jsonChunkLen);
            w.Write(0x4E4F534Au); // "JSON"
            w.Write(jsonRaw);
            for (int i = 0; i < jsonPad; i++) w.Write((byte)0x20); // space padding

            // BIN chunk
            w.Write((uint)binChunk.Length);
            w.Write(0x004E4942u); // "BIN\0"
            w.Write(binChunk);
        }

        private static string EscapeJson(string s) =>
            (s ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"");
    }
}
