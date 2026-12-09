// ---------------------------------------------------------------------------
// CardWindow.cs
//
/// The desktop card itself: one always-on-top, click-through-where-empty window that
/// paints the artwork, the single lyric line, the progress bar and the three transport
/// buttons. Also owns the right-click menu, the drag/scale gestures and the idle states.
// ---------------------------------------------------------------------------
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using WinForms = System.Windows.Forms;

namespace Amc
{
    public partial class CardWindow : Window
    {
        // ---------------- data tick ----------------

        double _boxTitleW = 320.0;
        double _boxArtistW = 120.0;

        double EdgeX0(FrameworkElement el)
        {
            try { return el.PointToScreen(new Point(0, 0)).X; }
            catch { return -1; }
        }

        double EdgeX(FrameworkElement el)
        {
            try
            {
                return Math.Round(el.PointToScreen(new Point(el.ActualWidth, 0)).X, 1);
            }
            catch { return -1; }
        }

        double EdgeY(FrameworkElement el)
        {
            try
            {
                return Math.Round(el.PointToScreen(new Point(0, 0)).Y, 1);
            }
            catch { return -1; }
        }

        double DpiScale()
        {
            var src = PresentationSource.FromVisual(this);
            if (src == null || src.CompositionTarget == null) return 1.0;
            return src.CompositionTarget.TransformToDevice.M11;
        }

        double MeasureW(string text, double size, FontWeight weight, double pw)
        {
            return MeasureW(text, size, weight, pw, _title.FontFamily);
        }

        double MeasureW(string text, double size, FontWeight weight, double pw, FontFamily family)
        {
            if (string.IsNullOrEmpty(text)) return 0;
            var ft = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                                       new Typeface(family, FontStyles.Normal, weight, FontStretches.Normal),
                                       size, Brushes.White, pw);
            return ft.WidthIncludingTrailingWhitespace;
        }

        FontFamily FontFor(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return _defaultFont;
            try
            {
                var f = new FontFamily(name.Trim());
                return f;
            }
            catch { return _defaultFont; }
        }

        void TickBody(double dt)
        {
            DateTime nowT = DateTime.Now;

            // "transport" click-through lives on the same beat as everything else: one
            // cursor read plus a rect test, and a style flip only when the mouse crosses the row.
            UpdateTransportHot();
            UpdateFullscreenHide();
            if (IsVisible) PollBackdrop();

            // Nothing else is allowed to bury the card: re-assert the topmost band position
            // about twice a second (cheap, does not activate or repaint).
            if (++_topTicks >= 90)
            {
                _topTicks = 0;
                if (IsVisible && !_menuOpen && !_fsHidden && !Native.ForegroundIsShell()) Native.BringToTop(_hwnd);
            }

            var np = _smtc.Current;
            if (np == null || !np.Has)
            {
                // Autostart (--background): stay completely off the desktop until a player
                // publishes a session.
                if (HideWhenIdle)
                {
                    if (IsVisible && !Hidden()) HideAnimated();
                    _idle = false;
                    return;
                }
                // Nothing publishes a session, yet the speakers are busy. Some players
                // (NetEase Cloud Music in particular) only publish when their own SMTC
                // switch is on; staying invisible there looks like the app died.
                if (DateTime.Now - _hintAt > TimeSpan.FromSeconds(1.0))
                {
                    _hintAt = DateTime.Now;
                    var ids = new System.Collections.Generic.HashSet<string>();
                    string[] seen = SmtcService.SessionAumids;
                    if (seen != null) for (int i = 0; i < seen.Length; i++) ids.Add(seen[i] ?? "");
                    _hintPlayer = AudioPeak.AudiblePlayerWithoutSession(ids);
                }
                if (_hintPlayer != null) _audibleTicks++; else _audibleTicks = 0;
                if (_audibleTicks >= 8)
                {
                    _idle = false;
                    if (!IsVisible && !Hidden()) ShowAnimated();
                    _doc = null;
                    _docKey = "";
                    _pendingKey = "";
                    _lineIdx = -1;
                    _lineText = "";
                    _lineShownIdx = -1;
                    _pos = 0;
                    // Lead with the player that is making the noise: that is the one the user has
                    // to fix, and the name fits where the song title normally goes.
                    _runTitle.Text = _hintPlayer ?? "Lyricard";
                    SetArtistText(Strings.T("app.version"));
                    ShowWaiting(Strings.F("idle.nosession.line", _hintPlayer ?? ""));
                    _barRow.Visibility = Visibility.Collapsed;
                    _controls.Visibility = Visibility.Collapsed;
                    _artHost.Opacity = 0.0;
                    SetPlayIcon(false, false);
                    SpinStop();
                    return;
                }

                // Something is publishing a session, but the user did not bind it. Hiding
                // silently would read as "the app is broken", so show a one-line hint card.
                string unbound = SmtcService.UnboundAumid;
                if (unbound != null && unbound.Length > 0 && !HideWhenIdle)
                {
                    _idle = false;
                    if (!IsVisible && !_suppressed) ShowAnimated();
                    _doc = null;
                    _docKey = "";
                    _pendingKey = "";
                    _lineIdx = -1;
                    _lineText = "";
                    _lineShownIdx = -1;
                    _pos = 0;
                    _runTitle.Text = "Lyricard";
                    SetArtistText(Strings.T("app.version"));
                    ShowWaiting(Strings.F("idle.unbound.line", Players.DisplayName(unbound)));
                    _barRow.Visibility = Visibility.Collapsed;
                    _controls.Visibility = Visibility.Collapsed;
                    _artHost.Opacity = 0.0;
                    SetPlayIcon(false, false);
                    SpinStop();
                    return;
                }

                // Apple Music creates no media session until it actually plays something,
                // but the master expects the card to appear together with the app. So while
                // the app is running we stay on screen in an idle state and only hide when
                // it is gone for good.
                if (AmProbe.IsRunning() && SmtcService.AppleMusicWanted)
                {
                    if (!IsVisible && !Hidden()) ShowAnimated();
                    if (!_idle)
                    {
                        _idle = true;
                        _doc = null;
                        _docKey = "";
                        _pendingKey = "";
                        _lineIdx = -1;
                        _lineText = "";
                        _lineShownIdx = -1;
                        _runTitle.Text = _playerName;
                        _runArtist.Text = "";
                        ShowWaiting(TxtWait);
                        _barFill.Width = 0;
                        _barRow.Visibility = Visibility.Collapsed;
                        _controls.Visibility = Visibility.Collapsed;
                        _pos = 0;
                        _artHost.Opacity = 0.0;
                        _playingShown = false;
                        SetPlayIcon(false, false);
                        SpinStop();
                    }
                    return;
                }
                // Apple Music is closed: keep the desktop clean. The way in is the tray icon
                // or the shortcut that opens the main window - no "nothing found" card.
                if (IsVisible && !Hidden()) HideAnimated();
                _idle = false;
                return;
            }
            _idle = false;

            // Optional: while the current track is paused the card steps aside, and comes
            // back the moment playback resumes. This is deliberately checked before the
            // show path, otherwise a paused session would keep the card on screen forever.
            if (_cfg.HidePaused && !np.Playing)
            {
                if (IsVisible && !Hidden()) HideAnimated();
                return;
            }
            if (!IsVisible && !Hidden()) ShowAnimated();
            // Which player is driving us right now; used for the title fallback and the idle card.
            if (!string.IsNullOrEmpty(np.Aumid)) _playerName = Players.DisplayName(np.Aumid);
            // A track with no artwork at all would otherwise leave the disc dimmed forever.
            if (_artPending && (DateTime.Now - _artPendingAt).TotalSeconds > 1.5) _artPending = false;
            if (_artHost.Opacity < 1.0) _artHost.Opacity = 1.0;
            // The overlay has finished fading in: promote it to the base and hide it again, so the
            // next track starts from a single, already-correct ellipse.
            if (_artTop != null && _artTop.Fill != null && _artTop.Opacity >= 0.99
                && !ReferenceEquals(_artEllipse.Fill, _artTop.Fill))
            {
                Brush done = _artTop.Fill;
                _artTop.BeginAnimation(UIElement.OpacityProperty, null);
                _artTop.Opacity = 0.0;
                _artTop.Fill = null;
                _artEllipse.Fill = done;
            }
            if (_barRow.Visibility != Visibility.Visible)
            {
                _barRow.Visibility = Visibility.Visible;
                _controls.Visibility = Visibility.Visible;
                FadeIn(_barRow, 200);
                FadeInTo(_controls, IsMouseOver ? 1.0 : ControlsIdle, 200);
            }

            if (_playCmdActive)
            {
                // Hold the optimistic icon until the player confirms, or until 1.5 s have passed -
                // the stale snapshot must not flip it back in the meantime.
                if (np.Playing == _playCmdWant || (DateTime.Now - _playCmdAt).TotalSeconds > 1.5)
                    _playCmdActive = false;
            }
            else if (np.Playing != _playingShown)
            {
                SetPlayIcon(np.Playing, true);
            }
            if (np.Playing) SpinResume(); else SpinPause();
            // One revolution per 36 s, advanced by wall time on the card's own timer. A layered
            // window pushes a full bitmap per frame, so the frame rate *is* the cost - hence dt
            // here instead of a per-frame step, or raising the tick would double the speed.
            if (_spinOn && _artRotate != null && IsRoundArt)
            {
                _spinAngle = (_spinAngle + 360.0 / 36.0 * dt) % 360.0;
                _artRotate.Angle = _spinAngle;
            }
            StepBars(np.Playing, dt);
            if (_coverSpectrum != null) _coverSpectrum.Step(np.Playing, _artRotate.Angle);

            var artistOut = "";
            var albumOut = "";
            TextUtil.SplitArtistAlbum(np.Artist, out artistOut, out albumOut);

            string ttl = string.IsNullOrEmpty(np.Title)
                ? (_playerName.Length > 0 ? _playerName : "")
                : np.Title;
            string art = FitToBox(CapChars(artistOut, ModuleKind.Artist), _boxArtistW, _artist.FontSize, WeightOf(_cfg.ArtistWeight), _runArtist.FontFamily);
            double titleBoxW = _boxTitleW;
            if (Model != null && Model.TitleArtistInline && art.Length > 0)
            {
                // Same line: the artist rides inside the title box, so the title has to leave room for
                // it. Without this the title filled the box and the inline run was clipped away.
                double pw2 = 1.0;
                try
                {
                    var src2 = PresentationSource.FromVisual(this);
                    if (src2 != null && src2.CompositionTarget != null) pw2 = src2.CompositionTarget.TransformToDevice.M11;
                }
                catch { }
                double artW = MeasureW("   " + art, _artist.FontSize, WeightOf(_cfg.ArtistWeight), pw2, _runArtist.FontFamily);
                titleBoxW = Math.Max(24.0, _boxTitleW - artW);
            }
            string titleShown = FitToBox(CapChars(ttl, ModuleKind.Title), titleBoxW, _title.FontSize, WeightOf(_cfg.TitleWeight), _title.FontFamily);
            // Assigning .Text invalidates measure/arrange even when the string is identical, and
            // this runs 30 times a second, so only write when something really changed.
            if (_runTitle.Text != titleShown) _runTitle.Text = titleShown;
            if (_artistText != art) SetArtistText(art);
            if (np.Key != _titleKey)
            {
                _titleKey = np.Key;
                FadeIn(_title, 320);
            }

            // art. A player can answer with its own grey placeholder tile (Kugou does): that is
            // "no cover" wearing a thumbnail's clothes, so it goes down the fallback path too.
            byte[] rawArt = np.Art;
            bool holderArt = rawArt != null && IsHolderArt(rawArt, np.Aumid);
            if (rawArt != null && !holderArt && !ReferenceEquals(rawArt, _lastArt))
            {
                _artFallbackKey = null;
                // Only remember the bytes once they are on screen; a refused apply must stay retryable.
                _lastArt = ApplyArt(rawArt) ? rawArt : null;
            }
            else if (rawArt == null || holderArt) TryCoverFallback(np, artistOut, DateTime.Now);

            // Safety net: if the disc has a known cover cached but no fill, put it back. Any future
            // code that replaces or clears the ellipse, or an apply that landed on a stale element,
            // shows the cover instead of an empty hole until the next track.
            DateTime artNow = DateTime.Now;
            if (_artBrush != null && _artEllipse != null && _artEllipse.Fill == null
                && (artNow - _artFillRetryAt).TotalSeconds > 2.0)
            {
                _artFillRetryAt = artNow;
                _artEllipse.Fill = _artBrush;
                if (_artSquare != null) _artSquare.Fill = _artBrush;
                LyricsService.Log("art restore from cache");
            }

            // progress: run our own clock at 1x and *slew* toward the SMTC estimate instead of
            // snapping to it. Apple's Position only lands every ~3s, so snapping made the lyric
            // line jump back and forth right on line boundaries.
            // dt comes from the top of TickBody: the playhead advances 1:1 with wall time.

            // Around an auto-advance SMTC hands us half-updated snapshots: the position resets
            // first, the title follows a beat later, and for a moment the *previous* title comes
            // back. Acting on every one of those made the card flash old line -> waiting -> old
            // line -> new song. So require a key to hold still before we believe it.
            string rawKey = (np.Aumid ?? "") + "|" + (np.Title ?? "");
            if (rawKey != _seenKey)
            {
                _seenKey = rawKey;
                _seenSince = nowT;
                if (_unstableSince == DateTime.MinValue) _unstableSince = nowT;
                // A new title means a new track: the playhead and the "parked at the end" latch
                // belong to the old one. Without this, a player that never reports a usable
                // position (NetEase, Kugou, Soda) kept last track's seconds -- the bar started
                // mid-song or pinned at 100%, and the first lyric line was picked at the wrong
                // offset because the line index is derived from that same position.
                _pos = -1;
                _endHold = false;
                _lineIdx = -1;
                _gateLine = -1;
                _gateOffSong = false;
                _gateLines = 0;
                _gateHeld = 0;
                _gateCaps = 0;
            }
            // Safety valve: a player that keeps alternating titles (two sessions fighting over the
            // card) must not pin us in "waiting" forever -- after 3s take whatever is on offer.
            bool settled = (nowT - _seenSince).TotalMilliseconds >= 400
                           || (_unstableSince != DateTime.MinValue && (nowT - _unstableSince).TotalMilliseconds > 3000);
            if (settled) _unstableSince = DateTime.MinValue;
            if (!settled && _holdLogged != rawKey)
            {
                _holdLogged = rawKey;
                LyricsService.Log("settle hold " + rawKey);
            }
            else if (settled && _holdLogged.Length > 0)
            {
                _holdLogged = "";
                LyricsService.Log("settled " + rawKey);
            }

            // lyric document (only once the title has stopped moving)
            string key = np.Title + "|" + artistOut;

            // A lookup started with half a snapshot is the usual reason the first song gets the
            // wrong lyric: with no duration every candidate ties on time, and with no artist the
            // title alone decides. Wait a moment for the player to finish publishing, then go.
            double waitedMs = (nowT - _seenSince).TotalMilliseconds;
            double durNow = np.Dur.TotalSeconds;
            // Artist is the one field that actually changes which lyrics win; some players never
            // publish a duration at all (Kugou reports 0 for whole albums), so don't wait on it.
            bool snapshotReady = artistOut.Length > 0 || waitedMs > 1200;

            // If the document we already have was built from half a snapshot, ask again now that
            // the rest is here -- but only when the missing field can change *who* wins. A missing
            // duration is not worth a second lookup: it routinely arrives ~0.4 s after the title
            // (players publish it late), and the refetch could land on a different edit of the
            // same song (kugou's 104-line "Without Me" vs netease's 115-line one), which re-times
            // the lyrics in the middle of playback -- the "lyrics were right, then jumped" report.
            if (_doc != null && _docKey.Length > 0 && settled)
            {
                bool betterArtist = _docArtistUsed.Length == 0 && artistOut.Length > 0;
                if (betterArtist)
                {
                    LyricsService.Log("refetch with fuller snapshot artist=" + artistOut + " dur=" + ((int)durNow));
                    _docKey = "";
                }
            }

            if (settled && snapshotReady && key != _docKey && key != _pendingKey)
            {
                LyricsService.Log("fetch start t=" + np.Title + " | a=" + artistOut + " | dur=" + ((int)np.Dur.TotalSeconds));
                _pendingKey = key;
                _docKey = "";
                _gateLine = -1;
                _gateOffSong = false;
                _gateLines = 0;
                _gateHeld = 0;
                _gateCaps = 0;
                // Lyrics are fetched on a background thread, which can take a second or
                // two. Keep something in the lyric line meanwhile instead of leaving it blank --
                // but only when there is nothing on screen yet: a refetch (fuller snapshot) must
                // not blank a perfectly good document, that reads as "waiting" flashing over the
                // lyrics the listener is already following.
                bool hadDoc = _doc != null && _doc.Lines != null && _doc.Lines.Count > 0;
                if (!hadDoc)
                {
                    _doc = null;
                    _lineText = TxtWait;
                    ShowWaiting(TxtWait);
                    Animate(_lyric, 1.0, 200);
                }
                double dur = np.Dur.TotalSeconds;
                string t = np.Title, a = artistOut;
                _docArtistUsed = a;
                _docDurUsed = dur;
                var th = new System.Threading.Thread(delegate ()
                {
                    LyricDoc doc = null;
                    try { doc = _lyr.Get(t, a, dur, false); }
                    catch { doc = null; }
                    // A lookup that died on the wire deserves another chance while the song is
                    // still playing (the sources were fine, the network was not). A lookup that
                    // simply found nothing is left alone: retrying would only cost time.
                    for (int attempt = 0; doc == null && LyricsService.LastLookupNetworkFail && attempt < 2; attempt++)
                    {
                        System.Threading.Thread.Sleep(attempt == 0 ? 4000 : 12000);
                        if (_pendingKey != key) return;
                        LyricsService.Log("lyric retry " + (attempt + 1) + " t=" + t);
                        try { doc = _lyr.Get(t, a, dur, true); }
                        catch { doc = null; }
                    }
                    Dispatcher.BeginInvoke(new Action(delegate
                    {
                        if (_pendingKey != key) return;
                        _doc = doc;
                        LyricsService.Log("doc apply via=tick matched=" + (doc == null ? "<null>" : doc.Matched)
                            + " lines=" + (doc == null ? 0 : doc.Lines.Count)
                            + " score=" + (doc == null ? 0 : doc.Score).ToString("0.###", CultureInfo.InvariantCulture));
                        _docKey = key;
                        _docTrackKey = _seenKey;
                        _lineIdx = -1;
                        if (doc == null || doc.Lines.Count == 0)
                        {
                            if (doc != null && doc.Instrumental)
                            {
                                _lineText = TxtInstr;
                                ShowWaiting(TxtInstr);
                            }
                            else
                            {
                                _lineText = TxtNone;
                                ShowWaiting(TxtNone);
                            }
                            Animate(_lyric, 1.0, 150);
                        }
                    }));
                });
                th.IsBackground = true;
                th.Start();
            }

            // New song: start the bar at zero instead of carrying the old position over. This used
            // to happen by accident (the old anchor snapped us to the reported 0.0); now that an
            // untrusted player is never snapped, it has to be explicit.
            string trackKey = settled ? rawKey : _trackKey;
            if (trackKey != _trackKey)
            {
                _trackKey = trackKey;
                _pos = 0;
                _lineIdx = -1;
                _endHold = false;
                _switchUntil = nowT.AddMilliseconds(900);

                // Players publish the title a beat before the artwork, so for a few hundred ms there
                // is no cover for the new track. Blanking the disc made that gap read as a flash;
                // keep the previous cover instead, dimmed, and let ApplyArt swap it in place.
                _lastArt = null;
                _artPending = true;
                _artPendingAt = DateTime.Now;
                LyricsService.Log("art pending " + trackKey);
            }
            else if (_lastPos - _pos > 3.0
                && !(np.Dur.TotalSeconds > 1 && _lastPos > np.Dur.TotalSeconds - 1.5))
            {
                // Same title but the position fell off a cliff: this is the preview/track
                // boundary, not a user seek. Treat it as a switch so it renders once.
                // (A song that simply looped also jumps back to zero -- that one must not
                // flash "waiting", so it is excluded by the "was at the very end" test.)
                _switchUntil = nowT.AddMilliseconds(900);
            }
            _lastPos = _pos;
            if (nowT < _switchUntil || !settled)
            {
                // Settling: one clean state, no half-updated lyric lines. !settled covers the
                // window right after the title starts moving, where the old key is still the
                // only thing we can trust.
                _pos = 0;
                _lineIdx = -1;
                _lineText = TxtWait;
                ShowWaiting(TxtWait);
                _barFill.Width = 0;
                return;
            }
            double total = np.Dur.TotalSeconds;
            _durShown = total;
            double target = np.EstimateSeconds(nowT);
            // The walk itself lives in PlaybackSession (snap threshold, slew cap, end-of-track
            // latch, trust rules) so those rules can be tested without a window.
            _clock.Advance(target, total, np.Playing, np.PosFrozen, np.PosUntrusted, dt, nowT);
            _tickCount++;
            if (_tickCount % 120 == 0)
                LyricsService.Log("clock pos=" + _pos.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)
                    + " target=" + target.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)
                    + " err=" + (target - _pos).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)
                    + " play=" + np.Playing + " smtc=" + np.Pos.TotalSeconds.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)
                    + " frozen=" + np.PosFrozen + " dur=" + np.Dur.TotalSeconds.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)
                    + " untrusted=" + np.PosUntrusted + " key=" + np.Title.Substring(0, Math.Min(6, np.Title.Length)));

            // Some clients (NetEase Cloud Music among them) never report a duration, which used
            // to leave the progress bar pinned at zero. Fall back to the last lyric timestamp so
            // the bar still moves, and keep 0 only when there is nothing to go on.
            double dur2 = np.Dur.TotalSeconds;
            // A reported duration is only trusted while the position still fits inside it:
            // QQ Music is known to report a wrong running time for some tracks (a 7:31 song
            // came back as 21.7s), and trusting that pins the bar at 100% for the whole song.
            bool durTrusted = dur2 > 1 && _pos <= dur2 * 1.2 + 3.0;
            // Guessing the length from the last lyric line only makes sense for the players we
            // know report nothing useful (NetEase & friends). For everyone else a missing
            // duration means the file simply has no length to report (foobar2000 local files),
            // and guessing from possibly-wrong lyrics would invent a bogus progress.
            // Kugou (and the odd web player) sometimes report no length at all. When nothing was
            // reported we are not "distrusting a number", we simply have none, so the last lyric
            // timestamp is the only guess available -- for every player, not just the known-bad ones.
            bool durMissing = dur2 < 1.0;
            if ((durMissing || (Players.IsLaggyTimeline(np.Aumid) && !durTrusted))
                && _doc != null && _doc.Lines != null && _doc.Lines.Count > 0)
                dur2 = _doc.Lines[_doc.Lines.Count - 1].Time + 5.0;
            else if (!durTrusted) dur2 = 0;
            // When nothing tells us how long the track is (local files under foobar2000 / VLC
            // report a position but no end time) the bar keeps its shape as a static, empty
            // track -- it just never advances, which reads as "no progress information" rather
            // than a stalled progress bar.
            double frac = dur2 > 1 ? Config.Clamp(_pos / dur2, 0, 1) : 0;
            // The fill is a layout participant: every Width change forces a measure/arrange pass
            // over the whole card (TextBlocks included, which rebuild their FormattedText). At
            // 30 fps that was most of the card's CPU. One pixel of progress is invisible, so only
            // touch the width when the pixel actually changes.
            double targetW = ProgressBar.FillWidth(_barTrack.ActualWidth, frac, _cfg.ProgressBarStyle);
            if (Math.Abs(_barFill.Width - targetW) >= 1.0) _barFill.Width = targetW;
            // A zero-width rounded Border still paints a 1px nub on the left; without a length
            // the bar is decoration only, so keep the fill out of the picture entirely.
            _barFill.Visibility = dur2 > 1 ? Visibility.Visible : Visibility.Collapsed;


            UpdateLyric();
            PreviewPing();
        }

        bool GateHolds(int idx)
        {
            if (!AudioVoice.GateEnabled || _gateOffSong) return false;
            if (_lineIdx < 0 || idx <= _lineIdx || idx - _lineIdx > 2) return false;
            DateTime now = DateTime.Now;
            if (_gateLine != idx)
            {
                _gateLine = idx;
                _gateSince = now;
                _gateLevel0 = AudioVoice.Now();
                _gateLogged = false;
            }
            double held = (now - _gateSince).TotalMilliseconds;
            // Release on either signal: back within 4 dB of the 1.2 s peak, or a clear +6 dB rise
            // from where the hold started. The second one matters in dense mixes, where the level
            // climbs but never gets near the peak (that is what produced a run of 450 ms caps).
            bool up = AudioVoice.Recovered() || AudioVoice.Now() >= _gateLevel0 + 6.0;
            if (!up && held < GateCapMs) return true;
            if (!_gateLogged && held >= 80.0)
            {
                _gateLogged = true;
                // `held` is wall time since the line came due, so a stalled UI thread (a 4.8 s
                // freeze was logged once) inflates it far past the cap. Report the wait we could
                // actually have produced, and do not let a stall masquerade as a cap in the brake.
                bool stalled = held > GateCapMs + 1000.0;
                bool capped = !stalled && held >= GateCapMs;
                double waited = Math.Min(held, GateCapMs);
                if (!stalled) _gateHeld++;
                if (capped) _gateCaps++;
                LyricsService.Log("lyr gate " + (stalled ? "stalled" : capped ? "cap" : "release")
                    + " line=" + idx.ToString() + " waited=" + ((int)waited).ToString() + "ms");
                // Brake on *caps*, not on holds: a song whose lyrics are early throughout is the
                // one the gate exists for, and there every hold releases on the voice. Caps mean we
                // waited the full window and nothing came -- instrumental break or wrong shape.
                if (_gateLines >= 12 && _gateCaps * 3 > _gateLines)
                {
                    _gateOffSong = true;
                    LyricsService.Log("lyr gate off for this song (capped " + _gateCaps.ToString()
                        + " of " + _gateLines.ToString() + " lines)");
                }
            }
            return false;
        }

        void Animate(UIElement el, double to, int ms)
        {
            var a = new DoubleAnimation(to, TimeSpan.FromMilliseconds(ms));
            a.EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut };
            el.BeginAnimation(UIElement.OpacityProperty, a);
        }

        // Desaturate the cover and let its darkest pixels go semi-transparent so the
        // wallpaper shows through. WPF has no built-in effect for "luminance to alpha"
        // and the pixel-shader route needs fxc.exe (not installed here), so do it on the
        // CPU once per track: at most 192x192 = 36k pixels, well under a millisecond.
        const double HiKnee = 0.62;

        /// <summary>Opacity of the transport row when the pointer is not over the card.
        /// Hovering animates it to 1.0. Was 0.62 before 2026-11-22 (+10 points).</summary>
        const double ControlsIdle = 0.72;

        /// <summary>Everything the cover needs to know about how it should look. One struct so the
        /// pixel loop stays a single pass: adding a slider must not add another traversal.</summary>
        struct ArtTune
        {
            public double Sat, FloorA, HiCut, Brightness, Contrast, Warmth, HueRad, Vignette;
            public bool Tint;
            public double TintDarkR, TintDarkG, TintDarkB, TintLightR, TintLightG, TintLightB, TintMix;
        }

        static bool ParseHex(string hex, out Color c)
        {
            c = Colors.Black;
            if (string.IsNullOrEmpty(hex)) return false;
            string h = hex.Trim().TrimStart('#');
            // The palette writes #AARRGGBB, hand-typed values are usually #RRGGBB. Rejecting the
            // 8-digit form silently dropped every colour picked from the swatches.
            if (h.Length == 8)
            {
                try
                {
                    c = Color.FromArgb(Convert.ToByte(h.Substring(0, 2), 16),
                                       Convert.ToByte(h.Substring(2, 2), 16),
                                       Convert.ToByte(h.Substring(4, 2), 16),
                                       Convert.ToByte(h.Substring(6, 2), 16));
                    return true;
                }
                catch { return false; }
            }
            if (h.Length != 6) return false;
            try
            {
                c = Color.FromRgb(Convert.ToByte(h.Substring(0, 2), 16),
                                  Convert.ToByte(h.Substring(2, 2), 16),
                                  Convert.ToByte(h.Substring(4, 2), 16));
                return true;
            }
            catch { return false; }
        }

        /// <summary>Push the current tint stops through the same pipeline as a new cover.</summary>
        public void SetArtTint(bool on)
        {
            _cfg.ArtTint = on;
            _cfg.SaveDebounced();
            RefreshArt();
        }

        static BitmapSource FadeArt(BitmapSource src, ArtTune t)
        {
            var bgra = new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0);
            int w = bgra.PixelWidth, h = bgra.PixelHeight, stride = w * 4;
            var buf = new byte[stride * h];
            bgra.CopyPixels(buf, stride, 0);
            double maxIn = 0, maxOut = 0, sumIn = 0, sumOut = 0;
            int npx = 0;
            for (int i = 0; i < buf.Length; i += 4)
            {
                double b = buf[i], g = buf[i + 1], r = buf[i + 2], a = buf[i + 3];
                double lum = 0.299 * r + 0.587 * g + 0.114 * b;
                if (lum > maxIn) maxIn = lum;

                // Grading first, so saturation and the highlight knee work on the graded pixel.
                // Brightness is a plain gain, contrast pivots on mid grey, warmth tilts red against
                // blue, and hue rotates in YIQ (no lookup table needed, and it keeps luminance).
                if (t.Brightness != 1.0)
                {
                    r *= t.Brightness; g *= t.Brightness; b *= t.Brightness;
                }
                if (t.Contrast != 1.0)
                {
                    r = (r - 128.0) * t.Contrast + 128.0;
                    g = (g - 128.0) * t.Contrast + 128.0;
                    b = (b - 128.0) * t.Contrast + 128.0;
                }
                if (t.Tint)
                {
                    double tl = (0.299 * r + 0.587 * g + 0.114 * b) / 255.0;
                    if (tl < 0.0) tl = 0.0; else if (tl > 1.0) tl = 1.0;
                    // A slight gamma keeps the deep end from collapsing: a raw linear ramp spends
                    // most of its range on the bright half and the shadow colour barely shows.
                    double g2 = Math.Pow(tl, 0.85);
                    double tr = t.TintDarkR + (t.TintLightR - t.TintDarkR) * g2;
                    double tg = t.TintDarkG + (t.TintLightG - t.TintDarkG) * g2;
                    double tb = t.TintDarkB + (t.TintLightB - t.TintDarkB) * g2;
                    double mix = t.TintMix < 0 ? 0 : (t.TintMix > 1 ? 1 : t.TintMix);
                    r = r + (tr - r) * mix;
                    g = g + (tg - g) * mix;
                    b = b + (tb - b) * mix;
                }
                if (t.Warmth != 0.0)
                {
                    r += t.Warmth * 26.0;
                    b -= t.Warmth * 26.0;
                }
                if (t.HueRad != 0.0)
                {
                    double cs = Math.Cos(t.HueRad), sn = Math.Sin(t.HueRad);
                    double y2 = 0.299 * r + 0.587 * g + 0.114 * b;
                    double i2 = 0.596 * r - 0.274 * g - 0.322 * b;
                    double q2 = 0.211 * r - 0.523 * g + 0.312 * b;
                    double i3 = i2 * cs - q2 * sn;
                    double q3 = i2 * sn + q2 * cs;
                    r = y2 + 0.956 * i3 + 0.621 * q3;
                    g = y2 - 0.272 * i3 - 0.647 * q3;
                    b = y2 - 1.106 * i3 + 1.703 * q3;
                }
                if (r < 0) r = 0; else if (r > 255) r = 255;
                if (g < 0) g = 0; else if (g > 255) g = 255;
                if (b < 0) b = 0; else if (b > 255) b = 255;
                lum = 0.299 * r + 0.587 * g + 0.114 * b;
                sumIn += lum;
                // With a duotone ramp the hue is decided by the two stops, so the saturation slider is
                // disabled in the UI and must not fight the ramp here either.
                double satUse = t.Tint ? 1.0 : t.Sat;
                r = lum + (r - lum) * satUse;
                g = lum + (g - lum) * satUse;
                b = lum + (b - lum) * satUse;
                // Soft highlight rolloff: leave everything below the knee alone and pull the
                // bright end down by up to hiCut (12% at pure white), so a bright cover stops
                // glowing without looking dimmed.
                if (t.HiCut > 0.0005)
                {
                    double lt = lum / 255.0;
                    double kt = (lt - HiKnee) / (1.0 - HiKnee);
                    if (kt > 0.0)
                    {
                        if (kt > 1.0) kt = 1.0;
                        double f = 1.0 - t.HiCut * kt;
                        r *= f; g *= f; b *= f;
                        lum *= f;
                    }
                }
                double lt2 = lum / 255.0;
                if (t.Vignette > 0.0)
                {
                    int pix = i >> 2;
                    double dx = ((pix % w) / (double)w) - 0.5;
                    double dy = ((pix / w) / (double)h) - 0.5;
                    double d = Math.Sqrt(dx * dx + dy * dy) * 1.4142;
                    double f2 = 1.0 - t.Vignette * d * d;
                    if (f2 < 0) f2 = 0;
                    r *= f2; g *= f2; b *= f2;
                    lt2 *= f2;
                }
                double alpha = 255.0 * (t.FloorA + (1.0 - t.FloorA) * Math.Pow(lt2, 0.85));
                if (alpha > 255.0) alpha = 255.0;
                if (alpha < 0.0) alpha = 0.0;
                alpha = alpha * (a / 255.0);
                if (lum > maxOut) maxOut = lum;
                sumOut += lum; npx++;
                buf[i] = (byte)(b < 0 ? 0 : (b > 255 ? 255 : b));
                buf[i + 1] = (byte)(g < 0 ? 0 : (g > 255 ? 255 : g));
                buf[i + 2] = (byte)(r < 0 ? 0 : (r > 255 ? 255 : r));
                buf[i + 3] = (byte)alpha;
            }
            LyricsService.Log("fadeart sat=" + t.Sat + " floor=" + t.FloorA + " hi=" + t.HiCut + " bri=" + t.Brightness + " con=" + t.Contrast + " warm=" + t.Warmth + " hue=" + (t.HueRad * 180.0 / Math.PI).ToString("0") + " vig=" + t.Vignette + " maxLum=" + maxIn.ToString("0.0") + " -> " + maxOut.ToString("0.0") + " meanIn=" + (sumIn / Math.Max(1, npx)).ToString("0.0") + " meanOut=" + (sumOut / Math.Max(1, npx)).ToString("0.0"));
            var res = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, buf, stride);
            res.Freeze();
            return res;
        }

    }
}
