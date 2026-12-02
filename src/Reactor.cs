// ---------------------------------------------------------------------------
// Reactor.cs
//
// The modulation matrix behind the 律动 page. One Reactor is one row: a frequency
// band driving one property of one card module. Several rows can share a module
// (cover Y and cover scale), and several rows can drive the same property -- the
// target layer adds or multiplies them in order.
//
// The analysis itself is shared: whatever the rows ask for, the card asks the
// audio thread for one low reading and one high reading per frame. Each row owns
// its envelope and its spring, because a bouncy cover and a slow lyric fade want
// different feels even when they follow the same kick.
// ---------------------------------------------------------------------------
using System;
using System.Collections.Generic;

namespace Amc
{
    /// <summary>One row of the modulation matrix. Mutable on purpose; the UI edits it live.</summary>
    public class Reactor
    {
        public string Source = "low";             // low | high
        public string Target = "cover/offsetY";  // see ReactorCatalog
        public string Mode = "add";               // add | scale
        public double Amount = 6.0;               // DIP, degrees, or ratio (0.03 = +3 %)
        public double Attack = 0.012;             // seconds to reach a new peak
        public double Release = 0.120;            // seconds to fall back
        public double Freq = 2.5;                 // spring frequency, Hz
        public double Zeta = 0.75;                // damping ratio
        public bool Invert;
        public double Min = -40.0;                // hard clamp on the final value
        public double Max = 40.0;
        public bool On = true;

        // Runtime only. Open is the UI's expanded state; it is deliberately not saved.
        public bool Open;
        internal double X, V, Env, Level;

        public void Reset()
        {
            X = 0.0;
            V = 0.0;
            Env = 0.0;
            Level = 0.0;
        }

        /// <summary>A fresh row aimed at <paramref name="target"/>, with that target's neutral clamp.</summary>
        public static Reactor Create(string target)
        {
            ReactorTarget t = ReactorCatalog.Get(target);
            Reactor r = new Reactor();
            r.Target = t.Id;
            r.Amount = t.DefaultAmount;
            r.Min = t.Min;
            r.Max = t.Max;
            return r;
        }

        /// <summary>0..1 envelope, for the little meter in the editor.</summary>
        public double Meter { get { return Env < 0.0 ? 0.0 : (Env > 1.0 ? 1.0 : Env); } }

        /// <summary>One frame of envelope + spring. <paramref name="dt"/> in seconds.</summary>
        public void Step(double dt, double input)
        {
            if (!On) { Reset(); return; }
            if (dt <= 0.0 || dt > 0.25) dt = 1.0 / 60.0;

            double a = Attack < 0.002 ? 0.002 : Attack;
            double r = Release < 0.002 ? 0.002 : Release;
            double k = input > Env ? dt / a : dt / r;
            if (k > 1.0) k = 1.0;
            Env += (input - Env) * k;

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

    /// <summary>Shared band analysis + stepping for every row.</summary>
    public static class ReactorEngine
    {
        /// <summary>Last frame's normalised readings, for logging and for the page meters.</summary>
        public static double LastLow, LastHigh;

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
                LastLow = LastHigh = 0.0;
                return;
            }
            if (!AnyOn(rows))
            {
                for (int i = 0; i < rows.Count; i++) rows[i].Reset();
                LastLow = LastHigh = 0.0;
                return;
            }

            // The spectrum bars and the audio probe also start capture, but a user who turned
            // both off would get a silent matrix. Start() is a no-op once the thread is up.
            AudioSpectrum.Start();

            bool ok;
            double low = AudioSpectrum.BassEnergy(out ok);
            if (!ok || low < 0.0) low = 0.0;
            low = Math.Pow(Math.Min(1.10, low / 0.55), 0.85);

            double high = HighBand();
            LastLow = low;
            LastHigh = high;

            for (int i = 0; i < rows.Count; i++)
                rows[i].Step(dt, rows[i].Source == "high" ? high : low);
        }

        /// <summary>
        /// 4-16 kHz as a 0..1 level. The sum of many FFT bins is much hotter than a single band,
        /// so the dB window is calibrated rather than the linear average: a normal mix sits near
        /// -45 dB, a cymbal-heavy passage around -25 dB.
        /// </summary>
        static double HighBand()
        {
            bool ok;
            double db = AudioSpectrum.BandDb(4000.0, 16000.0, out ok);
            if (!ok || db < -70.0) return 0.0;
            double lvl = (db + 55.0) / 35.0;      // -55 dB .. -20 dB -> 0..1
            if (lvl < 0.0) lvl = 0.0;
            if (lvl > 1.1) lvl = 1.1;
            return Math.Pow(lvl, 0.85);
        }
    }
}
