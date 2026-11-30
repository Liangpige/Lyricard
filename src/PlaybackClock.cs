using System;

namespace Amc
{
    /// <summary>One reading of "where is the track right now".</summary>
    public struct ClockReading
    {
        public bool Valid;
        /// <summary>Seconds since the start of the track (never the raw timeline value).</summary>
        public double Pos;
        /// <summary>Track length in seconds, 0 when the source cannot tell.</summary>
        public double Dur;
        public bool Playing;
        /// <summary>Roughly how stale this reading can be, in milliseconds. Smaller is better.</summary>
        public int ConfidenceMs;
        /// <summary>"cdp", "smtc" or "clock" - which clock produced this number.</summary>
        public string Kind;
    }

    /// <summary>One way of asking a player where it is. Reading must never throw or block for long.</summary>
    public interface IPlaybackClock
    {
        string Kind { get; }
        int ConfidenceMs { get; }
        bool TryRead(out ClockReading r);
    }

    /// <summary>
    /// The media element's own clock, read over the DevTools protocol. Exact when the player
    /// exposes an HTML5 media element, silent when it does not (a native player will not answer).
    /// </summary>
    public sealed class CdpClock : IPlaybackClock
    {
        public string Kind { get { return "cdp"; } }

        public int ConfidenceMs { get { return 50; } }

        public bool TryRead(out ClockReading r)
        {
            r = new ClockReading();
            double pos, dur;
            bool paused;
            if (!CdpBridge.TrySample(out pos, out dur, out paused)) return false;
            r.Valid = true;
            r.Pos = pos;
            r.Dur = dur;
            r.Playing = !paused;
            r.ConfidenceMs = ConfidenceMs;
            r.Kind = Kind;
            return true;
        }
    }

    /// <summary>A reading that was already taken elsewhere (the session object owns its own poll).</summary>
    public sealed class FixedClock : IPlaybackClock
    {
        readonly ClockReading _value;

        public FixedClock(ClockReading value)
        {
            _value = value;
        }

        public string Kind { get { return _value.Kind == null ? "smtc" : _value.Kind; } }

        public int ConfidenceMs { get { return _value.ConfidenceMs; } }

        public bool TryRead(out ClockReading r)
        {
            r = _value;
            return _value.Valid;
        }
    }

    /// <summary>
    /// Our own free-running clock: extrapolate from the last anchor. This is the fallback that
    /// keeps the bar moving when a player publishes nothing usable.
    /// </summary>
    public sealed class StopwatchClock : IPlaybackClock
    {
        readonly Func<ClockReading> _read;

        public StopwatchClock(Func<ClockReading> read)
        {
            _read = read;
        }

        public string Kind { get { return "clock"; } }

        public int ConfidenceMs { get { return 1000; } }

        public bool TryRead(out ClockReading r)
        {
            r = _read();
            return r.Valid;
        }
    }

    /// <summary>
    /// Picks the best clock that answers: CDP first (exact), then the session, then our own
    /// extrapolation. Degrading is implicit - a clock that stops answering simply loses its turn -
    /// and every switch is logged once so a bug report can tell which one was in charge.
    /// </summary>
    public static class PlaybackClocks
    {
        static string _last = "";

        /// <summary>The source that produced the most recent reading.</summary>
        public static string LastKind = "";

        public static bool Read(IPlaybackClock cdp, IPlaybackClock session, IPlaybackClock stopwatch, out ClockReading r)
        {
            if (cdp != null && cdp.TryRead(out r))
            {
                Announce(cdp.Kind);
                return true;
            }
            if (session != null && session.TryRead(out r))
            {
                Announce(session.Kind);
                return true;
            }
            if (stopwatch != null && stopwatch.TryRead(out r))
            {
                Announce(stopwatch.Kind);
                return true;
            }
            r = new ClockReading();
            Announce("none");
            return false;
        }

        static void Announce(string kind)
        {
            LastKind = kind;
            if (kind == _last) return;
            _last = kind;
            LyricsService.Log("clock source -> " + kind);
        }
    }
}
