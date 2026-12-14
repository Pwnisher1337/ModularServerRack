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
    ///   - RackPowerOn:     Crisp PDU switch click + sleek multi-server POST fan spin-up & settle (~1.50 s).
    ///   - RackLocatePing:  Gentle warm dual-tone UID beacon chime (587 Hz + 880 Hz).
    /// </summary>
    public static class RackAudioSynth
    {
        public const int DefaultSampleRate = 44100;

        /// <summary>
        /// Seamless 5.0 s loop for an idling / lightly loaded 12U Server Rack.
        /// Subtle, silky, organic server-room hum — zero white-noise roar, zero chopper chop, zero synth chord.
        /// </summary>
        public static float[] GenerateRackBaseHum(int sampleRate = DefaultSampleRate, float loopSeconds = 5.0f)
        {
            int n = Math.Max(sampleRate, (int)Math.Round(sampleRate * loopSeconds));
            int xfade = Math.Min(n / 4, (int)Math.Round(sampleRate * 0.50f));
            int rawLen = n + xfade;
            double period = (double)n / sampleRate;

            // 1. Physical aerodynamic fan-whir resonances (cascaded high-Q bandpassed pink noise):
            //    Gives real finite-bandwidth spinning fan character without sounding like pure sine organ tones
            //    OR broad white-noise static!
            float[] fanBand1 = MakeResonantFanBand(sampleRate, rawLen, n, xfade, seed: 11171, centerHz: 195f, q: 9.0f, targetRms: 0.068f);
            float[] fanBand2 = MakeResonantFanBand(sampleRate, rawLen, n, xfade, seed: 22307, centerHz: 285f, q: 10.5f, targetRms: 0.064f);
            float[] fanBand3 = MakeResonantFanBand(sampleRate, rawLen, n, xfade, seed: 33413, centerHz: 410f, q: 11.0f, targetRms: 0.048f);
            float[] fanBand4 = MakeResonantFanBand(sampleRate, rawLen, n, xfade, seed: 44531, centerHz: 565f, q: 12.0f, targetRms: 0.028f);

            // 2. Whisper-soft silky pink airflow bed tying the resonant fan bands together (very gentle — no roar!)
            float[] softAir = GeneratePinkNoise(rawLen, seed: 55609);
            ApplyBiquad(softAir, Biquad.HighPass(sampleRate, 170f, 0.707f));
            ApplyBiquad(softAir, Biquad.LowPass(sampleRate, 740f, 0.707f));
            ApplyBiquad(softAir, Biquad.LowPass(sampleRate, 920f, 0.707f));
            float[] airLoop = CrossfadeToSeamlessLoop(softAir, n, xfade);
            StabilizeEnvelope(airLoop, sampleRate, smoothSec: 0.06f, strength: 0.94f);
            NormalizeRms(airLoop, targetRms: 0.042f);

            // 3. Very subtle grounded PSU + primary motor warmth (quiet enough to stay organic, never a chord!)
            double psu120 = SnapToLoopHz(120.0, period);
            double psu240 = SnapToLoopHz(240.0, period);
            double motorA = SnapToLoopHz(195.2, period);
            double motorB = SnapToLoopHz(284.6, period);

            float[] output = new float[n];
            for (int i = 0; i < n; i++)
            {
                double t = (double)i / sampleRate;
                double w = 2.0 * Math.PI * t;

                double core =
                    0.028 * Math.Sin(w * psu120 + 0.3) +
                    0.010 * Math.Sin(w * psu240 + 1.1) +
                    0.015 * Math.Sin(w * motorA + 0.7) +
                    0.012 * Math.Sin(w * motorB + 2.2);

                double whir = fanBand1[i] + fanBand2[i] + fanBand3[i] + fanBand4[i];
                output[i] = SoftLimit((float)((core + whir + airLoop[i]) * 1.10));
            }

            ApplyBiquadCircular(output, Biquad.HighPass(sampleRate, 75f, 0.707f));
            ApplyBiquadCircular(output, Biquad.LowPass(sampleRate, 1020f, 0.707f));
            NormalizePeak(output, targetPeak: 0.45f); // Calm, subtle idle level
            return output;
        }

        /// <summary>
        /// Seamless 5.0 s loop layered in as Rack Compute/GPU load or chassis temperature climbs.
        /// Higher-RPM resonant cooling whir (310-890 Hz) + clean controlled duct air — busier and more
        /// energetic than idle, still silky, organic, and free of harsh hiss or synthetic drone.
        /// </summary>
        public static float[] GenerateRackLoadAirflow(int sampleRate = DefaultSampleRate, float loopSeconds = 5.0f)
        {
            int n = Math.Max(sampleRate, (int)Math.Round(sampleRate * loopSeconds));
            int xfade = Math.Min(n / 4, (int)Math.Round(sampleRate * 0.50f));
            int rawLen = n + xfade;
            double period = (double)n / sampleRate;

            // 1. Higher-RPM resonant PWM fan bands (physical finite-width aerodynamic whir)
            float[] pwm1 = MakeResonantFanBand(sampleRate, rawLen, n, xfade, seed: 61121, centerHz: 315f, q: 9.0f, targetRms: 0.072f);
            float[] pwm2 = MakeResonantFanBand(sampleRate, rawLen, n, xfade, seed: 72253, centerHz: 455f, q: 10.0f, targetRms: 0.068f);
            float[] pwm3 = MakeResonantFanBand(sampleRate, rawLen, n, xfade, seed: 83389, centerHz: 635f, q: 11.0f, targetRms: 0.048f);
            float[] pwm4 = MakeResonantFanBand(sampleRate, rawLen, n, xfade, seed: 94477, centerHz: 845f, q: 12.0f, targetRms: 0.024f);

            // 2. Smooth controlled pressurized duct air (still pink-tilted and restrained — no white-noise static!)
            float[] ductAir = GeneratePinkNoise(rawLen, seed: 44197);
            ApplyBiquad(ductAir, Biquad.HighPass(sampleRate, 260f, 0.707f));
            ApplyBiquad(ductAir, Biquad.LowPass(sampleRate, 1080f, 0.707f));
            ApplyBiquad(ductAir, Biquad.LowPass(sampleRate, 1380f, 0.707f));
            float[] airLoop = CrossfadeToSeamlessLoop(ductAir, n, xfade);
            StabilizeEnvelope(airLoop, sampleRate, smoothSec: 0.05f, strength: 0.94f);
            NormalizeRms(airLoop, targetRms: 0.062f);

            // 3. Subtle electrical load & primary rotor core
            double load120 = SnapToLoopHz(120.0, period);
            double load240 = SnapToLoopHz(240.0, period);
            double rotorA = SnapToLoopHz(315.4, period);
            double rotorB = SnapToLoopHz(454.8, period);

            float[] output = new float[n];
            for (int i = 0; i < n; i++)
            {
                double t = (double)i / sampleRate;
                double w = 2.0 * Math.PI * t;

                double core =
                    0.026 * Math.Sin(w * load120 + 0.5) +
                    0.012 * Math.Sin(w * load240 + 1.4) +
                    0.018 * Math.Sin(w * rotorA + 0.9) +
                    0.014 * Math.Sin(w * rotorB + 2.4);

                double whir = pwm1[i] + pwm2[i] + pwm3[i] + pwm4[i];
                output[i] = SoftLimit((float)((core + whir + airLoop[i]) * 1.12));
            }

            ApplyBiquadCircular(output, Biquad.HighPass(sampleRate, 105f, 0.707f));
            ApplyBiquadCircular(output, Biquad.LowPass(sampleRate, 1380f, 0.707f));
            NormalizePeak(output, targetPeak: 0.60f);
            return output;
        }

        /// <summary>
        /// One-shot enterprise PDU switch click + sleek multi-server POST fan spin-up and settle (~1.50 s)
        /// when powering a 12U Rack ON live. Smooth and refined, no choppy rattle.
        /// </summary>
        public static float[] GenerateRackPowerOn(int sampleRate = DefaultSampleRate)
        {
            float dur = 1.50f;
            int n = (int)Math.Round(sampleRate * dur);

            // Soft pink-tilted POST air breath (subtle, non-hissy)
            float[] postAir = GeneratePinkNoise(n, seed: 71807);
            ApplyBiquad(postAir, Biquad.HighPass(sampleRate, 260f, 0.707f));
            ApplyBiquad(postAir, Biquad.LowPass(sampleRate, 1150f, 0.707f));
            StabilizeEnvelope(postAir, sampleRate, smoothSec: 0.05f, strength: 0.85f);
            NormalizeRms(postAir, targetRms: 0.065f);

            // Crisp metallic PDU toggle click
            float[] snapNoise = GenerateWhiteNoise(n, seed: 88301);
            ApplyBiquad(snapNoise, Biquad.BandPass(sampleRate, 920f, 2.4f));
            NormalizePeak(snapNoise, targetPeak: 0.65f);

            float[] output = new float[n];
            double phA = 0.0, phB = 0.0, phC = 0.0;

            for (int i = 0; i < n; i++)
            {
                double t = (double)i / sampleRate;
                double w = 2.0 * Math.PI * t;

                // 0..35ms: Clean mechanical PDU contactor latch
                double relayClunk =
                    0.34 * Math.Sin(2.0 * Math.PI * 140.0 * t) * Math.Exp(-t / 0.015) +
                    0.18 * Math.Sin(2.0 * Math.PI * 320.0 * t) * Math.Exp(-t / 0.008) +
                    0.30 * snapNoise[i] * Math.Exp(-t / 0.0045);

                // 0.02..1.50s: Smooth PSU rail energize
                double tailFade = t > (dur - 0.18) ? Math.Max(0.0, (dur - t) / 0.18) : 1.0;
                double psuEnv = t > 0.02 ? (1.0 - Math.Exp(-(t - 0.02) / 0.05)) * Math.Exp(-Math.Max(0.0, t - 0.50) / 0.60) * tailFade : 0.0;
                double psuCharge = (0.10 * Math.Sin(w * 120.0) + 0.04 * Math.Sin(w * 240.0 + 0.5)) * psuEnv;

                // 0.07..1.50s: Sleek multi-fan POST spin-up (120 -> 453 Hz -> settles cleanly toward ~255 Hz)
                double fanEnv = 0.0;
                if (t > 0.06)
                {
                    double u = t - 0.06;
                    double rise = 1.0 - Math.Exp(-u / 0.20);
                    double settle = Math.Exp(-Math.Max(0.0, u - 0.45) / 0.55);
                    fanEnv = rise * settle * tailFade;
                }

                double spool = t < 0.48
                    ? (1.0 - Math.Exp(-Math.Max(0.0, t - 0.06) / 0.19))
                    : (0.46 + 0.54 * Math.Exp(-(t - 0.48) / 0.36));

                double hzA = 125.0 + 265.0 * spool;  // 125 -> 390 -> 247 Hz
                double hzB = 148.0 + 305.0 * spool;  // 148 -> 453 -> 288 Hz
                double hzC = 98.0 + 185.0 * spool;   //  98 -> 283 -> 183 Hz

                phA += 2.0 * Math.PI * hzA / sampleRate;
                phB += 2.0 * Math.PI * hzB / sampleRate;
                phC += 2.0 * Math.PI * hzC / sampleRate;

                double rotorSpool = (
                    0.12 * (Math.Sin(phA) + 0.10 * Math.Sin(2.0 * phA + 0.4)) +
                    0.10 * (Math.Sin(phB + 1.1) + 0.09 * Math.Sin(2.0 * phB + 0.8)) +
                    0.08 * (Math.Sin(phC + 0.5) + 0.08 * Math.Sin(2.0 * phC + 0.3))) * fanEnv;

                double airRush = postAir[i] * fanEnv * (0.60 + 0.55 * spool);

                output[i] = SoftLimit((float)(relayClunk + psuCharge + rotorSpool + airRush));
            }

            ApplyBiquad(output, Biquad.LowPass(sampleRate, 1550f, 0.707f));
            NormalizePeak(output, targetPeak: 0.65f);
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
