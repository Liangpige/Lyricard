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

    }
}
