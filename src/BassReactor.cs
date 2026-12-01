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
        public static bool Enabled;
        public static double Gain = 1.0;          // user sensitivity, 0.4 .. 2.0

        // 247 /s^2 with 23.6 /s is 2.5 Hz at zeta 0.75: under-damped on purpose, so the card dips on
        // the kick and springs back with one small overshoot. Over-damped (1.7 Hz, zeta 1.33) lost
        // the beat entirely; 4.8 Hz at zeta 0.57 twitched. This is the middle.
        const double Stiffness = 247.0;
        const double Damping = 23.6;

        // The raw band RMS of an 11 ms window jumps every frame (one kick is a transient, not a
        // level), so the spring is driven by an envelope follower instead: fast attack, slow
        // release. Without this the target is noisy and the card jitters at frame rate.
        const double Attack = 0.012;             // seconds to reach a new peak
        const double Release = 0.120;            // seconds to fall back
        static double _env;

        /// <summary>Envelope below this counts as silence: no point shaking for room tone.</summary>
        const double Floor = 0.006;

        /// <summary>Band RMS that counts as "full" 1.0. Measured: a normal pop mix sits near 0.05,
        /// a kick-heavy track peaks around 0.2.</summary>
        const double LevelRef = 0.55;

        const double MaxTravel = 6.0;            // DIP at gain 1.0
        const double CoverScaleMax = 0.015;      // +-1.5 % on the cover only (text never scales)

        static double _x;                        // normalised displacement, ~0 .. 1
        static double _v;                        // its velocity

        /// <summary>Vertical offset for the card, in DIP (positive = down).</summary>
        public static double Offset { get { return _x * MaxTravel * Gain; } }

        /// <summary>Scale for the cover alone. 1.0 +- 2 %.</summary>
        public static double CoverScale { get { return 1.0 + _x * CoverScaleMax * Gain; } }

        public static void Reset() { _x = 0.0; _v = 0.0; _env = 0.0; }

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
