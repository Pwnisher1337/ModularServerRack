using System;
using System.Collections.Generic;
using ImGuiNET;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Detachable, freely-resizable floating Polar Sky Radar window (<see cref="IMsrPopupWindow"/>).
    /// Scales the radar disc, elevation rings, diagonal Walker LEO pass arcs, and wired dish aim crosshairs
    /// dynamically to any window size, and stays open across tab switches and Resume/Pinned mode.
    /// </summary>
    internal sealed class MsrSatelliteRadarPopupWindow : IMsrPopupWindow
    {
        private readonly MsrSatelliteRelayState[] _relays = new MsrSatelliteRelayState[MsrSatelliteOrbitalMath.MaxRelayCount];
        private readonly MsrSatelliteRelayState[] _orbitScratch = new MsrSatelliteRelayState[MsrSatelliteOrbitalMath.MaxRelayCount];

        private bool _isOpen;
        private int _focusVersion;
        private long _scopeId;

        public string WindowId => "MsrSatelliteRadarPopup";
        public bool IsOpen => _isOpen;
        public int FocusVersion => _focusVersion;

        public void Open(long scopeId = 0L)
        {
            if (scopeId != 0L) _scopeId = scopeId;
            _isOpen = true;
            _focusVersion++;
        }

        public void Close() => _isOpen = false;

        public void Toggle(long scopeId = 0L)
        {
            if (scopeId != 0L) _scopeId = scopeId;
            _isOpen = !_isOpen;
            if (_isOpen) _focusVersion++;
        }

        public void Draw(MsrConsoleContext ctx)
        {
            if (!_isOpen || ctx == null) return;

            MsrNetworkSnapshot snap = (_scopeId != 0L ? ctx.GetSiteSnapshot(_scopeId, allowPaused: true) : null) ?? ctx.Snapshot;
            if (snap == null) return;

            MsrPlanetOrbitalProfile profile = MsrSatelliteDishService.ActivePlanetProfile;
            int activeRelayCount = MsrUiRuntime.IsPreviewMode
                ? MsrSatelliteOrbitalMath.EvaluateRelays(in profile, MsrGlobalMarketEngine.WorldMarketSeed, MsrGlobalMarketEngine.WorldCalendarSeconds, _relays)
                : MsrSatelliteDishService.CopyCurrentRelays(_relays);

            float maxW = MsrUiRuntime.ScreenWidth * 0.90f;
            float maxH = MsrUiRuntime.ScreenHeight * 0.92f;
            float initW = Mathf.Clamp(580f, 360f, maxW);
            float initH = Mathf.Clamp(650f, 400f, maxH);

            ImGui.SetNextWindowSize(new Vector2(initW, initH), ImGuiCond.FirstUseEver);
            ImGui.SetNextWindowPos(
                new Vector2(Mathf.Max(24f, MsrUiRuntime.ScreenWidth - initW - 44f), 56f),
                ImGuiCond.FirstUseEver);
            ImGui.SetNextWindowSizeConstraints(new Vector2(320f, 370f), new Vector2(maxW, maxH));

            bool keepOpen = _isOpen;
            string title = $"Polar Sky Radar  —  {profile.PlanetName} ({snap.NetworkName})###MsrSatelliteRadarPopup";
            bool expanded = ImGui.Begin(title, ref keepOpen, ImGuiWindowFlags.NoSavedSettings);
            if (!keepOpen)
            {
                _isOpen = false;
                ImGui.End();
                return;
            }

            if (expanded)
            {
                MsrSiteSatelliteSummary sum = snap.SatelliteSummary;
                List<MsrSatelliteDishLiveInfo> dishes = snap.SatelliteDishes;

                // Compact top status strip
                double lat = profile.LatitudeDeg;
                string hemi = lat >= 0.0 ? $"{lat:F1}°N" : $"{-lat:F1}°S";
                MsrImGuiWidgets.Badge($"{profile.PlanetName.ToUpperInvariant()} · {hemi}", MsrImGuiStyle.AccentCyan);
                ImGui.SameLine();
                MsrImGuiWidgets.Badge($"MASK {profile.HorizonMaskDeg:F0}°", profile.HorizonMaskDeg > 10f ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.TextMuted);
                ImGui.SameLine();
                Vector4 capCol = sum.LockedDishes > 0 ? MsrImGuiStyle.StatusOk : MsrImGuiStyle.StatusErr;
                MsrImGuiWidgets.Badge($"{sum.LockedDishes}/{sum.ClaimedDishes} LOCKED · {sum.TotalEffectiveDishGbps:F1} Gbps", capCol);
                ImGui.SameLine();
                string tleLbl = sum.IsAlmanacSynced
                    ? $"TLE {sum.AlmanacRemainingDays:F1}d"
                    : (sum.AlmanacSyncProgress01 > 0.01f ? $"SYNC {sum.AlmanacSyncProgress01 * 100f:F0}%" : "NO TLE");
                Vector4 tleCol = sum.IsAlmanacSynced
                    ? (sum.AlmanacRemainingDays < MsrSatelliteOrbitalMath.AlmanacWarnDays ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.StatusOk)
                    : (sum.AlmanacSyncProgress01 > 0.01f ? MsrImGuiStyle.AccentCyan : MsrImGuiStyle.StatusWarn);
                MsrImGuiWidgets.Badge(tleLbl, tleCol);
                if (sum.IsStormActive)
                {
                    ImGui.SameLine();
                    MsrImGuiWidgets.Badge($"STORM {sum.EnvPropagation01 * 100f:F0}%", MsrImGuiStyle.StatusWarn);
                }

                ImGui.Spacing();

                // Dynamically size the Polar Sky Radar square to fill the resizable window cleanly
                Vector2 avail = ImGui.GetContentRegionAvail();
                float footerReserve = (dishes != null && dishes.Count > 0 ? 52f : 28f);
                float radarSize = Mathf.Max(200f, Mathf.Min(avail.x - 8f, avail.y - footerReserve));

                MsrVeSatelliteView.DrawPolarSkyRadarCanvas(
                    in profile,
                    _relays,
                    activeRelayCount,
                    _orbitScratch,
                    dishes,
                    radarSize,
                    avail.x,
                    showDetailedLabels: radarSize >= 320f,
                    almanacSynced: sum.IsAlmanacSynced);

                ImGui.Spacing();

                // Bottom legend & live per-dish lock strip
                MsrImGuiWidgets.TextEllipsis(
                    MsrImGuiStyle.TextMuted,
                    $"{MsrSatelliteOrbitalMath.FormatRegimeShort(profile.Regime)} · Walker i={profile.LeoInclinationDeg:F0}° · Drag edges/corners to resize");

                if (dishes != null && dishes.Count > 0)
                {
                    int shown = 0;
                    for (int i = 0; i < dishes.Count; i++)
                    {
                        MsrSatelliteDishLiveInfo d = dishes[i];
                        if (d == null || d.IsIgnoredTrading) continue;
                        if (shown > 0) ImGui.SameLine(0f, 10f);

                        int lockedIdx = MsrSatelliteOrbitalMath.FindRelayIndexById(_relays, activeRelayCount, d.Eval.LockedRelay);
                        string relayCode = lockedIdx >= 0 ? _relays[lockedIdx].Code : "NO LOCK";
                        Vector4 stCol = d.Eval.LinkState == MsrSatelliteLinkState.Locked ? MsrImGuiStyle.StatusOk
                                      : (d.Eval.LinkState == MsrSatelliteLinkState.Degraded || d.Eval.LinkState == MsrSatelliteLinkState.Weak) ? MsrImGuiStyle.StatusWarn
                                      : MsrImGuiStyle.StatusErr;

                        string shortName = d.DisplayName.Length > 16 ? d.DisplayName.Substring(0, 16) : d.DisplayName;
                        string statusTxt = lockedIdx >= 0
                            ? $"{shortName}: {relayCode} ({d.Eval.SignalPct}%)"
                            : $"{shortName}: {MsrSatelliteOrbitalMath.FormatLinkStateShort(d.Eval.LinkState)}";
                        MsrImGuiWidgets.TextColored(stCol, statusTxt);
                        shown++;
                        if (shown >= 4) break;
                    }
                }
            }

            ImGui.End();
        }
    }
}
