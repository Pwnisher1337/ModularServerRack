using System;
using System.Collections.Generic;
using ImGuiNET;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Satellite Uplinks sub-tab inside <c>MSR-VE -> Network &amp; SDN</c>:
    /// Live Polar Sky Radar (fixed GEO / Lagrange anchors, IGSO figure-8 analemma,
    /// 8-satellite Walker(8/2/1) LEO horizon-to-horizon pass arcs + dish aim crosshairs),
    /// Orbital Carrier Almanac with IC10 SignalID &amp; Stack ephemeris reference, planet/storm RF propagation status,
    /// and wired vanilla SatelliteDish table with rotation-compensated aiming guides and Vanilla Trading toggles.
    /// </summary>
    internal sealed class MsrVeSatelliteView
    {
        private static readonly MsrTableColumn[] AlmanacColumns =
        {
            MsrTableColumn.Fixed("ID", 34f),
            MsrTableColumn.Fixed("Relay", 94f),
            MsrTableColumn.Fixed("Orbit", 88f),
            MsrTableColumn.Fixed("World H / V", 148f),
            MsrTableColumn.Fixed("Tier / Bonus", 142f),
            MsrTableColumn.Stretch("Ideal Dish Role", 1.0f)
        };

        private static readonly MsrTableColumn[] DishColumns =
        {
            MsrTableColumn.Stretch("Dish", 1.25f),
            MsrTableColumn.Fixed("Relay", 82f),
            MsrTableColumn.Fixed("RF Signal", 144f),
            MsrTableColumn.Fixed("Link Speed", 138f),
            MsrTableColumn.Fixed("IC10 Yaw", 78f),
            MsrTableColumn.Stretch("Aim (Local H / V)", 1.20f),
            MsrTableColumn.Fixed("TX Power", 82f),
            MsrTableColumn.Actions(92f, "Action")
        };

        private readonly MsrSatelliteRelayState[] _relays = new MsrSatelliteRelayState[MsrSatelliteOrbitalMath.MaxRelayCount];
        private readonly MsrSatelliteRelayState[] _orbitScratch = new MsrSatelliteRelayState[MsrSatelliteOrbitalMath.MaxRelayCount];
        private MsrPlanetOrbitalProfile _profile;
        private int _activeRelayCount;

        public void Draw(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot snap,
            MsrRack12U anchorRack,
            ref MsrTimedBanner feedback)
        {
            if (snap == null) return;

            _profile = MsrSatelliteDishService.ActivePlanetProfile;
            if (MsrUiRuntime.IsPreviewMode)
                _activeRelayCount = MsrSatelliteOrbitalMath.EvaluateRelays(in _profile, MsrGlobalMarketEngine.WorldMarketSeed, MsrGlobalMarketEngine.WorldCalendarSeconds, _relays);
            else
                _activeRelayCount = MsrSatelliteDishService.CopyCurrentRelays(_relays);
            MsrSiteSatelliteSummary sum = snap.SatelliteSummary;
            MsrSatelliteDishMode mode = MsrConfig.SatelliteDishMode;
            List<MsrSatelliteDishLiveInfo> dishes = snap.SatelliteDishes;

            // Mode & active warning banner
            if (mode == MsrSatelliteDishMode.Off)
            {
                MsrKit.Callout(
                    "SatModeOff",
                    MsrTone.Neutral,
                    "SATELLITE MODE: OFF",
                    "Satellite dish uplink simulation is disabled in Mod Config (Simulation -> SatelliteDishMode). WAN cards run at raw installed capacity.");
                ImGui.Spacing();
            }
            else if (mode == MsrSatelliteDishMode.MonitorOnly)
            {
                MsrKit.Callout(
                    "SatModeMon",
                    MsrTone.Info,
                    "SATELLITE MODE: MONITOR ONLY",
                    "Dishes, RF signal strength, and night-sky beacons are active for observation without capping WAN throughput. Switch SatelliteDishMode to Enforced in Mod Config to enforce dish caps.");
                ImGui.Spacing();
            }
            else if (sum.IsLegacyNoDishGrace)
            {
                MsrKit.Callout(
                    "SatLegacyGrace",
                    MsrTone.Warn,
                    "LEGACY GRACE — NO SATELLITE DISH",
                    "Active pre-dish contracts are preserved safely. Wire an outdoor Stationeers Satellite Dish (Small / Medium / Large) onto this Data Cable and lock any public anchor for 4 s to download the 7-day TLE Almanac and transition to full orbital WAN capacity.");
                ImGui.Spacing();
            }
            else if (!string.IsNullOrEmpty(sum.StatusNote))
            {
                MsrTone tone = sum.LockedDishes == 0 ? MsrTone.Danger : MsrTone.Warn;
                MsrKit.Callout(
                    "SatStatusNotice",
                    tone,
                    sum.IsStormActive ? "STORM RF ATTENUATION" : "SATELLITE UPLINK NOTICE",
                    sum.StatusNote);
                ImGui.Spacing();
            }

            if (mode != MsrSatelliteDishMode.Off && !sum.IsAlmanacSynced && !sum.IsLegacyNoDishGrace)
            {
                string anchorHint = _profile.Regime == MsrOrbitalRegime.GeoPlanet
                    ? "GEO-ALPHA (#1)"
                    : $"any {_profile.LagrangePrefix} Lagrange anchor (L1–L5)";
                string coldTitle = sum.AlmanacSyncProgress01 > 0.01f
                    ? $"DOWNLOADING ORBITAL ALMANAC ({sum.AlmanacSyncProgress01 * 100f:F0}%)"
                    : "COLD START — ORBITAL ALMANAC NOT SYNCED";
                string coldBody = sum.AlmanacSyncProgress01 > 0.01f
                    ? "Carrier uplink established — holding steady lock to finish downloading the 7-day TLE Orbital Almanac for IGSO & Walker LEO tracking."
                    : $"Public celestial anchors ({anchorHint}) are always known. Lock any Satellite Dish onto {anchorHint} for {MsrSatelliteOrbitalMath.AlmanacHandshakeSec:F0} s to download the 7-day Orbital Almanac (TLE) and unlock live IGSO & Walker LEO telemetry for Radar and IC10.";
                MsrKit.Callout(
                    "SatAlmanacColdStart",
                    sum.AlmanacSyncProgress01 > 0.01f ? MsrTone.Info : MsrTone.Warn,
                    coldTitle,
                    coldBody);
                ImGui.Spacing();
            }

            // Top 2-Column Responsive Layout: Polar Sky Radar (left) + Carrier Almanac & RF Environment (right)
            float availW = ImGui.GetContentRegionAvail().x;
            if (availW >= 780f)
            {
                float radarCardW = Mathf.Clamp(availW * 0.34f, 276f, 344f);

                if (ImGui.BeginChild("##SatRadarCol", new Vector2(radarCardW, 412f), false))
                    DrawPolarSkyRadarCard(ctx, snap, sum, dishes);
                ImGui.EndChild();

                ImGui.SameLine();

                if (ImGui.BeginChild("##SatAlmanacCol", new Vector2(0f, 412f), false))
                    DrawAlmanacAndEnvironmentCard(ctx, snap, sum, mode);
                ImGui.EndChild();
            }
            else
            {
                DrawPolarSkyRadarCard(ctx, snap, sum, dishes);
                ImGui.Spacing();
                DrawAlmanacAndEnvironmentCard(ctx, snap, sum, mode);
            }

            ImGui.Spacing();
            DrawWiredDishesSection(ctx, snap, anchorRack, sum, dishes, ref feedback);
        }

        private void DrawPolarSkyRadarCard(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot snap,
            MsrSiteSatelliteSummary sum,
            List<MsrSatelliteDishLiveInfo> dishes)
        {
            MsrImGuiWidgets.FramedCard(
                $"SatSkyRadar_{snap.ScopeId}",
                MsrImGuiStyle.CardBg,
                MsrImGuiStyle.Border,
                MsrImGuiStyle.AccentCyan,
                3f,
                padR =>
                {
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.AccentCyan, "POLAR SKY RADAR");
                    ImGui.SameLine();
                    MsrKit.HelpButton(ctx, MsrGuideTopicId.NetSatelliteDishes, "SatRadarHelp");

                    // Right-aligned Pop Out button for a freely-resizable floating Sky Radar window
                    bool popOpen = ctx != null && ctx.SatelliteRadarPopup.IsOpen;
                    string popLbl = popOpen ? "Popped##SatRadarPop" : "Pop Out##SatRadarPop";
                    float btnW = MsrImGuiWidgets.MeasureButtonWidth(popLbl);
                    ImGui.SameLine();
                    MsrImGuiWidgets.AlignRight(btnW + padR, minGap: 6f);
                    if (MsrImGuiWidgets.Button(popLbl, popOpen ? MsrImGuiStyle.TonePrimary : MsrImGuiStyle.ToneDark))
                        ctx?.SatelliteRadarPopup.Open(snap.ScopeId);
                    if (ImGui.IsItemHovered())
                        MsrImGuiWidgets.SetHoverHint(
                            "Open a separate draggable, resizable Polar Sky Radar window (stays visible across tabs and while walking around).",
                            MsrHintTone.Info, "POP OUT");

                    ImGui.Spacing();

                    float availW = Math.Max(200f, ImGui.GetContentRegionAvail().x - padR);
                    float size = Mathf.Clamp(availW, 200f, 268f);

                    DrawPolarSkyRadarCanvas(
                        in _profile,
                        _relays,
                        _activeRelayCount,
                        _orbitScratch,
                        dishes,
                        size,
                        availW,
                        showDetailedLabels: size >= 250f,
                        almanacSynced: sum.IsAlmanacSynced);

                    // Compact legend under radar
                    double lat = _profile.LatitudeDeg;
                    string hemi = lat >= 0.0 ? $"{lat:F1}°N" : $"{-lat:F1}°S";
                    MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.AccentCyan, $"{_profile.PlanetName} ({hemi}) · Mask {_profile.HorizonMaskDeg:F0}°");
                    string subLegend = sum.IsAlmanacSynced
                        ? $"{MsrSatelliteOrbitalMath.FormatRegimeShort(_profile.Regime)} · i={_profile.LeoInclinationDeg:F0}°"
                        : "Public anchors only · Lock any relay to sync LEO/IGSO";
                    MsrImGuiWidgets.TextEllipsis(sum.IsAlmanacSynced ? MsrImGuiStyle.TextMuted : MsrImGuiStyle.StatusWarn, subLegend);
                });
        }

        /// <summary>
        /// Shared Polar Sky Radar renderer used by both the inline card and <see cref="MsrSatelliteRadarPopupWindow"/>.
        /// Scales cleanly to any square <paramref name="size"/> (200 px inline up to 900+ px floating window).
        /// </summary>
        internal static void DrawPolarSkyRadarCanvas(
            in MsrPlanetOrbitalProfile profile,
            MsrSatelliteRelayState[] relays,
            int activeRelayCount,
            MsrSatelliteRelayState[] orbitScratch,
            List<MsrSatelliteDishLiveInfo> dishes,
            float size,
            float containerWidth,
            bool showDetailedLabels,
            bool almanacSynced = true)
        {
            float centerOffsetX = Math.Max(0f, (containerWidth - size) * 0.5f);
            if (centerOffsetX > 1f)
                ImGui.SetCursorPosX(ImGui.GetCursorPosX() + centerOffsetX);

            Vector2 origin = ImGui.GetCursorScreenPos();
            ImGui.Dummy(new Vector2(size, size));
            bool radarHovered = ImGui.IsItemHovered();
            Vector2 mousePos = ImGui.GetMousePos();

            ImDrawListPtr dl = ImGui.GetWindowDrawList();
            Vector2 center = new Vector2(origin.x + size * 0.5f, origin.y + size * 0.5f);
            float radius = size * 0.44f;
            float scale = Mathf.Clamp(size / 240f, 0.90f, 1.85f);

            uint bgCol      = ImGui.GetColorU32(new Vector4(0.04f, 0.06f, 0.09f, 1.0f));
            uint ringCol    = ImGui.GetColorU32(new Vector4(0.22f, 0.30f, 0.38f, 0.72f));
            uint axisCol    = ImGui.GetColorU32(new Vector4(0.18f, 0.24f, 0.32f, 0.55f));
            uint diagCol    = ImGui.GetColorU32(new Vector4(0.16f, 0.22f, 0.30f, 0.34f));
            uint txtCol     = ImGui.GetColorU32(MsrImGuiStyle.TextMuted);
            uint igsoCol    = ImGui.GetColorU32(new Vector4(0.45f, 0.78f, 1.00f, 0.48f));
            uint leoACol    = ImGui.GetColorU32(new Vector4(0.96f, 0.72f, 0.24f, 0.45f));
            uint leoBCol    = ImGui.GetColorU32(new Vector4(0.98f, 0.46f, 0.54f, 0.45f));

            // Radar disc & elevation rings (Horizon 0 deg, 30 deg, 60 deg)
            int circleSegs = size >= 340f ? 72 : 48;
            dl.AddCircleFilled(center, radius, bgCol, circleSegs);
            dl.AddCircle(center, radius, ringCol, circleSegs, 1.25f);
            dl.AddCircle(center, radius * (60f / 90f), ringCol, circleSegs, 1.0f);
            dl.AddCircle(center, radius * (30f / 90f), ringCol, Math.Max(32, circleSegs / 2), 1.0f);

            // Planet horizon / sulfuric cloud soup mask ring (6 deg Mars/Moons, 8 deg Vulcan, 18 deg Venus)
            float maskDeg = profile.HorizonMaskDeg;
            float maskR = radius * ((90f - maskDeg) / 90f);
            uint maskCol = maskDeg > 10f
                ? ImGui.GetColorU32(new Vector4(0.96f, 0.65f, 0.15f, 0.68f))
                : ImGui.GetColorU32(new Vector4(0.90f, 0.40f, 0.28f, 0.34f));
            dl.AddCircle(center, maskR, maskCol, circleSegs, maskDeg > 10f ? 1.6f : 1.0f);

            // N/S and E/W cross-lines (+ NE/NW/SE/SW diagonals when enlarged)
            dl.AddLine(new Vector2(center.x, center.y - radius), new Vector2(center.x, center.y + radius), axisCol, 1f);
            dl.AddLine(new Vector2(center.x - radius, center.y), new Vector2(center.x + radius, center.y), axisCol, 1f);
            if (showDetailedLabels)
            {
                float dOff = radius * 0.70710678f;
                dl.AddLine(new Vector2(center.x - dOff, center.y - dOff), new Vector2(center.x + dOff, center.y + dOff), diagCol, 1f);
                dl.AddLine(new Vector2(center.x - dOff, center.y + dOff), new Vector2(center.x + dOff, center.y - dOff), diagCol, 1f);
                dl.AddText(new Vector2(center.x + 3f, center.y - radius * (60f / 90f) + 2f), txtCol, "30°");
                dl.AddText(new Vector2(center.x + 3f, center.y - radius * (30f / 90f) + 2f), txtCol, "60°");
                if (size >= 340f)
                {
                    float lOff = (radius + 10f) * 0.70710678f;
                    dl.AddText(new Vector2(center.x + lOff - 6f, center.y - lOff - 7f), txtCol, "NE");
                    dl.AddText(new Vector2(center.x + lOff - 6f, center.y + lOff - 5f), txtCol, "SE");
                    dl.AddText(new Vector2(center.x - lOff - 12f, center.y + lOff - 5f), txtCol, "SW");
                    dl.AddText(new Vector2(center.x - lOff - 12f, center.y - lOff - 7f), txtCol, "NW");
                }
            }

            dl.AddText(new Vector2(center.x - 4f, center.y - radius - 14f), txtCol, "N");
            dl.AddText(new Vector2(center.x - 4f, center.y + radius + 2f), txtCol, "S");
            dl.AddText(new Vector2(center.x + radius + 5f, center.y - 6f), txtCol, "E");
            dl.AddText(new Vector2(center.x - radius - 14f, center.y - 6f), txtCol, "W");

            int seed = MsrGlobalMarketEngine.WorldMarketSeed;
            double calNow = MsrGlobalMarketEngine.WorldCalendarSeconds;

            // 1. Draw deep-space orbital track (Mars IGSO figure-8 once synced, OR Vulcan/Venus public moving L1 arc)
            if (profile.Regime == MsrOrbitalRegime.GeoPlanet && almanacSynced)
            {
                const int igsoSegs = 48;
                for (int s = 0; s < igsoSegs; s++)
                {
                    double t0 = (s / (double)igsoSegs) * MsrSatelliteOrbitalMath.IgsoOrbitPeriodSec;
                    double t1 = ((s + 0.65) / (double)igsoSegs) * MsrSatelliteOrbitalMath.IgsoOrbitPeriodSec;
                    MsrSatelliteOrbitalMath.EvaluateRelays(in profile, seed, t0, orbitScratch);
                    Vector2 p0 = ProjectSkyPoint(center, radius, orbitScratch[1].AzimuthDeg, orbitScratch[1].ZenithDeg);
                    MsrSatelliteOrbitalMath.EvaluateRelays(in profile, seed, t1, orbitScratch);
                    Vector2 p1 = ProjectSkyPoint(center, radius, orbitScratch[1].AzimuthDeg, orbitScratch[1].ZenithDeg);
                    dl.AddLine(p0, p1, igsoCol, 1.3f);
                }
            }
            else if (profile.Regime == MsrOrbitalRegime.MovingLagrangePlanet)
            {
                const int lagSegs = 48;
                for (int s = 0; s < lagSegs; s++)
                {
                    double t0 = (s / (double)lagSegs) * MsrSatelliteOrbitalMath.PlanetDayPeriodSec;
                    double t1 = ((s + 0.65) / (double)lagSegs) * MsrSatelliteOrbitalMath.PlanetDayPeriodSec;
                    MsrSatelliteOrbitalMath.EvaluateRelays(in profile, seed, t0, orbitScratch);
                    MsrSatelliteRelayState a0 = orbitScratch[0];
                    MsrSatelliteOrbitalMath.EvaluateRelays(in profile, seed, t1, orbitScratch);
                    MsrSatelliteRelayState a1 = orbitScratch[0];
                    if (a0.ElevationDeg < 1f || a1.ElevationDeg < 1f) continue;
                    dl.AddLine(
                        ProjectSkyPoint(center, radius, a0.AzimuthDeg, a0.ZenithDeg),
                        ProjectSkyPoint(center, radius, a1.AzimuthDeg, a1.ZenithDeg),
                        igsoCol, 1.25f);
                }
            }

            // 2. Draw live short diagonal pass arcs (+/- 90 s) for currently visible Walker(8/2/1) LEO satellites (once TLE synced!)
            int leoStart = MsrSatelliteOrbitalMath.GetLeoStartIndex(profile.Regime);
            if (almanacSynced)
            {
                for (int li = leoStart; li < activeRelayCount; li++)
                {
                    if (relays[li].ElevationDeg < -8f) continue;
                    uint arcCol = relays[li].LeoPlane == 0 ? leoACol : leoBCol;
                    bool hasPrev = false;
                    Vector2 prevPt = Vector2.zero;
                    for (int dt = -90; dt <= 90; dt += 18)
                    {
                        double sampleT = calNow + dt;
                        if (sampleT < 0.0) sampleT += MsrSatelliteOrbitalMath.RepeatCycleSec;
                        MsrSatelliteOrbitalMath.EvaluateRelays(in profile, seed, sampleT, orbitScratch);
                        MsrSatelliteRelayState sr = orbitScratch[li];
                        if (sr.ElevationDeg < 1f)
                        {
                            hasPrev = false;
                            continue;
                        }
                        Vector2 pt = ProjectSkyPoint(center, radius, sr.AzimuthDeg, sr.ZenithDeg);
                        if (hasPrev)
                            dl.AddLine(prevPt, pt, arcCol, 1.3f);
                        prevPt = pt;
                        hasPrev = true;
                    }
                }
            }

            string hoverTip = null;
            float bestHoverDist = 14f * Mathf.Min(scale, 1.35f);

            // 3. Draw all visible telemetry relays (public anchors always; IGSO & Walker LEO once TLE synced)
            for (int i = 0; i < activeRelayCount; i++)
            {
                MsrSatelliteRelayState r = relays[i];
                if (!MsrSatelliteOrbitalMath.IsRelayVisibleToTelemetry(r.Id, almanacSynced)) continue;
                if (r.ElevationDeg < 0.5f) continue;

                Vector2 pt = ProjectSkyPoint(center, radius, r.AzimuthDeg, r.ZenithDeg);
                Vector4 colV = GetRelayColor(r);
                if (!r.IsAboveHorizon)
                    colV.w = 0.42f;
                uint col = ImGui.GetColorU32(colV);

                if (r.IsLowOrbit)
                {
                    float dotR = 3.6f * Mathf.Min(scale, 1.45f);
                    float pulseR = dotR + 0.8f + 1.1f * (0.5f + 0.5f * Mathf.Sin(MsrUiRuntime.UnscaledTime * 4.0f + i));
                    dl.AddCircle(pt, pulseR + 1.6f, ImGui.GetColorU32(new Vector4(colV.x, colV.y, colV.z, colV.w * 0.45f)), 18, 1.15f);
                    dl.AddCircleFilled(pt, dotR, col, 16);
                }
                else if (r.IsMoving)
                {
                    float dotR = 3.8f * Mathf.Min(scale, 1.45f);
                    dl.AddCircle(pt, dotR + 2.4f, ImGui.GetColorU32(new Vector4(colV.x, colV.y, colV.z, 0.42f)), 18, 1.15f);
                    dl.AddCircleFilled(pt, dotR, col, 16);
                }
                else
                {
                    float d = 4.8f * Mathf.Min(scale, 1.45f);
                    dl.AddQuadFilled(
                        new Vector2(pt.x, pt.y - d),
                        new Vector2(pt.x + d, pt.y),
                        new Vector2(pt.x, pt.y + d),
                        new Vector2(pt.x - d, pt.y),
                        col);
                }

                string shortLbl = r.Id == MsrSatelliteRelayId.GeoAlpha ? "GEO"
                                : (r.Id == MsrSatelliteRelayId.IgsoOptic ? "IGSO" : r.Code);
                dl.AddText(new Vector2(pt.x + 6f * Mathf.Min(scale, 1.35f), pt.y - 6f), col, shortLbl);

                if (radarHovered)
                {
                    float dist = Vector2.Distance(mousePos, pt);
                    if (dist < bestHoverDist)
                    {
                        bestHoverDist = dist;
                        string bonus = r.IsLowOrbit ? " · 2x LEO BW" : string.Empty;
                        hoverTip = $"#{r.SignalId} {r.Code} ({r.DisplayName}) · World H {r.AzimuthDeg:F1}° · V {r.ZenithDeg:F1}° (El {r.ElevationDeg:F1}°) · T1–T{r.MaxTier} ({r.BaseLatencyMs} ms{bonus})";
                    }
                }
            }

            // 4. Draw wired Satellite Dish aim crosshairs (+ dish label & lock tether in pop-out mode!)
            if (dishes != null)
            {
                float cScale = Mathf.Min(scale, 1.45f);
                for (int i = 0; i < dishes.Count; i++)
                {
                    MsrSatelliteDishLiveInfo d = dishes[i];
                    if (d == null || d.IsIgnoredTrading) continue;

                    Vector2 pt = ProjectSkyPoint(center, radius, d.WorldAimAzimuthDeg, d.WorldAimZenithDeg);
                    Vector4 cVec = d.Eval.LinkState == MsrSatelliteLinkState.Locked ? MsrImGuiStyle.StatusOk
                                 : (d.Eval.LinkState == MsrSatelliteLinkState.Degraded || d.Eval.LinkState == MsrSatelliteLinkState.Weak) ? MsrImGuiStyle.StatusWarn
                                 : MsrImGuiStyle.StatusErr;
                    uint cU32 = ImGui.GetColorU32(cVec);

                    // Draw subtle lock line from dish crosshair to locked relay when enlarged
                    if (showDetailedLabels && d.Eval.LockedRelay != MsrSatelliteRelayId.None &&
                        MsrSatelliteOrbitalMath.IsRelayVisibleToTelemetry(d.Eval.LockedRelay, almanacSynced))
                    {
                        int lockIdx = MsrSatelliteOrbitalMath.FindRelayIndexById(relays, activeRelayCount, d.Eval.LockedRelay);
                        if (lockIdx >= 0 && relays[lockIdx].ElevationDeg >= 0.5f)
                        {
                            Vector2 rPt = ProjectSkyPoint(center, radius, relays[lockIdx].AzimuthDeg, relays[lockIdx].ZenithDeg);
                            dl.AddLine(pt, rPt, ImGui.GetColorU32(new Vector4(cVec.x, cVec.y, cVec.z, 0.40f)), 1.2f);
                        }
                    }

                    float arm = 5.8f * cScale;
                    dl.AddCircle(pt, 4.4f * cScale, cU32, 18, 1.5f);
                    dl.AddLine(new Vector2(pt.x - arm, pt.y), new Vector2(pt.x + arm, pt.y), cU32, 1.35f);
                    dl.AddLine(new Vector2(pt.x, pt.y - arm), new Vector2(pt.x, pt.y + arm), cU32, 1.35f);

                    if (size >= 320f && !string.IsNullOrEmpty(d.DisplayName))
                    {
                        string tag = d.DisplayName.Length > 10 ? d.DisplayName.Substring(0, 10) : d.DisplayName;
                        dl.AddText(new Vector2(pt.x + arm + 3f, pt.y - 12f), cU32, tag);
                    }

                    if (radarHovered)
                    {
                        float dist = Vector2.Distance(mousePos, pt);
                        if (dist < bestHoverDist)
                        {
                            bestHoverDist = dist;
                            hoverTip = $"{d.DisplayName} · Aim H {d.WorldAimAzimuthDeg:F1}° / V {d.WorldAimZenithDeg:F1}° · Signal {d.Eval.SignalPct}% ({MsrSatelliteOrbitalMath.FormatLinkStateShort(d.Eval.LinkState)}) · {d.Eval.EffectiveBandwidthGbps:F1} Gbps";
                        }
                    }
                }
            }

            if (radarHovered)
            {
                MsrImGuiWidgets.SetHoverHint(
                    hoverTip ?? $"Polar Sky Radar ({profile.PlanetName}, {profile.HorizonMaskDeg:F0}° mask): Diamonds = fixed relays (GEO / Moon Lagrange). Ringed dots = moving deep relays (IGSO / Star-Planet Lagrange). Gold/Coral = tilted 2-plane Walker(8/2/1) T4 LEO passes. Crosshairs = wired Dishes.",
                    MsrHintTone.Info, "RADAR");
            }
        }

        private void DrawAlmanacAndEnvironmentCard(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot snap,
            MsrSiteSatelliteSummary sum,
            MsrSatelliteDishMode mode)
        {
            MsrImGuiWidgets.FramedCard(
                $"SatAlmanac_{snap.ScopeId}",
                MsrImGuiStyle.CardBg,
                MsrImGuiStyle.Border,
                MsrImGuiStyle.UnitNetwork,
                3f,
                padR =>
                {
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextPrimary, "ORBITAL CARRIER ALMANAC & RF ENVIRONMENT");
                    ImGui.SameLine();
                    MsrImGuiWidgets.Badge(_profile.PlanetName.ToUpperInvariant(), MsrImGuiStyle.AccentCyan);
                    ImGui.SameLine();
                    string modeBadge = mode == MsrSatelliteDishMode.Enforced ? "ENFORCED"
                                     : mode == MsrSatelliteDishMode.MonitorOnly ? "MONITOR ONLY"
                                     : "OFF";
                    Vector4 modeCol = mode == MsrSatelliteDishMode.Enforced ? MsrImGuiStyle.StatusOk
                                    : mode == MsrSatelliteDishMode.MonitorOnly ? MsrImGuiStyle.AccentCyan
                                    : MsrImGuiStyle.TextMuted;
                    MsrImGuiWidgets.Badge(modeBadge, modeCol);
                    if (mode != MsrSatelliteDishMode.Off)
                    {
                        ImGui.SameLine();
                        string tleBadge;
                        Vector4 tleCol;
                        if (sum.IsAlmanacSynced)
                        {
                            bool liveRefresh = sum.LockedDishes > 0 || sum.DegradedOrWeakDishes > 0;
                            tleBadge = liveRefresh
                                ? $"TLE LIVE · {sum.AlmanacRemainingDays:F1}d"
                                : $"TLE CACHED · {sum.AlmanacRemainingDays:F1}d";
                            tleCol = sum.AlmanacRemainingDays < MsrSatelliteOrbitalMath.AlmanacWarnDays
                                ? MsrImGuiStyle.StatusWarn
                                : MsrImGuiStyle.StatusOk;
                        }
                        else if (sum.AlmanacSyncProgress01 > 0.01f)
                        {
                            tleBadge = $"SYNCING TLE {sum.AlmanacSyncProgress01 * 100f:F0}%";
                            tleCol = MsrImGuiStyle.AccentCyan;
                        }
                        else
                        {
                            tleBadge = "NO TLE SYNC";
                            tleCol = MsrImGuiStyle.StatusWarn;
                        }
                        MsrImGuiWidgets.Badge(tleBadge, tleCol);
                        if (ImGui.IsItemHovered())
                        {
                            string tleTip = sum.IsAlmanacSynced
                                ? $"7-Day Orbital Almanac (TLE) cached ({sum.AlmanacRemainingDays:F1} of {MsrSatelliteOrbitalMath.AlmanacCacheDays:F0} days remaining). Any active Satellite Dish lock automatically keeps the cache topped up across storms and outages."
                                : $"Cold Start: Public anchors (GEO / Lagrange L1–L5) are always visible. Lock any dish onto a public anchor for {MsrSatelliteOrbitalMath.AlmanacHandshakeSec:F0} s to download the 7-day TLE Almanac and unlock IGSO & Walker LEO telemetry.";
                            MsrImGuiWidgets.SetHoverHint(tleTip, MsrHintTone.Info, "TLE");
                        }
                    }
                    ImGui.Spacing();

                    // Compact live summary metrics
                    string envLabel = sum.IsStormActive
                        ? $"STORM ({sum.EnvPropagation01 * 100f:F0}% RF)"
                        : (sum.EnvPropagation01 >= 0.99f ? "Vacuum (100% RF)" : $"Atmo ({sum.EnvPropagation01 * 100f:F0}% RF)");
                    Vector4 envCol = sum.IsStormActive ? MsrImGuiStyle.StatusWarn
                                   : (sum.EnvPropagation01 >= 0.92f ? MsrImGuiStyle.StatusOk : MsrImGuiStyle.AccentCyan);

                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "Sky RF:");
                    ImGui.SameLine();
                    MsrImGuiWidgets.TextColored(envCol, envLabel);
                    ImGui.SameLine(0f, 16f);
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "Dish Cap:");
                    ImGui.SameLine();
                    Vector4 capCol = sum.TotalEffectiveDishGbps + 0.05f < snap.RawWanCardBandwidthGbps && mode == MsrSatelliteDishMode.Enforced && !sum.IsLegacyNoDishGrace
                        ? MsrImGuiStyle.StatusWarn
                        : MsrImGuiStyle.StatusOk;
                    MsrImGuiWidgets.TextColored(capCol, $"{sum.TotalEffectiveDishGbps:F1} Gbps");
                    ImGui.SameLine();
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, $"(WAN cards {snap.RawWanCardBandwidthGbps:F1} Gbps)");
                    if (sum.AverageRfJitterMs > 0.2f)
                    {
                        ImGui.SameLine(0f, 14f);
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.StatusWarn, $"+{sum.AverageRfJitterMs:F0} ms RF jitter");
                    }

                    ImGui.Spacing();

                    // Scrollable Almanac table so all 10-12 planet relays (Lagrange + 8-sat Walker LEO) display cleanly
                    float tableChildH = Math.Max(140f, ImGui.GetContentRegionAvail().y - 38f);
                    if (ImGui.BeginChild("##SatAlmanacScroll", new Vector2(0f, tableChildH), false))
                    {
                        if (MsrKit.BeginDataTable("##SatAlmanacTable", AlmanacColumns))
                        {
                            for (int i = 0; i < _activeRelayCount; i++)
                            {
                                MsrSatelliteRelayState r = _relays[i];
                                ImGui.TableNextRow(ImGuiTableRowFlags.None, MsrKit.DataRowHeight - 3f);
                                bool known = MsrSatelliteOrbitalMath.IsRelayVisibleToTelemetry(r.Id, sum.IsAlmanacSynced);
                                bool visible = known && r.IsAboveHorizon;
                                Vector4 col = !visible ? MsrImGuiStyle.TextMuted : GetRelayColor(r);

                                ImGui.TableSetColumnIndex(0);
                                MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, $"#{r.SignalId}");

                                ImGui.TableSetColumnIndex(1);
                                MsrImGuiWidgets.TextColored(col, r.Code);

                                ImGui.TableSetColumnIndex(2);
                                string orbLbl;
                                if (!known) orbLbl = r.IsLowOrbit ? (r.LeoPlane == 0 ? "Plane A" : "Plane B") : "IGSO Fig-8";
                                else if (r.Id == MsrSatelliteRelayId.GeoAlpha) orbLbl = "Fixed GEO";
                                else if (r.Id == MsrSatelliteRelayId.IgsoOptic) orbLbl = "IGSO Fig-8";
                                else if (r.IsLagrange) orbLbl = r.IsMoving ? (visible ? "Lagrange" : "Masked") : "Fixed L-Pt";
                                else orbLbl = visible ? (r.LeoPlane == 0 ? "Plane A" : "Plane B") : (r.ElevationDeg >= 0f ? "Masked" : "Below Horz");
                                MsrImGuiWidgets.TextColored(visible ? MsrImGuiStyle.TextSecondary : MsrImGuiStyle.TextMuted, orbLbl);

                                ImGui.TableSetColumnIndex(3);
                                if (!known)
                                {
                                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.StatusWarn, "NO TLE SYNC");
                                    if (ImGui.IsItemHovered())
                                        MsrImGuiWidgets.SetHoverHint(
                                            $"{r.Code} requires an Orbital Almanac (TLE) download. Lock any Satellite Dish onto a public anchor (GEO / Lagrange L1–L5) for {MsrSatelliteOrbitalMath.AlmanacHandshakeSec:F0} s to unlock 7-day cached ephemeris for all IGSO & Walker LEO relays.",
                                            MsrHintTone.Warn, "TLE");
                                }
                                else
                                {
                                    string hvText = visible
                                        ? $"{r.AzimuthDeg:F1}° / {r.ZenithDeg:F1}°"
                                        : $"{r.AzimuthDeg:F0}° / {r.ZenithDeg:F0}° set";
                                    MsrImGuiWidgets.TextColored(visible ? MsrImGuiStyle.TextPrimary : MsrImGuiStyle.TextMuted, hvText);
                                    if (ImGui.IsItemHovered())
                                    {
                                        byte memOp = MsrSatelliteOrbitalMath.GetRelayMemoryOpCode(r.Id);
                                        string horzNote = visible
                                            ? $"Lockable ({r.ElevationDeg:F1}° above horizon)"
                                            : $"Below {_profile.HorizonMaskDeg:F0}° mask ({r.ElevationDeg:F1}° El) — clamp V <= {90f - _profile.HorizonMaskDeg - 1f:F0}° in IC10 to pre-slew!";
                                        MsrImGuiWidgets.SetHoverHint(
                                            $"{r.DisplayName} (SignalID {r.SignalId} · Mem Addr {i}, OP {memOp}) · World Az {r.AzimuthDeg:F1}° · Zenith V {r.ZenithDeg:F1}° · {horzNote}",
                                            MsrHintTone.Metric, r.Code);
                                    }
                                }

                                ImGui.TableSetColumnIndex(4);
                                string tierLbl = r.IsLowOrbit
                                    ? $"T4 · {r.BaseLatencyMs}ms · 2x BW"
                                    : $"T{r.MaxTier} · {r.BaseLatencyMs}ms";
                                MsrImGuiWidgets.TextColored(visible ? MsrImGuiStyle.TextSecondary : MsrImGuiStyle.TextMuted, tierLbl);

                                ImGui.TableSetColumnIndex(5);
                                string ideal = !r.IsMoving ? "Any Dish (aim once)"
                                             : (!r.IsLowOrbit ? "Medium / Large + IC10"
                                             : "2x Medium (IC10 handoff)");
                                MsrImGuiWidgets.TextEllipsis(visible ? MsrImGuiStyle.TextSecondary : MsrImGuiStyle.TextMuted, ideal);
                            }
                            MsrKit.EndDataTable();
                        }
                    }
                    ImGui.EndChild();

                    ImGui.Spacing();
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.AccentCyan, "IC10 Raw Ephemeris (any 12U Rack):");
                    ImGui.SameLine();
                    MsrImGuiWidgets.TextEllipsis(
                        MsrImGuiStyle.TextSecondary,
                        $"s rack SignalID 1..{_activeRelayCount} -> l H/V  ·  or Internal Memory `get` 0..13 + `ext` (see F1 Stationpedia)");
                    if (ImGui.IsItemHovered())
                        MsrImGuiWidgets.SetHoverHint(
                            $"Simple pins: write SignalID (1..{_activeRelayCount}), then read Horizontal [0..360), Vertical [0..180] (<{90f - _profile.HorizonMaskDeg:F0}° lockable), SignalStrength [0..100]. " +
                            "Internal Memory (16 packed LogicStack words, see F1 Stationpedia -> 12U Server Rack): " +
                            "Addrs 0..11 = 1 relay/slot (OP 1=Deep, 2=LeoPlaneA, 3=LeoPlaneB | 8-15 Lockable | 16-31 Horiz*10 | 32-47 Vert*10); " +
                            "Addr 12 = SiteUplink (OP 4: Signal%, SkyRF%, Storm, Gbps*10); Addr 13 = PlanetProfile (OP 5: RelayCount, MaskDeg, MaxVert).",
                            MsrHintTone.Info, "IC10");
                });
        }

        private void DrawWiredDishesSection(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot snap,
            MsrRack12U anchorRack,
            MsrSiteSatelliteSummary sum,
            List<MsrSatelliteDishLiveInfo> dishes,
            ref MsrTimedBanner feedback)
        {
            MsrImGuiWidgets.SectionHeader(
                $"WIRED SATELLITE DISHES ({(dishes != null ? dishes.Count : 0)})",
                "Small (5G GEO / 10G LEO, fast) · Medium (25G GEO / 50G LEO, agile LEO workhorse) · Large (100G GEO/IGSO bulk trunk, slow heavy motors)");
            ImGui.Spacing();

            if (dishes == null || dishes.Count == 0)
            {
                MsrImGuiWidgets.FramedCard(
                    $"SatNoDishes_{snap.ScopeId}",
                    MsrImGuiStyle.CardBg,
                    MsrImGuiStyle.Border,
                    MsrImGuiStyle.StatusWarn,
                    3f,
                    padR =>
                    {
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextPrimary, "No Stationeers Satellite Dishes detected on this Data Cable.");
                        string emptyAnchor = _profile.Regime == MsrOrbitalRegime.GeoPlanet
                            ? "GEO-ALPHA (T2), then IGSO-OPTIC (T3) or Walker LEO (T4 2ms + 2x BW)"
                            : $"{_profile.LagrangePrefix} Lagrange L1–L5 (T1–T3) or Walker {_profile.LeoCodePrefix} (T4 2ms + 2x BW)";
                        MsrImGuiWidgets.TextColored(
                            MsrImGuiStyle.TextSecondary,
                            $"Build a Small, Medium, or Large Satellite Dish outdoors, connect Power & Data to this datacenter network, turn ON, and aim at {emptyAnchor}.");
                    });
                return;
            }

            if (MsrKit.BeginDataTable("##SatDishesTable", DishColumns, alignToFrame: true))
            {
                for (int i = 0; i < dishes.Count; i++)
                {
                    MsrSatelliteDishLiveInfo d = dishes[i];
                    if (d == null) continue;

                    ImGui.TableNextRow(ImGuiTableRowFlags.None, MsrKit.DataRowHeight + 4f);
                    MsrSatelliteDishSpecs specs = MsrSatelliteOrbitalMath.GetDishSpecs(d.Tier);
                    MsrSatelliteDishEval ev = d.Eval;
                    bool onLeo = MsrSatelliteOrbitalMath.IsLeoRelay(ev.LockedRelay);

                    // Col 0: Dish name + type
                    ImGui.TableSetColumnIndex(0);
                    MsrImGuiWidgets.TextEllipsis(
                        d.IsIgnoredTrading ? MsrImGuiStyle.TextMuted : MsrImGuiStyle.TextPrimary,
                        $"{d.DisplayName}  ({specs.Label})");

                    // Col 1: Locked Relay
                    ImGui.TableSetColumnIndex(1);
                    int lockedIdx = MsrSatelliteOrbitalMath.FindRelayIndexById(_relays, _activeRelayCount, ev.LockedRelay);
                    if (lockedIdx >= 0)
                    {
                        MsrSatelliteRelayState r = _relays[lockedIdx];
                        MsrImGuiWidgets.TextColored(GetRelayColor(r), r.Code);
                    }
                    else
                    {
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "--");
                    }

                    // Col 2: RF Signal status + percentage
                    ImGui.TableSetColumnIndex(2);
                    Vector4 stCol = ev.LinkState == MsrSatelliteLinkState.Locked ? MsrImGuiStyle.StatusOk
                                  : (ev.LinkState == MsrSatelliteLinkState.Degraded || ev.LinkState == MsrSatelliteLinkState.Weak) ? MsrImGuiStyle.StatusWarn
                                  : ev.LinkState == MsrSatelliteLinkState.IgnoredTrading ? MsrImGuiStyle.TextMuted
                                  : MsrImGuiStyle.StatusErr;
                    string stLbl = ev.LinkState == MsrSatelliteLinkState.Locked ||
                                   ev.LinkState == MsrSatelliteLinkState.Degraded ||
                                   ev.LinkState == MsrSatelliteLinkState.Weak
                        ? $"{ev.SignalPct}% · {MsrSatelliteOrbitalMath.FormatLinkStateShort(ev.LinkState)}"
                        : MsrSatelliteOrbitalMath.FormatLinkStateShort(ev.LinkState);
                    MsrImGuiWidgets.TextColored(stCol, stLbl);
                    if (ImGui.IsItemHovered())
                    {
                        string tip = ev.LinkState == MsrSatelliteLinkState.Obstructed
                            ? "Dish is inside a room or its aim beam hits terrain/walls. Move it outdoors with clear sky line-of-sight."
                            : ev.LinkState == MsrSatelliteLinkState.IgnoredTrading
                                ? "Marked as Vanilla Trading Dish — ignored by Datacenter WAN & power hooks."
                                : $"Modulation {MsrSatelliteOrbitalMath.FormatModulationLabel(ev.LinkState)} · Aim error {ev.AngularErrorDeg:F1}° (beam ±{specs.HalfBeamDeg:F0}°) · Power boost {ev.PowerSignalBoost:F2}x · Sky RF {ev.EnvPropagation01 * 100f:F0}% · Jitter +{ev.JitterMs:F0} ms" +
                                  (onLeo ? " · Close-Range LEO Bonus (2.0x BW, +10% RF margin)" : string.Empty);
                        MsrImGuiWidgets.SetHoverHint(tip, MsrHintTone.Metric, "RF");
                    }

                    // Col 3: Link Gbps
                    ImGui.TableSetColumnIndex(3);
                    float ratedCap = ev.RatedBandwidthGbps > 0.1f ? ev.RatedBandwidthGbps : specs.RatedBandwidthGbps;
                    if (d.IsIgnoredTrading || !d.IsOnline)
                    {
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, $"0.0 / {specs.RatedBandwidthGbps:F0} Gbps");
                    }
                    else
                    {
                        string bwLbl = onLeo
                            ? $"{ev.EffectiveBandwidthGbps:F1} / {ratedCap:F0}G (2x)"
                            : $"{ev.EffectiveBandwidthGbps:F1} / {ratedCap:F0} Gbps";
                        MsrImGuiWidgets.TextColored(
                            ev.EffectiveBandwidthGbps > 0.05f ? (onLeo ? MsrImGuiStyle.GetTierVec(4) : MsrImGuiStyle.TextPrimary) : MsrImGuiStyle.StatusErr,
                            bwLbl);
                    }

                    // Col 4: IC10 Placement Yaw Offset (exact value to subtract from World H in IC10!)
                    ImGui.TableSetColumnIndex(4);
                    int yawRounded = ((int)Math.Round(d.CalibratedAzOffsetDeg)) % 360;
                    if (yawRounded < 0) yawRounded += 360;
                    MsrImGuiWidgets.TextColored(
                        d.IsIgnoredTrading ? MsrImGuiStyle.TextMuted : MsrImGuiStyle.AccentCyan,
                        $"{yawRounded}°");
                    if (ImGui.IsItemHovered())
                    {
                        string dirHint = yawRounded == 0 ? "North (0°)"
                                       : yawRounded == 90 ? "East (90°)"
                                       : yawRounded == 180 ? "South (180°)"
                                       : yawRounded == 270 ? "West (270°)"
                                       : $"{yawRounded}°";
                        MsrImGuiWidgets.SetHoverHint(
                            $"When this dish's Horizontal knob is 0°, it tilts toward {dirHint}. In IC10, set YAW_OFFSET = {yawRounded} (`sub rH worldH {yawRounded}`) — any placement rotation works!",
                            MsrHintTone.Info, "YAW");
                    }

                    // Col 5: Local Aim -> Recommended local targets (respecting Cold-Start TLE Almanac visibility)
                    ImGui.TableSetColumnIndex(5);
                    bool secondaryPublic = _profile.Regime != MsrOrbitalRegime.GeoPlanet; // Mars #2 is IGSO (requires TLE sync)
                    bool showSecondary = sum.IsAlmanacSynced || secondaryPublic;
                    string aimText;
                    if (ev.LockedRelay != MsrSatelliteRelayId.None)
                    {
                        aimText = $"H {d.RawLocalHorizontalDeg:F0}° V {d.RawLocalVerticalDeg:F0}°  (Δ {ev.AngularErrorDeg:F1}°)";
                    }
                    else
                    {
                        bool preferPrimary = !showSecondary || d.Tier == MsrSatelliteDishTier.Small || !d.TargetSecondaryDeepVisible;
                        float recH = preferPrimary ? d.TargetPrimaryDeepLocalH : d.TargetSecondaryDeepLocalH;
                        float recV = preferPrimary ? d.TargetPrimaryDeepLocalV : d.TargetSecondaryDeepLocalV;
                        string recName = preferPrimary ? d.TargetPrimaryDeepCode : d.TargetSecondaryDeepCode;
                        aimText = $"H {d.RawLocalHorizontalDeg:F0}° V {d.RawLocalVerticalDeg:F0}° -> {recName} {recH:F0}°/{recV:F0}°";
                    }
                    MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextSecondary, aimText);
                    if (ImGui.IsItemHovered())
                    {
                        string calNote = d.HasCalibratedOffset
                            ? $"IC10 Yaw Offset {yawRounded}° (live-verified)"
                            : $"IC10 Yaw Offset {yawRounded}° (from placement)";
                        string secStr = showSecondary
                            ? $" | {d.TargetSecondaryDeepCode} H {d.TargetSecondaryDeepLocalH:F1}° V {d.TargetSecondaryDeepLocalV:F1}°"
                            : string.Empty;
                        string leoStr = sum.IsAlmanacSynced && !string.IsNullOrEmpty(d.TargetBestLeoCode)
                            ? $" | {d.TargetBestLeoCode}: H {d.TargetBestLeoLocalH:F1}° V {d.TargetBestLeoLocalV:F1}°{(d.TargetBestLeoVisible ? "" : " (rising)")}"
                            : (!sum.IsAlmanacSynced ? " | Lock anchor to sync TLE Almanac" : string.Empty);
                        MsrImGuiWidgets.SetHoverHint(
                            $"Local knob targets for '{d.DisplayName}': {d.TargetPrimaryDeepCode} H {d.TargetPrimaryDeepLocalH:F1}° V {d.TargetPrimaryDeepLocalV:F1}°{secStr}{leoStr} · {calNote}",
                            MsrHintTone.Info, "AIM");
                    }

                    // Col 6: Transmit Power (continuous clamped Datacenter RF wattage)
                    ImGui.TableSetColumnIndex(6);
                    string pwrText = !d.IsOnline ? "OFF"
                                   : (d.SettingWatts >= 1000f ? $"{d.SettingWatts / 1000f:F2} kW" : $"{d.SettingWatts:F0} W");
                    MsrImGuiWidgets.TextColored(
                        d.IsOnline && !d.IsIgnoredTrading ? MsrImGuiStyle.AccentOrange : MsrImGuiStyle.TextMuted,
                        pwrText);
                    if (ImGui.IsItemHovered())
                    {
                        string clampNote = d.RawDialWatts > d.MaxWatts + 1f
                            ? $" (vanilla dial {d.RawDialWatts:F0} W safely clamped to {d.MaxWatts:F0} W continuous)"
                            : string.Empty;
                        MsrImGuiWidgets.SetHoverHint(
                            $"Continuous Datacenter TX draw: {d.SettingWatts:F0} W (100% RF @ {d.MaxWatts:F0} W · range {d.MinWatts:F0}–{d.MaxWatts:F0} W){clampNote}. Higher watts boost link Gbps and give storm fade margin.",
                            MsrHintTone.Metric, "PWR");
                    }

                    // Col 7: Actions (Ignore for Vanilla Trading / Claim)
                    ImGui.TableSetColumnIndex(7);
                    string btnLbl = d.IsIgnoredTrading ? $"Claim##SatAct_{d.ReferenceId}" : $"Ignore##SatAct_{d.ReferenceId}";
                    MsrButtonTone tone = d.IsIgnoredTrading ? MsrImGuiStyle.TonePrimary : MsrImGuiStyle.ToneDark;
                    if (!ctx.ViewOnly && MsrImGuiWidgets.Button(btnLbl, tone))
                    {
                        bool nextIgnored = !d.IsIgnoredTrading;
                        ctx.Motherboard?.SendSetSatelliteDishIgnored(anchorRack, d.ReferenceId, nextIgnored);
                        feedback.Show(
                            nextIgnored
                                ? $"Marked '{d.DisplayName}' as Vanilla Trading Dish (ignored by datacenter)."
                                : $"Claimed '{d.DisplayName}' as a Datacenter Satellite Uplink.",
                            3.5f, MsrImGuiStyle.AccentCyan);
                        ctx.RequestRefresh();
                    }
                    if (ImGui.IsItemHovered())
                        MsrImGuiWidgets.SetHoverHint(
                            d.IsIgnoredTrading
                                ? "Reclaim this dish as a Datacenter Satellite Uplink."
                                : "Ignore this dish so you can use it for vanilla Stationeers NPC trading without triggering datacenter alarms.",
                            MsrHintTone.Info, "DISH");
                }

                MsrKit.EndDataTable();
            }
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

        private static Vector2 ProjectSkyPoint(Vector2 center, float radius, float azDeg, float zenithDeg)
        {
            float r = (Mathf.Clamp(zenithDeg, 0f, 90f) / 90f) * radius;
            float rad = azDeg * Mathf.Deg2Rad;
            // North (0 deg) = up (-Y in screen space), East (90 deg) = right (+X)
            return new Vector2(
                center.x + Mathf.Sin(rad) * r,
                center.y - Mathf.Cos(rad) * r);
        }
    }
}
