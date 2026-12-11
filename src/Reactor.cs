// ---------------------------------------------------------------------------
// Reactor.cs
//
// The modulation matrix behind the 律动 page. One Reactor is one row: a frequency
// band driving one property of one card module. Several rows can share a module
// (cover Y and cover scale), and several rows can drive the same property -- the
// target layer adds or multiplies them in order.
//
// A row is described the way an audio plug-in describes a modulation: a base
// value (where the parameter sits with no signal) and an amount (how far the
// signal may push it). Direction is a separate invert switch, so users never
// have to reason about absolute min/max. Safety clamps still live in the target
// catalogue; they are not part of the editing model.
//
// The analysis itself is shared: whatever the rows ask for, the card asks the
// audio thread for one low, one mid and one high reading per frame. Each row
// owns its envelope and its spring, because a bouncy cover and a slow lyric
// fade want different feels even when they follow the same kick.
// ---------------------------------------------------------------------------
using System;
using System.Collections.Generic;

namespace Amc
{
    /// <summary>One row of the modulation matrix. Mutable on purpose; the UI edits it live.</summary>
    public class Reactor
    {
        public string Source = "low";             // full | low | mid | high | custom
        public double StartFreq = 20.0;            // custom band, Hz
        public double EndFreq = 150.0;             // custom band, Hz
        public string Target = "cover/offset";   // see ReactorCatalog
        public string Targets = "";              // extra ids joined by ',': one row can drive several properties
        public string Mode = "add";               // add | scale (scale only on scalable targets)
        public double Base;                       // resting value: 0 for offsets, 1 for scale/opacity
        public double Amount = 6.0;               // DIP, degrees, or ratio (0.05 = 5 %)
        public double Angle = 90.0;               // degrees, free-offset targets only (0 = right, 90 = down)
        public double Threshold;                  // energy gate: below this the row rests
        public double Gain = 1.0;                 // input gain before the curve
        public double Curve = 1.0;                // pow(energy, Curve); 0.5 lifts quiet parts, 2 is peaky
        public double Smoothing;                  // 0..0.95 EMA on the raw band
        public double Attack = 0.012;             // seconds to reach a new peak
        public double Release = 0.120;            // seconds to fall back
        public double Freq = 2.5;                 // spring frequency, Hz
        public double Zeta = 0.75;                // damping ratio
        public bool Invert;                       // true: base - amount
        public bool On = true;
        public bool Beat;                         // true: pulse on a detected kick, not a continuous level

        // Runtime only. None of these are saved.
        public bool Open;                         // row expanded
        public bool SecTrigger;                   // the three editor groups
        public bool SecFeel;
        public bool SecRange;
        public bool HasBase;                      // a Base key was present (else take the target's)
        public bool HasAngle;                     // an Angle key was present (else 90 for free offsets)
        public double OriginX = 0.5;              // scale/rotation pivot, 0..1 of the module box
        public double OriginY = 0.5;
        internal double X, V, Env, Level, Smoothed;
        // Beat mode state: running average of the band, the decaying pulse, and the
        // refractory clock that stops one kick from firing the row twice.
        internal double BeatAvg, BeatPulse, BeatHold;
        internal double BeatPrev = -1.0;              // -1 until the first frame primes it
        /// <summary>True on the one frame where a kick fired. Read by the engine for AMC_BEAT_LOG.</summary>
        public bool LastHit;
        /// <summary>How far the band sat above the running average on the frame that fired.</summary>
        public double LastDelta;
        // Numbers from the last analysis frame, for the AMC_BAND_LOG trace.
        public double LastRms, LastLevel, LastLo, LastHi;

        public void Reset()
        {
            X = 0.0;
            V = 0.0;
            Env = 0.0;
            Level = 0.0;
            Smoothed = 0.0;
            BeatPulse = 0.0;
            BeatHold = 0.0;
            BeatPrev = -1.0;                        // -1: not primed yet
        }

        /// <summary>A fresh row aimed at <paramref name="target"/>.</summary>
        public static Reactor Create(string target)
        {
            ReactorTarget t = ReactorCatalog.Get(target);
            Reactor r = new Reactor();
            r.Target = t.Id;
            r.Base = t.Base;
            r.HasBase = true;
            r.Angle = t.Property == "offset" ? 90.0 : 0.0;
            r.HasAngle = true;
            r.Amount = t.DefaultAmount;
            double lo, hi;
            ReactorBands.Range(r.Source, out lo, out hi);
            r.StartFreq = lo;
            r.EndFreq = hi;
            r.SecTrigger = true;
            return r;
        }

        /// <summary>0..1 envelope, for the little meter in the editor.</summary>
        public double Meter { get { return Env < 0.0 ? 0.0 : (Env > 1.0 ? 1.0 : Env); } }

        /// <summary>Spring stiffness K = (2 pi f)^2, the number the editor exposes.</summary>
        public double Stiffness
        {
            get { double w = 2.0 * Math.PI * (Freq < 0.2 ? 0.2 : Freq); return w * w; }
            set
            {
                double k = value < 40.0 ? 40.0 : value;
                Freq = Math.Sqrt(k) / (2.0 * Math.PI);
            }
        }

        /// <summary>One frame of envelope + spring. <paramref name="dt"/> in seconds.</summary>
        public void Step(double dt, double input)
        {
            if (!On) { Reset(); return; }
            if (dt <= 0.0 || dt > 0.25) dt = 1.0 / 60.0;

            // 1) EMA the raw band so a row can trail the beat if the user wants that.
            double sm = Smoothing;
            if (sm < 0.0) sm = 0.0;
            if (sm > 0.95) sm = 0.95;
            Smoothed = Smoothed * sm + input * (1.0 - sm);

            // 2) gain, 3) threshold gate, 4) response curve.
            double e = Smoothed * Gain;
            if (e < Threshold) e = 0.0;
            if (e > 0.0) e = Math.Pow(e, Curve);

            Advance(dt, e);
        }

        /// <summary>
        /// One frame in beat mode: an attack transient fires a pulse instead of the level
        /// following the band. Without this a 20-150 Hz row just breathes with the kick -
        /// readable, but it never "hits". The pulse decays with Release, so the same slider
        /// means "how fast it drops back" in both modes.
        /// </summary>
        public void StepBeat(double dt, double level)
        {
            if (!On) { Reset(); return; }
            if (dt <= 0.0 || dt > 0.25) dt = 1.0 / 60.0;

            // First frame only seeds the two followers. Without this a song that starts loud
            // makes the average chase it from zero and every frame looks like a transient.
            if (BeatPrev < 0.0)
            {
                BeatPrev = level;
                BeatAvg = level;
                BeatHold = 0.0;
                BeatPulse = 0.0;
                LastHit = false;
                LastDelta = 0.0;
                Advance(dt, 0.0);
                return;
            }

            // Running average of the band: it may climb slowly (so a long crescendo keeps
            // raising the bar) but must fall quickly, or a quiet passage would keep the
            // threshold out of reach for 10+ seconds.
            double k = dt / 1.20;
            if (level < BeatAvg) k = dt / 0.45;
            if (k > 1.0) k = 1.0;
            BeatAvg += (level - BeatAvg) * k;

            double th = Threshold < 0.0 ? 0.0 : (Threshold > 1.0 ? 1.0 : Threshold);
            double need = 0.06 + 0.40 * th;
            if (BeatHold > 0.0) BeatHold -= dt;

            // It has to be an actual step up this frame, not just "louder than the average":
            // a sustained bass line keeps draining the average upwards and would otherwise
            // re-fire until the two meet.
            double rise = level - BeatPrev;
            BeatPrev = level;

            LastHit = false;
            LastDelta = 0.0;
            double pulse = BeatPulse;
            if (BeatHold <= 0.0 && rise > 0.02 && level > 0.05 && level - BeatAvg > need)
            {
                pulse = 1.0;
                BeatHold = 0.12;                       // one kick, one hit; not a stutter
                LastHit = true;
                LastDelta = level - BeatAvg;
            }
            double tau = Release < 0.05 ? 0.05 : (Release > 1.2 ? 1.2 : Release);
            pulse *= Math.Exp(-dt / tau);
            if (pulse < 0.002) pulse = 0.0;
            BeatPulse = pulse;

            double curve = Curve < 0.2 ? 0.2 : Curve;
            double e = pulse <= 0.0 ? 0.0 : Math.Pow(pulse, curve);
            Advance(dt, e);
        }

        /// <summary>Spring + floor + meter, shared by both trigger modes.</summary>
        void Advance(double dt, double e)
        {
            double a = Attack < 0.002 ? 0.002 : Attack;
            double r = Release < 0.002 ? 0.002 : Release;
            double k = e > Env ? dt / a : dt / r;
            if (k > 1.0) k = 1.0;
            Env += (e - Env) * k;

            // Room tone is not a beat. Same floor the old single-band shake used.
            double target = Env < 0.006 ? 0.0 : Env;

            double f = Freq < 0.2 ? 0.2 : Freq;
            double w = 2.0 * Math.PI * f;
            double acc = (target - X) * (w * w) - V * (2.0 * Zeta * w);
            V += acc * dt;
            X += V * dt;
            if (X > 1.4) { X = 1.4; V = 0.0; }
            if (X < -0.6) { X = -0.6; V = 0.0; }
            Level = Env;
        }
    }

    /// <summary>Built-in band presets. A custom row uses its own StartFreq/EndFreq.</summary>
    public static class ReactorBands
    {
        public const double FullLow = 20.0, FullHigh = 16000.0;
        public const double LowLow = 20.0, LowHigh = 150.0;
        public const double MidLow = 150.0, MidHigh = 2000.0;
        public const double HighLow = 4000.0, HighHigh = 16000.0;

        public static readonly string[] Keys = { "full", "low", "mid", "high", "custom" };

        public static void Range(string band, out double lo, out double hi)
        {
            if (band == "full") { lo = FullLow; hi = FullHigh; }
            else if (band == "mid") { lo = MidLow; hi = MidHigh; }
            else if (band == "high") { lo = HighLow; hi = HighHigh; }
            else if (band == "custom") { lo = 100.0; hi = 2000.0; }
            else { lo = LowLow; hi = LowHigh; }
        }

        public static string KeyOf(string band)
        {
            for (int i = 0; i < Keys.Length; i++) if (Keys[i] == band) return band;
            return "low";
        }
    }

    /// <summary>Cheap frame/step meter for the 律动 page. Counts every CompositionTarget tick
    /// (including the ones the 60 fps cap drops) and the time spent inside Step+Apply, so the
    /// page can show the real cost of the matrix rather than a guess.</summary>
    public static class MotionPerf
    {
        static long _since;
        static int _frames, _steps;
        static double _stepSum;

        public static double Fps { get; private set; }
        public static double AvgStepMs { get; private set; }

        public static void Frame(double stepMs)
        {
            long now = System.Diagnostics.Stopwatch.GetTimestamp();
            if (_since == 0) _since = now;
            _frames++;
            if (stepMs > 0.0) { _stepSum += stepMs; _steps++; }
            double seconds = (now - _since) / (double)System.Diagnostics.Stopwatch.Frequency;
            if (seconds >= 0.5)
            {
                Fps = _frames / seconds;
                AvgStepMs = _steps > 0 ? _stepSum / _steps : 0.0;
                _since = now;
                _frames = 0;
                _steps = 0;
                _stepSum = 0.0;
            }
        }

        public static void Reset()
        {
            _since = 0;
            _frames = 0;
            _steps = 0;
            _stepSum = 0.0;
            Fps = 0.0;
            AvgStepMs = 0.0;
        }
    }

    /// <summary>Shared band analysis + stepping for every row.</summary>
    public static class ReactorEngine
    {
        /// <summary>Last frame's normalised readings, for logging and for the page meters.</summary>
        public static double LastLow, LastMid, LastHigh;

        // A short synthetic hit so the editor can be judged without music playing. It is
        // deliberately not routed through the speakers: the card reads the same envelope a
        // real kick would produce, and the engine works even when the audio probe is off.
        /// <summary>AMC_BEAT_LOG=1 traces every detected kick (row index and how far above the
        /// running average it landed), the only way to tune a threshold without staring at the card.</summary>
        public static readonly bool BeatLog = Environment.GetEnvironmentVariable("AMC_BEAT_LOG") == "1";

        static double _testAt = -1.0;
        public static bool TestActive { get { return _testAt >= 0.0; } }

        public static void TestPulse() { _testAt = 0.0; }

        public static bool AnyOn(List<Reactor> rows)
        {
            if (rows == null) return false;
            for (int i = 0; i < rows.Count; i++) if (rows[i].On) return true;
            return false;
        }

        public static void Step(List<Reactor> rows, double dt)
        {
            if (rows == null || rows.Count == 0)
            {
                LastLow = LastMid = LastHigh = 0.0;
                return;
            }

            // The test pulse advances even when the rows are all off, so the next enable
            // does not inherit a stale half-finished burst.
            double test = 0.0;
            if (_testAt >= 0.0)
            {
                _testAt += dt;
                if (_testAt > 1.4) _testAt = -1.0;
                else
                {
                    double env = Math.Exp(-3.2 * _testAt);
                    double beat = 0.58 + 0.42 * Math.Sin(_testAt * 2.0 * Math.PI * 4.0);
                    test = env * beat;
                    if (test < 0.0) test = 0.0;
                }
            }

            if (!AnyOn(rows))
            {
                for (int i = 0; i < rows.Count; i++) rows[i].Reset();
                LastLow = LastMid = LastHigh = 0.0;
                return;
            }

            // The spectrum bars and the audio probe also start capture, but a user who turned
            // both off would get a silent matrix. Start() is a no-op once the thread is up.
            AudioSpectrum.Start();

            bool ok;
            double lowRms = AudioSpectrum.BandRms(ReactorBands.LowLow, ReactorBands.LowHigh, out ok);
            double midRms = AudioSpectrum.BandRms(ReactorBands.MidLow, ReactorBands.MidHigh, out ok);
            double highRms = AudioSpectrum.BandRms(ReactorBands.HighLow, ReactorBands.HighHigh, out ok);
            double fullRms = AudioSpectrum.BandRms(ReactorBands.FullLow, ReactorBands.FullHigh, out ok);
            LastLow = Level(lowRms);
            LastMid = Level(midRms);
            LastHigh = Level(highRms);

            for (int i = 0; i < rows.Count; i++)
            {
                Reactor r = rows[i];
                double lo, hi, rms;
                ReactorBands.Range(r.Source, out lo, out hi);
                if (r.Source == "custom")
                {
                    lo = r.StartFreq < 20.0 ? 20.0 : r.StartFreq;
                    hi = r.EndFreq > 16000.0 ? 16000.0 : r.EndFreq;
                    if (hi < lo + 5.0) hi = lo + 5.0;
                    rms = AudioSpectrum.BandRms(lo, hi, out ok);
                }
                else if (r.Source == "full") rms = fullRms;
                else if (r.Source == "high") rms = highRms;
                else if (r.Source == "mid") rms = midRms;
                else rms = lowRms;

                double lvl = Level(rms);
                r.LastRms = rms;
                r.LastLevel = lvl;
                r.LastLo = lo;
                r.LastHi = hi;
                double band = lvl;
                if (test > band) band = test;
                if (r.Beat)
                {
                    r.StepBeat(dt, band);
                    if (r.LastHit && BeatLog)
                        LyricsService.Log("beat hit row=" + i + " delta=" + r.LastDelta.ToString("0.000"));
                }
                else
                {
                    r.LastHit = false;
                    r.Step(dt, band);
                }
            }
        }

        /// <summary>
        /// Linear bin RMS to a 0..1 perceptual level. A full-scale tone in a narrow band reads
        /// about -5 dB (0.58 at one bin), a normal mix around -35 dB, silence below -70 dB.
        /// </summary>
        static double Level(double rms)
        {
            if (rms <= 1e-7) return 0.0;
            double db = 20.0 * Math.Log10(rms);
            double lvl = (db + 50.0) / 40.0;
            if (lvl < 0.0) lvl = 0.0;
            if (lvl > 1.1) lvl = 1.1;
            return Math.Pow(lvl, 0.85);
        }
    }
}
