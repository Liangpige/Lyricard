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
        /// NetEase's main window title is "Song - Artist" and follows playback. Read it when its
        /// SMTC metadata is a placeholder - someone else's window, read with GetWindowText, no
        /// injection and nothing that breaks when the client ships a new build.
        /// </summary>
        static string NetEaseWindowTrack(out string artist)
        {
            artist = "";
            string found = null;
            try
            {
                foreach (System.Diagnostics.Process p in System.Diagnostics.Process.GetProcessesByName("cloudmusic"))
                {
                    int pid;
                    try { pid = p.Id; }
                    finally { p.Dispose(); }
                    WinEnumProc cb = delegate(IntPtr h, IntPtr lp)
                    {
                        int owner;
                        GetWindowThreadProcessId(h, out owner);
                        if (owner != pid) return true;
                        var cls = new System.Text.StringBuilder(64);
                        if (GetClassNameW(h, cls, 64) == 0) return true;
                        if (cls.ToString() != "OrpheusBrowserHost") return true;
                        var sb = new System.Text.StringBuilder(512);
                        if (GetWindowTextW(h, sb, 512) <= 0) return true;
                        string title = sb.ToString().Trim();
                        if (title.Length == 0 || title == "网易云音乐") return true;
                        found = title;
                        return false;
                    };
                    EnumWindows(cb, IntPtr.Zero);
                    if (found != null) break;
                }
            }
            catch { return null; }
            if (found == null) return null;
            int cut = found.LastIndexOf(" - ", StringComparison.Ordinal);
            if (cut > 0)
            {
                artist = found.Substring(cut + 3).Trim();
                return found.Substring(0, cut).Trim();
            }
            return found;
        }

        /// <summary>Placeholders some players publish while they have nothing to report yet.</summary>
        static bool IsPlaceholderTitle(string t)
        {
            if (System.Environment.GetEnvironmentVariable("AMC_FORCE_PLACEHOLDER") == "1") return true;
            if (string.IsNullOrEmpty(t)) return true;
            string s = t.Trim().ToLowerInvariant();
            return s.Length == 0 || s == "loading" || s == "loading..." || s == "buffering"
                || s == "connecting" || s == "加载中" || s == "正在加载" || s == "…" || s == "...";
        }

        /// <summary>
        /// Builds a snapshot without touching SMTC: the track comes from NetEase's window title,
        /// "playing" from its audio peak, the position from our own clock, and the duration from
        /// its play queue (falling back to the last lyric timestamp). Seeking is invisible here, so
        /// the clock restarts only when the title changes.
        /// </summary>
        /// <summary>
        /// Last resort for a player that reports no duration at all: the last lyric line plus a
        /// little tail. Clamped to [last + 2, last + 15] so a trailing credit line cannot inflate
        /// it and a missing outro cannot cut it short. Zero means "no usable estimate".
        /// </summary>
        public static double DurationFromLastLine(double lastLine)
        {
            if (lastLine <= 5.0) return 0.0;
            double v = lastLine + 4.0;
            if (v < lastLine + 2.0) v = lastLine + 2.0;
            if (v > lastLine + 15.0) v = lastLine + 15.0;
            return v;
        }

        void PollWindowOnly()
        {
            string artist;
            string title = NetEaseWindowTrack(out artist);
            DateTime now = DateTime.Now;
            if (string.IsNullOrEmpty(title))
            {
                _woTitle = null;
                _woStamp = now;
                if (Current != null && Current.Has) Current = new Snapshot();
                return;
            }
            bool playing = AudioPeak.IsProcessAudible("cloudmusic.exe", 0.010);
            if (!string.Equals(title, _woTitle, StringComparison.Ordinal) ||
                !string.Equals(artist, _woArtist, StringComparison.Ordinal) || _woStamp == DateTime.MinValue)
            {
                _woTitle = title;
                _woArtist = artist;
                _woPos = 0;
                _woStamp = now;
                _woDur = NetEaseQueue.LookupDuration(title, artist);
                _woDurEstimated = false;
                if (!_woLogged)
                {
                    _woLogged = true;
                    LyricsService.Log("window mode: " + title + " - " + artist);
                }
                if (_woDur < 1)
                {
                    string t = title, a = artist;
                    var th = new Thread(delegate()
                    {
                        try
                        {
                            LyricDoc d = new LyricsService().Get(t, a, 0, false);
                            if (d == null || d.Lines == null || d.Lines.Count == 0) return;
                            double end = 0;
                            for (int i = 0; i < d.Lines.Count; i++)
                                if (d.Lines[i].Time > end) end = d.Lines[i].Time;
                            if (!string.Equals(_woTitle, t, StringComparison.Ordinal)) return;
                            double est = DurationFromLastLine(end);
                            if (est > 0)
                            {
                                _woDur = est;
                                _woDurEstimated = true;
                                LyricsService.Log("window dur est=" + est.ToString("0.0") + "s last="
                                    + end.ToString("0.0") + "s t=" + t);
                            }
                        }
                        catch { }
                    });
                    th.IsBackground = true;
                    th.Start();
                }
            }
            else if (_woPlaying)
            {
                _woPos += Math.Max(0.0, (now - _woStamp).TotalSeconds);
                _woStamp = now;
            }
            else
            {
                _woStamp = now;
            }
            _woPlaying = playing;
            var n = new Snapshot();
            n.Has = true;
            n.Aumid = "cloudmusic.exe";
            n.Title = title;
            n.Artist = artist;
            n.Album = "";
            n.Pos = TimeSpan.FromSeconds(Math.Max(0.0, _woPos));
            n.Dur = TimeSpan.FromSeconds(Math.Max(0.0, _woDur));
            n.DurEstimated = _woDurEstimated;
            n.Stamp = DateTimeOffset.Now;
            n.StampLocal = now;
            n.Playing = playing;
            n.PosUntrusted = true;
            Current = n;
        }

    }
}
