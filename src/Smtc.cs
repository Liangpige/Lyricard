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

    /// <summary>
    /// Polls the WinRT media session (GlobalSystemMediaTransportControls) on a background thread and
    /// exposes the latest snapshot plus transport commands. Apple Music updates its position only
    /// every few seconds, so the timeline is anchored and free-run instead of copied verbatim.
    /// </summary>
    public class SmtcService
    {
        GlobalSystemMediaTransportControlsSessionManager _mgr;
        GlobalSystemMediaTransportControlsSession _sess;
        Thread _thread;
        volatile bool _stop;

        // SMTC events only tell us "something moved"; the poll below still does the reading.
        // Each handler is kept in a field on purpose: a WinRT event that only holds a lambda can
        // be collected and then silently stop firing (the classic add_/token trap).
        readonly AutoResetEvent _wake = new AutoResetEvent(false);
        GlobalSystemMediaTransportControlsSession _subSess;
        Windows.Foundation.TypedEventHandler<GlobalSystemMediaTransportControlsSessionManager,
            Windows.Media.Control.CurrentSessionChangedEventArgs> _hManager;

        /// <summary>Asks the poll thread to read again right away (an event fired).</summary>
        void Wake()
        {
            try { _wake.Set(); } catch { }
        }

        /// <summary>Subscribes to the session we currently read; a no-op when it is the same one.</summary>
        void SubscribeSession(GlobalSystemMediaTransportControlsSession sess)
        {
            if (object.ReferenceEquals(sess, _subSess)) return;
            // The session object is remembered only so a re-read does not re-subscribe; there
            // are no subscriptions to detach any more (see the comment below).
            _subSess = sess;
            if (sess == null) return;
            // Session-level events are deliberately NOT subscribed (2026-12-10). With them the
            // process died with 0xC0000374 inside Windows.Media.MediaControl.dll: a minidump
            // caught the heap-failure path on a thread whose stack ran
            // ntdll -> MediaControl.dll -> clr -> MediaControl.dll. Dropping the subscription
            // removes the callback machinery entirely; the poll below (1 s playing, 2 s idle)
            // is the same cadence the app used for months without a single crash.
            // The manager-level event (CurrentSessionChanged) stays: it is cheap, lives for the
            // whole process, and only sets the wake signal.
        }

        /// <summary>
        /// What our own clock believes: the anchor, advanced by wall time while it was playing.
        /// This never overrides the session - it is what runs when nothing else answers - but it
        /// lets the chain report "clock" instead of silently pretending the position never moves.
        /// </summary>
        ClockReading FallbackReading()
        {
            ClockReading r = new ClockReading();
            if (!_anchorValid) return r;
            double dt = (DateTime.Now - _anchorAt).TotalSeconds;
            r.Valid = true;
            r.Pos = _anchorPos.TotalSeconds + (_anchorPlaying ? dt : 0.0);
            r.Dur = 0;
            r.Playing = _anchorPlaying;
            r.ConfidenceMs = 1000;
            r.Kind = "clock";
            return r;
        }

        public volatile Snapshot Current = new Snapshot();

        /// <summary>
        /// Set from config: take NetEase's track from its own window title instead of SMTC. For
        /// clients whose SMTC publisher is broken - the trade-offs (no transport control, guessed
        /// duration, online cover) are spelled out on the settings page.
        /// </summary>
        public static bool WindowMode;

        /// <summary>
        /// Set from the config: returns true when this AUMID belongs to a player the user has
        /// bound. Null (or a null config list) keeps the legacy Apple-Music-first behaviour.
        /// </summary>
        public static Func<string, bool> BoundMatch;
        /// <summary>True when the "waiting for music" idle card is allowed (Apple Music bound).</summary>
        public static bool AppleMusicWanted = true;

        /// <summary>Read KuGou's ini for its position at all. Off means KuGou is treated like
        /// any other player that publishes no position: the clock just free-runs.</summary>
        public static bool KugouIni = true;
        /// <summary>AUMIDs of every media session seen during the last poll, for the player list.</summary>
        public static string[] SessionAumids = new string[0];

        /// <summary>First session that is publishing but is not bound (null when none).</summary>
        public static string UnboundAumid;
        public bool ListenAll;

        byte[] _artBytes;
        string _artHash = "";          // FNV-1a of the cover currently on the card
        string _artPrevHash = "";      // hash of the previous track's cover
        bool _artPending;              // still waiting for THIS track's real cover
        DateTime _artDeadline;         // accept an unchanged picture after this (same album)
        DateTime _artWatchUntil;       // keep listening this long after a same-album accept
        DateTime _artNextTry;
        // Slow-watch cadence. Players hand out small sleeves (NetEase: 1.5-5 KB) and big ones
        // (Apple Music: ~290 KB); reading a 290 KB thumbnail every 1.5 s for a whole song is a lot
        // of churn for a check that almost never fires, so the big ones are watched more slowly.
        double _artWatchSec = 1.5;
        int _artTries;
        bool _artLoggedStale;
        string _artTrackKey = "";      // Aumid|Title of the track the artwork belongs to
        string _lastKey = "";
        // Timeline anchor: Apple Music refreshes Position only every ~3s while we poll at 5Hz,
        // so the anchor must NOT be re-stamped on every poll (the estimate would then crawl
        // forward 200ms and snap back, which reads as "歌词忽快忽慢").
        TimeSpan _anchorPos;
        DateTime _anchorAt;
        DateTime _clkLogAt = DateTime.MinValue;
        bool _anchorPlaying;
        bool _anchorValid;
        readonly IPlaybackClock _cdpClock = new CdpClock();
        IPlaybackClock _stopwatch;
        double _lastReported = -1;
        // When _lastReported last CHANGED. Apple publishes whole seconds; the moment a new
        // number appears is (approximately) the moment the audio crossed that second, so
        // "now - _lastRepAt" is the sub-second phase the reported value is missing. Seeding
        // mid-song with a flat lead ignored that phase and landed up to a second early --
        // which is exactly the "restart the card and the lyric jumps" report.
        DateTime _lastRepAt = DateTime.MinValue;
        // True while the anchor was seeded without knowing the sub-second phase (cold start:
        // we had no previous report to measure it from). The first report change after that
        // re-anchors precisely; it happens within a second of startup, usually before the
        // first lyric even arrives, and a sub-0.8s shift only slews the card's clock.
        bool _phasePending;
        int _frozenPolls;
        int _audiblePolls;
        double _deltaSum;
        int _deltaN;
        string _kugouLogged;
        DateTime _kugouStamp;
        long _cdpSeq;
        string _phLogged;

        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        static extern int GetWindowTextW(IntPtr h, System.Text.StringBuilder sb, int n);
        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        static extern int GetClassNameW(IntPtr h, System.Text.StringBuilder sb, int n);
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern bool EnumWindows(WinEnumProc cb, IntPtr lp);
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern int GetWindowThreadProcessId(IntPtr h, out int pid);
        delegate bool WinEnumProc(IntPtr h, IntPtr lp);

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
        /// Block until a WinRT operation finishes, without the 1 ms busy poll the old version used
        /// (it spun a core for up to the limit while a slow player answered). The Completed handler
        /// wakes us as soon as the projection reports the result.
        /// </summary>
        public static T Wait<T>(Windows.Foundation.IAsyncOperation<T> op, int limitMs = 20000)
        {
            if (op.Status == Windows.Foundation.AsyncStatus.Started)
            {
                using (var done = new ManualResetEventSlim(false))
                {
                    Windows.Foundation.AsyncOperationCompletedHandler<T> h = delegate { done.Set(); };
                    op.Completed = h;
                    try
                    {
                        if (!done.Wait(limitMs)) throw new Exception("winrt async timeout " + limitMs + "ms");
                    }
                    finally
                    {
                        try { op.Completed = null; } catch { }
                    }
                }
            }
            if (op.Status != Windows.Foundation.AsyncStatus.Completed)
                throw new Exception("winrt async " + op.Status);
            return op.GetResults();
        }

        static void WaitAction(Windows.Foundation.IAsyncAction a)
        {
            if (a.Status != Windows.Foundation.AsyncStatus.Started) return;
            using (var done = new ManualResetEventSlim(false))
            {
                Windows.Foundation.AsyncActionCompletedHandler h = delegate { done.Set(); };
                a.Completed = h;
                try { done.Wait(20000); }
                finally { try { a.Completed = null; } catch { } }
            }
        }

        /// <summary>
        /// Blocks until a transport action finishes and reports what the player said. The bool is
        /// worth reading: a shell session returns true without moving, so callers compare state
        /// afterwards instead of trusting it.
        /// </summary>
        static bool WaitAction(Windows.Foundation.IAsyncOperation<bool> a)
        {
            // 2.5 s is the ceiling: a media command that has not answered by then will not.
            // The old 20 s guard let one hung call keep the transport worker busy for a third
            // of a minute, which reads as "the buttons stopped working".
            if (a.Status == Windows.Foundation.AsyncStatus.Started)
            {
                using (var done = new ManualResetEventSlim(false))
                {
                    Windows.Foundation.AsyncOperationCompletedHandler<bool> h = delegate { done.Set(); };
                    a.Completed = h;
                    try { done.Wait(2500); }
                    finally { try { a.Completed = null; } catch { } }
                }
            }
            try { return a.Status == Windows.Foundation.AsyncStatus.Completed && a.GetResults(); }
            catch { return false; }
        }

        public void Start()
        {
            // Root the manager handler: a lambda that only lives in the event source can be
            // collected, and then CurrentSessionChanged silently stops arriving.
            if (_hManager == null)
            {
                _hManager = delegate { Wake(); };
            }
            _thread = new Thread(Loop);
            _thread.IsBackground = true;
            _thread.Name = "smtc-poll";
            _thread.Start();
        }

        public void Stop()
        {
            _stop = true;
        }

        // ---- window-only backend: NetEase's SMTC is unusable on some builds ----------------
        static string _woTitle, _woArtist;
        static double _woPos;
        static double _woDur;
        static DateTime _woStamp = DateTime.MinValue;
        static bool _woPlaying;
        static bool _woLogged;
        static bool _woDurEstimated;
        static string _kugouDurSeen = "";
        // Track whose clock the KuGou ini already drives. Sticky on purpose: one failed read
        // (the file is rewritten non-atomically, and a value older than 40 s is rejected) must
        // not hand this track to the generic seek detector, which would read the stale ini
        // number as a backward seek and jump the lyrics back to "waiting".
        static string _kugouIniKey = null;
        static string _kugouStaleLogged = null;
        static string _kugouNoIniSeen = "";
        string _kugouNoIniLogged = _kugouNoIniSeen;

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

        void Loop()
        {
            while (!_stop)
            {
                try
                {
                    if (WindowMode)
                    {
                        PollWindowOnly();
                        _wake.WaitOne(300);
                        continue;
                    }

                    if (_mgr == null)
                    {
                        _mgr = Wait(GlobalSystemMediaTransportControlsSessionManager.RequestAsync());
                        if (_mgr != null)
                        {
                            try { _mgr.CurrentSessionChanged += _hManager; } catch { }
                        }
                    }

                    // Hard preference for Apple Music: the card is an Apple Music companion, so an
                    // existing (even paused) Apple Music session always wins over other players.
                    // "Listen to all players" only kicks in when Apple Music has no session at all.
                    var sessions = _mgr.GetSessions();
                    var ids = new System.Collections.Generic.List<string>(sessions.Count);
                    for (int i = 0; i < sessions.Count; i++)
                        ids.Add(sessions[i].SourceAppUserModelId ?? "");
                    SessionAumids = ids.ToArray();

                    GlobalSystemMediaTransportControlsSession pick = null;
                    string pickSig = "";
                    bool pickAdvancing = false;
                    var bound = BoundMatch;
                    if (bound != null)
                    {
                        // Bindings win: anything the user did not bind is ignored entirely (that is
                        // also how browsers stay out of the card).
                        //
                        // One AUMID can own several sessions. NetEase keeps a real one next to
                        // shells that still carry the previous track and answer commands with
                        // "true" without moving, so "the first bound session" handed every button
                        // to a shell. Rank them instead - and keep the pick sticky: the order of
                        // GetSessions() is not documented, and a pick that flips every 300 ms
                        // resets the artwork pipeline and sends the next click to the wrong session.
                        GlobalSystemMediaTransportControlsSession curSess = null;
                        int curScore = int.MinValue;
                        bool curAdvancing = false;
                        bool curPlaying = false;
                        GlobalSystemMediaTransportControlsSession best = null;
                        int bestScore = int.MinValue;
                        string bestSig = "";
                        string bestId = "";
                        bool bestPlaying = false;
                        bool bestSolid = false;
                        bool bestAdvancing = false;
                        GlobalSystemMediaTransportControlsSession second = null;
                        int secondScore = int.MinValue;

                        // Which session is "ours"? The signature cannot answer that on its own:
                        // several shells of the same player share it, and then the first match in
                        // an undocumented order would stand in for the session we actually read.
                        // Prefer the object identity, and only fall back to the signature when the
                        // manager hands out fresh wrappers.
                        bool curByRef = false;
                        for (int i = 0; i < sessions.Count; i++)
                        {
                            var probe = sessions[i];
                            if (ReferenceEquals(probe, _sess) && bound(probe.SourceAppUserModelId ?? ""))
                            { curByRef = true; break; }
                        }

                        for (int i = 0; i < sessions.Count; i++)
                        {
                            var cand = sessions[i];
                            if (!bound(cand.SourceAppUserModelId ?? "")) continue;
                            string sig;
                            bool advancing, playing, solid;
                            int score = ScoreSession(cand, out sig, out advancing, out playing, out solid);
                            bool isCur = curByRef ? ReferenceEquals(cand, _sess)
                                                  : (curSess == null && sig == _pickSig);
                            if (isCur) { curSess = cand; curScore = score; curAdvancing = advancing; curPlaying = playing; }
                            if (score > bestScore)
                            {
                                second = best;
                                secondScore = bestScore;
                                best = cand;
                                bestScore = score;
                                bestSig = sig;
                                bestPlaying = playing;
                                bestSolid = solid;
                                bestAdvancing = advancing;
                                bestId = cand.SourceAppUserModelId ?? "";
                            }
                            else if (score > secondScore)
                            {
                                second = cand;
                                secondScore = score;
                            }
                        }

                        // Sticky pick: only give up the session we are reading when the challenger
                        // is clearly better, and only after it has led for two polls in a row. A
                        // session whose position is advancing is never abandoned.
                        if (best != null && curSess != null && !ReferenceEquals(best, curSess))
                        {
                            bool switchNow = false;
                            // A session that is actually playing beats one that only carries a
                            // timeline: NetEase keeps a paused session with yesterday's track
                            // next to the live one, and the paused one scores 7 while the live
                            // one scores 8 - never enough for the +3 barrier, so the card sat
                            // frozen on the paused session (no lyric advance, no spin).
                            // Require a loaded track (timeline + position) as well: a shell that
                            // merely answers "Playing" would otherwise win the promotion and then
                            // sit at position zero forever - the same freeze, one session over.
                            bool bestAudible = bestPlaying && SessionAudible(bestId);
                            bool promote = !curPlaying && bestPlaying && (bestSolid || bestAudible);
                            if (promote && !bestSolid)
                                LyricsService.Log("smtc promote audible aumid=" + bestId + " score=" + bestScore);
                            if (!curAdvancing && (promote || bestScore >= curScore + 3))
                            {
                                if (bestSig == _challengerSig) _challengerPolls++;
                                else { _challengerSig = bestSig; _challengerPolls = 1; }
                                if (_challengerPolls >= 2) switchNow = true;
                            }
                            if (!switchNow)
                            {
                                best = curSess;
                                bestScore = curScore;
                                bestSig = _pickSig;
                            }
                            else { _challengerSig = ""; _challengerPolls = 0; }
                        }
                        else { _challengerSig = ""; _challengerPolls = 0; }

                        pick = best;
                        pickSig = bestSig;
                        pickAdvancing = bestAdvancing;
                        _pickScore = bestScore;
                        _altSess = (second != null && !ReferenceEquals(second, best)) ? second : null;
                    }
                    else
                    {
                        for (int i = 0; i < sessions.Count; i++)
                        {
                            var s = sessions[i];
                            string id = s.SourceAppUserModelId ?? "";
                            if (id.IndexOf("applemusic", StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                pick = s;
                                break;
                            }
                        }
                        if (pick == null && ListenAll)
                        {
                            try { pick = _mgr.GetCurrentSession(); }
                            catch { pick = null; }
                            if (pick == null && sessions.Count > 0) pick = sessions[0];
                        }
                        _altSess = null;
                        _pickScore = 0;
                    }
                    if (pick != null && pickSig.Length == 0)
                    {
                        try
                        {
                            var ptl = pick.GetTimelineProperties();
                            pickSig = SessionSignature(pick, ptl.StartTime, ptl.EndTime);
                        }
                        catch { pickSig = (pick.SourceAppUserModelId ?? "") + "|0|e"; }
                    }

                    UnboundAumid = null;
                    if (pick == null && bound != null && sessions.Count > 0)
                    {
                        for (int i = 0; i < sessions.Count; i++)
                        {
                            string uid = sessions[i].SourceAppUserModelId ?? "";
                            if (uid.Length == 0 || Players.IsBrowser(uid)) continue;
                            UnboundAumid = uid;
                            break;
                        }
                    }

                    if (pick == null)
                    {
                        // Windows occasionally hands back an empty session list after sleep/resume
                        // or a player restart even though audio is still coming out. The manager
                        // object itself goes stale, so retrying GetSessions() forever finds nothing.
                        // After ~5 s of empty polls with sound on the machine, drop the manager and
                        // ask for a fresh one.
                        if (sessions.Count == 0)
                        {
                            _emptyPolls++;
                            if (_emptyPolls >= 15)
                            {
                                _emptyPolls = 0;
                                var none = new System.Collections.Generic.HashSet<string>();
                                if (AudioPeak.AudiblePlayerWithoutSession(none) != null)
                                {
                                    _mgr = null;
                                    LyricsService.Log("smtc manager reset after empty polls");
                                }
                            }
                        }
                        else _emptyPolls = 0;
                        if (Current.Has) Current = new Snapshot();
                        _sess = null;
                        Thread.Sleep(300);
                        continue;
                    }
                    _emptyPolls = 0;

                    // Ghost session: NetEase (and a few others) leave an SMTC entry behind after the
                    // window is closed, so the card used to stay on screen with the last song. If the
                    // owning process is gone and nothing is audible for ~1s, treat it as "no session"
                    // so the card disappears together with the player.
                    bool ghost = IsGhost(pick);
                    if (ghost && pickAdvancing)
                    {
                        // A session whose position is moving is alive no matter what process
                        // enumeration says. Low-integrity builds of Lyricard cannot see packaged
                        // apps (Apple Music), and a transient enumeration failure used to drop a
                        // perfectly live session every 300 ms, leaving the idle card with a play
                        // icon over running music.
                        ghost = false;
                    }
                    if (ghost)
                    {
                        LyricsService.Log("smtc ghost dropped aumid=" + (pick.SourceAppUserModelId ?? "?"));
                        if (Current.Has) Current = new Snapshot();
                        _sess = null;
                        Thread.Sleep(300);
                        continue;
                    }

                    // One line whenever the selected session changes: which player, what it
                    // claims, and whether its own audio meter backs that claim. Enough to answer
                    // "why did the card pop up while I was watching a video" from the log alone.
                    string pickId = pick.SourceAppUserModelId ?? "";
                    // The key carries the timeline and the track length, because one AUMID can own
                    // several sessions and a switch between them is invisible with the AUMID alone.
                    string claim = "?";
                    try { claim = pick.GetPlaybackInfo().PlaybackStatus.ToString(); } catch { }
                    // Status is part of the log key on purpose: the session identity does not change
                    // when playback starts or stops, and a pick line with a stale score is worse
                    // than one extra line per play/pause.
                    string pickLogKey = pickSig + "|" + claim;
                    if (pickLogKey != _pickLogged)
                    {
                        _pickLogged = pickLogKey;
                        LyricsService.Log("smtc pick aumid=" + pickId + " status=" + claim
                            + " timeline=" + (pickSig.EndsWith("|t") ? "y" : "n")
                            + " score=" + _pickScore
                            + " audible=" + (SessionAudible(pickId) ? "y" : "n"));
                    }

                    // Remember the choice before reading: if the read throws, commands still go to
                    // the session we ranked first instead of the previous (possibly shell) one.
                    _sess = pick;
                    SubscribeSession(pick);
                    _pickSig = pickSig;
                    Read(pick);
                    _failPolls = 0;
                }
                catch (Exception ex)
                {
                    // Hold the last good snapshot: blanking the card for a hiccup makes it flash
                    // away and back, which is far worse than showing a stale second of metadata.
                    _failPolls++;
                    LyricsService.Log("smtc poll fail " + _failPolls + ": " + ex.GetType().Name + " " + ex.Message);
                    if (_failPolls >= 5)
                    {
                        _mgr = null;
                        _sess = null;
                        SubscribeSession(null);
                        if (Current.Has) Current = new Snapshot();
                    }
                    _wake.WaitOne(800);
                }
                // The card clock interpolates between reads, so the fallback poll only has to
                // catch what the events miss (players that never raise them). Events wake us
                // immediately; otherwise 1 s while audio moves, 2 s when idle.
                _wake.WaitOne(Current.Has && Current.Playing ? 1000 : 2000);
            }
        }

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

        // Last position per session signature: "the position moved since the previous poll" is
        // the only evidence that separates a live session from a shell replaying an old track.
        readonly System.Collections.Generic.Dictionary<string, double> _lastPos =
            new System.Collections.Generic.Dictionary<string, double>();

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

        int _failPolls;
        int _emptyPolls;
        int _ghostPolls;
        // Last values that did read cleanly, so one flaky call out of three does not cost the
        // whole snapshot: some players (NetEase in particular) answer property and timeline
        // requests unevenly, and dropping the snapshot made the card vanish mid-song.
        string _fbAumid = "";
        string _fbTitle = "";
        string _fbArtist = "";
        string _fbAlbum = "";
        TimeSpan _fbDur;
        string _fbLogged = "";
        string _pickLogged;
        // Session picking (see Loop): signature of the session being read, its score, the
        // challenger we are watching, and the runner-up used when a transport command dies.
        string _pickSig = "";
        int _pickScore;
        string _challengerSig = "";
        int _challengerPolls;
        GlobalSystemMediaTransportControlsSession _altSess;
        string _trustKey = "";
        bool _trusted = true;
        string _durLogged;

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

        void Read(GlobalSystemMediaTransportControlsSession s)
        {
            var np = new Snapshot();
            np.Has = true;
            np.Aumid = s.SourceAppUserModelId ?? "";

            bool samePlayer = _fbAumid == np.Aumid && (_fbTitle ?? "").Length > 0;
            GlobalSystemMediaTransportControlsSessionMediaProperties props = null;
            try
            {
                props = Wait(s.TryGetMediaPropertiesAsync(), 1500);
                np.Title = props.Title ?? "";
                np.Artist = props.Artist ?? "";
                np.Album = props.AlbumTitle ?? "";
            }
            catch (Exception ex)
            {
                // Keep the last title on a hiccup, but only for the same player: showing the
                // previous player's song under a new AUMID would be a lie the user can see.
                if (!samePlayer) throw;
                np.Title = _fbTitle;
                np.Artist = _fbArtist;
                np.Album = _fbAlbum;
                LogStale("props", np.Aumid, ex);
            }

            // NetEase publishes "Loading" with no artist while it buffers, and some builds keep
            // publishing it long after the song is audible. That is not a new track: keep the last
            // real one, otherwise the card reads "Loading" for the whole session.
            bool placeholder = false;
            if (IsPlaceholderTitle(np.Title))
            {
                // NetEase's SMTC publisher can spend a whole session on "Loading". Its own main
                // window still carries "Song - Artist" and follows playback, so read that first;
                // holding the previous title only as a last resort.
                string wnArtist = "";
                string wnTitle = Players.IsNetEase(np.Aumid)
                    ? NetEaseWindowTrack(out wnArtist) : null;
                if (!string.IsNullOrEmpty(wnTitle))
                {
                    np.Title = wnTitle;
                    np.Artist = wnArtist;
                    np.Album = "";
                }
                else if (samePlayer)
                {
                    np.Title = _fbTitle;
                    np.Artist = _fbArtist;
                    np.Album = _fbAlbum;
                }
                placeholder = true;
                if (_phLogged != np.Aumid)
                {
                    _phLogged = np.Aumid;
                    LyricsService.Log("smtc placeholder ignored " + np.Aumid);
                }
            }

            // A new song must never inherit the previous one's anchor: otherwise the first poll
            // predicts 16s into a song that just started at 0, marks it "untrusted" and the bar
            // sits still for the whole track.
            bool newTrack = np.Key != _lastKey;
            if (newTrack)
            {
                _lastKey = np.Key;
                _anchorValid = false;
                _frozenPolls = 0;
                _lastReported = -999;
                _trusted = true;
                // A length belongs to one song. Keeping the previous one here showed the new
                // track with the old track's scale until something measured it again.
                _fbDur = TimeSpan.Zero;
                _trustKey = (np.Aumid ?? "") + "|" + (np.Title ?? "");
            }

            var pb = s.GetPlaybackInfo();
            np.Playing = pb.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;

            // Trust the speakers over the reported state: NetEase Cloud Music keeps
            // saying "Paused" while it is audibly playing, which froze the lyric clock
            // (and made it look like the lyrics never loaded). Require ~0.6s of sound
            // so a single UI beep cannot flip the play icon.
            if (SessionAudible(np.Aumid)) _audiblePolls++;
            else _audiblePolls = 0;
            // ~1 s of real sound before we overrule a "paused" report; a short fade-out or a beep
            // from another app must not resurrect the play icon.
            if (!np.Playing && _audiblePolls >= 5) np.Playing = true;

            bool tlOk = false;
            TimeSpan tlPos = TimeSpan.Zero;
            TimeSpan tlStart = TimeSpan.Zero;
            TimeSpan tlEnd = TimeSpan.Zero;
            try
            {
                var tl = s.GetTimelineProperties();
                tlPos = tl.Position;
                tlStart = tl.StartTime;
                tlEnd = tl.EndTime;
                tlOk = true;
            }
            catch (Exception ex)
            {
                if (!samePlayer) throw;
                tlEnd = _fbDur;
                LogStale("timeline", np.Aumid, ex);
            }
            np.Dur = tlEnd > tlStart ? (tlEnd - tlStart) : TimeSpan.Zero;
            np.Start = tlOk ? tlStart : TimeSpan.Zero;
            // NetEase reports EndTime = 0; its own play queue still knows the real length, and the
            // progress bar has no scale without it.
            if (np.Dur.TotalSeconds < 1 && Players.IsNetEase(np.Aumid))
            {
                double known = NetEaseQueue.LookupDuration(np.Title, np.Artist);
                if (known > 1)
                {
                    np.Dur = TimeSpan.FromSeconds(known);
                    if (_durLogged != np.Title)
                    {
                        _durLogged = np.Title;
                        LyricsService.Log("netease dur from queue " + known.ToString("0.0") + "s " + np.Title);
                    }
                }
            }
            // A placeholder reading carries no duration either; the last real one still applies.
            if (placeholder && np.Dur.TotalSeconds < 1 && _fbDur.TotalSeconds > 1) np.Dur = _fbDur;

            // KuGou publishes no position at all: no debug port (its UI is drawn with Skia),
            // an empty accessibility tree, and a media session whose position and duration
            // stay at zero. It does write the real position into its own ini about every
            // thirty seconds, so anchor on that and let our clock carry the gap.
            bool kugouDriven = false;
            // Remembers which track already reported its lyric-derived length, so the log line
            // appears once per song instead of on every poll.
            string _kugouDurKey = _kugouDurSeen;
            if (Players.IsKugou(np.Aumid))
            {
                double kpos = 0.0, kage = 0.0;
                string kname = null;
                // The ini is the only source of KuGou's position, and it can be switched off
                // (config `KugouIni`). Its length does not have to come from there, so the bar
                // keeps a scale even when the position is left alone.
                bool iniOk = KugouIni && KugouState.TryRead(out kpos, out kage, out kname) &&
                             KugouState.TitleMatches(kname, np.Title);
                if (iniOk) { kugouDriven = true; _kugouIniKey = np.Key; }
                else if (_kugouIniKey != null && _kugouIniKey == np.Key)
                {
                    // This track already proved the ini drives it; keep that even while a single
                    // read fails. The clock simply free-runs until the next write lands.
                    kugouDriven = true;
                    if (_kugouStaleLogged != np.Key)
                    {
                        _kugouStaleLogged = np.Key;
                        LyricsService.Log("kugou ini unreadable; clock keeps free-running (no seek)");
                    }
                }

                // KuGou never publishes a length, so the bar would have no scale at all.
                // Runs on every tick: the probe below finishes asynchronously and the next
                // tick has to pick the number up. Probing is de-duplicated inside.
                if (np.Dur.TotalSeconds < 1)
                {
                    double knownDur = LyricsService.DurationOf(np.Title, np.Artist);
                    // KuGou knows the length but never publishes it. Its own catalogue
                    // answers by the hash the ini wrote - exact, and immune to the version
                    // suffixes and covers that make title matching unreliable. The lookup
                    // runs in the background, so this tick may still get zero.
                    double hashDur = (KugouIni && knownDur <= 1) ? KugouState.DurationByHash(KugouState.Hash) : 0.0;
                    if (knownDur > 1)
                    {
                        np.Dur = TimeSpan.FromSeconds(knownDur);
                        np.DurEstimated = false;
                    }
                    else if (hashDur > 1)
                    {
                        np.Dur = TimeSpan.FromSeconds(hashDur);
                        np.DurEstimated = false;
                        if (_kugouDurKey != np.Key)
                        {
                            _kugouDurKey = np.Key;
                            _kugouDurSeen = np.Key;
                            LyricsService.Log("kugou dur by hash=" + hashDur.ToString("0.0") + "s t=" + np.Title);
                        }
                    }
                    else
                    {
                        // KuGou publishes no length at all. If its lyric is already in hand,
                        // the last timestamp is a usable end: the bar needs a scale, and being
                        // a few seconds off beats having no bar at all. Marked as an estimate
                        // so nothing downstream pretends it came from the player. The probe
                        // below still runs and will replace this with a measured length.
                        double last = LyricsService.LastLineSeconds(np.Title, np.Artist);
                        double est = DurationFromLastLine(last);
                        if (est > 0)
                        {
                            np.Dur = TimeSpan.FromSeconds(est);
                            np.DurEstimated = true;
                            // Once per track: the estimate is the same every tick until the
                            // probe replaces it, and a line per 300 ms poll is just noise.
                            if (_kugouDurKey != np.Key)
                            {
                                _kugouDurKey = np.Key;
                                _kugouDurSeen = np.Key;
                                LyricsService.Log("kugou dur est=" + est.ToString("0.0") + "s last=" + last.ToString("0.0") + "s t=" + np.Title);
                            }
                        }
                        LyricsService.PrimeDurationAsync(np.Title, np.Artist);
                    }
                }
                if (iniOk)
                {
    DateTime ks = KugouState.Stamp;
                    if (ks != _kugouStamp)
                    {
                        // A new write: re-anchor once and let our own clock carry the next
                        // thirty seconds. Re-planting the same value every tick would drag the
                        // bar back by however long we had already run since the write.
                        _kugouStamp = ks;
                        double live = kpos + (np.Playing ? kage : 0.0) + KugouState.UILag;
                        // Our clock may already be a few tenths past the freshly written anchor
                        // (the file lags the window and both estimates are coarse), and stepping
                        // back for that reads as a stutter. But a large gap means our clock ran
                        // while the player was paused: KuGou keeps claiming it is playing, so the
                        // file is the only honest witness there. Only absorb the small case.
                        // Adopt the file's number every time. The old rule ("never step back while
                        // the drift is below three seconds") sounded safe, but it let our own clock
                        // keep whatever lead it had picked up: each interval the estimate stayed a
                        // little ahead, the fresher write was ignored, and the lyrics ended up early
                        // by a margin that grew as the track went on.
                        double err = 0.0;
                        bool haveErr = false;
                        if (_anchorValid)
                        {
                            double nowEst = _anchorPos.TotalSeconds +
                                            (_anchorPlaying ? (DateTime.Now - _anchorAt).TotalSeconds : 0.0);
                            err = live - nowEst;
                            haveErr = true;
                            if (err < -2.0 || err > 2.0)
                                LyricsService.Log("kugou big jump " + err.ToString("0.00") + "s");
                        }
                        if (np.Dur.TotalSeconds > 1 && live > np.Dur.TotalSeconds) live = np.Dur.TotalSeconds;
                        if (live < 0) live = 0;
                        tlOk = true;
                        tlPos = TimeSpan.FromSeconds(live);
                        tlStart = TimeSpan.Zero;
                        _anchorValid = false;      // take this reading as the new anchor
                        _frozenPolls = 0;
                        // This number is the player's own, not a guess: whatever SMTC was
                        // claiming before the anchor arrived does not taint it.
                        _trusted = true;
                        // One line per write (about every thirty seconds): enough to see the
                        // clock being pushed around without flooding the log.
                        LyricsService.Log("kugou anchor pos=" + kpos.ToString("0.0") + " age=" +
                                          kage.ToString("0.0") + " live=" + live.ToString("0.0") +
                                          (haveErr ? " err=" + err.ToString("0.00") : ""));
                        if (_kugouLogged != np.Key)
                        {
                            _kugouLogged = np.Key;
                            LyricsService.Log("kugou ini pos=" + kpos.ToString("0.0") + "s age=" +
                                              kage.ToString("0.0") + "s live=" + live.ToString("0.0") +
                                              "s file=" + kname);
                        }
                    }
                    else
                    {
                        // Same reading as last tick. KuGou's own timeline still hands back a
                        // zero here, and believing it would drag the bar to the start and mark
                        // the position untrusted; let our clock carry the gap instead.
                        tlOk = false;
                    }
                }
                else
                {
                    // No ini (not installed, moved, unreadable, or switched off): KuGou's SMTC
                    // timeline is a constant zero, and treating that as a real reading pins the
                    // bar at the start for the whole song. Refusing it lets the clock chain fall
                    // through to the stopwatch, which starts at zero on every track and advances
                    // with wall time - the same behaviour the player had before the ini existed,
                    // so a user without it loses nothing.
                    tlOk = false;
                    if (_kugouNoIniLogged != np.Key)
                    {
                        _kugouNoIniLogged = np.Key;
                        LyricsService.Log("kugou running on the fallback clock (no ini)");
                    }
                }
            }
            // Optional: a CEF player started with its debug port answers with the media element's
            // own clock, which is far better than what some clients publish over SMTC. The clocks
            // are tried in order; a source that stops answering silently loses its turn, and every
            // switch is logged once ("clock source -> ...") so a bug report can name the winner.
            ClockReading sessionReading = new ClockReading();
            sessionReading.Valid = tlOk;
            sessionReading.Pos = (tlPos - tlStart).TotalSeconds;
            sessionReading.Dur = np.Dur.TotalSeconds;
            sessionReading.Playing = np.Playing;
            sessionReading.ConfidenceMs = 400;
            sessionReading.Kind = "smtc";
            if (_stopwatch == null) _stopwatch = new StopwatchClock(FallbackReading);
            ClockReading picked;
            // The debug port belongs to exactly one player, and the picked session may be a
            // different one (both running at once is the normal case). A port that cannot name
            // its player is not trusted either: mixing them moves the card to a stranger's clock.
            string cdpKey = CdpBridge.PlayerKey;
            PlayerInfo cdpPlayer = Players.MatchAumid(np.Aumid);
            bool cdpFits = CdpBridge.Enabled && cdpKey.Length > 0 &&
                           cdpPlayer != null && cdpKey == cdpPlayer.Key;
            bool read = PlaybackClocks.Read(cdpFits ? _cdpClock : null, new FixedClock(sessionReading), _stopwatch, out picked);
            if (!cdpFits && CdpBridge.Enabled && (DateTime.Now - CdpBridge.GateLogAt).TotalSeconds > 10)
            {
                // The reader runs but this session is not its player: say so once in a while.
                CdpBridge.GateLogAt = DateTime.Now;
                LyricsService.Log("cdp gate off " + CdpBridge.State());
            }
            if (cdpFits && (picked.Kind == null || picked.Kind != "cdp"))
            {
                // Once every five seconds is enough to see a stuck gate without flooding the log.
                if ((DateTime.Now - CdpBridge.GateLogAt).TotalSeconds > 5)
                {
                    CdpBridge.GateLogAt = DateTime.Now;
                    LyricsService.Log("cdp gate no-win " + CdpBridge.State());
                }
            }
            if (read && picked.Kind == "cdp")
            {
                tlOk = true;
                tlPos = TimeSpan.FromSeconds(picked.Pos);
                tlStart = TimeSpan.Zero;
                if (picked.Dur > 0.5) np.Dur = TimeSpan.FromSeconds(picked.Dur);
                np.Playing = picked.Playing;
            }

            var nowLocal = DateTime.Now;
            // Everything the card shows is relative to the timeline start (normally 0), so a
            // stream with a non-zero start still lines its bar, lyrics and seek up correctly.
            double reported = tlOk ? (tlPos - tlStart).TotalSeconds : (_anchorValid ? _anchorPos.TotalSeconds : 0.0);
            bool frozen = false;
            double predicted = 0.0;
            // Measured by ear (2026-12-10): with the clock anchored on the reported second the
            // lyrics ran 1.6s late, so Apple's timeline trails the audio output by that much.
            // Every other player reports the output position directly and must see none of
            // this; the per-player numbers live in Players so the two can never drift apart.
            bool phaseComp = Players.NeedsSecondCompensation(np.Aumid);
            double reportLag = Players.ReportLagSeconds(np.Aumid);
            if (!_anchorValid)
            {
                // Start our free-run clock slightly ahead of the truncated value: the app reports
                // whole seconds, so the true position at that instant is somewhere in [P, P+1).
                //
                // Apple's timeline runs about 1.6s behind the audio (whole seconds, published a
                // beat late). At a track change the report is fresh (~0.00 while the audio is still
                // in its first second), so the usual +0.35 is right; when we first see the track
                // mid-song the value we read is already that stale, and seeding from it planted the
                // rest of the song ~1.2s behind -- which is why the lyric offset used to "change
                // after closing and reopening the card" (2026-12-10). Match the audio in both cases:
                // no lead at the head of a song, the full report lag in the middle of one.
                // Sub-second phase: a whole-second report is up to 1s stale by the time we
                // read it. If the number changed recently, the audio is (now - change) past it.
                // The sub-second phase guess exists only because Apple truncates to whole
                // seconds. An exact reporter's value is the output position already, so adding
                // a lead there would make its lyrics early -- keep this block Apple-only.
                double phase = 0.0;
                _phasePending = false;
                if (phaseComp)
                {
                    phase = 0.5;
                    if (_lastRepAt > DateTime.MinValue && _lastReported >= 0.0
                        && Math.Abs(_lastReported - reported) < 1.5)
                        phase = Math.Max(0.0, Math.Min(0.98, (DateTime.Now - _lastRepAt).TotalSeconds));
                    _phasePending = !(_lastRepAt > DateTime.MinValue && _lastReported >= 0.0
                        && Math.Abs(_lastReported - reported) < 1.5);
                }
                double seedLead = reportLag + (phaseComp ? 0.05 + phase : 0.0);
                double seed = reported + seedLead;
                LyricsService.Log("smtc seed reported=" + reported.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)
                    + " lead=" + seedLead.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)
                    + " -> " + seed.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)
                    + " profile=" + (phaseComp ? "apple" : "plain"));
                _anchorPos = TimeSpan.FromSeconds(seed);
                _anchorPlaying = np.Playing;
                _anchorAt = nowLocal;
                _anchorValid = true;
            }
            else if (np.Playing != _anchorPlaying)
            {
                // Play state changed. Do NOT re-read the reported position here: clients that lie
                // report 0.35 while playing and 0.0 the moment you pause, which used to restart the
                // bar. Freeze the clock where our own estimate says it is.
                double est = _anchorPos.TotalSeconds + (_anchorPlaying ? (nowLocal - _anchorAt).TotalSeconds : 0.0);
                if (est < 0 || est > np.Dur.TotalSeconds + 1.0) est = (tlOk ? tlPos - tlStart : tlPos).TotalSeconds;
                _anchorPos = TimeSpan.FromSeconds(est);
                _anchorAt = nowLocal;
                _anchorPlaying = np.Playing;
            }
            else
            {
                // Some players (Win32 media clients, browser sessions) report a frozen position:
                // they keep saying 0 while audio is playing. Correcting against that value would
                // drag our clock back to zero every few seconds, which looks like "lyrics never
                // advance". Track how long the reported number has been identical and switch to
                // free-run while it is frozen; the first change resumes normal correction.
                // Half a second of tolerance: some clients (MD3Music) jitter by tenths while
                // the position is actually stuck, and a 1 ms epsilon made every tick look like
                // fresh data -- the clock then kept re-syncing to the stale value and the bar
                // visibly snapped backwards every few seconds.
                // Did the player actually give us a new number this poll? A chunked timeline
                // (Apple Music: whole seconds, refreshed every 3-8 s) repeats the same value for
                // seconds at a time; correcting against a repeat is what dragged the clock back
                // every poll during a song's first seconds.
                bool reportedMoved = Math.Abs(reported - _lastReported) >= 0.5;
                // A seek shows up as one big jump between polls; drifting 1% slower than wall
                // clock does not. Only the former may re-anchor a free-running clock.
                double repJump = _lastReported > 0.0 ? Math.Abs(reported - _lastReported) : 0.0;
                if (kugouDriven)
                {
                    // KuGou's number only changes when its ini is rewritten (about every 30 s);
                    // between writes our own clock is the better source, so an unchanged value
                    // there is the design, not a frozen player.
                    _frozenPolls = 0;
                    _lastReported = reported; _lastRepAt = nowLocal;
                }
                else if (!reportedMoved) _frozenPolls++;
                else
                {
                    _frozenPolls = 0;
                    _lastReported = reported;
                    _lastRepAt = nowLocal;
                    if (_phasePending && phaseComp && !kugouDriven)
                    {
                        // The audio crossed this second just now: re-anchor exactly.
                        _phasePending = false;
                        _anchorPos = TimeSpan.FromSeconds(reported + reportLag + 0.05);
                        _anchorAt = nowLocal;
                        _anchorPlaying = np.Playing;
                        LyricsService.Log("smtc phase pin reported="
                            + reported.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture));
                    }
                }
                frozen = !kugouDriven && _frozenPolls > 15;   // ~3s at the 200ms poll rate

                // Apple reports the position truncated to whole seconds and refreshes it in
                // 3-8s chunks, so it is only good to a second or two. Our own clock runs at 1x:
                // treat small deviations as staleness, and only correct real discontinuities.
                predicted = _anchorPos.TotalSeconds + (np.Playing ? (nowLocal - _anchorAt).TotalSeconds : 0.0);
                // Apple's timeline trails the audio by ~1.6s (whole seconds, published a beat late),
                // so the clock we want is reported+1.6, not reported. Everything below measures the
                // error against that target: err>0 means we are behind the audio. Driving towards
                // reported instead (err = delta) made the clock settle ~1.2s late on songs whose
                // first report arrived before the audio really started, which is the "starts at
                // 0.0, ends up needing 1.2" report (2026-12-10, R.E.D.).
                // Measured by ear on 2026-12-10: after a mid-song restart with the clock
                // anchored exactly on the reported second, lyrics ran 1.6s late. Apple's
                // timeline is the decoder position, the speakers are a buffer further on.

                double delta = reported - predicted;
                double err = delta + reportLag;
                double ad = Math.Abs(err);
                np.PosFrozen = frozen;
                // A player with a laggy timeline (NetEase, KuGou) never updates the position, so
                // "frozen" tells us nothing about a seek: the user dragging the bar backwards would
                // look exactly like the bogus jump-to-zero on pause. Distinguish them by value and
                // state: a *playing* player that suddenly reports a plausible, much smaller number
                // (> 1 s, so not the 0.3 s lie) really was moved.
                // While KuGou's ini drives the clock the reported value is our own anchor, so
                // the growing gap to "predicted" is not a seek - treating it as one dragged the
                // bar back every few seconds.
                bool seekBack = Players.IsBackwardSeek(kugouDriven, Players.IsLaggyTimeline(np.Aumid),
                                                       np.Playing, reported, _lastReported, delta);
                // The DevTools reading is the player's own progress bar, not a guess: a jump is a
                // real seek, so follow it immediately - playing or paused - and skip the "laggy
                // timeline" heuristics that exist only because NetEase's SMTC numbers wander.
                bool cdpTrusted = picked.Kind != null && picked.Kind == "cdp";
                if (cdpTrusted)
                {
                    // Anchor once per *sample*, not once per tick. The cache can be up to 2.5 s
                    // old, so re-anchoring every poll made the card run ahead of it and then
                    // snap back - the bar visibly bounced. Age-compensating the sample keeps
                    // the position monotonic between samples.
                    long seq = CdpBridge.SampleSeq;
                    if (seq != _cdpSeq)
                    {
                        _cdpSeq = seq;
                        double age = (nowLocal - CdpBridge.SampleAt).TotalSeconds;
                        if (age < 0) age = 0;
                        if (age > 1.5) age = 1.5;
                        _anchorPos = TimeSpan.FromSeconds(reported + age);
                        _anchorAt = nowLocal;
                        _frozenPolls = 0;
                        _lastReported = reported;
                        frozen = false;
                    }
                }
                else if (seekBack)
                {
                    LyricsService.Log("smtc seek-follow reported=" + reported.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)
                        + " predicted=" + predicted.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture));
                    _anchorPos = TimeSpan.FromSeconds(reported + 0.35);
                    _anchorAt = nowLocal;
                    _frozenPolls = 0;
                    _lastReported = reported;
                    _trusted = true;
                    frozen = false;
                }
                else if (frozen)
                {
                    // Reported value is stale or never updated (NetEase stays at 0.35 forever, and a
                    // pause makes it look like a seek to zero). Keep our own clock and re-anchor to
                    // the predicted value so nothing jumps when the number finally moves again.
                    _anchorPos = TimeSpan.FromSeconds(predicted);
                    _anchorAt = nowLocal;
                }
                else if ((repJump > 2.5 || ad > 8.0) && !Players.IsLaggyTimeline(np.Aumid))
                {
                    // Not for NetEase / KuGou / MD3Music: their "position" wanders (0.35 for a
                    // while, then a jump to a number tens of seconds off), and re-anchoring to
                    // it made the bar - and the lyric line - snap backwards mid-song.
                    LyricsService.Log("smtc resync seek jump="
                        + repJump.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)
                        + " delta=" + err.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)
                        + " reported=" + reported.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)
                        + " frozen=" + frozen + " play=" + np.Playing);
                    _anchorPos = TimeSpan.FromSeconds(reported + reportLag);
                    _anchorAt = nowLocal;
                }
                // No small corrections while a track plays. Apple's reported position runs
                // ~1% slow (measured 2026-12-10: 40.4s of wall clock bought 40.0s of report),
                // so 'we are ahead of the report' is drift, not error: following it walked the
                // clock back ~1.2s over three minutes and made lyrics progressively late. The
                // clock free-runs from the anchor instead; only a >4s jump re-anchors (seek) or
                // a track change reseeds it.
                else
                {
                    // Once per 10s, record what the correction loop is comparing. Cheap (one line
                    // per 50 polls) and the only way to answer "is the card early or late" from a
                    // user log without a debug build.
                    if (_clkLogAt == DateTime.MinValue || (nowLocal - _clkLogAt).TotalSeconds >= 10.0)
                    {
                        _clkLogAt = nowLocal;
                        LyricsService.Log("smtc clock pos=" + predicted.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)
                            + " reported=" + reported.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)
                            + " lag_used=" + reportLag.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)
                            + " err=" + err.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture));
                    }
                    _deltaSum += delta;
                    _deltaN++;
                    if (_deltaN >= 20)
                    {
                        LyricsService.Log("smtc bias avg=" + (_deltaSum / _deltaN).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)
                            + " n=" + _deltaN);
                        _deltaSum = 0;
                        _deltaN = 0;
                    }
                }
            }
            np.Pos = _anchorPos;
            np.StampLocal = _anchorAt;

            // Some clients lie about the position in a way freezing alone does not catch: they hold
            // 0.35 for ever while playing, then jump to 0.0 the moment you pause (= "progress
            // restarted"). Once a track proves it does that, stop believing its numbers until the
            // track changes; the free-run clock plus the real duration is good enough.
            string trustKey = (np.Aumid ?? "") + "|" + (np.Title ?? "");
            if (trustKey != _trustKey)
            {
                _trustKey = trustKey;
                _trusted = true;
            }
            if (_trusted)
            {
                // Only a *playing* player can prove its numbers are fake: a paused one legitimately
                // repeats the same position for ever, and Smtc no longer re-reads it on pause.
                //
                // "Frozen" is only evidence for the players that are known to lie about it: Apple
                // Music and friends also hand out the same position for several seconds by design
                // (coarse 3~8 s updates) while remaining perfectly accurate. The one pattern that is
                // never legitimate is "playing, and it says 0.3 s after we already saw 30 s".
                bool frozenIsLying = frozen && Players.IsLaggyTimeline(np.Aumid);
                bool fakeZero = reported < 1.0 && predicted > 5.0;
                if (np.Playing && (frozenIsLying || fakeZero))
                {
                    _trusted = false;
                    LyricsService.Log("pos untrusted t=" + np.Title
                        + " reported=" + reported.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)
                        + " predicted=" + predicted.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture));
                }
            }
            np.PosUntrusted = !_trusted;

            try
            {
                var ctl = pb.Controls;
                np.CanSeek = ctl.IsPlaybackPositionEnabled;
                np.CanNext = ctl.IsNextEnabled;
                np.CanPrev = ctl.IsPreviousEnabled;
                np.CanPlayPause = ctl.IsPlayEnabled || ctl.IsPauseEnabled;
            }
            catch { }

            // Identity for the artwork is "which song on which player, from which release". The
            // artist is still left out on purpose: players publish title and artist in different
            // polls, and a second pending cycle would drop a perfectly good cover and re-read it.
            // The album is IN, because the same song appears on a single, on the album and on a
            // compilation: without it, a switch between those releases kept the previous sleeve.
            _fbAumid = np.Aumid ?? "";
            _fbTitle = np.Title ?? "";
            _fbArtist = np.Artist ?? "";
            _fbAlbum = np.Album ?? "";
            _fbDur = np.Dur;

            string trackId = (np.Aumid ?? "") + "|" + (np.Title ?? "") + "|" + (np.Album ?? "");
            bool newArtTrack = trackId != _artTrackKey;
            _artTrackKey = trackId;
            string key = trackId;
            if (newArtTrack)
            {
                // Players announce the title a beat before they swap their thumbnail, so the first
                // read after a switch still hands back the PREVIOUS cover. Latching that read under
                // the new key is what pinned the old album to the card for a whole song (v0.2.x and
                // v0.3.0), and no repaint in CardWindow could cure it: the bytes never changed.
                // So: keep the old hash, wait for a picture that differs, and only then accept.
                if (_artHash.Length > 0) _artPrevHash = _artHash;
                _artBytes = null;
                _artHash = "";
                _artPending = true;
                _artDeadline = DateTime.Now.AddMilliseconds(2000);
                _artWatchUntil = DateTime.MinValue;
                _artNextTry = DateTime.MinValue;
                _artTries = 0;
                _artLoggedStale = false;
                LyricsService.Log("art wait key=" + key
                    + " prev=" + (_artPrevHash.Length > 0 ? _artPrevHash : "none"));
            }

            bool haveThumb = props != null && props.Thumbnail != null;

            if (_artPending && haveThumb && DateTime.Now >= _artNextTry)
            {
                byte[] bytes = null;
                bool failed = false;
                try
                {
                    using (var stream = Wait(props.Thumbnail.OpenReadAsync())) bytes = ReadAll(stream);
                }
                catch (Exception ex)
                {
                    // A thumbnail we cannot open is not a reason to give up on the track.
                    failed = true;
                    _artTries++;
                    _artNextTry = DateTime.Now.AddMilliseconds(Math.Min(1000, 200 * _artTries));
                    if (_artTries == 1) LyricsService.Log("art read failed (" + ex.GetType().Name + "), retrying");
                }

                if (!failed && bytes != null && bytes.Length > 0)
                {
                    string h = ArtHash(bytes);
                    bool changed = !string.Equals(h, _artPrevHash, StringComparison.Ordinal);
                    if (changed || DateTime.Now >= _artDeadline)
                    {
                        _artBytes = bytes;
                        _artHash = h;
                        _artPending = false;
                        // Keep a slow watch running even after a confirmed change. A player can swap
                        // the thumbnail without touching title, artist or album -- the same song on
                        // another release does exactly that, and NetEase publishes no AlbumTitle at
                        // all, so no metadata test can see the switch. Watching the bytes can.
                        _artWatchUntil = DateTime.Now.AddMinutes(15);
                        _artWatchSec = bytes.Length > 65536 ? 30.0 : 20.0;
                        _artNextTry = DateTime.Now.AddSeconds(_artWatchSec);
                        LyricsService.Log("art ok " + bytes.Length + " bytes changed=" + (changed ? "True" : "False"));
                    }
                    else
                    {
                        if (!_artLoggedStale)
                        {
                            _artLoggedStale = true;
                            LyricsService.Log("art stale " + bytes.Length
                                + " bytes (player is still publishing the previous cover)");
                        }
                        _artNextTry = DateTime.Now.AddMilliseconds(150);
                    }
                }
                else if (!failed)
                {
                    _artNextTry = DateTime.Now.AddMilliseconds(300);
                }
            }

            if (_artPending && DateTime.Now >= _artDeadline)
            {
                _artPending = false;
                if (!haveThumb)
                {
                    // The player has not published ANY thumbnail for this track yet (Kugou does this
                    // for a few seconds, and for some local/radio items never). Blanking the circle
                    // here is what reads as "封面丢了"; keep what is on screen and keep listening.
                    _artWatchUntil = DateTime.Now.AddSeconds(120);
                    _artNextTry = DateTime.Now.AddSeconds(2);
                    LyricsService.Log("art none (no thumbnail published yet) keep=" + (_artHash.Length > 0 ? "1" : "0"));
                }
                else
                {
                    // It published something we could not use: show nothing rather than the previous
                    // song's cover, and keep listening in case the artwork lands late.
                    _artBytes = null;
                    _artHash = "";
                    _artWatchUntil = DateTime.Now.AddSeconds(120);
                    _artNextTry = DateTime.Now.AddSeconds(2);
                    LyricsService.Log("art none (thumbnail unreadable)");
                }
            }

            if (!_artPending && _artWatchUntil != DateTime.MinValue && DateTime.Now < _artWatchUntil
                && haveThumb && DateTime.Now >= _artNextTry)
            {
                try
                {
                    byte[] bytes;
                    using (var stream = Wait(props.Thumbnail.OpenReadAsync())) bytes = ReadAll(stream);
                    if (bytes != null && bytes.Length > 0)
                    {
                        string h = ArtHash(bytes);
                        if (!string.Equals(h, _artHash, StringComparison.Ordinal))
                        {
                            _artBytes = bytes;
                            _artHash = h;
                            // Stay armed: the next release of the same song arrives the same way.
                            _artWatchUntil = DateTime.Now.AddMinutes(15);
                            _artWatchSec = bytes.Length > 65536 ? 30.0 : 20.0;
                            _artNextTry = DateTime.Now.AddSeconds(_artWatchSec);
                            LyricsService.Log("art late " + bytes.Length + " bytes");
                        }
                        else
                        {
                            _artNextTry = DateTime.Now.AddSeconds(_artWatchSec);
                        }
                    }
                    else
                    {
                        _artNextTry = DateTime.Now.AddSeconds(_artWatchSec);
                    }
                }
                catch
                {
                    _artNextTry = DateTime.Now.AddSeconds(_artWatchSec);
                }
            }

            np.Art = _artBytes;
            _sess = s;
            // Debug hook: pretend no player publishes a session (support / UI testing).
            if (Environment.GetEnvironmentVariable("AMC_NO_SESSION") == "1") Current = new Snapshot();
            else Current = np;
        }

        /// <summary>FNV-1a over the thumbnail bytes: enough to tell "the same picture" from "a new
        /// picture" without a crypto provider, and cheap on a 200 ms poll. Empty means "nothing
        /// worth hashing".</summary>
        static string ArtHash(byte[] data)
        {
            if (data == null || data.Length == 0) return "";
            ulong h = 14695981039346656037UL;
            for (int i = 0; i < data.Length; i++)
            {
                h ^= data[i];
                h *= 1099511628211UL;
            }
            return h.ToString("x16");
        }

        static byte[] ReadAll(IRandomAccessStreamWithContentType stream)
        {
            uint size = (uint)stream.Size;
            if (size == 0 || size > 8 * 1024 * 1024) return null;
            var reader = new DataReader(stream.GetInputStreamAt(0));
            uint loaded = Wait(reader.LoadAsync(size));
            var bytes = new byte[loaded];
            reader.ReadBytes(bytes);
            reader.Dispose();
            return bytes;
        }

        // ---- transport controls ----
        /// <summary>
        /// Sends one command and checks that the player actually moved. A shell session answers
        /// "true" without doing anything, so the return value alone proves nothing: compare the
        /// status and position a moment later and retry once on the runner-up session. That turns
        /// "the button did nothing" into either a working command or a log line that says where it
        /// went - which is the difference between a dead button and a dead session.
        /// </summary>
        void Transport(string label, GlobalSystemMediaTransportControlsSession s,
                       Func<GlobalSystemMediaTransportControlsSession, Windows.Foundation.IAsyncOperation<bool>> call,
                       Func<GlobalSystemMediaTransportControlsSession, Windows.Foundation.IAsyncOperation<bool>> flip = null)
        {
            if (s == null) return;
            RunOnWorker(delegate
            {
                try
                {
                    string before = SessionState(s);
                    bool ok = WaitAction(call(s));
                    System.Threading.Thread.Sleep(420);
                    bool moved = SessionState(s) != before;
                    LyricsService.Log("transport " + label + " ok=" + ok + " moved=" + moved
                        + " aumid=" + (s.SourceAppUserModelId ?? "?"));
                    if (ok && moved) return;
                    if (flip != null)
                    {
                        // Toggle guessed wrong (a quiet passage, or a status that lies the other
                        // way). One flip finds the real state; logging it keeps a bad guess
                        // visible instead of looking like a dead button.
                        string beforeFlip = SessionState(s);
                        bool okf = WaitAction(flip(s));
                        System.Threading.Thread.Sleep(420);
                        bool movedf = SessionState(s) != beforeFlip;
                        LyricsService.Log("transport " + label + " flip ok=" + okf + " moved=" + movedf
                            + " aumid=" + (s.SourceAppUserModelId ?? "?"));
                        if (movedf) return;
                    }
                    var alt = _altSess;
                    if (alt == null || ReferenceEquals(alt, s)) return;
                    if ((alt.SourceAppUserModelId ?? "") != (s.SourceAppUserModelId ?? "")) return;
                    string before2 = SessionState(alt);
                    bool ok2 = WaitAction(call(alt));
                    System.Threading.Thread.Sleep(420);
                    LyricsService.Log("transport " + label + " retry ok=" + ok2 + " moved="
                        + (SessionState(alt) != before2) + " aumid=" + (alt.SourceAppUserModelId ?? "?"));
                }
                catch (Exception ex) { LyricsService.Log("transport failed: " + ex.Message); }
            });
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

        public void PlayPause()
        {
            if (WindowMode) { LyricsService.Log("transport playpause ignored (window mode)"); return; }
            var s = _sess;
            if (s == null) { LyricsService.Log("transport playpause ignored (no session)"); return; }
            // What should the button do? Ask the audio meter first: NetEase reports Paused
            // while the music is plainly coming out, and trusting the status alone meant the
            // pause button sent "play" to an already playing session - the click did nothing.
            // The raw status still counts when the meter is quiet (volume 0, a silent intro),
            // and Transport() flips the command once if nothing moved, so a misread self-heals.
            bool playing;
            try
            {
                playing = SessionAudible(s.SourceAppUserModelId ?? "") ||
                    s.GetPlaybackInfo().PlaybackStatus ==
                    GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            }
            catch { playing = Current != null && Current.Playing; }
            bool pause = playing;
            Transport(pause ? "pause" : "play", s,
                delegate (GlobalSystemMediaTransportControlsSession x)
                {
                    return pause ? x.TryPauseAsync() : x.TryPlayAsync();
                },
                delegate (GlobalSystemMediaTransportControlsSession x)
                {
                    return pause ? x.TryPlayAsync() : x.TryPauseAsync();
                });
        }

        public void Next()
        {
            if (WindowMode) { LyricsService.Log("transport next ignored (window mode)"); return; }
            Transport("next", _sess, delegate (GlobalSystemMediaTransportControlsSession x)
            {
                return x.TrySkipNextAsync();
            });
        }

        public void Prev()
        {
            if (WindowMode) { LyricsService.Log("transport prev ignored (window mode)"); return; }
            Transport("prev", _sess, delegate (GlobalSystemMediaTransportControlsSession x)
            {
                return x.TrySkipPreviousAsync();
            });
        }

        public void Seek(double seconds)
        {
            if (WindowMode) { LyricsService.Log("transport seek ignored (window mode)"); return; }
            var t = TimeSpan.FromSeconds(seconds);
            if (t < TimeSpan.Zero) t = TimeSpan.Zero;
            // The card's position is relative to the timeline start; the session wants absolute.
            var snap = Current;
            if (snap != null && snap.Has) t += snap.Start;
            long ticks = t.Ticks;
            Transport("seek", _sess, delegate (GlobalSystemMediaTransportControlsSession x)
            {
                return x.TryChangePlaybackPositionAsync(ticks);
            });
        }

        // Each transport click used to spawn a raw thread that can spin for seconds inside Wait();
        // hammering next/prev/seek piled them up. One at a time is enough for a media widget --
        // extra clicks during an in-flight command are dropped rather than queued.
        static int _transportBusy;

        static void RunOnWorker(Action a)
        {
            if (Interlocked.CompareExchange(ref _transportBusy, 1, 0) != 0) return;
            var th = new Thread(delegate ()
            {
                try { a(); }
                finally { Interlocked.Exchange(ref _transportBusy, 0); }
            });
            th.IsBackground = true;
            th.Start();
        }
    }
}
