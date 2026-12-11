// ---------------------------------------------------------------------------
// Smtc.cs
//
/// Thin wrapper over the WinRT SystemMediaTransportControls session manager. Marshals
/// every WinRT await onto a worker via a hand-written polling wait, because this project
/// must not depend on System.Runtime.WindowsRuntime.
// ---------------------------------------------------------------------------
using System;
using System.Threading;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace Amc
{
    /// <summary>
    /// One sample of the current media session: metadata, playback state and the timeline.
    /// <see cref="Pos"/> / <see cref="StampLocal"/> carry a smoothed anchor rather than the raw
    /// position - see SmtcService.Read for why.
    /// </summary>
    public class Snapshot
    {
        public bool Has;
        public string Aumid = "";
        public string Title = "";
        public string Artist = "";
        public string Album = "";
        public TimeSpan Pos;
        public TimeSpan Dur;
        /// <summary>Where the media timeline starts. Non-zero for streams and a few live sources:
        /// positions we show are relative to it, and a seek must add it back.</summary>
        public TimeSpan Start;
        public DateTimeOffset Stamp;          // wall clock of the timeline sample
        public DateTime StampLocal;           // local clock when we received it
        public bool Playing;
        /// <summary>The player keeps reporting the same position (or zero): our own clock is the only truth.</summary>
        public bool PosFrozen;
        /// <summary>This track's position reporting proved fake (frozen, or reset to 0 on pause) - trust the clock only.</summary>
        public bool PosUntrusted;
        /// <summary>Duration came from a lyric-timestamp guess, not from the player.</summary>
        public bool DurEstimated;
        public bool CanSeek;
        public bool CanNext;
        public bool CanPrev;
        public bool CanPlayPause;
        public byte[] Art;

        /// <summary>Identity of "which track is this", shared by the artwork poll and the card.
        /// The Aumid is part of it: handing the card from one player to another (same song) is
        /// still a switch, and the new player's thumbnail has to be read again.</summary>
        public string Key
        {
            get { return Aumid + "|" + Title + "|" + Artist; }
        }

        public double EstimateSeconds(DateTime nowLocal)
        {
            double p = Pos.TotalSeconds;
            if (Playing)
            {
                p += (nowLocal - StampLocal).TotalSeconds;
                double d = Dur.TotalSeconds;
                if (d > 1 && p > d) p = d;
            }
            return p;
        }
    }
}
