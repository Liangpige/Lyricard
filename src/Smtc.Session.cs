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
    public partial class SmtcService
    {

        /// <summary>
        /// Audio actually coming out of THIS player (not the whole machine). Players that report
        /// their state correctly are unaffected; the ones that lie (NetEase) get their icon and
        /// clock corrected, and a paused player no longer looks alive because a video is playing
        /// in another window.
        /// </summary>
        static bool SessionAudible(string aumid)
        {
            // Deliberately no machine-wide fallback: with one, any other app's audio (Douyin,
            // a game, a video) could "prove" that a paused player is playing, and the card
            // would pop up out of nowhere. Unknown sessions simply keep the reported state.
            string exe = Players.ExeFor(aumid);
            if (string.IsNullOrEmpty(exe)) return false;
            return AudioPeak.IsProcessAudible(exe, 0.010);
        }

        void LogStale(string kind, string aumid, Exception ex)
        {
            string key = kind + "|" + (aumid ?? "");
            if (key == _fbLogged) return;
            _fbLogged = key;
            LyricsService.Log("smtc " + kind + " stale " + (aumid ?? "?") + ": " + ex.GetType().Name + " " + ex.Message);
        }

        static string SessionSignature(GlobalSystemMediaTransportControlsSession s, TimeSpan start, TimeSpan end)
        {
            return (s.SourceAppUserModelId ?? "") + "|" +
                ((long)end.TotalSeconds).ToString(System.Globalization.CultureInfo.InvariantCulture) + "|" +
                (end > start && (end - start).TotalSeconds >= 1.0 ? "t" : "e");
        }

        /// <summary>
        /// Ranks one candidate session. A real timeline is worth the most, an advancing position
        /// proves playback, and a paused shell that merely remembers the previous track scores low.
        /// Only local calls are used here - the expensive media-properties read stays in Read().
        /// </summary>
        int ScoreSession(GlobalSystemMediaTransportControlsSession s, out string sig, out bool advancing, out bool playing, out bool solid)
        {
            TimeSpan start = TimeSpan.Zero, end = TimeSpan.Zero, pos = TimeSpan.Zero;
            try
            {
                var tl = s.GetTimelineProperties();
                start = tl.StartTime; end = tl.EndTime; pos = tl.Position;
            }
            catch { }
            bool hasTl = end > start && (end - start).TotalSeconds >= 1.0;
            // A session that carries a loaded track and a position is evidence of a real player;
            // a shell can report Playing too, but it never has both.
            solid = hasTl && pos > TimeSpan.Zero;
            sig = SessionSignature(s, start, end);
            advancing = false;
            int score = 0;
            // Playing first, timeline second: NetEase usually publishes no timeline at all, and
            // weighting the timeline higher made a paused Apple Music (7) beat a playing NetEase
            // (8) whenever both were bound.
            if (hasTl) score += 6;
            if (pos > TimeSpan.Zero) score += 1;
            playing = false;
            try
            {
                if (s.GetPlaybackInfo().PlaybackStatus ==
                    GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
                {
                    score += 8;
                    playing = true;
                }
            }
            catch { }
            if (hasTl)
            {
                double last;
                if (_lastPos.TryGetValue(sig, out last) && pos.TotalSeconds > last + 0.4)
                {
                    score += 6;
                    advancing = true;
                }
                if (_lastPos.Count > 64) _lastPos.Clear();
                _lastPos[sig] = pos.TotalSeconds;
            }
            return score;
        }

        /// <summary>
        /// True once the session's player process has been gone (and silent) for about a second.
        /// Sessions without a guessable executable are never treated as ghosts, so an unknown
        /// player can not hide itself by accident.
        /// </summary>
        bool IsGhost(GlobalSystemMediaTransportControlsSession s)
        {
            try
            {
                // NOTE: this used to bail out whenever *anything* on the machine was audible.
                // That made a dead session immortal while the user watched a video (Douyin in
                // the browser, a game, ...): the process was long gone, but the card kept
                // showing that player's last song because "sound exists". Match sound to the
                // player instead -- its own process is the only thing that can produce it.
                string aumid = s.SourceAppUserModelId ?? "";
                var info = Players.MatchAumid(aumid);
                string exe = (info != null && info.Exes.Length > 0) ? info.Exes[0] : null;
                if (string.IsNullOrEmpty(exe) && aumid.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) exe = aumid;
                if (string.IsNullOrEmpty(exe)) { _ghostPolls = 0; return false; }

                string name = System.IO.Path.GetFileNameWithoutExtension(exe);
                if (name.Length == 0) { _ghostPolls = 0; return false; }
                var procs = System.Diagnostics.Process.GetProcessesByName(name);
                bool alive = procs.Length > 0;
                for (int i = 0; i < procs.Length; i++) procs[i].Dispose();
                if (alive) { _ghostPolls = 0; return false; }

                _ghostPolls++;
                return _ghostPolls >= 5;
            }
            catch { _ghostPolls = 0; return false; }
        }

        static string SessionState(GlobalSystemMediaTransportControlsSession s)
        {
            try
            {
                var pb = s.GetPlaybackInfo();
                var tl = s.GetTimelineProperties();
                return pb.PlaybackStatus.ToString() + "|" +
                    ((long)tl.Position.TotalMilliseconds).ToString(System.Globalization.CultureInfo.InvariantCulture);
            }
            catch { return "?"; }
        }

    }
}
