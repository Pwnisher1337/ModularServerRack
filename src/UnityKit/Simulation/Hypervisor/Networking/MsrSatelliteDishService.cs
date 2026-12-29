using System;
using System.Collections.Generic;
using System.Reflection;
using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Networks;
using Assets.Scripts.Objects.Electrical;
using Assets.Scripts.Objects.Pipes;
using UnityEngine;
using UnityEngine.Rendering;
using Weather;

namespace ModularServerRack.Simulation
{
    /// <summary>
    /// Live runtime snapshot of a single vanilla Stationeers SatelliteDish connected to a Datacenter Data Cable.
    /// </summary>
    internal sealed class MsrSatelliteDishLiveInfo
    {
        public long ReferenceId;
        public long ScopeId;
        public string DisplayName = string.Empty;
        public MsrSatelliteDishTier Tier;
        public bool IsOnline;
        public bool IsIgnoredTrading;
        public bool IsObstructed;
        public float SettingWatts;         // Effective clamped Datacenter TX watts [MinWatts..MaxWatts]
        public float RawDialWatts;         // Unclamped vanilla dish Setting knob value
        public float MinWatts;
        public float MaxWatts;
        public float LiveTransmitWatts;
        public float RawLocalHorizontalDeg; // Dish's own Horizontal knob/IC10 reading [0..360)
        public float RawLocalVerticalDeg;   // Dish's own Vertical knob/IC10 reading [0..90]
        public float WorldAimAzimuthDeg;    // True 3D DishForward world compass azimuth [0..360)
        public float WorldAimElevationDeg;  // True 3D DishForward elevation above horizon [0..90]
        public float WorldAimZenithDeg;     // True 3D DishForward zenith angle [0..90]
        public float CalibratedAzOffsetDeg; // WorldAz - LocalH (compensates for 0/90/180/270 placement & prefab axis)
        public bool HasCalibratedOffset;
        public float TargetPrimaryDeepLocalH;
        public float TargetPrimaryDeepLocalV;
        public string TargetPrimaryDeepCode = string.Empty;
        public bool TargetPrimaryDeepVisible;
        public float TargetSecondaryDeepLocalH;
        public float TargetSecondaryDeepLocalV;
        public string TargetSecondaryDeepCode = string.Empty;
        public bool TargetSecondaryDeepVisible;
        public float TargetBestLeoLocalH;
        public float TargetBestLeoLocalV;
        public string TargetBestLeoCode = string.Empty;
        public bool TargetBestLeoVisible;
        public MsrSatelliteDishEval Eval;
        public Vector3 WorldPosition;

        public MsrSatelliteDishLiveInfo Clone()
        {
            return (MsrSatelliteDishLiveInfo)MemberwiseClone();
        }
    }

    /// <summary>
    /// Runtime Unity service bridging vanilla Stationeers <see cref="SatelliteDish"/> structures,
    /// <see cref="WeatherManager"/> storm attenuation, throttled clear-sky raycasts, continuous transmit
    /// wattage draw, IC10 telemetry pins, and lightweight night-sky orbital relay beacons.
    /// </summary>
    internal static class MsrSatelliteDishService
    {
        private sealed class DishRuntimeCache
        {
            public float NextObstructionCheckTime;
            public Vector3 LastCheckAimDir;
            public bool CachedObstructed;
            public float CalibratedAzOffsetDeg;
            public bool HasCalibratedOffset;
            public MsrSatelliteRelayId LastLockedRelay;
            public readonly MsrSatelliteDishLiveInfo LiveInfo = new MsrSatelliteDishLiveInfo();
        }

        private static readonly FieldInfo FiMinWattage =
            typeof(SatelliteDish).GetField("minWattage", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        private static readonly FieldInfo FiMaxWattage =
            typeof(SatelliteDish).GetField("maxWattage", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

        private static readonly MsrSatelliteRelayState[] _relays = new MsrSatelliteRelayState[MsrSatelliteOrbitalMath.MaxRelayCount];
        private static readonly MsrSatelliteRelayState[] _visualRelays = new MsrSatelliteRelayState[MsrSatelliteOrbitalMath.MaxRelayCount];
        private static MsrPlanetOrbitalProfile _activePlanetProfile = MsrSatelliteOrbitalMath.GetPresetProfile(MsrPlanetPreset.Mars);
        private static bool _hasResolvedPlanetProfile;
        private static bool _hasPreviewProfileOverride;
        private static int _activeRelayCount = MsrSatelliteOrbitalMath.GetActiveRelayCount(MsrOrbitalRegime.GeoPlanet);
        private static double _relaysEvaluatedAtCalendar = -1.0;
        private static int _relaysEvaluatedSeed = int.MinValue;
        private static double _lastObservedCalendar = -1.0;
        private static double _subTickVisualSec;
        private static int _lastVisualClockFrame = -1;
        private static double _cachedVisualCalSec;

        private static readonly Dictionary<long, DishRuntimeCache> _dishCache = new Dictionary<long, DishRuntimeCache>(32);
        private static readonly Dictionary<long, float> _claimedDishTransmitWatts = new Dictionary<long, float>(32);
        private static readonly HashSet<long> _claimedDishIds = new HashSet<long>();
        private static readonly HashSet<long> _silentHorizDishes = new HashSet<long>();
        private static readonly HashSet<long> _silentVertDishes = new HashSet<long>();
        private static readonly Dictionary<long, MsrSiteSatelliteSummary> _siteSummaryByScope = new Dictionary<long, MsrSiteSatelliteSummary>(8);
        private static readonly Dictionary<long, List<MsrSatelliteDishLiveInfo>> _siteDishesByScope = new Dictionary<long, List<MsrSatelliteDishLiveInfo>>(8);
        private static readonly HashSet<long> _sitesThatEverHadDish = new HashSet<long>();
        private static readonly Dictionary<long, long> _rackToScopeCache = new Dictionary<long, long>(64);
        private static readonly Dictionary<long, float> _siteHandshakeSec = new Dictionary<long, float>(8);
        private static readonly Dictionary<long, double> _siteLastAlmanacCalSec = new Dictionary<long, double>(8);
        private static readonly Dictionary<long, double> _siteLastNetSyncExp = new Dictionary<long, double>(8);
        private static readonly List<long> _staleDishKeysScratch = new List<long>(16);
        private static readonly Dictionary<CableNetwork, MsrNetworkBucket> _clientBucketsByCable = new Dictionary<CableNetwork, MsrNetworkBucket>(8);
        private static readonly List<MsrNetworkBucket> _clientBucketsScratch = new List<MsrNetworkBucket>(8);
        private static float _nextDishCachePruneTime;
        private static float _clientRefreshAccum;

        private static readonly List<SatelliteDish> _dishScanScratch = new List<SatelliteDish>(16);
        private static readonly HashSet<long> _seenDishIdsScratch = new HashSet<long>();
        private static readonly HashSet<CableNetwork> _scannedNetsScratch = new HashSet<CableNetwork>();
        private static MsrSatelliteDishEval[] _evalScratch = new MsrSatelliteDishEval[16];

        // Lightweight procedural night-sky beacons (up to 12 unlit star-glint quads, zero shadows, zero colliders).
        // Initialized lazily inside EnsureSkyBeaconsCreated() so standalone tools (UiPreview) never invoke
        // Unity's native Shader.PropertyToID ECall during type initialization (.cctor).
        private static bool _shaderPropsInitialized;
        private static int _propTintColor;
        private static int _propColor;
        private static int _propEmissionColor;

        private static GameObject _skyRoot;
        private static readonly GameObject[] _beaconObjects = new GameObject[MsrSatelliteOrbitalMath.MaxRelayCount];
        private static readonly MeshRenderer[] _beaconRenderers = new MeshRenderer[MsrSatelliteOrbitalMath.MaxRelayCount];
        private static readonly Material[] _beaconMaterials = new Material[MsrSatelliteOrbitalMath.MaxRelayCount];
        private static readonly bool[] _beaconHasTint = new bool[MsrSatelliteOrbitalMath.MaxRelayCount];
        private static readonly bool[] _beaconHasColor = new bool[MsrSatelliteOrbitalMath.MaxRelayCount];
        private static readonly bool[] _beaconHasEmission = new bool[MsrSatelliteOrbitalMath.MaxRelayCount];
        private static readonly float[] _beaconLastAlpha = new float[MsrSatelliteOrbitalMath.MaxRelayCount];
        private static Mesh _beaconQuadMesh;
        private static Texture2D _beaconGlowTex;
        private static float _cachedAmbientPressureKpa;
        private static float _nextAmbientSampleTime;

        public static MsrPlanetOrbitalProfile ActivePlanetProfile
        {
            get
            {
                EnsurePlanetProfileResolved();
                return _activePlanetProfile;
            }
        }

        public static int ActiveRelayCount
        {
            get
            {
                EnsureRelaysCurrent();
                return _activeRelayCount;
            }
        }

        /// <summary>
        /// Allows <c>tools/UiPreview</c> scenarios to showcase any Stationeers planet regime cleanly without OrbitalSimulation.
        /// </summary>
        public static void SetPreviewPlanetProfile(in MsrPlanetOrbitalProfile profile)
        {
            _activePlanetProfile = profile;
            _hasResolvedPlanetProfile = true;
            _hasPreviewProfileOverride = true;
            _activeRelayCount = MsrSatelliteOrbitalMath.GetActiveRelayCount(profile.Regime);
            _relaysEvaluatedAtCalendar = -1.0;
        }

        public static void ResetAll()
        {
            _hasResolvedPlanetProfile = false;
            _hasPreviewProfileOverride = false;
            _activePlanetProfile = MsrSatelliteOrbitalMath.GetPresetProfile(MsrPlanetPreset.Mars);
            _activeRelayCount = MsrSatelliteOrbitalMath.GetActiveRelayCount(MsrOrbitalRegime.GeoPlanet);
            _relaysEvaluatedAtCalendar = -1.0;
            _relaysEvaluatedSeed = int.MinValue;
            _lastObservedCalendar = -1.0;
            _subTickVisualSec = 0.0;
            _lastVisualClockFrame = -1;
            _cachedVisualCalSec = 0.0;
            _dishCache.Clear();
            _claimedDishTransmitWatts.Clear();
            _claimedDishIds.Clear();
            _silentHorizDishes.Clear();
            _silentVertDishes.Clear();
            _siteSummaryByScope.Clear();
            _siteDishesByScope.Clear();
            _sitesThatEverHadDish.Clear();
            _rackToScopeCache.Clear();
            _siteHandshakeSec.Clear();
            _siteLastAlmanacCalSec.Clear();
            _siteLastNetSyncExp.Clear();
            _clientBucketsByCable.Clear();
            _clientBucketsScratch.Clear();
            _nextDishCachePruneTime = 0f;
            _clientRefreshAccum = 0f;
            _cachedAmbientPressureKpa = 0f;
            _nextAmbientSampleTime = 0f;
            DestroySkyBeacons();
        }

        private static void EnsurePlanetProfileResolved()
        {
            if (_hasPreviewProfileOverride || _hasResolvedPlanetProfile)
                return;

            string worldId = string.Empty;
            string playerBodyId = string.Empty;
            string primaryName = string.Empty;
            bool isMoonOfPlanet = false;
            bool isTidallyLocked = false;
            bool isRetrograde = false;
            float gameLat = float.NaN;

            try
            {
                worldId = WorldManager.CurrentWorldId ?? string.Empty;
            }
            catch { }

            try
            {
                if (OrbitalSimulation.IsValid && OrbitalSimulation.System != null)
                {
                    RotatingCelestialBody pb = OrbitalSimulation.System.PlayerBody;
                    Celestial prim = OrbitalSimulation.System.PrimaryBody;
                    if (prim != null)
                        primaryName = !string.IsNullOrEmpty(prim.Id) ? prim.Id : (prim.Name ?? string.Empty);

                    if (pb != null)
                    {
                        playerBodyId = !string.IsNullOrEmpty(pb.Id) ? pb.Id : (pb.Name ?? string.Empty);
                        isTidallyLocked = pb.TidallyLocked;
                        isRetrograde = pb.IsRetrogradeRotation;
                        // Crucial: detects Mimas as a moon even though Mimas uses SynodicRotation instead of TidallyLocked!
                        isMoonOfPlanet = pb.OrbitingBody != null && prim != null && pb.OrbitingBody != prim;
                        if (isMoonOfPlanet && pb.OrbitingBody != null && !string.IsNullOrEmpty(pb.OrbitingBody.Id))
                            primaryName = pb.OrbitingBody.Id;
                    }
                    gameLat = OrbitalSimulation.Latitude;
                }
            }
            catch { }

            bool hasWorldInfo = !string.IsNullOrEmpty(worldId) || !string.IsNullOrEmpty(playerBodyId);
            _activePlanetProfile = MsrSatelliteOrbitalMath.ResolvePlanetProfile(
                worldId,
                playerBodyId,
                primaryName,
                isMoonOfPlanet,
                isTidallyLocked,
                isRetrograde,
                gameLat,
                MsrGlobalMarketEngine.WorldMarketSeed);
            _activeRelayCount = MsrSatelliteOrbitalMath.GetActiveRelayCount(_activePlanetProfile.Regime);
            if (hasWorldInfo)
                _hasResolvedPlanetProfile = true;
        }

        public static void EnsureRelaysCurrent()
        {
            EnsurePlanetProfileResolved();
            int seed = MsrGlobalMarketEngine.WorldMarketSeed;
            double calSec = MsrGlobalMarketEngine.WorldCalendarSeconds;
            if (_relaysEvaluatedSeed == seed && Math.Abs(_relaysEvaluatedAtCalendar - calSec) < 0.05)
                return;

            _activeRelayCount = MsrSatelliteOrbitalMath.EvaluateRelays(in _activePlanetProfile, seed, calSec, _relays);
            _relaysEvaluatedSeed = seed;
            _relaysEvaluatedAtCalendar = calSec;
        }

        public static MsrSatelliteRelayState GetRelayState(MsrSatelliteRelayId id)
        {
            EnsureRelaysCurrent();
            int idx = MsrSatelliteOrbitalMath.FindRelayIndexById(_relays, _activeRelayCount, id);
            if (idx >= 0)
                return _relays[idx];
            return default;
        }

        public static int CopyCurrentRelays(MsrSatelliteRelayState[] dst)
        {
            if (dst == null || dst.Length < MsrSatelliteOrbitalMath.MaxRelayCount) return 0;
            EnsureRelaysCurrent();
            for (int i = 0; i < MsrSatelliteOrbitalMath.MaxRelayCount; i++)
                dst[i] = i < _activeRelayCount ? _relays[i] : default;
            return _activeRelayCount;
        }

        public static bool TryGetSiteSummary(long scopeId, out MsrSiteSatelliteSummary summary)
        {
            if (scopeId != 0L && _siteSummaryByScope.TryGetValue(scopeId, out summary))
                return true;
            summary = default;
            return false;
        }

        public static IReadOnlyList<MsrSatelliteDishLiveInfo> GetSiteDishes(long scopeId)
        {
            if (scopeId != 0L && _siteDishesByScope.TryGetValue(scopeId, out var list))
                return list;
            return null;
        }

        /// <summary>
        /// Returns live transmit wattage for a claimed, online Datacenter dish so vanilla
        /// <see cref="SatelliteDish.GetUsedPower"/> draws continuous real power proportional to <c>Setting</c>.
        /// </summary>
        public static bool TryGetClaimedDishTransmitWatts(SatelliteDish dish, out float watts)
        {
            if (dish != null && !dish.IsBeingDestroyed &&
                MsrConfig.SatelliteDishMode != MsrSatelliteDishMode.Off &&
                _claimedDishTransmitWatts.TryGetValue(dish.ReferenceId, out watts) &&
                watts > 0.1f)
            {
                return true;
            }
            watts = 0f;
            return false;
        }

        /// <summary>
        /// Returns true if the datacenter site hosting <paramref name="rackRefId"/> has an active cached
        /// 7-day TLE Orbital Almanac (or satellite dish simulation is Off).
        /// </summary>
        public static bool IsRackAlmanacSynced(long rackRefId)
        {
            if (MsrConfig.SatelliteDishMode == MsrSatelliteDishMode.Off)
                return true;
            if (rackRefId != 0L && _rackToScopeCache.TryGetValue(rackRefId, out long scopeId))
            {
                if (_siteSummaryByScope.TryGetValue(scopeId, out var sum))
                    return sum.IsAlmanacSynced;
                MsrSiteNetworkConfig cfg = MsrHypervisorContext.FindSiteNetworkConfig(scopeId);
                if (cfg != null)
                    return cfg.AlmanacExpiresAtCalendarSec > MsrGlobalMarketEngine.WorldCalendarSeconds;
            }
            return false;
        }

        /// <summary>
        /// IC10 raw ephemeris getters for <see cref="MsrRack12U"/>:
        ///   Public anchors (GEO-ALPHA / Lagrange L1..L5) are always available; IGSO &amp; Walker LEO require TLE sync.
        ///   Horizontal = world compass Azimuth [0..360), Vertical = world Zenith [0..180] (&lt;90 above horizon, &gt;90 below).
        /// </summary>
        public static double GetRackIc10RelayHorizontalDeg(long rackRefId, int signalId)
        {
            EnsureRelaysCurrent();
            int idx = ResolveSignalIdIndex(signalId);
            if (!MsrSatelliteOrbitalMath.IsRelayVisibleToTelemetry(_relays[idx].Id, IsRackAlmanacSynced(rackRefId)))
                return 0.0;
            return Math.Round(_relays[idx].AzimuthDeg, 2);
        }

        public static double GetRackIc10RelayVerticalDeg(long rackRefId, int signalId)
        {
            EnsureRelaysCurrent();
            int idx = ResolveSignalIdIndex(signalId);
            if (!MsrSatelliteOrbitalMath.IsRelayVisibleToTelemetry(_relays[idx].Id, IsRackAlmanacSynced(rackRefId)))
                return 180.0;
            return Math.Round(_relays[idx].ZenithDeg, 2);
        }

        public static double GetRackIc10SiteSignalPct(long rackRefId)
        {
            if (rackRefId != 0L && _rackToScopeCache.TryGetValue(rackRefId, out long scopeId) &&
                _siteSummaryByScope.TryGetValue(scopeId, out var sum))
            {
                return Math.Round(sum.WeightedSignal01 * 100f, 1);
            }
            return 0.0;
        }

        /// <summary>
        /// Read-only Stationeers LogicStack Internal Memory (<c>get r0 dRack addr</c>, size 16 = 128 B):
        ///   Addresses 0..11: Packed orbital relays (1 word per satellite; empty or unsynced IGSO/LEO slots = 0):
        ///     OP_CODE 1 = DeepRelay, 2 = LeoPlaneA, 3 = LeoPlaneB | bits 8-15 LOCKABLE (BOOL_8)
        ///     | bits 16-31 HORIZONTAL_X10 (USHORT_16) | bits 32-47 VERTICAL_X10 (USHORT_16).
        ///   Address 12 (OP_CODE 4 = SiteUplink):
        ///     SIGNAL_PCT (8-15), SKY_RF_PCT (16-23), STORM_ACTIVE (24-31), DISH_GBPS_X10 (32-47).
        ///   Address 13 (OP_CODE 5 = PlanetProfile):
        ///     RELAY_COUNT (8-15), HORIZON_MASK (16-23), MAX_VERTICAL (24-31).
        /// </summary>
        public static double ReadRackIc10StackMemory(long rackRefId, int address)
        {
            if (address < 0 || address >= MsrSatelliteOrbitalMath.OrbitalMemStackSize)
                return 0.0;
            EnsureRelaysCurrent();

            if (address < MsrSatelliteOrbitalMath.MaxRelayCount)
            {
                if (address >= _activeRelayCount) return 0.0;
                MsrSatelliteRelayState r = _relays[address];
                if (!MsrSatelliteOrbitalMath.IsRelayVisibleToTelemetry(r.Id, IsRackAlmanacSynced(rackRefId)))
                    return 0.0;
                return MsrSatelliteOrbitalMath.PackRelayMemoryWord(in r);
            }

            if (address == MsrSatelliteOrbitalMath.OrbitalMemAddrSiteUplink)
            {
                if (rackRefId != 0L && _rackToScopeCache.TryGetValue(rackRefId, out long scopeId) &&
                    _siteSummaryByScope.TryGetValue(scopeId, out var sum))
                {
                    return MsrSatelliteOrbitalMath.PackSiteUplinkMemoryWord(in sum);
                }
                MsrSiteSatelliteSummary emptySum = default;
                return MsrSatelliteOrbitalMath.PackSiteUplinkMemoryWord(in emptySum);
            }

            if (address == MsrSatelliteOrbitalMath.OrbitalMemAddrPlanetProfile)
            {
                return MsrSatelliteOrbitalMath.PackPlanetProfileMemoryWord(in _activePlanetProfile, _activeRelayCount);
            }

            return 0.0;
        }

        private static int ResolveSignalIdIndex(int signalId)
        {
            if (signalId < 1 || signalId > _activeRelayCount)
                return Math.Min(1, Math.Max(0, _activeRelayCount - 1));
            return signalId - 1;
        }

        /// <summary>
        /// Returns true if <paramref name="dishRefId"/> is currently claimed as a Datacenter uplink dish
        /// (not marked Ignored for vanilla NPC trading).
        /// </summary>
        public static bool IsClaimedDatacenterDish(long dishRefId)
        {
            return dishRefId != 0L &&
                   MsrConfig.SatelliteDishMode != MsrSatelliteDishMode.Off &&
                   _claimedDishIds.Contains(dishRefId);
        }

        /// <summary>
        /// Suppresses vanilla's repetitive Start/Finish hydraulic motor chatter on tiny continuous IC10 tracking
        /// nudges (&lt; 5 deg) for claimed Datacenter dishes, while keeping full mechanical slew audio on real sweeps (&gt;= 5 deg).
        /// </summary>
        public static void NotifyDishTargetStep(long dishRefId, bool isHorizontal, float deltaDeg)
        {
            if (!IsClaimedDatacenterDish(dishRefId)) return;
            var set = isHorizontal ? _silentHorizDishes : _silentVertDishes;
            if (deltaDeg >= 5.0f)
                set.Remove(dishRefId);
            else if (deltaDeg > 0.001f)
                set.Add(dishRefId);
        }

        public static bool ShouldSuppressMoveAudio(long dishRefId, bool isHorizontal)
        {
            if (!IsClaimedDatacenterDish(dishRefId)) return false;
            return isHorizontal ? _silentHorizDishes.Contains(dishRefId) : _silentVertDishes.Contains(dishRefId);
        }

        /// <summary>
        /// Begins a fresh simulation tick pass across all network buckets (zero allocations).
        /// </summary>
        public static void BeginTopologyPass()
        {
            EnsureRelaysCurrent();
            _claimedDishTransmitWatts.Clear();
            _claimedDishIds.Clear();
            _rackToScopeCache.Clear();
            _siteDishesByScope.Clear();
            _siteSummaryByScope.Clear();

            float now = Time.time;
            if (_dishCache.Count > 16 && now >= _nextDishCachePruneTime)
            {
                _nextDishCachePruneTime = now + 60.0f;
                _staleDishKeysScratch.Clear();
                foreach (var kv in _dishCache)
                {
                    if (kv.Value == null || Referencable.Find<SatelliteDish>(kv.Key) == null)
                        _staleDishKeysScratch.Add(kv.Key);
                }
                for (int i = 0; i < _staleDishKeysScratch.Count; i++)
                {
                    long deadId = _staleDishKeysScratch[i];
                    _dishCache.Remove(deadId);
                    _silentHorizDishes.Remove(deadId);
                    _silentVertDishes.Remove(deadId);
                }
            }
        }

        /// <summary>
        /// Side-effect-free client-only 0.5 s dish refresh for Multiplayer clients where
        /// <see cref="MsrHypervisorEngine"/> skips host simulation ticks (<c>!GameManager.RunSimulation</c>).
        /// Populates local Polar Sky Radar, Wired Dishes, and host-synced TLE Almanac state cleanly.
        /// </summary>
        public static void UpdateClientSatelliteView(float dt)
        {
            if (GameManager.RunSimulation || !GameManager.IsRunning) return;
            _clientRefreshAccum += Mathf.Clamp(dt, 0f, 0.25f);
            if (_clientRefreshAccum < 0.5f) return;
            _clientRefreshAccum = 0f;

            BeginTopologyPass();
            _clientBucketsByCable.Clear();
            for (int i = 0; i < _clientBucketsScratch.Count; i++)
            {
                _clientBucketsScratch[i].Racks.Clear();
                _clientBucketsScratch[i].RackIds.Clear();
                _clientBucketsScratch[i].ScopeId = 0L;
            }
            int usedBuckets = 0;

            foreach (MsrRack12U rack in MsrRack12U.ActiveRacks)
            {
                if (rack == null || rack.IsBeingDestroyed || rack.IsCursor) continue;
                CableNetwork net = rack.DataCableNetwork;
                MsrNetworkBucket b = null;
                if (net == null || !_clientBucketsByCable.TryGetValue(net, out b))
                {
                    if (usedBuckets < _clientBucketsScratch.Count)
                        b = _clientBucketsScratch[usedBuckets++];
                    else
                    {
                        b = new MsrNetworkBucket();
                        _clientBucketsScratch.Add(b);
                        usedBuckets++;
                    }
                    if (net != null) _clientBucketsByCable[net] = b;
                }
                b.Racks.Add(rack);
                b.RackIds.Add(rack.ReferenceId);
                if (rack.ReferenceId > 0L && (b.ScopeId == 0L || rack.ReferenceId < b.ScopeId))
                    b.ScopeId = rack.ReferenceId;
            }

            for (int bi = 0; bi < usedBuckets; bi++)
            {
                MsrNetworkBucket b = _clientBucketsScratch[bi];
                float w1 = 0f, w2 = 0f, w3 = 0f, w4 = 0f;
                for (int ri = 0; ri < b.Racks.Count; ri++)
                {
                    MsrRack12U rk = b.Racks[ri];
                    if (rk == null || !rk.IsEffectivelyOnline) continue;
                    var units = rk.RailBoard?.Structures;
                    if (units == null) continue;
                    for (int ui = 0; ui < units.Count; ui++)
                    {
                        if (units[ui] is MsrRackUnit netUnit && !netUnit.IsBeingDestroyed &&
                            (netUnit is MsrNetworkChassis || netUnit is MsrWanRouter) &&
                            netUnit.Slots != null)
                        {
                            int maxBays = netUnit is MsrWanRouter ? MsrWanRouter.ModuleBayCount : MsrNetworkChassis.ModuleBayCount;
                            int cnt = Math.Min(netUnit.Slots.Count, maxBays);
                            for (int si = 0; si < cnt; si++)
                            {
                                if (netUnit.Slots[si]?.Get() is MsrComponentItem comp && comp.Kind == MsrComponentKind.WanModule)
                                {
                                    var ws = MsrHardwareSpecs.GetWan(comp.Tier);
                                    if (ws.Tier >= 4) w4 += ws.BandwidthGbps;
                                    else if (ws.Tier == 3) w3 += ws.BandwidthGbps;
                                    else if (ws.Tier == 2) w2 += ws.BandwidthGbps;
                                    else w1 += ws.BandwidthGbps;
                                }
                            }
                        }
                    }
                }
                EvaluateBucketDishes(b, w1, w2, w3, w4);
            }
        }

        public static void EvaluateBucketDishes(MsrNetworkBucket bucket, float rawWanCardGbps, int bestWanCardTier)
        {
            float w1 = bestWanCardTier == 1 ? rawWanCardGbps : 0f;
            float w2 = bestWanCardTier == 2 ? rawWanCardGbps : 0f;
            float w3 = bestWanCardTier == 3 ? rawWanCardGbps : 0f;
            float w4 = bestWanCardTier >= 4 ? rawWanCardGbps : 0f;
            EvaluateBucketDishes(bucket, w1, w2, w3, w4);
        }

        /// <summary>
        /// Scans all vanilla <see cref="SatelliteDish"/> devices wired onto <paramref name="bucket"/>'s Data Cable(s),
        /// evaluates RF signal strength, and updates <c>bucket.WanFabric</c> with exact per-tier WAN ceilings.
        /// </summary>
        public static void EvaluateBucketDishes(
            MsrNetworkBucket bucket,
            float wanCardT1Gbps,
            float wanCardT2Gbps,
            float wanCardT3Gbps,
            float wanCardT4Gbps)
        {
            if (bucket == null) return;
            EnsureRelaysCurrent();

            long scopeId = bucket.ScopeId;
            for (int r = 0; r < bucket.Racks.Count; r++)
            {
                MsrRack12U rk = bucket.Racks[r];
                if (rk != null)
                    _rackToScopeCache[rk.ReferenceId] = scopeId;
            }

            // Collect all unique SatelliteDish structures wired onto this bucket's Data Cable network(s)
            _dishScanScratch.Clear();
            _seenDishIdsScratch.Clear();
            _scannedNetsScratch.Clear();

            for (int r = 0; r < bucket.Racks.Count; r++)
            {
                MsrRack12U rk = bucket.Racks[r];
                CableNetwork dataNet = rk?.DataCable?.CableNetwork;
                if (dataNet == null || !_scannedNetsScratch.Add(dataNet)) continue;

                var devices = dataNet.DataDeviceList;
                if (devices == null) continue;
                for (int d = 0; d < devices.Count; d++)
                {
                    if (devices[d] is SatelliteDish dish && !dish.IsBeingDestroyed && dish.IsStructureCompleted)
                    {
                        if (_seenDishIdsScratch.Add(dish.ReferenceId))
                            _dishScanScratch.Add(dish);
                    }
                }
            }

            // Sort deterministically by DisplayName (then ReferenceId) via insertion sort (zero GC)
            for (int i = 1; i < _dishScanScratch.Count; i++)
            {
                SatelliteDish key = _dishScanScratch[i];
                string keyName = key.DisplayName ?? string.Empty;
                int j = i - 1;
                while (j >= 0)
                {
                    int cmp = string.Compare(_dishScanScratch[j].DisplayName ?? string.Empty, keyName, StringComparison.OrdinalIgnoreCase);
                    if (cmp > 0 || (cmp == 0 && _dishScanScratch[j].ReferenceId > key.ReferenceId))
                    {
                        _dishScanScratch[j + 1] = _dishScanScratch[j];
                        j--;
                    }
                    else
                    {
                        break;
                    }
                }
                _dishScanScratch[j + 1] = key;
            }

            // Sample planet environment propagation & weather storm state
            float envProp = SampleEnvironmentPropagation(bucket, out bool isStorm);
            MsrSiteNetworkConfig siteCfg = scopeId > 0L ? MsrHypervisorContext.FindSiteNetworkConfig(scopeId) : null;

            int dishCount = _dishScanScratch.Count;
            if (_evalScratch.Length < dishCount)
                _evalScratch = new MsrSatelliteDishEval[Math.Max(16, dishCount * 2)];

            List<MsrSatelliteDishLiveInfo> liveList = null;
            if (dishCount > 0)
            {
                liveList = new List<MsrSatelliteDishLiveInfo>(dishCount);
                _siteDishesByScope[scopeId] = liveList;
            }

            float now = Time.time;
            bool anyClaimed = false;

            for (int i = 0; i < dishCount; i++)
            {
                SatelliteDish dish = _dishScanScratch[i];
                MsrSatelliteDishTier tier = ClassifyDishTier(dish);
                bool isIgnored = siteCfg != null && siteCfg.IsSatelliteDishIgnored(dish.ReferenceId);
                bool isOnline = dish.OnOff && dish.Powered && dish.IsStructureCompleted;

                ReadDishWattageRange(dish, tier, out float minW, out float maxW);
                float rawDialW = Math.Max(0f, dish.Setting);
                float settingW = Mathf.Clamp(rawDialW, minW, maxW);

                Vector3 aimDir = GetDishWorldAimDirection(dish);
                MsrSatelliteOrbitalMath.DirectionToSkyAngles(
                    aimDir.x, aimDir.y, aimDir.z,
                    out float worldAimAz, out float worldAimEl, out float worldAimZen);

                float localH = MsrSatelliteOrbitalMath.Wrap360((float)(dish.Horizontal * dish.MaximumHorizontal));
                float localV = Mathf.Clamp((float)(dish.Vertical * dish.MaximumVertical), 0f, 90f);

                if (!_dishCache.TryGetValue(dish.ReferenceId, out var cache))
                {
                    // All 3 vanilla Stationeers dishes tilt toward local -Z at H=0 deg, which IS Stationeers North (0 deg)
                    // when transform.eulerAngles.y == 0 deg — so initial yaw offset equals dish.transform.eulerAngles.y directly!
                    cache = new DishRuntimeCache
                    {
                        CalibratedAzOffsetDeg = MsrSatelliteOrbitalMath.Wrap360(dish.transform.eulerAngles.y),
                        HasCalibratedOffset = false
                    };
                    _dishCache[dish.ReferenceId] = cache;
                }

                // Self-calibrate exact prefab + placement yaw offset whenever tilted > 5 deg from zenith!
                // Snap cleanly to Stationeers' exact 90-degree structure grid when within 3 degrees so IC10 Yaw never flickers 89°/90°.
                if (worldAimZen >= 5.0f && localV >= 5.0f)
                {
                    float rawOff = MsrSatelliteOrbitalMath.Wrap360(worldAimAz - localH);
                    float snapped = MsrSatelliteOrbitalMath.Wrap360(Mathf.Round(rawOff / 90f) * 90f);
                    float snapDiff = Mathf.Abs(Mathf.DeltaAngle(rawOff, snapped));
                    cache.CalibratedAzOffsetDeg = snapDiff <= 3.0f ? snapped : rawOff;
                    cache.HasCalibratedOffset = true;
                }
                else if (!cache.HasCalibratedOffset)
                {
                    float rawOff = MsrSatelliteOrbitalMath.Wrap360(dish.transform.eulerAngles.y);
                    float snapped = MsrSatelliteOrbitalMath.Wrap360(Mathf.Round(rawOff / 90f) * 90f);
                    cache.CalibratedAzOffsetDeg = Mathf.Abs(Mathf.DeltaAngle(rawOff, snapped)) <= 3.0f ? snapped : rawOff;
                }

                // Throttled clear-sky obstruction check (every 2.0 s or if aim shifted > 2 deg)
                bool obstructed = false;
                if (isOnline && !isIgnored)
                {
                    bool needCheck = now >= cache.NextObstructionCheckTime ||
                                     Vector3.Dot(cache.LastCheckAimDir, aimDir) < 0.9993f;
                    if (needCheck)
                    {
                        cache.CachedObstructed = CheckDishObstructed(dish, aimDir);
                        cache.LastCheckAimDir = aimDir;
                        cache.NextObstructionCheckTime = now + 2.0f;
                    }
                    obstructed = cache.CachedObstructed;
                }

                MsrSatelliteDishEval eval = MsrSatelliteOrbitalMath.EvaluateDishRfLink(
                    tier, isOnline, isIgnored, obstructed,
                    aimDir.x, aimDir.y, aimDir.z,
                    settingW, minW, maxW,
                    envProp, _relays, _activeRelayCount,
                    _activePlanetProfile.HorizonMaskDeg,
                    _activePlanetProfile.FullSkyElevDeg,
                    cache.LastLockedRelay);
                cache.LastLockedRelay = eval.LockedRelay;
                _evalScratch[i] = eval;

                float liveTxWatts = 0f;
                if (!isIgnored)
                {
                    anyClaimed = true;
                    _claimedDishIds.Add(dish.ReferenceId);
                    if (isOnline)
                    {
                        // Continuous real power draw when active as a Datacenter uplink (scales with Setting!)
                        liveTxWatts = settingW;
                        _claimedDishTransmitWatts[dish.ReferenceId] = liveTxWatts;
                    }
                }

                MsrSatelliteDishLiveInfo info = cache.LiveInfo;
                info.ReferenceId = dish.ReferenceId;
                info.ScopeId = scopeId;
                info.DisplayName = string.IsNullOrWhiteSpace(dish.DisplayName)
                    ? MsrSatelliteOrbitalMath.GetDishSpecs(tier).Label
                    : dish.DisplayName;
                info.Tier = tier;
                info.IsOnline = isOnline;
                info.IsIgnoredTrading = isIgnored;
                info.IsObstructed = obstructed;
                info.SettingWatts = settingW;
                info.RawDialWatts = rawDialW;
                info.MinWatts = minW;
                info.MaxWatts = maxW;
                info.LiveTransmitWatts = liveTxWatts;
                info.RawLocalHorizontalDeg = localH;
                info.RawLocalVerticalDeg = localV;
                info.WorldAimAzimuthDeg = worldAimAz;
                info.WorldAimElevationDeg = worldAimEl;
                info.WorldAimZenithDeg = worldAimZen;
                info.CalibratedAzOffsetDeg = cache.CalibratedAzOffsetDeg;
                info.HasCalibratedOffset = cache.HasCalibratedOffset;
                int leoStart = MsrSatelliteOrbitalMath.GetLeoStartIndex(_activePlanetProfile.Regime);

                // Pick best primary & secondary deep-space relays for per-dish hover aiming guides
                int primaryDeepIdx = 0;
                int secondaryDeepIdx = Math.Min(1, Math.Max(0, leoStart - 1));
                if (_activePlanetProfile.Regime == MsrOrbitalRegime.MovingLagrangePlanet)
                {
                    float bestEl1 = -999f, bestEl2 = -999f;
                    for (int di = 0; di < leoStart && di < _activeRelayCount; di++)
                    {
                        if (_relays[di].ElevationDeg > bestEl1)
                        {
                            bestEl2 = bestEl1; secondaryDeepIdx = primaryDeepIdx;
                            bestEl1 = _relays[di].ElevationDeg; primaryDeepIdx = di;
                        }
                        else if (_relays[di].ElevationDeg > bestEl2)
                        {
                            bestEl2 = _relays[di].ElevationDeg; secondaryDeepIdx = di;
                        }
                    }
                }

                info.TargetPrimaryDeepLocalH   = MsrSatelliteOrbitalMath.Wrap360(_relays[primaryDeepIdx].AzimuthDeg - cache.CalibratedAzOffsetDeg);
                info.TargetPrimaryDeepLocalV   = _relays[primaryDeepIdx].ZenithDeg;
                info.TargetPrimaryDeepCode     = _relays[primaryDeepIdx].Code;
                info.TargetPrimaryDeepVisible  = _relays[primaryDeepIdx].IsAboveHorizon;
                info.TargetSecondaryDeepLocalH = MsrSatelliteOrbitalMath.Wrap360(_relays[secondaryDeepIdx].AzimuthDeg - cache.CalibratedAzOffsetDeg);
                info.TargetSecondaryDeepLocalV = _relays[secondaryDeepIdx].ZenithDeg;
                info.TargetSecondaryDeepCode   = _relays[secondaryDeepIdx].Code;
                info.TargetSecondaryDeepVisible = _relays[secondaryDeepIdx].IsAboveHorizon;

                // Pick highest-elevation Walker LEO satellite for helpful per-dish hover aiming readout
                int bestLeoIdx = Math.Min(leoStart, Math.Max(0, _activeRelayCount - 1));
                float bestLeoEl = -999f;
                for (int li = leoStart; li < _activeRelayCount; li++)
                {
                    if (_relays[li].ElevationDeg > bestLeoEl)
                    {
                        bestLeoEl = _relays[li].ElevationDeg;
                        bestLeoIdx = li;
                    }
                }
                info.TargetBestLeoLocalH  = MsrSatelliteOrbitalMath.Wrap360(_relays[bestLeoIdx].AzimuthDeg - cache.CalibratedAzOffsetDeg);
                info.TargetBestLeoLocalV  = _relays[bestLeoIdx].ZenithDeg;
                info.TargetBestLeoCode    = _relays[bestLeoIdx].Code;
                info.TargetBestLeoVisible = _relays[bestLeoIdx].IsAboveHorizon;
                info.Eval = eval;
                info.WorldPosition = dish.transform.position;
                liveList.Add(info);
            }

            if (anyClaimed && scopeId > 0L)
                _sitesThatEverHadDish.Add(scopeId);

            bool hasActiveContracts = HasAnyActiveContractsOnBucket(bucket);
            bool everHadDish = scopeId > 0L && _sitesThatEverHadDish.Contains(scopeId);
            MsrSatelliteDishMode mode = MsrConfig.SatelliteDishMode;

            MsrSiteSatelliteSummary summary = MsrSatelliteOrbitalMath.AggregateSiteWanWithDishes(
                mode,
                wanCardT1Gbps,
                wanCardT2Gbps,
                wanCardT3Gbps,
                wanCardT4Gbps,
                hasActiveContracts,
                everHadDish,
                envProp,
                isStorm,
                _evalScratch,
                dishCount);

            // Evaluate per-site Cold-Start TLE Almanac Handshake & 7-Day Cached Ephemeris
            bool anyCarrierLock = false;
            for (int di = 0; di < dishCount; di++)
            {
                MsrSatelliteLinkState st = _evalScratch[di].LinkState;
                if (st == MsrSatelliteLinkState.Locked ||
                    st == MsrSatelliteLinkState.Degraded ||
                    st == MsrSatelliteLinkState.Weak)
                {
                    anyCarrierLock = true;
                    break;
                }
            }

            if (mode == MsrSatelliteDishMode.Off)
            {
                summary.IsAlmanacSynced = true;
                summary.AlmanacRemainingDays = (float)MsrSatelliteOrbitalMath.AlmanacCacheDays;
                summary.AlmanacSyncProgress01 = 1f;
            }
            else if (scopeId > 0L)
            {
                double calNow = MsrGlobalMarketEngine.WorldCalendarSeconds;
                MsrSiteNetworkConfig almanacCfg = siteCfg ?? (GameManager.RunSimulation
                    ? MsrHypervisorContext.GetOrCreateSiteNetworkConfig(scopeId)
                    : null);
                double exp = almanacCfg != null ? almanacCfg.AlmanacExpiresAtCalendarSec : 0.0;
                bool wasSynced = exp > calNow;
                _siteHandshakeSec.TryGetValue(scopeId, out float hsSec);

                if (GameManager.RunSimulation && almanacCfg != null)
                {
                    float dtAlmanac = _siteLastAlmanacCalSec.TryGetValue(scopeId, out double prevCal)
                        ? Mathf.Clamp((float)(calNow - prevCal), 0f, 2.0f)
                        : 0.5f;
                    _siteLastAlmanacCalSec[scopeId] = calNow;

                    MsrSatelliteOrbitalMath.EvaluateAlmanacState(
                        anyCarrierLock,
                        calNow,
                        ref exp,
                        ref hsSec,
                        dtAlmanac,
                        out bool synced,
                        out float remDays,
                        out float syncProg);

                    almanacCfg.AlmanacExpiresAtCalendarSec = exp;
                    _siteHandshakeSec[scopeId] = hsSec;
                    summary.IsAlmanacSynced = synced;
                    summary.AlmanacRemainingDays = remDays;
                    summary.AlmanacSyncProgress01 = syncProg;

                    // Immediately sync MP on Cold-Start -> Synced transition, and throttle routine refreshes (~2 min)
                    _siteLastNetSyncExp.TryGetValue(scopeId, out double lastSyncExp);
                    if ((!wasSynced && synced) || (synced && exp - lastSyncExp >= 120.0))
                    {
                        _siteLastNetSyncExp[scopeId] = exp;
                        MsrHypervisorContext.RequestImmediateNetworkSync();
                    }
                }
                else
                {
                    // Multiplayer client view: mirror authoritative host timestamp cleanly
                    bool synced = exp > calNow;
                    summary.IsAlmanacSynced = synced;
                    summary.AlmanacRemainingDays = synced
                        ? Mathf.Clamp((float)((exp - calNow) / MsrSatelliteOrbitalMath.PlanetDayPeriodSec), 0f, (float)MsrSatelliteOrbitalMath.AlmanacCacheDays)
                        : 0f;
                    summary.AlmanacSyncProgress01 = synced ? 1f : (anyCarrierLock ? 0.5f : 0f);
                }
            }

            _siteSummaryByScope[scopeId] = summary;

            bool linkUp = summary.EffectiveWanBandwidthGbps > 0.01f;
            float rawWanCardGbps = summary.TieredWan.TotalCardGbps;
            bucket.WanFabric = new MsrWanFabricState
            {
                RawBandwidthGbps = rawWanCardGbps,
                EffectiveBandwidthGbps = summary.EffectiveWanBandwidthGbps,
                BestTier = summary.EffectiveWanTier,
                LatencyMs = summary.EffectiveWanLatencyMs,
                RfJitterMs = summary.AverageRfJitterMs,
                DishBandwidthCapGbps = summary.TotalEffectiveDishGbps,
                SignalQuality01 = mode == MsrSatelliteDishMode.Off
                    ? (linkUp ? 1f : 0f)
                    : (summary.IsLegacyNoDishGrace ? 1f : summary.WeightedSignal01),
                IsLinkUp = linkUp,
                IsLegacyNoDishGrace = summary.IsLegacyNoDishGrace,
                TieredWan = summary.TieredWan,
                StatusNote = summary.StatusNote
            };
            bucket.Fabric.TieredWan = summary.TieredWan;
        }

        private static bool HasAnyActiveContractsOnBucket(MsrNetworkBucket bucket)
        {
            var contracts = MsrHypervisorContext.ActiveContracts;
            for (int i = 0; i < contracts.Count; i++)
            {
                MsrActiveContract c = contracts[i];
                if (c == null) continue;
                if (c.AnchorRackRefId != 0L && bucket.RackIds.Contains(c.AnchorRackRefId))
                    return true;
                if (!string.IsNullOrEmpty(c.GroupName) && bucket.AllGroupNames.Contains(c.GroupName))
                    return true;
            }
            return false;
        }

        private static MsrSatelliteDishTier ClassifyDishTier(SatelliteDish dish)
        {
            if (dish == null) return MsrSatelliteDishTier.None;
            if (dish is LargeSatelliteDish) return MsrSatelliteDishTier.Large;
            if (dish is MediumSatelliteDish) return MsrSatelliteDishTier.Medium;
            string pName = dish.PrefabName ?? string.Empty;
            if (pName.IndexOf("Large", StringComparison.OrdinalIgnoreCase) >= 0) return MsrSatelliteDishTier.Large;
            if (pName.IndexOf("Medium", StringComparison.OrdinalIgnoreCase) >= 0) return MsrSatelliteDishTier.Medium;
            return MsrSatelliteDishTier.Small;
        }

        private static void ReadDishWattageRange(SatelliteDish dish, MsrSatelliteDishTier tier, out float minW, out float maxW)
        {
            // Realistic continuous Datacenter RF ceilings (Small 50..200 W, Medium 500..1500 W, Large 2000..4000 W)
            // instead of vanilla's 7.5 kW / 50 kW short trader-interrogation burst dials!
            MsrSatelliteDishSpecs specs = MsrSatelliteOrbitalMath.GetDishSpecs(tier);
            minW = specs.MinDatacenterWatts;
            maxW = specs.MaxDatacenterWatts;
            try
            {
                if (FiMinWattage != null)
                {
                    object v = FiMinWattage.GetValue(dish);
                    if (v is int mi && mi > 0 && mi < maxW) minW = mi;
                }
            }
            catch { }
        }

        private static Vector3 GetDishWorldAimDirection(SatelliteDish dish)
        {
            if (dish == null) return Vector3.up;

            Vector3 boneDir = dish.DishTransform != null ? dish.DishTransform.up : dish.DishForward;
            if (boneDir.sqrMagnitude < 0.0001f) boneDir = Vector3.up;
            else boneDir.Normalize();

            // Exact analytical aim direction from the dish's true Horizontal/Vertical logic angles and transform:
            // Vanilla MediumSatelliteDish uses a Unity Animator blend tree that nlerps its Dish bone across 175 deg
            // (-105 deg -> +70 deg), distorting DishTransform.up by up to ~6 deg vertically!
            // All 3 vanilla prefabs tilt from +up toward -forward (local -Z) at H=0 and rotate CW around +Y.
            float localH = MsrSatelliteOrbitalMath.Wrap360((float)(dish.Horizontal * dish.MaximumHorizontal));
            float localV = Mathf.Clamp((float)(dish.Vertical * dish.MaximumVertical), 0f, 90f);
            float hRad = localH * Mathf.Deg2Rad;
            float vRad = localV * Mathf.Deg2Rad;
            float sinV = Mathf.Sin(vRad);
            Vector3 localAim = new Vector3(-sinV * Mathf.Sin(hRad), Mathf.Cos(vRad), -sinV * Mathf.Cos(hRad));
            Vector3 exactDir = dish.transform.TransformDirection(localAim);
            if (exactDir.sqrMagnitude > 0.0001f)
            {
                exactDir.Normalize();
                // Cross-check against boneDir (dot > 0.96 => within ~16 deg, absorbing the ~6 deg Animator nlerp
                // error cleanly while still falling back to boneDir for any non-standard modded dish prefab)
                if (Vector3.Dot(exactDir, boneDir) > 0.96f)
                    return exactDir;
            }
            return boneDir;
        }

        private static bool CheckDishObstructed(SatelliteDish dish, Vector3 aimDir)
        {
            if (dish == null) return true;
            // Inside an enclosed Stationeers Room? Always obstructed!
            try
            {
                if (dish.WorldGrid != WorldGrid.INVALID)
                {
                    if (RoomController.World != null && RoomController.World.GetRoom(dish.WorldGrid) != null)
                        return true;
                    if (Cell.IsInCrewModule(dish.WorldGrid, out _))
                        return true;
                }
            }
            catch { }

            // Clear-sky raycast along the dish beam (starts 3.2 m past the dish center to clear its own colliders)
            Vector3 origin = (dish.DishTransform != null ? dish.DishTransform.position : dish.transform.position) + aimDir * 3.2f;
            if (Physics.Raycast(origin, aimDir, out RaycastHit hit, 120f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            {
                Transform ht = hit.transform;
                if (ht != null && ht != dish.transform && !ht.IsChildOf(dish.transform))
                    return true;
            }
            return false;
        }

        private static float SampleEnvironmentPropagation(MsrNetworkBucket bucket, out bool isStorm)
        {
            isStorm = false;
            float stormSolar = 1f;
            try
            {
                if (WeatherManager.IsWeatherEventRunning && WeatherManager.CurrentWeatherEvent != null)
                {
                    isStorm = true;
                    stormSolar = (float)WeatherManager.CurrentWeatherEvent.SolarRatio;
                }
            }
            catch { }

            float now = Time.time;
            if (now >= _nextAmbientSampleTime)
            {
                _nextAmbientSampleTime = now + 10.0f;
                _cachedAmbientPressureKpa = 0f;
                try
                {
                    AtmosphericsController ctrl = AtmosphericsController.World;
                    if (ctrl != null)
                    {
                        WorldGrid skyGrid = new WorldGrid(0, 200, 0);
                        Atmosphere glob = MsrAtmosCompat.SampleGlobalAtmosphere(ctrl, skyGrid, allowCrewModules: false);
                        if (glob != null)
                            _cachedAmbientPressureKpa = glob.PressureGassesAndLiquids.ToFloat();
                    }
                }
                catch { }
            }

            return MsrSatelliteOrbitalMath.EvaluateEnvironmentPropagation(_cachedAmbientPressureKpa, isStorm, stormSolar);
        }

        // =====================================================================
        // NIGHT-SKY ORBITAL RELAY BEACONS (CRISP PINPOINT, SMOOTH PRE-CULL)
        // =====================================================================
        private static bool _preCullRegistered;

        private sealed class MsrSkyBeaconLifecycle : MonoBehaviour
        {
            private void OnDestroy()
            {
                UnregisterPreCull();
            }
        }

        private static void RegisterPreCull()
        {
            if (_preCullRegistered) return;
            Camera.onPreCull += OnCameraPreCull;
            _preCullRegistered = true;
        }

        private static void UnregisterPreCull()
        {
            if (!_preCullRegistered) return;
            Camera.onPreCull -= OnCameraPreCull;
            _preCullRegistered = false;
        }

        public static void UpdateSkyBeaconsFrame()
        {
            if (GameManager.IsBatchMode) return;
            if (!GameManager.IsRunning || MsrConfig.SatelliteDishMode == MsrSatelliteDishMode.Off)
            {
                SetBeaconsVisible(false);
                return;
            }
            if (_skyRoot == null)
                EnsureSkyBeaconsCreated();
        }

        private static double ComputeContinuousVisualCalendarSec()
        {
            int frame = Time.frameCount;
            if (frame == _lastVisualClockFrame)
                return _cachedVisualCalSec;
            _lastVisualClockFrame = frame;

            // Exact frame-continuous orbital clock:
            // On host/singleplayer, WorldCalendarSeconds + TickAccumulator is C0-continuous across every 0.5 s sim tick
            // (zero 2 Hz stepping and zero overshoot snapback). On multiplayer clients, smoothly extrapolate sub-tick delta.
            double calSec = MsrGlobalMarketEngine.WorldCalendarSeconds;
            if (GameManager.RunSimulation)
            {
                _lastObservedCalendar = calSec;
                _subTickVisualSec = 0.0;
                _cachedVisualCalSec = calSec + (double)Mathf.Clamp(MsrHypervisorContext.TickAccumulator, 0f, 1.0f);
                return _cachedVisualCalSec;
            }

            if (Math.Abs(calSec - _lastObservedCalendar) > 0.0001)
            {
                _lastObservedCalendar = calSec;
                _subTickVisualSec = 0.0;
            }
            else if (Time.timeScale > 0.001f)
            {
                _subTickVisualSec = Math.Min(1.5, _subTickVisualSec + (double)Time.deltaTime);
            }
            _cachedVisualCalSec = calSec + _subTickVisualSec;
            return _cachedVisualCalSec;
        }

        /// <summary>
        /// Evaluates all orbital relays at the exact continuous visual clock used by the 3D night-sky star glints,
        /// so Stationeers' Celestial Scanner (<c>SPUCelestialScanner</c>) AR reticles align dead-center with zero jitter.
        /// </summary>
        internal static int EvaluateVisualRelaysForScanner(
            MsrSatelliteRelayState[] dst,
            out MsrPlanetOrbitalProfile profile,
            out double visualCalSec,
            out int worldSeed)
        {
            EnsurePlanetProfileResolved();
            profile = _activePlanetProfile;
            worldSeed = MsrGlobalMarketEngine.WorldMarketSeed;
            visualCalSec = ComputeContinuousVisualCalendarSec();
            if (dst == null || dst.Length < MsrSatelliteOrbitalMath.MaxRelayCount)
                return 0;
            return MsrSatelliteOrbitalMath.EvaluateRelays(in _activePlanetProfile, worldSeed, visualCalSec, dst);
        }

        private static void OnCameraPreCull(Camera cam)
        {
            Camera mainCam = CameraController.CurrentCamera;
            if (cam == null || mainCam == null || cam != mainCam)
                return;
            UpdateBeaconsForCamera(cam);
        }

        private static void UpdateBeaconsForCamera(Camera cam)
        {
            if (GameManager.IsBatchMode) return;
            if (!GameManager.IsRunning || MsrConfig.SatelliteDishMode == MsrSatelliteDishMode.Off)
            {
                SetBeaconsVisible(false);
                return;
            }
            if (cam == null || _skyRoot == null)
                return;

            double visualCalSec = ComputeContinuousVisualCalendarSec();
            EnsurePlanetProfileResolved();
            int seed = MsrGlobalMarketEngine.WorldMarketSeed;
            int visualCount = MsrSatelliteOrbitalMath.EvaluateRelays(in _activePlanetProfile, seed, visualCalSec, _visualRelays);

            Vector3 camPos = cam.transform.position;
            Quaternion camRot = cam.transform.rotation;
            float dist = Mathf.Clamp(cam.farClipPlane * 0.65f, 180f, 650f);

            // Compute atmospheric daylight fade (vacuum worlds stay 100% crisp; Mars/Venus fade gently at midday)
            float daylightVis = 1.0f;
            try
            {
                float atmoFog = Mathf.Clamp01(AtmosphericScattering.FogIntensity);
                bool hasAtmo = _cachedAmbientPressureKpa > 1.0f || atmoFog > 0.02f;
                if (hasAtmo && OrbitalSimulation.IsValid)
                {
                    float sunY = OrbitalSimulation.WorldSunVector.y; // > 0 daytime, < 0 night
                    float dayBlend = Mathf.InverseLerp(-0.08f, 0.30f, sunY);
                    daylightVis = Mathf.Lerp(1.0f, 0.18f, dayBlend);
                }
            }
            catch { }

            for (int i = 0; i < MsrSatelliteOrbitalMath.MaxRelayCount; i++)
            {
                GameObject go = _beaconObjects[i];
                Material mat = _beaconMaterials[i];
                if (go == null || mat == null) continue;

                if (i >= visualCount)
                {
                    if (go.activeSelf) go.SetActive(false);
                    continue;
                }

                MsrSatelliteRelayState r = _visualRelays[i];
                if (r.ElevationDeg < 1.0f)
                {
                    if (go.activeSelf) go.SetActive(false);
                    continue;
                }

                Vector3 dir = new Vector3(r.DirX, r.DirY, r.DirZ).normalized;
                if (!go.activeSelf) go.SetActive(true);
                Transform tr = go.transform;
                tr.position = camPos + dir * dist;
                tr.rotation = camRot;

                // Smooth horizon extinction so satellites emerge & dip realistically along the horizon
                float horizonVis = Mathf.InverseLerp(1.0f, 7.0f, r.ElevationDeg);

                // Pure hard-sci-fi steady reflected sunlight (zero artificial pulsing or neon color-coding):
                //   Fixed GEO / Moon Lagrange stand still as stars drift past; moving Lagrange/IGSO creep slowly;
                //   Tilted Walker LEO passes glide diagonally across the stars like the real ISS!
                Color baseCol;
                float angSize;
                if (r.IsLowOrbit)
                {
                    baseCol = new Color(1.00f, 0.97f, 0.90f, 1f); // Slightly brighter warm sunlit-white LEO pass
                    angSize = dist * 0.0094f;
                }
                else if (r.IsMoving)
                {
                    baseCol = new Color(0.96f, 0.98f, 1.00f, 1f); // Steady crisp sunlit-white IGSO / moving Lagrange star
                    angSize = dist * 0.0084f;
                }
                else
                {
                    baseCol = new Color(0.95f, 0.97f, 1.00f, 1f); // Steady crisp sunlit-white fixed GEO / Moon Lagrange star
                    angSize = dist * 0.0080f;
                }

                tr.localScale = new Vector3(angSize, angSize, 1f);

                float alpha = Mathf.Clamp01(daylightVis * horizonVis);
                if (Mathf.Abs(alpha - _beaconLastAlpha[i]) > 0.002f)
                {
                    _beaconLastAlpha[i] = alpha;
                    Color finalCol = new Color(baseCol.r * 1.05f * alpha, baseCol.g * 1.05f * alpha, baseCol.b * 1.05f * alpha, alpha);
                    if (_beaconHasTint[i]) mat.SetColor(_propTintColor, finalCol);
                    if (_beaconHasColor[i]) mat.SetColor(_propColor, finalCol);
                    if (_beaconHasEmission[i]) mat.SetColor(_propEmissionColor, finalCol);
                }
            }
        }

        private static void SetBeaconsVisible(bool visible)
        {
            for (int i = 0; i < _beaconObjects.Length; i++)
            {
                if (_beaconObjects[i] != null && _beaconObjects[i].activeSelf != visible)
                    _beaconObjects[i].SetActive(visible);
            }
        }

        private static void EnsureSkyBeaconsCreated()
        {
            if (_skyRoot != null)
            {
                RegisterPreCull();
                return;
            }

            if (!_shaderPropsInitialized)
            {
                _propTintColor = Shader.PropertyToID("_TintColor");
                _propColor = Shader.PropertyToID("_Color");
                _propEmissionColor = Shader.PropertyToID("_EmissionColor");
                _shaderPropsInitialized = true;
            }

            _skyRoot = new GameObject("MSR_OrbitalRelayBeacons");
            UnityEngine.Object.DontDestroyOnLoad(_skyRoot);
            _skyRoot.AddComponent<MsrSkyBeaconLifecycle>();
            RegisterPreCull();

            if (_beaconQuadMesh == null)
            {
                _beaconQuadMesh = new Mesh { name = "MSR_BeaconQuad" };
                _beaconQuadMesh.vertices = new[]
                {
                    new Vector3(-0.5f, -0.5f, 0f),
                    new Vector3( 0.5f, -0.5f, 0f),
                    new Vector3( 0.5f,  0.5f, 0f),
                    new Vector3(-0.5f,  0.5f, 0f)
                };
                _beaconQuadMesh.uv = new[]
                {
                    new Vector2(0f, 0f),
                    new Vector2(1f, 0f),
                    new Vector2(1f, 1f),
                    new Vector2(0f, 1f)
                };
                // Double-sided quad so fallback single-sided shaders can never backface-cull beacons
                _beaconQuadMesh.triangles = new[] { 0, 2, 1, 0, 3, 2, 0, 1, 2, 0, 2, 3 };
                _beaconQuadMesh.RecalculateNormals();
            }

            if (_beaconGlowTex == null)
                _beaconGlowTex = BuildStarGlintTexture(64);

            Shader shader = Shader.Find("Legacy Shaders/Particles/Additive")
                         ?? Shader.Find("Particles/Standard Unlit")
                         ?? Shader.Find("Sprites/Default")
                         ?? Shader.Find("Standard");

            for (int i = 0; i < MsrSatelliteOrbitalMath.MaxRelayCount; i++)
            {
                var go = new GameObject($"MSR_RelayBeacon_{i}");
                go.transform.SetParent(_skyRoot.transform, false);
                var mf = go.AddComponent<MeshFilter>();
                mf.sharedMesh = _beaconQuadMesh;
                var mr = go.AddComponent<MeshRenderer>();
                mr.shadowCastingMode = ShadowCastingMode.Off;
                mr.receiveShadows = false;
                mr.lightProbeUsage = LightProbeUsage.Off;
                mr.reflectionProbeUsage = ReflectionProbeUsage.Off;

                var mat = new Material(shader) { name = $"MSR_RelayBeaconMat_{i}" };
                mat.mainTexture = _beaconGlowTex;
                if (shader != null && shader.name == "Standard")
                {
                    mat.SetFloat("_Mode", 3f);
                    mat.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
                    mat.SetInt("_DstBlend", (int)BlendMode.One);
                    mat.SetInt("_ZWrite", 0);
                    mat.EnableKeyword("_ALPHABLEND_ON");
                    mat.EnableKeyword("_EMISSION");
                    mat.renderQueue = 3000;
                }
                mr.sharedMaterial = mat;

                _beaconObjects[i] = go;
                _beaconRenderers[i] = mr;
                _beaconMaterials[i] = mat;
                _beaconHasTint[i] = mat.HasProperty(_propTintColor);
                _beaconHasColor[i] = mat.HasProperty(_propColor);
                _beaconHasEmission[i] = mat.HasProperty(_propEmissionColor);
                _beaconLastAlpha[i] = -1f;
            }
        }

        private static Texture2D BuildStarGlintTexture(int size)
        {
            // Mipmapped + Trilinear so sub-pixel motion across the sky glides smoothly with zero texel aliasing
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, true)
            {
                name = "MSR_StarGlintTex",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Trilinear
            };
            float half = (size - 1) * 0.5f;
            var pixels = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                float dy = (y - half) / half;
                for (int x = 0; x < size; x++)
                {
                    float dx = (x - half) / half;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    // Nyquist-safe pinpoint core (~2.1..2.6 px on screen) + tight halo + delicate 4-point star glint
                    float core = Mathf.Exp(-r * r * 38f);
                    float halo = Mathf.Exp(-r * r * 9f) * 0.14f;
                    float spikeH = Mathf.Exp(-Mathf.Abs(dy) * 20f) * Mathf.Exp(-Mathf.Abs(dx) * 5.0f) * 0.22f;
                    float spikeV = Mathf.Exp(-Mathf.Abs(dx) * 20f) * Mathf.Exp(-Mathf.Abs(dy) * 5.0f) * 0.22f;
                    float edgeFade = Mathf.Clamp01(1f - Mathf.InverseLerp(0.72f, 1.0f, r));
                    float v = Mathf.Clamp01((core + halo + spikeH + spikeV) * edgeFade);
                    pixels[y * size + x] = new Color(1f, 1f, 1f, v);
                }
            }
            tex.SetPixels(pixels);
            tex.Apply(true, true);
            return tex;
        }

        private static void DestroySkyBeacons()
        {
            UnregisterPreCull();
            for (int i = 0; i < _beaconMaterials.Length; i++)
            {
                if (_beaconMaterials[i] != null) UnityEngine.Object.Destroy(_beaconMaterials[i]);
                _beaconMaterials[i] = null;
                _beaconRenderers[i] = null;
                _beaconObjects[i] = null;
            }
            if (_skyRoot != null)
            {
                UnityEngine.Object.Destroy(_skyRoot);
                _skyRoot = null;
            }
        }
    }
}
