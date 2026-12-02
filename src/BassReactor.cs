// ---------------------------------------------------------------------------
// BassReactor.cs
//
/// Low frequencies, a real spring, and the card's Y offset.
///
/// The card already has a 33 ms tick for text and progress, but a 30 fps shake reads as a series
/// of jumps. This runs on CompositionTarget.Rendering instead (the display's own frame clock),
/// capped at ~60 fps so a 144 Hz panel does not pay for frames nobody asked for.
///
/// Everything is integrated with dt: the same stiffness feels the same at 60 and 144 Hz, which a
/// per-frame multiply like 0.15 does not (that one runs 2.4x faster on a 144 Hz screen).
// ---------------------------------------------------------------------------
using System;

namespace Amc
{
    /// <summary>Bass energy to a spring-damped vertical offset, in DIP.</summary>
    public static class BassReactor
    {
        static bool _enabled;

        /// <summary>
        /// Turning the shake on also starts the loopback capture: the reactor reads the same ring
        /// the spectrum bars use, and when neither the bars nor the audio probe are running nothing
        /// else calls <see cref="AudioSpectrum.Start"/> -- the ring stays empty and the card never
        /// moves even though the switch says it should. <see cref="AudioSpectrum.Start"/> is a no-op
        /// once the capture thread exists.
        /// </summary>
        public static bool Enabled
        {
            get { return _enabled; }
            set
            {
                _enabled = value;
                if (value) AudioSpectrum.Start();
            }
        }

        public static double Gain = 1.0;          // user sensitivity, 0.1 .. 5.0

        // The spring is described the way a person can feel it -- frequency and damping ratio --
        // and converted to the integrator's coefficients here. 2.5 Hz at zeta 0.75 is the house
        // feel: under-damped on purpose, so the card dips on the kick and springs back with one
        // small overshoot. Over-damped (1.7 Hz, zeta 1.33) lost the beat entirely; 4.8 Hz at
        // zeta 0.57 twitched.
        public static double Freq = 2.5;          // Hz
        public static double Zeta = 0.75;         // damping ratio

        static double Stiffness { get { double w = 2.0 * Math.PI * Freq; return w * w; } }
        static double Damping { get { return 2.0 * Zeta * 2.0 * Math.PI * Freq; } }

        // The raw band RMS of an 11 ms window jumps every frame (one kick is a transient, not a
        // level), so the spring is driven by an envelope follower instead: fast attack, slow
        // release. Without this the target is noisy and the card jitters at frame rate.
        public static double Attack = 0.012;      // seconds to reach a new peak
        public static double Release = 0.120;     // seconds to fall back
        static double _env;

        /// <summary>Envelope below this counts as silence: no point shaking for room tone.</summary>
        const double Floor = 0.006;

        /// <summary>Band RMS that counts as "full" 1.0. Measured: a normal pop mix sits near 0.05,
        /// a kick-heavy track peaks around 0.2.</summary>
        const double LevelRef = 0.55;

        public static double MaxTravel = 6.0;     // DIP at gain 1.0
        public static double CoverScaleMax = 0.015; // +-1.5 % on the cover only (text never scales)

        static double _x;                        // normalised displacement, ~0 .. 1
        static double _v;                        // its velocity

        /// <summary>Vertical offset for the card, in DIP (positive = down).</summary>
        public static double Offset { get { return _x * MaxTravel * Gain; } }

        /// <summary>Scale for the cover alone. 1.0 +- 2 %.</summary>
        public static double CoverScale { get { return 1.0 + _x * CoverScaleMax * Gain; } }

        public static void Reset() { _x = 0.0; _v = 0.0; _env = 0.0; }

        /// <summary>
        /// 0 = off, 1 = soft breathing, 2 = punchy, 3 = custom (values untouched).
        /// Everything except 3 overwrites the fields, so the caller should copy them back into the
        /// config if it wants the sliders to show what was loaded.
        /// </summary>
        public static void ApplyPreset(int preset)
        {
            switch (preset)
            {
                case 0:
                    Enabled = false;
                    Reset();
                    break;
                case 1:
                    Gain = 0.8; Attack = 0.020; Release = 0.150;
                    Freq = 2.0; Zeta = 0.90;
                    MaxTravel = 4.0; CoverScaleMax = 0.010;
                    Enabled = true; Reset();
                    break;
                case 2:
                    Gain = 1.3; Attack = 0.008; Release = 0.100;
                    Freq = 2.8; Zeta = 0.50;
                    MaxTravel = 8.0; CoverScaleMax = 0.030;
                    Enabled = true; Reset();
                    break;
            }
        }

        /// <summary>One frame. <paramref name="dt"/> in seconds.</summary>
        public static void Step(double dt)
        {
            if (dt <= 0.0 || dt > 0.25) dt = 1.0 / 60.0;

            double target = 0.0;
            if (Enabled)
            {
                bool ok;
                double rms = AudioSpectrum.BassEnergy(out ok);
                if (!ok) rms = 0.0;
                double k = rms > _env ? (dt / Attack) : (dt / Release);
                if (k > 1.0) k = 1.0;
                _env += (rms - _env) * k;

                if (_env > Floor)
                {
                    double lvl = _env / LevelRef;
                    if (lvl > 1.10) lvl = 1.10;
                    // Slight curve: quiet bass still moves a little, loud bass does not peg.
                    target = Math.Pow(lvl, 0.85);
                }
            }

            double acc = (target - _x) * Stiffness - _v * Damping;
            _v += acc * dt;
            _x += _v * dt;
            if (_x > 1.4) { _x = 1.4; _v = 0.0; }
            if (_x < -0.6) { _x = -0.6; _v = 0.0; }
        }
    }
}
