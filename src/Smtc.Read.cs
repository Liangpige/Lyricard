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
                _seedReported = -1;
                _zeroStartPending = true;
                _zeroHoldUntil = DateTime.MinValue;
                _zeroHoldLogged = false;
                _trusted = true;
                _appleClock.Reset();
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
            long tlToken = 0;
            try
            {
                var tl = s.GetTimelineProperties();
                tlPos = tl.Position;
                tlStart = tl.StartTime;
                tlEnd = tl.EndTime;
                tlToken = tl.LastUpdatedTime.Ticks;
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

            // KuGou publishes no position: no debug port, an empty accessibility tree, and a
            // media session whose position and length stay at zero. We used to read the position
            // out of its ini, but that file answers only every thirty seconds and goes unreadable
            // for a poll or two while KuGou rewrites it - which is exactly how the lyrics jumped
            // back to "waiting" on the first line (2026-12-11). The position is therefore our own
            // clock and nothing else; the ini is read once per track only for the song hash, the
            // one way to ask KuGou for an exact length.
            string _kugouDurKey = _kugouDurSeen;
            if (Players.IsKugou(np.Aumid))
            {
                // Its SMTC timeline is a constant zero, never a reading: refusing it lets the
                // clock chain fall through to the stopwatch, which starts at zero on every track
                // and advances with wall time.
                tlOk = false;
                if (np.Dur.TotalSeconds < 1)
                {
                    double knownDur = LyricsService.DurationOf(np.Title, np.Artist);
                    // KuGou knows the length but never publishes it. Its own catalogue answers by
                    // the hash the ini wrote - exact, and immune to the version suffixes and
                    // covers that make title matching unreliable. The lookup runs in the
                    // background, so this tick may still get zero.
                    string kugouHash;
                    double hashDur = knownDur <= 1 && KugouState.TryHash(out kugouHash)
                        ? KugouState.DurationByHash(kugouHash) : 0.0;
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
                        // KuGou publishes no length at all. If its lyric is already in hand, the
                        // last timestamp is a usable end: the bar needs a scale, and being a few
                        // seconds off beats having no bar at all. Marked as an estimate so nothing
                        // downstream pretends it came from the player. The probe below still runs
                        // and will replace this with a measured length.
                        double last = LyricsService.LastLineSeconds(np.Title, np.Artist);
                        double est = DurationFromLastLine(last);
                        if (est > 0)
                        {
                            np.Dur = TimeSpan.FromSeconds(est);
                            np.DurEstimated = true;
                            // Once per track: the estimate is the same every tick until the probe
                            // replaces it, and a line per 300 ms poll is just noise.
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

            bool cdpTrusted = picked.Kind != null && picked.Kind == "cdp";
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
            bool replayStart = false;
            bool appleClockPath = phaseComp && tlOk && !cdpTrusted;
            if (appleClockPath)
            {
                long nowMs = nowLocal.Ticks / TimeSpan.TicksPerMillisecond;
                bool appleReset;
                double appleSmoothed = _appleClock.Observe(np.Key, np.Playing, reported, tlToken, nowMs, out appleReset);
                if (appleReset)
                {
                    LyricsService.Log("smtc apple clock reset reported="
                        + reported.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)
                        + " smoothed=" + appleSmoothed.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)
                        + " samples=" + _appleClock.SampleCount.ToString());
                }
                double applePos = appleSmoothed + reportLag;
                if (!_anchorValid)
                {
                    _anchorPos = TimeSpan.FromSeconds(Math.Max(0.0, applePos));
                    _anchorAt = nowLocal;
                    _anchorPlaying = np.Playing;
                    _anchorValid = true;
                }
                else if (np.Playing != _anchorPlaying)
                {
                    if (np.Playing)
                    {
                        _anchorPos = TimeSpan.FromSeconds(Math.Max(0.0, applePos));
                        _anchorAt = nowLocal;
                        _anchorPlaying = true;
                    }
                    else
                    {
                        double held = _anchorPos.TotalSeconds + (_anchorPlaying ? (nowLocal - _anchorAt).TotalSeconds : 0.0);
                        _anchorPos = TimeSpan.FromSeconds(Math.Max(0.0, held));
                        _anchorAt = nowLocal;
                        _anchorPlaying = false;
                    }
                }
                else if (np.Playing)
                {
                    _anchorPos = TimeSpan.FromSeconds(Math.Max(0.0, applePos));
                    _anchorAt = nowLocal;
                }
                predicted = _anchorPos.TotalSeconds;
                frozen = false;
                np.PosFrozen = false;
                _frozenPolls = 0;
                _lastReported = reported;
                _lastRepAt = nowLocal;
                _seedReported = reported;
                _zeroStartPending = false;
                _phasePending = false;
                _trusted = true;
                if (_clkLogAt == DateTime.MinValue || (nowLocal - _clkLogAt).TotalSeconds >= 10.0)
                {
                    _clkLogAt = nowLocal;
                    LyricsService.Log("smtc clock pos=" + predicted.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)
                        + " reported=" + reported.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)
                        + " lag_used=" + reportLag.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)
                        + " err=" + (reported + reportLag - predicted).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)
                        + " samples=" + _appleClock.SampleCount.ToString());
                }
            }
            else if (!_anchorValid)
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
                bool zeroStart = _zeroStartPending;
                _zeroStartPending = false;
                if (zeroStart)
                {
                    // A new song starts at the top. Whatever the player publishes in the first
                    // polls of a switch is often the *previous* track's position (QQ: 194.18 for
                    // a song at 4.57), so start from zero and only believe a report once it
                    // agrees with our own clock -- see the zero-hold branch below.
                    seed = 0.0;
                    _zeroHoldUntil = nowLocal.AddSeconds(8.0);
                }
                if (!Players.ShouldPinAppleFirstReport(phaseComp, zeroStart, reported))
                    _phasePending = false;
                LyricsService.Log("smtc seed reported=" + reported.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)
                    + " lead=" + seedLead.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)
                    + " -> " + seed.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)
                    + " profile=" + (phaseComp ? "apple" : "plain")
                    + (zeroStart ? " zero-start" : ""));
                _anchorPos = TimeSpan.FromSeconds(seed);
                _anchorPlaying = np.Playing;
                _anchorAt = nowLocal;
                _anchorValid = true;
                // Remember what we seeded from. Without this the first *different* report after a
                // bad seed looked like "same number as before" (the value compared against was the
                // previous track's), so repJump stayed 0 and the stale anchor survived
                // (2026-12-12, QQ Music "后来" seeded at 194.18 while the audio was at 4.57).
                _lastReported = reported;
                _lastRepAt = nowLocal;
                _seedReported = reported;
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
                double prevReported = _lastReported;
                bool reportedMoved = Math.Abs(reported - _lastReported) >= 0.5;
                // A seek shows up as one big jump between polls; drifting 1% slower than wall
                // clock does not. Only the former may re-anchor a free-running clock.
                double repJump = _lastReported > 0.0 ? Math.Abs(reported - _lastReported) : 0.0;
                if (!reportedMoved) _frozenPolls++;
                else
                {
                    _frozenPolls = 0;
                    _lastReported = reported;
                    _lastRepAt = nowLocal;
                    if (_phasePending && phaseComp)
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
                frozen = _frozenPolls > 15;   // ~3s at the 200ms poll rate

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
                // Only a timeline we actually accepted may report a seek. KuGou's own number is
                // refused above (it trails the audio by many seconds and updates in big jumps),
                // so a growing gap to "predicted" there is drift, not a drag of the bar - acting
                // on it was what threw the lyrics back to "waiting" on the first line.
                bool seekBack = tlOk && Players.IsBackwardSeek(Players.IsLaggyTimeline(np.Aumid),
                                                               np.Playing, reported, _lastReported, delta);
                // The DevTools reading is the player's own progress bar, not a guess: a jump is a
                // real seek, so follow it immediately - playing or paused - and skip the "laggy
                // timeline" heuristics that exist only because NetEase's SMTC numbers wander.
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
                else if (Players.IsAppleReplayRestart(phaseComp, np.Playing, reported, prevReported, repJump))
                {
                    // Apple replaying the same song: the old key is still active, the
                    // report snaps back to zero. Anchor on the coarse zero reading (not
                    // reported+reportLag) and re-arm the zero-hold window so the first
                    // fresh reports cannot drag the clock around either.
                    replayStart = true;
                    LyricsService.Log("smtc replay-start reported=" + reported.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)
                        + " prev=" + prevReported.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture));
                    _anchorPos = TimeSpan.FromSeconds(reported + 0.35);
                    _anchorAt = nowLocal;
                    _anchorPlaying = np.Playing;
                    _zeroHoldUntil = nowLocal.AddSeconds(8.0);
                    _zeroHoldLogged = false;
                    _phasePending = false;
                    _trusted = true;
                    _frozenPolls = 0;
                    frozen = false;
                }
                else if (nowLocal < _zeroHoldUntil && !Players.ZeroStartAccepts(ad))
                {
                    // Still inside the "new song starts from zero" window and the player keeps
                    // publishing something that is not this song's position. Re-base the clock on
                    // our own prediction (keeps it running) and wait for a number that agrees.
                    _anchorPos = TimeSpan.FromSeconds(predicted);
                    _anchorAt = nowLocal;
                    if (!_zeroHoldLogged)
                    {
                        _zeroHoldLogged = true;
                        LyricsService.Log("smtc zero-start hold reported="
                            + reported.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)
                            + " predicted=" + predicted.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)
                            + " ad=" + ad.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture));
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
                else if (Players.ShouldResync(Players.IsLaggyTimeline(np.Aumid), repJump, ad,
                                              Math.Abs(reported - _lastReported),
                                              _seedReported >= 0.0
                                              && Math.Abs(reported - _seedReported) >= 1.0
                                              && (nowLocal - _lastRepAt).TotalSeconds >= 1.0))
                {
                    // Not for NetEase / KuGou / MD3Music: their "position" wanders (0.35 for a
                    // while, then a jump to a number tens of seconds off), and re-anchoring to
                    // it made the bar - and the lyric line - snap backwards mid-song.
                    LyricsService.Log("smtc resync seek jump="
                        + repJump.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)
                        + " delta=" + err.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)
                        + " reported=" + reported.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)
                        + " moved=" + Math.Abs(reported - _lastReported).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)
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
                bool fakeZero = !replayStart && reported < 1.0 && predicted > 5.0;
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

            // The artwork pipeline is its own phase; see Smtc.Art.cs.
            ReadArt(np, props);

            np.Art = _artBytes;
            _sess = s;
            // Debug hook: pretend no player publishes a session (support / UI testing).
            if (Environment.GetEnvironmentVariable("AMC_NO_SESSION") == "1") Current = new Snapshot();
            else Current = np;
        }
    }
}
