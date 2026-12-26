using System;
using Assets.Scripts;
using ImGuiNET;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Renders ModularServerRack's orbital relay satellites inside Stationeers' native Celestial Scanner
    /// (<c>SPUCelestialScanner</c> Sensor Lenses) AR sky overlay whenever the player wears powered
    /// Celestial Scanner glasses. Zero overhead when glasses are off (gated by a single boolean prefix
    /// on <c>OrbitalSimulation.Draw()</c>).
    /// </summary>
    internal static class MsrCelestialScannerOverlay
    {
        private const float MinHorizonElevDeg = 0.5f;
        private const float SkyProjectionDist = 200f;

        private static readonly MsrSatelliteRelayState[] _relays =
            new MsrSatelliteRelayState[MsrSatelliteOrbitalMath.MaxRelayCount];
        private static readonly MsrSatelliteRelayState[] _orbitScratch =
            new MsrSatelliteRelayState[MsrSatelliteOrbitalMath.MaxRelayCount];

        // Per-relay cached text buffers so steady frames allocate 0 B
        private static readonly string[] _cachedTitle = new string[MsrSatelliteOrbitalMath.MaxRelayCount];
        private static readonly string[] _cachedTitleCode = new string[MsrSatelliteOrbitalMath.MaxRelayCount];
        private static readonly int[] _cachedTitleTier = new int[MsrSatelliteOrbitalMath.MaxRelayCount];
        private static readonly int[] _cachedTitleLat = new int[MsrSatelliteOrbitalMath.MaxRelayCount];

        private static readonly string[] _cachedSub = new string[MsrSatelliteOrbitalMath.MaxRelayCount];
        private static readonly int[] _cachedSubAz = new int[MsrSatelliteOrbitalMath.MaxRelayCount];
        private static readonly int[] _cachedSubZen = new int[MsrSatelliteOrbitalMath.MaxRelayCount];
        private static readonly int[] _cachedSubMaskKey = new int[MsrSatelliteOrbitalMath.MaxRelayCount];

        internal static void DrawIfActive()
        {
            if (MsrUiRuntime.IsPreviewMode) return;
            if (GameManager.IsBatchMode || !GameManager.IsRunning) return;
            if (MsrConfig.SatelliteDishMode == MsrSatelliteDishMode.Off) return;

            Camera cam = CameraController.CurrentCamera;
            if (cam == null) return;

            Vector2 disp = ImGui.GetIO().DisplaySize;
            if (disp.x < 100f || disp.y < 100f) return;

            int activeCount = MsrSatelliteDishService.EvaluateVisualRelaysForScanner(
                _relays, out MsrPlanetOrbitalProfile profile, out double visualCalSec, out int seed);
            if (activeCount <= 0) return;

            Vector3 camPos = cam.transform.position;
            Vector3 camFwd = cam.transform.forward;
            float maxSegLenSq = disp.x * disp.x * 1.44f; // Reject FOV-wrap spikes cleanly

            // Draw onto BackgroundDrawList so AR sky markers stay crisply over the 3D sky
            // yet cleanly behind any open ImGui windows (Console, Pause Menu, Stationpedia).
            ImDrawListPtr dl = ImGui.GetBackgroundDrawList();
            bool drawMarkers = SkyBoxController.OrbitRenderSetting == OrbitRenderSetting.NamesAndMarkers;
            uint shadowCol = MsrImGuiStyle.ToU32(new Vector4(0f, 0f, 0f, 0.85f));
            float lineH = ImGui.GetTextLineHeight();

            // 1. Subtle orbital sky trajectories for moving relays (behind reticles & labels)
            if (drawMarkers)
            {
                DrawDeepOrbitalArcs(dl, cam, camPos, camFwd, disp, maxSegLenSq, in profile, seed, visualCalSec);
                DrawLeoPassArcs(dl, cam, camPos, camFwd, disp, maxSegLenSq, in profile, seed, visualCalSec, activeCount);
            }

            // 2. Above-horizon relay reticles & native drop-shadowed 2-line telemetry labels
            for (int i = 0; i < activeCount; i++)
            {
                MsrSatelliteRelayState r = _relays[i];
                if (r.ElevationDeg < MinHorizonElevDeg) continue;

                Vector3 dir = new Vector3(r.DirX, r.DirY, r.DirZ);
                if (!TryProjectSkyDir(cam, camPos, camFwd, dir, disp, out Vector2 pt))
                    continue;

                bool belowMask = !r.IsAboveHorizon;
                float alpha = belowMask ? 0.48f : 0.94f;
                Vector4 colVec = GetRelayColor(in r);
                colVec.w = alpha;
                uint colU = MsrImGuiStyle.ToU32(colVec);
                uint ringColU = MsrImGuiStyle.ToU32(new Vector4(colVec.x, colVec.y, colVec.z, alpha * 0.52f));

                if (drawMarkers)
                    DrawRelayReticle(dl, pt, in r, colU, ringColU);

                string title = GetCachedTitle(i, in r);
                string sub = GetCachedSubtitle(i, in r, belowMask, profile.HorizonMaskDeg);

                Vector2 textPos = pt + new Vector2(12f, -lineH * 0.85f);
                uint subCol = MsrImGuiStyle.ToU32(new Vector4(0.76f, 0.82f, 0.88f, belowMask ? 0.48f : 0.86f));
                uint textShadow = belowMask ? MsrImGuiStyle.ToU32(new Vector4(0f, 0f, 0f, 0.48f)) : shadowCol;

                dl.AddText(textPos + new Vector2(1f, 1f), textShadow, title);
                dl.AddText(textPos, colU, title);

                Vector2 subPos = textPos + new Vector2(0f, lineH + 1f);
                dl.AddText(subPos + new Vector2(1f, 1f), textShadow, sub);
                dl.AddText(subPos, subCol, sub);
            }
        }

        private static void DrawDeepOrbitalArcs(
            ImDrawListPtr dl,
            Camera cam,
            Vector3 camPos,
            Vector3 camFwd,
            Vector2 disp,
            float maxSegLenSq,
            in MsrPlanetOrbitalProfile profile,
            int seed,
            double visualCalSec)
        {
            if (profile.Regime == MsrOrbitalRegime.GeoPlanet)
            {
                // IGSO-OPTIC full figure-8 analemma in the sky (slot index 1)
                uint arcCol = MsrImGuiStyle.ToU32(new Vector4(0.50f, 0.84f, 1.00f, 0.24f));
                const int steps = 40;
                double period = MsrSatelliteOrbitalMath.RepeatCycleSec;
                bool hasPrev = false;
                Vector2 prev = Vector2.zero;
                for (int s = 0; s <= steps; s++)
                {
                    double t = (period * s) / steps;
                    MsrSatelliteOrbitalMath.EvaluateRelays(in profile, seed, t, _orbitScratch);
                    MsrSatelliteRelayState r = _orbitScratch[1];
                    if (r.ElevationDeg < MinHorizonElevDeg ||
                        !TryProjectSkyDir(cam, camPos, camFwd, new Vector3(r.DirX, r.DirY, r.DirZ), disp, out Vector2 pt))
                    {
                        hasPrev = false;
                        continue;
                    }
                    if (hasPrev && (pt - prev).sqrMagnitude <= maxSegLenSq)
                        dl.AddLine(prev, pt, arcCol, 1.15f);
                    prev = pt;
                    hasPrev = true;
                }
            }
            else if (profile.Regime == MsrOrbitalRegime.MovingLagrangePlanet)
            {
                // Shared day/night Lagrange arc across the sky (drawn once along slot 0)
                uint arcCol = MsrImGuiStyle.ToU32(new Vector4(0.32f, 0.80f, 0.96f, 0.22f));
                const int steps = 40;
                double period = MsrSatelliteOrbitalMath.RepeatCycleSec;
                bool hasPrev = false;
                Vector2 prev = Vector2.zero;
                for (int s = 0; s <= steps; s++)
                {
                    double t = (period * s) / steps;
                    MsrSatelliteOrbitalMath.EvaluateRelays(in profile, seed, t, _orbitScratch);
                    MsrSatelliteRelayState r = _orbitScratch[0];
                    if (r.ElevationDeg < MinHorizonElevDeg ||
                        !TryProjectSkyDir(cam, camPos, camFwd, new Vector3(r.DirX, r.DirY, r.DirZ), disp, out Vector2 pt))
                    {
                        hasPrev = false;
                        continue;
                    }
                    if (hasPrev && (pt - prev).sqrMagnitude <= maxSegLenSq)
                        dl.AddLine(prev, pt, arcCol, 1.15f);
                    prev = pt;
                    hasPrev = true;
                }
            }
        }

        private static void DrawLeoPassArcs(
            ImDrawListPtr dl,
            Camera cam,
            Vector3 camPos,
            Vector3 camFwd,
            Vector2 disp,
            float maxSegLenSq,
            in MsrPlanetOrbitalProfile profile,
            int seed,
            double visualCalSec,
            int activeCount)
        {
            int leoStart = MsrSatelliteOrbitalMath.GetLeoStartIndex(profile.Regime);
            const int halfSteps = 6;     // +/- 60 s pass trail
            const double stepSec = 10.0;

            for (int li = leoStart; li < activeCount; li++)
            {
                if (_relays[li].ElevationDeg < -6f) continue;

                Vector4 baseCol = GetRelayColor(in _relays[li]);
                bool hasPrev = false;
                Vector2 prev = Vector2.zero;

                for (int s = -halfSteps; s <= halfSteps; s++)
                {
                    double sampleT = visualCalSec + s * stepSec;
                    if (sampleT < 0.0) sampleT += MsrSatelliteOrbitalMath.RepeatCycleSec;
                    MsrSatelliteOrbitalMath.EvaluateRelays(in profile, seed, sampleT, _orbitScratch);
                    MsrSatelliteRelayState sr = _orbitScratch[li];

                    if (sr.ElevationDeg < MinHorizonElevDeg ||
                        !TryProjectSkyDir(cam, camPos, camFwd, new Vector3(sr.DirX, sr.DirY, sr.DirZ), disp, out Vector2 pt))
                    {
                        hasPrev = false;
                        continue;
                    }

                    if (hasPrev && (pt - prev).sqrMagnitude <= maxSegLenSq)
                    {
                        float dist01 = Math.Abs(s - 0.5f) / halfSteps;
                        float segAlpha = Mathf.Lerp(0.42f, 0.08f, Mathf.Clamp01(dist01));
                        uint segCol = MsrImGuiStyle.ToU32(new Vector4(baseCol.x, baseCol.y, baseCol.z, segAlpha));
                        dl.AddLine(prev, pt, segCol, 1.25f);
                    }

                    prev = pt;
                    hasPrev = true;
                }
            }
        }

        private static void DrawRelayReticle(
            ImDrawListPtr dl,
            Vector2 pt,
            in MsrSatelliteRelayState r,
            uint colU,
            uint ringColU)
        {
            if (r.IsLowOrbit)
            {
                // Compact cross-tick reticle for fast Walker LEO passes (open center keeps the sunlit glint visible!)
                const float rad = 6.0f;
                const float tickIn = 6.0f;
                const float tickOut = 9.5f;
                dl.AddCircle(pt, rad, colU, 18, 1.35f);
                dl.AddLine(new Vector2(pt.x - tickOut, pt.y), new Vector2(pt.x - tickIn, pt.y), colU, 1.2f);
                dl.AddLine(new Vector2(pt.x + tickIn, pt.y), new Vector2(pt.x + tickOut, pt.y), colU, 1.2f);
                dl.AddLine(new Vector2(pt.x, pt.y - tickOut), new Vector2(pt.x, pt.y - tickIn), colU, 1.2f);
                dl.AddLine(new Vector2(pt.x, pt.y + tickIn), new Vector2(pt.x, pt.y + tickOut), colU, 1.2f);
            }
            else if (r.IsMoving)
            {
                // Concentric hollow ring for moving IGSO / Vulcan-Venus Lagrange relays
                dl.AddCircle(pt, 8.5f, ringColU, 20, 1.15f);
                dl.AddCircle(pt, 5.5f, colU, 20, 1.45f);
            }
            else
            {
                // Hollow diamond for fixed GEO / Moon Lagrange anchors
                const float d = 7.5f;
                dl.AddQuad(
                    new Vector2(pt.x, pt.y - d),
                    new Vector2(pt.x + d, pt.y),
                    new Vector2(pt.x, pt.y + d),
                    new Vector2(pt.x - d, pt.y),
                    colU, 1.5f);
            }
        }

        private static bool TryProjectSkyDir(
            Camera cam,
            Vector3 camPos,
            Vector3 camFwd,
            Vector3 dir,
            Vector2 disp,
            out Vector2 screenPos)
        {
            if (Vector3.Dot(dir, camFwd) <= 0.12f)
            {
                screenPos = Vector2.zero;
                return false;
            }

            Vector3 sp = cam.WorldToScreenPoint(camPos + dir * SkyProjectionDist);
            if (sp.z <= 0.1f)
            {
                screenPos = Vector2.zero;
                return false;
            }

            float x = (sp.x / Mathf.Max(1f, Screen.width)) * disp.x;
            float y = ((Screen.height - sp.y) / Mathf.Max(1f, Screen.height)) * disp.y;
            if (x < -140f || x > disp.x + 140f || y < -140f || y > disp.y + 140f)
            {
                screenPos = Vector2.zero;
                return false;
            }

            screenPos = new Vector2(x, y);
            return true;
        }

        private static string GetCachedTitle(int idx, in MsrSatelliteRelayState r)
        {
            string code = r.Code ?? string.Empty;
            if (_cachedTitle[idx] == null ||
                !string.Equals(_cachedTitleCode[idx], code, StringComparison.Ordinal) ||
                _cachedTitleTier[idx] != r.MaxTier ||
                _cachedTitleLat[idx] != r.BaseLatencyMs)
            {
                _cachedTitleCode[idx] = code;
                _cachedTitleTier[idx] = r.MaxTier;
                _cachedTitleLat[idx] = r.BaseLatencyMs;
                _cachedTitle[idx] = $"{code}  [T{r.MaxTier} · {r.BaseLatencyMs}ms]";
            }
            return _cachedTitle[idx];
        }

        private static string GetCachedSubtitle(int idx, in MsrSatelliteRelayState r, bool belowMask, float maskDeg)
        {
            int az10 = Mathf.RoundToInt(r.AzimuthDeg * 10f);
            int zen10 = Mathf.RoundToInt(r.ZenithDeg * 10f);
            int maskKey = belowMask ? (1000 + Mathf.RoundToInt(maskDeg)) : 0;

            if (_cachedSub[idx] == null ||
                _cachedSubAz[idx] != az10 ||
                _cachedSubZen[idx] != zen10 ||
                _cachedSubMaskKey[idx] != maskKey)
            {
                _cachedSubAz[idx] = az10;
                _cachedSubZen[idx] = zen10;
                _cachedSubMaskKey[idx] = maskKey;
                _cachedSub[idx] = belowMask
                    ? $"H {r.AzimuthDeg:F1}°  V {r.ZenithDeg:F1}°  (BELOW {maskDeg:F0}° MASK)"
                    : $"H {r.AzimuthDeg:F1}°  V {r.ZenithDeg:F1}°";
            }
            return _cachedSub[idx];
        }

        private static Vector4 GetRelayColor(in MsrSatelliteRelayState r)
        {
            if (r.IsLowOrbit)
                return r.LeoPlane == 0 ? MsrImGuiStyle.GetTierVec(4) : new Vector4(0.98f, 0.50f, 0.58f, 1f);
            if (r.Id == MsrSatelliteRelayId.LagrangeL4)
                return new Vector4(0.24f, 0.86f, 0.62f, 1f);
            if (r.Id == MsrSatelliteRelayId.LagrangeL5)
                return new Vector4(0.72f, 0.54f, 0.98f, 1f);
            if (r.Id == MsrSatelliteRelayId.LagrangeL2)
                return new Vector4(0.55f, 0.64f, 0.98f, 1f);
            if (r.Id == MsrSatelliteRelayId.IgsoOptic)
                return new Vector4(0.50f, 0.84f, 1.00f, 1f);
            return MsrImGuiStyle.AccentCyan;
        }
    }
}
