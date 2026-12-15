using System;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using ImGuiNET;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Live, click-through walk-around Spatial Audio Debug Visualizer gated behind
    /// <see cref="MsrConfig.EnableAudioDebugOverlay"/>. Renders two synchronized views:
    ///   1. In-World 3D projected markers on <c>ImGui.GetBackgroundDrawList()</c> showing every active/releasing
    ///      cluster centroid, member rack tether lines, stereo spread, occlusion state, virtualization alerts,
    ///      and the Room Bed anchor directly over the 3D scene.
    ///   2. Compact top-right walk-around HUD with a player-oriented top-down radar, Unity voice budget /
    ///      virtualization counter, Room Bed telemetry, and the full 8-slot Voice Pool table.
    /// </summary>
    internal static class MsrAudioDebugOverlay
    {
        private static readonly MsrRackAudioSystem.AudioDebugSnapshot Snap = new MsrRackAudioSystem.AudioDebugSnapshot();

        private static readonly Vector4 ColActive     = new Vector4(0.24f, 0.88f, 0.48f, 1.00f);
        private static readonly Vector4 ColReleasing  = new Vector4(0.95f, 0.78f, 0.22f, 1.00f);
        private static readonly Vector4 ColRackShadow = new Vector4(0.45f, 0.78f, 0.96f, 0.95f);
        private static readonly Vector4 ColPillar     = new Vector4(0.32f, 0.74f, 0.98f, 1.00f);
        private static readonly Vector4 ColDiffRoom   = new Vector4(0.76f, 0.46f, 0.96f, 1.00f);
        private static readonly Vector4 ColVirtual    = new Vector4(0.98f, 0.26f, 0.26f, 1.00f);
        private static readonly Vector4 ColBed        = new Vector4(0.24f, 0.92f, 0.98f, 1.00f);
        private static readonly Vector4 ColUnselected = new Vector4(0.56f, 0.62f, 0.68f, 0.75f);
        private static readonly Vector4 ColBaseBar    = new Vector4(0.26f, 0.78f, 0.95f, 1.00f);
        private static readonly Vector4 ColLoadBar    = new Vector4(0.96f, 0.56f, 0.20f, 1.00f);

        internal static void DrawIfEnabled()
        {
            if (!MsrConfig.EnableAudioDebugOverlay) return;
            if (GameManager.GameState != GameState.Running) return;

            MsrRackAudioSystem.CaptureDebugSnapshot(Snap);
            if (!Snap.Initialized) return;

            Vector2 disp = ImGui.GetIO().DisplaySize;
            if (disp.x < 100f || disp.y < 100f) return;

            Camera cam = ResolveCamera();
            if (cam != null)
                DrawWorld3DMarkers(cam, disp);

            DrawHudPanel(cam, disp);
        }

        // ---------------------------------------------------------------------------------------------------
        // 1. In-World 3D Projected Markers (ImGui.GetBackgroundDrawList)
        // ---------------------------------------------------------------------------------------------------

        private static void DrawWorld3DMarkers(Camera cam, Vector2 disp)
        {
            ImDrawListPtr dl = ImGui.GetBackgroundDrawList();
            uint pillBg = MsrImGuiStyle.ToU32(new Vector4(0.05f, 0.08f, 0.11f, 0.80f));
            uint barBg  = MsrImGuiStyle.ToU32(new Vector4(0.08f, 0.12f, 0.16f, 0.90f));
            uint baseU  = MsrImGuiStyle.ToU32(ColBaseBar);
            uint loadU  = MsrImGuiStyle.ToU32(ColLoadBar);

            // 1a. Unselected clusters within MaxHearDistance (subtle grey diamond so dropped clusters are visible)
            for (int i = 0; i < Snap.Clusters.Count; i++)
            {
                var c = Snap.Clusters[i];
                if (c.Selected) continue;
                if (!TryWorldToScreen(cam, c.Center, disp, out Vector2 pt)) continue;

                uint col = MsrImGuiStyle.WithAlpha(ColUnselected, 0.70f);
                const float r = 5f;
                dl.AddQuad(
                    new Vector2(pt.x, pt.y - r),
                    new Vector2(pt.x + r, pt.y),
                    new Vector2(pt.x, pt.y + r),
                    new Vector2(pt.x - r, pt.y),
                    col, 1.3f);

                string tag = $"[{c.Count}r] {c.Dist:F1}m";
                dl.AddText(pt + new Vector2(8f, -7f), col, tag);
            }

            // 1b. Active & Releasing Voices + tether lines to every online member rack in that cluster
            for (int v = 0; v < Snap.Voices.Length; v++)
            {
                var voice = Snap.Voices[v];
                if (voice.ClusterKey == 0L) continue;
                if (!TryWorldToScreen(cam, voice.Pos, disp, out Vector2 vPt)) continue;

                Vector4 vCol = GetVoiceColor(voice);
                uint vColU = MsrImGuiStyle.ToU32(vCol);
                uint tetherCol = MsrImGuiStyle.WithAlpha(vCol, voice.Releasing ? 0.30f : 0.55f);

                // Member rack tether lines (immediately reveals if a cluster straddles an aisle or wall!)
                for (int r = 0; r < Snap.Racks.Count; r++)
                {
                    var rp = Snap.Racks[r];
                    if (rp.ClusterKey != voice.ClusterKey) continue;
                    if (!TryWorldToScreen(cam, rp.Pos, disp, out Vector2 rPt)) continue;

                    dl.AddLine(vPt, rPt, tetherCol, 1.3f);
                    dl.AddCircleFilled(rPt, 3.2f, MsrImGuiStyle.ToU32(GetDriveColor(rp.Drive, rp.SameRoom)), 8);
                }

                // Centroid concentric beacon ring
                float energy = Mathf.Clamp01((voice.BaseVol + voice.LoadVol) / 0.25f);
                float outerR = Mathf.Lerp(8f, 15f, energy);
                dl.AddCircle(vPt, outerR, MsrImGuiStyle.WithAlpha(vCol, 0.55f), 20, 1.6f);
                dl.AddCircleFilled(vPt, 4.2f, vColU, 12);

                // Floating tag pill
                string stateTag = GetVoiceShortFlag(voice);
                string label = string.IsNullOrEmpty(stateTag)
                    ? $"V{voice.Slot} [{voice.RackCount}r] {voice.Dist:F1}m  {voice.Spread:F0}deg  v{voice.Variant}"
                    : $"V{voice.Slot} {stateTag} [{voice.RackCount}r] {voice.Dist:F1}m  {voice.Spread:F0}deg";

                Vector2 txtSz = ImGui.CalcTextSize(label);
                Vector2 pillMin = vPt + new Vector2(outerR + 4f, -txtSz.y * 0.5f - 4f);
                Vector2 pillMax = pillMin + new Vector2(txtSz.x + 10f, txtSz.y + 11f);
                dl.AddRectFilled(pillMin, pillMax, pillBg, 4f);
                dl.AddRect(pillMin, pillMax, vColU, 4f, 1.2f);
                dl.AddText(pillMin + new Vector2(5f, 2f), vColU, label);

                // Mini Base (cyan) + Load (orange) volume meter inside pill footer
                float barW = Mathf.Max(20f, (pillMax.x - pillMin.x) - 10f);
                Vector2 bMin = new Vector2(pillMin.x + 5f, pillMax.y - 5f);
                Vector2 bMax = new Vector2(bMin.x + barW, pillMax.y - 2f);
                dl.AddRectFilled(bMin, bMax, barBg, 1.5f);

                float bFrac = Mathf.Clamp01(voice.BaseVol / 0.20f);
                float lFrac = Mathf.Clamp01(voice.LoadVol / 0.25f);
                float splitX = bMin.x + barW * Mathf.Min(1f, bFrac * 0.5f);
                float loadEndX = Mathf.Min(bMax.x, splitX + barW * (lFrac * 0.5f));
                if (splitX > bMin.x + 0.5f)
                    dl.AddRectFilled(bMin, new Vector2(splitX, bMax.y), baseU, 1.5f);
                if (loadEndX > splitX + 0.5f)
                    dl.AddRectFilled(new Vector2(splitX, bMin.y), new Vector2(loadEndX, bMax.y), loadU, 1.5f);
            }

            // 1c. Room Bed Anchor Reticle
            if (Snap.Bed.HasPos && TryWorldToScreen(cam, Snap.Bed.Pos, disp, out Vector2 bedPt))
            {
                bool bedVirt = (Snap.Bed.BasePlaying && Snap.Bed.BaseVirtual) || (Snap.Bed.LoadPlaying && Snap.Bed.LoadVirtual);
                Vector4 bCol = bedVirt ? ColVirtual : ColBed;
                uint bColU = MsrImGuiStyle.ToU32(bCol);
                float pulse = 13f + 2.5f * Mathf.Sin(Time.unscaledTime * 4f);

                dl.AddCircle(bedPt, pulse, MsrImGuiStyle.WithAlpha(bCol, 0.50f), 24, 1.8f);
                dl.AddCircle(bedPt, 6.5f, bColU, 16, 1.5f);
                dl.AddLine(bedPt - new Vector2(10f, 0f), bedPt + new Vector2(10f, 0f), bColU, 1.2f);
                dl.AddLine(bedPt - new Vector2(0f, 10f), bedPt + new Vector2(0f, 10f), bColU, 1.2f);

                string bedCountsTag = Snap.Bed.AdjRoomCount > 0
                    ? $"{Snap.Bed.SameRoomCount}r+{Snap.Bed.AdjRoomCount}a"
                    : $"{Snap.Bed.SameRoomCount}r";
                string bedTxt = bedVirt
                    ? $"ROOM BED [VIRT!]  {Snap.Bed.Dist:F1}m  {FormatCutoff(Snap.Bed.Cutoff)}"
                    : $"ROOM BED  {Snap.Bed.Dist:F1}m  {FormatCutoff(Snap.Bed.Cutoff)}  ({bedCountsTag})";
                Vector2 sz = ImGui.CalcTextSize(bedTxt);
                Vector2 pMin = bedPt + new Vector2(-sz.x * 0.5f - 5f, pulse + 4f);
                Vector2 pMax = pMin + new Vector2(sz.x + 10f, sz.y + 6f);
                dl.AddRectFilled(pMin, pMax, pillBg, 4f);
                dl.AddRect(pMin, pMax, bColU, 4f, 1.2f);
                dl.AddText(pMin + new Vector2(5f, 3f), bColU, bedTxt);
            }

            // 1d. Hardware detail one-shot ripple indicator
            if (!string.IsNullOrEmpty(Snap.LastCueName) && Snap.LastCueAge >= 0f && Snap.LastCueAge < 1.2f &&
                TryWorldToScreen(cam, Snap.LastCuePos, disp, out Vector2 cuePt))
            {
                float t = Snap.LastCueAge / 1.2f;
                float r = Mathf.Lerp(5f, 22f, t);
                uint cueU = MsrImGuiStyle.WithAlpha(ColRackShadow, 1f - t);
                dl.AddCircle(cuePt, r, cueU, 18, 1.5f);
                dl.AddText(cuePt + new Vector2(r + 3f, -6f), cueU, Snap.LastCueName);
            }
        }

        // ---------------------------------------------------------------------------------------------------
        // 2. Click-Through Walk-Around HUD Panel (Top-Right: Radar + Room Bed + 8-Slot Voice Table)
        // ---------------------------------------------------------------------------------------------------

        private static void DrawHudPanel(Camera cam, Vector2 disp)
        {
            ImGui.SetNextWindowPos(new Vector2(disp.x - 16f, 16f), ImGuiCond.Always, new Vector2(1f, 0f));
            ImGui.SetNextWindowBgAlpha(0.86f);
            ImGui.SetNextWindowSizeConstraints(new Vector2(540f, 120f), new Vector2(Mathf.Min(640f, disp.x - 32f), disp.y - 32f));

            ImGuiWindowFlags flags =
                ImGuiWindowFlags.NoInputs |
                ImGuiWindowFlags.NoNav |
                ImGuiWindowFlags.NoFocusOnAppearing |
                ImGuiWindowFlags.NoSavedSettings |
                ImGuiWindowFlags.NoTitleBar |
                ImGuiWindowFlags.AlwaysAutoResize |
                ImGuiWindowFlags.NoBringToFrontOnFocus;

            ImGui.PushStyleColor(ImGuiCol.WindowBg, new Vector4(0.05f, 0.08f, 0.11f, 0.90f));
            ImGui.PushStyleColor(ImGuiCol.Border, MsrImGuiStyle.Border);
            ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 6f);
            ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(10f, 8f));

            if (ImGui.Begin("###MsrAudioDebugHud", flags))
            {
                DrawHeaderStrip();
                ImGui.Spacing();
                DrawRadarAndBedRow(cam);
                ImGui.Spacing();
                DrawVoiceTable();
            }
            ImGui.End();

            ImGui.PopStyleVar(2);
            ImGui.PopStyleColor(2);
        }

        private static void DrawHeaderStrip()
        {
            MsrImGuiWidgets.Badge("AUDIO DEBUG", MsrImGuiStyle.AccentCyan);
            ImGui.SameLine();

            string roomTxt = !Snap.HasRoomCheck
                ? "ROOM: N/A"
                : Snap.ListenerRoomId == 0L
                    ? "OUTDOOR"
                    : $"ROOM #{Snap.ListenerRoomId}";
            MsrImGuiWidgets.Badge(roomTxt, Snap.ListenerRoomId == 0L ? MsrImGuiStyle.AccentOrange : MsrImGuiStyle.StatusOk);

            if (Snap.PendingRoomId != Snap.ListenerRoomId && Snap.PendingRoomTimer > 0.001f)
            {
                ImGui.SameLine();
                float rem = Mathf.Max(0f, Snap.ListenerRoomDebounceSec - Snap.PendingRoomTimer);
                string pendTxt = Snap.PendingRoomId == 0L ? $"-> OUT ({rem:F2}s)" : $"-> #{Snap.PendingRoomId} ({rem:F2}s)";
                MsrImGuiWidgets.Badge(pendTxt, ColReleasing);
            }

            ImGui.SameLine();
            Vector4 atmCol = Snap.HeldPressureKpa < 25f ? ColVirtual : MsrImGuiStyle.TextSecondary;
            MsrImGuiWidgets.Badge($"ATM {Snap.HeldPressureKpa:F0} kPa", atmCol);

            ImGui.SameLine();
            Vector4 compCol = Snap.LocalGain < 0.98f ? ColReleasing : MsrImGuiStyle.TextMuted;
            MsrImGuiWidgets.Badge($"COMP {Snap.LocalGain:F2}x", compCol);

            ImGui.SameLine();
            if (Snap.VirtualSources > 0)
            {
                MsrImGuiWidgets.Badge($"VIRT {Snap.VirtualSources}! ({Snap.PlayingSources}/{Snap.NumRealVoices})", ColVirtual);
            }
            else
            {
                Vector4 vCol = Snap.PlayingSources > (Snap.NumRealVoices / 2) ? ColReleasing : MsrImGuiStyle.StatusOk;
                MsrImGuiWidgets.Badge($"SRC {Snap.PlayingSources}/{Snap.NumRealVoices}", vCol);
            }
        }

        private static void DrawRadarAndBedRow(Camera cam)
        {
            const float radarSize = 196f;
            DrawTopDownRadar(cam, radarSize);

            ImGui.SameLine(0f, 12f);

            ImGui.BeginGroup();
            {
                // Room Bed Telemetry Card
                bool bedVirt = (Snap.Bed.BasePlaying && Snap.Bed.BaseVirtual) || (Snap.Bed.LoadPlaying && Snap.Bed.LoadVirtual);
                MsrImGuiWidgets.TextColored(bedVirt ? ColVirtual : ColBed, bedVirt ? "ROOM BED  [VIRTUALIZED!]" : "ROOM ACOUSTIC BED");

                string bedCounts = $"Same Room: {Snap.Bed.SameRoomCount}r (min {Snap.Bed.SameRoomNearest:F1}m)  |  Adj: {Snap.Bed.AdjRoomCount}r";
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, bedCounts);

                string bedDrive = $"Room Drive: Mean {Snap.Bed.SameRoomMeanDrive * 100f:F0}%  ·  Peak {Snap.Bed.SameRoomPeakDrive * 100f:F0}%";
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, bedDrive);

                string bedParams = $"Anchor: {(Snap.Bed.HasPos ? $"{Snap.Bed.Dist:F1}m" : "—")}  ·  Sp: {Snap.Bed.Spread:F0}deg  ·  Cut: {FormatCutoff(Snap.Bed.Cutoff)}  ·  Pitch: {Snap.Bed.BasePitch:F2}/{Snap.Bed.LoadPitch:F2}";
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, bedParams);

                string bedPlay = $"Base: {(Snap.Bed.BasePlaying ? (Snap.Bed.BaseVirtual ? "VIRT" : "PLAY") : "STOP")} ({Snap.Bed.BaseVol:F3})   " +
                                 $"Load: {(Snap.Bed.LoadPlaying ? (Snap.Bed.LoadVirtual ? "VIRT" : "PLAY") : "STOP")} ({Snap.Bed.LoadVol:F3})";
                MsrImGuiWidgets.TextColored(bedVirt ? ColVirtual : MsrImGuiStyle.TextSecondary, bedPlay);

                DrawDualLevelBar(Snap.Bed.BaseVol, Snap.Bed.LoadVol, 290f, 10f);

                string cueStr = string.IsNullOrEmpty(Snap.LastCueName) || Snap.LastCueAge > 8f
                    ? "—"
                    : $"{Snap.LastCueName} ({Snap.LastCueAge:F1}s ago)";
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, $"Detail Cue: {cueStr}");

                ImGui.Spacing();
                float groupX = ImGui.GetCursorPosX();
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextPrimary, "LEGEND  (Radar = Player-Up, +/-20 m)");
                DrawLegendRow(groupX, ColActive, "Active Voice", ColReleasing, "Releasing");
                DrawLegendRow(groupX, ColPillar, "Pillar Shadow", ColDiffRoom, "Diff Room");
                DrawLegendRow(groupX, ColVirtual, "Virtualized!", ColBed, "Room Bed");
                DrawLegendRow(groupX, ColUnselected, "Unselected Cluster", ColLoadBar, "Busy Rack");
            }
            ImGui.EndGroup();
        }

        private static void DrawTopDownRadar(Camera cam, float size)
        {
            Vector2 pos = ImGui.GetCursorScreenPos();
            Vector2 max = pos + new Vector2(size, size);
            ImGui.Dummy(new Vector2(size, size));

            ImDrawListPtr dl = ImGui.GetWindowDrawList();
            Vector2 center = pos + new Vector2(size * 0.5f, size * 0.5f);
            float maxMeters = 20f;
            float pxPerMeter = (size * 0.46f) / maxMeters;

            dl.AddRectFilled(pos, max, MsrImGuiStyle.ToU32(new Vector4(0.03f, 0.05f, 0.08f, 0.96f)), 6f);
            dl.AddRect(pos, max, MsrImGuiStyle.ToU32(MsrImGuiStyle.Border), 6f, 1.2f);
            dl.PushClipRect(pos + new Vector2(2f, 2f), max - new Vector2(2f, 2f), true);

            // Player XZ basis (Up on radar = camera forward, Right = player right ear)
            Vector3 fwd = cam != null ? cam.transform.forward : Vector3.forward;
            fwd.y = 0f;
            if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward;
            fwd.Normalize();
            Vector3 right = new Vector3(fwd.z, 0f, -fwd.x);

            // Reference rings: 8 m (Bed Anchor clamp) and 18 m (MaxHearDistance)
            uint gridCol = MsrImGuiStyle.ToU32(new Vector4(0.24f, 0.34f, 0.44f, 0.35f));
            uint ring8Col = MsrImGuiStyle.WithAlpha(ColBed, 0.25f);
            uint ring18Col = MsrImGuiStyle.ToU32(new Vector4(0.35f, 0.48f, 0.60f, 0.45f));

            dl.AddLine(new Vector2(center.x, pos.y + 4f), new Vector2(center.x, max.y - 4f), gridCol, 1f);
            dl.AddLine(new Vector2(pos.x + 4f, center.y), new Vector2(max.x - 4f, center.y), gridCol, 1f);
            dl.AddCircle(center, Snap.BedMaxAnchorDistance * pxPerMeter, ring8Col, 32, 1f);
            dl.AddCircle(center, Snap.MaxHearDistance * pxPerMeter, ring18Col, 40, 1.1f);
            dl.AddText(new Vector2(center.x + Snap.BedMaxAnchorDistance * pxPerMeter - 21f, center.y - 12f), ring8Col, $"{Snap.BedMaxAnchorDistance:F0}m");
            dl.AddText(new Vector2(center.x + Snap.MaxHearDistance * pxPerMeter - 21f, center.y - 12f), ring18Col, $"{Snap.MaxHearDistance:F0}m");

            // World North (+Z) indicator around outer rim
            Vector2 northDir = new Vector2(right.z, -fwd.z);
            if (northDir.sqrMagnitude > 0.001f)
            {
                northDir.Normalize();
                Vector2 nPt = center + northDir * (size * 0.43f);
                dl.AddText(nPt - new Vector2(4f, 6f), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextMuted), "N");
            }

            // Online racks (dots colored by load; dimmed if different room)
            for (int i = 0; i < Snap.Racks.Count; i++)
            {
                var r = Snap.Racks[i];
                Vector2 rp = WorldToRadar(r.Pos, Snap.ListenerPos, fwd, right, center, pxPerMeter);
                dl.AddCircleFilled(rp, r.SameRoom ? 2.6f : 2.0f, MsrImGuiStyle.ToU32(GetDriveColor(r.Drive, r.SameRoom)), 6);
            }

            // Unselected clusters within MaxHearDistance
            uint unselU = MsrImGuiStyle.WithAlpha(ColUnselected, 0.65f);
            for (int i = 0; i < Snap.Clusters.Count; i++)
            {
                var c = Snap.Clusters[i];
                if (c.Selected) continue;
                Vector2 cp = WorldToRadar(c.Center, Snap.ListenerPos, fwd, right, center, pxPerMeter);
                dl.AddCircle(cp, 4.5f, unselU, 10, 1.1f);
            }

            // Active & Releasing voices + member rack tethers
            for (int v = 0; v < Snap.Voices.Length; v++)
            {
                var voice = Snap.Voices[v];
                if (voice.ClusterKey == 0L) continue;

                Vector2 vp = WorldToRadar(voice.Pos, Snap.ListenerPos, fwd, right, center, pxPerMeter);
                Vector4 vCol = GetVoiceColor(voice);
                uint vColU = MsrImGuiStyle.ToU32(vCol);
                uint tetherU = MsrImGuiStyle.WithAlpha(vCol, voice.Releasing ? 0.25f : 0.45f);

                for (int r = 0; r < Snap.Racks.Count; r++)
                {
                    if (Snap.Racks[r].ClusterKey != voice.ClusterKey) continue;
                    Vector2 rp = WorldToRadar(Snap.Racks[r].Pos, Snap.ListenerPos, fwd, right, center, pxPerMeter);
                    dl.AddLine(vp, rp, tetherU, 1.0f);
                }

                float radius = Mathf.Lerp(5.5f, 9.5f, Mathf.Clamp01((voice.BaseVol + voice.LoadVol) / 0.22f));
                dl.AddCircleFilled(vp, radius, MsrImGuiStyle.WithAlpha(vCol, 0.22f), 14);
                dl.AddCircle(vp, radius, vColU, 14, 1.5f);
                dl.AddText(vp + new Vector2(radius + 2f, -6f), vColU, $"V{voice.Slot}");
            }

            // Room Bed anchor
            if (Snap.Bed.HasPos)
            {
                bool bedVirt = (Snap.Bed.BasePlaying && Snap.Bed.BaseVirtual) || (Snap.Bed.LoadPlaying && Snap.Bed.LoadVirtual);
                uint bColU = MsrImGuiStyle.ToU32(bedVirt ? ColVirtual : ColBed);
                Vector2 bp = WorldToRadar(Snap.Bed.Pos, Snap.ListenerPos, fwd, right, center, pxPerMeter);
                dl.AddLine(center, bp, MsrImGuiStyle.WithAlpha(bedVirt ? ColVirtual : ColBed, 0.30f), 1.0f);
                dl.AddCircle(bp, 6.5f, bColU, 14, 1.5f);
                dl.AddLine(bp - new Vector2(5f, 0f), bp + new Vector2(5f, 0f), bColU, 1.2f);
                dl.AddLine(bp - new Vector2(0f, 5f), bp + new Vector2(0f, 5f), bColU, 1.2f);
            }

            if (!string.IsNullOrEmpty(Snap.LastCueName) && Snap.LastCueAge >= 0f && Snap.LastCueAge < 1.2f)
            {
                float t = Snap.LastCueAge / 1.2f;
                Vector2 cp = WorldToRadar(Snap.LastCuePos, Snap.ListenerPos, fwd, right, center, pxPerMeter);
                uint cueU = MsrImGuiStyle.WithAlpha(ColRackShadow, (1f - t) * 0.95f);
                dl.AddCircle(cp, Mathf.Lerp(3f, 11f, t), cueU, 14, 1.4f);
                dl.AddCircleFilled(cp, 2.5f, cueU, 8);
            }

            // Player center arrow pointing UP (forward)
            uint playerCol = MsrImGuiStyle.ToU32(new Vector4(0.95f, 0.98f, 1.0f, 1.0f));
            dl.AddTriangleFilled(
                center + new Vector2(0f, -7f),
                center + new Vector2(-5f, 5f),
                center + new Vector2(5f, 5f),
                playerCol);

            // L / R ear markers
            uint earCol = MsrImGuiStyle.ToU32(MsrImGuiStyle.TextMuted);
            dl.AddText(new Vector2(pos.x + 6f, center.y - 6f), earCol, "L");
            dl.AddText(new Vector2(max.x - 14f, center.y - 6f), earCol, "R");

            dl.PopClipRect();
        }

        private static void DrawVoiceTable()
        {
            ImGuiTableFlags tblFlags =
                ImGuiTableFlags.Borders |
                ImGuiTableFlags.RowBg |
                ImGuiTableFlags.PadOuterX |
                ImGuiTableFlags.SizingFixedFit;

            if (!ImGui.BeginTable("##AudioDebugVoices", 9, tblFlags))
                return;

            ImGui.TableSetupColumn("Slot",   ImGuiTableColumnFlags.WidthFixed, 28f);
            ImGui.TableSetupColumn("State",  ImGuiTableColumnFlags.WidthFixed, 42f);
            ImGui.TableSetupColumn("Rcks",   ImGuiTableColumnFlags.WidthFixed, 30f);
            ImGui.TableSetupColumn("Dist",   ImGuiTableColumnFlags.WidthFixed, 42f);
            ImGui.TableSetupColumn("Sprd",   ImGuiTableColumnFlags.WidthFixed, 38f);
            ImGui.TableSetupColumn("Occ / Cut", ImGuiTableColumnFlags.WidthFixed, 86f);
            ImGui.TableSetupColumn("Base / Load", ImGuiTableColumnFlags.WidthFixed, 92f);
            ImGui.TableSetupColumn("Pitch",  ImGuiTableColumnFlags.WidthFixed, 68f);
            ImGui.TableSetupColumn("Var / Flags", ImGuiTableColumnFlags.WidthStretch, 1.0f);
            ImGui.TableHeadersRow();

            for (int v = 0; v < Snap.Voices.Length; v++)
            {
                var voice = Snap.Voices[v];
                ImGui.TableNextRow();

                if (voice.ClusterKey == 0L)
                {
                    ImGui.TableSetColumnIndex(0);
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, $"V{voice.Slot}");
                    ImGui.TableSetColumnIndex(1);
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "FREE");
                    continue;
                }

                Vector4 rowCol = GetVoiceColor(voice);
                bool isVirt = (voice.BasePlaying && voice.BaseVirtual) || (voice.LoadPlaying && voice.LoadVirtual);

                ImGui.TableSetColumnIndex(0);
                MsrImGuiWidgets.TextColored(rowCol, $"V{voice.Slot}");

                ImGui.TableSetColumnIndex(1);
                string st = isVirt ? "VIRT!" : (voice.Releasing ? "REL" : "ACT");
                MsrImGuiWidgets.TextColored(rowCol, st);

                ImGui.TableSetColumnIndex(2);
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, $"{voice.RackCount}");

                ImGui.TableSetColumnIndex(3);
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, $"{voice.Dist:F1}m");

                ImGui.TableSetColumnIndex(4);
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, $"{voice.Spread:F0}d");

                ImGui.TableSetColumnIndex(5);
                string occStr = voice.Occlusion == MsrRackAudioSystem.AudioDebugOcclusion.DifferentRoom ? "WALL"
                              : voice.Occlusion == MsrRackAudioSystem.AudioDebugOcclusion.SameRoomPillar ? "PIL"
                              : voice.Occlusion == MsrRackAudioSystem.AudioDebugOcclusion.RackShadow ? "RACK"
                              : "OPEN";
                Vector4 occCol = voice.Occlusion == MsrRackAudioSystem.AudioDebugOcclusion.DifferentRoom ? ColDiffRoom
                               : voice.Occlusion == MsrRackAudioSystem.AudioDebugOcclusion.SameRoomPillar ? ColPillar
                               : voice.Occlusion == MsrRackAudioSystem.AudioDebugOcclusion.RackShadow ? ColRackShadow
                               : MsrImGuiStyle.TextSecondary;
                MsrImGuiWidgets.TextColored(occCol, $"{occStr} {FormatCutoff(voice.Cutoff)}");

                ImGui.TableSetColumnIndex(6);
                DrawDualLevelBar(voice.BaseVol, voice.LoadVol, 86f, 11f);

                ImGui.TableSetColumnIndex(7);
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, $"{voice.BasePitch:F2}/{voice.LoadPitch:F2}");

                ImGui.TableSetColumnIndex(8);
                string playFlags = $"{(voice.BasePlaying ? "B" : "-")}{(voice.LoadPlaying ? "L" : "-")}";
                string holdTxt = voice.HoldTimer > 0.01f ? $" H:{voice.HoldTimer:F1}s" : string.Empty;
                string flagTxt = $"v{voice.Variant} {playFlags} p{voice.Priority}{holdTxt}";
                MsrImGuiWidgets.TextColored(isVirt ? ColVirtual : MsrImGuiStyle.TextMuted, flagTxt);
            }

            ImGui.EndTable();
        }

        // ---------------------------------------------------------------------------------------------------
        // Helpers
        // ---------------------------------------------------------------------------------------------------

        private static void DrawDualLevelBar(float baseVol, float loadVol, float width, float height)
        {
            Vector2 p = ImGui.GetCursorScreenPos();
            ImGui.Dummy(new Vector2(width, height));
            ImDrawListPtr dl = ImGui.GetWindowDrawList();

            Vector2 max = p + new Vector2(width, height);
            dl.AddRectFilled(p, max, MsrImGuiStyle.ToU32(new Vector4(0.08f, 0.12f, 0.16f, 0.95f)), 2.5f);
            dl.AddRect(p, max, MsrImGuiStyle.ToU32(MsrImGuiStyle.BorderSubtle), 2.5f, 1f);

            float halfH = height * 0.5f;
            float bW = Mathf.Clamp01(baseVol / 0.18f) * (width - 2f);
            float lW = Mathf.Clamp01(loadVol / 0.25f) * (width - 2f);

            if (bW > 0.5f)
                dl.AddRectFilled(new Vector2(p.x + 1f, p.y + 1f), new Vector2(p.x + 1f + bW, p.y + halfH), MsrImGuiStyle.ToU32(ColBaseBar), 1.5f);
            if (lW > 0.5f)
                dl.AddRectFilled(new Vector2(p.x + 1f, p.y + halfH), new Vector2(p.x + 1f + lW, max.y - 1f), MsrImGuiStyle.ToU32(ColLoadBar), 1.5f);
        }

        private static void DrawLegendRow(float groupStartX, Vector4 colA, string labelA, Vector4 colB, string labelB)
        {
            DrawLegendDot(colA);
            ImGui.SameLine(0f, 4f);
            MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, labelA);
            ImGui.SameLine(groupStartX + 150f);
            DrawLegendDot(colB);
            ImGui.SameLine(0f, 4f);
            MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, labelB);
        }

        private static void DrawLegendDot(Vector4 col)
        {
            Vector2 p = ImGui.GetCursorScreenPos();
            float lh = MsrImGuiWidgets.LineHeight;
            ImGui.Dummy(new Vector2(9f, lh));
            ImGui.GetWindowDrawList().AddCircleFilled(p + new Vector2(4.5f, lh * 0.5f), 3.6f, MsrImGuiStyle.ToU32(col), 8);
        }

        private static Vector2 WorldToRadar(Vector3 worldPos, Vector3 listenerPos, Vector3 fwd, Vector3 right, Vector2 center, float pxPerMeter)
        {
            Vector3 d = worldPos - listenerPos;
            float rx = d.x * right.x + d.z * right.z;
            float ry = d.x * fwd.x   + d.z * fwd.z;
            return center + new Vector2(rx * pxPerMeter, -ry * pxPerMeter);
        }

        private static bool TryWorldToScreen(Camera cam, Vector3 worldPos, Vector2 disp, out Vector2 screenPos)
        {
            Vector3 sp = cam.WorldToScreenPoint(worldPos);
            if (sp.z <= 0.12f)
            {
                screenPos = Vector2.zero;
                return false;
            }
            float x = (sp.x / Mathf.Max(1f, Screen.width)) * disp.x;
            float y = ((Screen.height - sp.y) / Mathf.Max(1f, Screen.height)) * disp.y;
            if (x < -120f || x > disp.x + 120f || y < -120f || y > disp.y + 120f)
            {
                screenPos = Vector2.zero;
                return false;
            }
            screenPos = new Vector2(x, y);
            return true;
        }

        private static Camera ResolveCamera()
        {
            try
            {
                if (CameraController.Instance != null && CameraController.Instance.MainCamera != null)
                    return CameraController.Instance.MainCamera;
            }
            catch { }
            return Camera.main;
        }

        private static Vector4 GetVoiceColor(MsrRackAudioSystem.AudioDebugVoiceInfo v)
        {
            if ((v.BasePlaying && v.BaseVirtual) || (v.LoadPlaying && v.LoadVirtual))
                return ColVirtual;
            if (v.Releasing)
                return ColReleasing;
            if (v.Occlusion == MsrRackAudioSystem.AudioDebugOcclusion.DifferentRoom)
                return ColDiffRoom;
            if (v.Occlusion == MsrRackAudioSystem.AudioDebugOcclusion.SameRoomPillar)
                return ColPillar;
            if (v.Occlusion == MsrRackAudioSystem.AudioDebugOcclusion.RackShadow)
                return ColRackShadow;
            return ColActive;
        }

        private static string GetVoiceShortFlag(MsrRackAudioSystem.AudioDebugVoiceInfo v)
        {
            if ((v.BasePlaying && v.BaseVirtual) || (v.LoadPlaying && v.LoadVirtual))
                return "[VIRT!]";
            if (v.Releasing)
                return "[REL]";
            if (v.Occlusion == MsrRackAudioSystem.AudioDebugOcclusion.DifferentRoom)
                return "[WALL]";
            if (v.Occlusion == MsrRackAudioSystem.AudioDebugOcclusion.SameRoomPillar)
                return "[PIL]";
            if (v.Occlusion == MsrRackAudioSystem.AudioDebugOcclusion.RackShadow)
                return "[RACK]";
            return string.Empty;
        }

        private static Vector4 GetDriveColor(float drive, bool sameRoom)
        {
            float a = sameRoom ? 0.95f : 0.40f;
            if (drive < 0.35f)
                return new Vector4(0.24f, 0.72f, 0.78f, a);
            if (drive < 0.75f)
                return new Vector4(0.95f, 0.74f, 0.24f, a);
            return new Vector4(0.96f, 0.36f, 0.22f, a);
        }

        private static string FormatCutoff(float hz)
        {
            return hz >= 1000f ? $"{hz / 1000f:F1}k" : $"{hz:F0}Hz";
        }
    }
}
