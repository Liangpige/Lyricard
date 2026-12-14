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
                //
                // Wait in 200 ms slices and cheap-poll only the play/pause flag in between: a full
                // Read costs a media-properties round trip, one GetPlaybackInfo() does not. Without
                // this a pause/resume could sit unnoticed for a whole idle period (up to 2 s),
                // which reads as "the card lags behind the player" (Myune Music, 2026-12-12).
                int pollMs = Current.Has && Current.Playing
                    ? (Players.IsAppleMusic(Current.Aumid) ? 500 : 1000)
                    : 2000;
                WaitForChange(pollMs);
            }
        }

        /// <summary>
        /// Waits up to <paramref name="budgetMs"/> for a wake-up, but slices the wait and probes the
        /// play/pause flag in between. A status flip ends the wait early so the next full read runs
        /// immediately, instead of up to two seconds later.
        /// </summary>
        void WaitForChange(int budgetMs)
        {
            var s = _sess;
            if (s == null)
            {
                _wake.WaitOne(budgetMs);
                return;
            }
            bool was = Current.Has && Current.Playing;
            int waited = 0;
            while (waited < budgetMs)
            {
                int slice = Math.Min(200, budgetMs - waited);
                if (_wake.WaitOne(slice)) return;   // real event, or a transport command asking us to re-read
                if (_stop) return;
                waited += slice;
                bool now;
                if (!TryPlaying(s, out now)) return; // session vanished: let the full poll decide
                if (now != was)
                {
                    LyricsService.Log("smtc status flip -> " + (now ? "Playing" : "Paused")
                        + " probe=" + waited + "ms");
                    return;                          // flipped: read now
                }
            }
        }

        /// <summary>Cheap status probe: one GetPlaybackInfo(), no media properties.</summary>
        static bool TryPlaying(GlobalSystemMediaTransportControlsSession s, out bool playing)
        {
            playing = false;
            try
            {
                playing = s.GetPlaybackInfo().PlaybackStatus
                    == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
                return true;
            }
            catch { return false; }
        }

    }
}
