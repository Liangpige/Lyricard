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
            // Only bring back modules that the template still has. This block exists to undo the
            // "no session" hiding above; without the layout check it also undid a *deleted* module,
            // so removing the progress bar on the board and pressing 应用 made it pop back on the
            // next frame while the board insisted it was gone (2026-12-12).
            ModuleRect probe;
            bool hasBar = _layout != null && _layout.TryFind(ModuleKind.Progress, out probe);
            bool hasControls = _layout != null && _layout.TryFind(ModuleKind.Controls, out probe);
            if (hasBar && _barRow.Visibility != Visibility.Visible)
            {
                _barRow.Visibility = Visibility.Visible;
                FadeIn(_barRow, 200);
            }
            if (hasControls && _controls.Visibility != Visibility.Visible)
            {
                _controls.Visibility = Visibility.Visible;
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
                // The switch has to happen here, where the new text is already in place --
                // firing it at the trackKey branch put the motion a settle window too early.
                PlayTitleIn();
                PlayLyricIn();
                LogSongAnim("title");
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
            _songKey = Config.SongKey(np.Aumid, np.Title, np.Artist);
            _songName = string.IsNullOrEmpty(np.Artist) ? (np.Title ?? "") : (np.Title ?? "") + " — " + np.Artist;
            if (rawKey != _seenKey)
            {
                _seenKey = rawKey;
                _seenTitle = np.Title ?? "";
                _seenArtist = np.Artist ?? "";
                _seenSince = nowT;
                if (_unstableSince == DateTime.MinValue) _unstableSince = nowT;
                // Do NOT touch the playhead here. A title that merely wobbles (a player that
                // re-publishes metadata, or two SMTC sessions fighting) used to wipe the
                // position and the line index on every wobble, then the settling branch below
                // re-showed "waiting" with a zero bar: users read that as the card "refreshing"
                // mid-song (2026-12-11 report on v0.5.10). The real track switch -- once the
                // key has held still -- resets the clock in the trackKey block instead.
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
                string album = np.Album ?? "";
                _docArtistUsed = a;
                _docDurUsed = dur;
                var th = new System.Threading.Thread(delegate ()
                {
                    LyricDoc doc = null;
                    try { doc = _lyr.Get(t, a, dur, false, album); }
                    catch { doc = null; }
                    // A lookup that died on the wire deserves another chance while the song is
                    // still playing (the sources were fine, the network was not). A lookup that
                    // simply found nothing is left alone: retrying would only cost time.
                    for (int attempt = 0; doc == null && LyricsService.LastLookupNetworkFail && attempt < 2; attempt++)
                    {
                        System.Threading.Thread.Sleep(attempt == 0 ? 4000 : 12000);
                        if (_pendingKey != key) return;
                        LyricsService.Log("lyric retry " + (attempt + 1) + " t=" + t);
                        try { doc = _lyr.Get(t, a, dur, true, album); }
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
                        _docTitle = t;
                        _docArtist = a;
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

            CheckLocalWatch(nowT, np, artistOut, durNow, settled, snapshotReady);

            // New song: start the bar at zero instead of carrying the old position over. This used
            // to happen by accident (the old anchor snapped us to the reported 0.0); now that an
            // untrusted player is never snapped, it has to be explicit.
            // Keyed on the title only: some players hand out a new AUMID (or flip between two
            // sessions) without changing the song, and that must not look like a track change.
            string trackKey = settled ? (np.Title ?? "") : _trackKey;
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
            if (nowT < _switchUntil)
            {
                // Same song, new session. Myune Music re-publishes its SMTC session mid-song
                // (00:49:23 in the 2026-12-12 log: same title, settle hold fired again); the
                // blanking below then wiped the line and the bar, which the listener reads as
                // "the lyrics dropped out". Only blank when the song actually differs.
                if (!SameTrack() || _doc == null || _lineShownIdx < 0)
                {
                    // A real new track: one clean state, so the first frame of the new song never
                    // shows the old line or a half-moved bar.
                    _pos = 0;
                    _lineIdx = -1;
                    _lineText = TxtWait;
                    ShowWaiting(TxtWait);
                    _barFill.Width = 0;
                    return;
                }
            }
            if (!settled)
            {
                // The title is wobbling right after it changed. Freeze on the last good frame
                // instead of blanking: a wobble is not a new song (2026-12-11: this blanking is
                // what made the card look like it "refreshed" during playback).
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

        // Desaturate the cover and let its darkest pixels go semi-transparent so the
        // wallpaper shows through. WPF has no built-in effect for "luminance to alpha"
        // and the pixel-shader route needs fxc.exe (not installed here), so do it on the
        // CPU once per track: at most 192x192 = 36k pixels, well under a millisecond.
    }
}
