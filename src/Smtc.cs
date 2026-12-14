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
        readonly AppleMusicClock _appleClock = new AppleMusicClock();
        readonly IPlaybackClock _cdpClock = new CdpClock();
        IPlaybackClock _stopwatch;
        double _lastReported = -1;
        // What the anchor was seeded from on this track. A player that publishes the PREVIOUS
        // track's position for one poll seeds us minutes ahead; that number then never repeats,
        // so once the real one arrives and settles there is no jump left to detect. Comparing
        // against this lets "we are 8+ s away and the report has stopped moving" force a resync
        // (2026-12-12, QQ Music "后来": seeded 194.18, audio at 4.57).
        double _seedReported = -1;
        // Set on a track change: the new song starts from zero on purpose, and the player's
        // reports are only believed again once one of them agrees with our own clock (see
        // Players.ZeroStartAccepts). QQ Music publishes the previous track's position for one
        // poll after a switch, so trusting it immediately put the bar minutes in (2026-12-12).
        bool _zeroStartPending;
        DateTime _zeroHoldUntil = DateTime.MinValue;
        bool _zeroHoldLogged;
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






        // Last position per session signature: "the position moved since the previous poll" is
        // the only evidence that separates a live session from a shell replaying an old track.
        readonly System.Collections.Generic.Dictionary<string, double> _lastPos =
            new System.Collections.Generic.Dictionary<string, double>();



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
