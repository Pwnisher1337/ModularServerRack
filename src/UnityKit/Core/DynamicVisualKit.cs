using System;
using System.Collections.Generic;
using Assets.Scripts.Objects;
using Assets.Scripts.UI;
using ProcMeshKit;
using UnityEngine;
using UnityEngine.Rendering;

namespace ModularServerRack
{
    /// <summary>
    /// Reusable Stationeers Dynamic Visuals Kit:
    ///   - Power-responsive LED groups (auto-split from ProcMeshKit Led* roles -> dark glass when OFF, glowing when ON)
    ///   - Short-range interior task lighting (Workbench light hood & optional rack interior lighting)
    ///   - Full-assembly merged Blueprint holograms (includes cloned vanilla switches & cropped cable lugs!)
    /// </summary>
    public static class DynamicVisualKit
    {
        /// <summary>
        /// Attaches a subtle short-range point task light (e.g., under the Workbench light visor).
        /// Headless-safe and shadow-free for zero FPS overhead.
        /// </summary>
        public static Light AttachWorkLight(
            Transform parent,
            int layer,
            string name,
            Vector3 localPosition,
            Color color,
            float intensity = 0.90f,
            float range = 1.45f)
        {
            if (VanillaKitbash.IsHeadless || parent == null) return null;

            var go = new GameObject(name);
            go.transform.SetParent(parent, worldPositionStays: false);
            go.transform.localPosition = localPosition;
            go.layer = layer;

            var light = go.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = color;
            light.intensity = intensity;
            light.range = range;
            light.shadows = LightShadows.None;
            light.renderMode = LightRenderMode.Auto;
            return light;
        }

        /// <summary>
        /// Builds a 1:1 Blueprint hologram by merging ALL active visible MeshFilters on sourcePrefab
        /// (procedural chassis + cloned vanilla SwitchOnOff + cropped vanilla Power/Data lugs + LEDs),
        /// automatically skipping TextMesh renderers and inactive BuildState skeleton children.
        /// </summary>
        public static GameObject BuildMergedBlueprint(
            string name,
            GameObject sourcePrefab,
            Bounds fallbackBounds,
            Mesh fallbackMesh,
            Transform containerParent,
            string skipChildPrefix = "BuildState00")
        {
            Mesh merged = TryMergeVisibleMeshes(name + "_BlueprintMesh", sourcePrefab, skipChildPrefix) ?? fallbackMesh;
            Bounds bounds = merged != null && merged.vertexCount > 0 ? merged.bounds : fallbackBounds;
            return UnityMeshBridge.CreateBlueprint(name, bounds, merged, containerParent);
        }

        private static Mesh TryMergeVisibleMeshes(string meshName, GameObject root, string skipChildPrefix)
        {
            if (VanillaKitbash.IsHeadless || root == null) return null;

            try
            {
                var outVerts = new List<Vector3>(4096);
                var outNorms = new List<Vector3>(4096);
                var outTris = new List<int>(8192);

                MeshFilter[] filters = root.GetComponentsInChildren<MeshFilter>(includeInactive: true);
                for (int i = 0; i < filters.Length; i++)
                {
                    MeshFilter mf = filters[i];
                    if (mf == null || mf.sharedMesh == null) continue;
                    if (mf.GetComponent<TextMesh>() != null) continue;

                    MeshRenderer mr = mf.GetComponent<MeshRenderer>();
                    if (mr == null || !mr.enabled) continue;
                    if (mr.shadowCastingMode == ShadowCastingMode.ShadowsOnly) continue;
                    if (IsUnderPrefix(mf.transform, root.transform, skipChildPrefix)) continue;

                    if (!VanillaKitbash.TryReadFullMesh(mf.sharedMesh, out Vector3[] verts, out Vector3[] norms, out _, out int[][] subTris))
                        continue;

                    Matrix4x4 rel = root.transform.worldToLocalMatrix * mf.transform.localToWorldMatrix;
                    bool flip = rel.determinant < 0f;
                    bool hasNorms = norms != null && norms.Length == verts.Length;
                    int baseIdx = outVerts.Count;

                    for (int v = 0; v < verts.Length; v++)
                    {
                        outVerts.Add(rel.MultiplyPoint3x4(verts[v]));
                        Vector3 n = hasNorms ? rel.MultiplyVector(norms[v]) : Vector3.up;
                        outNorms.Add(n.sqrMagnitude > 1e-8f ? n.normalized : Vector3.up);
                    }

                    for (int s = 0; s < subTris.Length; s++)
                    {
                        int[] tris = subTris[s];
                        if (tris == null) continue;
                        for (int t = 0; t + 2 < tris.Length; t += 3)
                        {
                            outTris.Add(baseIdx + tris[t]);
                            outTris.Add(baseIdx + (flip ? tris[t + 2] : tris[t + 1]));
                            outTris.Add(baseIdx + (flip ? tris[t + 1] : tris[t + 2]));
                        }
                    }
                }

                if (outVerts.Count == 0 || outTris.Count == 0)
                    return null;

                var merged = new Mesh
                {
                    name = meshName,
                    indexFormat = outVerts.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16,
                    hideFlags = HideFlags.HideAndDontSave
                };
                merged.SetVertices(outVerts);
                merged.SetNormals(outNorms);
                merged.SetTriangles(outTris, 0, calculateBounds: false);
                merged.RecalculateBounds();
                return merged;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[ModularServerRack] Merged blueprint build fallback for {meshName}: {ex.Message}");
                return null;
            }
        }

        private static bool IsUnderPrefix(Transform t, Transform root, string prefix)
        {
            if (string.IsNullOrEmpty(prefix)) return false;
            Transform cur = t;
            while (cur != null && cur != root)
            {
                if (cur.name.StartsWith(prefix, StringComparison.Ordinal))
                    return true;
                cur = cur.parent;
            }
            return false;
        }
    }

    /// <summary>
    /// Controls an auto-split LED submesh renderer, toggling either all channels at once (SetLit)
    /// or individual MaterialRole indicator channels independently (SetRoleLit — e.g. Busy/Thermal/Error).
    /// </summary>
    public sealed class MsrDynamicLedGroup : MonoBehaviour
    {
        public MeshRenderer TargetRenderer;
        public bool UsesSingleSubmeshAtlas;
        public int PresentChannelMask;
        public MaterialRole[] Roles;
        public Material[] LitMaterials;
        public Material[] UnlitMaterials;

        private bool[] _channelStates;
        private Material[] _workingMaterials;
        private int _lastAppliedMask = -1;

        private void Awake()
        {
            if (TargetRenderer == null)
                TargetRenderer = GetComponent<MeshRenderer>();
        }

        private void ApplyAtlasMask(int mask)
        {
            if (TargetRenderer == null)
                TargetRenderer = GetComponent<MeshRenderer>();
            if (TargetRenderer == null) return;

            mask &= 0x0F;
            if (PresentChannelMask != 0)
                mask &= PresentChannelMask;
            if (mask == _lastAppliedMask) return;
            _lastAppliedMask = mask;

            Material m = VanillaKitbash.GetLedMaskMaterial(mask);
            if (m != null)
                TargetRenderer.sharedMaterial = m;
        }

        private bool EnsureBuffers()
        {
            if (TargetRenderer == null)
                TargetRenderer = GetComponent<MeshRenderer>();
            if (TargetRenderer == null || LitMaterials == null || LitMaterials.Length == 0)
                return false;

            int count = LitMaterials.Length;
            if (_channelStates == null || _channelStates.Length != count)
                _channelStates = new bool[count];
            if (_workingMaterials == null || _workingMaterials.Length != count)
                _workingMaterials = new Material[count];
            return true;
        }

        public void SetLit(bool lit)
        {
            if (UsesSingleSubmeshAtlas)
            {
                ApplyAtlasMask(lit ? (PresentChannelMask != 0 ? PresentChannelMask : 0x0F) : 0);
                return;
            }
            if (!EnsureBuffers()) return;
            int mask = lit ? 0x0F : 0;
            if (mask == _lastAppliedMask) return;
            _lastAppliedMask = mask;

            for (int i = 0; i < _channelStates.Length; i++)
            {
                _channelStates[i] = lit;
                _workingMaterials[i] = lit
                    ? LitMaterials[i]
                    : (UnlitMaterials != null && i < UnlitMaterials.Length ? UnlitMaterials[i] : LitMaterials[i]);
            }
            TargetRenderer.sharedMaterials = _workingMaterials;
        }

        /// <summary>
        /// Zero-allocation atomic 4-channel LED update (Green / Cyan / Amber / Red).
        /// In atlas mode, swaps a single shared GPU-instanced material (1 submesh, zero array writes).
        /// </summary>
        public void SetChannels(bool green, bool cyan, bool amber, bool red)
        {
            int mask = (green ? 1 : 0) | (cyan ? 2 : 0) | (amber ? 4 : 0) | (red ? 8 : 0);
            if (UsesSingleSubmeshAtlas)
            {
                ApplyAtlasMask(mask);
                return;
            }
            if (!EnsureBuffers() || Roles == null) return;
            if (mask == _lastAppliedMask) return;
            _lastAppliedMask = mask;

            for (int i = 0; i < Roles.Length && i < _channelStates.Length; i++)
            {
                bool lit;
                switch (Roles[i])
                {
                    case MaterialRole.LedGreen: lit = green; break;
                    case MaterialRole.LedCyan:  lit = cyan;  break;
                    case MaterialRole.LedAmber: lit = amber; break;
                    case MaterialRole.LedRed:   lit = red;   break;
                    default:                    lit = green || cyan || amber || red; break;
                }
                _channelStates[i] = lit;
                _workingMaterials[i] = lit
                    ? LitMaterials[i]
                    : (UnlitMaterials != null && i < UnlitMaterials.Length ? UnlitMaterials[i] : LitMaterials[i]);
            }
            TargetRenderer.sharedMaterials = _workingMaterials;
        }

        public void SetRoleLit(MaterialRole role, bool lit)
        {
            if (UsesSingleSubmeshAtlas)
            {
                int chIdx = VanillaKitbash.GetLedChannelIndex(role);
                if (chIdx < 0) return;
                int cur = _lastAppliedMask < 0 ? 0 : _lastAppliedMask;
                int next = lit ? (cur | (1 << chIdx)) : (cur & ~(1 << chIdx));
                ApplyAtlasMask(next);
                return;
            }
            if (!EnsureBuffers() || Roles == null) return;
            _lastAppliedMask = -1;

            bool changed = false;
            for (int i = 0; i < Roles.Length && i < _channelStates.Length; i++)
            {
                if (Roles[i] == role && _channelStates[i] != lit)
                {
                    _channelStates[i] = lit;
                    changed = true;
                }
                _workingMaterials[i] = _channelStates[i]
                    ? LitMaterials[i]
                    : (UnlitMaterials != null && i < UnlitMaterials.Length ? UnlitMaterials[i] : LitMaterials[i]);
            }
            if (changed)
                TargetRenderer.sharedMaterials = _workingMaterials;
        }
    }

    /// <summary>
    /// Client-side Enterprise UID ("Locate") Beacon controller.
    /// Blinks ONLY the targeted Rack and/or Server LEDs at 2.5 Hz so players can physically find
    /// a specific blade across a large datacenter — zero per-frame cost when idle, auto-stops after
    /// 90 seconds or immediately when the located server is removed from its rack.
    /// </summary>
    public static class MsrLocateBeacon
    {
        public const float DefaultDurationSeconds = 90f;

        public static long TargetRackRefId { get; private set; }
        public static long TargetUnitRefId { get; private set; }
        public static string TargetLabel { get; private set; } = string.Empty;
        public static float ExpireTime { get; private set; }

        public static bool IsActive
        {
            get
            {
                if (TargetRackRefId == 0L) return false;
                if (UI.MsrUiRuntime.UnscaledTime >= ExpireTime)
                {
                    Stop();
                    return false;
                }
                return true;
            }
        }

        public static float RemainingSeconds => IsActive ? Mathf.Max(0f, ExpireTime - UI.MsrUiRuntime.UnscaledTime) : 0f;

        // Crisp 2.5 Hz UID pulse (200 ms ON / 200 ms OFF)
        public static bool IsBlinkPhaseOn => ((int)(UI.MsrUiRuntime.UnscaledTime * 5f) & 1) == 0;

        public static bool IsTargetRack(long rackRefId) => rackRefId != 0L && IsActive && TargetRackRefId == rackRefId;
        public static bool IsTargetUnit(long unitRefId) => unitRefId != 0L && IsActive && TargetUnitRefId == unitRefId;

        public static void StartLocateRack(long rackRefId, string rackName)
        {
            if (rackRefId == 0L) return;
            TargetRackRefId = rackRefId;
            TargetUnitRefId = 0L;
            TargetLabel = string.IsNullOrWhiteSpace(rackName) ? "12U Server Rack" : rackName;
            ExpireTime = UI.MsrUiRuntime.UnscaledTime + DefaultDurationSeconds;
        }

        public static void StartLocateUnit(long rackRefId, long unitRefId, string label)
        {
            if (rackRefId == 0L || unitRefId == 0L) return;
            TargetRackRefId = rackRefId;
            TargetUnitRefId = unitRefId;
            TargetLabel = string.IsNullOrWhiteSpace(label) ? "Server" : label;
            ExpireTime = UI.MsrUiRuntime.UnscaledTime + DefaultDurationSeconds;
        }

        public static void Stop()
        {
            TargetRackRefId = 0L;
            TargetUnitRefId = 0L;
            TargetLabel = string.Empty;
            ExpireTime = 0f;
        }

        public static void ClearIfUnitRemoved(long unitRefId)
        {
            if (unitRefId != 0L && TargetUnitRefId == unitRefId)
                Stop();
        }

        public static void ClearIfRackRemoved(long rackRefId)
        {
            if (rackRefId != 0L && TargetRackRefId == rackRefId)
                Stop();
        }
    }
}
