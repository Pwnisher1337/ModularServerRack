using System;
using System.IO;

namespace ProcMeshKit
{
    /// <summary>
    /// Zero-dependency procedural DSP audio synthesizer modeled after real modern enterprise 12U server racks:
    ///   - Uses cascaded high-Q resonant pink-noise fan bands (physical aerodynamic blade-pass width,
    ///     not razor-sharp synth/organ sine chords and not broad hissy white noise) with circular envelope
    ///     stabilization (zero ocean-wave swells, zero helicopter blade chop).
    ///   - RackBaseHum:     Subtle, silky, calm modern datacenter cabinet hum (~180-680 Hz warm resonant
    ///                      multi-fan whir + gentle 120 Hz PSU warmth + whisper-quiet velvet airflow).
    ///   - RackLoadAirflow: Smooth, slightly higher-pitched cooling ramp (~290-980 Hz) as Compute/GPU load
    ///                      or temperature rises — clearly alive yet warm and non-fatiguing.
    ///   - RackPowerOn:     Sine-free aerodynamic multi-fan POST spin-up, crest & settle (~2.75-2.95 s).
    ///   - RackLocatePing:  Gentle warm dual-tone UID beacon chime (587 Hz + 880 Hz).
    /// </summary>
    public static class RackAudioSynth
    {
        public const int DefaultSampleRate = 44100;

        private static readonly float[] VariantFreqScales = { 0.942f, 0.966f, 0.988f, 1.000f, 1.019f, 1.039f, 1.061f, 0.954f };

        private static float GetVariantFreqScale(int variant)
        {
            return VariantFreqScales[Math.Abs(variant) % VariantFreqScales.Length];
        }

        /// <summary>
        /// Seamless loop for an idling / lightly loaded 12U Server Rack.
        /// Subtle, silky, organic server-room hum — zero white-noise roar, zero chopper chop, zero beating sines.
        /// Pass different <paramref name="variant"/> indices (0..7) to produce acoustically uncorrelated clips
        /// with soft perforated-bezel air for close-up distance presence.
        /// </summary>
        public static float[] GenerateRackBaseHum(int sampleRate = DefaultSampleRate, float loopSeconds = 5.0f, int variant = 0)
        {
            int n = Math.Max(sampleRate, (int)Math.Round(sampleRate * loopSeconds));
            int xfade = Math.Min(n / 4, (int)Math.Round(sampleRate * 0.50f));
            int rawLen = n + xfade;

            int vSeed = Math.Abs(variant) * 17903;
            float fScale = GetVariantFreqScale(variant);

            // 1. Physical aerodynamic fan-whir resonances (soft-Q bandpassed pink noise):
            //    Uncorrelated per variant so adjacent racks never comb-filter or beat!
            float[] fanBand1 = MakeResonantFanBand(sampleRate, rawLen, n, xfade, seed: 11171 + vSeed, centerHz: 192f * fScale, q: 4.8f, targetRms: 0.070f);
            float[] fanBand2 = MakeResonantFanBand(sampleRate, rawLen, n, xfade, seed: 22307 + vSeed, centerHz: 282f * fScale, q: 5.4f, targetRms: 0.066f);
            float[] fanBand3 = MakeResonantFanBand(sampleRate, rawLen, n, xfade, seed: 33413 + vSeed, centerHz: 408f * fScale, q: 5.8f, targetRms: 0.050f);
            float[] fanBand4 = MakeResonantFanBand(sampleRate, rawLen, n, xfade, seed: 44531 + vSeed, centerHz: 565f * fScale, q: 6.2f, targetRms: 0.030f);

            // 2. Whisper-soft silky pink airflow bed + soft perforated-bezel air for close-up proximity texture
            float[] airLoop = MakeFilteredPinkLoop(
                sampleRate, rawLen, n, xfade, seed: 55609 + vSeed,
                hpHz: 155f, lpHz: 760f, secondLpHz: 940f,
                notchHz: 0f, notchQ: 0f, notchDb: 0f, smoothSec: 0.06f, targetRms: 0.045f);
            float[] bezelAir = MakeFilteredPinkLoop(
                sampleRate, rawLen, n, xfade, seed: 66713 + vSeed,
                hpHz: 1150f, lpHz: 4200f, secondLpHz: 0f,
                notchHz: 2900f, notchQ: 1.8f, notchDb: -4.0f, smoothSec: 0.06f, targetRms: 0.015f);

            // 3. Soft low-end PSU warmth (bandlimited pink warmth only — zero pure motor sines that beat across aisles!)
            float[] psuWarmth = MakeResonantFanBand(sampleRate, rawLen, n, xfade, seed: 19301 + vSeed, centerHz: 118f, q: 5.5f, targetRms: 0.032f);

            float[] output = new float[n];
            for (int i = 0; i < n; i++)
            {
                double core = psuWarmth[i];
                double whir = fanBand1[i] + fanBand2[i] + fanBand3[i] + fanBand4[i];
                output[i] = SoftLimit((float)((core + whir + airLoop[i] + bezelAir[i]) * 1.12));
            }

            ApplyBiquadCircular(output, Biquad.HighPass(sampleRate, 82f, 0.707f));
            ApplyBiquadCircular(output, Biquad.PeakingEq(sampleRate, 280f, 1.35f, -3.2f));
            ApplyBiquadCircular(output, Biquad.LowPass(sampleRate, 4400f, 0.707f));
            NormalizePeak(output, targetPeak: 0.46f); // Calm, subtle idle level with close-up bezel air
            return output;
        }

        /// <summary>
        /// Seamless loop layered in as Rack Compute/GPU load or chassis temperature climbs.
        /// Pure aerodynamic higher-RPM resonant cooling whir + controlled pressurized duct air + close bezel air.
        /// </summary>
        public static float[] GenerateRackLoadAirflow(int sampleRate = DefaultSampleRate, float loopSeconds = 5.0f, int variant = 0)
        {
            int n = Math.Max(sampleRate, (int)Math.Round(sampleRate * loopSeconds));
            int xfade = Math.Min(n / 4, (int)Math.Round(sampleRate * 0.50f));
            int rawLen = n + xfade;

            int vSeed = Math.Abs(variant) * 23819;
            float fScale = GetVariantFreqScale(variant);

            // 1. Higher-RPM resonant PWM fan bands (pure finite-width aerodynamic whir — zero beating sines!)
            float[] pwm1 = MakeResonantFanBand(sampleRate, rawLen, n, xfade, seed: 61121 + vSeed, centerHz: 315f * fScale, q: 4.6f, targetRms: 0.076f);
            float[] pwm2 = MakeResonantFanBand(sampleRate, rawLen, n, xfade, seed: 72253 + vSeed, centerHz: 465f * fScale, q: 5.2f, targetRms: 0.074f);
            float[] pwm3 = MakeResonantFanBand(sampleRate, rawLen, n, xfade, seed: 83389 + vSeed, centerHz: 660f * fScale, q: 5.6f, targetRms: 0.056f);
            float[] pwm4 = MakeResonantFanBand(sampleRate, rawLen, n, xfade, seed: 94477 + vSeed, centerHz: 910f * fScale, q: 6.0f, targetRms: 0.032f);

            // 2. Smooth controlled pressurized duct air + close-up high-RPM bezel air (carved against whistle fatigue)
            float[] airLoop = MakeFilteredPinkLoop(
                sampleRate, rawLen, n, xfade, seed: 44197 + vSeed,
                hpHz: 260f, lpHz: 1220f, secondLpHz: 1520f,
                notchHz: 0f, notchQ: 0f, notchDb: 0f, smoothSec: 0.05f, targetRms: 0.074f);
            float[] bezelRush = MakeFilteredPinkLoop(
                sampleRate, rawLen, n, xfade, seed: 88117 + vSeed,
                hpHz: 1300f, lpHz: 4800f, secondLpHz: 0f,
                notchHz: 2950f, notchQ: 1.7f, notchDb: -4.2f, smoothSec: 0.05f, targetRms: 0.026f);

            float[] output = new float[n];
            for (int i = 0; i < n; i++)
            {
                double whir = pwm1[i] + pwm2[i] + pwm3[i] + pwm4[i];
                output[i] = SoftLimit((float)((whir + airLoop[i] + bezelRush[i]) * 1.15));
            }

            ApplyBiquadCircular(output, Biquad.HighPass(sampleRate, 140f, 0.707f));
            ApplyBiquadCircular(output, Biquad.PeakingEq(sampleRate, 290f, 1.35f, -3.4f));
            ApplyBiquadCircular(output, Biquad.LowPass(sampleRate, 5000f, 0.707f));
            NormalizePeak(output, targetPeak: 0.62f);
            return output;
        }

        /// <summary>
        /// Seamless 6.0 s diffused datacenter room ambience bed (warm low-mid acoustic wash, 90-780 Hz)
        /// used for the Room Acoustic Bed layer so standing 8-24 m away clearly conveys room scale,
        /// load ramps, and thermal activity without sharp localization artifacts.
        /// </summary>
        public static float[] GenerateRoomAmbienceBed(int sampleRate = DefaultSampleRate, float loopSeconds = 6.0f)
        {
            int n = Math.Max(sampleRate, (int)Math.Round(sampleRate * loopSeconds));
            int xfade = Math.Min(n / 4, (int)Math.Round(sampleRate * 0.60f));
            int rawLen = n + xfade;

            // Broad, low-Q diffused hall resonance (sounds like a whole room of racks blending in air)
            float[] hallLow  = MakeResonantFanBand(sampleRate, rawLen, n, xfade, seed: 31193, centerHz: 148f, q: 3.2f, targetRms: 0.068f);
            float[] hallMid1 = MakeResonantFanBand(sampleRate, rawLen, n, xfade, seed: 42197, centerHz: 260f, q: 3.8f, targetRms: 0.060f);
            float[] hallMid2 = MakeResonantFanBand(sampleRate, rawLen, n, xfade, seed: 53201, centerHz: 425f, q: 4.5f, targetRms: 0.044f);

            float[] roomAir = GeneratePinkNoise(rawLen, seed: 64217);
            ApplyBiquad(roomAir, Biquad.HighPass(sampleRate, 110f, 0.707f));
            ApplyBiquad(roomAir, Biquad.LowPass(sampleRate, 720f, 0.707f));
            ApplyBiquad(roomAir, Biquad.LowPass(sampleRate, 880f, 0.707f));
            float[] airLoop = CrossfadeToSeamlessLoop(roomAir, n, xfade);
            StabilizeEnvelope(airLoop, sampleRate, smoothSec: 0.08f, strength: 0.96f);
            NormalizeRms(airLoop, targetRms: 0.056f);

            float[] output = new float[n];
            for (int i = 0; i < n; i++)
                output[i] = SoftLimit((float)((hallLow[i] + hallMid1[i] + hallMid2[i] + airLoop[i]) * 1.10));

            ApplyBiquadCircular(output, Biquad.HighPass(sampleRate, 75f, 0.707f));
            ApplyBiquadCircular(output, Biquad.LowPass(sampleRate, 860f, 0.707f));
            NormalizePeak(output, targetPeak: 0.50f);
            return output;
        }

        /// <summary>
        /// Seamless 6.0 s diffused low-Q hall airflow wash (110-1,050 Hz) for the Room Bed under load,
        /// free of narrowband local-fan peaks so it never comb-filters against local 3D rack voices.
        /// </summary>
        public static float[] GenerateRoomLoadWash(int sampleRate = DefaultSampleRate, float loopSeconds = 6.0f)
        {
            int n = Math.Max(sampleRate, (int)Math.Round(sampleRate * loopSeconds));
            int xfade = Math.Min(n / 4, (int)Math.Round(sampleRate * 0.60f));
            int rawLen = n + xfade;

            float[] washLow  = MakeResonantFanBand(sampleRate, rawLen, n, xfade, seed: 71317, centerHz: 195f, q: 2.6f, targetRms: 0.062f);
            float[] washMid1 = MakeResonantFanBand(sampleRate, rawLen, n, xfade, seed: 82421, centerHz: 335f, q: 3.0f, targetRms: 0.058f);
            float[] washMid2 = MakeResonantFanBand(sampleRate, rawLen, n, xfade, seed: 93529, centerHz: 545f, q: 3.4f, targetRms: 0.044f);

            float[] hallAir = GeneratePinkNoise(rawLen, seed: 54631);
            ApplyBiquad(hallAir, Biquad.HighPass(sampleRate, 135f, 0.707f));
            ApplyBiquad(hallAir, Biquad.LowPass(sampleRate, 920f, 0.707f));
            ApplyBiquad(hallAir, Biquad.LowPass(sampleRate, 1120f, 0.707f));
            float[] airLoop = CrossfadeToSeamlessLoop(hallAir, n, xfade);
            StabilizeEnvelope(airLoop, sampleRate, smoothSec: 0.08f, strength: 0.96f);
            NormalizeRms(airLoop, targetRms: 0.064f);

            float[] output = new float[n];
            for (int i = 0; i < n; i++)
                output[i] = SoftLimit((float)((washLow[i] + washMid1[i] + washMid2[i] + airLoop[i]) * 1.08));

            ApplyBiquadCircular(output, Biquad.HighPass(sampleRate, 95f, 0.707f));
            ApplyBiquadCircular(output, Biquad.LowPass(sampleRate, 1060f, 0.707f));
            NormalizePeak(output, targetPeak: 0.50f);
            return output;
        }

        /// <summary>
        /// Interleaved stereo seamless base room ambience bed (6.7 s coprime loop): decorrelated L/R HVAC plenum
        /// rush and low-mid fan wash, mud-carved at 285 Hz, anchored with a subtle center 60 Hz mains/transformer hum.
        /// </summary>
        public static float[] GenerateRoomAmbienceBedStereo(int sampleRate = DefaultSampleRate, float loopSeconds = 6.7f)
        {
            int n = Math.Max(sampleRate, (int)Math.Round(sampleRate * loopSeconds));
            int xfade = Math.Min(n / 4, (int)Math.Round(sampleRate * 0.65f));
            int rawLen = n + xfade;
            double period = (double)n / sampleRate;

            float[][] ch = new float[2][];
            for (int c = 0; c < 2; c++)
            {
                int s = c * 97813;
                float[] hallLow  = MakeResonantFanBand(sampleRate, rawLen, n, xfade, seed: 31193 + s, centerHz: 145f, q: 3.0f, targetRms: 0.068f);
                float[] hallMid1 = MakeResonantFanBand(sampleRate, rawLen, n, xfade, seed: 42197 + s, centerHz: 255f, q: 3.6f, targetRms: 0.060f);
                float[] hallMid2 = MakeResonantFanBand(sampleRate, rawLen, n, xfade, seed: 53201 + s, centerHz: 420f, q: 4.2f, targetRms: 0.044f);
                float[] airLoop = MakeFilteredPinkLoop(
                    sampleRate, rawLen, n, xfade, seed: 64217 + s,
                    hpHz: 105f, lpHz: 760f, secondLpHz: 920f,
                    notchHz: 0f, notchQ: 0f, notchDb: 0f, smoothSec: 0.08f, targetRms: 0.058f);

                float[] buf = new float[n];
                for (int i = 0; i < n; i++)
                    buf[i] = SoftLimit((float)((hallLow[i] + hallMid1[i] + hallMid2[i] + airLoop[i]) * 1.08));

                ApplyBiquadCircular(buf, Biquad.HighPass(sampleRate, 72f, 0.707f));
                ApplyBiquadCircular(buf, Biquad.PeakingEq(sampleRate, 285f, 1.3f, -3.5f));
                ApplyBiquadCircular(buf, Biquad.LowPass(sampleRate, 960f, 0.707f));
                ch[c] = buf;
            }

            double f60 = SnapToLoopHz(60.0, period);
            double f120 = SnapToLoopHz(120.0, period);
            double f180 = SnapToLoopHz(180.0, period);

            float[] stereo = new float[n * 2];
            for (int i = 0; i < n; i++)
            {
                double t = (double)i / sampleRate;
                double w = 2.0 * Math.PI * t;
                double mains = 0.015 * Math.Sin(w * f60) + 0.0065 * Math.Sin(w * f120 + 0.6) + 0.0022 * Math.Sin(w * f180 + 1.1);
                float l = ch[0][i];
                float r = ch[1][i];
                stereo[i * 2] = 0.86f * l + 0.14f * r + (float)mains;
                stereo[i * 2 + 1] = 0.86f * r + 0.14f * l + (float)mains;
            }
            NormalizePeak(stereo, targetPeak: 0.48f);
            return stereo;
        }

        /// <summary>
        /// Interleaved stereo diffused load wash (8.3 s coprime loop): broad low-Q cooling-aisle rush with
        /// 300 Hz mud carving; incommensurate with the base bed so combined loops run ~55 s without obvious cycle.
        /// </summary>
        public static float[] GenerateRoomLoadWashStereo(int sampleRate = DefaultSampleRate, float loopSeconds = 8.3f)
        {
            int n = Math.Max(sampleRate, (int)Math.Round(sampleRate * loopSeconds));
            int xfade = Math.Min(n / 4, (int)Math.Round(sampleRate * 0.65f));
            int rawLen = n + xfade;

            float[][] ch = new float[2][];
            for (int c = 0; c < 2; c++)
            {
                int s = c * 104729;
                float[] washLow  = MakeResonantFanBand(sampleRate, rawLen, n, xfade, seed: 71317 + s, centerHz: 190f, q: 2.5f, targetRms: 0.062f);
                float[] washMid1 = MakeResonantFanBand(sampleRate, rawLen, n, xfade, seed: 82421 + s, centerHz: 335f, q: 2.9f, targetRms: 0.058f);
                float[] washMid2 = MakeResonantFanBand(sampleRate, rawLen, n, xfade, seed: 93529 + s, centerHz: 550f, q: 3.3f, targetRms: 0.044f);
                float[] airLoop = MakeFilteredPinkLoop(
                    sampleRate, rawLen, n, xfade, seed: 54631 + s,
                    hpHz: 135f, lpHz: 1020f, secondLpHz: 1200f,
                    notchHz: 0f, notchQ: 0f, notchDb: 0f, smoothSec: 0.08f, targetRms: 0.064f);

                float[] buf = new float[n];
                for (int i = 0; i < n; i++)
                    buf[i] = SoftLimit((float)((washLow[i] + washMid1[i] + washMid2[i] + airLoop[i]) * 1.08));

                ApplyBiquadCircular(buf, Biquad.HighPass(sampleRate, 92f, 0.707f));
                ApplyBiquadCircular(buf, Biquad.PeakingEq(sampleRate, 300f, 1.3f, -3.5f));
                ApplyBiquadCircular(buf, Biquad.LowPass(sampleRate, 1220f, 0.707f));
                ch[c] = buf;
            }

            float[] stereo = new float[n * 2];
            for (int i = 0; i < n; i++)
            {
                float l = ch[0][i];
                float r = ch[1][i];
                stereo[i * 2] = 0.88f * l + 0.12f * r;
                stereo[i * 2 + 1] = 0.88f * r + 0.12f * l;
            }
            NormalizePeak(stereo, targetPeak: 0.48f);
            return stereo;
        }

        private static float[] BuildFanNoiseBand(
            int sampleRate, int count, int seed,
            float centerHz, float q, float smoothSec, float targetRms)
        {
            float[] buf = GeneratePinkNoise(count, seed);
            ApplyBiquad(buf, Biquad.BandPass(sampleRate, centerHz, q));
            StabilizeEnvelope(buf, sampleRate, smoothSec, 0.90f);
            NormalizeRms(buf, targetRms);
            return buf;
        }

        /// <summary>Multi-stage aerodynamic PWM fan spool-up, cooling plateau, and coast-down (~3.8-4.4 s).</summary>
        public static float[] GenerateFanStepSwell(int sampleRate = DefaultSampleRate, int variant = 0)
        {
            int v = Math.Abs(variant);
            float dur = 3.80f + (v % 2) * 0.60f;
            int n = (int)Math.Round(sampleRate * dur);
            int seed = 52813 + v * 6131;

            float[] bandLo = BuildFanNoiseBand(sampleRate, n, seed, 265f + (v % 2) * 18f, 3.0f, 0.06f, 0.14f);
            float[] bandMid = BuildFanNoiseBand(sampleRate, n, seed + 19, 395f + (v % 2) * 24f, 3.4f, 0.06f, 0.17f);
            float[] bandHi = BuildFanNoiseBand(sampleRate, n, seed + 41, 545f + (v % 2) * 30f, 3.8f, 0.05f, 0.16f);

            float[] ductRush = GeneratePinkNoise(n, seed + 67);
            ApplyBiquad(ductRush, Biquad.HighPass(sampleRate, 420f, 0.707f));
            ApplyBiquad(ductRush, Biquad.LowPass(sampleRate, 1950f, 0.707f));
            StabilizeEnvelope(ductRush, sampleRate, 0.06f, 0.90f);
            NormalizeRms(ductRush, 0.13f);

            float[] output = new float[n];
            double coastSpan = dur - 2.45;
            for (int i = 0; i < n; i++)
            {
                double t = (double)i / sampleRate;
                double speed = t < 1.15
                    ? 0.5 - 0.5 * Math.Cos(Math.PI * (t / 1.15))
                    : (t < 2.45
                        ? 1.0 - 0.04 * (0.5 - 0.5 * Math.Cos(Math.PI * ((t - 1.15) / 1.30)))
                        : 0.5 + 0.5 * Math.Cos(Math.PI * Math.Min(1.0, (t - 2.45) / coastSpan)));

                double fadeIn = t < 0.45 ? 0.5 - 0.5 * Math.Cos(Math.PI * (t / 0.45)) : 1.0;
                double fadeOut = t > (dur - 0.65)
                    ? 0.5 + 0.5 * Math.Cos(Math.PI * Math.Min(1.0, (t - (dur - 0.65)) / 0.65))
                    : 1.0;
                double env = fadeIn * fadeOut * (0.28 + 0.72 * speed);

                double wLo = 0.70 * (1.0 - 0.60 * speed);
                double wMid = 1.15 * Math.Sin(0.75 * Math.PI * speed);
                double wHi = 0.20 * speed + 0.95 * speed * speed;
                double wRush = 0.25 * speed + 0.85 * speed * speed;

                double mix = wLo * bandLo[i] + wMid * bandMid[i] + wHi * bandHi[i] + wRush * ductRush[i];
                output[i] = SoftLimit((float)(mix * env));
            }

            ApplyBiquad(output, Biquad.HighPass(sampleRate, 155f, 0.707f));
            ApplyBiquad(output, Biquad.PeakingEq(sampleRate, 290f, 1.3f, -2.5f));
            ApplyBiquad(output, Biquad.LowPass(sampleRate, 2600f, 0.707f));
            NormalizePeak(output, targetPeak: 0.54f);
            return output;
        }

        /// <summary>Subtle warm sheet-metal thermal expansion micro-tick (~0.15 s).</summary>
        public static float[] GenerateChassisMicroTick(int sampleRate = DefaultSampleRate, int variant = 0)
        {
            float dur = 0.15f;
            int n = (int)Math.Round(sampleRate * dur);
            float f1 = 520f + (variant % 2) * 65f;
            float f2 = 1680f - (variant % 2) * 140f;

            float[] output = new float[n];
            for (int i = 0; i < n; i++)
            {
                double t = (double)i / sampleRate;
                double att = t < 0.0006 ? t / 0.0006 : 1.0;
                double body = 0.50 * Math.Sin(2.0 * Math.PI * f1 * t) * Math.Exp(-t / 0.016);
                double ping = 0.55 * Math.Sin(2.0 * Math.PI * f2 * t) * Math.Exp(-t / 0.0052);
                output[i] = SoftLimit((float)((body + ping) * att));
            }

            ApplyCabinetReflection(output, sampleRate);
            ApplyBiquad(output, Biquad.HighPass(sampleRate, 180f, 0.707f));
            ApplyBiquad(output, Biquad.LowPass(sampleRate, 3400f, 0.707f));
            NormalizePeak(output, targetPeak: 0.44f);
            return output;
        }

        /// <summary>Gentle dual-pip BMC thermal status chirp (~0.24 s) reserved for hot/faulted racks.</summary>
        public static float[] GenerateThermalWarningChirp(int sampleRate = DefaultSampleRate)
        {
            float dur = 0.24f;
            int n = (int)Math.Round(sampleRate * dur);
            float[] output = new float[n];

            for (int i = 0; i < n; i++)
            {
                double t = (double)i / sampleRate;
                double s = 0.0;
                if (t < 0.075)
                {
                    double u = t / 0.075;
                    double env = Math.Sin(Math.PI * u);
                    s = Math.Sin(2.0 * Math.PI * 1046.5 * t) * env;
                }
                else if (t >= 0.115 && t < 0.195)
                {
                    double dt = t - 0.115;
                    double u = dt / 0.080;
                    double env = Math.Sin(Math.PI * u);
                    s = 0.88 * Math.Sin(2.0 * Math.PI * 880.0 * dt) * env;
                }
                output[i] = (float)s;
            }

            ApplyCabinetReflection(output, sampleRate, delayMsA: 8.0f, gainA: 0.10f, delayMsB: 16.0f, gainB: 0.05f);
            NormalizePeak(output, targetPeak: 0.42f);
            return output;
        }

        /// <summary>
        /// One-shot sine-free 5-band aerodynamic multi-fan POST spin-up, calibration crest,
        /// and smooth coast-down (~2.75-2.95 s).
        /// </summary>
        public static float[] GenerateRackPowerOn(int sampleRate = DefaultSampleRate, int variant = 0)
        {
            int v = Math.Abs(variant);
            float dur = 2.75f + (v % 2) * 0.20f;
            int n = (int)Math.Round(sampleRate * dur);
            int seed = 71807 + v * 10427;
            float fScale = (v % 2) == 0 ? 1.00f : 1.035f;

            float[][] fanBands =
            {
                BuildFanNoiseBand(sampleRate, n, seed + 101, 175f * fScale, 3.2f, 0.06f, 0.13f),
                BuildFanNoiseBand(sampleRate, n, seed + 131, 275f * fScale, 3.6f, 0.06f, 0.15f),
                BuildFanNoiseBand(sampleRate, n, seed + 163, 420f * fScale, 4.0f, 0.06f, 0.16f),
                BuildFanNoiseBand(sampleRate, n, seed + 193, 615f * fScale, 4.3f, 0.05f, 0.16f),
                BuildFanNoiseBand(sampleRate, n, seed + 223, 835f * fScale, 4.6f, 0.05f, 0.115f)
            };
            double[] bandCenters = { 0.08, 0.30, 0.55, 0.80, 1.00 };
            double[] bandWidths = { 0.22, 0.24, 0.25, 0.24, 0.22 };

            float[] ductAir = GeneratePinkNoise(n, seed + 251);
            ApplyBiquad(ductAir, Biquad.HighPass(sampleRate, 235f, 0.707f));
            ApplyBiquad(ductAir, Biquad.LowPass(sampleRate, 1550f, 0.707f));
            StabilizeEnvelope(ductAir, sampleRate, 0.06f, 0.90f);
            NormalizeRms(ductAir, 0.145f);

            float[] bezelAir = GeneratePinkNoise(n, seed + 283);
            ApplyBiquad(bezelAir, Biquad.HighPass(sampleRate, 1250f, 0.707f));
            ApplyBiquad(bezelAir, Biquad.LowPass(sampleRate, 3900f, 0.707f));
            ApplyBiquad(bezelAir, Biquad.PeakingEq(sampleRate, 2950f, 1.8f, -4.5f));
            StabilizeEnvelope(bezelAir, sampleRate, 0.05f, 0.90f);
            NormalizeRms(bezelAir, 0.062f);

            float[] output = new float[n];
            double coastSpan = dur - 1.35;
            for (int i = 0; i < n; i++)
            {
                double t = (double)i / sampleRate;

                double speed;
                if (t < 0.02)
                    speed = 0.0;
                else if (t < 0.88)
                    speed = 0.5 - 0.5 * Math.Cos(Math.PI * ((t - 0.02) / 0.86));
                else if (t < 1.35)
                    speed = 1.0 - 0.05 * (0.5 - 0.5 * Math.Cos(Math.PI * ((t - 0.88) / 0.47)));
                else
                    speed = 0.30 + 0.65 * (0.5 + 0.5 * Math.Cos(Math.PI * Math.Min(1.0, (t - 1.35) / coastSpan)));

                double fanIn = t < 0.02
                    ? 0.0
                    : (t < 0.28 ? 0.5 - 0.5 * Math.Cos(Math.PI * ((t - 0.02) / 0.26)) : 1.0);
                double fanOut = t > (dur - 1.15)
                    ? 0.5 + 0.5 * Math.Cos(Math.PI * Math.Min(1.0, (t - (dur - 1.15)) / 1.15))
                    : 1.0;
                double fanEnv = fanIn * fanOut * (0.25 + 0.75 * speed);

                double fanMix = 0.0;
                for (int b = 0; b < fanBands.Length; b++)
                {
                    double d = (speed - bandCenters[b]) / bandWidths[b];
                    fanMix += Math.Exp(-0.5 * d * d) * fanBands[b][i];
                }
                fanMix += (0.30 + 0.75 * speed) * ductAir[i] + (speed * speed) * bezelAir[i];

                output[i] = SoftLimit((float)(fanMix * fanEnv));
            }

            ApplyBiquad(output, Biquad.HighPass(sampleRate, 92f, 0.707f));
            ApplyBiquad(output, Biquad.PeakingEq(sampleRate, 285f, 1.35f, -3.2f));
            ApplyBiquad(output, Biquad.LowPass(sampleRate, 4200f, 0.707f));
            NormalizePeak(output, targetPeak: 0.56f);
            return output;
        }

        /// <summary>
        /// Gentle, warm dual-tone enterprise UID Locate beacon ping (~0.20 s) so locating a server in a
        /// 30-rack aisle sounds clear and directional without ever being piercing.
        /// </summary>
        public static float[] GenerateLocatePing(int sampleRate = DefaultSampleRate)
        {
            float dur = 0.20f;
            int n = (int)Math.Round(sampleRate * dur);
            float[] output = new float[n];

            for (int i = 0; i < n; i++)
            {
                double t = (double)i / sampleRate;
                double attack = t < 0.012 ? (t / 0.012) : 1.0;
                double decay = Math.Exp(-Math.Max(0.0, t - 0.012) / 0.055);
                double tail = t > (dur - 0.020) ? Math.Max(0.0, (dur - t) / 0.020) : 1.0;
                double env = attack * decay * tail;

                // Warm D5 (587.3 Hz) + subtle A5 (880 Hz) fifth shimmer
                double s = (0.68 * Math.Sin(2.0 * Math.PI * 587.33 * t) +
                            0.22 * Math.Sin(2.0 * Math.PI * 880.00 * t)) * env;
                output[i] = (float)s;
            }

            NormalizePeak(output, targetPeak: 0.55f);
            return output;
        }

        /// <summary>
        /// Renders a combined preview mix of BaseHum + LoadAirflow (for preview_out WAV auditioning).
        /// </summary>
        public static float[] GenerateCombinedPreview(float loadBlend, int sampleRate = DefaultSampleRate, float loopSeconds = 5.0f)
        {
            float[] baseHum = GenerateRackBaseHum(sampleRate, loopSeconds);
            float[] loadAir = GenerateRackLoadAirflow(sampleRate, loopSeconds);
            float[] mix = new float[baseHum.Length];
            float b = Math.Max(0f, Math.Min(1f, loadBlend));
            for (int i = 0; i < mix.Length; i++)
                mix[i] = SoftLimit(baseHum[i] * (0.80f + 0.10f * b) + loadAir[i] * (0.10f + 0.78f * b));
            NormalizePeak(mix, targetPeak: 0.66f);
            return mix;
        }

        /// <summary>
        /// Writes a standard 16-bit mono PCM WAV file (zero external dependencies — ideal for auditioning).
        /// </summary>
        public static void WriteWav16(string path, float[] samples, int sampleRate = DefaultSampleRate)
        {
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            int dataBytes = samples.Length * 2;
            using (var fs = new FileStream(path, FileMode.Create, FileAccess.Write))
            using (var bw = new BinaryWriter(fs))
            {
                bw.Write(new[] { (byte)'R', (byte)'I', (byte)'F', (byte)'F' });
                bw.Write(36 + dataBytes);
                bw.Write(new[] { (byte)'W', (byte)'A', (byte)'V', (byte)'E' });
                bw.Write(new[] { (byte)'f', (byte)'m', (byte)'t', (byte)' ' });
                bw.Write(16);                // PCM fmt chunk size
                bw.Write((short)1);          // PCM format
                bw.Write((short)1);          // Mono
                bw.Write(sampleRate);
                bw.Write(sampleRate * 2);    // Byte rate
                bw.Write((short)2);          // Block align
                bw.Write((short)16);         // Bits per sample
                bw.Write(new[] { (byte)'d', (byte)'a', (byte)'t', (byte)'a' });
                bw.Write(dataBytes);

                for (int i = 0; i < samples.Length; i++)
                {
                    float clamped = Math.Max(-1f, Math.Min(1f, samples[i]));
                    bw.Write((short)Math.Round(clamped * 32767f));
                }
            }
        }

        // ---------------------------------------------------------------------
        // Internal DSP Helpers
        // ---------------------------------------------------------------------

        private static float[] MakeFilteredPinkLoop(
            int sampleRate, int rawLen, int loopLen, int xfade, int seed,
            float hpHz, float lpHz, float secondLpHz,
            float notchHz, float notchQ, float notchDb, float smoothSec, float targetRms)
        {
            float[] buf = GeneratePinkNoise(rawLen, seed);
            if (hpHz > 0f) ApplyBiquad(buf, Biquad.HighPass(sampleRate, hpHz, 0.707f));
            if (lpHz > 0f) ApplyBiquad(buf, Biquad.LowPass(sampleRate, lpHz, 0.707f));
            if (secondLpHz > 0f) ApplyBiquad(buf, Biquad.LowPass(sampleRate, secondLpHz, 0.707f));
            if (notchHz > 0f && notchQ > 0f) ApplyBiquad(buf, Biquad.PeakingEq(sampleRate, notchHz, notchQ, notchDb));
            float[] loop = CrossfadeToSeamlessLoop(buf, loopLen, xfade);
            StabilizeEnvelope(loop, sampleRate, smoothSec: smoothSec, strength: 0.94f);
            NormalizeRms(loop, targetRms);
            return loop;
        }

        private static void ApplyCabinetReflection(
            float[] mono, int sampleRate,
            float delayMsA = 11.5f, float gainA = 0.18f,
            float delayMsB = 23.0f, float gainB = 0.09f)
        {
            int tapA = (int)Math.Round(sampleRate * delayMsA * 0.001f);
            int tapB = (int)Math.Round(sampleRate * delayMsB * 0.001f);
            float[] dry = (float[])mono.Clone();
            for (int i = 0; i < mono.Length; i++)
            {
                float r = dry[i];
                if (i >= tapA) r += dry[i - tapA] * gainA;
                if (i >= tapB) r += dry[i - tapB] * gainB;
                mono[i] = SoftLimit(r);
            }
        }

        /// <summary>
        /// Builds a physical finite-bandwidth aerodynamic fan-whir band using two cascaded high-Q
        /// bandpass filters on pink noise, seamlessly looped and envelope-stabilized.
        /// Produces genuine spinning-fan resonance without pure-sine organ chords OR white-noise static.
        /// </summary>
        private static float[] MakeResonantFanBand(
            int sampleRate, int rawLen, int loopLen, int xfade, int seed, float centerHz, float q, float targetRms)
        {
            float[] buf = GeneratePinkNoise(rawLen, seed);
            ApplyBiquad(buf, Biquad.BandPass(sampleRate, centerHz, q));
            ApplyBiquad(buf, Biquad.BandPass(sampleRate, centerHz, q * 0.75f));
            float[] loop = CrossfadeToSeamlessLoop(buf, loopLen, xfade);
            StabilizeEnvelope(loop, sampleRate, smoothSec: 0.08f, strength: 0.94f);
            NormalizeRms(loop, targetRms);
            return loop;
        }

        /// <summary>
        /// Paul Kellet's high-accuracy -3 dB/oct pink noise filter — silkier and far more natural
        /// than raw white noise.
        /// </summary>
        private static float[] GeneratePinkNoise(int count, int seed)
        {
            var rng = new Random(seed);
            var buf = new float[count];
            double b0 = 0, b1 = 0, b2 = 0, b3 = 0, b4 = 0, b5 = 0, b6 = 0;
            for (int i = 0; i < count; i++)
            {
                double white = rng.NextDouble() * 2.0 - 1.0;
                b0 = 0.99886 * b0 + white * 0.0555179;
                b1 = 0.99332 * b1 + white * 0.0750759;
                b2 = 0.96900 * b2 + white * 0.1538520;
                b3 = 0.86650 * b3 + white * 0.3104856;
                b4 = 0.55000 * b4 + white * 0.5329522;
                b5 = -0.7616 * b5 - white * 0.0168980;
                double pink = b0 + b1 + b2 + b3 + b4 + b5 + b6 + white * 0.5362;
                b6 = white * 0.115926;
                buf[i] = (float)(pink * 0.11);
            }
            return buf;
        }

        private static float[] GenerateWhiteNoise(int count, int seed)
        {
            var rng = new Random(seed);
            var buf = new float[count];
            for (int i = 0; i < count; i++)
                buf[i] = (float)(rng.NextDouble() * 2.0 - 1.0);
            return buf;
        }

        private static void StabilizeEnvelope(float[] buf, int sampleRate, float smoothSec, float strength)
        {
            int n = buf.Length;
            if (n == 0) return;

            double sumSq = 0.0;
            for (int i = 0; i < n; i++) sumSq += buf[i] * (double)buf[i];
            double globalRms = Math.Sqrt(sumSq / n);
            if (globalRms < 1e-6) return;

            double alpha = 1.0 - Math.Exp(-1.0 / Math.Max(1.0, sampleRate * smoothSec));
            double envSq = globalRms * globalRms;

            int warmup = Math.Min(n, (int)(sampleRate * smoothSec * 5f));
            for (int i = n - warmup; i < n; i++)
                envSq += alpha * (buf[i] * (double)buf[i] - envSq);

            for (int i = 0; i < n; i++)
            {
                double x = buf[i];
                envSq += alpha * (x * x - envSq);
                double localRms = Math.Sqrt(Math.Max(envSq, 1e-10));
                double corr = globalRms / localRms;
                corr = Math.Max(0.40, Math.Min(2.4, corr));
                double gain = 1.0 + strength * (corr - 1.0);
                buf[i] = (float)(x * gain);
            }
        }

        private static float[] CrossfadeToSeamlessLoop(float[] raw, int loopLen, int xfade)
        {
            var dst = new float[loopLen];
            Array.Copy(raw, 0, dst, 0, loopLen);
            for (int i = 0; i < xfade; i++)
            {
                double u = (double)i / xfade;
                double fadeIn = Math.Sin(u * Math.PI * 0.5);
                double fadeOut = Math.Cos(u * Math.PI * 0.5);
                dst[i] = (float)(dst[i] * fadeIn + raw[loopLen + i] * fadeOut);
            }
            return dst;
        }

        private static double SnapToLoopHz(double targetHz, double periodSec)
        {
            double cycles = Math.Max(1.0, Math.Round(targetHz * periodSec));
            return cycles / periodSec;
        }

        private static float SoftLimit(float x)
        {
            return (float)Math.Tanh(x);
        }

        private static void NormalizeRms(float[] buf, float targetRms)
        {
            double sumSq = 0.0;
            for (int i = 0; i < buf.Length; i++) sumSq += buf[i] * (double)buf[i];
            double rms = Math.Sqrt(sumSq / Math.Max(1, buf.Length));
            if (rms < 1e-6) return;
            float gain = (float)(targetRms / rms);
            for (int i = 0; i < buf.Length; i++) buf[i] *= gain;
        }

        private static void NormalizePeak(float[] buf, float targetPeak)
        {
            float peak = 0f;
            for (int i = 0; i < buf.Length; i++)
            {
                float a = Math.Abs(buf[i]);
                if (a > peak) peak = a;
            }
            if (peak < 1e-6f) return;
            float gain = targetPeak / peak;
            for (int i = 0; i < buf.Length; i++) buf[i] *= gain;
        }

        private readonly struct Biquad
        {
            public readonly double B0, B1, B2, A1, A2;

            private Biquad(double b0, double b1, double b2, double a0, double a1, double a2)
            {
                B0 = b0 / a0;
                B1 = b1 / a0;
                B2 = b2 / a0;
                A1 = a1 / a0;
                A2 = a2 / a0;
            }

            public static Biquad LowPass(int sr, float cutoffHz, float q)
            {
                double w0 = 2.0 * Math.PI * cutoffHz / sr;
                double cw = Math.Cos(w0);
                double alpha = Math.Sin(w0) / (2.0 * q);
                return new Biquad((1.0 - cw) * 0.5, 1.0 - cw, (1.0 - cw) * 0.5, 1.0 + alpha, -2.0 * cw, 1.0 - alpha);
            }

            public static Biquad HighPass(int sr, float cutoffHz, float q)
            {
                double w0 = 2.0 * Math.PI * cutoffHz / sr;
                double cw = Math.Cos(w0);
                double alpha = Math.Sin(w0) / (2.0 * q);
                return new Biquad((1.0 + cw) * 0.5, -(1.0 + cw), (1.0 + cw) * 0.5, 1.0 + alpha, -2.0 * cw, 1.0 - alpha);
            }

            public static Biquad BandPass(int sr, float centerHz, float q)
            {
                double w0 = 2.0 * Math.PI * centerHz / sr;
                double cw = Math.Cos(w0);
                double alpha = Math.Sin(w0) / (2.0 * q);
                return new Biquad(alpha, 0.0, -alpha, 1.0 + alpha, -2.0 * cw, 1.0 - alpha);
            }

            public static Biquad PeakingEq(int sr, float centerHz, float q, float gainDb)
            {
                double a = Math.Pow(10.0, gainDb / 40.0);
                double w0 = 2.0 * Math.PI * centerHz / sr;
                double cw = Math.Cos(w0);
                double alpha = Math.Sin(w0) / (2.0 * q);
                return new Biquad(
                    1.0 + alpha * a, -2.0 * cw, 1.0 - alpha * a,
                    1.0 + alpha / a, -2.0 * cw, 1.0 - alpha / a);
            }
        }

        private static void ApplyBiquad(float[] buf, Biquad f)
        {
            double x1 = 0.0, x2 = 0.0, y1 = 0.0, y2 = 0.0;
            for (int i = 0; i < buf.Length; i++)
            {
                double x0 = buf[i];
                double y0 = f.B0 * x0 + f.B1 * x1 + f.B2 * x2 - f.A1 * y1 - f.A2 * y2;
                x2 = x1; x1 = x0;
                y2 = y1; y1 = y0;
                buf[i] = (float)y0;
            }
        }

        private static void ApplyBiquadCircular(float[] buf, Biquad f)
        {
            int n = buf.Length;
            if (n == 0) return;

            double x1 = 0.0, x2 = 0.0, y1 = 0.0, y2 = 0.0;
            int warmup = Math.Min(n, 4096);
            for (int i = n - warmup; i < n; i++)
            {
                double x0 = buf[i];
                double y0 = f.B0 * x0 + f.B1 * x1 + f.B2 * x2 - f.A1 * y1 - f.A2 * y2;
                x2 = x1; x1 = x0;
                y2 = y1; y1 = y0;
            }

            for (int i = 0; i < n; i++)
            {
                double x0 = buf[i];
                double y0 = f.B0 * x0 + f.B1 * x1 + f.B2 * x2 - f.A1 * y1 - f.A2 * y2;
                x2 = x1; x1 = x0;
                y2 = y1; y1 = y0;
                buf[i] = (float)y0;
            }
        }
    }
}
