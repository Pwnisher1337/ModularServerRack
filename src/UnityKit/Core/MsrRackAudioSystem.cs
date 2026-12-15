using System;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Inventory;
using Assets.Scripts.Objects;
using Assets.Scripts.Sound;
using ProcMeshKit;
using UnityEngine;
using UnityEngine.Audio;

namespace ModularServerRack
{
    /// <summary>
    /// Nearest-K crossfading spatial audio pool for 12U Server Racks powered by silky procedural DSP
    /// (<see cref="RackAudioSynth"/>). Designed for 20-50+ rack datacenter rooms with zero voice popping,
    /// zero walking-past audio skips, and comfortable Stationeers-native loudness:
    ///   - Targets at most 5 active closest racks within 11.5 m backed by an 8-voice crossfade pool (3 spare
    ///     release slots) + 0.90 m distance hysteresis so passing racks never pop, teleport, or steal voices.
    ///   - Quiet, subtle idle presence that scales smoothly louder and richer as Compute/GPU load or heat climbs.
    ///   - Integrates with Stationeers' AudioManager mixer groups (obeys Master/Effects sliders & helmet DSP),
    ///     atmospheric pressure attenuation (silent in vacuum, muffled in thin air), and wall/room occlusion
    ///     (ignoring adjacent racks so rows never flicker occlusion while walking down aisles).
    /// </summary>
    public static class MsrRackAudioSystem
    {
        private const int MaxActiveRacks = 5;
        private const int PoolSize = 8; // 5 active + 3 smooth crossfade-out slots (eliminates walk-past skips!)
        private const float MaxHearDistance = 11.5f;
        private const float MaxHearDistSq = MaxHearDistance * MaxHearDistance;
        private const float HysteresisMeters = 0.90f; // Stickiness so racks at similar distance don't ping-pong
        private const float PowerOnMaxHearDistSq = 14f * 14f;
        private const float LocateMaxHearDistance = 24f;
        private const float LocateMaxHearDistSq = LocateMaxHearDistance * LocateMaxHearDistance;
        private const float OcclusionPollIntervalSec = 0.20f;

        private sealed class VoiceRig
        {
            public GameObject Root;
            public AudioSource BaseSrc;
            public AudioSource LoadSrc;
            public AudioLowPassFilter BaseLowPass;
            public AudioLowPassFilter LoadLowPass;

            public long AssignedRackId;
            public bool FadingOut;
            public float SmoothedBaseVol;
            public float SmoothedLoadVol;
            public float SmoothedBasePitch = 1f;
            public float SmoothedLoadPitch = 1f;
            public float SmoothedCutoff = 18000f;
            public float SmoothedOccGain = 1f;
            public bool Occluded;
            public float NextOcclusionCheck;
        }

        private struct CandidateRack
        {
            public MsrRack12U Rack;
            public Vector3 WorldCenter;
            public float DistSq;
            public float SortScore;
        }

        private static bool _initialized;
        private static GameObject _audioRoot;
        private static AudioClip _clipBaseHum;
        private static AudioClip _clipLoadAirflow;
        private static AudioClip _clipPowerOn;
        private static AudioClip _clipLocatePing;
        private static AudioMixerGroup _cachedMixerGroup;
        private static float _mixerRetryTimer;

        private static readonly VoiceRig[] Voices = new VoiceRig[PoolSize];
        private static AudioSource _oneShotSrc;
        private static AudioLowPassFilter _oneShotLowPass;
        private static AudioSource _locateSrc;
        private static AudioLowPassFilter _locateLowPass;

        private static readonly List<CandidateRack> Candidates = new List<CandidateRack>(32);
        private static readonly HashSet<long> KnownOnlineRacks = new HashSet<long>();
        private static readonly HashSet<long> CurrentOnlineScratch = new HashSet<long>();
        private static readonly HashSet<long> HeldRackIds = new HashSet<long>();
        private static readonly HashSet<long> ActiveTopIds = new HashSet<long>();

        private static float _worldGraceTimer = 3.0f;
        private static float _powerOnCooldown;
        private static float _locatePingCooldown;
        private static bool _prevLocateBlinkOn;
        private static bool _wasRunning;
        private static float _smoothedGlobalMix = 1.0f;

        public static void OnWorldReset()
        {
            KnownOnlineRacks.Clear();
            CurrentOnlineScratch.Clear();
            HeldRackIds.Clear();
            ActiveTopIds.Clear();
            _worldGraceTimer = 3.0f;
            _powerOnCooldown = 0f;
            _locatePingCooldown = 0f;
            _prevLocateBlinkOn = false;
            _smoothedGlobalMix = 1.0f;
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

            float masterVol = MsrConfig.RackAudioVolume;
            if (!isRunning || masterVol <= 0.001f)
            {
                if (_wasRunning || _initialized)
                    SilenceAllVoicesImmediate();
                _wasRunning = false;
                return;
            }

            if (!_wasRunning)
            {
                _wasRunning = true;
                if (_worldGraceTimer < 1.0f) _worldGraceTimer = 1.0f;
            }

            EnsureInitialized();
            if (!_initialized) return;

            RefreshMixerGroupIfNeeded(dt);

            if (_worldGraceTimer > 0f) _worldGraceTimer = Mathf.Max(0f, _worldGraceTimer - dt);
            if (_powerOnCooldown > 0f) _powerOnCooldown = Mathf.Max(0f, _powerOnCooldown - dt);
            if (_locatePingCooldown > 0f) _locatePingCooldown = Mathf.Max(0f, _locatePingCooldown - dt);

            Vector3 listenerPos = GetListenerPosition();
            float listenerPressure = GetListenerPressureKpa(listenerPos);

            // Track racks currently holding a non-fading voice so they get hysteresis stickiness
            HeldRackIds.Clear();
            for (int v = 0; v < PoolSize; v++)
            {
                if (Voices[v].AssignedRackId != 0L && !Voices[v].FadingOut)
                    HeldRackIds.Add(Voices[v].AssignedRackId);
            }

            // 1. Scan all active 12U Racks, detect live Power-On events, and gather audible candidates
            Candidates.Clear();
            CurrentOnlineScratch.Clear();
            int nearbyActiveCount = 0;

            foreach (MsrRack12U rack in MsrRack12U.ActiveRacks)
            {
                if (rack == null || rack.IsBeingDestroyed || rack.IsCursor) continue;
                bool isOnline = rack.IsStructureCompleted && rack.OnOff && rack.Powered && !rack.Thermal.IsHalted;
                if (!isOnline) continue;

                long rid = rack.ReferenceId;
                CurrentOnlineScratch.Add(rid);

                Vector3 center = rack.transform.position + Vector3.up * 0.92f;
                float distSq = (center - listenerPos).sqrMagnitude;

                // Trigger subtle relay + POST fan swell when a rack newly turns ON after world-load grace
                if (_worldGraceTimer <= 0f && !KnownOnlineRacks.Contains(rid) &&
                    _powerOnCooldown <= 0f && distSq <= PowerOnMaxHearDistSq)
                {
                    float atmosGain = ComputePressureGain(rack.Thermal.AmbientPressureKpa, listenerPressure);
                    if (atmosGain > 0.03f)
                    {
                        PlayOneShotAt(center, _clipPowerOn, 0.22f * masterVol * atmosGain,
                            pitch: 0.97f + DeterministicHash01(rid, 17) * 0.06f,
                            listenerPos, atmosGain, rack);
                        _powerOnCooldown = 0.25f;
                    }
                }

                if (distSq <= MaxHearDistSq)
                {
                    if (distSq <= 81f) nearbyActiveCount++; // Within 9 m for subtle room-density warmth
                    float dist = Mathf.Sqrt(distSq);
                    float score = HeldRackIds.Contains(rid) ? Mathf.Max(0f, dist - HysteresisMeters) : dist;
                    Candidates.Add(new CandidateRack
                    {
                        Rack = rack,
                        WorldCenter = center,
                        DistSq = distSq,
                        SortScore = score
                    });
                }
            }

            KnownOnlineRacks.Clear();
            foreach (long id in CurrentOnlineScratch) KnownOnlineRacks.Add(id);

            // 2. Sort audible racks by hysteresis-stabilized distance and keep up to MaxActiveRacks (5)
            Candidates.Sort((a, b) => a.SortScore.CompareTo(b.SortScore));
            int take = Math.Min(MaxActiveRacks, Candidates.Count);

            ActiveTopIds.Clear();
            for (int i = 0; i < take; i++)
                ActiveTopIds.Add(Candidates[i].Rack.ReferenceId);

            // Mark voices whose rack left the top-5 as FadingOut (NEVER teleport or hard-cut them!)
            for (int v = 0; v < PoolSize; v++)
            {
                VoiceRig rig = Voices[v];
                if (rig.AssignedRackId != 0L && !ActiveTopIds.Contains(rig.AssignedRackId))
                    rig.FadingOut = true;
            }

            // Smooth room-density fullness & multi-voice headroom scaling (zero sudden step when count changes)
            float extraRacks = Math.Max(0, nearbyActiveCount - take);
            float roomDensityGain = 1.0f + Mathf.Min(0.22f, extraRacks * 0.022f);
            float voiceMixScale = take > 1 ? (1.0f / Mathf.Pow(take, 0.30f)) : 1.0f;
            float targetGlobalMix = roomDensityGain * voiceMixScale;
            _smoothedGlobalMix = Mathf.Lerp(_smoothedGlobalMix, targetGlobalMix, 1f - Mathf.Exp(-dt * 2.5f));

            // 3. Assign top-5 racks with stable affinity (or claim a truly silent spare slot for clean fade-in)
            for (int i = 0; i < take; i++)
            {
                CandidateRack cand = Candidates[i];
                long rid = cand.Rack.ReferenceId;
                VoiceRig rig = FindOrClaimVoice(rid, cand.WorldCenter);
                if (rig == null) continue;

                UpdateVoiceForRack(rig, cand.Rack, cand.WorldCenter, listenerPos, listenerPressure,
                    masterVol * _smoothedGlobalMix, dt);
            }

            // 4. Smoothly fade out any departing voices in-place (stays parked at old rack pos until silent!)
            float fadeExp = 1f - Mathf.Exp(-dt * 5.0f);
            for (int v = 0; v < PoolSize; v++)
            {
                VoiceRig rig = Voices[v];
                if (rig.AssignedRackId == 0L || !rig.FadingOut) continue;

                rig.SmoothedBaseVol = Mathf.MoveTowards(Mathf.Lerp(rig.SmoothedBaseVol, 0f, fadeExp), 0f, dt * 0.015f);
                rig.SmoothedLoadVol = Mathf.MoveTowards(Mathf.Lerp(rig.SmoothedLoadVol, 0f, fadeExp), 0f, dt * 0.015f);
                rig.BaseSrc.volume = rig.SmoothedBaseVol;
                rig.LoadSrc.volume = rig.SmoothedLoadVol;

                if (rig.SmoothedBaseVol <= 0.0005f && rig.SmoothedLoadVol <= 0.0005f)
                {
                    StopVoiceClean(rig);
                }
            }

            // 5. Gentle directional UID Locate Beacon ping
            UpdateLocateBeaconPing(listenerPos, listenerPressure, masterVol);
        }

        private static void UpdateVoiceForRack(
            VoiceRig rig,
            MsrRack12U rack,
            Vector3 rackCenter,
            Vector3 listenerPos,
            float listenerPressure,
            float globalGain,
            float dt)
        {
            rig.Root.transform.position = rackCenter;

            // Inspect rack server composition (empty / storage / compute)
            int computeCount = 0;
            int storageCount = 0;
            int netCount = 0;
            var structs = rack.RailBoard?.Structures;
            if (structs != null)
            {
                for (int i = 0; i < structs.Count; i++)
                {
                    if (!(structs[i] is MsrRackUnit u) || u.IsBeingDestroyed) continue;
                    if (u is MsrComputeServer) computeCount++;
                    else if (u is MsrStorageServer) storageCount++;
                    else if (u is MsrNetworkChassis) netCount++;
                }
            }

            int totalUnits = computeCount + storageCount + netCount;
            float fillRatio = Mathf.Clamp01(totalUnits / 6f);
            float load = Mathf.Clamp01(rack.Thermal.LoadFactor);
            float tempStress = Mathf.InverseLerp(38f, 72f, rack.Thermal.ChassisTempC);
            float fanDrive = Mathf.Clamp01(Mathf.Max(load, tempStress * 0.90f));
            // Smooth curve so low load stays very calm and heavy load clearly opens up
            float loadCurve = Mathf.Pow(fanDrive, 1.25f);
            float computeBias = totalUnits > 0 ? (float)computeCount / totalUnits : 0f;

            // Acoustic attenuation: vacuum/low pressure + throttled room/wall occlusion (ignoring neighbor racks)
            float pressureGain = ComputePressureGain(rack.Thermal.AmbientPressureKpa, listenerPressure);

            rig.NextOcclusionCheck -= dt;
            if (rig.NextOcclusionCheck <= 0f)
            {
                rig.NextOcclusionCheck = OcclusionPollIntervalSec;
                rig.Occluded = IsOccluded(listenerPos, rackCenter, rack);
            }

            float targetOccGain = rig.Occluded ? 0.32f : 1.0f;
            rig.SmoothedOccGain = Mathf.Lerp(rig.SmoothedOccGain, targetOccGain, 1f - Mathf.Exp(-dt * 4.0f));
            float envGain = pressureGain * rig.SmoothedOccGain * globalGain;

            // Target low-pass cutoff: open room (18 kHz), muffled behind walls/doors (460 Hz) or thin air
            float targetCutoff = 18000f;
            if (pressureGain < 0.99f)
                targetCutoff = Mathf.Min(targetCutoff, Mathf.Lerp(280f, 9500f, pressureGain));
            if (rig.Occluded)
                targetCutoff = Mathf.Min(targetCutoff, 460f);

            // Stationeers-calibrated loudness (~72% quieter overall than initial build!):
            //   - Idle rack:  very subtle, calm whisper-hum (0.045..0.080)
            //   - Heavy load: ramps noticeably louder & richer (base up to 0.115 + load up to 0.145)
            float baseIdle = totalUnits == 0 ? 0.025f : Mathf.Lerp(0.045f, 0.080f, fillRatio);
            float baseLevel = baseIdle * (1.0f + 0.42f * loadCurve);
            float loadLevel = totalUnits == 0
                ? 0f
                : Mathf.Lerp(0.0f, 0.145f, loadCurve) * (0.55f + 0.45f * fillRatio) * (0.72f + 0.28f * computeBias);

            // Deterministic tiny ±3% pitch stagger per rack prevents phase comb-filtering in multi-rack rows
            float detune = (DeterministicHash01(rack.ReferenceId, 53) - 0.5f) * 0.06f;
            float targetBasePitch = Mathf.Clamp(0.95f + 0.03f * computeBias + 0.06f * loadCurve + detune, 0.88f, 1.08f);
            float targetLoadPitch = Mathf.Clamp(0.92f + 0.04f * computeBias + 0.14f * loadCurve + detune, 0.86f, 1.12f);

            // Gentle smoothing (~0.35 s) prevents any abrupt volume/pitch steps when approaching or scaling load
            float volSmooth = 1f - Mathf.Exp(-dt * 3.2f);
            float paramSmooth = 1f - Mathf.Exp(-dt * 4.5f);

            rig.SmoothedBaseVol = Mathf.Lerp(rig.SmoothedBaseVol, baseLevel * envGain, volSmooth);
            rig.SmoothedLoadVol = Mathf.Lerp(rig.SmoothedLoadVol, loadLevel * envGain, volSmooth);
            rig.SmoothedBasePitch = Mathf.Lerp(rig.SmoothedBasePitch, targetBasePitch, paramSmooth);
            rig.SmoothedLoadPitch = Mathf.Lerp(rig.SmoothedLoadPitch, targetLoadPitch, paramSmooth);
            rig.SmoothedCutoff = Mathf.Lerp(rig.SmoothedCutoff, targetCutoff, 1f - Mathf.Exp(-dt * 5.0f));

            rig.BaseSrc.volume = rig.SmoothedBaseVol;
            rig.BaseSrc.pitch = rig.SmoothedBasePitch;
            rig.LoadSrc.volume = rig.SmoothedLoadVol;
            rig.LoadSrc.pitch = rig.SmoothedLoadPitch;
            if (rig.BaseLowPass != null) rig.BaseLowPass.cutoffFrequency = rig.SmoothedCutoff;
            if (rig.LoadLowPass != null) rig.LoadLowPass.cutoffFrequency = rig.SmoothedCutoff;

            if (rig.SmoothedBaseVol > 0.0008f)
            {
                if (!rig.BaseSrc.isPlaying) rig.BaseSrc.Play();
            }
            else if (rig.BaseSrc.isPlaying)
            {
                rig.BaseSrc.Stop();
            }

            if (rig.SmoothedLoadVol > 0.0008f)
            {
                if (!rig.LoadSrc.isPlaying) rig.LoadSrc.Play();
            }
            else if (rig.LoadSrc.isPlaying)
            {
                rig.LoadSrc.Stop();
            }
        }

        private static void UpdateLocateBeaconPing(Vector3 listenerPos, float listenerPressure, float masterVol)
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

            Vector3 center = targetRack.transform.position + Vector3.up * 1.15f;
            if ((center - listenerPos).sqrMagnitude > LocateMaxHearDistSq) return;

            float rackPressure = GetRackPressureKpa(targetRack);
            float pressureGain = ComputePressureGain(rackPressure, listenerPressure);
            if (pressureGain <= 0.04f) return;

            _locatePingCooldown = 1.15f;
            PlayLocatePingAt(center, 0.28f * masterVol * pressureGain, listenerPos, pressureGain, targetRack);
        }

        private static void PlayOneShotAt(
            Vector3 pos, AudioClip clip, float volume, float pitch, Vector3 listenerPos, float pressureGain, MsrRack12U rack = null)
        {
            if (_oneShotSrc == null || clip == null || volume <= 0.001f) return;
            bool occ = IsOccluded(listenerPos, pos, rack);
            _oneShotSrc.transform.position = pos;
            _oneShotSrc.volume = 1f; // PlayOneShot scales by AudioSource.volume!
            _oneShotSrc.pitch = pitch;
            if (_oneShotLowPass != null)
            {
                float cut = pressureGain < 0.99f ? Mathf.Lerp(320f, 10000f, pressureGain) : 22000f;
                if (occ) cut = Mathf.Min(cut, 550f);
                _oneShotLowPass.cutoffFrequency = cut;
            }
            _oneShotSrc.PlayOneShot(clip, Mathf.Clamp01(volume * (occ ? 0.42f : 1.0f)));
        }

        private static void PlayLocatePingAt(
            Vector3 pos, float volume, Vector3 listenerPos, float pressureGain, MsrRack12U rack)
        {
            if (_locateSrc == null || _clipLocatePing == null || volume <= 0.001f) return;
            bool occ = IsOccluded(listenerPos, pos, rack);
            _locateSrc.transform.position = pos;
            _locateSrc.volume = 1f; // PlayOneShot scales by AudioSource.volume!
            _locateSrc.pitch = 1f;
            if (_locateLowPass != null)
            {
                float cut = pressureGain < 0.99f ? Mathf.Lerp(450f, 12000f, pressureGain) : 22000f;
                if (occ) cut = Mathf.Min(cut, 950f); // Gently muffled through walls/airlocks so still traceable
                _locateLowPass.cutoffFrequency = cut;
            }
            _locateSrc.PlayOneShot(_clipLocatePing, Mathf.Clamp01(volume * (occ ? 0.55f : 1.0f)));
        }

        private static VoiceRig FindOrClaimVoice(long rackId, Vector3 rackCenter)
        {
            // 1. Reuse existing voice for this exact rack (even if it was just starting to fade out!)
            for (int v = 0; v < PoolSize; v++)
            {
                if (Voices[v].AssignedRackId == rackId)
                {
                    Voices[v].FadingOut = false;
                    return Voices[v];
                }
            }

            // 2. Claim a completely silent idle voice slot (zero click, zero teleport!)
            VoiceRig bestFree = null;
            for (int v = 0; v < PoolSize; v++)
            {
                if (Voices[v].AssignedRackId == 0L)
                {
                    bestFree = Voices[v];
                    break;
                }
            }

            // 3. Emergency fallback (e.g., player sprinting fast past 15 racks): steal quietest fading-out slot
            if (bestFree == null)
            {
                float lowest = float.MaxValue;
                for (int v = 0; v < PoolSize; v++)
                {
                    if (!Voices[v].FadingOut) continue;
                    float total = Voices[v].SmoothedBaseVol + Voices[v].SmoothedLoadVol;
                    if (total < lowest)
                    {
                        lowest = total;
                        bestFree = Voices[v];
                    }
                }
                if (bestFree != null)
                    StopVoiceClean(bestFree);
            }

            if (bestFree != null)
            {
                bestFree.AssignedRackId = rackId;
                bestFree.FadingOut = false;
                bestFree.NextOcclusionCheck = 0f;
                bestFree.SmoothedBaseVol = 0f;
                bestFree.SmoothedLoadVol = 0f;
                bestFree.SmoothedOccGain = 1f;
                bestFree.Root.transform.position = rackCenter;

                // Deterministic start phase offset while stopped at volume=0 so adjacent racks never comb-filter
                float phase = DeterministicHash01(rackId, 97);
                if (_clipBaseHum != null && !bestFree.BaseSrc.isPlaying)
                {
                    bestFree.BaseSrc.volume = 0f;
                    bestFree.BaseSrc.time = phase * (_clipBaseHum.length * 0.94f);
                    bestFree.BaseSrc.Play();
                }
                if (_clipLoadAirflow != null && !bestFree.LoadSrc.isPlaying)
                {
                    bestFree.LoadSrc.volume = 0f;
                    bestFree.LoadSrc.time = ((phase + 0.37f) % 1f) * (_clipLoadAirflow.length * 0.94f);
                }
            }
            return bestFree;
        }

        private static void StopVoiceClean(VoiceRig rig)
        {
            rig.AssignedRackId = 0L;
            rig.FadingOut = false;
            rig.SmoothedBaseVol = 0f;
            rig.SmoothedLoadVol = 0f;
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

        private static void EnsureInitialized()
        {
            if (_initialized) return;

            try
            {
                int sr = RackAudioSynth.DefaultSampleRate;
                _clipBaseHum = BuildClip("Msr_RackBaseHum", RackAudioSynth.GenerateRackBaseHum(sr, 5.0f), sr);
                _clipLoadAirflow = BuildClip("Msr_RackLoadAirflow", RackAudioSynth.GenerateRackLoadAirflow(sr, 5.0f), sr);
                _clipPowerOn = BuildClip("Msr_RackPowerOn", RackAudioSynth.GenerateRackPowerOn(sr), sr);
                _clipLocatePing = BuildClip("Msr_RackLocatePing", RackAudioSynth.GenerateLocatePing(sr), sr);

                _audioRoot = new GameObject("MsrRackAudioPool");
                UnityEngine.Object.DontDestroyOnLoad(_audioRoot);

                _cachedMixerGroup = ResolveStationeersMixerGroup();

                for (int i = 0; i < PoolSize; i++)
                {
                    var voiceGo = new GameObject($"MsrRackVoice_{i}");
                    voiceGo.transform.SetParent(_audioRoot.transform, worldPositionStays: false);

                    // Separate child GameObjects per AudioSource so each has its own dedicated AudioLowPassFilter
                    var baseGo = new GameObject("BaseHum");
                    baseGo.transform.SetParent(voiceGo.transform, worldPositionStays: false);
                    AudioSource baseSrc = ConfigureSpatialSource(baseGo.AddComponent<AudioSource>(), _clipBaseHum, loop: true, minDist: 1.0f, maxDist: MaxHearDistance);
                    var baseLp = baseGo.AddComponent<AudioLowPassFilter>();
                    baseLp.cutoffFrequency = 18000f;
                    baseLp.lowpassResonanceQ = 0.85f;

                    var loadGo = new GameObject("LoadAirflow");
                    loadGo.transform.SetParent(voiceGo.transform, worldPositionStays: false);
                    AudioSource loadSrc = ConfigureSpatialSource(loadGo.AddComponent<AudioSource>(), _clipLoadAirflow, loop: true, minDist: 1.0f, maxDist: MaxHearDistance);
                    var loadLp = loadGo.AddComponent<AudioLowPassFilter>();
                    loadLp.cutoffFrequency = 18000f;
                    loadLp.lowpassResonanceQ = 0.85f;

                    Voices[i] = new VoiceRig
                    {
                        Root = voiceGo,
                        BaseSrc = baseSrc,
                        LoadSrc = loadSrc,
                        BaseLowPass = baseLp,
                        LoadLowPass = loadLp
                    };
                }

                var oneShotGo = new GameObject("MsrRackOneShot");
                oneShotGo.transform.SetParent(_audioRoot.transform, worldPositionStays: false);
                _oneShotSrc = ConfigureSpatialSource(oneShotGo.AddComponent<AudioSource>(), null, loop: false, minDist: 1.4f, maxDist: 14f);
                _oneShotSrc.volume = 1f;
                _oneShotLowPass = oneShotGo.AddComponent<AudioLowPassFilter>();
                _oneShotLowPass.cutoffFrequency = 22000f;

                var locateGo = new GameObject("MsrRackLocateBeacon");
                locateGo.transform.SetParent(_audioRoot.transform, worldPositionStays: false);
                _locateSrc = ConfigureSpatialSource(locateGo.AddComponent<AudioSource>(), null, loop: false, minDist: 2.0f, maxDist: LocateMaxHearDistance);
                _locateSrc.volume = 1f;
                _locateSrc.spread = 30f; // Clearer 3D directionality so you can follow the beacon by ear
                _locateSrc.SetCustomCurve(AudioSourceCurveType.CustomRolloff, new AnimationCurve(
                    new Keyframe(0f, 1.0f, 0f, -1.2f),
                    new Keyframe(0.25f, 0.65f, -1.0f, -0.9f),
                    new Keyframe(0.60f, 0.28f, -0.7f, -0.6f),
                    new Keyframe(1f, 0f, -0.35f, 0f)));
                _locateLowPass = locateGo.AddComponent<AudioLowPassFilter>();
                _locateLowPass.cutoffFrequency = 22000f;

                _initialized = true;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[ModularServerRack] Rack audio initialization failed: {ex.Message}");
            }
        }

        private static AudioClip BuildClip(string name, float[] pcm, int sampleRate)
        {
            AudioClip clip = AudioClip.Create(name, pcm.Length, 1, sampleRate, stream: false);
            clip.SetData(pcm, 0);
            return clip;
        }

        private static AudioSource ConfigureSpatialSource(AudioSource src, AudioClip clip, bool loop, float minDist, float maxDist)
        {
            src.clip = clip;
            src.loop = loop;
            src.playOnAwake = false;
            src.volume = 0f;
            src.pitch = 1f;
            src.spatialBlend = 1f; // Full 3D directional positioning
            src.rolloffMode = AudioRolloffMode.Custom;
            src.minDistance = minDist;
            src.maxDistance = maxDist;
            src.dopplerLevel = 0f;
            src.spread = 55f; // Wider stereo spread prevents abrupt L/R jump when brushing right past a rack
            src.priority = 160;
            // Stationeers-calibrated intimate rolloff (gentle near rack, drops naturally across the room)
            src.SetCustomCurve(AudioSourceCurveType.CustomRolloff, new AnimationCurve(
                new Keyframe(0f, 1.0f, 0f, -2.2f),
                new Keyframe(0.18f, 0.56f, -1.6f, -1.2f),
                new Keyframe(0.45f, 0.22f, -0.65f, -0.50f),
                new Keyframe(0.75f, 0.065f, -0.30f, -0.22f),
                new Keyframe(1f, 0f, -0.15f, 0f)));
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
            if (_oneShotSrc != null) _oneShotSrc.outputAudioMixerGroup = _cachedMixerGroup;
            if (_locateSrc != null) _locateSrc.outputAudioMixerGroup = _cachedMixerGroup;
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
        }

        private static Vector3 GetListenerPosition()
        {
            try
            {
                if (CameraController.Instance != null)
                    return CameraController.Instance.MainCameraPosition;
            }
            catch { }
            Camera cam = Camera.main;
            return cam != null ? cam.transform.position : Vector3.zero;
        }

        private static float GetListenerPressureKpa(Vector3 listenerPos)
        {
            try
            {
                Atmosphere atm = InventoryManager.Parent?.WorldAtmosphere;
                if (atm == null)
                    atm = GridController.World?.AtmosphericsController?.SampleGlobalAtmosphere(new WorldGrid(listenerPos));
                if (atm == null) return 0f;
                float p = (float)atm.PressureGassesAndLiquids.ToDouble();
                return float.IsNaN(p) || float.IsInfinity(p) ? 0f : Mathf.Max(0f, p);
            }
            catch
            {
                return 101.3f;
            }
        }

        private static float GetRackPressureKpa(MsrRack12U rack)
        {
            if (rack == null) return 0f;
            float p = rack.Thermal.AmbientPressureKpa;
            if (p > 0.1f) return p;
            try
            {
                Atmosphere atm = GridController.World?.AtmosphericsController?.SampleGlobalAtmosphere(rack.WorldGrid);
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

        private static bool IsOccluded(Vector3 listenerPos, Vector3 rackCenter, MsrRack12U rack = null)
        {
            // Check sealed-room separation first (handles glass windows & closed airlock doors naturally)
            try
            {
                if (rack != null && InventoryManager.ParentHuman != null && RoomController.World != null)
                {
                    Room rackRoom = RoomController.World.GetRoom(rack.WorldGrid);
                    Room listenerRoom = InventoryManager.ParentHuman.Room;
                    if (rackRoom != listenerRoom)
                        return true;
                }
            }
            catch { }

            int mask = GameAudioSource.OcclusionLayerMask;
            if (mask == 0) return false;
            Vector3 dir = rackCenter - listenerPos;
            float dist = dir.magnitude;
            if (dist <= 0.75f) return false;

            // Ignore neighboring racks/servers so walking down an aisle never flickers occlusion!
            if (Physics.Raycast(listenerPos, dir / dist, out RaycastHit hit, dist - 0.55f, mask, QueryTriggerInteraction.Ignore))
            {
                Thing hitThing = Thing.Find(hit.collider);
                if (hitThing is MsrRack12U || hitThing is MsrRackUnit)
                    return false;
                return true;
            }
            return false;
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
