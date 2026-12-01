using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;

namespace Amc
{
    /// <summary>
    /// Rolling 300-3400 Hz level, sampled from the same loopback capture the spectrum module uses.
    ///
    /// This is instrumentation, not behaviour: with <see cref="ProbeEnabled"/> false nothing here
    /// runs and the shipping build pays nothing for it. It exists so the "audio assisted sync"
    /// idea can be measured on real songs before any of it is allowed to move a lyric line.
    /// </summary>
    public static class AudioVoice
    {
        /// <summary>Set from Config.AudioProbe; the only thing that starts the sampler.</summary>
        public static bool ProbeEnabled;

        /// <summary>
        /// Set from Config.AudioGate. With this on the lyric line waits for the voice: the LRC we
        /// get is usually cut on the bar line, so a line can be due 0.1-0.7 s before anyone sings.
        /// </summary>
        public static bool GateEnabled;

        const int PeriodMs = 30;
        const int Keep = 90;                    // 2.7 s of history

        static readonly object _lock = new object();
        static readonly double[] _db = new double[Keep];
        static readonly int[] _slot = new int[Keep];
        static int _w;                          // next write position
        static int _n;                          // samples taken so far
        static Thread _thread;
        static volatile bool _run;

        public static void Start()
        {
            if (_thread != null) return;
            AudioSpectrum.Start();
            _run = true;
            Thread t = new Thread(Loop);
            t.IsBackground = true;
            t.Name = "AmcAudioVoice";
            t.Priority = ThreadPriority.BelowNormal;
            _thread = t;
            t.Start();
        }

        public static void Stop()
        {
            _run = false;
            _thread = null;
        }

        static void Loop()
        {
            while (_run)
            {
                bool ok;
                double db = AudioSpectrum.BandDb(300.0, 3400.0, out ok);
                if (ok)
                {
                    lock (_lock)
                    {
                        _db[_w] = db;
                        _slot[_w] = _n;
                        _n++;
                        _w = (_w + 1) % Keep;
                    }
                }
                Thread.Sleep(PeriodMs);
            }
        }

        /// <summary>Highest level in the last <paramref name="seconds"/>, or -120 before any sample.</summary>
        public static double Peak(double seconds)
        {
            int slots = Math.Max(1, (int)Math.Round(seconds * 1000.0 / PeriodMs));
            lock (_lock)
            {
                if (_n == 0) return -120.0;
                double best = -120.0;
                int newest = _n - 1;
                for (int k = 0; k <= slots; k++)
                {
                    int slot = newest - k;
                    if (slot < 0) break;
                    int idx = (_w - 1 - k + Keep * 2) % Keep;
                    if (_slot[idx] != slot) continue;
                    if (_db[idx] > best) best = _db[idx];
                }
                return best;
            }
        }

        /// <summary>
        /// Gap threshold: 6 dB below the 1.2 s peak counts as "nobody is singing right now".
        /// Measured on 《哪里都是你》: gaps before a vocal run 3-14 dB, and 6 dB keeps the false
        /// holds down without missing the real ones.
        /// </summary>
        public const double GapDb = 6.0;
        public const double RangeDb = 8.0;
        /// <summary>Absolute floor for "nobody is making a sound right now". The probe showed the
        /// relative test alone fires in loud sections too (a 6 dB dip inside a chorus is not a
        /// breath); 30 of 51 relative gaps were below -24 dB, while only 12 of 133 non-gaps were,
        /// so this drops most of the false ones without losing the real silences.</summary>
        public const double QuietDb = -24.0;
        public const double RiseDb = 7.0;

        /// <summary>Back within 4 dB of the peak means the voice has arrived.</summary>
        public const double BackDb = 4.0;

        /// <summary>Lowest level in the last <paramref name="seconds"/>, or -120 before any sample.</summary>
        public static double Valley(double seconds)
        {
            int slots = Math.Max(1, (int)Math.Round(seconds * 1000.0 / PeriodMs));
            lock (_lock)
            {
                if (_n == 0) return -120.0;
                double low = 120.0;
                int newest = _n - 1;
                for (int k = 0; k <= slots; k++)
                {
                    int slot = newest - k;
                    if (slot < 0) break;
                    int idx = (_w - 1 - k + Keep * 2) % Keep;
                    if (_slot[idx] != slot) continue;
                    if (_db[idx] < low) low = _db[idx];
                }
                return low == 120.0 ? -120.0 : low;
            }
        }

        /// <summary>
        /// True when the band is sitting in a real dip: at least GapDb under the recent peak AND the
        /// window actually has RangeDb of dynamics. The second half matters -- in dense or quiet
        /// material the "dip" is just a transient peak a second ago, and holding there only delays a
        /// line that was on time.
        /// </summary>
        public static bool InGap()
        {
            double peak = Peak(0.8);
            double now = Now();
            return now <= QuietDb && peak - now >= GapDb && peak - Valley(0.8) >= RangeDb;
        }

        public static bool Recovered()
        {
            double peak = Peak(0.8);
            return peak - Now() <= BackDb || Now() >= Valley(0.8) + RiseDb;
        }

        /// <summary>Latest level in dB (relative scale), or -120 when nothing was captured yet.</summary>
        public static double Now()
        {
            lock (_lock)
            {
                if (_n == 0) return -120.0;
                return _db[(_w - 1 + Keep) % Keep];
            }
        }

        /// <summary>
        /// The last <paramref name="seconds"/> of levels, oldest first, as
        /// "-1200:61.2 -1170:60.9 …". Compact on purpose: these land in the log users paste at us.
        /// </summary>
        public static string Window(double seconds, double stepMs) { return Window(seconds, stepMs, 0); }

        /// <summary>
        /// Same, but every label is shifted by <paramref name="shiftMs"/> so a window logged after
        /// an event can be printed as 0…N ms *after* it instead of -N…0 from the log moment.
        /// </summary>
        public static string Window(double seconds, double stepMs, int shiftMs)
        {
            int slots = Math.Max(1, (int)Math.Round(seconds * 1000.0 / PeriodMs));
            int step = Math.Max(1, (int)Math.Round(stepMs / PeriodMs));
            var parts = new List<string>();
            lock (_lock)
            {
                if (_n == 0) return "none";
                int newest = _n - 1;
                for (int k = slots; k >= 0; k -= step)
                {
                    int slot = newest - k;
                    if (slot < 0) continue;
                    int back = newest - slot;
                    if (back >= Keep) break;
                    int idx = (_w - 1 - back + Keep * 2) % Keep;
                    if (_slot[idx] != slot) continue;
                    parts.Add((shiftMs - (double)back * PeriodMs).ToString("0") + ":" +
                              _db[idx].ToString("0.0", System.Globalization.CultureInfo.InvariantCulture));
                }
            }
            return parts.Count == 0 ? "none" : string.Join(" ", parts.ToArray());
        }

        /// <summary>
        /// Logs the levels that follow a moment, once, without blocking the caller. Used to pair a
        /// "before" window (logged inline at the line change) with the "after" one.
        /// </summary>
        // Timers must be rooted: an unrooted Timer may be collected before it fires, which is
        // exactly why the first version logged "audio pre" but never "audio post".
        static readonly List<Timer> _timers = new List<Timer>();

        public static void SnapshotLater(double delaySeconds, double windowSeconds)
        {
            try
            {
                Timer timer = null;
                timer = new Timer(delegate(object st)
                {
                    int delay = (int)(delaySeconds * 1000.0);
                    try { LyricsService.Log("  audio post " + Window(delaySeconds, 0.06, delay)); }
                    catch { }
                    lock (_timers) _timers.Remove(timer);
                    try { timer.Dispose(); } catch { }
                }, null, (int)(delaySeconds * 1000.0), Timeout.Infinite);
                lock (_timers) _timers.Add(timer);
            }
            catch { }
        }
    }
}
