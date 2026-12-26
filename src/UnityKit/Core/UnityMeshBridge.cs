using System;
using System.Collections.Generic;
using System.Reflection;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects;
using Assets.Scripts.UI;
using ProcMeshKit;
using Rendering;
using UnityEngine;
using UnityEngine.Rendering;

namespace ModularServerRack
{
    /// <summary>
    /// Converts pure-C# ProcMeshKit.MeshData into live Unity Mesh, MeshRenderer, Blueprint/Wireframe,
    /// Stationeers BuildState, and SmallGrid OpenEnds cable ports.
    /// </summary>
    public static class UnityMeshBridge
    {
        private readonly struct MeshCacheKey : IEquatable<MeshCacheKey>
        {
            public readonly string Name;
            public readonly int VertCount;
            public readonly int TriCount;
            public readonly int RoleCount;
            public readonly int Ox;
            public readonly int Oy;
            public readonly int Oz;
            public readonly bool IsLed;

            public MeshCacheKey(MeshData data, Vector3 offset, bool isLed)
            {
                Name = data.Name ?? string.Empty;
                VertCount = data.Vertices.Count;
                TriCount = data.TotalTriangleCount;
                RoleCount = data.MaterialRoles.Count;
                Ox = Mathf.RoundToInt(offset.x * 10000f);
                Oy = Mathf.RoundToInt(offset.y * 10000f);
                Oz = Mathf.RoundToInt(offset.z * 10000f);
                IsLed = isLed;
            }

            public bool Equals(MeshCacheKey other) =>
                VertCount == other.VertCount && TriCount == other.TriCount && RoleCount == other.RoleCount &&
                Ox == other.Ox && Oy == other.Oy && Oz == other.Oz && IsLed == other.IsLed &&
                string.Equals(Name, other.Name, StringComparison.Ordinal);

            public override bool Equals(object obj) => obj is MeshCacheKey o && Equals(o);

            public override int GetHashCode()
            {
                unchecked
                {
                    int h = StringComparer.Ordinal.GetHashCode(Name);
                    h = (h * 397) ^ VertCount;
                    h = (h * 397) ^ TriCount;
                    h = (h * 397) ^ RoleCount;
                    h = (h * 397) ^ Ox;
                    h = (h * 397) ^ Oy;
                    h = (h * 397) ^ Oz;
                    h = (h * 397) ^ (IsLed ? 1 : 0);
                    return h;
                }
            }
        }

        private static readonly FieldInfo BuildStateInitialDrawDataField =
            typeof(BuildState).GetField("initialDrawData", BindingFlags.Instance | BindingFlags.NonPublic);

        private static Dictionary<MeshCacheKey, (Mesh mesh, Material[] mats)> _bodyMeshCache;
        private static Dictionary<MeshCacheKey, (Mesh mesh, int mask)> _ledMeshCache;
        public static int SharedMeshCacheHits { get; private set; }

        public static void BeginMeshRegistrationCache()
        {
            _bodyMeshCache = new Dictionary<MeshCacheKey, (Mesh, Material[])>(64);
            _ledMeshCache = new Dictionary<MeshCacheKey, (Mesh, int)>(32);
            SharedMeshCacheHits = 0;
        }

        public static void EndMeshRegistrationCache()
        {
            _bodyMeshCache = null;
            _ledMeshCache = null;
        }

        private static bool NeedsTangents(Material[] mats)
        {
            if (mats == null) return false;
            for (int i = 0; i < mats.Length; i++)
            {
                Material m = mats[i];
                if (m == null) continue;
                if (m.HasProperty("_BumpMap") && m.GetTexture("_BumpMap") != null)
                    return true;
            }
            return false;
        }

        public static Vector3 ToUnity(Vec3 v) => new Vector3(v.X, v.Y, v.Z);
        public static Bounds ToUnityBounds(Bounds3 b, Vector3 offset) => new Bounds(ToUnity(b.Center) + offset, ToUnity(b.Size));

        public static Mesh BuildUnityMesh(MeshData data, Vector3 vertexOffset, out Material[] submeshMaterials)
        {
            if (_bodyMeshCache != null)
            {
                var key = new MeshCacheKey(data, vertexOffset, isLed: false);
                if (_bodyMeshCache.TryGetValue(key, out var cached))
                {
                    SharedMeshCacheHits++;
                    submeshMaterials = cached.mats;
                    return cached.mesh;
                }
            }
            int srcVertCount = data.Vertices.Count;
            var verts = new List<Vector3>(srcVertCount);
            var norms = new List<Vector3>(srcVertCount);
            var uvs = new List<Vector2>(srcVertCount);

            for (int i = 0; i < srcVertCount; i++)
            {
                verts.Add(ToUnity(data.Vertices[i]) + vertexOffset);
                norms.Add(ToUnity(data.Normals[i]));
                uvs.Add(new Vector2(data.Uvs[i].X, data.Uvs[i].Y));
            }

            bool usePalette = !VanillaKitbash.IsHeadless &&
                              VanillaKitbash.PaletteMatteMaterial != null &&
                              VanillaKitbash.PaletteSatinMaterial != null &&
                              VanillaKitbash.PaletteMetalMaterial != null;

            // Track per-vertex UV owner so if any primitive ever shares a vertex index across two roles,
            // it cleanly duplicates the vertex instead of bleeding UVs between submeshes.
            var vertRoleOwner = new List<int>(srcVertCount);
            for (int i = 0; i < srcVertCount; i++) vertRoleOwner.Add(-1);

            int ClaimVertexForRole(int vi, int roleKey, Vector2 newUv)
            {
                int owner = vertRoleOwner[vi];
                if (owner == -1 || owner == roleKey)
                {
                    vertRoleOwner[vi] = roleKey;
                    uvs[vi] = newUv;
                    return vi;
                }

                int dup = verts.Count;
                verts.Add(verts[vi]);
                norms.Add(norms[vi]);
                uvs.Add(newUv);
                vertRoleOwner.Add(roleKey);
                return dup;
            }

            // Remap PaintableHull UVs softly inside the vanilla sampled flat-panel UV patch
            // so Spray Can painting stays clean with zero stray vanilla atlas decals.
            Bounds3 b = data.ComputeBounds();
            Vector3 bCenter = ToUnity(b.Center) + vertexOffset;
            Vector3 bSize = ToUnity(b.Size);
            float invExt = 1f / Mathf.Max(0.05f, Mathf.Max(bSize.x, Mathf.Max(bSize.y, bSize.z)) * 0.5f);

            var submeshTris = new List<int[]>(4);
            var submeshMats = new List<Material>(4);
            List<int> matteTris = null;
            List<int> satinTris = null;
            List<int> metalTris = null;

            for (int r = 0; r < data.MaterialRoles.Count; r++)
            {
                MaterialRole role = data.MaterialRoles[r];
                IReadOnlyList<int> src = data.GetTriangles(role);
                if (src == null || src.Count == 0) continue;

                VanillaKitbash.PbrPaletteBucket bucket = usePalette
                    ? VanillaKitbash.GetPaletteBucket(role)
                    : VanillaKitbash.PbrPaletteBucket.None;

                if (bucket != VanillaKitbash.PbrPaletteBucket.None)
                {
                    Vector2 palUv = new Vector2(VanillaKitbash.GetPaletteU(role), 0.5f);
                    List<int> target = bucket == VanillaKitbash.PbrPaletteBucket.Matte
                        ? (matteTris ?? (matteTris = new List<int>(src.Count * 2)))
                        : bucket == VanillaKitbash.PbrPaletteBucket.Satin
                            ? (satinTris ?? (satinTris = new List<int>(src.Count * 2)))
                            : (metalTris ?? (metalTris = new List<int>(src.Count * 2)));

                    int roleKey = (int)role;
                    for (int t = 0; t < src.Count; t++)
                        target.Add(ClaimVertexForRole(src[t], roleKey, palUv));
                }
                else if (role == MaterialRole.PaintableHull)
                {
                    Vector2 uvCenter = VanillaKitbash.PanelUvCenter;
                    Vector2 uvHalf = VanillaKitbash.PanelUvHalfSpan;
                    var arr = new int[src.Count];
                    int roleKey = (int)role;
                    for (int t = 0; t < src.Count; t++)
                    {
                        int vi = src[t];
                        Vector3 rel = (verts[vi] - bCenter) * invExt;
                        Vector3 n = norms[vi];
                        float pu = Mathf.Abs(n.z) > 0.7f ? rel.x : (Mathf.Abs(n.x) > 0.7f ? rel.z : rel.x);
                        float pv = Mathf.Abs(n.y) > 0.7f ? rel.z : rel.y;
                        Vector2 pUv = new Vector2(
                            uvCenter.x + Mathf.Clamp(pu, -1f, 1f) * uvHalf.x,
                            uvCenter.y + Mathf.Clamp(pv, -1f, 1f) * uvHalf.y);
                        arr[t] = ClaimVertexForRole(vi, roleKey, pUv);
                    }
                    submeshTris.Add(arr);
                    submeshMats.Add(VanillaKitbash.Resolve(role));
                }
                else
                {
                    var arr = new int[src.Count];
                    for (int t = 0; t < src.Count; t++) arr[t] = src[t];
                    submeshTris.Add(arr);
                    submeshMats.Add(VanillaKitbash.Resolve(role));
                }
            }

            if (matteTris != null && matteTris.Count > 0)
            {
                submeshTris.Add(matteTris.ToArray());
                submeshMats.Add(VanillaKitbash.PaletteMatteMaterial);
            }
            if (satinTris != null && satinTris.Count > 0)
            {
                submeshTris.Add(satinTris.ToArray());
                submeshMats.Add(VanillaKitbash.PaletteSatinMaterial);
            }
            if (metalTris != null && metalTris.Count > 0)
            {
                submeshTris.Add(metalTris.ToArray());
                submeshMats.Add(VanillaKitbash.PaletteMetalMaterial);
            }

            var mesh = new Mesh
            {
                name = data.Name,
                indexFormat = verts.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16,
                hideFlags = HideFlags.HideAndDontSave
            };

            mesh.SetVertices(verts);
            mesh.SetNormals(norms);
            mesh.SetUVs(0, uvs);

            int subCount = submeshTris.Count;
            mesh.subMeshCount = subCount;
            submeshMaterials = submeshMats.ToArray();

            for (int s = 0; s < subCount; s++)
                mesh.SetTriangles(submeshTris[s], s, calculateBounds: false);

            mesh.RecalculateBounds();
            if (NeedsTangents(submeshMaterials))
                mesh.RecalculateTangents();
            if (_bodyMeshCache != null)
                _bodyMeshCache[new MeshCacheKey(data, vertexOffset, isLed: false)] = (mesh, submeshMaterials);
            return mesh;
        }

        public static MeshRenderer AttachMesh(
            GameObject go,
            MeshData data,
            Vector3 offset,
            out Mesh unityMesh,
            ShadowCastingMode shadowMode = ShadowCastingMode.On)
        {
            unityMesh = BuildUnityMesh(data, offset, out Material[] mats);
            var mf = go.GetComponent<MeshFilter>() ?? go.AddComponent<MeshFilter>();
            var mr = go.GetComponent<MeshRenderer>() ?? go.AddComponent<MeshRenderer>();
            mf.sharedMesh = unityMesh;
            mr.sharedMaterials = mats;
            mr.shadowCastingMode = shadowMode;
            mr.receiveShadows = true;
            mr.lightProbeUsage = LightProbeUsage.BlendProbes;
            mr.reflectionProbeUsage = ReflectionProbeUsage.BlendProbes;
            return mr;
        }

        /// <summary>
        /// Collapses all dynamic LED roles (LedGreen / LedCyan / LedAmber / LedRed) into a single
        /// GPU-instanced submesh whose UV0.x selects the 4-pixel channel in <see cref="VanillaKitbash.GetLedMaskMaterial"/>.
        /// </summary>
        public static Mesh BuildDynamicLedMesh(MeshData ledData, Vector3 vertexOffset, out int presentChannelMask)
        {
            if (_ledMeshCache != null)
            {
                var key = new MeshCacheKey(ledData, vertexOffset, isLed: true);
                if (_ledMeshCache.TryGetValue(key, out var cached))
                {
                    SharedMeshCacheHits++;
                    presentChannelMask = cached.mask;
                    return cached.mesh;
                }
            }
            int srcVertCount = ledData.Vertices.Count;
            var verts = new List<Vector3>(srcVertCount);
            var norms = new List<Vector3>(srcVertCount);
            var uvs = new List<Vector2>(srcVertCount);
            var vertChannelOwner = new List<int>(srcVertCount);

            for (int i = 0; i < srcVertCount; i++)
            {
                verts.Add(ToUnity(ledData.Vertices[i]) + vertexOffset);
                norms.Add(ToUnity(ledData.Normals[i]));
                uvs.Add(new Vector2(ledData.Uvs[i].X, ledData.Uvs[i].Y));
                vertChannelOwner.Add(-1);
            }

            int ClaimVertexForChannel(int vi, int chIdx, Vector2 chUv)
            {
                int owner = vertChannelOwner[vi];
                if (owner == -1 || owner == chIdx)
                {
                    vertChannelOwner[vi] = chIdx;
                    uvs[vi] = chUv;
                    return vi;
                }

                int dup = verts.Count;
                verts.Add(verts[vi]);
                norms.Add(norms[vi]);
                uvs.Add(chUv);
                vertChannelOwner.Add(chIdx);
                return dup;
            }

            var mergedTris = new List<int>(ledData.TotalTriangleCount * 3);
            presentChannelMask = 0;

            for (int r = 0; r < ledData.MaterialRoles.Count; r++)
            {
                MaterialRole role = ledData.MaterialRoles[r];
                IReadOnlyList<int> src = ledData.GetTriangles(role);
                if (src == null || src.Count == 0) continue;

                int chIdx = VanillaKitbash.GetLedChannelIndex(role);
                if (chIdx < 0) chIdx = 0;
                presentChannelMask |= (1 << chIdx);

                Vector2 chUv = new Vector2(VanillaKitbash.GetLedChannelU(chIdx), 0.5f);
                for (int t = 0; t < src.Count; t++)
                    mergedTris.Add(ClaimVertexForChannel(src[t], chIdx, chUv));
            }

            var mesh = new Mesh
            {
                name = ledData.Name,
                indexFormat = verts.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16,
                hideFlags = HideFlags.HideAndDontSave
            };
            mesh.SetVertices(verts);
            mesh.SetNormals(norms);
            mesh.SetUVs(0, uvs);
            mesh.subMeshCount = 1;
            mesh.SetTriangles(mergedTris, 0, calculateBounds: false);
            mesh.RecalculateBounds();
            if (_ledMeshCache != null)
                _ledMeshCache[new MeshCacheKey(ledData, vertexOffset, isLed: true)] = (mesh, presentChannelMask);
            return mesh;
        }

        /// <summary>
        /// Splits a unified ProcMeshKit MeshData automatically into:
        ///   1. Static chassis mesh on `go` (all non-LED roles, with Spray Can paintability preserved)
        ///   2. Power-driven `DynamicLeds` child MeshRenderer + MsrDynamicLedGroup (all Led* roles, collapsed to 1 submesh)
        /// Lets models author one single Build() method while automatically supporting live ON/OFF LED visuals!
        /// </summary>
        public static MeshRenderer AttachModelWithDynamicLeds(
            GameObject go,
            MeshData fullData,
            Vector3 offset,
            out Mesh bodyMesh,
            out MsrDynamicLedGroup ledGroup,
            bool initialLit = false,
            ShadowCastingMode bodyShadowMode = ShadowCastingMode.On)
        {
            MeshData bodyData = fullData.FilterByRoles(fullData.Name, role => !MeshData.IsDynamicEmissive(role));
            MeshData ledData = fullData.FilterByRoles(fullData.Name + "_Leds", MeshData.IsDynamicEmissive);

            MeshRenderer bodyMr = AttachMesh(go, bodyData, offset, out bodyMesh, bodyShadowMode);
            ledGroup = null;

            if (ledData.TotalTriangleCount > 0)
            {
                var ledGo = new GameObject("DynamicLeds");
                ledGo.transform.SetParent(go.transform, worldPositionStays: false);
                ledGo.layer = go.layer;

                var ledMf = ledGo.AddComponent<MeshFilter>();
                var ledMr = ledGo.AddComponent<MeshRenderer>();
                ledMr.shadowCastingMode = ShadowCastingMode.Off;
                ledMr.receiveShadows = false;
                ledMr.lightProbeUsage = LightProbeUsage.Off;
                ledMr.reflectionProbeUsage = ReflectionProbeUsage.Off;

                ledGroup = ledGo.AddComponent<MsrDynamicLedGroup>();
                ledGroup.TargetRenderer = ledMr;

                if (VanillaKitbash.HasLedStateAtlas)
                {
                    Mesh ledMesh = BuildDynamicLedMesh(ledData, offset, out int presentMask);
                    ledMf.sharedMesh = ledMesh;
                    ledGroup.UsesSingleSubmeshAtlas = true;
                    ledGroup.PresentChannelMask = presentMask;
                    int initMask = initialLit ? presentMask : 0;
                    ledMr.sharedMaterial = VanillaKitbash.GetLedMaskMaterial(initMask);
                    ledGroup.SetLit(initialLit);
                }
                else
                {
                    Mesh ledMesh = BuildUnityMesh(ledData, offset, out Material[] litMats);
                    var unlitMats = new Material[ledData.MaterialRoles.Count];
                    for (int i = 0; i < ledData.MaterialRoles.Count; i++)
                        unlitMats[i] = VanillaKitbash.ResolveUnlitLed(ledData.MaterialRoles[i]);

                    ledMf.sharedMesh = ledMesh;
                    ledMr.sharedMaterials = initialLit ? litMats : unlitMats;

                    var roles = new MaterialRole[ledData.MaterialRoles.Count];
                    for (int i = 0; i < roles.Length; i++) roles[i] = ledData.MaterialRoles[i];

                    ledGroup.Roles = roles;
                    ledGroup.LitMaterials = litMats;
                    ledGroup.UnlitMaterials = unlitMats;
                    ledGroup.SetLit(initialLit);
                }
            }

            return bodyMr;
        }

        private static readonly Dictionary<long, Mesh> RackShadowProxyCache = new Dictionary<long, Mesh>(16);

        // 3-bit per-U shadow profile codes packed into a 36-bit long cache key (bits [u*3 .. u*3+2])
        public const int RackShadowSlotEmpty       = 0; // Open bay (light shines through around center backplane spine)
        public const int RackShadowSlotClosed      = 1; // Closed 1U/2U Compute Server (Z = -0.388 .. +0.382)
        public const int RackShadowSlotFrontBay    = 2; // 2U Storage / 1U Network (behind 0.244m front bays: Z = -0.174 .. +0.382)
        public const int RackShadowSlotBladeRear   = 3; // 4U Blade Enclosure (strictly inside rear plenum behind +0.344 midplane: Z = +0.356 .. +0.388)
        public const int RackShadowSlotBlanking    = 4; // 1U Blanking Plate (thin front baffle: Z = -0.415 .. -0.395)

        /// <summary>
        /// Builds a single-submesh, 24-vertex-per-box flat-normal <see cref="Mesh"/> from simple axis-aligned boxes
        /// (12 triangles per box). Proper orthogonal face normals prevent <c>shadowNormalBias</c> self-shadowing.
        /// </summary>
        public static Mesh BuildShadowProxyMesh(string meshName, Bounds[] boxes, Vector3 offset)
        {
            if (VanillaKitbash.IsHeadless || boxes == null || boxes.Length == 0)
                return null;

            int boxCount = boxes.Length;
            var verts = new Vector3[boxCount * 24];
            var norms = new Vector3[boxCount * 24];
            var tris = new int[boxCount * 36];

            for (int b = 0; b < boxCount; b++)
            {
                Vector3 c = boxes[b].center + offset;
                Vector3 e = boxes[b].extents;
                float x0 = c.x - e.x, x1 = c.x + e.x;
                float y0 = c.y - e.y, y1 = c.y + e.y;
                float z0 = c.z - e.z, z1 = c.z + e.z;

                int vi = b * 24;
                int ti = b * 36;

                void AddFace(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, Vector3 n)
                {
                    verts[vi + 0] = p0; norms[vi + 0] = n;
                    verts[vi + 1] = p1; norms[vi + 1] = n;
                    verts[vi + 2] = p2; norms[vi + 2] = n;
                    verts[vi + 3] = p3; norms[vi + 3] = n;
                    tris[ti + 0] = vi + 0; tris[ti + 1] = vi + 1; tris[ti + 2] = vi + 2;
                    tris[ti + 3] = vi + 0; tris[ti + 4] = vi + 2; tris[ti + 5] = vi + 3;
                    vi += 4;
                    ti += 6;
                }

                // Clockwise when viewed from outside in Unity's left-handed coordinate system
                AddFace(new Vector3(x0, y0, z0), new Vector3(x0, y1, z0), new Vector3(x1, y1, z0), new Vector3(x1, y0, z0), Vector3.back);    // -Z
                AddFace(new Vector3(x1, y0, z1), new Vector3(x1, y1, z1), new Vector3(x0, y1, z1), new Vector3(x0, y0, z1), Vector3.forward); // +Z
                AddFace(new Vector3(x0, y0, z1), new Vector3(x0, y1, z1), new Vector3(x0, y1, z0), new Vector3(x0, y0, z0), Vector3.left);    // -X
                AddFace(new Vector3(x1, y0, z0), new Vector3(x1, y1, z0), new Vector3(x1, y1, z1), new Vector3(x1, y0, z1), Vector3.right);   // +X
                AddFace(new Vector3(x0, y1, z0), new Vector3(x0, y1, z1), new Vector3(x1, y1, z1), new Vector3(x1, y1, z0), Vector3.up);      // +Y
                AddFace(new Vector3(x0, y0, z1), new Vector3(x0, y0, z0), new Vector3(x1, y0, z0), new Vector3(x1, y0, z1), Vector3.down);    // -Y
            }

            var proxyMesh = new Mesh
            {
                name = meshName,
                hideFlags = HideFlags.HideAndDontSave
            };
            proxyMesh.vertices = verts;
            proxyMesh.normals = norms;
            proxyMesh.SetTriangles(tris, 0, calculateBounds: false);
            proxyMesh.RecalculateBounds();
            return proxyMesh;
        }

        /// <summary>
        /// Attaches a single-submesh, GPU-instanced <see cref="ShadowCastingMode.ShadowsOnly"/> hull proxy
        /// built from simple axis-aligned boxes (12 triangles per box). Cuts shadow-pass vertex/draw-call load
        /// by >99% under multiple shadow-casting Point Lights while casting the exact outer silhouette shadow.
        /// </summary>
        public static GameObject AttachShadowProxy(
            GameObject parent,
            string meshName,
            Bounds[] boxes,
            Vector3 offset)
        {
            Mesh proxyMesh = BuildShadowProxyMesh(meshName, boxes, offset);
            return AttachShadowProxyMesh(parent, proxyMesh);
        }

        public static GameObject AttachShadowProxyMesh(GameObject parent, Mesh proxyMesh)
        {
            if (VanillaKitbash.IsHeadless || parent == null || proxyMesh == null)
                return null;

            var proxyGo = new GameObject("ShadowProxy");
            proxyGo.transform.SetParent(parent.transform, worldPositionStays: false);
            proxyGo.layer = parent.layer;

            var mf = proxyGo.AddComponent<MeshFilter>();
            mf.sharedMesh = proxyMesh;

            var mr = proxyGo.AddComponent<MeshRenderer>();
            mr.sharedMaterial = VanillaKitbash.Resolve(MaterialRole.DarkMetal);
            mr.shadowCastingMode = ShadowCastingMode.ShadowsOnly;
            mr.receiveShadows = false;
            mr.lightProbeUsage = LightProbeUsage.Off;
            mr.reflectionProbeUsage = ReflectionProbeUsage.Off;
            return proxyGo;
        }

        /// <summary>
        /// Returns a shared, cached GPU-instanced <c>ShadowsOnly</c> mesh for a 12U Server Rack matching its
        /// exact 3-bit-per-U shadow profile key:
        ///   - Empty bays stay open around the 0.23m center backplane spine so lights/flashlights shine through.
        ///   - 4U Blade Enclosures place their shadow block strictly inside their solid rear PSU plenum
        ///     (<c>Z = +0.356 .. +0.388</c>), behind the open blade bays and green midplane PCB (<c>+0.336</c>).
        ///   - 2U Storage &amp; 1U Network units place their block behind their 0.244m front hot-swap bays.
        ///   - Closed Compute servers &amp; Blanking plates block light with zero front/side self-shadowing.
        /// </summary>
        public static Mesh GetOrCreateRackShadowProxyMesh(long slotProfileKey, Vector3 grid2x2Offset)
        {
            if (VanillaKitbash.IsHeadless) return null;

            slotProfileKey &= 0xFFFFFFFFFL; // 12 * 3 = 36 bits

            if (RackShadowProxyCache.TryGetValue(slotProfileKey, out Mesh cached) && cached != null)
                return cached;

            float w = Models.RackSpecs.RackWidth;
            float d = Models.RackSpecs.RackDepth;
            float hw = w * 0.5f;
            float hd = d * 0.5f;
            float colBottom = Models.RackSpecs.BaseDeckTopY;
            float colTop = Models.RackSpecs.RackHeight - Models.RackSpecs.TopCapHeight;
            float colH = colTop - colBottom;
            float colMidY = (colBottom + colTop) * 0.5f;
            float capMidY = Models.RackSpecs.RackHeight - Models.RackSpecs.TopCapHeight * 0.5f;
            float spineZ = Models.RackSpecs.BackplaneFrontZ + 0.026f;

            var boxes = new List<Bounds>(16)
            {
                // 2. Base deck & Top header cap (inset 6mm strictly inside +-0.490 outer armor & chamfers)
                new Bounds(new Vector3(0f, colBottom * 0.5f, 0f), new Vector3(w - 0.012f, colBottom - 0.008f, d - 0.012f)),
                new Bounds(new Vector3(0f, capMidY, 0f), new Vector3(w - 0.012f, Models.RackSpecs.TopCapHeight - 0.012f, d - 0.012f)),

                // 4. Chunky 86mm x 86mm structural corner columns (real posts are 98mm: +-0.392..+-0.490;
                //    6mm inset on all faces prevents self-shadowing while 86mm thickness eliminates rear light bleed!)
                new Bounds(new Vector3(-hw + 0.049f, colMidY, -hd + 0.049f), new Vector3(0.086f, colH + 0.008f, 0.086f)),
                new Bounds(new Vector3( hw - 0.049f, colMidY, -hd + 0.049f), new Vector3(0.086f, colH + 0.008f, 0.086f)),
                new Bounds(new Vector3(-hw + 0.049f, colMidY,  hd - 0.049f), new Vector3(0.086f, colH + 0.008f, 0.086f)),
                new Bounds(new Vector3( hw - 0.049f, colMidY,  hd - 0.049f), new Vector3(0.086f, colH + 0.008f, 0.086f)),

                // 2. Solid 21mm side armor walls (strictly inside real +-0.464..+-0.488 side panels, overlapping
                //    deeply into front/rear corner columns & base/top cap so zero side-panel light bleeds between racks)
                new Bounds(new Vector3(-hw + 0.0145f, colMidY, 0f), new Vector3(0.021f, colH + 0.008f, d - 0.100f)),
                new Bounds(new Vector3( hw - 0.0145f, colMidY, 0f), new Vector3(0.021f, colH + 0.008f, d - 0.100f)),

                // 1. Center rear backplane spine (overlaps base & top cap to seal vertical seams)
                new Bounds(new Vector3(0f, colMidY, spineZ), new Vector3(0.230f, colH + 0.008f, 0.024f))
            };

            const float blockWidth = 0.942f; // +-0.471 (overlaps 6mm into +-0.465 side-wall proxies for watertight seams!)

            int u = 0;
            while (u < Models.RackSpecs.TotalUnits)
            {
                int kind = (int)((slotProfileKey >> (u * 3)) & 7L);
                if (kind == RackShadowSlotEmpty) { u++; continue; }

                int start = u;
                while (u < Models.RackSpecs.TotalUnits && (int)((slotProfileKey >> (u * 3)) & 7L) == kind)
                    u++;
                int end = u - 1;

                // Slight +-4mm vertical overlap (clamped to cabinet cavity) seals horizontal cracks between stacked units
                float y0 = Mathf.Max(colBottom - 0.004f, Models.RackSpecs.RailBottomY + start * Models.RackSpecs.UnitPitch - 0.004f);
                float y1 = Mathf.Min(colTop + 0.004f, Models.RackSpecs.RailBottomY + (end + 1) * Models.RackSpecs.UnitPitch + 0.004f);
                if (y1 <= y0 + 0.01f) continue;

                float z0, z1;
                switch (kind)
                {
                    case RackShadowSlotClosed:    z0 = -0.392f; z1 =  0.392f; break;
                    case RackShadowSlotFrontBay:  z0 = -0.174f; z1 =  0.392f; break;
                    // 66mm solid rear PSU plenum block: stays 10mm behind +0.3335 green midplane PCB (zero front self-shadow)
                    // while staying thick enough to stop rear point-light shadowNormalBias bleed!
                    case RackShadowSlotBladeRear: z0 =  0.344f; z1 =  0.410f; break;
                    case RackShadowSlotBlanking:  z0 = -0.415f; z1 = -0.385f; break;
                    default: continue;
                }

                boxes.Add(new Bounds(
                    new Vector3(0f, (y0 + y1) * 0.5f, (z0 + z1) * 0.5f),
                    new Vector3(blockWidth, y1 - y0, z1 - z0)));
            }

            Mesh mesh = BuildShadowProxyMesh($"ServerRack12U_ShadowProxy_{slotProfileKey:X9}", boxes.ToArray(), grid2x2Offset);
            RackShadowProxyCache[slotProfileKey] = mesh;
            return mesh;
        }

        public static void SetShadowProxyActive(GameObject root, bool active)
        {
            if (root == null) return;
            Transform t = root.transform.Find("ShadowProxy");
            if (t != null && t.gameObject.activeSelf != active)
                t.gameObject.SetActive(active);
        }

        public static BoxCollider AddBoxCollider(GameObject parent, string name, Vector3 center, Vector3 size, bool isTrigger = false)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent.transform, worldPositionStays: false);
            go.layer = parent.layer;
            var box = go.AddComponent<BoxCollider>();
            box.center = center;
            box.size = size;
            box.isTrigger = isTrigger;
            return box;
        }

        public static Connection AddExternalCablePort(
            SmallGrid host,
            string portName,
            Vector3 localPos,
            Vector3 lookDirection,
            float triggerRadius,
            NetworkType networkType,
            ConnectionRole role,
            List<Collider> buildStateColliders)
        {
            var go = new GameObject(portName);
            go.transform.SetParent(host.transform, worldPositionStays: false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = Quaternion.LookRotation(lookDirection.normalized, Vector3.up);
            go.layer = host.gameObject.layer;

            // Match vanilla StructureBatteryLarge SphereCollider (radius 0.12m) for clean hover & cable snapping
            var sphere = go.AddComponent<SphereCollider>();
            sphere.isTrigger = true;
            sphere.center = Vector3.zero;
            sphere.radius = triggerRadius;

            var conn = new Connection(host)
            {
                ConnectionType = networkType,
                ConnectionRole = role,
                Transform = go.transform,
                Collider = sphere
            };

            host.OpenEnds.Add(conn);
            buildStateColliders?.Add(sphere);
            return conn;
        }

        public static GameObject CreateBlueprint(string name, Bounds bounds, Mesh unityMesh, Transform containerParent)
        {
            var bp = new GameObject(name + "_Blueprint");
            bp.transform.SetParent(containerParent, worldPositionStays: false);

            var mf = bp.AddComponent<MeshFilter>();
            mf.sharedMesh = unityMesh;

            var mr = bp.AddComponent<MeshRenderer>();
            mr.sharedMaterial = VanillaKitbash.BlueprintMaterial;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;

            var wire = bp.AddComponent<Wireframe>();
            wire.BlueprintTransform = bp.transform;
            wire.BlueprintMeshFilter = mf;
            wire.BlueprintRenderer = mr;
            wire.BlueprintBounds = bounds;
            wire.WireframeEdges = BuildBoxEdges(bounds);
            return bp;
        }

        public static BuildState CreateSafeBuildState(
            MeshRenderer visualizer,
            List<Collider> colliders,
            Item entryKit,
            Item exitWrench,
            Sprite thumbnail = null)
        {
            var bs = new BuildState
            {
                Thumbnail = thumbnail,
                RenderMode = BuildStateRenderMode.OnMyState,
                Visualizer = visualizer,
                StateMeshes = new List<Mesh>(),
                Colliders = colliders ?? new List<Collider>(),
                LinkedGameObjects = new List<GameObject>(),
                Interactables = new List<Interactable>(),
                ColliderMode = BuildStateColliders.This,
                Tool = new ToolUse
                {
                    ToolEntry = entryKit,
                    EntryQuantity = 1,
                    EntryTime = 0.35f,
                    ToolExit = exitWrench,
                    ExitTime = 0.9f,
                    ExitQuantity = 0
                }
            };

            // Critical: Structure.Awake() iterates initialDrawData.materials.Length even in Standard render mode.
            if (BuildStateInitialDrawDataField != null)
            {
                BuildStateInitialDrawDataField.SetValue(bs, new DrawData
                {
                    mesh = null,
                    materials = Array.Empty<Material>(),
                    shadowMode = ShadowCastingMode.On
                });
            }

            return bs;
        }

        private static List<Edge> BuildBoxEdges(Bounds b)
        {
            // Wireframe.TransformPoint() already adds BlueprintBounds.center to every edge point,
            // so WireframeEdges MUST be centered around Vector3.zero (-extents .. +extents)!
            Vector3 mn = -b.extents;
            Vector3 mx = b.extents;
            Vector3 c000 = new Vector3(mn.x, mn.y, mn.z);
            Vector3 c100 = new Vector3(mx.x, mn.y, mn.z);
            Vector3 c110 = new Vector3(mx.x, mx.y, mn.z);
            Vector3 c010 = new Vector3(mn.x, mx.y, mn.z);
            Vector3 c001 = new Vector3(mn.x, mn.y, mx.z);
            Vector3 c101 = new Vector3(mx.x, mn.y, mx.z);
            Vector3 c111 = new Vector3(mx.x, mx.y, mx.z);
            Vector3 c011 = new Vector3(mn.x, mx.y, mx.z);

            return new List<Edge>(12)
            {
                new Edge { Point1 = c000, Point2 = c100 },
                new Edge { Point1 = c100, Point2 = c110 },
                new Edge { Point1 = c110, Point2 = c010 },
                new Edge { Point1 = c010, Point2 = c000 },
                new Edge { Point1 = c001, Point2 = c101 },
                new Edge { Point1 = c101, Point2 = c111 },
                new Edge { Point1 = c111, Point2 = c011 },
                new Edge { Point1 = c011, Point2 = c001 },
                new Edge { Point1 = c000, Point2 = c001 },
                new Edge { Point1 = c100, Point2 = c101 },
                new Edge { Point1 = c110, Point2 = c111 },
                new Edge { Point1 = c010, Point2 = c011 }
            };
        }
    }
}
