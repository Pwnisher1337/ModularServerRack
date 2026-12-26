using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Inventory;
using Assets.Scripts.Objects;
using Assets.Scripts.Sound;
using ProcMeshKit;
using UnityEngine;
using UnityEngine.Audio;
using Debug = UnityEngine.Debug;

namespace ModularServerRack
{
    /// <summary>
    /// Two-layer spatial audio system for 12U Server Racks powered by procedural DSP (<see cref="RackAudioSynth"/>).
    ///
    /// Voice budget: Stationeers ships Unity with only 32 REAL voices shared by the whole game. Every looping
    /// source we keep alive competes with footsteps, machines, suit sounds etc. Previously up to 28 sources at a
    /// low priority were alive, so Unity virtualized (silenced) rack voices whenever the game got busy, which was
    /// the main audible "cut out / cut in". This system keeps at most ~10-12 sources audible and gives them a
    /// sensible priority.
    ///
    ///   1. Local Cluster Voices: online racks are grouped per 2 m Stationeers large-grid cell (FloorToInt
    ///      aligned with [2k, 2k+2) room cells and isolated by roomId, so a cell never spans a wall). Each cluster
    ///      is ONE voice whose loudness is the incoherent sum of its racks, so a dense island, racks spaced by one
    ///      or two, or two parallel islands all map to a small, *geometrically stable* set of voices. Selection is
    ///      purely distance-based (load changes never swap voices), with swap hysteresis, a minimum hold time, and
    ///      no voice stealing: a voice only ever stops after fading to silence.
    ///   2. Room Bed: aggregates EVERY online rack in the listener's room (no distance limit) into a warm,
    ///      3D-directional low-mid foundation aimed toward the room's rack bulk, while crisp high-frequency fan
    ///      localization stays on the local 3D rack cluster voices. Racks in adjacent rooms bleed through muffled.
    ///
    /// Room membership is compared by <c>Room.RoomId</c> with debouncing (not object reference), and listener
    /// pressure is held across failed samples, so doorways and room rebuilds never cause mute/muffle flicker.
    /// </summary>
    public static class MsrRackAudioSystem
    {
        // --- Voice budget -----------------------------------------------------------------------------------
        private const int MaxClusterVoices = 5;  // Foreground audible local clusters (2 sources each)
        private const int PoolSize = 8;          // 5 active + 3 fast-releasing slots; 1-to-1 permanent unique variants
        private const int ClipVariantCount = PoolSize;
        private const int PriorityRoomBed = 80;  // Unity: 0 = most important, 128 = default, 256 = least
        private const int PriorityVoiceNear = 96;
        private const int PriorityVoiceFar = 112;
        private const int PriorityDetailOneShot = 122;
        private const int PriorityReleasing = 150;
        private const int PriorityOneShot = 100;

        // --- Geometry -----------------------------------------------------------------------------------------
        private const float ClusterCellSize = 2.0f;
        private const float MaxHearDistance = 18.0f;
        private const float ClusterGatherDistance = MaxHearDistance + 2.0f;
        private const float ClusterGatherDistSq = ClusterGatherDistance * ClusterGatherDistance;
        private const float ThroughWallMaxDistance = 9.0f;
        private const float ThroughWallMaxDistSq = ThroughWallMaxDistance * ThroughWallMaxDistance;
        private const float BedRolloffMaxDistance = 28.0f;
        private const float OtherRoomScorePenalty = 4.0f;
        private const float SwapMarginMeters = 0.45f;
        private const float MinVoiceHoldSec = 0.35f;
        private const float BedMaxAnchorDistance = 10.0f;
        private const float MasterVolumeScale = 0.70f; // -30% baseline output level calibration
        private const float PowerOnMaxHearDistSq = 18f * 18f;
        private const float LocateMaxHearDistance = 26f;
        private const float LocateMaxHearDistSq = LocateMaxHearDistance * LocateMaxHearDistance;
        private const float DetailOneShotMaxDistance = 12.0f;

        // --- Timing / thresholds ------------------------------------------------------------------------------
        private const float OcclusionPollIntervalSec = 0.25f;
        private const float RackInfoRefreshSec = 1.0f;
        private const float RoomRebuildHoldSec = 0.40f;
        private const float StartPlayVolume = 0.0015f;  // ~-56 dB: (re)starting below this is inaudible
        private const float SilentVolume = 0.0004f;
        private const float StopAfterSilentSec = 1.5f;
        private const float LocalLoudnessCeiling = 0.255f; // -15% high-load headroom ceiling

        public enum AudioDebugOcclusion : byte
        {
            None = 0,
            RackShadow = 1,
            SameRoomPillar = 2,
            DifferentRoom = 3
        }

        public struct AudioDebugRackPoint
        {
            public Vector3 Pos;
            public long ClusterKey;
            public float Drive;
            public bool SameRoom;
        }

        public struct AudioDebugClusterInfo
        {
            public long Key;
            public Vector3 Center;
            public float Extent;
            public float Dist;
            public float Drive;
            public float Score;
            public int Count;
            public bool SameRoom;
            public bool Selected;
        }

        public struct AudioDebugVoiceInfo
        {
            public int Slot;
            public long ClusterKey;
            public bool Releasing;
            public float HoldTimer;
            public Vector3 Pos;
            public float Dist;
            public float BaseVol;
            public float LoadVol;
            public float BasePitch;
            public float LoadPitch;
            public float Spread;
            public float Cutoff;
            public float OccGain;
            public float PressGain;
            public AudioDebugOcclusion Occlusion;
            public AudioDebugOcclusion PendingOcclusion;
            public int PendingOcclusionHits;
            public int Variant;
            public int Priority;
            public int RackCount;
            public float ClusterDrive;
            public bool SameRoom;
            public bool BasePlaying;
            public bool LoadPlaying;
            public bool BaseVirtual;
            public bool LoadVirtual;
            public float BaseTime;
            public float LoadTime;
        }

        public struct AudioDebugBedInfo
        {
            public bool HasPos;
            public Vector3 Pos;
            public float Dist;
            public float BaseVol;
            public float LoadVol;
            public float BasePitch;
            public float LoadPitch;
            public float Cutoff;
            public float Spread;
            public bool BasePlaying;
            public bool LoadPlaying;
            public bool BaseVirtual;
            public bool LoadVirtual;
            public int SameRoomCount;
            public int AdjRoomCount;
            public float SameRoomNearest;
            public float SameRoomMeanDrive;
            public float SameRoomPeakDrive;
        }

        public sealed class AudioDebugSnapshot
        {
            public bool Initialized;
            public bool IsRunning;
            public float MasterVol;
            public float LocalGain;
            public float MaxHearDistance;
            public float BedMaxAnchorDistance;
            public float HeldPressureKpa;
            public Vector3 ListenerPos;
            public bool HasRoomCheck;
            public long ListenerRoomId;
            public long PendingRoomId;
            public float PendingRoomTimer;
            public float ListenerRoomDebounceSec;
            public int NumRealVoices;
            public int PlayingSources;
            public int VirtualSources;
            public string LastCueName;
            public Vector3 LastCuePos;
            public float LastCueAge;
            public AudioDebugBedInfo Bed;
            public readonly AudioDebugVoiceInfo[] Voices = new AudioDebugVoiceInfo[PoolSize];
            public readonly List<AudioDebugClusterInfo> Clusters = new List<AudioDebugClusterInfo>(64);
            public readonly List<AudioDebugRackPoint> Racks = new List<AudioDebugRackPoint>(128);
        }

        private static readonly List<AudioDebugRackPoint> DebugRackScratch = new List<AudioDebugRackPoint>(128);
        private static Vector3 _lastListenerPos;
        private static bool _lastHasRoomCheck;
        private static float _lastMasterVol;
        private static RoomAccumulator _lastSameRoomAcc;
        private static RoomAccumulator _lastAdjRoomAcc;

        private enum OcclusionKind : byte
        {
            None = 0,
            RackShadow = 1,
            SameRoomPillar = 2,
            DifferentRoom = 3
        }

        private sealed class VoiceRig
        {
            public GameObject Root;
            public AudioSource BaseSrc;
            public AudioSource LoadSrc;
            public AudioLowPassFilter BaseLowPass;
            public AudioLowPassFilter LoadLowPass;

            public long ClusterKey;
            public int AssignedVariant = -1;
            public bool Releasing;
            public float HoldTimer;
            public Vector3 Pos;

            public float BaseVol;
            public float LoadVol;
            public float BasePitch = 1f;
            public float LoadPitch = 1f;
            public float Cutoff = 18000f;
            public float OccGain = 1f;
            public float PressGain = 1f;
            public float Spread = 15f;
            public float BaseSilentTime;
            public float LoadSilentTime;

            public OcclusionKind Occlusion;
            public OcclusionKind PendingOcclusion;
            public int PendingOcclusionHits;
            public float NextOcclusionCheck;
        }

        private sealed class RoomBedRig
        {
            public GameObject Root;
            public AudioSource BaseSrc;
            public AudioSource LoadSrc;
            public AudioLowPassFilter BaseLowPass;
            public AudioLowPassFilter LoadLowPass;

            public Vector3 Pos;
            public Vector3 RawCentroid;
            public bool HasPos;
            public float BaseVol;
            public float LoadVol;
            public float BasePitch = 1f;
            public float LoadPitch = 1f;
            public float Cutoff = 18000f;
            public float Spread = 35f;
            public float BaseSilentTime;
            public float LoadSilentTime;
        }

        /// <summary>Slow-changing per-rack data, refreshed ~1 Hz (staggered) instead of every frame.</summary>
        private sealed class RackInfo
        {
            public long RoomId;
            public float NullRoomHoldTimer;
            public int ComputeCount;
            public int StorageCount;
            public int NetCount;
            public int CachedStructCount = -1;
            public float NextRefresh;
            public float LastSeen;
        }

        private sealed class Cluster
        {
            public long Key;
            public long RoomId;
            public bool SameRoom;
            public int Count;
            public Vector3 PosSum;
            public Vector3 Min;
            public Vector3 Max;
            public float BaseSq;
            public float LoadSq;
            public float DriveWeighted;
            public float Weight;
            public float ComputeWeighted;
            public float PressureMax;
            public MsrRack12U RepRack;

            // Finalized
            public Vector3 Center;
            public float Extent;
            public float Dist;
            public float Score;
            public float BaseAmp;
            public float LoadAmp;
            public float Drive;
            public float ComputeBias;
        }

        private struct RoomAccumulator
        {
            public int Count;
            public float Weight;
            public float DriveWeighted;
            public float PeakDrive;
            public float PeakTemp;
            public float PressureMax;
            public float Nearest;
            public Vector3 CentroidSum;

            public void Reset(float nearest)
            {
                this = default;
                Nearest = nearest;
            }

            public void Add(Vector3 center, float dist, float weight, float drive, float temp, float pressure)
            {
                Count++;
                Weight += weight;
                DriveWeighted += drive * weight;
                CentroidSum += center * weight;
                if (drive > PeakDrive) PeakDrive = drive;
                if (temp > PeakTemp) PeakTemp = temp;
                if (pressure > PressureMax) PressureMax = pressure;
                if (dist < Nearest) Nearest = dist;
            }
        }

        private struct DetailCueCandidate
        {
            public MsrRack12U Rack;
            public Vector3 Center;
            public float Dist;
            public float Drive;
            public float AtmosGain;
            public int Compute;
            public bool ThermalWarn;
        }

        private sealed class SynthPcmBundle
        {
            public int SampleRate;
            public long SynthElapsedMs;
            public float[][] BaseHum;
            public float[][] LoadAirflow;
            public float[] RoomAmbience;
            public float[] RoomLoadAirflow;
            public float[][] PowerOn;
            public float[] LocatePing;
            public float[][] FanStep;
            public float[][] ChassisTick;
            public float[] ThermalChirp;
        }

        private static readonly object PrewarmLock = new object();
        private static Task<SynthPcmBundle> _prewarmTask;

        private static bool _initialized;
        private static GameObject _audioRoot;
        private static readonly AudioClip[] ClipsBaseHum = new AudioClip[ClipVariantCount];
        private static readonly AudioClip[] ClipsLoadAirflow = new AudioClip[ClipVariantCount];
        private static readonly AudioClip[] ClipsFanStep = new AudioClip[2];
        private static readonly AudioClip[] ClipsChassisTick = new AudioClip[2];
        private static AudioClip _clipRoomAmbience;
        private static AudioClip _clipRoomLoadAirflow;
        private static readonly AudioClip[] ClipsPowerOn = new AudioClip[2];
        private static AudioClip _clipLocatePing;
        private static AudioClip _clipThermalChirp;
        private static AudioMixerGroup _cachedMixerGroup;
        private static float _mixerRetryTimer;
        private static AnimationCurve _voiceRolloff;
        private static AnimationCurve _localReverbMixCurve;

        private static readonly VoiceRig[] Voices = new VoiceRig[PoolSize];
        private static RoomBedRig _roomBed;
        private static AudioSource _oneShotSrc;
        private static AudioLowPassFilter _oneShotLowPass;
        private static AudioSource _locateSrc;
        private static AudioLowPassFilter _locateLowPass;
        private static AudioSource _detailOneShotSrc;
        private static AudioLowPassFilter _detailOneShotLowPass;

        private static readonly Dictionary<long, RackInfo> RackInfos = new Dictionary<long, RackInfo>(128);
        private static readonly List<long> RackInfoPurgeScratch = new List<long>(16);
        private static readonly Dictionary<long, Cluster> Clusters = new Dictionary<long, Cluster>(64);
        private static readonly Stack<Cluster> ClusterPool = new Stack<Cluster>(64);
        private static readonly List<Cluster> Candidates = new List<Cluster>(64);
        private static readonly List<long> ClusterRemoveScratch = new List<long>(32);
        private static readonly HashSet<long> SelectedKeys = new HashSet<long>();
        private static readonly HashSet<long> KnownOnlineRacks = new HashSet<long>();
        private static readonly HashSet<long> CurrentOnlineScratch = new HashSet<long>();
        private static readonly List<DetailCueCandidate> DetailCandidateScratch = new List<DetailCueCandidate>(32);
        private static readonly RaycastHit[] RaycastScratch = new RaycastHit[12];
        private static readonly float[] WallHitDistScratch = new float[12];
        private const int MaxTrackedAdjRooms = 8;
        private static readonly RoomAccumulator[] AdjRoomBuckets = new RoomAccumulator[MaxTrackedAdjRooms];
        private static readonly long[] AdjRoomBucketIds = new long[MaxTrackedAdjRooms];
        private static int _adjRoomBucketCount;
        private static readonly Comparison<Cluster> CandidateComparison = (a, b) => a.Score.CompareTo(b.Score);

        private static float _clock;
        private static float _nextPurge;
        private static float _worldGraceTimer = 3.0f;
        private static float _powerOnCooldown;
        private static float _locatePingCooldown;
        private static float _nextDetailCueTimer = 6.0f;
        private static float _pwmStepCooldown;
        private static float _thermalChirpCooldown;
        private static uint _detailRngState = 0x9E3779B9u;
        private static string _lastCueName;
        private static Vector3 _lastCuePos;
        private static float _lastCueClock = -999f;
        private static bool _prevLocateBlinkOn;
        private static bool _wasRunning;
        private static float _localGain = 1.0f;

        private static float _heldListenerPressure = 101.3f;
        private static bool _listenerRoomInit;
        private static long _listenerRoomId;
        private static long _pendingListenerRoomId;
        private static float _pendingListenerRoomTimer;

        public static void OnWorldReset()
        {
            KnownOnlineRacks.Clear();
            CurrentOnlineScratch.Clear();
            RackInfos.Clear();
            DebugRackScratch.Clear();
            DetailCandidateScratch.Clear();
            ReleaseAllClusters();
            _worldGraceTimer = 3.0f;
            _powerOnCooldown = 0f;
            _locatePingCooldown = 0f;
            _nextDetailCueTimer = 6.0f;
            _pwmStepCooldown = 0f;
            _thermalChirpCooldown = 0f;
            _lastCueName = null;
            _lastCuePos = Vector3.zero;
            _lastCueClock = -999f;
            _prevLocateBlinkOn = false;
            _localGain = 1.0f;
            _heldListenerPressure = 101.3f;
            _listenerRoomInit = false;
            _listenerRoomId = 0L;
            _pendingListenerRoomTimer = 0f;
            SilenceAllVoicesImmediate();
        }

        public static void UpdateFrame(float dt)
        {
            long t0 = MsrPerfProfiler.Begin();
            UpdateFrameCore(dt);
            MsrPerfProfiler.End(MsrPerfSection.RackAudio, t0);
        }

        private static void UpdateFrameCore(float dt)
        {
            if (Application.isBatchMode || GameManager.IsBatchMode) return;
            if (dt <= 0f || dt > 0.5f) dt = 0.016f;

            bool isRunning = GameManager.GameState == GameState.Running &&
                             Time.timeScale > 0.001f &&
                             MsrRack12U.ActiveRacks.Count > 0;

            float configVol = MsrConfig.RackAudioVolume;
            if (!isRunning || configVol <= 0.001f)
            {
                if (_wasRunning || _initialized)
                    SilenceAllVoicesImmediate();
                _wasRunning = false;
                return;
            }
            float masterVol = configVol * MasterVolumeScale;

            if (!_wasRunning)
            {
                _wasRunning = true;
                if (_worldGraceTimer < 1.0f) _worldGraceTimer = 1.0f;
            }

            EnsureInitialized();
            if (!_initialized) return;

            RefreshMixerGroupIfNeeded(dt);

            _clock += dt;
            if (_worldGraceTimer > 0f) _worldGraceTimer = Mathf.Max(0f, _worldGraceTimer - dt);
            if (_powerOnCooldown > 0f) _powerOnCooldown = Mathf.Max(0f, _powerOnCooldown - dt);
            if (_locatePingCooldown > 0f) _locatePingCooldown = Mathf.Max(0f, _locatePingCooldown - dt);

            GetListenerTransform(out Vector3 listenerPos, out Vector3 listenerFwd);
            float listenerPressure = GetHeldListenerPressure(listenerPos);
            UpdateListenerRoom(listenerPos, listenerPressure, dt, out bool hasRoomCheck);
            long listenerRoomId = _listenerRoomId;

            bool captureDebug = MsrConfig.EnableAudioDebugOverlay;
            if (captureDebug)
            {
                DebugRackScratch.Clear();
                _lastListenerPos = listenerPos;
                _lastHasRoomCheck = hasRoomCheck;
                _lastMasterVol = configVol;
            }

            // 1. Single scan of all online racks -> power-on one-shots, detail candidates, room stats, and 2 m clusters.
            CurrentOnlineScratch.Clear();
            DetailCandidateScratch.Clear();
            ResetClusterAccumulators();

            var sameRoom = new RoomAccumulator();
            sameRoom.Reset(float.MaxValue);
            _adjRoomBucketCount = 0;

            foreach (MsrRack12U rack in MsrRack12U.ActiveRacks)
            {
                if (rack == null || rack.IsBeingDestroyed || rack.IsCursor) continue;
                bool isOnline = rack.IsEffectivelyOnline;
                if (!isOnline) continue;

                // Empty racks (0 mounted hardware units) are silent and excluded from voice/bed/cue counts
                // (they still count as physical steel-cabinet LOS occluders via IsBlockedByOtherRack).
                var railStructs = rack.RailBoard?.Structures;
                if (railStructs == null || railStructs.Count == 0) continue;

                RackInfo info = GetRackInfo(rack, hasRoomCheck, dt);
                int totalUnits = info.ComputeCount + info.StorageCount + info.NetCount;
                if (totalUnits <= 0) continue;

                long rid = rack.ReferenceId;
                CurrentOnlineScratch.Add(rid);
                float fillRatio = Mathf.Clamp01(totalUnits / 6f);

                bool inSameRoom = !hasRoomCheck || info.RoomId == listenerRoomId;

                Vector3 center = GetRackAcousticCenter(rack);
                float distSq = (center - listenerPos).sqrMagnitude;
                float atmosGain = ComputePressureGain(rack.Thermal.AmbientPressureKpa, listenerPressure);
                float dist = -1f;

                bool openDoorwayLos = false;
                bool adjacentValid = false;
                if (!inSameRoom && distSq <= ThroughWallMaxDistSq)
                {
                    dist = Mathf.Sqrt(distSq);
                    adjacentValid = TryClassifyAdjacentRack(
                        listenerPos, center, dist, listenerRoomId, info.RoomId, hasRoomCheck, out openDoorwayLos);
                    if (openDoorwayLos && atmosGain > 0.02f)
                        inSameRoom = true;
                }

                // POST fan spin-up swell when a populated rack newly turns ON (or receives its first unit)
                if (_worldGraceTimer <= 0f && !KnownOnlineRacks.Contains(rid) &&
                    _powerOnCooldown <= 0f && atmosGain > 0.03f &&
                    (inSameRoom ? distSq <= PowerOnMaxHearDistSq : adjacentValid))
                {
                    if (dist < 0f) dist = Mathf.Sqrt(distSq);
                    Vector3 powerPos = GetRackAcousticCenter(rack, localY: 0.96f, localZ: -0.02f);
                    long powerClusterKey = ClusterKeyFor(center);
                    int vIdx = (int)(DeterministicHash01(rid, 31) * 16f);
                    AudioClip powerClip = ClipsPowerOn[vIdx % ClipsPowerOn.Length];
                    float powerGain = Mathf.Lerp(0.22f, 0.30f, fillRatio);
                    PlayOneShotAt(powerPos, powerClusterKey, powerClip, powerGain * masterVol * atmosGain,
                        pitch: 0.96f + DeterministicHash01(rid, 17) * 0.08f,
                        dist, listenerPos, inSameRoom, atmosGain);
                    _powerOnCooldown = 0.22f;
                    _lastCueName = "RACK POST";
                    _lastCuePos = powerPos;
                    _lastCueClock = _clock;
                }

                if (!inSameRoom && (atmosGain <= 0.02f || !adjacentValid))
                    continue;

                float computeBias = (float)info.ComputeCount / totalUnits;
                float load = Mathf.Clamp01(rack.Thermal.LoadFactor);
                float tempStress = Mathf.InverseLerp(38f, 72f, rack.Thermal.ChassisTempC);
                float fanDrive = Mathf.Clamp01(Mathf.Max(load, tempStress * 0.92f));
                float rackPressure = rack.Thermal.AmbientPressureKpa;

                float roomWeight = 0.15f + 0.85f * fillRatio;

                if (inSameRoom)
                {
                    if (atmosGain > 0.01f)
                    {
                        if (dist < 0f) dist = Mathf.Sqrt(distSq);
                        sameRoom.Add(center, dist, roomWeight, fanDrive, tempStress, rackPressure);

                        bool thermalWarn = rack.Thermal.ChassisTempC >= 58f ||
                                           rack.Thermal.Status >= Simulation.MsrThermalStatus.Throttling;
                        bool canDetail = thermalWarn || info.ComputeCount > 0 || fanDrive > 0.15f || rack.Thermal.ChassisTempC > 32f;
                        if (canDetail && atmosGain > 0.15f &&
                            dist <= DetailOneShotMaxDistance && DetailCandidateScratch.Count < 32)
                        {
                            DetailCandidateScratch.Add(new DetailCueCandidate
                            {
                                Rack = rack,
                                Center = center,
                                Dist = dist,
                                Drive = fanDrive,
                                AtmosGain = atmosGain,
                                Compute = info.ComputeCount,
                                ThermalWarn = thermalWarn
                            });
                        }
                    }
                }
                else
                {
                    AccumulateAdjacentBucket(
                        info.RoomId, center, dist, roomWeight / (1f + dist * 0.25f), fanDrive, tempStress, rackPressure);
                }

                bool canVoiceCluster = inSameRoom
                    ? (atmosGain > 0.01f && distSq <= ClusterGatherDistSq)
                    : (distSq <= ThroughWallMaxDistSq);
                if (canVoiceCluster)
                {
                    // Per-rack acoustic amplitude (incoherent sum per cluster below; -15% at high load)
                    float loadCurve = Mathf.Pow(fanDrive, 1.15f);
                    float baseIdle = Mathf.Lerp(0.032f, 0.058f, fillRatio);
                    float baseLevel = baseIdle * (1.0f + 0.29f * loadCurve);
                    float loadLevel = Mathf.Lerp(0.0f, 0.148f, loadCurve) * (0.52f + 0.48f * fillRatio) * (0.72f + 0.28f * computeBias);

                    AccumulateCluster(rack, center, info.RoomId, inSameRoom, baseLevel, loadLevel,
                        fanDrive, computeBias, roomWeight, rackPressure);
                }

                if (captureDebug)
                {
                    DebugRackScratch.Add(new AudioDebugRackPoint
                    {
                        Pos = center,
                        ClusterKey = ClusterKeyFor(center),
                        Drive = fanDrive,
                        SameRoom = inSameRoom
                    });
                }
            }

            RoomAccumulator dominantAdj = default;
            bool insideRackRoom = sameRoom.Count > 0;
            if (insideRackRoom)
            {
                if (captureDebug)
                {
                    for (int i = DebugRackScratch.Count - 1; i >= 0; i--)
                    {
                        if (!DebugRackScratch[i].SameRoom)
                            DebugRackScratch.RemoveAt(i);
                    }
                }
            }
            else if (_adjRoomBucketCount > 0)
            {
                int bestIdx = 0;
                float bestWeight = AdjRoomBuckets[0].Weight;
                for (int i = 1; i < _adjRoomBucketCount; i++)
                {
                    if (AdjRoomBuckets[i].Weight > bestWeight)
                    {
                        bestWeight = AdjRoomBuckets[i].Weight;
                        bestIdx = i;
                    }
                }
                dominantAdj = AdjRoomBuckets[bestIdx];
            }

            KnownOnlineRacks.Clear();
            foreach (long id in CurrentOnlineScratch) KnownOnlineRacks.Add(id);
            PurgeStaleRackInfos();

            // 2. Finalize clusters and pick the nearest gaze-weighted N (forward racks take priority over rear ones)
            FinalizeClusters(listenerPos, listenerFwd, ignoreOtherRooms: insideRackRoom);
            SelectClusters(dt);

            // 3. Slow local loudness compressor (only engages when a dense hall would otherwise get too loud)
            float estSq = 0f;
            for (int i = 0; i < Candidates.Count && i < MaxClusterVoices; i++)
            {
                Cluster c = Candidates[i];
                float roll = _voiceRolloff.Evaluate(Mathf.Clamp01(c.Dist / MaxHearDistance));
                estSq += (c.BaseAmp * c.BaseAmp + c.LoadAmp * c.LoadAmp) * roll * roll;
            }
            float est = Mathf.Sqrt(estSq);
            float targetLocalGain = est > LocalLoudnessCeiling ? LocalLoudnessCeiling / est : 1f;
            float gainRate = targetLocalGain < _localGain ? 2.0f : 0.6f; // Duck moderately, recover slowly (no pumping)
            _localGain = Mathf.Lerp(_localGain, targetLocalGain, 1f - Mathf.Exp(-dt * gainRate));

            // 4. Drive assigned voices (count how many same-room racks already have foreground 3D voices)
            int rank = 0;
            int voicedSameRoomRacks = 0;
            for (int i = 0; i < Candidates.Count && rank < MaxClusterVoices; i++)
            {
                Cluster c = Candidates[i];
                if (!SelectedKeys.Contains(c.Key)) continue;
                VoiceRig rig = FindOrClaimVoice(c);
                if (rig == null) continue;
                if (c.SameRoom) voicedSameRoomRacks += c.Count;
                UpdateVoiceForCluster(rig, c, rank, listenerPos, listenerPressure, masterVol * _localGain, dt);
                rank++;
            }

            // 5. Fade out released voices in place promptly (~0.28 s clean release so pool rotates swiftly)
            float fadeExp = 1f - Mathf.Exp(-dt * 8.5f);
            for (int v = 0; v < PoolSize; v++)
            {
                VoiceRig rig = Voices[v];
                if (rig.ClusterKey == 0L || !rig.Releasing) continue;

                rig.BaseVol = Mathf.MoveTowards(Mathf.Lerp(rig.BaseVol, 0f, fadeExp), 0f, dt * 0.08f);
                rig.LoadVol = Mathf.MoveTowards(Mathf.Lerp(rig.LoadVol, 0f, fadeExp), 0f, dt * 0.08f);
                rig.BaseSrc.volume = rig.BaseVol;
                rig.LoadSrc.volume = rig.LoadVol;
                rig.BaseSrc.priority = PriorityReleasing;
                rig.LoadSrc.priority = PriorityReleasing;

                if (rig.BaseVol <= 0.0003f && rig.LoadVol <= 0.0003f)
                    StopVoiceClean(rig);
            }

            RecycleEmptyClusters();

            // 6. Room Bed: stereo HVAC plenum + 60 Hz mains hum foundation
            UpdateRoomBed(ref sameRoom, voicedSameRoomRacks, ref dominantAdj, listenerPos, listenerPressure, masterVol, dt);
            if (captureDebug)
            {
                _lastSameRoomAcc = sameRoom;
                _lastAdjRoomAcc = dominantAdj;
            }

            // 7. Directional UID Locate Beacon ping & hardware detail micro-cues
            UpdateLocateBeaconPing(listenerPos, hasRoomCheck, listenerPressure, masterVol, dt);
            UpdateDetailOneShots(listenerPos, masterVol, dt);
        }

        // ---------------------------------------------------------------------------------------------------
        // Clusters
        // ---------------------------------------------------------------------------------------------------

        /// <summary>
        /// MsrRack12U's 2x2 SmallGrid geometry is centered at local (0.25, y, 0.25) with front server
        /// faceplates facing local -Z (RackSpecs.ServerFrontFaceZ = -0.432) and solid rear backplane at +Z.
        /// Biasing Z slightly forward (0.12) centers horizontally on the 19" rails in all 4 Y-rotations,
        /// pulls the emitter away from the rear wall into the aisle, and stays inside the rack's 2 m cell.
        /// </summary>
        private static Vector3 GetRackAcousticCenter(MsrRack12U rack, float localY = 0.96f, float localZ = 0.12f)
        {
            return rack.transform.TransformPoint(new Vector3(0.25f, localY, localZ));
        }

        private static float ComputeClusterSpread(float dist, float extent)
        {
            // Modest near-field width right next to a rack/pair so passing at <1 m never hard-flips L/R,
            // tapering quickly to 0 deg point/cluster localization like vanilla Stationeers 3D machines.
            float nearSpread = Mathf.Lerp(22f, 38f, Mathf.Clamp01(extent / 0.75f));
            return Mathf.Lerp(nearSpread, 0f, Mathf.InverseLerp(0.75f, 4.25f + extent, dist));
        }

        private static long ClusterKeyFor(Vector3 pos)
        {
            // Stationeers 2 m large-grid walls/floors sit on multiples of 2 (2k); room cells span [2k, 2k+2) centered at 2k+1.
            // Never include Room.RoomId here: Stationeers reassigns RoomIds whenever doors open/close, and [2k, 2k+2) already never spans a wall.
            int cx = Mathf.FloorToInt(pos.x / ClusterCellSize);
            int cy = Mathf.FloorToInt(pos.y / ClusterCellSize);
            int cz = Mathf.FloorToInt(pos.z / ClusterCellSize);
            unchecked
            {
                long key = ((long)(cx & 0x1FFFFF) << 42) | ((long)(cy & 0x1FFFFF) << 21) | (long)(cz & 0x1FFFFF);
                return key == 0L ? 1L : key; // 0 is reserved for "unassigned"
            }
        }

        private static void ResetClusterAccumulators()
        {
            foreach (Cluster c in Clusters.Values)
            {
                c.Count = 0;
                c.PosSum = Vector3.zero;
                c.BaseSq = 0f;
                c.LoadSq = 0f;
                c.DriveWeighted = 0f;
                c.Weight = 0f;
                c.ComputeWeighted = 0f;
                c.PressureMax = 0f;
                c.RepRack = null;
            }
        }

        private static void AccumulateCluster(
            MsrRack12U rack, Vector3 center, long roomId, bool sameRoom, float baseLevel, float loadLevel,
            float drive, float computeBias, float weight, float pressure)
        {
            long key = ClusterKeyFor(center);
            if (!Clusters.TryGetValue(key, out Cluster c))
            {
                c = ClusterPool.Count > 0 ? ClusterPool.Pop() : new Cluster();
                c.Key = key;
                c.Count = 0;
                c.PosSum = Vector3.zero;
                c.BaseSq = c.LoadSq = c.DriveWeighted = c.Weight = c.ComputeWeighted = c.PressureMax = 0f;
                c.RepRack = null;
                Clusters[key] = c;
            }

            if (c.Count == 0)
            {
                c.Min = center;
                c.Max = center;
                c.RoomId = roomId;
                c.SameRoom = sameRoom;
            }
            else
            {
                c.Min = Vector3.Min(c.Min, center);
                c.Max = Vector3.Max(c.Max, center);
                c.SameRoom |= sameRoom;
            }

            c.Count++;
            c.PosSum += center;
            c.BaseSq += baseLevel * baseLevel;
            c.LoadSq += loadLevel * loadLevel;
            c.DriveWeighted += drive * weight;
            c.ComputeWeighted += computeBias * weight;
            c.Weight += weight;
            if (pressure > c.PressureMax) c.PressureMax = pressure;
            if (c.RepRack == null) c.RepRack = rack;
        }

        private static void AccumulateAdjacentBucket(
            long roomId, Vector3 center, float dist, float weight, float drive, float temp, float pressure)
        {
            for (int i = 0; i < _adjRoomBucketCount; i++)
            {
                if (AdjRoomBucketIds[i] == roomId)
                {
                    AdjRoomBuckets[i].Add(center, dist, weight, drive, temp, pressure);
                    return;
                }
            }

            if (_adjRoomBucketCount >= MaxTrackedAdjRooms) return;

            int idx = _adjRoomBucketCount++;
            AdjRoomBucketIds[idx] = roomId;
            AdjRoomBuckets[idx].Reset(float.MaxValue);
            AdjRoomBuckets[idx].Add(center, dist, weight, drive, temp, pressure);
        }

        private static void FinalizeClusters(Vector3 listenerPos, Vector3 listenerFwd, bool ignoreOtherRooms)
        {
            Candidates.Clear();
            foreach (Cluster c in Clusters.Values)
            {
                if (c.Count == 0) continue;
                if (ignoreOtherRooms && !c.SameRoom) continue;

                c.Center = c.PosSum / c.Count;
                c.Extent = (c.Max - c.Min).magnitude * 0.5f;
                c.Dist = Vector3.Distance(c.Center, listenerPos);
                if (c.Dist > (c.SameRoom ? MaxHearDistance : ThroughWallMaxDistance)) continue;

                // Uncorrelated racks add in power; n^0.42 (instead of n^0.5) keeps a full cell from overpowering.
                float n = c.Count;
                float shape = Mathf.Pow(n, 0.42f);
                c.BaseAmp = Mathf.Sqrt(c.BaseSq / n) * shape;
                c.LoadAmp = Mathf.Sqrt(c.LoadSq / n) * shape;
                c.Drive = c.Weight > 0.0001f ? Mathf.Clamp01(c.DriveWeighted / c.Weight) : 0f;
                c.ComputeBias = c.Weight > 0.0001f ? Mathf.Clamp01(c.ComputeWeighted / c.Weight) : 0f;

                Vector3 toCluster = c.Center - listenerPos;
                toCluster.y = 0f;
                float horizMag = toCluster.magnitude;
                float fwdDot = horizMag > 0.20f ? Vector3.Dot(listenerFwd, toCluster / horizMag) : 1f;
                c.Score = c.Dist - 0.90f * fwdDot + (c.SameRoom ? 0f : OtherRoomScorePenalty);
                Candidates.Add(c);
            }
        }

        private static void SelectClusters(float dt)
        {
            // Held voices get swap hysteresis; freshly claimed voices are locked for MinVoiceHoldSec.
            for (int i = 0; i < Candidates.Count; i++)
            {
                Cluster c = Candidates[i];
                VoiceRig held = FindVoice(c.Key);
                if (held != null && !held.Releasing)
                {
                    c.Score -= SwapMarginMeters;
                    if (held.HoldTimer > 0f) c.Score -= 1000f;
                }
            }

            Candidates.Sort(CandidateComparison);

            SelectedKeys.Clear();
            int take = Math.Min(MaxClusterVoices, Candidates.Count);
            for (int i = 0; i < take; i++)
                SelectedKeys.Add(Candidates[i].Key);

            for (int v = 0; v < PoolSize; v++)
            {
                VoiceRig rig = Voices[v];
                if (rig.ClusterKey == 0L) continue;
                if (rig.HoldTimer > 0f) rig.HoldTimer -= dt;
                if (!rig.Releasing && !SelectedKeys.Contains(rig.ClusterKey))
                    rig.Releasing = true;
            }
        }

        private static void RecycleEmptyClusters()
        {
            ClusterRemoveScratch.Clear();
            foreach (var kv in Clusters)
            {
                if (kv.Value.Count == 0)
                    ClusterRemoveScratch.Add(kv.Key);
            }
            for (int i = 0; i < ClusterRemoveScratch.Count; i++)
            {
                long key = ClusterRemoveScratch[i];
                Cluster c = Clusters[key];
                c.RepRack = null;
                Clusters.Remove(key);
                ClusterPool.Push(c);
            }
        }

        private static void ReleaseAllClusters()
        {
            foreach (Cluster c in Clusters.Values)
            {
                c.RepRack = null;
                ClusterPool.Push(c);
            }
            Clusters.Clear();
            Candidates.Clear();
            SelectedKeys.Clear();
        }

        // ---------------------------------------------------------------------------------------------------
        // Local voices
        // ---------------------------------------------------------------------------------------------------

        private static void UpdateVoiceForCluster(
            VoiceRig rig, Cluster c, int rank, Vector3 listenerPos, float listenerPressure, float globalGain, float dt)
        {
            // Cells are static, so the centroid only moves when a rack powers on/off: glide, never jump.
            rig.Pos = Vector3.Lerp(rig.Pos, c.Center, 1f - Mathf.Exp(-dt * 4.0f));
            rig.Root.transform.position = rig.Pos;

            // Immediate room-transition sync so opening a door unmuffles right away, plus 0.25 s LOS & rack-shadow polling.
            if (!c.SameRoom)
            {
                rig.Occlusion = OcclusionKind.DifferentRoom;
                rig.PendingOcclusion = OcclusionKind.DifferentRoom;
                rig.PendingOcclusionHits = 0;
            }
            else if (rig.Occlusion == OcclusionKind.DifferentRoom)
            {
                rig.Occlusion = EvaluateOcclusion(listenerPos, rig.Pos, c.Key, true);
                rig.PendingOcclusion = rig.Occlusion;
                rig.PendingOcclusionHits = 0;
                rig.NextOcclusionCheck = OcclusionPollIntervalSec;
            }
            else
            {
                rig.NextOcclusionCheck -= dt;
                if (rig.NextOcclusionCheck <= 0f)
                {
                    rig.NextOcclusionCheck = OcclusionPollIntervalSec;
                    OcclusionKind raw = EvaluateOcclusion(listenerPos, rig.Pos, c.Key, true);
                    if (raw == rig.Occlusion)
                    {
                        rig.PendingOcclusionHits = 0;
                    }
                    else if (raw == rig.PendingOcclusion && ++rig.PendingOcclusionHits >= 2)
                    {
                        rig.Occlusion = raw;
                        rig.PendingOcclusionHits = 0;
                    }
                    else if (raw != rig.PendingOcclusion)
                    {
                        rig.PendingOcclusion = raw;
                        rig.PendingOcclusionHits = 1;
                    }
                }
            }

            float wallDistFade = rig.Occlusion == OcclusionKind.DifferentRoom
                ? Mathf.SmoothStep(1f, 0f, Mathf.InverseLerp(1.8f, ThroughWallMaxDistance, c.Dist))
                : 1f;
            float targetOccGain = rig.Occlusion == OcclusionKind.DifferentRoom ? 0.26f * wallDistFade
                                : rig.Occlusion == OcclusionKind.SameRoomPillar ? 0.50f
                                : rig.Occlusion == OcclusionKind.RackShadow ? 0.74f
                                : 1.0f;
            rig.OccGain = Mathf.Lerp(rig.OccGain, targetOccGain, 1f - Mathf.Exp(-dt * 2.5f));

            float targetPress = ComputePressureGain(c.PressureMax, listenerPressure);
            rig.PressGain = Mathf.Lerp(rig.PressGain, targetPress, 1f - Mathf.Exp(-dt * 2.0f));

            float rankGain = rank == 0 ? 1.00f
                           : rank == 1 ? 0.84f
                           : rank == 2 ? 0.70f
                           : rank == 3 ? 0.58f
                           : 0.48f;
            float envGain = rig.PressGain * rig.OccGain * rankGain * globalGain;

            // Natural distance HF absorption + per-cabinet timbre character + occlusion damping
            float cabinetTone = (0.92f + 0.16f * DeterministicHash01(c.Key, 131)) * Mathf.Lerp(0.92f, 1.08f, c.ComputeBias);
            float distT = Mathf.Clamp01((c.Dist - 1.0f) / 15.0f);
            float targetCutoff = Mathf.Clamp(LerpLog(11500f, 1150f, distT) * cabinetTone, 900f, 16000f);
            if (targetPress < 0.99f)
                targetCutoff = Mathf.Min(targetCutoff, Mathf.Lerp(280f, 9500f, targetPress));
            if (rig.Occlusion == OcclusionKind.DifferentRoom)
                targetCutoff = Mathf.Min(targetCutoff, 480f);
            else if (rig.Occlusion == OcclusionKind.SameRoomPillar)
                targetCutoff = Mathf.Min(targetCutoff, 1250f);
            else if (rig.Occlusion == OcclusionKind.RackShadow)
                targetCutoff = Mathf.Min(targetCutoff, 2100f);

            float loadCurve = Mathf.Pow(c.Drive, 1.15f);
            float detune = (DeterministicHash01(c.Key, 53) - 0.5f) * 0.024f;
            float targetBasePitch = Mathf.Clamp(0.95f + 0.02f * c.ComputeBias + 0.07f * loadCurve + detune, 0.89f, 1.09f);
            float targetLoadPitch = Mathf.Clamp(0.92f + 0.04f * c.ComputeBias + 0.19f * loadCurve + detune, 0.87f, 1.17f);

            // Slight near-field width right beside a cluster; tightly focused 3D localization across the room.
            float targetSpread = ComputeClusterSpread(c.Dist, c.Extent);

            float targetBaseVol = c.BaseAmp * envGain;
            float targetLoadVol = c.LoadAmp * envGain;
            float volUp = 1f - Mathf.Exp(-dt * 4.5f);
            float volDown = 1f - Mathf.Exp(-dt * 2.8f);
            float paramSmooth = 1f - Mathf.Exp(-dt * 3.5f);

            rig.BaseVol = Mathf.Lerp(rig.BaseVol, targetBaseVol, targetBaseVol > rig.BaseVol ? volUp : volDown);
            rig.LoadVol = Mathf.Lerp(rig.LoadVol, targetLoadVol, targetLoadVol > rig.LoadVol ? volUp : volDown);
            rig.BasePitch = Mathf.Lerp(rig.BasePitch, targetBasePitch, paramSmooth);
            rig.LoadPitch = Mathf.Lerp(rig.LoadPitch, targetLoadPitch, paramSmooth);
            rig.Cutoff = LerpLog(rig.Cutoff, targetCutoff, 1f - Mathf.Exp(-dt * 3.0f));
            rig.Spread = Mathf.Lerp(rig.Spread, targetSpread, paramSmooth);

            int priority = rank < 2 ? PriorityVoiceNear : PriorityVoiceFar;
            ApplySource(rig.BaseSrc, ref rig.BaseVol, rig.BasePitch, rig.Spread, priority, ref rig.BaseSilentTime, dt);
            ApplySource(rig.LoadSrc, ref rig.LoadVol, rig.LoadPitch, rig.Spread, priority, ref rig.LoadSilentTime, dt);
            if (rig.BaseLowPass != null) rig.BaseLowPass.cutoffFrequency = rig.Cutoff;
            if (rig.LoadLowPass != null) rig.LoadLowPass.cutoffFrequency = rig.Cutoff;
        }

        /// <summary>
        /// Applies smoothed parameters and manages play state with hysteresis: a looping layer only stops after
        /// sitting below -68 dB for 1.5 s and only restarts below -56 dB, so start/stop is never audible and
        /// silent layers don't occupy one of the game's 32 real voices.
        /// </summary>
        private static void ApplySource(AudioSource src, ref float vol, float pitch, float spread, int priority, ref float silentTime, float dt)
        {
            if (vol < SilentVolume) silentTime += dt;
            else silentTime = 0f;

            if (src.isPlaying)
            {
                if (silentTime >= StopAfterSilentSec) src.Stop();
            }
            else if (vol >= SilentVolume && src.clip != null)
            {
                // (Re)start from near-silence; the smoothed state then fades it up normally.
                vol = Mathf.Min(vol, StartPlayVolume);
                src.volume = 0f;
                src.Play();
            }

            src.volume = vol;
            src.pitch = pitch;
            src.spread = spread;
            if (src.priority != priority) src.priority = priority;
        }

        private static VoiceRig FindVoice(long key)
        {
            for (int v = 0; v < PoolSize; v++)
            {
                if (Voices[v].ClusterKey == key)
                    return Voices[v];
            }
            return null;
        }

        private static VoiceRig FindOrClaimVoice(Cluster c)
        {
            // 1. Reuse this cluster's voice (even mid-fade-out: it simply fades back in)
            VoiceRig existing = FindVoice(c.Key);
            if (existing != null)
            {
                if (existing.Releasing)
                {
                    existing.Releasing = false;
                    existing.HoldTimer = MinVoiceHoldSec;
                }
                return existing;
            }

            // 2. Claim a fully silent free slot, or reclaim the quietest fading-out tail below -36 dB
            //    so foreground racks ahead of the player never stall behind dying back-row tails.
            VoiceRig free = null;
            VoiceRig quietReleasing = null;
            float lowestPeak = 0.015f;
            for (int v = 0; v < PoolSize; v++)
            {
                VoiceRig rig = Voices[v];
                if (rig.ClusterKey == 0L)
                {
                    free = rig;
                    break;
                }
                if (rig.Releasing)
                {
                    float peak = Mathf.Max(rig.BaseVol, rig.LoadVol);
                    if (peak <= lowestPeak)
                    {
                        lowestPeak = peak;
                        quietReleasing = rig;
                    }
                }
            }
            if (free == null && quietReleasing != null)
            {
                StopVoiceClean(quietReleasing);
                free = quietReleasing;
            }
            if (free == null) return null;

            free.ClusterKey = c.Key;
            free.Releasing = false;
            free.HoldTimer = MinVoiceHoldSec;
            free.NextOcclusionCheck = 0f;
            free.Occlusion = c.SameRoom ? OcclusionKind.None : OcclusionKind.DifferentRoom;
            free.PendingOcclusion = free.Occlusion;
            free.PendingOcclusionHits = 0;
            free.OccGain = free.Occlusion == OcclusionKind.DifferentRoom ? 0.26f : 1f;
            free.PressGain = 1f;
            free.Cutoff = free.Occlusion == OcclusionKind.DifferentRoom ? 500f : 18000f;
            free.BaseVol = 0f;
            free.LoadVol = 0f;
            free.BaseSilentTime = 0f;
            free.LoadSilentTime = 0f;
            free.Spread = ComputeClusterSpread(c.Dist, c.Extent);
            free.Pos = c.Center;
            free.Root.transform.position = c.Center;

            float loadCurve = Mathf.Pow(c.Drive, 1.15f);
            free.BasePitch = Mathf.Clamp(0.95f + 0.07f * loadCurve, 0.89f, 1.09f);
            free.LoadPitch = Mathf.Clamp(0.92f + 0.19f * loadCurve, 0.87f, 1.17f);

            float phase = DeterministicHash01(c.Key, 97);
            StartLoopSilent(free.BaseSrc, phase);
            StartLoopSilent(free.LoadSrc, (phase + 0.37f) % 1f);
            return free;
        }

        private static void StartLoopSilent(AudioSource src, float phase01)
        {
            if (src.clip == null) return;
            src.volume = 0f;
            if (!src.isPlaying)
            {
                src.time = phase01 * (src.clip.length * 0.94f);
                src.Play();
            }
        }

        private static void StopVoiceClean(VoiceRig rig)
        {
            rig.ClusterKey = 0L;
            rig.Releasing = false;
            rig.HoldTimer = 0f;
            rig.BaseVol = 0f;
            rig.LoadVol = 0f;
            if (rig.BaseSrc != null)
            {
                rig.BaseSrc.volume = 0f;
                if (rig.BaseSrc.isPlaying) rig.BaseSrc.Stop();
            }
            if (rig.LoadSrc != null)
            {
                rig.LoadSrc.volume = 0f;
                if (rig.LoadSrc.isPlaying) rig.LoadSrc.Stop();
            }
        }

        // ---------------------------------------------------------------------------------------------------
        // Room bed
        // ---------------------------------------------------------------------------------------------------

        private static void UpdateRoomBed(
            ref RoomAccumulator same, int voicedSameRoomRacks, ref RoomAccumulator adj,
            Vector3 listenerPos, float listenerPressure, float masterVol, float dt)
        {
            if (_roomBed == null) return;

            bool useSame = same.Count > 0 && same.Weight > 0.0001f;
            bool useAdj = !useSame && adj.Count > 0 && adj.Weight > 0.0001f;

            float baseRaw = 0f, loadRaw = 0f, drive = 0f, thermal = 0f, pressureMax = 0f;
            Vector3 centroid = Vector3.zero;
            float openShare = useSame ? 1f : 0f;

            if (useSame)
            {
                float pg = ComputePressureGain(same.PressureMax, listenerPressure);
                // Mild duck right next to racks so local detail stays crisp, and taper off across large empty stretches.
                float nearDuck = Mathf.Lerp(0.72f, 1.0f, Mathf.InverseLerp(0.8f, 2.8f, same.Nearest));
                float farFalloff = Mathf.Lerp(1.0f, 0.50f, Mathf.InverseLerp(5.0f, 18.0f, same.Nearest));
                // Keep steady HVAC + 60 Hz electrical foundation even in 4-9 rack rooms (0.42 base floor),
                // while Load wash still yields to foreground clusters so fan whir never doubles.
                int unvoiced = Math.Max(0, same.Count - voicedSameRoomRacks);
                float baseUnvoicedScale = Mathf.Lerp(0.42f, 1.0f, Mathf.Clamp01(unvoiced / 14f));
                float loadUnvoicedScale = Mathf.Lerp(0.18f, 1.0f, Mathf.Clamp01(unvoiced / 14f));
                ComputeBedLevels(ref same, out baseRaw, out loadRaw, out drive, out thermal);
                baseRaw *= pg * nearDuck * farFalloff * baseUnvoicedScale;
                loadRaw *= pg * nearDuck * farFalloff * loadUnvoicedScale;
                pressureMax = same.PressureMax;
                centroid = same.CentroidSum / same.Weight;
            }
            else if (useAdj)
            {
                float pg = ComputePressureGain(adj.PressureMax, listenerPressure);
                float through = 0.20f * Mathf.SmoothStep(1.0f, 0.0f, Mathf.InverseLerp(1.6f, ThroughWallMaxDistance, adj.Nearest));
                ComputeBedLevels(ref adj, out baseRaw, out loadRaw, out drive, out thermal);
                baseRaw *= pg * through;
                loadRaw *= pg * through;
                pressureMax = adj.PressureMax;
                centroid = adj.CentroidSum / adj.Weight;
            }

            float targetBase = baseRaw * masterVol;
            float targetLoad = loadRaw * masterVol;
            bool hasTarget = useSame || useAdj;
            // Detect a real jump to a distant separate room by geometry (never by volatile Stationeers RoomId).
            bool switchingRoom = _roomBed.HasPos && hasTarget &&
                                 (centroid - _roomBed.RawCentroid).sqrMagnitude > 8.0f * 8.0f;

            float smoothParam = 1f - Mathf.Exp(-dt * 2.0f);
            float targetBasePitch = _roomBed.BasePitch, targetLoadPitch = _roomBed.LoadPitch, targetCutoff = _roomBed.Cutoff;
            float targetBedSpread = _roomBed.Spread;

            if (switchingRoom)
            {
                // Fade out in the previous room before snapping to the distant room (never slide across outdoor space).
                targetBase = 0f;
                targetLoad = 0f;
            }
            else if (hasTarget && (targetBase > 1e-6f || targetLoad > 1e-6f))
            {
                _roomBed.RawCentroid = centroid;

                targetBasePitch = Mathf.Clamp(0.95f + 0.08f * drive + 0.03f * thermal, 0.92f, 1.08f);
                targetLoadPitch = Mathf.Clamp(0.92f + 0.20f * drive + 0.07f * thermal, 0.90f, 1.20f);

                // Keep the bed as a warm diffused hall wash (950-1550 Hz open, 400 Hz through bulkheads);
                // all crisp fan articulation stays exclusively on the foreground 3D cluster voices.
                float openRoomCutoff = Mathf.Lerp(950f, 1550f, Mathf.Clamp01(drive * 0.75f + thermal * 0.25f));
                targetCutoff = Mathf.Exp(Mathf.Lerp(Mathf.Log(400f), Mathf.Log(openRoomCutoff), openShare));
                float pg = ComputePressureGain(pressureMax, listenerPressure);
                if (pg < 0.99f)
                    targetCutoff = Mathf.Min(targetCutoff, Mathf.Lerp(260f, 9000f, pg));

                // Anchor toward the bulk of the racks, clamped to BedMaxAnchorDistance (10 m) for consistent large-hall level.
                Vector3 toCentroid = centroid - listenerPos;
                float centroidDist = toCentroid.magnitude;
                if (centroidDist > BedMaxAnchorDistance)
                    centroid = listenerPos + (toCentroid / centroidDist) * BedMaxAnchorDistance;

                targetBedSpread = useSame
                    ? Mathf.Lerp(72f, 20f, Mathf.InverseLerp(1.2f, 5.2f, centroidDist))
                    : Mathf.Lerp(48f, 18f, Mathf.InverseLerp(1.5f, 7.0f, centroidDist));

                if (!_roomBed.HasPos)
                {
                    _roomBed.Pos = centroid;
                    _roomBed.Spread = targetBedSpread;
                    _roomBed.HasPos = true;
                }
                else
                {
                    _roomBed.Pos = Vector3.Lerp(_roomBed.Pos, centroid, 1f - Mathf.Exp(-dt * 2.0f));
                }
                _roomBed.Root.transform.position = _roomBed.Pos;
            }
            else if (!hasTarget)
            {
                targetBase = 0f;
                targetLoad = 0f;
            }

            float volRate = switchingRoom ? 6.0f : (targetBase > _roomBed.BaseVol ? 3.2f : 1.8f);
            float smoothVol = 1f - Mathf.Exp(-dt * volRate);
            float loadRate = switchingRoom ? 6.0f : (targetLoad > _roomBed.LoadVol ? 3.2f : 1.8f);
            float smoothLoadVol = 1f - Mathf.Exp(-dt * loadRate);

            _roomBed.BaseVol = Mathf.Lerp(_roomBed.BaseVol, targetBase, smoothVol);
            _roomBed.LoadVol = Mathf.Lerp(_roomBed.LoadVol, targetLoad, smoothLoadVol);
            _roomBed.BasePitch = Mathf.Lerp(_roomBed.BasePitch, targetBasePitch, smoothParam);
            _roomBed.LoadPitch = Mathf.Lerp(_roomBed.LoadPitch, targetLoadPitch, smoothParam);
            _roomBed.Cutoff = LerpLog(_roomBed.Cutoff, targetCutoff, smoothParam);
            _roomBed.Spread = Mathf.Lerp(_roomBed.Spread, targetBedSpread, smoothParam);

            ApplySource(_roomBed.BaseSrc, ref _roomBed.BaseVol, _roomBed.BasePitch, _roomBed.Spread, PriorityRoomBed, ref _roomBed.BaseSilentTime, dt);
            ApplySource(_roomBed.LoadSrc, ref _roomBed.LoadVol, _roomBed.LoadPitch, _roomBed.Spread, PriorityRoomBed, ref _roomBed.LoadSilentTime, dt);
            if (_roomBed.BaseLowPass != null) _roomBed.BaseLowPass.cutoffFrequency = _roomBed.Cutoff;
            if (_roomBed.LoadLowPass != null) _roomBed.LoadLowPass.cutoffFrequency = _roomBed.Cutoff;

            if (switchingRoom && _roomBed.BaseVol <= StartPlayVolume && _roomBed.LoadVol <= StartPlayVolume)
            {
                _roomBed.HasPos = false;
                _roomBed.RawCentroid = Vector3.zero;
            }
            else if (!_roomBed.BaseSrc.isPlaying && !_roomBed.LoadSrc.isPlaying)
            {
                _roomBed.HasPos = false;
                _roomBed.RawCentroid = Vector3.zero;
            }
        }

        /// <summary>
        /// Maps a room's aggregate state to bed levels. The reading is the fill-weighted MEAN load of the whole
        /// room (with a little peak so a single overheating rack is still noticeable), so the bed answers
        /// "how busy is this room overall": idle room = calm low wash, room under heavy load is ~-15% dialed back.
        /// </summary>
        private static void ComputeBedLevels(ref RoomAccumulator acc, out float baseLevel, out float loadLevel, out float drive, out float thermal)
        {
            float hallScale = Mathf.Clamp01(Mathf.Log(1f + Mathf.Max(0, acc.Count - 1)) / Mathf.Log(24f));
            float meanDrive = Mathf.Clamp01(acc.DriveWeighted / acc.Weight);
            float combined = Mathf.Clamp01(meanDrive * 0.80f + acc.PeakDrive * 0.20f);
            drive = Mathf.Pow(combined, 1.10f);
            thermal = Mathf.InverseLerp(0.55f, 1.0f, acc.PeakTemp); // Opens brightness above ~57 C

            baseLevel = Mathf.Lerp(0.005f, 0.030f, hallScale) * Mathf.Lerp(0.82f, 1.09f, drive);
            loadLevel = 0.072f * drive * (0.30f + 0.70f * hallScale) * (1.0f + 0.18f * thermal);
        }

        // ---------------------------------------------------------------------------------------------------
        // One-shots
        // ---------------------------------------------------------------------------------------------------

        private static void UpdateLocateBeaconPing(Vector3 listenerPos, bool hasRoomCheck, float listenerPressure, float masterVol, float dt)
        {
            if (!MsrConfig.LocateBeaconPing || !MsrLocateBeacon.IsActive)
            {
                _prevLocateBlinkOn = false;
                return;
            }

            bool blinkOn = MsrLocateBeacon.IsBlinkPhaseOn;
            bool risingEdge = blinkOn && !_prevLocateBlinkOn;
            _prevLocateBlinkOn = blinkOn;
            if (!risingEdge || _locatePingCooldown > 0f) return;

            long targetRackId = MsrLocateBeacon.TargetRackRefId;
            if (targetRackId <= 0L) return;

            MsrRack12U targetRack = null;
            foreach (MsrRack12U r in MsrRack12U.ActiveRacks)
            {
                if (r != null && !r.IsBeingDestroyed && !r.IsCursor && r.ReferenceId == targetRackId)
                {
                    targetRack = r;
                    break;
                }
            }
            if (targetRack == null) return;

            Vector3 center = GetRackAcousticCenter(targetRack, localY: 1.15f, localZ: 0.05f);
            if ((center - listenerPos).sqrMagnitude > LocateMaxHearDistSq) return;

            float rackPressure = GetRackPressureKpa(targetRack);
            float pressureGain = ComputePressureGain(rackPressure, listenerPressure);
            if (pressureGain <= 0.04f) return;

            bool sameRoom = !hasRoomCheck || GetRackInfo(targetRack, true, dt).RoomId == _listenerRoomId;
            _locatePingCooldown = 1.15f;
            PlayLocatePingAt(center, 0.30f * masterVol * pressureGain, listenerPos, sameRoom, pressureGain);
        }

        private static void UpdateDetailOneShots(Vector3 listenerPos, float masterVol, float dt)
        {
            if (_detailOneShotSrc == null) return;
            if (_thermalChirpCooldown > 0f)
                _thermalChirpCooldown = Mathf.Max(0f, _thermalChirpCooldown - dt);
            if (_pwmStepCooldown > 0f)
                _pwmStepCooldown = Mathf.Max(0f, _pwmStepCooldown - dt);

            if (_detailOneShotSrc.isPlaying) return;
            _nextDetailCueTimer -= dt;
            if (_worldGraceTimer > 0f || _nextDetailCueTimer > 0f) return;
            if (DetailCandidateScratch.Count == 0)
            {
                _nextDetailCueTimer = 2.0f;
                return;
            }

            float driveSum = 0f;
            float weightSum = 0f;
            for (int i = 0; i < DetailCandidateScratch.Count; i++)
            {
                DetailCueCandidate c = DetailCandidateScratch[i];
                driveSum += c.Drive;
                float w = (0.35f + c.Drive) / (1f + c.Dist * 0.45f) + (c.ThermalWarn ? 1.5f : 0f);
                weightSum += w;
            }
            if (weightSum <= 0.0001f)
            {
                _nextDetailCueTimer = 3.0f;
                return;
            }

            float activity01 = Mathf.Clamp01(
                (DetailCandidateScratch.Count / 14f) * 0.40f + (driveSum / DetailCandidateScratch.Count) * 0.60f);
            float baseInterval = Mathf.Lerp(16.0f, 8.5f, activity01);
            _nextDetailCueTimer = baseInterval * Mathf.Lerp(0.75f, 1.35f, NextDetailRand01());

            float roll = NextDetailRand01() * weightSum;
            float acc = 0f;
            DetailCueCandidate picked = DetailCandidateScratch[0];
            for (int i = 0; i < DetailCandidateScratch.Count; i++)
            {
                acc += (0.35f + DetailCandidateScratch[i].Drive) / (1f + DetailCandidateScratch[i].Dist * 0.45f) +
                       (DetailCandidateScratch[i].ThermalWarn ? 1.5f : 0f);
                if (roll <= acc)
                {
                    picked = DetailCandidateScratch[i];
                    break;
                }
            }

            AudioClip clip = null;
            string label = null;
            float cueGain = 0.06f;

            if (picked.ThermalWarn && _thermalChirpCooldown <= 0f && _clipThermalChirp != null)
            {
                clip = _clipThermalChirp;
                label = "BMC WARN";
                cueGain = 0.075f;
                _thermalChirpCooldown = 10.0f;
            }
            else
            {
                float wPwm = (_pwmStepCooldown <= 0f && (picked.Compute > 0 || picked.Drive > 0.15f))
                    ? (0.65f + 0.75f * picked.Drive)
                    : 0f;
                float wChassis = picked.Rack.Thermal.ChassisTempC > 32f ? 0.55f : 0f;
                float totalTypeW = wPwm + wChassis;
                if (totalTypeW <= 0.0001f)
                {
                    _nextDetailCueTimer = 3.5f;
                    return;
                }

                float pickType = NextDetailRand01() * totalTypeW;
                int vIdx = (int)(NextDetailRand01() * 16f);
                if (pickType < wPwm)
                {
                    clip = ClipsFanStep[vIdx % ClipsFanStep.Length];
                    label = "PWM STEP";
                    cueGain = 0.076f;
                    _pwmStepCooldown = Mathf.Lerp(22.0f, 14.0f, activity01);
                }
                else
                {
                    clip = ClipsChassisTick[vIdx % ClipsChassisTick.Length];
                    label = "CHASSIS";
                    cueGain = 0.052f;
                }
            }

            if (clip == null) return;

            float localY = Mathf.Lerp(0.35f, 1.60f, NextDetailRand01());
            Vector3 cuePos = GetRackAcousticCenter(picked.Rack, localY: localY, localZ: -0.04f);
            long clusterKey = ClusterKeyFor(picked.Center);
            OcclusionKind occ = EvaluateOcclusion(listenerPos, cuePos, clusterKey, true);

            float occGain = occ == OcclusionKind.DifferentRoom ? 0.30f
                          : occ == OcclusionKind.SameRoomPillar ? 0.55f
                          : occ == OcclusionKind.RackShadow ? 0.78f
                          : 1.0f;
            float jitterVol = Mathf.Lerp(0.84f, 1.16f, NextDetailRand01());
            float vol = Mathf.Clamp01(cueGain * jitterVol * masterVol * picked.AtmosGain * occGain);
            if (vol <= 0.001f) return;

            if (_detailOneShotLowPass != null)
            {
                float cut = LerpLog(11500f, 1600f, Mathf.Clamp01((picked.Dist - 1.0f) / 11.0f));
                if (picked.AtmosGain < 0.99f)
                    cut = Mathf.Min(cut, Mathf.Lerp(320f, 10000f, picked.AtmosGain));
                if (occ == OcclusionKind.SameRoomPillar) cut = Mathf.Min(cut, 1250f);
                else if (occ == OcclusionKind.RackShadow) cut = Mathf.Min(cut, 2100f);
                _detailOneShotLowPass.cutoffFrequency = cut;
            }

            bool isPwm = label == "PWM STEP";
            float minPitch = isPwm ? 0.95f : 0.93f;
            float maxPitch = isPwm ? 1.05f : 1.07f;

            _detailOneShotSrc.transform.position = cuePos;
            _detailOneShotSrc.volume = 1f;
            _detailOneShotSrc.pitch = Mathf.Lerp(minPitch, maxPitch, NextDetailRand01());
            _detailOneShotSrc.PlayOneShot(clip, vol);

            _lastCueName = label;
            _lastCuePos = cuePos;
            _lastCueClock = _clock;
        }

        private static float NextDetailRand01()
        {
            unchecked
            {
                _detailRngState = _detailRngState * 1664525u + 1013904223u;
                return ((_detailRngState >> 8) & 0xFFFFFFu) / 16777216f;
            }
        }

        private static void PlayOneShotAt(
            Vector3 pos, long clusterKey, AudioClip clip, float volume, float pitch, float dist,
            Vector3 listenerPos, bool sameRoom, float pressureGain)
        {
            if (_oneShotSrc == null || clip == null || volume <= 0.001f) return;
            OcclusionKind occ = EvaluateOcclusion(listenerPos, pos, clusterKey, sameRoom);
            _oneShotSrc.transform.position = pos;
            _oneShotSrc.volume = 1f; // PlayOneShot scales by AudioSource.volume!
            _oneShotSrc.pitch = pitch;
            if (_oneShotLowPass != null)
            {
                float cut = LerpLog(14000f, 2200f, Mathf.Clamp01((dist - 1.2f) / 15.0f));
                if (pressureGain < 0.99f)
                    cut = Mathf.Min(cut, Mathf.Lerp(320f, 10000f, pressureGain));
                if (occ == OcclusionKind.DifferentRoom) cut = Mathf.Min(cut, 550f);
                else if (occ == OcclusionKind.SameRoomPillar) cut = Mathf.Min(cut, 1450f);
                else if (occ == OcclusionKind.RackShadow) cut = Mathf.Min(cut, 2300f);
                _oneShotLowPass.cutoffFrequency = cut;
            }
            float occGain = occ == OcclusionKind.DifferentRoom ? 0.42f
                          : occ == OcclusionKind.SameRoomPillar ? 0.58f
                          : occ == OcclusionKind.RackShadow ? 0.78f
                          : 1.0f;
            _oneShotSrc.PlayOneShot(clip, Mathf.Clamp01(volume * occGain));
        }

        private static void PlayLocatePingAt(Vector3 pos, float volume, Vector3 listenerPos, bool sameRoom, float pressureGain)
        {
            if (_locateSrc == null || _clipLocatePing == null || volume <= 0.001f) return;
            OcclusionKind occ = EvaluateOcclusion(listenerPos, pos, ClusterKeyFor(pos), sameRoom);
            _locateSrc.transform.position = pos;
            _locateSrc.volume = 1f; // PlayOneShot scales by AudioSource.volume!
            _locateSrc.pitch = 1f;
            if (_locateLowPass != null)
            {
                float cut = pressureGain < 0.99f ? Mathf.Lerp(450f, 12000f, pressureGain) : 22000f;
                if (occ == OcclusionKind.DifferentRoom) cut = Mathf.Min(cut, 950f);
                _locateLowPass.cutoffFrequency = cut;
            }
            float occGain = occ == OcclusionKind.DifferentRoom ? 0.55f : 1.0f;
            _locateSrc.PlayOneShot(_clipLocatePing, Mathf.Clamp01(volume * occGain));
        }

        // ---------------------------------------------------------------------------------------------------
        // Setup
        // ---------------------------------------------------------------------------------------------------

        /// <summary>
        /// Kicks off pure-C# procedural DSP synthesis on a single background thread during plugin Awake(),
        /// running concurrently with Stationeers' own startup so all 26 PCM clips are already computed
        /// before the first rack loads in a world (leaving only fast AudioClip.SetData uploads on main thread).
        /// </summary>
        public static void PrewarmAudioAsync()
        {
            if (_initialized || Application.isBatchMode || MsrConfig.RackAudioVolume <= 0.001f)
                return;

            lock (PrewarmLock)
            {
                if (_prewarmTask != null || _initialized)
                    return;
                _prewarmTask = Task.Run(SynthesizeAllPcmBuffers);
            }
        }

        private static SynthPcmBundle SynthesizeAllPcmBuffers()
        {
            var sw = Stopwatch.StartNew();
            int sr = RackAudioSynth.DefaultSampleRate;
            float[] baseLengths = { 4.30f, 4.70f, 5.10f, 5.30f, 4.60f, 4.90f, 5.20f, 4.40f };

            var baseHum = new float[ClipVariantCount][];
            var loadAirflow = new float[ClipVariantCount][];
            for (int v = 0; v < ClipVariantCount; v++)
            {
                float len = baseLengths[v % baseLengths.Length];
                baseHum[v] = RackAudioSynth.GenerateRackBaseHum(sr, len, v);
                loadAirflow[v] = RackAudioSynth.GenerateRackLoadAirflow(sr, len + 0.37f, v);
            }

            float[] roomAmbience = RackAudioSynth.GenerateRoomAmbienceBedStereo(sr, 6.7f);
            float[] roomLoadAirflow = RackAudioSynth.GenerateRoomLoadWashStereo(sr, 8.3f);

            var powerOn = new float[ClipsPowerOn.Length][];
            for (int i = 0; i < powerOn.Length; i++)
                powerOn[i] = RackAudioSynth.GenerateRackPowerOn(sr, i);

            float[] locatePing = RackAudioSynth.GenerateLocatePing(sr);

            var fanStep = new float[ClipsFanStep.Length][];
            for (int i = 0; i < fanStep.Length; i++)
                fanStep[i] = RackAudioSynth.GenerateFanStepSwell(sr, i);

            var chassisTick = new float[ClipsChassisTick.Length][];
            for (int i = 0; i < chassisTick.Length; i++)
                chassisTick[i] = RackAudioSynth.GenerateChassisMicroTick(sr, i);

            float[] thermalChirp = RackAudioSynth.GenerateThermalWarningChirp(sr);

            sw.Stop();
            return new SynthPcmBundle
            {
                SampleRate = sr,
                SynthElapsedMs = sw.ElapsedMilliseconds,
                BaseHum = baseHum,
                LoadAirflow = loadAirflow,
                RoomAmbience = roomAmbience,
                RoomLoadAirflow = roomLoadAirflow,
                PowerOn = powerOn,
                LocatePing = locatePing,
                FanStep = fanStep,
                ChassisTick = chassisTick,
                ThermalChirp = thermalChirp
            };
        }

        private static void EnsureInitialized()
        {
            if (_initialized) return;

            try
            {
                Task<SynthPcmBundle> bgTask;
                lock (PrewarmLock)
                {
                    bgTask = _prewarmTask;
                    _prewarmTask = null;
                }

                long waitMs = 0;
                bool usedBg = false;
                SynthPcmBundle bundle = null;
                if (bgTask != null)
                {
                    var swWait = Stopwatch.StartNew();
                    try
                    {
                        bundle = bgTask.GetAwaiter().GetResult();
                        usedBg = bundle != null;
                    }
                    catch (Exception bgEx)
                    {
                        Debug.LogWarning($"[ModularServerRack] Background rack audio prewarm failed, falling back to sync synth: {bgEx.Message}");
                    }
                    swWait.Stop();
                    waitMs = swWait.ElapsedMilliseconds;
                }

                if (bundle == null)
                {
                    var swSync = Stopwatch.StartNew();
                    bundle = SynthesizeAllPcmBuffers();
                    swSync.Stop();
                    waitMs = swSync.ElapsedMilliseconds;
                }

                var swUpload = Stopwatch.StartNew();
                int sr = bundle.SampleRate;
                for (int v = 0; v < ClipVariantCount; v++)
                {
                    ClipsBaseHum[v] = BuildClip($"Msr_RackBaseHum_v{v}", bundle.BaseHum[v], sr);
                    ClipsLoadAirflow[v] = BuildClip($"Msr_RackLoadAirflow_v{v}", bundle.LoadAirflow[v], sr);
                }
                _clipRoomAmbience = BuildClip("Msr_RoomAmbienceBedStereo", bundle.RoomAmbience, sr, channels: 2);
                _clipRoomLoadAirflow = BuildClip("Msr_RoomLoadWashStereo", bundle.RoomLoadAirflow, sr, channels: 2);
                for (int i = 0; i < ClipsPowerOn.Length; i++)
                    ClipsPowerOn[i] = BuildClip($"Msr_RackPowerOn_v{i}", bundle.PowerOn[i], sr);
                _clipLocatePing = BuildClip("Msr_RackLocatePing", bundle.LocatePing, sr);

                for (int i = 0; i < ClipsFanStep.Length; i++)
                    ClipsFanStep[i] = BuildClip($"Msr_FanStep_v{i}", bundle.FanStep[i], sr);
                for (int i = 0; i < ClipsChassisTick.Length; i++)
                    ClipsChassisTick[i] = BuildClip($"Msr_ChassisTick_v{i}", bundle.ChassisTick[i], sr);
                _clipThermalChirp = BuildClip("Msr_ThermalChirp", bundle.ThermalChirp, sr);
                swUpload.Stop();

                long synthMs = bundle.SynthElapsedMs;
                bundle = null; // Release temporary PCM float[] buffers immediately for GC

                // Gradual, readable 18 m curve (also evaluated CPU-side by the loudness compressor)
                _voiceRolloff = new AnimationCurve(
                    new Keyframe(0f,    1.00f,  0f,    -1.85f),
                    new Keyframe(0.18f, 0.64f, -1.55f, -1.30f),
                    new Keyframe(0.40f, 0.36f, -1.05f, -0.82f),
                    new Keyframe(0.70f, 0.14f, -0.58f, -0.45f),
                    new Keyframe(1f,    0.00f, -0.30f,  0f));

                // Dry up close on a cabinet for crisp immediacy; blend smoothly into room reflections across aisles
                _localReverbMixCurve = new AnimationCurve(
                    new Keyframe(0f,    0.20f, 0f,    1.5f),
                    new Keyframe(0.25f, 0.56f, 1.2f,  1.0f),
                    new Keyframe(0.65f, 0.92f, 0.55f, 0.35f),
                    new Keyframe(1f,    1.00f, 0.15f, 0f));

                _audioRoot = new GameObject("MsrRackAudioPool");
                UnityEngine.Object.DontDestroyOnLoad(_audioRoot);

                _cachedMixerGroup = ResolveStationeersMixerGroup();

                for (int i = 0; i < PoolSize; i++)
                {
                    int initVar = i;
                    var voiceGo = new GameObject($"MsrRackVoice_{i}");
                    voiceGo.transform.SetParent(_audioRoot.transform, worldPositionStays: false);

                    var baseGo = new GameObject("BaseHum");
                    baseGo.transform.SetParent(voiceGo.transform, worldPositionStays: false);
                    AudioSource baseSrc = ConfigureLocalRackSource(baseGo.AddComponent<AudioSource>(), ClipsBaseHum[initVar]);
                    var baseLp = baseGo.AddComponent<AudioLowPassFilter>();
                    baseLp.cutoffFrequency = 18000f;
                    baseLp.lowpassResonanceQ = 0.85f;

                    var loadGo = new GameObject("LoadAirflow");
                    loadGo.transform.SetParent(voiceGo.transform, worldPositionStays: false);
                    AudioSource loadSrc = ConfigureLocalRackSource(loadGo.AddComponent<AudioSource>(), ClipsLoadAirflow[initVar]);
                    var loadLp = loadGo.AddComponent<AudioLowPassFilter>();
                    loadLp.cutoffFrequency = 18000f;
                    loadLp.lowpassResonanceQ = 0.85f;

                    Voices[i] = new VoiceRig
                    {
                        Root = voiceGo,
                        BaseSrc = baseSrc,
                        LoadSrc = loadSrc,
                        BaseLowPass = baseLp,
                        LoadLowPass = loadLp,
                        AssignedVariant = initVar
                    };
                }

                var bedGo = new GameObject("MsrRoomAcousticBed");
                bedGo.transform.SetParent(_audioRoot.transform, worldPositionStays: false);

                var bedBaseGo = new GameObject("RoomBase");
                bedBaseGo.transform.SetParent(bedGo.transform, worldPositionStays: false);
                AudioSource bedBaseSrc = ConfigureRoomBedSource(bedBaseGo.AddComponent<AudioSource>(), _clipRoomAmbience);
                var bedBaseLp = bedBaseGo.AddComponent<AudioLowPassFilter>();
                bedBaseLp.cutoffFrequency = 18000f;
                bedBaseLp.lowpassResonanceQ = 0.80f;

                var bedLoadGo = new GameObject("RoomLoad");
                bedLoadGo.transform.SetParent(bedGo.transform, worldPositionStays: false);
                AudioSource bedLoadSrc = ConfigureRoomBedSource(bedLoadGo.AddComponent<AudioSource>(), _clipRoomLoadAirflow);
                var bedLoadLp = bedLoadGo.AddComponent<AudioLowPassFilter>();
                bedLoadLp.cutoffFrequency = 18000f;
                bedLoadLp.lowpassResonanceQ = 0.80f;

                _roomBed = new RoomBedRig
                {
                    Root = bedGo,
                    BaseSrc = bedBaseSrc,
                    LoadSrc = bedLoadSrc,
                    BaseLowPass = bedBaseLp,
                    LoadLowPass = bedLoadLp
                };

                var oneShotGo = new GameObject("MsrRackOneShot");
                oneShotGo.transform.SetParent(_audioRoot.transform, worldPositionStays: false);
                _oneShotSrc = ConfigureLocalRackSource(oneShotGo.AddComponent<AudioSource>(), null, loop: false, minDist: 1.5f, maxDist: 18f);
                _oneShotSrc.volume = 1f;
                _oneShotSrc.priority = PriorityOneShot;
                _oneShotLowPass = oneShotGo.AddComponent<AudioLowPassFilter>();
                _oneShotLowPass.cutoffFrequency = 22000f;
                _oneShotLowPass.lowpassResonanceQ = 0.85f;

                var locateGo = new GameObject("MsrRackLocateBeacon");
                locateGo.transform.SetParent(_audioRoot.transform, worldPositionStays: false);
                _locateSrc = ConfigureLocalRackSource(locateGo.AddComponent<AudioSource>(), null, loop: false, minDist: 2.0f, maxDist: LocateMaxHearDistance);
                _locateSrc.volume = 1f;
                _locateSrc.priority = PriorityOneShot;
                _locateSrc.spread = 30f; // Focused 3D directionality so you can follow the beacon by ear
                _locateSrc.SetCustomCurve(AudioSourceCurveType.CustomRolloff, new AnimationCurve(
                    new Keyframe(0f, 1.0f, 0f, -1.2f),
                    new Keyframe(0.25f, 0.65f, -1.0f, -0.9f),
                    new Keyframe(0.60f, 0.28f, -0.7f, -0.6f),
                    new Keyframe(1f, 0f, -0.35f, 0f)));
                _locateLowPass = locateGo.AddComponent<AudioLowPassFilter>();
                _locateLowPass.cutoffFrequency = 22000f;

                var detailGo = new GameObject("MsrRackDetailOneShot");
                detailGo.transform.SetParent(_audioRoot.transform, worldPositionStays: false);
                _detailOneShotSrc = ConfigureLocalRackSource(
                    detailGo.AddComponent<AudioSource>(), null, loop: false, minDist: 1.0f, maxDist: DetailOneShotMaxDistance + 1.0f);
                _detailOneShotSrc.volume = 1f;
                _detailOneShotSrc.spread = 14f;
                _detailOneShotSrc.priority = PriorityDetailOneShot;
                _detailOneShotLowPass = detailGo.AddComponent<AudioLowPassFilter>();
                _detailOneShotLowPass.cutoffFrequency = 16000f;
                _detailOneShotLowPass.lowpassResonanceQ = 0.85f;

                _initialized = true;
                Debug.Log($"[ModularServerRack] Procedural rack audio ready: clipUpload={swUpload.ElapsedMilliseconds} ms " +
                          $"({(usedBg ? "bgSynth" : "syncSynth")}={synthMs} ms, mainThreadWait={waitMs} ms).");
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[ModularServerRack] Rack audio initialization failed: {ex.Message}");
            }
        }

        private static AudioClip BuildClip(string name, float[] pcm, int sampleRate, int channels = 1)
        {
            AudioClip clip = AudioClip.Create(name, pcm.Length / channels, channels, sampleRate, stream: false);
            clip.SetData(pcm, 0);
            return clip;
        }

        private static AudioSource ConfigureLocalRackSource(
            AudioSource src, AudioClip clip, bool loop = true, float minDist = 1.2f, float maxDist = MaxHearDistance)
        {
            src.clip = clip;
            src.loop = loop;
            src.playOnAwake = false;
            src.volume = 0f;
            src.pitch = 1f;
            src.spatialBlend = 1f;
            src.rolloffMode = AudioRolloffMode.Custom;
            src.minDistance = minDist;
            src.maxDistance = maxDist;
            src.dopplerLevel = 0f;
            src.spread = 15f;
            src.priority = PriorityVoiceFar;
            src.bypassReverbZones = false;
            if (_localReverbMixCurve != null)
                src.SetCustomCurve(AudioSourceCurveType.ReverbZoneMix, _localReverbMixCurve);
            if (_voiceRolloff != null)
                src.SetCustomCurve(AudioSourceCurveType.CustomRolloff, _voiceRolloff);
            if (_cachedMixerGroup != null)
                src.outputAudioMixerGroup = _cachedMixerGroup;
            return src;
        }

        private static AudioSource ConfigureRoomBedSource(AudioSource src, AudioClip clip)
        {
            src.clip = clip;
            src.loop = true;
            src.playOnAwake = false;
            src.volume = 0f;
            src.pitch = 1f;
            src.spatialBlend = 0.72f; // Preserves L/R stereo bed width while anchoring directionally toward racks
            src.rolloffMode = AudioRolloffMode.Custom;
            src.minDistance = 2.5f;
            src.maxDistance = BedRolloffMaxDistance;
            src.dopplerLevel = 0f;
            src.spread = 35f;
            src.priority = PriorityRoomBed;
            src.bypassReverbZones = false;
            src.reverbZoneMix = 0.32f;
            src.SetCustomCurve(AudioSourceCurveType.CustomRolloff, new AnimationCurve(
                new Keyframe(0f,    1.00f,  0f,    -0.55f),
                new Keyframe(0.25f, 0.82f, -0.85f, -0.95f),
                new Keyframe(0.55f, 0.50f, -1.00f, -0.95f),
                new Keyframe(0.82f, 0.20f, -0.90f, -0.80f),
                new Keyframe(1f,    0.00f, -0.60f,  0f)));
            if (_cachedMixerGroup != null)
                src.outputAudioMixerGroup = _cachedMixerGroup;
            return src;
        }

        private static void RefreshMixerGroupIfNeeded(float dt)
        {
            if (_cachedMixerGroup != null) return;
            _mixerRetryTimer -= dt;
            if (_mixerRetryTimer > 0f) return;
            _mixerRetryTimer = 1.5f;

            _cachedMixerGroup = ResolveStationeersMixerGroup();
            if (_cachedMixerGroup == null) return;

            for (int i = 0; i < PoolSize; i++)
            {
                if (Voices[i]?.BaseSrc != null) Voices[i].BaseSrc.outputAudioMixerGroup = _cachedMixerGroup;
                if (Voices[i]?.LoadSrc != null) Voices[i].LoadSrc.outputAudioMixerGroup = _cachedMixerGroup;
            }
            if (_roomBed?.BaseSrc != null) _roomBed.BaseSrc.outputAudioMixerGroup = _cachedMixerGroup;
            if (_roomBed?.LoadSrc != null) _roomBed.LoadSrc.outputAudioMixerGroup = _cachedMixerGroup;
            if (_oneShotSrc != null) _oneShotSrc.outputAudioMixerGroup = _cachedMixerGroup;
            if (_locateSrc != null) _locateSrc.outputAudioMixerGroup = _cachedMixerGroup;
            if (_detailOneShotSrc != null) _detailOneShotSrc.outputAudioMixerGroup = _cachedMixerGroup;
        }

        private static AudioMixerGroup ResolveStationeersMixerGroup()
        {
            try
            {
                AudioManager mgr = AudioManager.Instance;
                if (mgr == null || mgr.MixerGroups == null) return null;
                string[] preferred = { "External", "Local", "Effects", "SFX", "Master" };
                for (int i = 0; i < preferred.Length; i++)
                {
                    if (mgr.MixerGroups.TryGetValue(Animator.StringToHash(preferred[i]), out AudioMixerGroup g) && g != null)
                        return g;
                }
            }
            catch { }
            return null;
        }

        private static void SilenceAllVoicesImmediate()
        {
            if (!_initialized) return;
            for (int v = 0; v < PoolSize; v++)
            {
                if (Voices[v] != null)
                    StopVoiceClean(Voices[v]);
            }
            ReleaseAllClusters();
            if (_roomBed != null)
            {
                _roomBed.HasPos = false;
                _roomBed.RawCentroid = Vector3.zero;
                _roomBed.BaseVol = 0f;
                _roomBed.LoadVol = 0f;
                if (_roomBed.BaseSrc != null)
                {
                    _roomBed.BaseSrc.volume = 0f;
                    if (_roomBed.BaseSrc.isPlaying) _roomBed.BaseSrc.Stop();
                }
                if (_roomBed.LoadSrc != null)
                {
                    _roomBed.LoadSrc.volume = 0f;
                    if (_roomBed.LoadSrc.isPlaying) _roomBed.LoadSrc.Stop();
                }
            }
            if (_detailOneShotSrc != null && _detailOneShotSrc.isPlaying)
                _detailOneShotSrc.Stop();
        }

        // ---------------------------------------------------------------------------------------------------
        // World queries (all hardened against transient nulls -> no mute/muffle flicker)
        // ---------------------------------------------------------------------------------------------------

        private static RackInfo GetRackInfo(MsrRack12U rack, bool hasRoomCheck, float dt)
        {
            long rid = rack.ReferenceId;
            if (!RackInfos.TryGetValue(rid, out RackInfo info))
            {
                info = new RackInfo();
                RackInfos[rid] = info;
            }
            info.LastSeen = _clock;

            var structs = rack.RailBoard?.Structures;
            int structCount = structs != null ? structs.Count : 0;
            if (structs != null)
            {
                for (int i = 0; i < structs.Count; i++)
                {
                    if (structs[i] is MsrBladeChassis4U enc && !enc.IsBeingDestroyed)
                        structCount += enc.SeatedHostCount * 16;
                }
            }
            if (_clock >= info.NextRefresh || info.CachedStructCount != structCount)
            {
                // Stagger unit counts (~1 Hz) across racks, but update immediately whenever a server or blade is mounted/removed.
                info.CachedStructCount = structCount;
                info.NextRefresh = _clock + RackInfoRefreshSec * (0.85f + 0.3f * DeterministicHash01(rid, 7));

                int compute = 0, storage = 0, net = 0;
                if (structs != null)
                {
                    for (int i = 0; i < structs.Count; i++)
                    {
                        if (!(structs[i] is MsrRackUnit u) || u.IsBeingDestroyed) continue;
                        if (u is MsrComputeServer) compute++;
                        else if (u is MsrBladeChassis4U enc)
                        {
                            // Silent when 0 blades seated; scales smoothly up to 4 compute-unit acoustic weight at 8 blades
                            int seated = enc.SeatedHostCount;
                            if (seated > 0) compute += (seated + 1) / 2;
                        }
                        else if (u is MsrStorageServer) storage++;
                        else if (u is MsrNetworkChassis || u is MsrNetworkApplianceBase) net++;
                    }
                }
                info.ComputeCount = compute;
                info.StorageCount = storage;
                info.NetCount = net;
            }

            // Sample RoomId every frame so door openings/closures synchronize immediately with UpdateListenerRoom,
            // while holding across brief async room-rebuild nulls while the rack stays pressurized.
            long rawRoomId = hasRoomCheck ? GetRackRoomId(rack) : 0L;
            if (rawRoomId != 0L)
            {
                info.RoomId = rawRoomId;
                info.NullRoomHoldTimer = 0f;
            }
            else if (info.RoomId != 0L && rack.Thermal.AmbientPressureKpa > 8.0f)
            {
                info.NullRoomHoldTimer += dt;
                if (info.NullRoomHoldTimer >= RoomRebuildHoldSec)
                {
                    info.RoomId = 0L;
                    info.NullRoomHoldTimer = 0f;
                }
            }
            else
            {
                info.RoomId = 0L;
                info.NullRoomHoldTimer = 0f;
            }
            return info;
        }

        private static void PurgeStaleRackInfos()
        {
            if (_clock < _nextPurge) return;
            _nextPurge = _clock + 5f;
            RackInfoPurgeScratch.Clear();
            foreach (var kv in RackInfos)
            {
                if (_clock - kv.Value.LastSeen > 10f)
                    RackInfoPurgeScratch.Add(kv.Key);
            }
            for (int i = 0; i < RackInfoPurgeScratch.Count; i++)
                RackInfos.Remove(RackInfoPurgeScratch[i]);
        }

        private static long GetRackRoomId(MsrRack12U rack)
        {
            try
            {
                Room room = RoomController.World?.GetRoom(rack.WorldGrid);
                return room != null ? room.RoomId : 0L;
            }
            catch
            {
                return 0L;
            }
        }

        /// <summary>
        /// Zero-lag listener room tracking: valid RoomIds commit immediately to stay in lockstep with
        /// GetRackInfo when Stationeers doors open/close, while transient async-rebuild nulls while
        /// pressurized hold for 0.40 s before clearing to outdoor (0L).
        /// </summary>
        private static void UpdateListenerRoom(Vector3 listenerPos, float listenerPressure, float dt, out bool hasRoomCheck)
        {
            hasRoomCheck = false;
            long rawId = 0L;
            try
            {
                if (InventoryManager.ParentHuman != null)
                {
                    hasRoomCheck = true;
                    Room room = InventoryManager.ParentHuman.Room;
                    if (room == null && RoomController.World != null)
                        room = RoomController.World.GetRoom(listenerPos);
                    rawId = room != null ? room.RoomId : 0L;
                }
                else if (RoomController.World != null)
                {
                    hasRoomCheck = true;
                    Room room = RoomController.World.GetRoom(listenerPos);
                    rawId = room != null ? room.RoomId : 0L;
                }
            }
            catch
            {
                hasRoomCheck = _listenerRoomInit;
                return; // Keep the last committed room
            }

            if (!_listenerRoomInit || rawId != 0L)
            {
                _listenerRoomInit = true;
                _listenerRoomId = rawId;
                _pendingListenerRoomId = rawId;
                _pendingListenerRoomTimer = 0f;
                return;
            }

            if (_listenerRoomId != 0L && listenerPressure > 8.0f)
            {
                _pendingListenerRoomId = 0L;
                _pendingListenerRoomTimer += dt;
                if (_pendingListenerRoomTimer >= RoomRebuildHoldSec)
                {
                    _listenerRoomId = 0L;
                    _pendingListenerRoomTimer = 0f;
                }
                return;
            }

            _listenerRoomId = 0L;
            _pendingListenerRoomId = 0L;
            _pendingListenerRoomTimer = 0f;
        }

        private static void GetListenerTransform(out Vector3 pos, out Vector3 horizForward)
        {
            Transform tr = null;
            try
            {
                Camera cur = CameraController.CurrentCamera;
                if (cur != null) tr = cur.transform;
                else if (CameraController.Instance != null && CameraController.Instance.MainCamera != null)
                    tr = CameraController.Instance.MainCamera.transform;
            }
            catch { }
            if (tr == null)
            {
                Camera mainCam = Camera.main;
                if (mainCam != null) tr = mainCam.transform;
            }

            if (tr != null)
            {
                pos = tr.position;
                Vector3 fwd = tr.forward;
                fwd.y = 0f;
                horizForward = fwd.sqrMagnitude > 1e-4f ? fwd.normalized : Vector3.forward;
                return;
            }

            try
            {
                if (CameraController.Instance != null)
                {
                    pos = CameraController.Instance.MainCameraPosition;
                    horizForward = Vector3.forward;
                    return;
                }
            }
            catch { }
            pos = Vector3.zero;
            horizForward = Vector3.forward;
        }

        /// <summary>Listener pressure, holding the last good value when a sample is unavailable.</summary>
        private static float GetHeldListenerPressure(Vector3 listenerPos)
        {
            try
            {
                Atmosphere atm = InventoryManager.Parent?.WorldAtmosphere;
                if (atm == null)
                    atm = MsrAtmosCompat.SampleGlobalAtmosphere(GridController.World?.AtmosphericsController, new WorldGrid(listenerPos));
                if (atm != null)
                {
                    float p = (float)atm.PressureGassesAndLiquids.ToDouble();
                    if (!float.IsNaN(p) && !float.IsInfinity(p))
                        _heldListenerPressure = Mathf.Max(0f, p);
                }
            }
            catch { }
            return _heldListenerPressure;
        }

        private static float GetRackPressureKpa(MsrRack12U rack)
        {
            if (rack == null) return 0f;
            float p = rack.Thermal.AmbientPressureKpa;
            if (p > 0.1f) return p;
            try
            {
                Atmosphere atm = MsrAtmosCompat.SampleGlobalAtmosphere(GridController.World?.AtmosphericsController, rack.WorldGrid);
                if (atm != null)
                {
                    float sampled = (float)atm.PressureGassesAndLiquids.ToDouble();
                    if (!float.IsNaN(sampled) && !float.IsInfinity(sampled))
                        return Mathf.Max(0f, sampled);
                }
            }
            catch { }
            return p;
        }

        private static float ComputePressureGain(float rackPressureKpa, float listenerPressureKpa)
        {
            float effectiveP = Mathf.Min(rackPressureKpa, listenerPressureKpa);
            if (effectiveP <= 2.0f) return 0f;
            return Mathf.Clamp01(Mathf.InverseLerp(2.0f, 25.0f, effectiveP));
        }

        /// <summary>
        /// Classifies an off-room rack within ThroughWallMaxDistance (9 m):
        ///   - 0 walls along the segment (clear line-of-sight through an open doorway): openDoorwayLos = true.
        ///   - 1 shared wall with no third-room/outdoor segment between the two rooms: faint bulkhead bleed.
        ///   - 2+ distinct walls or separate buildings: rejected (false).
        /// </summary>
        private static bool TryClassifyAdjacentRack(
            Vector3 listenerPos, Vector3 rackCenter, float dist, long listenerRoomId, long rackRoomId, bool hasRoomCheck,
            out bool openDoorwayLos)
        {
            openDoorwayLos = false;
            if (dist > ThroughWallMaxDistance) return false;
            if (dist <= 0.40f)
            {
                openDoorwayLos = true;
                return true;
            }

            if (hasRoomCheck && dist > 1.8f)
            {
                try
                {
                    var rc = RoomController.World;
                    if (rc != null)
                    {
                        Room r1 = rc.GetRoom(Vector3.Lerp(listenerPos, rackCenter, 0.35f));
                        long id1 = r1 != null ? r1.RoomId : 0L;
                        if (id1 != listenerRoomId && id1 != rackRoomId) return false;

                        Room r2 = rc.GetRoom(Vector3.Lerp(listenerPos, rackCenter, 0.65f));
                        long id2 = r2 != null ? r2.RoomId : 0L;
                        if (id2 != listenerRoomId && id2 != rackRoomId) return false;
                    }
                }
                catch { }
            }

            int mask = GameAudioSource.OcclusionLayerMask;
            if (mask == 0)
            {
                openDoorwayLos = true;
                return true;
            }

            int hitCount = Physics.RaycastNonAlloc(
                listenerPos, (rackCenter - listenerPos) / dist, RaycastScratch, dist - 0.08f, mask, QueryTriggerInteraction.Ignore);
            int wallHits = 0;
            for (int i = 0; i < hitCount && wallHits < WallHitDistScratch.Length; i++)
            {
                Collider col = RaycastScratch[i].collider;
                if (col == null) continue;
                if (col.gameObject.layer != GameAudioSource.TerrainLayer)
                {
                    Thing hitThing = Thing.Find(col);
                    if (!(hitThing is Structure)) continue;
                    if (hitThing is SmallGrid || hitThing is MsrRack12U || hitThing is MsrRackUnit || hitThing is MsrWorkbench)
                        continue;
                }
                WallHitDistScratch[wallHits++] = RaycastScratch[i].distance;
            }

            if (wallHits == 0)
            {
                openDoorwayLos = true;
                return true;
            }
            if (wallHits == 1) return true;

            // Insertion-sort hit distances and count distinct wall assemblies (>= 0.70 m apart).
            for (int i = 1; i < wallHits; i++)
            {
                float v = WallHitDistScratch[i];
                int j = i - 1;
                while (j >= 0 && WallHitDistScratch[j] > v)
                {
                    WallHitDistScratch[j + 1] = WallHitDistScratch[j];
                    j--;
                }
                WallHitDistScratch[j + 1] = v;
            }

            int distinctWalls = 1;
            float lastWallDist = WallHitDistScratch[0];
            for (int i = 1; i < wallHits; i++)
            {
                if (WallHitDistScratch[i] - lastWallDist >= 0.70f)
                {
                    distinctWalls++;
                    lastWallDist = WallHitDistScratch[i];
                    if (distinctWalls >= 2) return false;
                }
            }
            return true;
        }

        /// <summary>
        /// Three-tier same-room + adjacent-room occlusion:
        ///   - Different Stationeers Room -> full bulkhead/airlock/window muffling.
        ///   - Same Room Structure -> large-grid walls, pillars, frames shadow the sound.
        ///   - Same Room RackShadow -> another 12U rack cabinet blocking the line of sight softly ducks highs.
        /// </summary>
        private static OcclusionKind EvaluateOcclusion(Vector3 listenerPos, Vector3 targetPos, long targetClusterKey, bool sameRoom)
        {
            if (!sameRoom) return OcclusionKind.DifferentRoom;

            Vector3 dir = targetPos - listenerPos;
            float dist = dir.magnitude;
            if (dist <= 0.35f) return OcclusionKind.None;

            int mask = GameAudioSource.OcclusionLayerMask;
            if (mask != 0)
            {
                int hitCount = Physics.RaycastNonAlloc(
                    listenerPos, dir / dist, RaycastScratch, dist - 0.08f, mask, QueryTriggerInteraction.Ignore);
                for (int i = 0; i < hitCount; i++)
                {
                    Thing hitThing = Thing.Find(RaycastScratch[i].collider);
                    if (!(hitThing is Structure)) continue;
                    if (hitThing is SmallGrid || hitThing is MsrRack12U || hitThing is MsrRackUnit || hitThing is MsrWorkbench)
                        continue;
                    return OcclusionKind.SameRoomPillar;
                }
            }

            if (IsBlockedByOtherRack(listenerPos, targetPos, dist, targetClusterKey))
                return OcclusionKind.RackShadow;

            return OcclusionKind.None;
        }

        private static bool IsBlockedByOtherRack(Vector3 listenerPos, Vector3 targetPos, float dist, long targetClusterKey)
        {
            Vector3 horizDir = targetPos - listenerPos;
            horizDir.y = 0f;
            float horizLen = horizDir.magnitude;
            if (horizLen <= 0.85f || dist <= 0.35f) return false;
            Vector3 hDirNorm = horizDir / horizLen;

            foreach (MsrRack12U rack in MsrRack12U.ActiveRacks)
            {
                if (rack == null || rack.IsBeingDestroyed || rack.IsCursor || !rack.IsStructureCompleted) continue;
                Vector3 acousticPos = GetRackAcousticCenter(rack);
                if (ClusterKeyFor(acousticPos) == targetClusterKey) continue;

                Vector3 rc = rack.transform.TransformPoint(new Vector3(0.25f, 0.93f, 0.25f));
                Vector3 toRack = rc - listenerPos;
                float projHoriz = toRack.x * hDirNorm.x + toRack.z * hDirNorm.z;
                if (projHoriz <= 0.45f || projHoriz >= horizLen - 0.80f) continue;

                float perpSq = (toRack.x * toRack.x + toRack.z * toRack.z) - projHoriz * projHoriz;
                if (perpSq > 0.48f * 0.48f) continue;

                float t = Mathf.Clamp01(projHoriz / horizLen);
                float rayY = Mathf.Lerp(listenerPos.y, targetPos.y, t);
                if (rayY >= rc.y - 0.93f && rayY <= rc.y + 0.93f)
                    return true;
            }
            return false;
        }

        private static float LerpLog(float from, float to, float t)
        {
            from = Mathf.Max(1f, from);
            to = Mathf.Max(1f, to);
            return Mathf.Exp(Mathf.Lerp(Mathf.Log(from), Mathf.Log(to), t));
        }

        public static void CaptureDebugSnapshot(AudioDebugSnapshot dst)
        {
            if (dst == null) return;
            dst.Initialized = _initialized;
            dst.IsRunning = _wasRunning;
            dst.MasterVol = _lastMasterVol;
            dst.LocalGain = _localGain;
            dst.MaxHearDistance = MaxHearDistance;
            dst.BedMaxAnchorDistance = BedMaxAnchorDistance;
            dst.HeldPressureKpa = _heldListenerPressure;
            dst.ListenerPos = _lastListenerPos;
            dst.HasRoomCheck = _lastHasRoomCheck;
            dst.ListenerRoomId = _listenerRoomId;
            dst.PendingRoomId = _pendingListenerRoomId;
            dst.PendingRoomTimer = _pendingListenerRoomTimer;
            dst.ListenerRoomDebounceSec = RoomRebuildHoldSec;
            dst.NumRealVoices = AudioSettings.GetConfiguration().numRealVoices;
            dst.LastCueName = _lastCueName;
            dst.LastCuePos = _lastCuePos;
            dst.LastCueAge = _lastCueName != null ? Mathf.Max(0f, _clock - _lastCueClock) : 999f;

            int playing = 0;
            int virt = 0;

            for (int v = 0; v < PoolSize; v++)
            {
                VoiceRig rig = Voices[v];
                var info = new AudioDebugVoiceInfo { Slot = v };
                if (rig != null)
                {
                    info.ClusterKey = rig.ClusterKey;
                    info.Releasing = rig.Releasing;
                    info.HoldTimer = Mathf.Max(0f, rig.HoldTimer);
                    info.Pos = rig.Pos;
                    info.Dist = rig.ClusterKey != 0L ? Vector3.Distance(rig.Pos, _lastListenerPos) : 0f;
                    info.BaseVol = rig.BaseVol;
                    info.LoadVol = rig.LoadVol;
                    info.BasePitch = rig.BasePitch;
                    info.LoadPitch = rig.LoadPitch;
                    info.Spread = rig.Spread;
                    info.Cutoff = rig.Cutoff;
                    info.OccGain = rig.OccGain;
                    info.PressGain = rig.PressGain;
                    info.Occlusion = (AudioDebugOcclusion)rig.Occlusion;
                    info.PendingOcclusion = (AudioDebugOcclusion)rig.PendingOcclusion;
                    info.PendingOcclusionHits = rig.PendingOcclusionHits;
                    info.Variant = rig.AssignedVariant;

                    if (rig.BaseSrc != null)
                    {
                        info.Priority = rig.BaseSrc.priority;
                        info.BasePlaying = rig.BaseSrc.isPlaying;
                        info.BaseVirtual = rig.BaseSrc.isVirtual;
                        info.BaseTime = rig.BaseSrc.time;
                        if (info.BasePlaying) playing++;
                        if (info.BasePlaying && info.BaseVirtual) virt++;
                    }
                    if (rig.LoadSrc != null)
                    {
                        info.LoadPlaying = rig.LoadSrc.isPlaying;
                        info.LoadVirtual = rig.LoadSrc.isVirtual;
                        info.LoadTime = rig.LoadSrc.time;
                        if (info.LoadPlaying) playing++;
                        if (info.LoadPlaying && info.LoadVirtual) virt++;
                    }

                    if (rig.ClusterKey != 0L && Clusters.TryGetValue(rig.ClusterKey, out Cluster cl))
                    {
                        info.RackCount = cl.Count;
                        info.ClusterDrive = cl.Drive;
                        info.SameRoom = cl.SameRoom;
                    }
                }
                dst.Voices[v] = info;
            }

            var bed = new AudioDebugBedInfo
            {
                SameRoomCount = _lastSameRoomAcc.Count,
                AdjRoomCount = _lastAdjRoomAcc.Count,
                SameRoomNearest = _lastSameRoomAcc.Count > 0 ? _lastSameRoomAcc.Nearest : 0f,
                SameRoomMeanDrive = _lastSameRoomAcc.Weight > 0.0001f ? Mathf.Clamp01(_lastSameRoomAcc.DriveWeighted / _lastSameRoomAcc.Weight) : 0f,
                SameRoomPeakDrive = _lastSameRoomAcc.PeakDrive
            };
            if (_roomBed != null)
            {
                bed.HasPos = _roomBed.HasPos;
                bed.Pos = _roomBed.Pos;
                bed.Dist = _roomBed.HasPos ? Vector3.Distance(_roomBed.Pos, _lastListenerPos) : 0f;
                bed.BaseVol = _roomBed.BaseVol;
                bed.LoadVol = _roomBed.LoadVol;
                bed.BasePitch = _roomBed.BasePitch;
                bed.LoadPitch = _roomBed.LoadPitch;
                bed.Cutoff = _roomBed.Cutoff;
                bed.Spread = _roomBed.Spread;
                if (_roomBed.BaseSrc != null)
                {
                    bed.BasePlaying = _roomBed.BaseSrc.isPlaying;
                    bed.BaseVirtual = _roomBed.BaseSrc.isVirtual;
                    if (bed.BasePlaying) playing++;
                    if (bed.BasePlaying && bed.BaseVirtual) virt++;
                }
                if (_roomBed.LoadSrc != null)
                {
                    bed.LoadPlaying = _roomBed.LoadSrc.isPlaying;
                    bed.LoadVirtual = _roomBed.LoadSrc.isVirtual;
                    if (bed.LoadPlaying) playing++;
                    if (bed.LoadPlaying && bed.LoadVirtual) virt++;
                }
            }
            dst.Bed = bed;
            dst.PlayingSources = playing;
            dst.VirtualSources = virt;

            dst.Clusters.Clear();
            for (int i = 0; i < Candidates.Count; i++)
            {
                Cluster c = Candidates[i];
                dst.Clusters.Add(new AudioDebugClusterInfo
                {
                    Key = c.Key,
                    Center = c.Center,
                    Extent = c.Extent,
                    Dist = c.Dist,
                    Drive = c.Drive,
                    Score = c.Score,
                    Count = c.Count,
                    SameRoom = c.SameRoom,
                    Selected = SelectedKeys.Contains(c.Key)
                });
            }

            dst.Racks.Clear();
            for (int i = 0; i < DebugRackScratch.Count; i++)
                dst.Racks.Add(DebugRackScratch[i]);
        }

        private static float DeterministicHash01(long id, int salt)
        {
            unchecked
            {
                ulong h = (ulong)id * 6364136223846793005UL + (ulong)salt * 1442695040888963407UL;
                h ^= h >> 33;
                h *= 0xff51afd7ed558ccdUL;
                h ^= h >> 33;
                return (float)(h & 0xFFFFUL) / 65535f;
            }
        }
    }
}
