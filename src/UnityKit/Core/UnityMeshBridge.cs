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
        private static readonly FieldInfo BuildStateInitialDrawDataField =
            typeof(BuildState).GetField("initialDrawData", BindingFlags.Instance | BindingFlags.NonPublic);

        public static Vector3 ToUnity(Vec3 v) => new Vector3(v.X, v.Y, v.Z);
        public static Bounds ToUnityBounds(Bounds3 b, Vector3 offset) => new Bounds(ToUnity(b.Center) + offset, ToUnity(b.Size));

        public static Mesh BuildUnityMesh(MeshData data, Vector3 vertexOffset, out Material[] submeshMaterials)
        {
            int vCount = data.Vertices.Count;
            var verts = new Vector3[vCount];
            var norms = new Vector3[vCount];
            var uvs = new Vector2[vCount];

            for (int i = 0; i < vCount; i++)
            {
                verts[i] = ToUnity(data.Vertices[i]) + vertexOffset;
                norms[i] = ToUnity(data.Normals[i]);
                uvs[i] = new Vector2(data.Uvs[i].X, data.Uvs[i].Y);
            }

            // Remap PaintableHull UVs softly inside the vanilla sampled flat-panel UV patch
            // so Spray Can painting stays clean with zero stray vanilla atlas decals.
            Bounds3 b = data.ComputeBounds();
            if (data.MaterialRoles.Count > 0)
            {
                for (int r = 0; r < data.MaterialRoles.Count; r++)
                {
                    if (data.MaterialRoles[r] != MaterialRole.PaintableHull) continue;
                    IReadOnlyList<int> tris = data.GetTriangles(MaterialRole.PaintableHull);
                    Vector2 uvCenter = VanillaKitbash.PanelUvCenter;
                    Vector2 uvHalf = VanillaKitbash.PanelUvHalfSpan;
                    Vector3 bCenter = ToUnity(b.Center) + vertexOffset;
                    Vector3 bSize = ToUnity(b.Size);
                    float invExt = 1f / Mathf.Max(0.05f, Mathf.Max(bSize.x, Mathf.Max(bSize.y, bSize.z)) * 0.5f);

                    for (int t = 0; t < tris.Count; t++)
                    {
                        int vi = tris[t];
                        Vector3 rel = (verts[vi] - bCenter) * invExt;
                        Vector3 n = norms[vi];
                        float pu = Mathf.Abs(n.z) > 0.7f ? rel.x : (Mathf.Abs(n.x) > 0.7f ? rel.z : rel.x);
                        float pv = Mathf.Abs(n.y) > 0.7f ? rel.z : rel.y;
                        uvs[vi] = new Vector2(
                            uvCenter.x + Mathf.Clamp(pu, -1f, 1f) * uvHalf.x,
                            uvCenter.y + Mathf.Clamp(pv, -1f, 1f) * uvHalf.y);
                    }
                }
            }

            var mesh = new Mesh
            {
                name = data.Name,
                indexFormat = vCount > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16,
                hideFlags = HideFlags.HideAndDontSave
            };

            mesh.vertices = verts;
            mesh.normals = norms;
            mesh.uv = uvs;

            int subCount = data.MaterialRoles.Count;
            mesh.subMeshCount = subCount;
            submeshMaterials = new Material[subCount];

            for (int s = 0; s < subCount; s++)
            {
                MaterialRole role = data.MaterialRoles[s];
                IReadOnlyList<int> src = data.GetTriangles(role);
                var arr = new int[src.Count];
                for (int i = 0; i < src.Count; i++) arr[i] = src[i];
                mesh.SetTriangles(arr, s, calculateBounds: false);
                submeshMaterials[s] = VanillaKitbash.Resolve(role);
            }

            mesh.RecalculateBounds();
            mesh.RecalculateTangents();
            return mesh;
        }

        public static MeshRenderer AttachMesh(GameObject go, MeshData data, Vector3 offset, out Mesh unityMesh)
        {
            unityMesh = BuildUnityMesh(data, offset, out Material[] mats);
            var mf = go.GetComponent<MeshFilter>() ?? go.AddComponent<MeshFilter>();
            var mr = go.GetComponent<MeshRenderer>() ?? go.AddComponent<MeshRenderer>();
            mf.sharedMesh = unityMesh;
            mr.sharedMaterials = mats;
            mr.shadowCastingMode = ShadowCastingMode.On;
            mr.receiveShadows = true;
            mr.lightProbeUsage = LightProbeUsage.BlendProbes;
            mr.reflectionProbeUsage = ReflectionProbeUsage.BlendProbes;
            return mr;
        }

        /// <summary>
        /// Splits a unified ProcMeshKit MeshData automatically into:
        ///   1. Static chassis mesh on `go` (all non-LED roles, with Spray Can paintability preserved)
        ///   2. Power-driven `DynamicLeds` child MeshRenderer + MsrDynamicLedGroup (all Led* roles)
        /// Lets models author one single Build() method while automatically supporting live ON/OFF LED visuals!
        /// </summary>
        public static MeshRenderer AttachModelWithDynamicLeds(
            GameObject go,
            MeshData fullData,
            Vector3 offset,
            out Mesh bodyMesh,
            out MsrDynamicLedGroup ledGroup,
            bool initialLit = false)
        {
            MeshData bodyData = fullData.FilterByRoles(fullData.Name, role => !MeshData.IsDynamicEmissive(role));
            MeshData ledData = fullData.FilterByRoles(fullData.Name + "_Leds", MeshData.IsDynamicEmissive);

            MeshRenderer bodyMr = AttachMesh(go, bodyData, offset, out bodyMesh);
            ledGroup = null;

            if (ledData.TotalTriangleCount > 0)
            {
                Mesh ledMesh = BuildUnityMesh(ledData, offset, out Material[] litMats);
                var unlitMats = new Material[ledData.MaterialRoles.Count];
                for (int i = 0; i < ledData.MaterialRoles.Count; i++)
                    unlitMats[i] = VanillaKitbash.ResolveUnlitLed(ledData.MaterialRoles[i]);

                var ledGo = new GameObject("DynamicLeds");
                ledGo.transform.SetParent(go.transform, worldPositionStays: false);
                ledGo.layer = go.layer;

                var ledMf = ledGo.AddComponent<MeshFilter>();
                ledMf.sharedMesh = ledMesh;

                var ledMr = ledGo.AddComponent<MeshRenderer>();
                ledMr.sharedMaterials = initialLit ? litMats : unlitMats;
                ledMr.shadowCastingMode = ShadowCastingMode.Off;
                ledMr.receiveShadows = false;

                var roles = new MaterialRole[ledData.MaterialRoles.Count];
                for (int i = 0; i < roles.Length; i++) roles[i] = ledData.MaterialRoles[i];

                ledGroup = ledGo.AddComponent<MsrDynamicLedGroup>();
                ledGroup.TargetRenderer = ledMr;
                ledGroup.Roles = roles;
                ledGroup.LitMaterials = litMats;
                ledGroup.UnlitMaterials = unlitMats;
                ledGroup.SetLit(initialLit);
            }

            return bodyMr;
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
