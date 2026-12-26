using System;

namespace ModularServerRack.Simulation
{
    public enum MsrSatelliteDishMode : byte
    {
        Off         = 0,
        MonitorOnly = 1,
        Enforced    = 2
    }

    public enum MsrSatelliteDishTier : byte
    {
        None   = 0,
        Small  = 1,
        Medium = 2,
        Large  = 3
    }

    public enum MsrOrbitalRegime : byte
    {
        GeoPlanet            = 0, // Mars & independent planets: Fixed GEO + 20m IGSO Figure-8 + 8-sat Walker(8/2/1) LEO (10 relays)
        TidallyLockedMoon    = 1, // Moon / Europa / Mimas: Fixed L1(or L2) / L4 / L5 + 8-sat Walker(8/2/1) Low Orbit (11 relays)
        MovingLagrangePlanet = 2  // Vulcan / Venus: Moving Day/Night L1 / L2 / L4 / L5 + 8-sat Walker(8/2/1) Low Orbit (12 relays)
    }

    public enum MsrPlanetPreset : byte
    {
        Mars   = 0,
        Vulcan = 1,
        Moon   = 2,
        Europa = 3,
        Mimas  = 4,
        Venus  = 5
    }

    public enum MsrSatelliteRelayId : byte
    {
        None       = 0,
        GeoAlpha   = 1,  // Fixed equatorial geostationary (T1-T2, 20 ms) - Mars / Geo planets
        IgsoOptic  = 2,  // Inclined geosynchronous figure-8 analemma (T1-T3, 8 ms, never sets)
        LagrangeL1 = 3,  // Collinear primary-facing Lagrange L1 (fixed on moons T2, moving Noon on Vulcan/Venus T3)
        LagrangeL2 = 4,  // Collinear anti-primary Lagrange L2 (far-side moon fallback T2, moving Midnight on Vulcan/Venus T3)
        LagrangeL4 = 5,  // Equilateral leading Lagrange L4 (+60 deg, T1-T3 8 ms)
        LagrangeL5 = 6,  // Equilateral trailing Lagrange L5 (-60 deg, T1-T3 8 ms)
        LeoA1      = 7,  // Walker(8/2/1) Plane A #1 (T4, 2 ms, 2.0x close-range LEO BW)
        LeoA2      = 8,  // Walker(8/2/1) Plane A #2
        LeoA3      = 9,  // Walker(8/2/1) Plane A #3
        LeoA4      = 10, // Walker(8/2/1) Plane A #4
        LeoB1      = 11, // Walker(8/2/1) Plane B #1 (+180 deg RAAN, +45 deg stagger)
        LeoB2      = 12, // Walker(8/2/1) Plane B #2
        LeoB3      = 13, // Walker(8/2/1) Plane B #3
        LeoB4      = 14  // Walker(8/2/1) Plane B #4
    }

    public enum MsrSatelliteLinkState : byte
    {
        Offline        = 0,
        IgnoredTrading = 1,
        Obstructed     = 2,
        NoLock         = 3,
        Weak           = 4,
        Degraded       = 5,
        Locked         = 6
    }

    public struct MsrPlanetOrbitalProfile
    {
        public string PlanetName;          // "Mars", "Vulcan", "Moon", "Europa", "Mimas", "Venus", or custom body name
        public string PrimaryName;         // "Sol", "Janus", "Earth", "Jupiter", "Saturn"
        public string LagrangePrefix;      // "EM", "JE", "SM", "JV", "SV", or "L"
        public string LeoCodePrefix;       // "LEO", "LLO", "LMO", "LVO"
        public MsrOrbitalRegime Regime;
        public double LatitudeDeg;         // Ground-station latitude [-58.4 .. +58.4] deg
        public double SubPrimaryLonDeg;    // Tidally-locked moon longitude offset of parent planet (near-side default)
        public double LeoInclinationDeg;   // Keyhole-safe 2-plane Walker(8/2/1) inclination (0.0s slewing gaps!)
        public float HorizonMaskDeg;       // Hard minimum elevation for RF lock (Mars/Moons 6, Vulcan 8, Venus 18)
        public float FullSkyElevDeg;       // Elevation above which horizon/cloud grazing fade is 0% (12 / 15 / 25)
        public bool IsRetrograde;          // True on Venus (spin & retrograde Walker LVO move opposite prograde)
        public bool IsTidallyLocked;       // True on Moon, Europa, Mimas
        public bool IsStarPrimary;         // True on Mars, Vulcan, Venus
    }

    public struct MsrSatelliteDishSpecs
    {
        public MsrSatelliteDishTier Tier;
        public float RatedBandwidthGbps;       // Deep-space (GEO / IGSO / Lagrange) rated bandwidth
        public float LeoRatedBandwidthGbps;    // Close-range LEO rated bandwidth (2.0x proximity bonus)
        public float HalfBeamDeg;
        public int MaxWanRouters;
        public float MinDatacenterWatts;       // Minimum transmit Setting wattage
        public float MaxDatacenterWatts;       // 100% Datacenter RF power & safe continuous wire draw ceiling
        public string Label;
    }

    public struct MsrSatelliteRelayState
    {
        public MsrSatelliteRelayId Id;
        public int SignalId;        // IC10 SignalID selector (1..ActiveRelayCount)
        public string Code;
        public string DisplayName;
        public int MaxTier;
        public int BaseLatencyMs;
        public byte LeoPlane;       // 0 = Plane A (or non-LEO), 1 = Plane B
        public bool IsMoving;
        public bool IsLowOrbit;
        public bool IsLagrange;
        public bool IsAboveHorizon; // ElevationDeg >= profile.HorizonMaskDeg
        public float AzimuthDeg;    // World compass azimuth [0..360): 0 = +Z North, 90 = +X East
        public float ElevationDeg;  // Degrees above/below horizon [-90..+90]
        public float ZenithDeg;     // Stationeers Vertical [0..180]: 0 = zenith, 90 = horizon, >90 = below planet
        public float DirX;          // Stationeers world sky unit vector (-X = East, +Y = Up, -Z = North)
        public float DirY;
        public float DirZ;
    }

    public struct MsrSatelliteDishEval
    {
        public MsrSatelliteRelayId LockedRelay;
        public float AngularErrorDeg;
        public float AimGain01;
        public float PowerFrac01;
        public float PowerSignalBoost;
        public float EnvPropagation01;
        public float Signal01;
        public byte SignalPct;
        public MsrSatelliteLinkState LinkState;
        public float RatedBandwidthGbps;       // Active link's rated ceiling (includes 2x LEO bonus when locked to LEO)
        public float EffectiveBandwidthGbps;
        public float JitterMs;
        public int EffectiveTier;
        public int EffectiveLatencyMs;
    }

    public struct MsrSiteSatelliteSummary
    {
        public int TotalDishes;
        public int ClaimedDishes;
        public int OnlineDishes;
        public int LockedDishes;
        public int ObstructedDishes;
        public int DegradedOrWeakDishes;
        public float TotalRatedDishGbps;
        public float TotalEffectiveDishGbps;
        public int BestDishTier;
        public float WeightedSignal01;
        public float AverageRfJitterMs;
        public float EnvPropagation01;
        public bool IsStormActive;
        public bool HasIgsoLock;        // True when locked on T3 IGSO-OPTIC or any T3 Lagrange relay
        public bool HasLeoLock;         // True when locked on T4 Walker LEO relay
        public bool IsAlmanacSynced;    // True once any relay lock downloads the 7-day TLE Orbital Almanac
        public float AlmanacRemainingDays;  // Remaining cached TLE validity in Stationeers days (0..7.0)
        public float AlmanacSyncProgress01; // 0..1 during initial 4 s cold-start TLE handshake
        public bool IsLegacyNoDishGrace;
        public float EffectiveWanBandwidthGbps;
        public int EffectiveWanTier;
        public int EffectiveWanLatencyMs;
        public MsrTieredWanResult TieredWan;
        public string StatusNote;
    }

    /// <summary>
    /// Pure-C# multi-planet 3D Keplerian orbital ephemeris, true 2-body Lagrange (L1/L2/L4/L5) relays,
    /// inclined 2-plane Walker Delta (8/2/1) low-orbit constellations, Option A transponder lock hysteresis,
    /// RF beamwidth/power/weather signal strength, adaptive modulation, and site WAN aggregation math.
    /// Zero UnityEngine scene dependencies — shared directly with <c>tools/SimBench</c> and <c>tools/UiPreview</c>.
    ///
    /// Planetary Orbital Progression (100% real astrodynamics, proved 0.0 s slewing gaps across all 6 worlds!):
    ///   - Mars (GeoPlanet, 10 relays): Fixed GEO-ALPHA (T2) + 20m IGSO-OPTIC figure-8 (T3) + 42 deg Walker(8/2/1) LEO (T4)
    ///   - Moon / Europa / Mimas (TidallyLockedMoon, 11 relays): Fixed L1(or L2) / L4 / L5 around Earth/Jupiter/Saturn + Walker(8/2/1)
    ///   - Vulcan (MovingLagrangePlanet, 12 relays): No GEO (cramped Janus Hill sphere) -> moving JV-L1/L2/L4/L5 + 38 deg Walker(8/2/1) LEO
    ///   - Venus (MovingLagrangePlanet, 12 relays): Retrograde spin + 18 deg sulfuric cloud mask -> moving SV-L1/L2/L4/L5 + 40 deg Retro LVO
    /// </summary>
    public static class MsrSatelliteOrbitalMath
    {
        public const int MaxRelayCount      = 12; // 4 moving Lagrange + 8 Walker LEO (max across all planet regimes)
        public const int RelayCount         = MaxRelayCount; // Backwards-compatible buffer capacity alias
        public const int WalkerPlanes       = 2;
        public const int WalkerPerPlane     = 4;
        public const int WalkerLeoCount     = WalkerPlanes * WalkerPerPlane; // 8 satellites (Walker Delta 8/2/1)

        // Exact Keplerian parameters (normalized planet radii R = 1.0, matched to Stationeers' 1,200 s sidereal day)
        public const double PlanetDayPeriodSec  = 1200.0; // 20-minute Stationeers planetary day
        public const double GeoSemiMajorAxisR   = 6.0;    // Mars synchronous radius is 6.02 R
        public const double IgsoOrbitPeriodSec  = 1200.0; // 20-minute synchronous day -> closed figure-8 analemma
        public const double IgsoInclinationDeg  = 26.0;   // Mars QZSS-style inclined geosynchronous tilt
        public const double IgsoEccentricity    = 0.08;
        public const double IgsoArgPerigeeDeg   = 270.0;  // Northern apogee (southern worlds mirror to 90 deg)

        // Proved zero-gap 2-plane staggered Walker Delta (8/2/1) constellation:
        //   a = 3.9 R, T = 800 s (3 orbits per 2 Stationeers days = exact 2,400 s seamless repeat cycle!)
        //   High-latitude worlds set inclination slightly below |Lat| to eliminate Az-El Zenith Keyhole gimbal lock!
        public const double LeoSemiMajorAxisR   = 3.9;
        public const double LeoOrbitPeriodSec   = 800.0;
        public const double RepeatCycleSec      = 2400.0; // Exact LCM(1200, 800)

        public const float MinLockElevationDeg  = 6.0f;   // Default clear-world horizon mask
        public const float FullSkyElevationDeg  = 12.0f;  // Default full-sky elevation
        public const float LeoBandwidthMult     = 2.0f;   // Close-range LEO proximity gain: Small 10G, Medium 50G, Large 200G
        public const float LeoSignalMarginMult  = 1.10f;  // Stronger free-space link budget at close LEO range

        public const float SignalLockedMin      = 0.85f;
        public const float SignalDegradedMin    = 0.55f;
        public const float SignalWeakMin        = 0.25f;

        // Cold-Start TLE Orbital Almanac Sync & 7-Day Ephemeris Cache:
        //   Public anchors (GEO-ALPHA & Lagrange L1/L2/L4/L5) are always known from astrometry.
        //   Dynamic commercial constellations (IGSO-OPTIC & Walker LEO) unlock once any dish establishes
        //   a 4 s carrier uplink, then stay cached for 7 full Stationeers days (8,400 s) across outages.
        public const double AlmanacCacheDays        = 7.0;
        public const double AlmanacCacheValiditySec = AlmanacCacheDays * PlanetDayPeriodSec; // 8,400 s
        public const float  AlmanacWarnDays         = 1.0f;
        public const float  AlmanacHandshakeSec     = 4.0f;

        /// <summary>
        /// Returns true for public well-known celestial anchors (fixed GEO-ALPHA &amp; Lagrange L1/L2/L4/L5)
        /// whose sky positions are always visible before a site downloads the live TLE Orbital Almanac.
        /// Dynamic constellations (IGSO-OPTIC &amp; Walker LEO) require TLE sync.
        /// </summary>
        public static bool IsPublicAnchorRelay(MsrSatelliteRelayId id)
        {
            return id == MsrSatelliteRelayId.GeoAlpha ||
                   id == MsrSatelliteRelayId.LagrangeL1 ||
                   id == MsrSatelliteRelayId.LagrangeL2 ||
                   id == MsrSatelliteRelayId.LagrangeL4 ||
                   id == MsrSatelliteRelayId.LagrangeL5;
        }

        public static bool IsRelayVisibleToTelemetry(MsrSatelliteRelayId id, bool isAlmanacSynced)
        {
            return isAlmanacSynced || IsPublicAnchorRelay(id);
        }

        /// <summary>
        /// Pure zero-allocation TLE Almanac cold-start handshake and 7-day rolling ephemeris cache step.
        /// Any usable carrier lock refreshes expiry to <c>now + 7 days</c> once synced; before initial sync
        /// (or after full 7-day expiry), requires <see cref="AlmanacHandshakeSec"/> seconds of steady carrier lock.
        /// </summary>
        public static bool EvaluateAlmanacState(
            bool anyCarrierLock,
            double currentCalendarSec,
            ref double expiresAtCalendarSec,
            ref float handshakeSec,
            float deltaSec,
            out bool isSynced,
            out float remainingDays,
            out float syncProgress01)
        {
            bool changed = false;
            bool wasSynced = expiresAtCalendarSec > currentCalendarSec;

            if (wasSynced)
            {
                handshakeSec = 0f;
                if (anyCarrierLock)
                {
                    double nextExp = currentCalendarSec + AlmanacCacheValiditySec;
                    if (nextExp > expiresAtCalendarSec)
                    {
                        expiresAtCalendarSec = nextExp;
                        changed = true;
                    }
                }
                isSynced = true;
                remainingDays = (float)ClampDouble((expiresAtCalendarSec - currentCalendarSec) / PlanetDayPeriodSec, 0.0, AlmanacCacheDays);
                syncProgress01 = 1f;
                return changed;
            }

            // Cold start or expired TLE cache (> 7 in-game days without any carrier lock)
            if (anyCarrierLock)
            {
                if (deltaSec > 0f)
                    handshakeSec += deltaSec;
                if (handshakeSec >= AlmanacHandshakeSec)
                {
                    handshakeSec = 0f;
                    expiresAtCalendarSec = currentCalendarSec + AlmanacCacheValiditySec;
                    isSynced = true;
                    remainingDays = (float)AlmanacCacheDays;
                    syncProgress01 = 1f;
                    return true;
                }
                isSynced = false;
                remainingDays = 0f;
                syncProgress01 = Clamp(handshakeSec / AlmanacHandshakeSec, 0f, 0.99f);
                return false;
            }

            handshakeSec = 0f;
            isSynced = false;
            remainingDays = 0f;
            syncProgress01 = 0f;
            return false;
        }

        private const double DegToRad = Math.PI / 180.0;
        private const double RadToDeg = 180.0 / Math.PI;
        private const double TwoPi    = Math.PI * 2.0;
        private const double Sqrt3Half = 0.86602540378443865;
        private const float  Ln2      = 0.69314718f;

        // Pre-cached zero-GC code lookup tables for Walker(8/2/1) LEO prefixes & Lagrange prefixes
        private static readonly string[] LeoCodes_LEO = { "LEO-A1", "LEO-A2", "LEO-A3", "LEO-A4", "LEO-B1", "LEO-B2", "LEO-B3", "LEO-B4" };
        private static readonly string[] LeoCodes_LLO = { "LLO-A1", "LLO-A2", "LLO-A3", "LLO-A4", "LLO-B1", "LLO-B2", "LLO-B3", "LLO-B4" };
        private static readonly string[] LeoCodes_LMO = { "LMO-A1", "LMO-A2", "LMO-A3", "LMO-A4", "LMO-B1", "LMO-B2", "LMO-B3", "LMO-B4" };
        private static readonly string[] LeoCodes_LVO = { "LVO-A1", "LVO-A2", "LVO-A3", "LVO-A4", "LVO-B1", "LVO-B2", "LVO-B3", "LVO-B4" };

        private static readonly string[] LeoNames_PlaneA =
        {
            "T4 Walker Plane A #1 (2x LEO BW)", "T4 Walker Plane A #2 (2x LEO BW)",
            "T4 Walker Plane A #3 (2x LEO BW)", "T4 Walker Plane A #4 (2x LEO BW)"
        };
        private static readonly string[] LeoNames_PlaneB =
        {
            "T4 Walker Plane B #1 (2x LEO BW)", "T4 Walker Plane B #2 (2x LEO BW)",
            "T4 Walker Plane B #3 (2x LEO BW)", "T4 Walker Plane B #4 (2x LEO BW)"
        };

        // Pre-cached Lagrange codes indexed by [0=L1, 1=L2, 2=L4, 3=L5]
        private static readonly string[] LagCodes_EM  = { "EM-L1", "EM-L2", "EM-L4", "EM-L5" };
        private static readonly string[] LagCodes_JE  = { "JE-L1", "JE-L2", "JE-L4", "JE-L5" };
        private static readonly string[] LagCodes_SM  = { "SM-L1", "SM-L2", "SM-L4", "SM-L5" };
        private static readonly string[] LagCodes_JV  = { "JV-L1", "JV-L2", "JV-L4", "JV-L5" };
        private static readonly string[] LagCodes_SV  = { "SV-L1", "SV-L2", "SV-L4", "SV-L5" };
        private static readonly string[] LagCodes_Gen = { "L1-REL", "L2-REL", "L4-REL", "L5-REL" };

        public static MsrSatelliteDishSpecs GetDishSpecs(MsrSatelliteDishTier tier)
        {
            switch (tier)
            {
                case MsrSatelliteDishTier.Small:
                    return new MsrSatelliteDishSpecs
                    {
                        Tier = MsrSatelliteDishTier.Small,
                        RatedBandwidthGbps = 5.0f,
                        LeoRatedBandwidthGbps = 5.0f * LeoBandwidthMult,
                        HalfBeamDeg = 14.0f,
                        MaxWanRouters = 1,
                        MinDatacenterWatts = 50f,
                        MaxDatacenterWatts = 200f,
                        Label = "Small Dish"
                    };
                case MsrSatelliteDishTier.Medium:
                    return new MsrSatelliteDishSpecs
                    {
                        Tier = MsrSatelliteDishTier.Medium,
                        RatedBandwidthGbps = 25.0f,
                        LeoRatedBandwidthGbps = 25.0f * LeoBandwidthMult,
                        HalfBeamDeg = 8.0f,
                        MaxWanRouters = 2,
                        MinDatacenterWatts = 500f,
                        MaxDatacenterWatts = 1500f,
                        Label = "Medium Dish"
                    };
                case MsrSatelliteDishTier.Large:
                    return new MsrSatelliteDishSpecs
                    {
                        Tier = MsrSatelliteDishTier.Large,
                        RatedBandwidthGbps = 100.0f,
                        LeoRatedBandwidthGbps = 100.0f * LeoBandwidthMult,
                        HalfBeamDeg = 4.0f,
                        MaxWanRouters = 4,
                        MinDatacenterWatts = 2000f,
                        MaxDatacenterWatts = 4000f,
                        Label = "Large Dish"
                    };
                default:
                    return new MsrSatelliteDishSpecs
                    {
                        Tier = MsrSatelliteDishTier.None,
                        RatedBandwidthGbps = 0f,
                        LeoRatedBandwidthGbps = 0f,
                        HalfBeamDeg = 0f,
                        MaxWanRouters = 0,
                        MinDatacenterWatts = 0f,
                        MaxDatacenterWatts = 0f,
                        Label = "None"
                    };
            }
        }

        /// <summary>
        /// Returns the exact verified Stationeers orbital profile for any of the 6 vanilla worlds.
        /// </summary>
        public static MsrPlanetOrbitalProfile GetPresetProfile(MsrPlanetPreset preset)
        {
            switch (preset)
            {
                case MsrPlanetPreset.Vulcan:
                    return new MsrPlanetOrbitalProfile
                    {
                        PlanetName = "Vulcan",
                        PrimaryName = "Janus",
                        LagrangePrefix = "JV",
                        LeoCodePrefix = "LEO",
                        Regime = MsrOrbitalRegime.MovingLagrangePlanet,
                        LatitudeDeg = -49.2,
                        SubPrimaryLonDeg = 0.0,
                        LeoInclinationDeg = 38.0, // < 49.2 S -> zero zenith keyhole, 0.0s gaps!
                        HorizonMaskDeg = 8.0f,
                        FullSkyElevDeg = 15.0f,
                        IsRetrograde = false,
                        IsTidallyLocked = false,
                        IsStarPrimary = true
                    };

                case MsrPlanetPreset.Moon:
                    return new MsrPlanetOrbitalProfile
                    {
                        PlanetName = "Moon",
                        PrimaryName = "Earth",
                        LagrangePrefix = "EM",
                        LeoCodePrefix = "LLO",
                        Regime = MsrOrbitalRegime.TidallyLockedMoon,
                        LatitudeDeg = 12.0,
                        SubPrimaryLonDeg = 20.0,
                        LeoInclinationDeg = 42.0,
                        HorizonMaskDeg = 6.0f,
                        FullSkyElevDeg = 12.0f,
                        IsRetrograde = false,
                        IsTidallyLocked = true,
                        IsStarPrimary = false
                    };

                case MsrPlanetPreset.Europa:
                    return new MsrPlanetOrbitalProfile
                    {
                        PlanetName = "Europa",
                        PrimaryName = "Jupiter",
                        LagrangePrefix = "JE",
                        LeoCodePrefix = "LEO",
                        Regime = MsrOrbitalRegime.TidallyLockedMoon,
                        LatitudeDeg = 36.1,
                        SubPrimaryLonDeg = -15.0,
                        LeoInclinationDeg = 28.0, // < 36.1 N -> zero zenith keyhole, 0.0s gaps!
                        HorizonMaskDeg = 6.0f,
                        FullSkyElevDeg = 12.0f,
                        IsRetrograde = false,
                        IsTidallyLocked = true,
                        IsStarPrimary = false
                    };

                case MsrPlanetPreset.Mimas:
                    return new MsrPlanetOrbitalProfile
                    {
                        PlanetName = "Mimas",
                        PrimaryName = "Saturn",
                        LagrangePrefix = "SM",
                        LeoCodePrefix = "LMO",
                        Regime = MsrOrbitalRegime.TidallyLockedMoon,
                        LatitudeDeg = -58.4,
                        SubPrimaryLonDeg = 10.0,
                        LeoInclinationDeg = 46.0, // < 58.4 S -> clears Saturn rings & zero keyhole!
                        HorizonMaskDeg = 6.0f,
                        FullSkyElevDeg = 12.0f,
                        IsRetrograde = false,
                        IsTidallyLocked = true,
                        IsStarPrimary = false
                    };

                case MsrPlanetPreset.Venus:
                    return new MsrPlanetOrbitalProfile
                    {
                        PlanetName = "Venus",
                        PrimaryName = "Sol",
                        LagrangePrefix = "SV",
                        LeoCodePrefix = "LVO",
                        Regime = MsrOrbitalRegime.MovingLagrangePlanet,
                        LatitudeDeg = 44.1,
                        SubPrimaryLonDeg = 0.0,
                        LeoInclinationDeg = 40.0, // < 44.1 N -> zero zenith keyhole even above 18 deg soup!
                        HorizonMaskDeg = 18.0f,
                        FullSkyElevDeg = 25.0f,
                        IsRetrograde = true,
                        IsTidallyLocked = false,
                        IsStarPrimary = true
                    };

                default: // Mars
                    return new MsrPlanetOrbitalProfile
                    {
                        PlanetName = "Mars",
                        PrimaryName = "Sol",
                        LagrangePrefix = "SM",
                        LeoCodePrefix = "LEO",
                        Regime = MsrOrbitalRegime.GeoPlanet,
                        LatitudeDeg = 13.5,
                        SubPrimaryLonDeg = 0.0,
                        LeoInclinationDeg = 42.0,
                        HorizonMaskDeg = 6.0f,
                        FullSkyElevDeg = 12.0f,
                        IsRetrograde = false,
                        IsTidallyLocked = false,
                        IsStarPrimary = true
                    };
            }
        }

        /// <summary>
        /// Resolves the live Stationeers world / celestial body into its exact physically authentic orbital profile.
        /// Recognizes all 6 vanilla worlds and automatically generates safe, keyhole-free orbits for modded/custom worlds.
        /// </summary>
        public static MsrPlanetOrbitalProfile ResolvePlanetProfile(
            string worldId,
            string playerBodyId,
            string primaryBodyName,
            bool isMoonOfPlanet,
            bool isTidallyLocked,
            bool isRetrograde,
            float gameLatitudeDeg,
            int worldSeed)
        {
            string key = !string.IsNullOrWhiteSpace(playerBodyId) ? playerBodyId : (worldId ?? string.Empty);

            if (ContainsIgnoreCase(key, "Venus") || ContainsIgnoreCase(worldId, "Venus"))
                return GetPresetProfile(MsrPlanetPreset.Venus);
            if (ContainsIgnoreCase(key, "Vulcan") || ContainsIgnoreCase(worldId, "Vulcan"))
                return GetPresetProfile(MsrPlanetPreset.Vulcan);
            if (ContainsIgnoreCase(key, "Mimas") || ContainsIgnoreCase(worldId, "Mimas"))
                return GetPresetProfile(MsrPlanetPreset.Mimas);
            if (ContainsIgnoreCase(key, "Europa") || ContainsIgnoreCase(worldId, "Europa"))
                return GetPresetProfile(MsrPlanetPreset.Europa);
            if (ContainsIgnoreCase(key, "Moon") || ContainsIgnoreCase(key, "Lunar") || ContainsIgnoreCase(worldId, "Lunar"))
            {
                MsrPlanetOrbitalProfile moon = GetPresetProfile(MsrPlanetPreset.Moon);
                if (!float.IsNaN(gameLatitudeDeg) && Math.Abs(gameLatitudeDeg) <= 58f)
                    moon.LatitudeDeg = Math.Abs(gameLatitudeDeg) < 0.5f ? 0.0 : gameLatitudeDeg;
                return moon;
            }
            if (ContainsIgnoreCase(key, "Mars") || ContainsIgnoreCase(worldId, "Mars"))
            {
                MsrPlanetOrbitalProfile mars = GetPresetProfile(MsrPlanetPreset.Mars);
                if (!float.IsNaN(gameLatitudeDeg) && Math.Abs(gameLatitudeDeg) >= 1f && Math.Abs(gameLatitudeDeg) <= 58f)
                    mars.LatitudeDeg = gameLatitudeDeg;
                return mars;
            }

            // Custom / Modded / Space world: infer real physics from OrbitalSimulation properties!
            double lat = (!float.IsNaN(gameLatitudeDeg) && Math.Abs(gameLatitudeDeg) <= 58f)
                ? (double)gameLatitudeDeg
                : GetSiteLatitudeDeg(worldSeed);
            double absLat = Math.Abs(lat);
            double safeLeoInc = absLat >= 25.0 ? ClampDouble(absLat - 7.0, 24.0, 46.0) : 42.0;

            if (isMoonOfPlanet || isTidallyLocked)
            {
                return new MsrPlanetOrbitalProfile
                {
                    PlanetName = string.IsNullOrWhiteSpace(key) ? "Moon" : key,
                    PrimaryName = string.IsNullOrWhiteSpace(primaryBodyName) ? "Primary" : primaryBodyName,
                    LagrangePrefix = "L",
                    LeoCodePrefix = "LLO",
                    Regime = MsrOrbitalRegime.TidallyLockedMoon,
                    LatitudeDeg = lat,
                    SubPrimaryLonDeg = 18.0,
                    LeoInclinationDeg = safeLeoInc,
                    HorizonMaskDeg = 6.0f,
                    FullSkyElevDeg = 12.0f,
                    IsRetrograde = isRetrograde,
                    IsTidallyLocked = true,
                    IsStarPrimary = false
                };
            }

            if (isRetrograde)
            {
                return new MsrPlanetOrbitalProfile
                {
                    PlanetName = string.IsNullOrWhiteSpace(key) ? "Exoplanet" : key,
                    PrimaryName = string.IsNullOrWhiteSpace(primaryBodyName) ? "Sol" : primaryBodyName,
                    LagrangePrefix = "L",
                    LeoCodePrefix = "LEO",
                    Regime = MsrOrbitalRegime.MovingLagrangePlanet,
                    LatitudeDeg = lat,
                    SubPrimaryLonDeg = 0.0,
                    LeoInclinationDeg = safeLeoInc,
                    HorizonMaskDeg = 8.0f,
                    FullSkyElevDeg = 15.0f,
                    IsRetrograde = true,
                    IsTidallyLocked = false,
                    IsStarPrimary = true
                };
            }

            return new MsrPlanetOrbitalProfile
            {
                PlanetName = string.IsNullOrWhiteSpace(key) ? "Mars" : key,
                PrimaryName = string.IsNullOrWhiteSpace(primaryBodyName) ? "Sol" : primaryBodyName,
                LagrangePrefix = "L",
                LeoCodePrefix = "LEO",
                Regime = MsrOrbitalRegime.GeoPlanet,
                LatitudeDeg = lat,
                SubPrimaryLonDeg = 0.0,
                LeoInclinationDeg = safeLeoInc,
                HorizonMaskDeg = 6.0f,
                FullSkyElevDeg = 12.0f,
                IsRetrograde = false,
                IsTidallyLocked = false,
                IsStarPrimary = true
            };
        }

        public static int GetActiveRelayCount(MsrOrbitalRegime regime)
        {
            switch (regime)
            {
                case MsrOrbitalRegime.TidallyLockedMoon:    return 3 + WalkerLeoCount; // 11
                case MsrOrbitalRegime.MovingLagrangePlanet: return 4 + WalkerLeoCount; // 12
                default:                                    return 2 + WalkerLeoCount; // 10
            }
        }

        public static int GetLeoStartIndex(MsrOrbitalRegime regime)
        {
            switch (regime)
            {
                case MsrOrbitalRegime.TidallyLockedMoon:    return 3; // SignalID 4..11
                case MsrOrbitalRegime.MovingLagrangePlanet: return 4; // SignalID 5..12
                default:                                    return 2; // SignalID 3..10
            }
        }

        public static string FormatRegimeShort(MsrOrbitalRegime regime)
        {
            switch (regime)
            {
                case MsrOrbitalRegime.TidallyLockedMoon:    return "Fixed Moon Lagrange (L1/L4/L5) + Walker";
                case MsrOrbitalRegime.MovingLagrangePlanet: return "Moving Lagrange (L1/L2/L4/L5) + Walker";
                default:                                    return "GEO + IGSO Fig-8 + Walker LEO";
            }
        }

        /// <summary>
        /// Deterministic fallback ground-station latitude in [12..24] deg for custom worlds without XML latitude.
        /// </summary>
        public static double GetSiteLatitudeDeg(int worldSeed)
        {
            double mag = 12.0 + Hash01(worldSeed, 51) * 12.0;
            return (Hash01(worldSeed, 52) < 0.5f) ? mag : -mag;
        }

        /// <summary>
        /// Backwards-compatible Mars default evaluator; writes 10 relays into <paramref name="dst"/> (capacity >= 12).
        /// </summary>
        public static int EvaluateRelays(int worldSeed, double simTimeSec, MsrSatelliteRelayState[] dst)
        {
            MsrPlanetOrbitalProfile mars = GetPresetProfile(MsrPlanetPreset.Mars);
            return EvaluateRelays(in mars, worldSeed, simTimeSec, dst);
        }

        /// <summary>
        /// Evaluates all active 3D Keplerian / Lagrange / inclined Walker(8/2/1) relays for <paramref name="profile"/>.
        /// Writes directly into caller-supplied <paramref name="dst"/> (capacity >= <see cref="MaxRelayCount"/>) with ZERO GC allocations!
        /// Returns active relay count (10 = GeoPlanet, 11 = TidallyLockedMoon, 12 = MovingLagrangePlanet).
        /// </summary>
        public static int EvaluateRelays(
            in MsrPlanetOrbitalProfile profile,
            int worldSeed,
            double simTimeSec,
            MsrSatelliteRelayState[] dst)
        {
            if (dst == null || dst.Length < MaxRelayCount) return 0;

            double safeT = simTimeSec < 0.0 ? 0.0 : simTimeSec;
            double latDeg = profile.LatitudeDeg;
            double latRad = latDeg * DegToRad;
            double sinLat = Math.Sin(latRad);
            double cosLat = Math.Cos(latRad);
            double hemiSign = latDeg >= 0.0 ? 1.0 : -1.0;
            float maskDeg = profile.HorizonMaskDeg > 0.5f ? profile.HorizonMaskDeg : MinLockElevationDeg;

            // Planet rotation angle (ECI -> ECEF) for true inertial inclined Walker orbits & moving Lagrange relays
            double spinSign = profile.IsRetrograde ? -1.0 : 1.0;
            double planetRotRad = spinSign * TwoPi * (safeT / PlanetDayPeriodSec);
            double cosPR = Math.Cos(planetRotRad);
            double sinPR = Math.Sin(planetRotRad);

            int count = 0;

            if (profile.Regime == MsrOrbitalRegime.GeoPlanet)
            {
                // 1. GEO-ALPHA (SignalID 1): Fixed equatorial geostationary relay (a = 6.0 R, i = 0, e = 0)
                double geoLonDeg = -22.0 + Hash01(worldSeed, 101) * 44.0;
                double geoLonRad = geoLonDeg * DegToRad;
                double geoX = GeoSemiMajorAxisR * Math.Cos(geoLonRad);
                double geoY = GeoSemiMajorAxisR * Math.Sin(geoLonRad);
                dst[count++] = ProjectEcefToRelay(
                    MsrSatelliteRelayId.GeoAlpha, 1, "GEO-ALPHA", "Fixed Equatorial Geostationary Relay (T1-T2)",
                    maxTier: 2, baseLatencyMs: 20, leoPlane: 0, isMoving: false, isLowOrbit: false, isLagrange: false,
                    geoX, geoY, 0.0, sinLat, cosLat, maskDeg);

                // 2. IGSO-OPTIC (SignalID 2): Latitude-adaptive Inclined Geosynchronous Figure-8 Analemma (QZSS/Tundra)
                //    Adapts inclination & eccentricity so high-latitude worlds never dip below the horizon mask!
                double absLat = Math.Abs(latDeg);
                double igsoIncDeg = ClampDouble(33.0 - absLat * 0.35, 14.0, IgsoInclinationDeg);
                double igsoEcc = absLat > 30.0 ? 0.05 : IgsoEccentricity;
                double igsoCenterLonDeg = geoLonDeg >= 0.0
                    ? -10.0 - Hash01(worldSeed, 201) * 8.0
                    : +10.0 + Hash01(worldSeed, 201) * 8.0;
                double igsoPhase0 = Hash01(worldSeed, 202) * TwoPi;
                double meanAnom = WrapTwoPi(TwoPi * (safeT / IgsoOrbitPeriodSec) + igsoPhase0);
                double eccAnom = SolveKeplerEquation(meanAnom, igsoEcc);
                double sinE = Math.Sin(eccAnom);
                double cosE = Math.Cos(eccAnom);
                double trueAnom = Math.Atan2(Math.Sqrt(1.0 - igsoEcc * igsoEcc) * sinE, cosE - igsoEcc);
                double rIgso = GeoSemiMajorAxisR * (1.0 - igsoEcc * cosE);

                double argPerigeeRad = (hemiSign > 0.0 ? IgsoArgPerigeeDeg : 90.0) * DegToRad;
                double argLat = trueAnom + argPerigeeRad;
                double incRad = igsoIncDeg * DegToRad;
                double xEci = rIgso * Math.Cos(argLat);
                double yEci = rIgso * Math.Sin(argLat) * Math.Cos(incRad);
                double zEci = rIgso * Math.Sin(argLat) * Math.Sin(incRad);

                double igsoRot = meanAnom + argPerigeeRad - igsoCenterLonDeg * DegToRad;
                double cosIr = Math.Cos(igsoRot);
                double sinIr = Math.Sin(igsoRot);
                double igsoX = xEci * cosIr + yEci * sinIr;
                double igsoY = -xEci * sinIr + yEci * cosIr;

                dst[count++] = ProjectEcefToRelay(
                    MsrSatelliteRelayId.IgsoOptic, 2, "IGSO-OPTIC", "20m Keplerian Figure-8 Relay (T1-T3)",
                    maxTier: 3, baseLatencyMs: 8, leoPlane: 0, isMoving: true, isLowOrbit: false, isLagrange: false,
                    igsoX, igsoY, zEci, sinLat, cosLat, maskDeg);
            }
            else
            {
                // True 2-body co-rotating Lagrange basis:
                //   pHat = unit direction toward Primary body (L1 at 0 deg, L2 at 180 deg)
                //   vHat = unit orbital velocity tangent (+90 deg -> L4 at +60 deg, L5 at -60 deg)
                double pLon;
                if (profile.IsTidallyLocked)
                {
                    pLon = -profile.SubPrimaryLonDeg * DegToRad;
                }
                else
                {
                    // Deterministic initial solar/primary phase per seed so day/night Lagrange sweep is consistent
                    double lagPhase0 = 0.35 + Hash01(worldSeed, 151) * TwoPi;
                    pLon = -planetRotRad + lagPhase0;
                }

                double px = Math.Cos(pLon), py = Math.Sin(pLon);
                double vx = -py, vy = px;

                // True far-field Lagrange distances in planet radii (eliminates fake close-range parallax!)
                double distCol = profile.IsStarPrimary ? 160.0 : 35.0;
                double distEq  = profile.IsStarPrimary ? 1000.0 : 220.0;

                double l4x = 0.5 * px + Sqrt3Half * vx;
                double l4y = 0.5 * py + Sqrt3Half * vy;
                double l5x = 0.5 * px - Sqrt3Half * vx;
                double l5y = 0.5 * py - Sqrt3Half * vy;

                if (profile.Regime == MsrOrbitalRegime.TidallyLockedMoon)
                {
                    // Check near-side L1 elevation; if observer is on the far side, automatically deploy L2!
                    MsrSatelliteRelayState l1Probe = ProjectEcefToRelay(
                        MsrSatelliteRelayId.LagrangeL1, 1, GetLagrangeCode(profile.LagrangePrefix, 0),
                        "Fixed Collinear L1 Primary Anchor (T1-T2)",
                        maxTier: 2, baseLatencyMs: 20, leoPlane: 0, isMoving: false, isLowOrbit: false, isLagrange: true,
                        px * distCol, py * distCol, 0.0, sinLat, cosLat, maskDeg);

                    if (l1Probe.ElevationDeg >= maskDeg + 2.0f)
                    {
                        dst[count++] = l1Probe;
                    }
                    else
                    {
                        dst[count++] = ProjectEcefToRelay(
                            MsrSatelliteRelayId.LagrangeL2, 1, GetLagrangeCode(profile.LagrangePrefix, 1),
                            "Fixed Far-Side Collinear L2 Relay (T1-T2)",
                            maxTier: 2, baseLatencyMs: 20, leoPlane: 0, isMoving: false, isLowOrbit: false, isLagrange: true,
                            -px * distCol, -py * distCol, 0.0, sinLat, cosLat, maskDeg);
                    }

                    dst[count++] = ProjectEcefToRelay(
                        MsrSatelliteRelayId.LagrangeL4, 2, GetLagrangeCode(profile.LagrangePrefix, 2),
                        "Fixed Equilateral L4 (+60 deg, T1-T3)",
                        maxTier: 3, baseLatencyMs: 8, leoPlane: 0, isMoving: false, isLowOrbit: false, isLagrange: true,
                        l4x * distEq, l4y * distEq, 0.0, sinLat, cosLat, maskDeg);

                    dst[count++] = ProjectEcefToRelay(
                        MsrSatelliteRelayId.LagrangeL5, 3, GetLagrangeCode(profile.LagrangePrefix, 3),
                        "Fixed Equilateral L5 (-60 deg, T1-T3)",
                        maxTier: 3, baseLatencyMs: 8, leoPlane: 0, isMoving: false, isLowOrbit: false, isLagrange: true,
                        l5x * distEq, l5y * distEq, 0.0, sinLat, cosLat, maskDeg);
                }
                else // MovingLagrangePlanet (Vulcan & Venus: no stable GEO -> 4 moving day/night Lagrange relays!)
                {
                    dst[count++] = ProjectEcefToRelay(
                        MsrSatelliteRelayId.LagrangeL1, 1, GetLagrangeCode(profile.LagrangePrefix, 0),
                        "Moving Lagrange L1 (0 deg Noon, T1-T3)",
                        maxTier: 3, baseLatencyMs: 8, leoPlane: 0, isMoving: true, isLowOrbit: false, isLagrange: true,
                        px * distCol, py * distCol, 0.0, sinLat, cosLat, maskDeg);

                    dst[count++] = ProjectEcefToRelay(
                        MsrSatelliteRelayId.LagrangeL2, 2, GetLagrangeCode(profile.LagrangePrefix, 1),
                        "Moving Lagrange L2 (180 deg Midnight, T1-T3)",
                        maxTier: 3, baseLatencyMs: 8, leoPlane: 0, isMoving: true, isLowOrbit: false, isLagrange: true,
                        -px * distCol, -py * distCol, 0.0, sinLat, cosLat, maskDeg);

                    dst[count++] = ProjectEcefToRelay(
                        MsrSatelliteRelayId.LagrangeL4, 3, GetLagrangeCode(profile.LagrangePrefix, 2),
                        "Moving Lagrange L4 (+60 deg Leading, T1-T3)",
                        maxTier: 3, baseLatencyMs: 8, leoPlane: 0, isMoving: true, isLowOrbit: false, isLagrange: true,
                        l4x * distEq, l4y * distEq, 0.0, sinLat, cosLat, maskDeg);

                    dst[count++] = ProjectEcefToRelay(
                        MsrSatelliteRelayId.LagrangeL5, 4, GetLagrangeCode(profile.LagrangePrefix, 3),
                        "Moving Lagrange L5 (-60 deg Trailing, T1-T3)",
                        maxTier: 3, baseLatencyMs: 8, leoPlane: 0, isMoving: true, isLowOrbit: false, isLagrange: true,
                        l5x * distEq, l5y * distEq, 0.0, sinLat, cosLat, maskDeg);
                }
            }

            // 2-Plane Inclined Walker Delta (8/2/1) Low-Orbit Constellation (T4, 2 ms, 2.0x Close-Range LEO BW):
            //   Plane A (RAAN = 0 deg + seed offset), Plane B (RAAN = +180 deg, phase staggered +45 deg)
            //   Inertial ECI -> rotating planet ECEF creates realistic crisscrossing diagonal passes across the sky!
            double leoIncRad = profile.LeoInclinationDeg * DegToRad;
            double cosI = Math.Cos(leoIncRad);
            double sinI = Math.Sin(leoIncRad);
            double dirSign = profile.IsRetrograde ? -1.0 : 1.0;
            double seedRaan = Hash01(worldSeed, 301) * TwoPi;
            double seedPhase = Hash01(worldSeed, 302) * TwoPi;
            double uBase = dirSign * TwoPi * (safeT / LeoOrbitPeriodSec) + seedPhase;

            int leoOrdinal = 0;
            for (int p = 0; p < WalkerPlanes; p++)
            {
                double raan = seedRaan + p * Math.PI;
                double cosR = Math.Cos(raan);
                double sinR = Math.Sin(raan);
                double planeStagger = p * (Math.PI * 0.25); // Walker F=1: 45 deg inter-plane stagger

                for (int k = 0; k < WalkerPerPlane; k++)
                {
                    double u = uBase + k * (Math.PI * 0.5) + planeStagger;
                    double cosU = Math.Cos(u);
                    double sinU = Math.Sin(u);

                    // ECI coordinates of circular inclined Walker plane
                    double xi = LeoSemiMajorAxisR * (cosR * cosU - sinR * sinU * cosI);
                    double yi = LeoSemiMajorAxisR * (sinR * cosU + cosR * sinU * cosI);
                    double zi = LeoSemiMajorAxisR * (sinU * sinI);

                    // Rotate ECI -> rotating planet ECEF
                    double sx = xi * cosPR + yi * sinPR;
                    double sy = -xi * sinPR + yi * cosPR;

                    MsrSatelliteRelayId rid = (MsrSatelliteRelayId)((int)MsrSatelliteRelayId.LeoA1 + leoOrdinal);
                    int sigId = count + 1;
                    string code = GetLeoCode(profile.LeoCodePrefix, leoOrdinal);
                    string dname = p == 0 ? LeoNames_PlaneA[k] : LeoNames_PlaneB[k];

                    dst[count++] = ProjectEcefToRelay(
                        rid, sigId, code, dname,
                        maxTier: 4, baseLatencyMs: 2, leoPlane: (byte)p,
                        isMoving: true, isLowOrbit: true, isLagrange: false,
                        sx, sy, zi, sinLat, cosLat, maskDeg);

                    leoOrdinal++;
                }
            }

            // Clear any unused trailing slots cleanly
            for (int i = count; i < MaxRelayCount; i++)
                dst[i] = default;

            return count;
        }

        private static string GetLeoCode(string prefix, int ordinal)
        {
            if (ordinal < 0 || ordinal >= WalkerLeoCount) return "LEO-A1";
            if (prefix == "LLO") return LeoCodes_LLO[ordinal];
            if (prefix == "LMO") return LeoCodes_LMO[ordinal];
            if (prefix == "LVO") return LeoCodes_LVO[ordinal];
            return LeoCodes_LEO[ordinal];
        }

        private static string GetLagrangeCode(string prefix, int kindIdx)
        {
            if (kindIdx < 0 || kindIdx > 3) return "L1-REL";
            if (prefix == "EM") return LagCodes_EM[kindIdx];
            if (prefix == "JE") return LagCodes_JE[kindIdx];
            if (prefix == "SM") return LagCodes_SM[kindIdx];
            if (prefix == "JV") return LagCodes_JV[kindIdx];
            if (prefix == "SV") return LagCodes_SV[kindIdx];
            return LagCodes_Gen[kindIdx];
        }

        public static int FindRelayIndexById(MsrSatelliteRelayState[] relays, int activeCount, MsrSatelliteRelayId id)
        {
            if (relays == null || id == MsrSatelliteRelayId.None) return -1;
            int lim = Math.Min(activeCount, relays.Length);
            for (int i = 0; i < lim; i++)
            {
                if (relays[i].Id == id)
                    return i;
            }
            return -1;
        }

        private static double SolveKeplerEquation(double meanAnom, double e)
        {
            double E = meanAnom + e * Math.Sin(meanAnom);
            for (int iter = 0; iter < 4; iter++)
            {
                double f = E - e * Math.Sin(E) - meanAnom;
                double fp = 1.0 - e * Math.Cos(E);
                E -= f / fp;
            }
            return E;
        }

        private static MsrSatelliteRelayState ProjectEcefToRelay(
            MsrSatelliteRelayId id,
            int signalId,
            string code,
            string displayName,
            int maxTier,
            int baseLatencyMs,
            byte leoPlane,
            bool isMoving,
            bool isLowOrbit,
            bool isLagrange,
            double satX,
            double satY,
            double satZ,
            double sinLat,
            double cosLat,
            float maskDeg)
        {
            // Observer at (cosLat, 0, sinLat) on unit sphere R = 1.0
            // Local ENU basis: East = (0, 1, 0), North = (-sinLat, 0, cosLat), Up = (cosLat, 0, sinLat)
            double e = satY;
            double n = -satX * sinLat + satZ * cosLat;
            double u = satX * cosLat + satZ * sinLat - 1.0;

            double len = Math.Sqrt(e * e + n * n + u * u);
            if (len < 1e-9) len = 1.0;

            double de = e / len;
            double du = ClampDouble(u / len, -1.0, 1.0);
            double dn = n / len;

            float elDeg = (float)(Math.Asin(du) * RadToDeg);
            float zenithDeg = Clamp(90f - elDeg, 0f, 180f);
            float azDeg = Wrap360((float)(Math.Atan2(de, dn) * RadToDeg));

            return new MsrSatelliteRelayState
            {
                Id = id,
                SignalId = signalId,
                Code = code,
                DisplayName = displayName,
                MaxTier = maxTier,
                BaseLatencyMs = baseLatencyMs,
                LeoPlane = leoPlane,
                IsMoving = isMoving,
                IsLowOrbit = isLowOrbit,
                IsLagrange = isLagrange,
                IsAboveHorizon = elDeg >= maskDeg,
                AzimuthDeg = azDeg,
                ElevationDeg = elDeg,
                ZenithDeg = zenithDeg,
                DirX = (float)(-de),
                DirY = (float)du,
                DirZ = (float)(-dn)
            };
        }

        /// <summary>
        /// Converts Stationeers HUD compass azimuth (0 = -Z North, 90 = -X East, 180 = +Z South, 270 = +X West)
        /// and elevation above horizon [-90..90] into a normalized Stationeers world 3D sky unit vector.
        /// Matches PlayerStateWindow compass ((eulerAngles.y + 180) % 360) and OrbitalSimulation.GetSceneRotation().
        /// </summary>
        public static void SkyAnglesToDirection(float azDeg, float elDeg, out float x, out float y, out float z)
        {
            double azRad = azDeg * DegToRad;
            double elRad = elDeg * DegToRad;
            double cosEl = Math.Cos(elRad);
            x = (float)(-cosEl * Math.Sin(azRad));
            y = (float)Math.Sin(elRad);
            z = (float)(-cosEl * Math.Cos(azRad));
        }

        /// <summary>
        /// Converts a normalized Stationeers 3D world direction into HUD compass azimuth [0..360)
        /// (0 = -Z North, 90 = -X East, 180 = +Z South, 270 = +X West), elevation [-90..90],
        /// and Stationeers zenith Vertical [0..180] (0 = straight up, 90 = horizon, >90 = below horizon).
        /// </summary>
        public static void DirectionToSkyAngles(float x, float y, float z, out float azDeg, out float elDeg, out float zenithDeg)
        {
            float len = (float)Math.Sqrt(x * x + y * y + z * z);
            if (len < 0.0001f)
            {
                azDeg = 0f;
                elDeg = 90f;
                zenithDeg = 0f;
                return;
            }
            float nx = x / len;
            float ny = Clamp(y / len, -1f, 1f);
            float nz = z / len;
            elDeg = (float)(Math.Asin(ny) * RadToDeg);
            zenithDeg = Clamp(90f - elDeg, 0f, 180f);
            azDeg = Wrap360((float)(Math.Atan2(-nx, -nz) * RadToDeg));
        }

        /// <summary>
        /// Evaluates RF propagation factor [0.50..1.00] from ambient planet pressure (kPa) and active weather storm state.
        /// Vacuum worlds (Moon/Mimas) = 1.00; Mars/Europa = ~0.95 (drops ~0.25-0.30 in storms); Venus/Vulcan = ~0.82-0.86.
        /// </summary>
        public static float EvaluateEnvironmentPropagation(float ambientPressureKpa, bool isStormRunning, float stormSolarRatio = 1f)
        {
            float p = Math.Max(0f, ambientPressureKpa);
            float baseProp;
            if (p <= 1.0f)
                baseProp = 1.00f;
            else if (p <= 25f)
                baseProp = 1.00f - ((p - 1f) / 24f) * 0.05f;
            else if (p <= 150f)
                baseProp = 0.95f - ((p - 25f) / 125f) * 0.07f;
            else
                baseProp = 0.88f - Clamp((p - 150f) / 450f, 0f, 1f) * 0.08f;

            if (isStormRunning)
            {
                float stormDepth = Clamp(1f - Clamp(stormSolarRatio, 0.1f, 1f), 0.15f, 0.90f);
                float atten = 0.20f + 0.15f * stormDepth;
                baseProp = Math.Max(0.50f, baseProp - atten);
            }
            return Clamp(baseProp, 0.50f, 1.00f);
        }

        /// <summary>
        /// Backwards-compatible overload using Mars defaults (horizon mask 6..12 deg, all populated relays in buffer).
        /// </summary>
        public static MsrSatelliteDishEval EvaluateDishRfLink(
            MsrSatelliteDishTier tier,
            bool isOnline,
            bool isIgnoredTrading,
            bool isObstructed,
            float aimDirX,
            float aimDirY,
            float aimDirZ,
            float settingWatts,
            float minWatts,
            float maxWatts,
            float envPropagation01,
            MsrSatelliteRelayState[] relays,
            MsrSatelliteRelayId preferredLockedRelay = MsrSatelliteRelayId.None)
        {
            int count = 0;
            if (relays != null)
            {
                for (int i = 0; i < relays.Length; i++)
                {
                    if (relays[i].Id != MsrSatelliteRelayId.None) count = i + 1;
                }
            }
            return EvaluateDishRfLink(
                tier, isOnline, isIgnoredTrading, isObstructed,
                aimDirX, aimDirY, aimDirZ,
                settingWatts, minWatts, maxWatts,
                envPropagation01, relays, count,
                MinLockElevationDeg, FullSkyElevationDeg,
                preferredLockedRelay);
        }

        /// <summary>
        /// Evaluates a single vanilla SatelliteDish against all active visible orbital relays using:
        ///   - Option A Transponder Lock / Hysteresis: if <paramref name="preferredLockedRelay"/> is still visible
        ///     and within the beam (Signal >= Weak 25%), keep locked on it so crossing LEOs / intersecting Walker planes
        ///     never hijack the transponder session!
        ///   - True 3D dot-product beam alignment, transmit wattage Setting, planet horizon/cloud mask grazing fade,
        ///     close-range LEO proximity gain (2.0x BW, +10% RF margin), environmental attenuation, and adaptive modulation.
        /// </summary>
        public static MsrSatelliteDishEval EvaluateDishRfLink(
            MsrSatelliteDishTier tier,
            bool isOnline,
            bool isIgnoredTrading,
            bool isObstructed,
            float aimDirX,
            float aimDirY,
            float aimDirZ,
            float settingWatts,
            float minWatts,
            float maxWatts,
            float envPropagation01,
            MsrSatelliteRelayState[] relays,
            int activeRelayCount,
            float horizonMaskDeg,
            float fullSkyElevDeg,
            MsrSatelliteRelayId preferredLockedRelay = MsrSatelliteRelayId.None)
        {
            MsrSatelliteDishSpecs specs = GetDishSpecs(tier);
            var res = new MsrSatelliteDishEval
            {
                RatedBandwidthGbps = specs.RatedBandwidthGbps,
                EnvPropagation01 = Clamp(envPropagation01, 0.50f, 1.00f),
                AngularErrorDeg = 180f
            };

            if (isIgnoredTrading)
            {
                res.LinkState = MsrSatelliteLinkState.IgnoredTrading;
                return res;
            }
            if (!isOnline || tier == MsrSatelliteDishTier.None)
            {
                res.LinkState = MsrSatelliteLinkState.Offline;
                return res;
            }

            float powerFrac = (maxWatts > minWatts + 0.1f)
                ? Clamp((settingWatts - minWatts) / (maxWatts - minWatts), 0f, 1f)
                : 1f;
            res.PowerFrac01 = powerFrac;

            if (isObstructed)
            {
                res.LinkState = MsrSatelliteLinkState.Obstructed;
                return res;
            }

            int relayLen = (relays != null) ? Math.Min(activeRelayCount, relays.Length) : 0;
            if (relayLen <= 0)
            {
                res.LinkState = MsrSatelliteLinkState.NoLock;
                return res;
            }

            float aLen = (float)Math.Sqrt(aimDirX * aimDirX + aimDirY * aimDirY + aimDirZ * aimDirZ);
            if (aLen < 0.0001f)
            {
                res.LinkState = MsrSatelliteLinkState.NoLock;
                return res;
            }
            float ax = aimDirX / aLen;
            float ay = aimDirY / aLen;
            float az = aimDirZ / aLen;

            float halfBeam = Math.Max(1.0f, specs.HalfBeamDeg);
            float sqrtP = (float)Math.Sqrt(powerFrac);
            float txSignalBoost = 0.72f + 0.42f * sqrtP; // 0.72 @ minWatts, 1.02 @ 50%, 1.14 @ 100%
            float txBwScale     = 0.35f + 0.65f * sqrtP; // 35% @ minWatts, 81% @ 50%, 100% @ 100%
            res.PowerSignalBoost = txSignalBoost;

            float safeMask = Math.Max(1.0f, horizonMaskDeg);
            float safeFull = Math.Max(safeMask + 2.0f, fullSkyElevDeg);

            int chosenIdx = -1;
            float chosenErr = 180f;
            float chosenAimGain = 0f;
            float chosenSig01 = 0f;

            // OPTION A — Transponder Lock / Hysteresis:
            // If this dish is already locked onto a specific satellite transponder and that satellite is STILL
            // above the horizon mask AND inside the dish's beam (>= SignalWeakMin 25%), keep the active session!
            if (preferredLockedRelay != MsrSatelliteRelayId.None)
            {
                int prefIdx = FindRelayIndexById(relays, relayLen, preferredLockedRelay);
                if (prefIdx >= 0 && relays[prefIdx].IsAboveHorizon)
                {
                    MsrSatelliteRelayState pr = relays[prefIdx];
                    float pErr = ComputeAngularErrorDeg(ax, ay, az, pr);
                    float pAimGain = ComputeAimGain(pErr, halfBeam);
                    float pSig = ComputeTotalSignal01(pAimGain, res.EnvPropagation01, pr, safeMask, safeFull, txSignalBoost);
                    if (pSig >= SignalWeakMin)
                    {
                        chosenIdx = prefIdx;
                        chosenErr = pErr;
                        chosenAimGain = pAimGain;
                        chosenSig01 = pSig;
                    }
                }
            }

            // Otherwise, acquire the closest visible orbital relay inside the sky
            if (chosenIdx < 0)
            {
                for (int i = 0; i < relayLen; i++)
                {
                    MsrSatelliteRelayState r = relays[i];
                    if (r.Id == MsrSatelliteRelayId.None || !r.IsAboveHorizon)
                        continue;

                    float err = ComputeAngularErrorDeg(ax, ay, az, r);
                    if (err < chosenErr)
                    {
                        chosenErr = err;
                        chosenIdx = i;
                    }
                }

                if (chosenIdx < 0)
                {
                    res.LinkState = MsrSatelliteLinkState.NoLock;
                    return res;
                }

                MsrSatelliteRelayState br = relays[chosenIdx];
                chosenAimGain = ComputeAimGain(chosenErr, halfBeam);
                chosenSig01 = ComputeTotalSignal01(chosenAimGain, res.EnvPropagation01, br, safeMask, safeFull, txSignalBoost);
            }

            MsrSatelliteRelayState bestRelay = relays[chosenIdx];
            res.AngularErrorDeg = chosenErr;
            res.AimGain01 = chosenAimGain;
            res.Signal01 = chosenSig01;
            res.SignalPct = (byte)Math.Round(chosenSig01 * 100f);

            float ratedBw = bestRelay.IsLowOrbit ? specs.LeoRatedBandwidthGbps : specs.RatedBandwidthGbps;
            res.RatedBandwidthGbps = ratedBw;

            if (chosenSig01 < SignalWeakMin)
            {
                res.LinkState = MsrSatelliteLinkState.NoLock;
                res.LockedRelay = MsrSatelliteRelayId.None;
                res.RatedBandwidthGbps = specs.RatedBandwidthGbps;
                return res;
            }

            res.LockedRelay = bestRelay.Id;
            int maxAllowedTier = bestRelay.MaxTier;
            float modScale;
            float jitterMs;

            if (chosenSig01 >= SignalLockedMin)
            {
                res.LinkState = MsrSatelliteLinkState.Locked;
                modScale = 1.0f;
                jitterMs = 0f;
            }
            else if (chosenSig01 >= SignalDegradedMin)
            {
                res.LinkState = MsrSatelliteLinkState.Degraded;
                float t = (chosenSig01 - SignalDegradedMin) / (SignalLockedMin - SignalDegradedMin);
                modScale = 0.55f + 0.40f * t;
                jitterMs = 12f - 8f * t;
            }
            else
            {
                res.LinkState = MsrSatelliteLinkState.Weak;
                float t = (chosenSig01 - SignalWeakMin) / (SignalDegradedMin - SignalWeakMin);
                modScale = 0.20f + 0.35f * t;
                jitterMs = 40f - 25f * t;
                // Weak signal breaks T4 2ms optical phase-lock down to T3 8ms fallback
                if (maxAllowedTier >= 4) maxAllowedTier = 3;
            }

            res.EffectiveTier = maxAllowedTier;
            res.EffectiveBandwidthGbps = ratedBw * txBwScale * modScale;
            res.JitterMs = jitterMs;
            int baseLat = GetNominalTierLatencyMs(maxAllowedTier);
            res.EffectiveLatencyMs = baseLat + (int)Math.Round(jitterMs);
            return res;
        }

        private static float ComputeAngularErrorDeg(float ax, float ay, float az, in MsrSatelliteRelayState r)
        {
            float dot = Clamp(ax * r.DirX + ay * r.DirY + az * r.DirZ, -1f, 1f);
            return (float)(Math.Acos(dot) * RadToDeg);
        }

        private static float ComputeAimGain(float errDeg, float halfBeam)
        {
            // Super-Gaussian antenna lobe: flat >=97% lock plateau near dead-center, exact -3 dB (0.50) at HalfBeamDeg
            if (errDeg >= halfBeam * 2.6f) return 0f;
            float ratio = errDeg / halfBeam;
            return (float)Math.Exp(-Ln2 * Math.Pow(ratio, 2.4));
        }

        private static float ComputeTotalSignal01(
            float aimGain,
            float envPropagation01,
            in MsrSatelliteRelayState r,
            float maskDeg,
            float fullSkyDeg,
            float txSignalBoost)
        {
            float horizonFactor = 1.0f;
            if (r.ElevationDeg < fullSkyDeg)
            {
                float ht = Clamp((r.ElevationDeg - maskDeg) / (fullSkyDeg - maskDeg), 0f, 1f);
                horizonFactor = 0.80f + 0.20f * ht;
            }
            float orbitSigMult = r.IsLowOrbit ? LeoSignalMarginMult : 1.0f;
            return Clamp(aimGain * envPropagation01 * horizonFactor * txSignalBoost * orbitSigMult, 0f, 1f);
        }

        /// <summary>
        /// Backwards-compatible wrapper that maps a single aggregated WAN card pool onto its highest tier.
        /// Prefer the per-tier overload for Phase 2 multi-tier WAN Edge Routers.
        /// </summary>
        public static MsrSiteSatelliteSummary AggregateSiteWanWithDishes(
            MsrSatelliteDishMode mode,
            float rawWanCardGbps,
            int bestWanCardTier,
            bool hasExistingActiveContracts,
            bool siteEverHadClaimedDish,
            float envPropagation01,
            bool isStormActive,
            MsrSatelliteDishEval[] dishEvals,
            int dishCount)
        {
            float c1 = bestWanCardTier == 1 ? rawWanCardGbps : 0f;
            float c2 = bestWanCardTier == 2 ? rawWanCardGbps : 0f;
            float c3 = bestWanCardTier == 3 ? rawWanCardGbps : 0f;
            float c4 = bestWanCardTier >= 4 ? rawWanCardGbps : 0f;
            return AggregateSiteWanWithDishes(
                mode, c1, c2, c3, c4,
                hasExistingActiveContracts, siteEverHadClaimedDish,
                envPropagation01, isStormActive, dishEvals, dishCount);
        }

        /// <summary>
        /// Combines all evaluated site dishes with per-tier (T1..T4) installed WAN Uplink cards according to
        /// <paramref name="mode"/>. Prevents low-tier WAN cards from padding high-tier latency while still
        /// letting high-tier WAN cards gracefully fall back to lower-tier locked dishes. Pure C#, zero allocations.
        /// </summary>
        public static MsrSiteSatelliteSummary AggregateSiteWanWithDishes(
            MsrSatelliteDishMode mode,
            float wanCardT1Gbps,
            float wanCardT2Gbps,
            float wanCardT3Gbps,
            float wanCardT4Gbps,
            bool hasExistingActiveContracts,
            bool siteEverHadClaimedDish,
            float envPropagation01,
            bool isStormActive,
            MsrSatelliteDishEval[] dishEvals,
            int dishCount)
        {
            float rawWanCardGbps = Math.Max(0f, wanCardT1Gbps) + Math.Max(0f, wanCardT2Gbps) +
                                   Math.Max(0f, wanCardT3Gbps) + Math.Max(0f, wanCardT4Gbps);
            int bestWanCardTier = wanCardT4Gbps > 0.01f ? 4
                                : wanCardT3Gbps > 0.01f ? 3
                                : wanCardT2Gbps > 0.01f ? 2
                                : wanCardT1Gbps > 0.01f ? 1 : 0;

            var sum = new MsrSiteSatelliteSummary
            {
                TotalDishes = dishCount,
                EnvPropagation01 = Clamp(envPropagation01, 0.50f, 1.00f),
                IsStormActive = isStormActive
            };

            float sigWeighted = 0f;
            float jitterWeighted = 0f;
            float lockedBwWeight = 0f;
            float dishT1 = 0f, dishT2 = 0f, dishT3 = 0f, dishT4 = 0f;

            for (int i = 0; i < dishCount; i++)
            {
                MsrSatelliteDishEval d = dishEvals[i];
                if (d.LinkState == MsrSatelliteLinkState.IgnoredTrading) continue;

                sum.ClaimedDishes++;
                if (d.LinkState == MsrSatelliteLinkState.Offline) continue;

                sum.OnlineDishes++;
                sum.TotalRatedDishGbps += d.RatedBandwidthGbps;

                if (d.LinkState == MsrSatelliteLinkState.Obstructed)
                {
                    sum.ObstructedDishes++;
                    continue;
                }

                if (d.LinkState == MsrSatelliteLinkState.Locked ||
                    d.LinkState == MsrSatelliteLinkState.Degraded ||
                    d.LinkState == MsrSatelliteLinkState.Weak)
                {
                    sum.LockedDishes++;
                    if (d.LinkState != MsrSatelliteLinkState.Locked)
                        sum.DegradedOrWeakDishes++;

                    sum.TotalEffectiveDishGbps += d.EffectiveBandwidthGbps;
                    if (d.EffectiveTier >= 4) dishT4 += d.EffectiveBandwidthGbps;
                    else if (d.EffectiveTier == 3) dishT3 += d.EffectiveBandwidthGbps;
                    else if (d.EffectiveTier == 2) dishT2 += d.EffectiveBandwidthGbps;
                    else if (d.EffectiveTier == 1) dishT1 += d.EffectiveBandwidthGbps;

                    if (d.EffectiveTier > sum.BestDishTier)
                        sum.BestDishTier = d.EffectiveTier;
                    if (d.LockedRelay == MsrSatelliteRelayId.IgsoOptic ||
                        (IsLagrangeRelay(d.LockedRelay) && d.EffectiveTier >= 3))
                        sum.HasIgsoLock = true;
                    if (IsLeoRelay(d.LockedRelay) && d.EffectiveTier >= 4)
                        sum.HasLeoLock = true;

                    float w = Math.Max(0.1f, d.EffectiveBandwidthGbps);
                    sigWeighted += d.Signal01 * w;
                    jitterWeighted += d.JitterMs * w;
                    lockedBwWeight += w;
                }
            }

            if (lockedBwWeight > 0.001f)
            {
                sum.WeightedSignal01 = Clamp(sigWeighted / lockedBwWeight, 0f, 1f);
                sum.AverageRfJitterMs = Math.Max(0f, jitterWeighted / lockedBwWeight);
            }

            int rawLat = GetNominalTierLatencyMs(bestWanCardTier);
            if (mode == MsrSatelliteDishMode.Off || mode == MsrSatelliteDishMode.MonitorOnly)
            {
                sum.TieredWan = MsrNetworkFabricMath.ComputeTieredWanCapacity(
                    wanCardT1Gbps, wanCardT2Gbps, wanCardT3Gbps, wanCardT4Gbps,
                    dishT1, dishT2, dishT3, dishT4, enforceDishes: false);
                sum.EffectiveWanBandwidthGbps = sum.TieredWan.TotalEffectiveGbps;
                sum.EffectiveWanTier = sum.TieredWan.BestEffectiveTier;
                sum.EffectiveWanLatencyMs = rawLat;
                if (rawWanCardGbps <= 0.01f)
                    sum.StatusNote = "No online WAN Uplink";
                else if (mode == MsrSatelliteDishMode.MonitorOnly && sum.LockedDishes == 0)
                    sum.StatusNote = "Satellite Monitor Only (not enforcing dish cap)";
                else
                    sum.StatusNote = string.Empty;
                return sum;
            }

            if (sum.ClaimedDishes == 0 && hasExistingActiveContracts && !siteEverHadClaimedDish)
            {
                sum.IsLegacyNoDishGrace = true;
                sum.TieredWan = MsrNetworkFabricMath.ComputeTieredWanCapacity(
                    wanCardT1Gbps, wanCardT2Gbps, wanCardT3Gbps, wanCardT4Gbps,
                    dishT1, dishT2, dishT3, dishT4, enforceDishes: false);
                sum.EffectiveWanBandwidthGbps = sum.TieredWan.TotalEffectiveGbps;
                sum.EffectiveWanTier = sum.TieredWan.BestEffectiveTier;
                sum.EffectiveWanLatencyMs = rawLat;
                sum.StatusNote = rawWanCardGbps > 0.01f
                    ? "LEGACY GRACE: Wire an outdoor Satellite Dish (active contracts preserved)"
                    : "No online WAN Uplink";
                return sum;
            }

            if (rawWanCardGbps <= 0.01f)
            {
                sum.TieredWan = default;
                sum.EffectiveWanBandwidthGbps = 0f;
                sum.EffectiveWanTier = 0;
                sum.EffectiveWanLatencyMs = 0;
                sum.StatusNote = "No online WAN Uplink";
                return sum;
            }

            if (sum.ClaimedDishes == 0)
            {
                sum.TieredWan = MsrNetworkFabricMath.ComputeTieredWanCapacity(
                    wanCardT1Gbps, wanCardT2Gbps, wanCardT3Gbps, wanCardT4Gbps,
                    0f, 0f, 0f, 0f, enforceDishes: true);
                sum.EffectiveWanBandwidthGbps = 0f;
                sum.EffectiveWanTier = 0;
                sum.EffectiveWanLatencyMs = 0;
                sum.StatusNote = "No Satellite Dish on Data Cable";
                return sum;
            }

            if (sum.LockedDishes == 0)
            {
                sum.TieredWan = MsrNetworkFabricMath.ComputeTieredWanCapacity(
                    wanCardT1Gbps, wanCardT2Gbps, wanCardT3Gbps, wanCardT4Gbps,
                    0f, 0f, 0f, 0f, enforceDishes: true);
                sum.EffectiveWanBandwidthGbps = 0f;
                sum.EffectiveWanTier = 0;
                sum.EffectiveWanLatencyMs = 0;
                sum.StatusNote = sum.ObstructedDishes > 0
                    ? "Satellite Dish obstructed (move outdoors / clear sky)"
                    : (sum.OnlineDishes == 0
                        ? "Satellite Dish offline / unpowered"
                        : "Satellite Dish has no relay lock (aim at Almanac coords)");
                return sum;
            }

            sum.TieredWan = MsrNetworkFabricMath.ComputeTieredWanCapacity(
                wanCardT1Gbps, wanCardT2Gbps, wanCardT3Gbps, wanCardT4Gbps,
                dishT1, dishT2, dishT3, dishT4, enforceDishes: true);
            sum.EffectiveWanBandwidthGbps = sum.TieredWan.TotalEffectiveGbps;
            sum.EffectiveWanTier = sum.TieredWan.BestEffectiveTier;
            int effBaseLat = GetNominalTierLatencyMs(sum.EffectiveWanTier);
            sum.EffectiveWanLatencyMs = effBaseLat + (int)Math.Round(sum.AverageRfJitterMs);

            if (bestWanCardTier >= 4 && !sum.HasLeoLock)
                sum.StatusNote = sum.EffectiveWanTier <= 2
                    ? "T4 WAN capped at T2 (track Walker LEO passes for 2ms Quantum-Sync)"
                    : "T4 WAN capped at T3 (track Walker LEO passes for 2ms Quantum-Sync)";
            else if (bestWanCardTier >= 3 && sum.BestDishTier < 3)
                sum.StatusNote = "T3 WAN capped at T2 (lock a T3 IGSO/Lagrange or T4 Walker LEO relay)";
            else if (sum.TotalEffectiveDishGbps + 0.05f < rawWanCardGbps)
                sum.StatusNote = sum.IsStormActive
                    ? "Storm RF fade capping WAN (boost Dish Setting watts)"
                    : "Satellite Dish bandwidth cap below installed WAN cards";
            else if (sum.DegradedOrWeakDishes > 0)
                sum.StatusNote = sum.IsStormActive
                    ? "Storm attenuating RF signal (+ms jitter)"
                    : "Satellite Dish RF signal degraded (check aim / watts)";
            else
                sum.StatusNote = string.Empty;

            return sum;
        }

        public static bool IsLeoRelay(MsrSatelliteRelayId id)
        {
            return id >= MsrSatelliteRelayId.LeoA1 && id <= MsrSatelliteRelayId.LeoB4;
        }

        public static bool IsLagrangeRelay(MsrSatelliteRelayId id)
        {
            return id >= MsrSatelliteRelayId.LagrangeL1 && id <= MsrSatelliteRelayId.LagrangeL5;
        }

        public static int GetNominalTierLatencyMs(int wanTier)
        {
            switch (wanTier)
            {
                case 1: return 40;
                case 2: return 20;
                case 3: return 8;
                case 4: return 2;
                default: return 0;
            }
        }

        public static string FormatLinkStateShort(MsrSatelliteLinkState state)
        {
            switch (state)
            {
                case MsrSatelliteLinkState.Locked:         return "LOCKED";
                case MsrSatelliteLinkState.Degraded:       return "DEGRADED";
                case MsrSatelliteLinkState.Weak:           return "WEAK";
                case MsrSatelliteLinkState.NoLock:         return "NO LOCK";
                case MsrSatelliteLinkState.Obstructed:     return "OBSTRUCTED";
                case MsrSatelliteLinkState.IgnoredTrading: return "TRADING";
                default:                                   return "OFFLINE";
            }
        }

        public static string FormatModulationLabel(MsrSatelliteLinkState state)
        {
            switch (state)
            {
                case MsrSatelliteLinkState.Locked:   return "256-QAM";
                case MsrSatelliteLinkState.Degraded: return "16-QAM";
                case MsrSatelliteLinkState.Weak:     return "QPSK";
                default:                             return "--";
            }
        }

        public static float Wrap360(float deg)
        {
            float r = deg % 360f;
            return r < 0f ? r + 360f : r;
        }

        // =====================================================================
        // NATIVE STATIONEERS LOGICSTACK BIT-PACKED INTERNAL MEMORY (16 words = 128 B)
        //   All packed values use bits 0..47 (< 2^48), 100% unsigned inside IC10's
        //   exact 53-bit IEEE-754 integer payload for clean `get` + `ext` unpacking.
        // =====================================================================
        public const int OrbitalMemStackSize         = 16;
        public const int OrbitalMemAddrSiteUplink    = 12;
        public const int OrbitalMemAddrPlanetProfile = 13;

        public const byte OrbitalMemOpNone           = 0;
        public const byte OrbitalMemOpDeepRelay      = 1; // Addresses 0..11: GEO / IGSO / Lagrange L1..L5
        public const byte OrbitalMemOpLeoPlaneA      = 2; // Addresses 0..11: Walker(8/2/1) Plane A
        public const byte OrbitalMemOpLeoPlaneB      = 3; // Addresses 0..11: Walker(8/2/1) Plane B
        public const byte OrbitalMemOpSiteUplink     = 4; // Address 12: Live site RF signal, sky RF%, storm, dish Gbps
        public const byte OrbitalMemOpPlanetProfile  = 5; // Address 13: Planet relay count, horizon mask, max vertical

        public static byte GetRelayMemoryOpCode(MsrSatelliteRelayId id)
        {
            if (id == MsrSatelliteRelayId.None) return OrbitalMemOpNone;
            if (id >= MsrSatelliteRelayId.LeoA1 && id <= MsrSatelliteRelayId.LeoA4) return OrbitalMemOpLeoPlaneA;
            if (id >= MsrSatelliteRelayId.LeoB1 && id <= MsrSatelliteRelayId.LeoB4) return OrbitalMemOpLeoPlaneB;
            return OrbitalMemOpDeepRelay;
        }

        /// <summary>
        /// Packs one orbital relay into a 48-bit Stationeers LogicStack word (valid at addresses 0..11):
        ///   bits 0-7   : OP_CODE (BYTE_8: 1=DeepRelay, 2=LeoPlaneA, 3=LeoPlaneB)
        ///   bits 8-15  : LOCKABLE (BOOL_8: 1 if above planet mask, 0 if blocked/set)
        ///   bits 16-31 : HORIZONTAL_X10 (USHORT_16: 0..3599 -> world compass Azimuth * 10)
        ///   bits 32-47 : VERTICAL_X10 (USHORT_16: 0..1800 -> world Zenith * 10; &lt;900 above horizon)
        /// </summary>
        public static double PackRelayMemoryWord(in MsrSatelliteRelayState relay)
        {
            byte op = GetRelayMemoryOpCode(relay.Id);
            if (op == OrbitalMemOpNone) return 0.0;

            uint lockable = relay.IsAboveHorizon ? 1u : 0u;
            int hX10 = (int)Math.Round(Wrap360(relay.AzimuthDeg) * 10.0);
            if (hX10 >= 3600 || hX10 < 0) hX10 = ((hX10 % 3600) + 3600) % 3600;
            int vX10 = (int)Math.Round(Clamp(relay.ZenithDeg, 0f, 180f) * 10.0);
            if (vX10 < 0) vX10 = 0;
            else if (vX10 > 1800) vX10 = 1800;

            ulong packed = (ulong)op
                         | ((ulong)lockable << 8)
                         | ((ulong)(ushort)hX10 << 16)
                         | ((ulong)(ushort)vX10 << 32);
            return (double)packed;
        }

        /// <summary>
        /// Packs site RF uplink telemetry into a 48-bit Stationeers LogicStack word (valid at address 12):
        ///   bits 0-7   : OP_CODE (BYTE_8: 4=SiteUplink)
        ///   bits 8-15  : SIGNAL_PCT (BYTE_8: 0..100)
        ///   bits 16-23 : SKY_RF_PCT (BYTE_8: 0..100)
        ///   bits 24-31 : STORM_ACTIVE (BOOL_8: 0/1)
        ///   bits 32-47 : DISH_GBPS_X10 (USHORT_16: total effective dish capacity Gbps * 10)
        /// </summary>
        public static double PackSiteUplinkMemoryWord(in MsrSiteSatelliteSummary summary)
        {
            byte sigPct = (byte)Clamp((float)Math.Round(summary.WeightedSignal01 * 100f), 0f, 100f);
            byte skyPct = (byte)Clamp((float)Math.Round(summary.EnvPropagation01 * 100f), 0f, 100f);
            uint storm  = summary.IsStormActive ? 1u : 0u;
            ushort gbpsX10 = (ushort)Clamp((float)Math.Round(summary.TotalEffectiveDishGbps * 10f), 0f, 65535f);

            ulong packed = (ulong)OrbitalMemOpSiteUplink
                         | ((ulong)sigPct << 8)
                         | ((ulong)skyPct << 16)
                         | ((ulong)storm << 24)
                         | ((ulong)gbpsX10 << 32);
            return (double)packed;
        }

        /// <summary>
        /// Packs active planet orbital parameters into a 32-bit Stationeers LogicStack word (valid at address 13):
        ///   bits 0-7   : OP_CODE (BYTE_8: 5=PlanetProfile)
        ///   bits 8-15  : RELAY_COUNT (BYTE_8: 10 Mars, 11 Moons, 12 Vulcan/Venus)
        ///   bits 16-23 : HORIZON_MASK (BYTE_8: 6 Mars/Moons, 8 Vulcan, 18 Venus)
        ///   bits 24-31 : MAX_VERTICAL (BYTE_8: 90 - HORIZON_MASK -> 84 / 82 / 72 deg)
        /// </summary>
        public static double PackPlanetProfileMemoryWord(in MsrPlanetOrbitalProfile profile, int activeRelayCount)
        {
            byte count = (byte)Clamp(activeRelayCount, 0f, MaxRelayCount);
            byte mask  = (byte)Clamp((float)Math.Round(profile.HorizonMaskDeg), 0f, 89f);
            byte maxV  = (byte)(90 - mask);

            ulong packed = (ulong)OrbitalMemOpPlanetProfile
                         | ((ulong)count << 8)
                         | ((ulong)mask << 16)
                         | ((ulong)maxV << 24);
            return (double)packed;
        }

        private static double WrapTwoPi(double rad)
        {
            double r = rad % TwoPi;
            return r < 0.0 ? r + TwoPi : r;
        }

        private static bool ContainsIgnoreCase(string haystack, string needle)
        {
            return !string.IsNullOrEmpty(haystack) &&
                   haystack.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static float Hash01(int seed, int salt)
        {
            unchecked
            {
                ulong z = (ulong)(uint)seed * 0x9E3779B97F4A7C15UL ^ (ulong)(uint)salt * 0xBF58476D1CE4E5B9UL;
                z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
                z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
                z ^= z >> 31;
                return (z >> 40) * (1.0f / 16777216.0f);
            }
        }

        private static float Clamp(float v, float min, float max) => v < min ? min : (v > max ? max : v);
        private static double ClampDouble(double v, double min, double max) => v < min ? min : (v > max ? max : v);
    }
}
