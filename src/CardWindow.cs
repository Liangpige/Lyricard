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
    public class CardWindow : Window
    {
        // default lives in Config.ArtistMaxChars so the settings panel can change it

        public static bool OpenSettingsOnStart;

        // The three "no lyric content" states, kept in one place so that every source
        // (QQ / netease / lrclib / local .lrc) ends up rendering identically.
        public const string TxtWait = "♪ Waiting for music";      // fetching, or before the first line
        public const string TxtInstr = "♪ Instrumental · no lyrics"; // the track has no vocals
        public const string TxtNone = "♪ No lyrics available";     // nothing found anywhere

        public const double CardW = 470;

        // Long titles must not run all the way to the left edge: keep two characters of
        // breathing room (two full-width glyphs at the title font size).
        // left-edge breathing room, in DIP; configurable from the settings panel
        public const double CardH = 120;
        public const double ShadowPad = 128;

        Config _cfg;
        SmtcService _smtc;
        LyricsService _lyr = new LyricsService();

        Border _shadowHost;
        ScaleTransform _inScale;
        TranslateTransform _inShift;

        // Modulation matrix: the card slides, the cover shifts/rotates/swells, the lyrics fade and
        // the progress bar breathes. Extra transforms are spliced into the existing groups so the
        // entrance animation and the hover scaling keep working unchanged.
        TranslateTransform _bassShift;
        RotateTransform _reactorCardRotate;
        TranslateTransform _reactorCoverShift;
        ScaleTransform _reactorCoverScale;
        RotateTransform _reactorCoverRotate;
        TranslateTransform _lyricShift;
        TranslateTransform _lyricPan;
        // True while a long lyric line is mid-scroll. Only then is 60 fps worth the
        // full-window redraw; everything else gets by at 30 without looking worse.
        bool _panActive;
        double _fpsNow = 60.0;
        Canvas _lyricCanvas;
        Canvas _lyricActiveCanvas;
        TextBlock _lyricActive;
        TranslateTransform _lyricActivePan;
        string _panActiveKey;
        double _panActiveW;
        string _panKey;
        double _panTextW;
        double _panStartT = -1;
        TranslateTransform _reactorLyricShift;
        TranslateTransform _reactorBarShift;
        ScaleTransform _reactorBarScale;
        RotateTransform _reactorBarRotate;
        TranslateTransform _reactorTitleShift;
        TranslateTransform _reactorArtistShift;
        TranslateTransform _reactorControlsShift;
        TranslateTransform _reactorBarsShift;
        ScaleTransform _reactorBarsScale;
        RotateTransform _reactorBarsRotate;
        ReactorTargets _reactorTargets;
        bool _motionParked;
        bool _bassHooked;
        readonly System.Diagnostics.Stopwatch _bassClock = new System.Diagnostics.Stopwatch();
        double _bassLast;
        int _visSeq;
        // A hide is in flight: TickBody calls HideAnimated() every frame while paused, and
        // restarting the fade on each call turns it into a slow, juddering tail.
        bool _hiding;
        IntPtr _hwnd;
        int _topTicks;
        bool _menuOpen;
        Border _card;
        Border _outline;   // sibling stroke overlay, see BuildUi
        Canvas _root;
        // Step 4: the card is a canvas of module hosts; LayoutEngine decides the rectangles and
        // ModuleRenderer pushes them onto these hosts (keeping the elements alive across passes).
        Canvas _canvas;
        FrameworkElement _hostTitle, _hostLyric, _hostArtist;
        TextBlock _artist;
        CardElements _elem;
        // Step 5: every hit test asks the layout where the modules are, not the visual tree.
        LayoutResult _layout;
        /// <summary>Last margin baked into the layout; NaN until the first render. Comparing
        /// against it is what lets a margin change grow the panel instead of sliding the text.</summary>
        double _marginShown = double.NaN;

        // Step 6: while the card is being dragged we only move content around; the window
        // size is committed once the mouse comes back up, so a transparent window does not
        // get resized dozens of times per second during the gesture.
        /// <summary>
        /// Raised whenever the model or the look changed. The Look page's preview listens to
        /// this instead of polling — one owner of the data, several views.
        /// </summary>
        public event Action LayoutChanged;
        /// <summary>Fires when a look setting changed: the board must redraw with the new fonts.</summary>
        public event Action LookChanged;

        bool _suspendSize;
        bool _dragging;
        Point _dragCur;
        double _dragLeft, _dragTop;
        double _pendingW = -1, _pendingH = -1;
        Color _artBg = Color.FromArgb(238, 18, 18, 21);
        bool _hasArtBg;
        TextBlock _title;
        Run _runTitle;
        Run _runArtist;
        FontFamily _defaultFont;
        TextBlock _lyric;
        Grid _barRow;
        Border _barTrack;
        Border _barFill;
        StackPanel _controls;
        double _controlsScale = 1.0;
        FrameworkElement _content;
        Ellipse _artEllipse;
        Ellipse _artTop;
        Rectangle _artSquare;
        Rectangle _artSquareRing;
        public Tray TrayRef;
        Grid _artHost;
        CoverSpectrum _coverSpectrum;
        ScaleTransform _artScale;
        RotateTransform _artRotate;
        bool _spinOn;
        // Level bars: one Rectangle per bar, grown from the bottom on the card's own tick.
        Canvas _barsHost;
        Rectangle[] _bars;
        double[] _barsEnv;
        string _barsColorKey;
        double _barsLastT;
        double _barsLastW = -1.0;
        double _barsLastH = -1.0;
        double _spinAngle;

        Btn _btnPlay;
        bool _playingShown;
        DateTime _playCmdAt;
        bool _playCmdWant;
        bool _playCmdActive;
        bool _idle;
        readonly List<Btn> _buttons = new List<Btn>();

        LyricDoc _doc;
        string _docKey = "";
        // What the *first* lookup actually had to work with. SMTC often publishes the title a beat
        // before the artist and the duration, and a lookup made with half a snapshot happily picks
        // the live take or the karaoke. Remember it, and redo the lookup once the rest arrives.
        string _docArtistUsed = "";
        double _docDurUsed = -1;
        // The track key the current document was built for. A lyric arrives a few seconds
        // after the title changes; until it does, the old document must not paint its last
        // line under the new song's title (that is the "previous song's words" flash).
        string _docTrackKey = "";
        string _titleKey = "";
        string _pendingKey = "";

        // ---- audio gate (see AudioVoice) ---------------------------------------
        // The lyric line is due but the voice has not started: hold the old line instead of
        // showing the next one early. Cap is short on purpose -- a wrong hold is worse than an
        // early line, and a long instrumental must never freeze the lyrics.
        const double GateCapMs = 800.0;
        int _gateLine = -1;
        DateTime _gateSince;
        double _gateLevel0;
        bool _gateLogged;
        bool _gateOffSong;
        int _gateLines, _gateHeld, _gateCaps;
        string _trackKey = "";
        // Debounce for the track key: SMTC re-reports the previous title for a moment when a
        // track ends and the player advances, which used to fire two switch transitions.
        string _seenKey = "";
        DateTime _seenSince = DateTime.MinValue;
        string _holdLogged = "";
        DateTime _unstableSince = DateTime.MinValue;
        // The track reached its end and the player has not announced the next one yet: freeze on
        // the last frame rather than resetting to zero on every tick.
        bool _endHold;
        DateTime _endHoldAt = DateTime.MinValue;
        // A VIP preview stops at 60 s and the player jumps straight into the next song: the
        // reported position snaps back to ~0 while the title lags behind for a beat or two.
        // Without a guard the bar and the lyric line lurch twice in 300 ms (""抽搐""). While a
        // switch is settling we hold one clean zero state instead of replaying each partial.
        DateTime _switchUntil = DateTime.MinValue;
        double _lastPos = 0;
        double _pos = -1;
        double _durShown;
        int _lineIdx = -1;
        int _tickCount;
        double _lastBody;
        DateTime _lineShownAt = DateTime.Now;
        string _lineText = "";
        // AMLL TTML karaoke: one Run per timed span on the active row.
        List<LyricWord> _wordModel;
        readonly List<Run> _wordRuns = new List<Run>();
        Brush _wordActiveBrush;
        Brush _wordInactiveBrush;
        int _wordSung = -1;
        // Which lyric line the card is currently showing. Two consecutive lines can have the
        // same text (common in repeated choruses); comparing only the text made those lines
        // look stuck, so the index is part of the change test too.
        int _lineShownIdx = -1;
        string _lyricRendered = "";
        bool _lineFaded;
        DateTime _lineChangeAt = DateTime.MinValue;
        int _lineChangeStreak;
        byte[] _lastArt;
        // The brush that is actually on the disc. Re-applying a byte[] costs a decode + tone pass;
        // this is what a shape switch puts back, and what the safety net below restores if the
        // fill ever ends up empty.
        Brush _artBrush;
        bool _artBright;
        DateTime _artFillRetryAt = DateTime.MinValue;
        bool _artPending;
        DateTime _artPendingAt;
        bool _suppressed;
        bool _fsHidden;
        int _fsTick;
        int _bgTick;
        bool _bgBright;
        bool _fsPending;
        int _fsSame;
        // "no player at all" state (Apple Music not installed / not running).
        int _audibleTicks;
        string _hintPlayer;
        DateTime _hintAt = DateTime.MinValue;

        /// <summary>Set for logon launches: stay hidden until some player publishes a session.</summary>
        public bool HideWhenIdle;
        /// <summary>Hide while a fullscreen window owns the card's monitor (home page option).</summary>
        public bool HideFullscreen;
        // Gutter reserved inside the window for reactor transforms. 128 DIP covers the worst
        // case (48 px offset + 8 deg card rotation / 50 % cover scale / 30 deg bars rotation).
        double _pad = ShadowPad;

        public Config Cfg { get { return _cfg; } }

        public CardWindow(Config cfg, SmtcService smtc)
        {
            _cfg = cfg;
            _smtc = smtc;
            _smtc.ListenAll = cfg.ListenAll;

            // Drop any "before" copy left by an older run: Cancel may only undo an Apply made in
            // this session (see StorePreviousModel), so the file would just sit there misleading.
            try { System.IO.File.Delete(CardConfig.DefaultPath + ".prev"); }
            catch (Exception) { }

            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = false;
            Topmost = true;
            ResizeMode = ResizeMode.NoResize;
            SizeToContent = SizeToContent.WidthAndHeight;
            ShowActivated = false;
            Focusable = false;
            Title = Strings.T("app.title") + " " + Strings.T("app.version");

            BuildUi();
            _defaultFont = _title.FontFamily;
            ApplyLook();

            SourceInitialized += OnSourceInitialized;
            Loaded += OnLoaded;
            DpiChanged += delegate { ScheduleClamp(); };
            Closed += delegate { DetachDisplayHook(); CompositionTarget.Rendering -= OnFrame; };
            Closing += delegate { RememberPosition(); _cfg.Save(); };

            // 60 fps: the lyric scroll, the karaoke highlight and the progress bar all advance
            // on this tick, and 33 ms made a long line's pan visibly step. Every effect that used
            // to assume "one tick = 1/30 s" now takes dt instead, so the cadence can change here
            // without the cover spinning twice as fast.
            //
            // The tick rides CompositionTarget.Rendering rather than a DispatcherTimer, because
            // the dispatcher timer is quantised to the 15.6 ms kernel timer: measured, a 16.7 ms
            // interval fired every 31 ms (32/s) and a 5 ms one still every 15.6 ms (64/s), so 60
            // was unreachable and the cadence jittered between 15 and 31 ms. The composition
            // frame follows the display (~150/s on this 179 Hz panel) and keeps coming at ~32/s
            // while the card is hidden, which is all the idle poll needs.
            CompositionTarget.Rendering += OnFrame;
            // Moving or resizing the card changes what sits behind the 6 px ring: sample on the
            // very next tick instead of waiting for the regular cadence.
            LocationChanged += delegate { _bgTick = 99; };
            SizeChanged += delegate { _bgTick = 99; };

        }

        // ---------------- construction ----------------

        static SolidColorBrush White(double a)
        {
            return new SolidColorBrush(Color.FromArgb((byte)(a * 255), 255, 255, 255));
        }

        // Base font sizes; the personalised look multiplies these.
        double _baseTitleSize = 15.5;
        double _baseArtistSize = 11.5;
        double _baseLyricSize = 15.0;

        // "#RRGGBB" or "#AARRGGBB"; null / empty means "use the built-in colour".
        static Color? TryHex(string s)
        {
            if (string.IsNullOrEmpty(s)) return null;
            string t = s.Trim();
            if (t.StartsWith("#")) t = t.Substring(1);
            try
            {
                if (t.Length == 6)
                    return Color.FromArgb(255,
                        Convert.ToByte(t.Substring(0, 2), 16),
                        Convert.ToByte(t.Substring(2, 2), 16),
                        Convert.ToByte(t.Substring(4, 2), 16));
                if (t.Length == 8)
                    return Color.FromArgb(
                        Convert.ToByte(t.Substring(0, 2), 16),
                        Convert.ToByte(t.Substring(2, 2), 16),
                        Convert.ToByte(t.Substring(4, 2), 16),
                        Convert.ToByte(t.Substring(6, 2), 16));
            }
            catch { }
            return null;
        }

        /// <summary>
        /// The colour a module should wear right now. Hand-picked wins unless the module follows the
        /// backdrop, in which case the light/dark pair does; the hand-picked value is never erased,
        /// so switching the follow switch back off restores exactly what the user had.
        /// </summary>
        Color Adapt(bool follow, string light, string dark, string handPicked, Color fallback)
        {
            Color c;
            if (follow && ParseHex(_bgBright ? light : dark, out c)) return c;
            if (ParseHex(handPicked, out c)) return c;
            return fallback;
        }

        // Solid colour unless the module has a gradient: the start is always the resolved module
        // colour (manual or adaptive), so turning the backdrop switch on recolours the gradient
        // without losing the chosen end colour.
        Brush TextBrush(bool follow, string light, string dark, string handPicked, Color fallback,
                        bool gradient, string endHex, double angle)
        {
            Color start = Adapt(follow, light, dark, handPicked, fallback);
            if (!gradient) return new SolidColorBrush(start);
            Color end = start;
            Color picked;
            if (ParseHex(endHex, out picked)) end = picked;
            var br = new LinearGradientBrush(start, end, angle);
            br.MappingMode = BrushMappingMode.RelativeToBoundingBox;
            double rad = angle * Math.PI / 180.0;
            br.StartPoint = new Point(0.5 - 0.5 * Math.Cos(rad), 0.5 - 0.5 * Math.Sin(rad));
            br.EndPoint = new Point(0.5 + 0.5 * Math.Cos(rad), 0.5 + 0.5 * Math.Sin(rad));
            return br;
        }

        Brush BarTrackBrush()
        {
            if (_cfg.AdaptBar)
            {
                // A solid track would merge with a solid fill and the bar would read as one line,
                // so an unset track follows the fill's hue at arm's length instead.
                Color tc;
                if (ParseHex(_bgBright ? _cfg.BarTrackLight : _cfg.BarTrackDark, out tc)) return new SolidColorBrush(tc);
                return _bgBright ? new SolidColorBrush(Color.FromArgb(0x4D, 0x1B, 0x1B, 0x1F)) : White(0.30);
            }
            Color? c = TryHex(_cfg.BarColor);
            if (c.HasValue) return new SolidColorBrush(c.Value);
            return _cfg.ClearBg ? White(0.30) : White(0.16);
        }

        Brush BarFillBrush()
        {
            if (_cfg.AdaptBar) return new SolidColorBrush(AdaptPairColour(_cfg.BarFillLight, _cfg.BarFillDark, 0.92));
            Color? c = TryHex(_cfg.BarFillColor);
            if (c.HasValue) return new SolidColorBrush(c.Value);
            return White(0.92);
        }

        /// <summary>The light/dark pair of a follow-the-backdrop colour, with the built-in fallback.</summary>
        Color AdaptPairColour(string light, string dark, double whiteAlpha)
        {
            Color c;
            if (ParseHex(_bgBright ? light : dark, out c)) return c;
            return _bgBright ? Color.FromRgb(0x1B, 0x1B, 0x1F) : White(whiteAlpha).Color;
        }

        // Applies every personalised style knob. Safe to call at any time (live preview).
        public const double CardPadX = 16;
        public const double CardBorder = 1;
        public const double ColGap = 20;

        // width taken by everything except the text column: padding + border + gap + cover
        public double CardBase()
        {
            return CardPadX * 2 + CardBorder * 2 + ColGap + _cfg.ArtSize;
        }

        // natural (100%) width of the text column
        public double NaturalCol()
        {
            return CardW - CardBase();
        }

        public double CardWidthNow()
        {
            return (_card != null && _card.Width > 1) ? _card.Width : CardW;
        }

        // Horizontal placement of the transport buttons: 0% = flush left, 50% = centered,
        // ---- module layout (Step 4) -----------------------------------------

        /// <summary>
        /// Build the module model for the current look. Today it is the default template with the
        /// configured cover size and bar thickness; later steps will load it from config instead.
        /// </summary>
        CardConfig _model;

        /// <summary>The live model: the board edits this, the card renders it.</summary>
        public CardConfig Model
        {
            get
            {
                if (_model == null) _model = CardModel();
                return _model;
            }
        }

        /// <summary>Direct edit hook for the board: change Model, then ask for a re-render.</summary>
        /// <summary>Drop the cached template and load it again. Toggling a template flag mutates the
        /// file; anything still holding the old instance would otherwise keep rendering the old flag.</summary>
        public void ReloadModel()
        {
            _model = null;
            LyricsService.Log("model reload inline=" + (Model != null && Model.TitleArtistInline ? "1" : "0"));
            Render();
        }

        public void InvalidateModel()
        {
            LyricsService.Log("model invalidate -> re-render");
            Render();
        }

        public CardConfig CardModel()
        {
            // Sizes come from the metrics, never pinned into the model: a pinned 96 px cover or
            // 3 px bar would stay at desktop size when the board renders the same model smaller.
            // The template comes from layout.ini; a missing file falls back to the factory look.
            return CardConfig.LoadOr(CardConfig.DefaultPath);
        }

        /// <summary>
        /// Persist the live template (called after the board applies a draft). The previous file is
        /// kept as layout.prev.ini so Cancel can put the card back the way it was.
        /// </summary>
        public bool SaveModel()
        {
            CardConfig m = Model;
            if (m == null) return false;
            try
            {
                string path = CardConfig.DefaultPath;
                if (System.IO.File.Exists(path)) System.IO.File.Copy(path, path + ".prev", true);
            }
            catch (Exception) { }
            return m.Save(CardConfig.DefaultPath);
        }

        /// <summary>
        /// True only when an Apply has happened in this process and the on-disk "before" copy still
        /// belongs to it. The file alone is not enough: it outlives the process, so pressing Cancel
        /// in a later session used to roll the card back to a template applied days earlier.
        /// </summary>
        static bool _hasUndo;

        /// <summary>Stash a template as the "before" state so Cancel can return to it.</summary>
        public void StorePreviousModel(CardConfig model)
        {
            if (model == null) return;
            model.Save(CardConfig.DefaultPath + ".prev");
            _hasUndo = true;
        }

        /// <summary>Undo the last applied template. False when there is nothing to go back to.</summary>
        public bool RestorePreviousModel()
        {
            string prev = CardConfig.DefaultPath + ".prev";
            // No Apply in this session = nothing to undo. Without this guard a Cancel would
            // restore whatever layout.ini.prev happens to be lying around (it survives restarts).
            if (!_hasUndo) return false;
            try
            {
                if (!System.IO.File.Exists(prev)) return false;
                CardConfig old = CardConfig.Parse(System.IO.File.ReadAllText(prev, System.Text.Encoding.UTF8));
                CardConfig live = Model;
                live.Modules.Clear();
                for (int i = 0; i < old.Modules.Count; i++) live.Modules.Add(old.Modules[i].Clone());
                live.Save(CardConfig.DefaultPath);
                InvalidateModel();
                _hasUndo = false;
                try { System.IO.File.Delete(prev); } catch (Exception) { }
                LyricsService.Log("board cancel -> restored template from layout.ini.prev");
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>Metrics for the current look: fonts follow the scale sliders; the column width is fixed.</summary>
        public CardMetrics Metrics()
        {
            CardMetrics m = new CardMetrics();
            m.ArtSize = _cfg.ArtSize;
            m.Margin = _cfg.BgMargin > 0 ? _cfg.BgMargin : 0;
            m.BarThickness = _cfg.BarThickness;
            m.TitleFont = _baseTitleSize * _cfg.TitleScale;
            m.ArtistFont = _baseArtistSize * _cfg.ArtistScale;
            m.LyricFont = _baseLyricSize * _cfg.LyricScale;
            m.LyricRows = _cfg.LyricMulti ? LyricWindow.ClampRows(_cfg.LyricRows) : 1;
            m.LyricRowH = _cfg.LyricMulti
                ? LyricWindow.RowHeight(m.LyricFont, _cfg.LyricLineGap, _cfg.LyricActiveScale)
                : 0;
            // The text column must NOT follow BarScale. It used to, so shortening the progress bar
            // also pulled the auto-placed cover (and the card's width) leftwards, which looked like
            // the cover moving on its own. Bar length is the Progress module's width and nothing else.
            double col = Math.Max(120, NaturalCol());
            m.CardW = col + CardBase();
            return m;
        }

        /// <summary>
        /// Recompute the layout and push it onto the living elements. Called after a look change
        /// and once when the window is built; nothing here creates or destroys visuals.
        /// </summary>
        void Render()
        {
            if (_canvas == null || _card == null) return;
            CardConfig model = Model;
            // Character caps live in the template as "may show N characters"; resolve them to a
            // width on a copy so the saved file keeps W auto and the cap stays live.
            CardConfig effective = model.Clone();
            effective.ResolveMaxCharsWidths();
            LayoutResult lay = LayoutEngine.Compute(effective, Metrics());
            // 背景边缘余量: LayoutEngine grows the card and pushes the boxes inward by the
            // margin. Move the window back by the same delta so the outer edge expands and the
            // text stays put. The very first pass only records the value -- the window has not
            // been placed yet and its saved position already matches this margin.
            double marginNow = _cfg.BgMargin > 0 ? _cfg.BgMargin : 0;
            if (!double.IsNaN(_marginShown))
            {
                double dm = marginNow - _marginShown;
                if (Math.Abs(dm) > 0.001 && !double.IsNaN(Left) && !double.IsNaN(Top))
                {
                    Left -= dm;
                    Top -= dm;
                }
            }
            _marginShown = marginNow;
            if (_suspendSize)
            {
                // content only; CommitCardSize() runs when the drag ends
                _pendingW = lay.CardW;
                _pendingH = lay.CardH;
            }
            else
            {
                ApplyCardSize(lay.CardW, lay.CardH, true);
            }
            if (_elem == null) _elem = new CardElements();
            _elem.Title = _hostTitle;
            _elem.Lyrics = _hostLyric;
            _elem.Progress = _barRow;
            _elem.Controls = _content;
            _elem.Cover = _artHost;
            _layout = lay;
            ModuleRenderer.Apply(_canvas, model, lay, _elem);
            ApplyControlsScale();
            ApplyControlsPos();
            PlaceArtist(model, lay);
            ApplyModuleCaps(lay);
            ApplyBars(lay);
            NotifyLayoutChanged();
        }

        /// <summary>
        /// Keep the inline run and the standalone box in sync with whichever one the template uses.
        /// Each player tick calls this, so it must not resurrect the inline artist after the board
        /// moved the artist module onto its own line.
        /// </summary>
        /// <summary>Force the artist line to re-read the template. Changing "same line" flips which
        /// element owns the text, and the text itself has not changed, so the tick-time "only write
        /// when different" guard would leave both copies empty.</summary>
        public void RefreshArtistLine()
        {
            SetArtistText(_artistText);
        }

        void SetArtistText(string art)
        {
            _artistText = art ?? "";
            ModuleConfig ac = Model == null ? null : Model.Find(ModuleKind.Artist);
            bool sameLine = Model != null && Model.TitleArtistInline;
            bool standalone = !sameLine && ac != null && (!double.IsNaN(ac.X) || !double.IsNaN(ac.Y));
            if (_runArtist != null) _runArtist.Text = standalone ? "" : ("   " + _artistText);
            if (_artist != null && standalone) _artist.Text = _artistText;
            if (_hostArtist != null) _hostArtist.Visibility = standalone ? Visibility.Visible : Visibility.Collapsed;
        }

        /// <summary>
        /// The artist can be dragged anywhere: once its module carries explicit coordinates it gets
        /// its own box and the inline run on the title line is cleared. Left alone it keeps riding
        /// on the title line, which is the default look.
        /// </summary>
        void PlaceArtist(CardConfig model, LayoutResult lay)
        {
            if (_artist == null || _hostArtist == null || _runArtist == null) return;
            ModuleConfig ac = model.Find(ModuleKind.Artist);
            ModuleRect ar;
            // Two states, not three: same line (inline run) or its own box (wherever the layout puts
            // it). Hiding the box because the module still had an automatic position is what made the
            // artist vanish when the switch was turned off.
            bool sameLine = model.TitleArtistInline;
            bool explicitPos = !sameLine;
            if (!explicitPos || !lay.TryFind(ModuleKind.Artist, out ar))
            {
                if (!explicitPos)
                {
                    // Same line: the artist belongs to the title run. Write it here as well, because a
                    // toggle changes *which* element owns the text while the text itself is unchanged,
                    // so the "only write when different" guard in the tick can leave both sides blank.
                    _artist.Visibility = Visibility.Collapsed;
                    _hostArtist.Visibility = Visibility.Collapsed;
                    _hostArtist.Width = 0; _hostArtist.Height = 0;
                    if (_runArtist != null && _artistText != null
                        && _runArtist.Text != ("   " + _artistText))
                        _runArtist.Text = "   " + _artistText;
                    return;
                }
            }
            if (!lay.TryFind(ModuleKind.Artist, out ar))
            {
                LyricsService.Log("artist place: no rect");
                return;
            }
            LyricsService.Log("artist place standalone=" + (explicitPos ? "1" : "0")
                + " rect=" + ar.X.ToString("0.0") + "," + ar.Y.ToString("0.0") + " " + ar.W.ToString("0.0") + "x" + ar.H.ToString("0.0")
                + " text=" + (_artistText ?? ""));
            _runArtist.Text = "";
            _hostArtist.Visibility = Visibility.Visible;
            _hostArtist.Width = Math.Max(1.0, ar.W);
            _hostArtist.Height = Math.Max(1.0, ar.H);
            Canvas.SetLeft(_hostArtist, ar.X);
            Canvas.SetTop(_hostArtist, ar.Y);
            _artist.Text = _artistText;
            _boxArtistW = Math.Max(1.0, ar.W);
            _artist.Width = Math.Max(1.0, ar.W);
            LyricsService.Log("artist host vis=" + _hostArtist.Visibility
                + " w=" + _hostArtist.Width.ToString("0.0") + " at=" + Canvas.GetLeft(_hostArtist).ToString("0.0")
                + "," + Canvas.GetTop(_hostArtist).ToString("0.0")
                + " txt=" + (_artist.Text ?? "") + " op=" + _artist.Opacity.ToString("0.00"));
            UpdateLayout();
        }

        /// <summary>
        /// A module's W is a hard cap: real text is clipped to it with an ellipsis, it never widens
        /// the card. Without this the title/lyric runs could push the window wider than the model.
        /// </summary>
        Canvas _dbg;

        void DrawDebugRects(LayoutResult lay)
        {
            if (_dbg == null)
            {
                _dbg = new Canvas { IsHitTestVisible = false };
                Panel root = null;
                if (_hostTitle != null) root = _hostTitle.Parent as Panel;
                if (root == null && Content is Panel) root = (Panel)Content;
                if (root != null) root.Children.Add(_dbg);
            }
            _dbg.Children.Clear();
            foreach (ModuleKind k in new ModuleKind[] { ModuleKind.Title, ModuleKind.Artist, ModuleKind.Lyrics, ModuleKind.Progress, ModuleKind.Cover, ModuleKind.Controls })
            {
                ModuleRect r;
                if (!lay.TryFind(k, out r)) continue;
                var b = new System.Windows.Shapes.Rectangle
                {
                    Width = Math.Max(1.0, r.W), Height = Math.Max(1.0, r.H),
                    Stroke = k == ModuleKind.Title ? Brushes.Red : k == ModuleKind.Artist ? Brushes.Lime : Brushes.DeepSkyBlue,
                    StrokeThickness = 1.0
                };
                Canvas.SetLeft(b, r.X); Canvas.SetTop(b, r.Y);
                _dbg.Children.Add(b);
            }
        }

        int _geoLog;

        void LogGeometry(LayoutResult lay)
        {
            if (lay == null) return;
            ModuleRect rr;
            string parts = "";
            if (lay.TryFind(ModuleKind.Title, out rr)) parts += string.Format(" title={0:F0},{1:F0} {2:F0}x{3:F0}", rr.X, rr.Y, rr.W, rr.H);
            if (lay.TryFind(ModuleKind.Artist, out rr)) parts += string.Format(" artist={0:F0},{1:F0} {2:F0}x{3:F0}", rr.X, rr.Y, rr.W, rr.H);
            if (lay.TryFind(ModuleKind.Lyrics, out rr)) parts += string.Format(" lyrics={0:F0},{1:F0} {2:F0}x{3:F0}", rr.X, rr.Y, rr.W, rr.H);
            if (lay.TryFind(ModuleKind.Cover, out rr)) parts += string.Format(" cover={0:F0},{1:F0} {2:F0}x{3:F0}", rr.X, rr.Y, rr.W, rr.H);
            LyricsService.Log(string.Format("geo content={0:F0}x{1:F0} win={2:F0}x{3:F0} card={4:F0}x{5:F0} scale={6:F2} clear={7}{8}",
                lay.BoundsW, lay.BoundsH,
                Width, Height,
                _card == null ? -1 : _card.ActualWidth, _card == null ? -1 : _card.ActualHeight,
                _cfg.Scale, _cfg.ClearBg, parts));
        }

        /// <summary>Hex the radial spectrum should use for the current light/dark rule.</summary>
        string ResolveRadialColour()
        {
            string mode = _cfg.RadialAdaptMode;
            if (mode == "backdrop" || mode == "cover")
            {
                bool bright = mode == "cover" ? _artBright : _bgBright;
                return bright ? _cfg.RadialLight : _cfg.RadialDark;
            }
            return _cfg.RadialColor;
        }

        /// <summary>What the bars should be painted with right now (per-row colour wins).</summary>
        Color ResolveBarsColour()
        {
            Color c = Colors.White, tmp;
            string mode = _cfg.BarsAdaptMode;
            if (mode == "backdrop" || mode == "cover")
            {
                bool bright = mode == "cover" ? _artBright : _bgBright;
                return ParseHex(bright ? _cfg.BarsLight : _cfg.BarsDark, out tmp) ? tmp : Colors.White;
            }
            if (ParseHex(_cfg.BarsColor, out tmp)) c = tmp;
            // The spectrum has its own key. It used to borrow the bar colours, which meant editing
            // 进度条 repainted the bars behind the user's back (a user-reported bug).
            return c;
        }

        /// <summary>Colour of one bar: the base colour, or a left-to-right blend when gradient is on.</summary>
        Color ResolveBarColour(int index, int count)
        {
            Color a = ResolveBarsColour();
            Color b;
            if (!_cfg.BarsGradient || count < 2 || !ParseHex(_cfg.BarsColor2, out b)) return a;
            double t = (double)index / (count - 1);
            return Color.FromRgb(
                (byte)Math.Round(a.R + (b.R - a.R) * t),
                (byte)Math.Round(a.G + (b.G - a.G) * t),
                (byte)Math.Round(a.B + (b.B - a.B) * t));
        }

        /// <summary>Changes whenever the colour the bars are painted with changes.</summary>
        string BarsColourKey()
        {
            // the key decides when the bars get rebuilt: following the backdrop means the verdict
            // itself is part of the key
            string state = "";
            if (_cfg.BarsAdaptMode == "cover") state = _artBright ? "|cover-light" : "|cover-dark";
            else if (_cfg.BarsAdaptMode == "backdrop") state = _bgBright ? "|light" : "|dark";
            return (_cfg.BarsColor ?? "") + "|" + (_cfg.BarsGradient ? "grad:" + (_cfg.BarsColor2 ?? "") : "solid") + "|" + _cfg.BarsAdaptMode + state;
        }

        /// <summary>Sizes and rebuilds the bar row from the template rect.</summary>
        void ApplyBars(LayoutResult lay)
        {
            if (_barsHost == null) return;
            ModuleRect r;
            if (lay == null || !lay.TryFind(ModuleKind.MusicBars, out r) || r.W < 8.0 || r.H < 4.0)
            {
                _barsHost.Visibility = Visibility.Collapsed;
                _bars = null;
                return;
            }
            _barsHost.Visibility = Visibility.Visible;
            _barsHost.Width = r.W;
            _barsHost.Height = r.H;
            Canvas.SetLeft(_barsHost, r.X);
            Canvas.SetTop(_barsHost, r.Y);

            // Count: the user's number wins; otherwise as many bars as the width can hold at the
            // configured thickness. Either way the bars must still fit, so the width is the ceiling.
            double barW = _cfg.BarsThickness;
            if (barW < 2.0) barW = 2.0;
            int fit = (int)(r.W / (barW * 1.9));
            if (fit < 2) fit = 2;
            int n = _cfg.BarsCount > 0 ? _cfg.BarsCount : fit;
            if (n > fit) n = fit;
            if (n < 2) n = 2;
            if (n > 96) n = 96;
            Color c = ResolveBarsColour();
            string ckey = BarsColourKey();
            if (_bars != null && _bars.Length == n && Math.Abs(_barsLastW - r.W) < 0.5 && Math.Abs(_barsLastH - r.H) < 0.5
                && Math.Abs(_barsLastT - barW) < 0.01)
            {
                // Same geometry, different colour: retint in place. This early return used to swallow
                // colour edits, so the row kept its old colour until the app was restarted.
                if (ckey != _barsColorKey)
                {
                    for (int i = 0; i < _bars.Length; i++) _bars[i].Fill = new SolidColorBrush(ResolveBarColour(i, _bars.Length));
                    _barsColorKey = ckey;
                    LyricsService.Log("bars recolour " + ckey + " -> #" + c.A.ToString("X2") + c.R.ToString("X2") + c.G.ToString("X2") + c.B.ToString("X2"));
                }
                return;
            }

            _barsLastW = r.W;
            _barsLastH = r.H;
            _barsLastT = barW;
            _bars = new Rectangle[n];
            _barsEnv = new double[n];
            _barsHost.Children.Clear();
            _barsColorKey = ckey;
            double bw = barW;
            // Spread the leftover over the n-1 gaps BETWEEN the bars, not over n slots, so the first
            // bar starts at the box's left edge and the last one ENDS ON the right edge. With the old
            // n-slot split the row always fell short by one gap (at 320 DIP that is ~4.7 DIP), so the
            // spectrum's right end never lined up with a full-width progress bar (2026-12-09).
            double gap = n > 1 ? (r.W - n * bw) / (n - 1) : 0;
            if (gap < 0.5) gap = 0.5;
            for (int i = 0; i < n; i++)
            {
                Rectangle q = new Rectangle { Width = bw, Height = 1.0, Fill = new SolidColorBrush(ResolveBarColour(i, n)), RadiusX = bw * 0.35, RadiusY = bw * 0.35 };
                Canvas.SetLeft(q, i * (bw + gap));
                Canvas.SetTop(q, r.H - 1.0);
                _barsHost.Children.Add(q);
                _bars[i] = q;
            }
        }

        /// <summary>
        /// One step of the bars. The level is the device peak (not a spectrum), so the shape comes from
        /// a fixed arch across the row plus a slow wobble per bar; attack is quick, release is slow, so
        /// the row breathes instead of flickering.
        /// </summary>
        void StepBars(bool playing, double dt)
        {
            if (_bars == null || _bars.Length == 0 || _barsEnv == null) return;
            // The row's colour is compared here, on the frame path, because every other entry point
            // (ApplyLook, Render) can be skipped while the card is idle or hidden. Cheap: one string
            // compare unless the colour actually changed.
            string ckeyNow = BarsColourKey();
            if (ckeyNow != _barsColorKey)
            {
                Color cNow = ResolveBarsColour();
                for (int i = 0; i < _bars.Length; i++) _bars[i].Fill = new SolidColorBrush(ResolveBarColour(i, _bars.Length));
                _barsColorKey = ckeyNow;
                LyricsService.Log("bars retint " + ckeyNow + " -> #" + cNow.A.ToString("X2") + cNow.R.ToString("X2") + cNow.G.ToString("X2") + cNow.B.ToString("X2"));
            }
            int n = _bars.Length;
            double h = _barsHost.Height;

            // Real band levels, and nothing but real band levels. When the capture is unavailable the
            // row reads as silence (all bars down) rather than switching to an invented shape: a row
            // that guesses is worse than a row that admits it has nothing to show.
            float[] bands = playing ? AudioSpectrum.Bands(n) : null;
            double t = _stepBarsClock++;
            double mid = (n - 1) / 2.0;

            for (int i = 0; i < n; i++)
            {
                double target;
                if (bands != null)
                {
                    // Bands arrive as linear amplitudes and a loud mix still only reaches ~0.4, so a
                    // straight mapping draws a low dashed line. A gamma lifts the middle of the range
                    // where most music lives, which is what makes the row read as a spectrum.
                    target = Math.Pow(bands[i], 0.62) * 1.05;
                    // A touch of the arch keeps the row from looking like noise on quiet passages.
                    double arch = 1.0 - Math.Abs(i - mid) / Math.Max(1.0, mid) * 0.18;
                    target *= arch;
                }
                else
                {
                    target = 0.0;
                }
                if (target > 1.0) target = 1.0;
                if (target < 0.0) target = 0.0;
                double cur = _barsEnv[i];
                // The attack/release coefficients are tuned per 30 fps frame (the rate the
                // presets were made on). Raising the tick must not make the row twice as jumpy,
                // so re-derive the per-frame alpha from dt: same curve per second.
                double k = target > cur ? _cfg.BarsAttack : _cfg.BarsRelease;
                double alpha = 1.0 - Math.Pow(1.0 - k, dt * 30.0);
                if (alpha < 0.0) alpha = 0.0; else if (alpha > 1.0) alpha = 1.0;
                cur += (target - cur) * alpha;
                _barsEnv[i] = cur;
                double bh = cur * h;
                double minH = Math.Min(h, Math.Max(0.0, _cfg.BarsMinHeight));
                if (bh < minH) bh = minH;
                _bars[i].Height = bh;
                Canvas.SetTop(_bars[i], h - bh);
            }
        }

        double _stepBarsClock;

        void ApplyModuleCaps(LayoutResult lay)
        {
            ModuleRect t, l;
            if (lay.TryFind(ModuleKind.Title, out t) && _title != null)
            {
                // The host is exactly the module rect. Without that the TextBlock is measured
                // against the whole canvas and MaxWidth never has anything to trim.
                if (_hostTitle != null) { _hostTitle.Width = Math.Max(1.0, t.W); _hostTitle.Height = Math.Max(1.0, t.H); _hostTitle.ClipToBounds = true; }
                // Width, not MaxWidth: the box *is* the text box, so the TextBlock has to be told
                // the exact measure or WPF sizes it against the whole canvas and never trims.
                if ((_geoLog++ % 15) == 0) LogGeometry(lay);
                // AMC_DEBUG_RECTS=1 draws the module rects straight on the card, so a screenshot
                // shows whether the text actually lives where the template says it does.
                if (Environment.GetEnvironmentVariable("AMC_DEBUG_RECTS") == "1") DrawDebugRects(lay);
                _boxTitleW = Math.Max(1.0, t.W);
                _title.Width = Math.Max(1.0, t.W);
                _title.TextTrimming = TextTrimming.CharacterEllipsis;
                _title.TextWrapping = TextWrapping.NoWrap;
            }
            if (lay.TryFind(ModuleKind.Lyrics, out l) && _lyric != null)
            {
                if (_hostLyric != null) { _hostLyric.Width = Math.Max(1.0, l.W); _hostLyric.Height = Math.Max(1.0, l.H); _hostLyric.ClipToBounds = true; }
                if (_lyricCanvas != null) { _lyricCanvas.Width = Math.Max(1.0, l.W); _lyricCanvas.Height = Math.Max(1.0, l.H); }
                if (_lyricActiveCanvas != null) { _lyricActiveCanvas.Width = Math.Max(1.0, l.W); _lyricActiveCanvas.Height = Math.Max(1.0, l.H); }
                _lyric.Width = Math.Max(1.0, l.W);
                _lyric.TextTrimming = _cfg.LyricScroll && !_cfg.LyricMulti ? TextTrimming.None : TextTrimming.CharacterEllipsis;
                _lyric.TextWrapping = TextWrapping.NoWrap;
            }
        }

        /// <summary>Font size a module asks for, or the fallback the look settings imply.</summary>
        public double ModuleFontSize(ModuleKind kind)
        {
            ModuleConfig m = Model == null ? null : Model.Find(kind);
            if (m == null || m.FontSize <= 0) return 0.0;
            return m.FontSize;
        }

        double ModuleFont(ModuleKind kind, double fallback)
        {
            double pinned = ModuleFontSize(kind);
            return pinned > 0 ? pinned : fallback;
        }

        /// <summary>The artist name, cached so the standalone artist box can show it.</summary>
        string _artistText = "";

        /// <summary>Tell every view that the card's look changed. Safe to call by hand.</summary>
        public void NotifyLayoutChanged()
        {
            if (LayoutChanged != null) LayoutChanged();
        }

        /// <summary>The card itself — the preview board samples this visual, it does not redraw it.</summary>
        public FrameworkElement CardVisual
        {
            get { return _card; }
        }

        /// <summary>The artwork element itself (a rotating Ellipse, or null while it has no art).</summary>
        public FrameworkElement CardArt
        {
            get { return _artEllipse; }
        }

        /// <summary>The configured overall scale, so a sketch can draw at the same factor.</summary>
        public double ScaleValue
        {
            get { return _cfg.Scale; }
        }

        /// <summary>Playback position as 0..1, read straight from the clock the card shows.</summary>
        public double Progress01
        {
            get { return _durShown > 1 ? _pos / _durShown : 0; }
        }

        /// <summary>Vertical padding between the card edge and its content canvas.</summary>
        public double CardPadTop
        {
            get { return 12.0; }
        }

        /// <summary>Last computed layout, so a view can reuse the card's own rects.</summary>
        public LayoutResult CardLayout
        {
            get { return _layout; }
        }

        /// <summary>Logical size of the card right now (without the shadow margin).</summary>
        public double CardWidth
        {
            get { return _card != null && _card.Width > 1 ? _card.Width : CardW; }
        }

        public double CardHeight
        {
            get { return _card != null && _card.Height > 1 ? _card.Height : 122.0; }
        }

        /// <summary>Point the board at this card. Content follows automatically.</summary>
        /// <summary>Current content, style and artwork as plain data; the board paints from this.</summary>
        public CardScene Scene()
        {
            var sc = new CardScene();
            sc.Title = _runTitle == null ? "" : _runTitle.Text;
            sc.Artist = _runArtist == null ? "" : _runArtist.Text.Trim();
            sc.Lyric = _lyric == null ? "" : _lyricRendered;
            sc.Progress01 = _durShown > 1 ? _pos / _durShown : 0;
            sc.Playing = _playingShown;
            sc.Artwork = _artEllipse == null ? null : _artEllipse.Fill;
            sc.Spin = _artRotate == null ? 0 : _artRotate.Angle;
            sc.Halo = false;   // the cover glow was removed
            // A module may pin its own size; otherwise the global look scale decides.
            sc.TitleSize = ModuleFont(ModuleKind.Title, _baseTitleSize * _cfg.TitleScale);
            sc.ArtistSize = ModuleFont(ModuleKind.Artist, _baseArtistSize * _cfg.ArtistScale);
            sc.LyricSize = ModuleFont(ModuleKind.Lyrics, _baseLyricSize * _cfg.LyricScale);
            sc.BarThickness = _cfg.BarThickness;
            sc.TitleBrush = _runTitle == null ? Brushes.White : _runTitle.Foreground;
            sc.ArtistBrush = _artist != null && _artist.Visibility == Visibility.Visible
                ? _artist.Foreground
                : (_runArtist == null ? Brushes.White : _runArtist.Foreground);
            sc.LyricBrush = _lyric == null ? Brushes.White : _lyric.Foreground;
            sc.BarTrackBrush = _barTrack == null ? Brushes.White : _barTrack.Background;
            sc.BarFillBrush = _barFill == null ? Brushes.White : _barFill.Background;
            sc.ControlsBrush = _btnPlay == null || _btnPlay.Glyph == null || _btnPlay.Glyph.Children.Count == 0
                ? Brushes.White : ((Shape)_btnPlay.Glyph.Children[0]).Fill;
            return sc;
        }

        /// <summary>
        /// Retired with the sketch pad: the board draws placeholders from its own draft and
        /// never mirrors the card, so there is nothing to feed it any more.
        /// </summary>

        /// <summary>
        /// Card size changes are eased over 120 ms so a lyric line that grows or shrinks does
        /// not make the window snap. Width only moves when the look asks for it, so both are
        /// animated together to keep the cover from sliding while the box grows.
        /// </summary>
        void ApplyCardSize(double w, double h, bool animate)
        {
            if (_card == null) return;
            double fromW = _card.ActualWidth > 1 ? _card.ActualWidth : w;
            double fromH = _card.ActualHeight > 1 ? _card.ActualHeight : h;
            bool same = Math.Abs(fromW - w) < 0.5 && Math.Abs(fromH - h) < 0.5;
            if (!animate || same)
            {
                _card.BeginAnimation(FrameworkElement.WidthProperty, null);
                _card.BeginAnimation(FrameworkElement.HeightProperty, null);
                _card.Width = w;
                _card.Height = h;
                return;
            }
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            var aw = new DoubleAnimation(fromW, w, TimeSpan.FromMilliseconds(120)) { EasingFunction = ease };
            var ah = new DoubleAnimation(fromH, h, TimeSpan.FromMilliseconds(120)) { EasingFunction = ease };
            _card.BeginAnimation(FrameworkElement.WidthProperty, aw);
            _card.BeginAnimation(FrameworkElement.HeightProperty, ah);
        }

        /// <summary>Finish a deferred resize (end of a drag).</summary>
        void CommitCardSize()
        {
            if (_pendingW > 0 && _pendingH > 0) ApplyCardSize(_pendingW, _pendingH, false);
            _pendingW = _pendingH = -1;
        }

        // 100% = flush right (the default). Percent is taken over the FREE width
        // (column width minus the button row's own width), so it stays meaningful when the
        // card widens or narrows.
        /// <summary>
        /// Buttons follow the Controls module's box height: 30 units is the design size, so a
        /// template with a taller module gets bigger hit boxes and bigger glyphs, and the board's
        /// 暂停/播放 box is the same number. Scales each button (not the row) so the row's own
        /// width -- and therefore the centring in ApplyControlsPos -- stays correct.
        /// </summary>
        void ApplyControlsScale()
        {
            if (_controls == null) return;
            double k = 1.0;
            ModuleRect rc;
            if (_layout != null && _layout.TryFind(ModuleKind.Controls, out rc) && rc.H > 1)
                k = rc.H / 30.0;
            if (k < 0.4) k = 0.4;
            if (k > 3.0) k = 3.0;
            if (Math.Abs(k - _controlsScale) < 0.001) return;
            _controlsScale = k;
            LyricsService.Log("controls scale " + k.ToString("0.00"));
            foreach (UIElement u in _controls.Children)
            {
                FrameworkElement fe = u as FrameworkElement;
                if (fe == null) continue;
                if (Math.Abs(k - 1.0) < 0.001) fe.LayoutTransform = null;
                else fe.LayoutTransform = new ScaleTransform(k, k);
            }
            UpdateLayout();
            ApplyControlsPos();
        }

        /// <summary>
        /// Place the transport row horizontally inside the text column: 0% = flush left with the
        /// progress bar, 100% = flush right. The row keeps its natural width; only the left margin
        /// changes, and it is recomputed once the buttons have a real ActualWidth.
        /// </summary>
        public void ApplyControlsPos()
        {
            if (_controls == null) return;
            // The template decides where the transport row sits: the Controls module owns X/Y/W,
            // and the row is centred inside that box. There is no percentage setting any more.
            ModuleRect rc;
            if (_layout != null && _layout.TryFind(ModuleKind.Controls, out rc))
            {
                double hostW = rc.W;
                double btnW2 = (_controls.ActualWidth > 1) ? _controls.ActualWidth : 90.0;
                double freeInBox = hostW - btnW2;
                if (freeInBox < 0) freeInBox = 0;
                _controls.HorizontalAlignment = HorizontalAlignment.Left;
                _controls.Margin = new Thickness(freeInBox / 2.0, 0, 0, 0);
            }
            else
            {
                _controls.HorizontalAlignment = HorizontalAlignment.Left;
                _controls.Margin = new Thickness(0);
            }
            UpdateLayout();
        }

        /// <summary>
        /// Text sits at the left edge of its module box and is cut by the box width. Alignment and
        /// the old indent settings are gone: the template's rectangle is the only thing that decides
        /// where text starts, so nothing is left to re-apply except the neutral values.
        /// </summary>
        /// <summary>Text alignment inside a module box, straight from the template.</summary>
        public TextAlignment ModuleAlignment(ModuleKind kind)
        {
            ModuleConfig mc = Model == null ? null : Model.Find(kind);
            if (mc == null) return TextAlignment.Left;
            switch (mc.Align)
            {
                case ModuleAlign.Center: return TextAlignment.Center;
                case ModuleAlign.Right: return TextAlignment.Right;
                default: return TextAlignment.Left;
            }
        }

        /// <summary>Horizontal placement of the block itself, so a centred line centres in the box.</summary>
        static HorizontalAlignment HostAlign(TextAlignment ta)
        {
            if (ta == TextAlignment.Center) return HorizontalAlignment.Center;
            if (ta == TextAlignment.Right) return HorizontalAlignment.Right;
            return HorizontalAlignment.Left;
        }

        public void ApplyAlign()
        {
            if (_title == null || _lyric == null || _barRow == null) return;
            var taTitle = ModuleAlignment(ModuleKind.Title);
            _title.TextAlignment = taTitle;
            _title.HorizontalAlignment = HostAlign(taTitle);
            _title.Margin = new Thickness(0);
            var taLyric = ModuleAlignment(ModuleKind.Lyrics);
            _lyric.TextAlignment = taLyric;
            _lyric.HorizontalAlignment = HostAlign(taLyric);
            _lyric.Margin = new Thickness(0);
            if (_lyricActive != null)
            {
                _lyricActive.TextAlignment = taLyric;
                _lyricActive.HorizontalAlignment = HostAlign(taLyric);
                _lyricActive.Margin = new Thickness(0);
            }
            if (_artist != null)
            {
                var taArtist = ModuleAlignment(ModuleKind.Artist);
                _artist.TextAlignment = taArtist;
                _artist.HorizontalAlignment = HostAlign(taArtist);
            }
            _barRow.Margin = new Thickness(0);
            UpdateLayout();
        }

        /// <summary>
        /// Re-apply every appearance setting to live elements: font sizes and colours, progress bar
        /// thickness/colours, artwork size, text margins/alignment, control placement. Called once
        /// after the UI is built and again whenever the settings panel changes something.
        /// </summary>
        public void ApplyLook()
        {
            // Colour edits change no geometry, so nothing used to push them through ApplyBars().
            // Repaint first, before the "not built yet" guard, or an idle card swallows the change.
            if (_layout != null) ApplyBars(_layout);
            if (_title == null) return;
            double ts = _baseTitleSize * _cfg.TitleScale;
            double asz = _baseArtistSize * _cfg.ArtistScale;
            double ls = _baseLyricSize * _cfg.LyricScale;
            _title.FontSize = ts;
            _runTitle.FontSize = ts;
            _runArtist.FontSize = asz;
            _lyric.FontSize = ls;
            if (_cfg.LyricMulti)
            {
                _lyric.LineHeight = LyricWindow.RowHeight(ls, _cfg.LyricLineGap, _cfg.LyricActiveScale);
                _lyric.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            }
            else
            {
                _lyric.LineHeight = double.NaN;
                _lyric.LineStackingStrategy = LineStackingStrategy.MaxHeight;
            }
            // Weight is a look choice like size: applied here so the sliders and presets both land.
            _runTitle.FontWeight = WeightOf(_cfg.TitleWeight);
            _runArtist.FontWeight = WeightOf(_cfg.ArtistWeight);
            if (_artist != null) _artist.FontWeight = WeightOf(_cfg.ArtistWeight);
            _lyric.FontWeight = WeightOf(_cfg.LyricWeight);
            // Family is a look choice too. Keep the runs and the blocks in step so the inline
            // artist does not inherit the title face while the standalone one uses its own.
            _title.FontFamily = FontFor(_cfg.TitleFont);
            _runTitle.FontFamily = _title.FontFamily;
            _runArtist.FontFamily = FontFor(_cfg.ArtistFont);
            if (_artist != null) _artist.FontFamily = _runArtist.FontFamily;
            _lyric.FontFamily = FontFor(_cfg.LyricFont);
            _lyric.TextTrimming = _cfg.LyricScroll && !_cfg.LyricMulti ? TextTrimming.None : TextTrimming.CharacterEllipsis;
            // alignment + breathing room are layout, they do not follow from FontSize,
            // so re-apply them here (forgetting this is what made the indent slider dead)
            ApplyAlign();
            ApplyControlsPos();
            // the cover's shape is a look choice too: applying it here is what lets a preset change
            // circle <-> square, instead of only the next BuildUi noticing the new value
            ApplyArtShape();

            _runTitle.Foreground = TextBrush(_cfg.AdaptTitle, _cfg.TitleLight, _cfg.TitleDark, _cfg.TitleColor, White(0.97).Color,
                _cfg.TitleGradient, _cfg.TitleGradientColor, _cfg.TitleGradientAngle);
            // The artist lives in one of two places: a run on the title line while the two share a
            // row, or its own TextBlock once it carries coordinates. Painting only the run is why the
            // colour picker did nothing with "same line" switched off.
            Brush artistBrush = TextBrush(_cfg.AdaptArtist, _cfg.ArtistLight, _cfg.ArtistDark, _cfg.ArtistColor, White(0.62).Color,
                _cfg.ArtistGradient, _cfg.ArtistGradientColor, _cfg.ArtistGradientAngle);
            _runArtist.Foreground = artistBrush;
            if (_artist != null) _artist.Foreground = artistBrush;
            Brush lyricBrush = TextBrush(_cfg.AdaptLyric, _cfg.LyricLight, _cfg.LyricDark, _cfg.LyricColor, White(0.95).Color,
                _cfg.LyricGradient, _cfg.LyricGradientColor, _cfg.LyricGradientAngle);
            _lyric.Foreground = lyricBrush;
            if (_lyricActive != null)
            {
                _lyricActive.Foreground = lyricBrush;
                _lyricActive.FontFamily = _lyric.FontFamily;
                _lyricActive.FontWeight = _lyric.FontWeight;
                double activeSz = ls * (_cfg.LyricActiveScale < 1.0 ? 1.0 : (_cfg.LyricActiveScale > 2.0 ? 2.0 : _cfg.LyricActiveScale));
                _lyricActive.FontSize = activeSz;
                _lyricActive.LineHeight = LyricWindow.RowHeight(ls, _cfg.LyricLineGap, _cfg.LyricActiveScale);
                _lyricActive.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            }
            RefreshLyricText();

            double thick = _cfg.BarThickness;
            _barTrack.Height = thick;
            _barFill.Height = thick;
            double barRadius = ProgressBar.Radius(_cfg.ProgressBarStyle, thick, _cfg.ProgressBarRadius);
            _barTrack.CornerRadius = new CornerRadius(barRadius);
            _barFill.CornerRadius = new CornerRadius(barRadius);
            _barTrack.Background = BarTrackBrush();
            _barFill.Background = BarFillBrush();
            _barFill.Effect = ProgressBar.Glow(_cfg.ProgressBarStyle, _barFill.Background);

            if (_buttons != null)
            {
                foreach (Btn b in _buttons)
                {
                    // Recolour must not reset the transport glyph to its factory kind: the play
                    // button's kind is "play", but while music is playing it shows "pause", and
                    // wiping it here made the card fall back to a triangle after every colour or
                    // backdrop pass.
                    FillGlyph(b.Glyph, b == _btnPlay && _playingShown ? "pause" : b.Kind);
                    b.Glow.Background = GlyphTint(31);
                    b.Ring.BorderBrush = GlyphTint(140);
                }
            }

            // The template owns the cover size. ArtSize is only the fallback used when the Cover
            // module is auto-sized, so a size set in the template and a size dragged in the board
            // stay the same number (they used to disagree: layout said W, the disc drew ArtSize).
            double artSide = _cfg.ArtSize;
            ModuleRect coverRc;
            if (_layout != null && _layout.TryFind(ModuleKind.Cover, out coverRc) && coverRc.W > 1)
                artSide = Math.Min(coverRc.W, coverRc.H > 1 ? coverRc.H : coverRc.W);
            _artHost.Width = artSide;
            _artHost.Height = artSide;
            _artHost.InvalidateVisual();
            if (_coverSpectrum != null)
            {
                _coverSpectrum.Resize(artSide);
                _coverSpectrum.Configure(_cfg.RadialOn, _cfg.RadialFollowSpin && IsRoundArt, _cfg.RadialInside, _cfg.RadialLength,
                    _cfg.RadialThickness, _cfg.RadialGap, _cfg.RadialGain, _cfg.RadialMinLength, _cfg.RadialBandsMode,
                    !IsRoundArt, _cfg.RadialEdgeStyle, _cfg.RadialDualSymmetry, _cfg.RadialReverse, ResolveRadialColour());
            }

            // Card size belongs to the template now (LayoutEngine), applied by Render/ApplyCardSize.
            // This used to recompute the width here from the old column formula and then nudge Left
            // by the difference, "to keep the right edge glued" -- with the template driving the size
            // that difference was pure noise, so every look change slid the card left by a pixel or two.

            Render();
            try { UpdateLayout(); } catch { }
            if (!double.IsNaN(Left)) ClampToScreen();
            if (LookChanged != null) LookChanged();
        }

        void BuildUi()
        {
            _card = new Border
            {
                Width = CardW,
                Height = double.NaN,   // grows with the content / cover size
                CornerRadius = new CornerRadius(Math.Max(0, Math.Min(40, _cfg.BgRadius))),
                Padding = new Thickness(0),   // coordinates are absolute: no inset anywhere
                Background = new SolidColorBrush(Color.FromArgb(238, 18, 18, 21)),
                // The hairline is drawn by ApplyBackdrop when BgBorder is on. At scale 0.75
                // the 1 px stroke is sub-pixel and its coverage crawls while reactors rotate
                // the card; BorderThickness still stays 1 so the content inset never moves.
                BorderBrush = null,
                BorderThickness = new Thickness(1)
            };

            _shadowHost = new Border
            {
                // Gutter around the card inside its own window. Reactor offsets/rotation/scale
                // can push modules past the card box; the window reserves 2*_pad so they are not
                // clipped. The gutter is not hit-testable (null background) so it never eats a
                // desktop click.
                Padding = new Thickness(_pad),
                Background = null,
                Child = _card,
                LayoutTransform = new ScaleTransform(_cfg.Scale, _cfg.Scale)
            };
            _bassShift = new TranslateTransform(0, 0);
            _reactorCardRotate = new RotateTransform(0);
            // No drop shadow on the card itself: the only shadow in this window is the
            // cover halo (ApplyBackdrop decides whether it is on).
            Content = _shadowHost;

            // The card is one canvas with a host per module. Hosts keep the exact alignment
            // behaviour of the old stack (right-aligned text, margins, clipping) but their
            // rectangles now come from LayoutEngine instead of stack order.
            var root = new Canvas { ClipToBounds = false };
            _root = root;
            _canvas = root;
            // The outline is a sibling overlay: BorderThickness is a layout property, so a
            // thicker stroke drawn by the card itself would inset the content. The overlay
            // fills the same box, so the stroke grows inward and nothing ever moves.
            _outline = new Border
            {
                IsHitTestVisible = false,
                BorderBrush = null,
                BorderThickness = new Thickness(1)
            };
            _card.Child = new Grid { Children = { root, _outline } };

            // --- title + artist on one line: title bold, artist dimmer and smaller ---
            var titleHost = new Grid { ClipToBounds = true };
            _hostTitle = titleHost;
            _reactorTitleShift = new TranslateTransform(0, 0);
            titleHost.RenderTransform = _reactorTitleShift;
            _title = new TextBlock
            {
                FontSize = 15.5,
                Foreground = White(0.97),
                TextTrimming = TextTrimming.None,
                TextWrapping = TextWrapping.NoWrap,
                HorizontalAlignment = HorizontalAlignment.Right,
                TextAlignment = TextAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0)
            };
            _runTitle = new Run("Apple Music") { FontSize = 15.5, FontWeight = FontWeights.SemiBold, Foreground = White(0.97) };
            // The artist rides on the title line with a smaller face. Baseline alignment leaves its
            // bottom edge floating above the title's; sitting both on the line's bottom reads as one
            // block of text, which is what "same line" is supposed to look like.
            _runArtist = new Run("") { FontSize = 11.5, Foreground = White(0.62), BaselineAlignment = BaselineAlignment.TextBottom };
            _title.Inlines.Add(_runTitle);
            _title.Inlines.Add(_runArtist);
            titleHost.Children.Add(_title);
            root.Children.Add(titleHost);

            // --- artist as its own draggable module (hidden while it rides on the title line) ---
            var artistHost = new Grid { ClipToBounds = true, Visibility = Visibility.Collapsed };
            _hostArtist = artistHost;
            _artist = new TextBlock
            {
                FontSize = 11.5,
                Foreground = White(0.62),
                TextTrimming = TextTrimming.CharacterEllipsis,
                TextWrapping = TextWrapping.NoWrap,
                HorizontalAlignment = HorizontalAlignment.Left,
                TextAlignment = TextAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
                Text = ""
            };
            // Parent the TextBlock itself. Wrapping it in a Grid looked harmless, but the wrapper was
            // measured by the canvas while the block was measured by the Grid, and the artist ended up
            // laid out with real coordinates yet never painted.
            root.Children.Add(_artist);
            _hostArtist = _artist;
            _reactorArtistShift = new TranslateTransform(0, 0);
            _artist.RenderTransform = _reactorArtistShift;

            // --- lyrics ---
            var lyricHost = new Grid { ClipToBounds = true };
            // A Canvas measures its child with infinite width. A TextBlock inside a plain Grid
            // gets measured at the box width, so it formats only the visible part and the tail
            // simply does not exist even when the transform moves it into view.
            var lyricCanvas = new Canvas { ClipToBounds = false };
            _lyricCanvas = lyricCanvas;
            _hostLyric = lyricHost;
            _lyric = new TextBlock
            {
                FontSize = 15,
                Foreground = White(0.95),
                TextTrimming = TextTrimming.CharacterEllipsis,
                TextWrapping = TextWrapping.NoWrap,
                Margin = new Thickness(0),
                HorizontalAlignment = HorizontalAlignment.Right,
                TextAlignment = TextAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
                Text = "",
                RenderTransformOrigin = new Point(0.5, 0.5)
            };
            // Two shifts: the hop animation owns _lyricShift, the reactor owns _reactorLyricShift.
            // Keeping them apart means a bass kick and a "new line" slide can happen together.
            _lyricShift = new TranslateTransform(0, 0);
            _lyricPan = new TranslateTransform(0, 0);
            _reactorLyricShift = new TranslateTransform(0, 0);
            var lyricGroup = new TransformGroup();
            lyricGroup.Children.Add(_reactorLyricShift);
            lyricGroup.Children.Add(_lyricShift);
            lyricGroup.Children.Add(_lyricPan);
            _lyric.RenderTransform = lyricGroup;
            lyricCanvas.Children.Add(_lyric);
            lyricHost.Children.Add(lyricCanvas);

            // The active row of the multi-line view gets its own TextBlock on a Canvas, so a
            // long line can pan horizontally without moving the surrounding rows.
            _lyricActiveCanvas = new Canvas { ClipToBounds = true, IsHitTestVisible = false };
            _lyricActive = new TextBlock
            {
                FontSize = 15,
                Foreground = White(0.95),
                TextTrimming = TextTrimming.None,
                TextWrapping = TextWrapping.NoWrap,
                Margin = new Thickness(0),
                HorizontalAlignment = HorizontalAlignment.Left,
                TextAlignment = TextAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                Visibility = Visibility.Collapsed,
                Text = ""
            };
            _lyricActivePan = new TranslateTransform(0, 0);
            var activeGroup = new TransformGroup();
            activeGroup.Children.Add(_reactorLyricShift);
            activeGroup.Children.Add(_lyricShift);
            activeGroup.Children.Add(_lyricActivePan);
            _lyricActive.RenderTransform = activeGroup;
            _lyricActiveCanvas.Children.Add(_lyricActive);
            lyricHost.Children.Add(_lyricActiveCanvas);
            root.Children.Add(lyricHost);

            // --- progress ---
            var barGrid = new Grid();
            _barTrack = new Border
            {
                Height = 3,
                CornerRadius = new CornerRadius(1.5),
                Background = White(0.16),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Center
            };
            _barFill = new Border
            {
                Height = 3,
                Width = 0,
                CornerRadius = new CornerRadius(1.5),
                Background = White(0.92),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center
            };
            _barRow = barGrid;
            barGrid.Children.Add(_barTrack);
            barGrid.Children.Add(_barFill);
            barGrid.MouseLeftButtonDown += OnBarClick;
            _reactorBarShift = new TranslateTransform(0, 0);
            _reactorBarScale = new ScaleTransform(1, 1);
            _reactorBarRotate = new RotateTransform(0);
            var barGroup = new TransformGroup();
            barGroup.Children.Add(_reactorBarShift);
            barGroup.Children.Add(_reactorBarScale);
            barGroup.Children.Add(_reactorBarRotate);
            barGrid.RenderTransformOrigin = new Point(0.5, 0.5);
            barGrid.RenderTransform = barGroup;
            root.Children.Add(barGrid);

            // --- transport controls: their own row, right aligned ---
            var bottom = new Grid();

            _controls = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Opacity = ControlsIdle, HorizontalAlignment = HorizontalAlignment.Right };
            _btnPlay = MakeButton("play", delegate { CommandPlayPause(); }, 0);
            _controls.Children.Add(MakeButton("prev", delegate { _smtc.Prev(); }, -1).Root);
            _controls.Children.Add(_btnPlay.Root);
            _controls.Children.Add(MakeButton("next", delegate { _smtc.Next(); }, 1).Root);

            bottom.Children.Add(_controls);
            bottom.SizeChanged += delegate { ApplyControlsPos(); };
            _content = bottom;
            _reactorControlsShift = new TranslateTransform(0, 0);
            bottom.RenderTransform = _reactorControlsShift;
            root.Children.Add(bottom);

            // --- level bars (optional module) ---
            _barsHost = new Canvas { Visibility = Visibility.Collapsed, IsHitTestVisible = false };
            _reactorBarsShift = new TranslateTransform(0, 0);
            _reactorBarsScale = new ScaleTransform(1, 1);
            _reactorBarsRotate = new RotateTransform(0);
            var barsGroup = new TransformGroup();
            barsGroup.Children.Add(_reactorBarsShift);
            barsGroup.Children.Add(_reactorBarsScale);
            barsGroup.Children.Add(_reactorBarsRotate);
            _barsHost.RenderTransformOrigin = new Point(0.5, 0.5);
            _barsHost.RenderTransform = barsGroup;
            root.Children.Add(_barsHost);

            // --- cover ---
            var artGrid = new Grid
            {
                Width = 96,
                Height = 96,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                RenderTransformOrigin = new Point(0.5, 0.5)
            };
            _artHost = artGrid;
            _coverSpectrum = new CoverSpectrum();
            artGrid.Children.Add(_coverSpectrum.Host);
            _artScale = new ScaleTransform(1, 1);
            _reactorCoverShift = new TranslateTransform(0, 0);
            _reactorCoverScale = new ScaleTransform(1, 1);
            _reactorCoverRotate = new RotateTransform(0);
            TransformGroup artGroup = new TransformGroup();
            artGroup.Children.Add(_reactorCoverShift);
            artGroup.Children.Add(_reactorCoverRotate);
            artGroup.Children.Add(_reactorCoverScale);
            artGroup.Children.Add(_artScale);
            artGrid.RenderTransform = artGroup;
            _artEllipse = new Ellipse { Fill = new SolidColorBrush(Color.FromArgb(255, 42, 42, 48)) };
            // the cover itself turns, the ring around it stays put
            _artRotate = new RotateTransform(0);
            _artEllipse.RenderTransformOrigin = new Point(0.5, 0.5);
            _artEllipse.RenderTransform = _artRotate;
            artGrid.Children.Add(_artEllipse);
            // The swap layer: a new cover is drawn here at opacity 0 and fades in. If the bitmap is
            // not yet uploaded when it is assigned, the frame shows the old cover underneath
            // instead of an empty disc -- which is what the post-load flash was.
            _artTop = new Ellipse { Fill = null, Opacity = 0.0, IsHitTestVisible = false };
            _artTop.RenderTransformOrigin = new Point(0.5, 0.5);
            _artTop.RenderTransform = _artRotate;
            artGrid.Children.Add(_artTop);
            artGrid.Children.Add(new Ellipse { Stroke = White(0.13), StrokeThickness = 1, Name = "ring" });
            // Same layout slot as the disc, so switching shape never moves or resizes the cover.
            // Hit-testable on purpose: the disc catches the press and the card drags with it, so the
            // square has to do the same or pressing the sleeve does nothing.
            _artSquare = new Rectangle { HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch, Fill = null, Visibility = Visibility.Collapsed, IsHitTestVisible = true };
            artGrid.Children.Add(_artSquare);
            _artSquareRing = new Rectangle { Stroke = White(0.13), StrokeThickness = 1, Visibility = Visibility.Collapsed, IsHitTestVisible = true, Fill = Brushes.Transparent };
            artGrid.Children.Add(_artSquareRing);
            root.Children.Add(artGrid);
            ApplyArtShape();

            // Every module now has a transform channel; the matrix only writes to these.
            _reactorTargets = new ReactorTargets(
                _bassShift, _reactorCardRotate, _card,
                _reactorCoverShift, _reactorCoverScale, _reactorCoverRotate, _artHost,
                _reactorLyricShift, _hostLyric,
                _reactorBarShift, _reactorBarScale, _reactorBarRotate, _barRow,
                _reactorTitleShift, _hostTitle,
                _reactorArtistShift, _hostArtist,
                _reactorControlsShift, _content,
                _reactorBarsShift, _reactorBarsScale, _reactorBarsRotate, _barsHost);

            // --- interactions ---
            _card.MouseLeftButtonDown += OnCardMouseDown;
            _card.MouseMove += OnCardMouseMove;
            _card.MouseLeftButtonUp += OnCardMouseUp;
            _card.MouseWheel += OnWheel;
            _card.MouseRightButtonUp += OnRightClick;
            _card.MouseEnter += delegate
            {
                Animate(_controls, 1.0, 120);
                if (_artScale != null) AnimScale(_artScale, 1.03, 220);
            };
            _card.MouseLeave += delegate
            {
                Animate(_controls, ControlsIdle, 220);
                if (_artScale != null) AnimScale(_artScale, 1.0, 260);
            };
            Render();
            _card.ContextMenu = BuildMenu();
            ApplyBackdrop();
        }

        // Clear background mode: nothing but text + cover on the desktop.
        // the cover sits right next to the text column, so its halo is tighter and pushed
        // down-right: a centred blur would bleed left and clip the last characters
        /// <summary>Optional halo behind text, for light wallpapers. Off by default.</summary>
        static DropShadowEffect TextHalo()
        {
            return new DropShadowEffect
            {
                Color = Colors.Black,
                BlurRadius = 11,
                ShadowDepth = 0,
                Opacity = 0.85
            };
        }

        static DropShadowEffect ArtHalo()
        {
            return new DropShadowEffect
            {
                Color = Colors.Black,
                BlurRadius = 7,
                ShadowDepth = 4,
                Direction = 45,
                Opacity = 0.55
            };
        }

        /// <summary>
        /// Paint the card in one of two modes: transparent (no panel, text and artwork carry their
        /// own shadows) or shaded (panel with a gradient derived from the artwork's average colour).
        /// Only brushes change here - sizes and paddings stay identical so switching never reflows.
        /// </summary>
        /// <summary>Re-applies background + effects after a look change (settings panel).</summary>
        public void ApplyBackdropNow()
        {
            ApplyBackdrop();
        }

        /// <summary>
        /// The panel brush. Three sources (config BgSource):
        /// <list type="bullet">
        /// <item>"art" (default) - the cover's average colour blending into the far end, exactly
        /// the gradient the card has always drawn; BgFollow scales how much of the cover colour
        /// survives (0 = BgColor only).</item>
        /// <item>"solid" - BgColor alone.</item>
        /// <item>"gradient" - BgColor to BgGradColor at BgGradAngle.</item>
        /// </list>
        /// BgOpacity replaces the old hard-coded alpha 238, so the defaults reproduce the
        /// previous brushes byte for byte.
        /// </summary>
        Brush BgBrush()
        {
            double a = Math.Max(0.0, Math.Min(1.0, _cfg.BgOpacity));
            byte alpha = (byte)Math.Round(255 * a);
            Color baseC = HexOr(_cfg.BgColor, Color.FromRgb(18, 18, 21));
            Color endC = HexOr(_cfg.BgGradColor, Color.FromRgb(12, 12, 15));
            string src = _cfg.BgSource ?? "art";

            if (src == "solid")
                return new SolidColorBrush(Color.FromArgb(alpha, baseC.R, baseC.G, baseC.B));

            Color from = baseC, to = endC;
            if (src != "gradient")
            {
                double f = Math.Max(0.0, Math.Min(1.0, _cfg.BgFollow));
                if (!_hasArtBg || f <= 0.001)
                    return new SolidColorBrush(Color.FromArgb(alpha, baseC.R, baseC.G, baseC.B));
                Color art = Color.FromRgb(_artBg.R, _artBg.G, _artBg.B);
                from = Mix(baseC, art, f);
                to = Mix(baseC, endC, f);
            }

            return new LinearGradientBrush(
                Color.FromArgb(alpha, from.R, from.G, from.B),
                Color.FromArgb(alpha, to.R, to.G, to.B),
                _cfg.BgGradAngle);
        }

        static Color HexOr(string hex, Color fallback)
        {
            Color? c = TryHex(hex);
            return c.HasValue ? Color.FromRgb(c.Value.R, c.Value.G, c.Value.B) : fallback;
        }

        static Color Mix(Color a, Color b, double t)
        {
            return Color.FromRgb(
                (byte)Math.Round(a.R + (b.R - a.R) * t),
                (byte)Math.Round(a.G + (b.G - a.G) * t),
                (byte)Math.Round(a.B + (b.B - a.B) * t));
        }

        void ApplyBackdrop()
        {
            if (_cfg.ClearBg)
            {
                // null brushes => empty areas are not hit-testable, so desktop clicks pass through
                Background = null;
                _card.Background = null;
                // keep BorderThickness at 1 here: it is a layout property, dropping it to 0
                // would shift the inner content (and the card height) when the option is toggled
                _card.BorderBrush = null;
                if (_outline != null) _outline.BorderBrush = null;
                _shadowHost.Effect = null;
                // halo goes on the static host, not on _artEllipse: the ellipse carries the
                // spin transform, so an effect there would rotate the shadow with the cover
                _artEllipse.Effect = null;
                _artHost.Effect = null;   // the glow is gone: it bled over the neighbouring text

                // Only the cover keeps a shadow by default (see ArtHalo). TextShadow is the
                // opt-in exception for light wallpapers, where white text without it vanishes.
                var th = _cfg.TextShadow ? TextHalo() : null;
                _title.Effect = th;
                _lyric.Effect = th;
                _controls.Effect = th;
                _barTrack.Background = BarTrackBrush();
            }
            else
            {
                Background = null;
                _card.BorderBrush = null;   // the stroke lives on _outline (see BuildUi)
                if (_outline != null)
                {
                    double r = Math.Max(0, Math.Min(40, _cfg.BgRadius));
                    _outline.CornerRadius = new CornerRadius(r);
                    _outline.BorderThickness = new Thickness(_cfg.BgBorder ? Math.Max(1.0, Math.Min(4.0, _cfg.BgBorderWidth)) : 0);
                    _outline.BorderBrush = _cfg.BgBorder ? White(0.10) : null;
                }
                _shadowHost.Effect = null;
                _artEllipse.Effect = null;
                _artHost.Effect = null;   // the glow is gone: it bled over the neighbouring text
                _card.Background = BgBrush();
                _card.CornerRadius = new CornerRadius(Math.Max(0, Math.Min(40, _cfg.BgRadius)));

                _title.Effect = null;
                _lyric.Effect = null;

                _controls.Effect = null;
                _barTrack.Background = BarTrackBrush();
            }
        }

        /// <summary>
        /// Gaussian blur baked into the cover bitmap, not an effect on the ellipse: an element-level
        /// BlurEffect softens the disc's own edge, and the ring around it then frames a faded blob.
        /// Blurring the pixels keeps the sleeve's silhouette (and the ring) exactly as it was.
        /// The image is tiled 3x3 while blurring so the rim does not fade into transparency.
        /// </summary>
        static BitmapSource BlurImage(BitmapSource src, double radius)
        {
            int w = src.PixelWidth, h = src.PixelHeight;
            int m = (int)Math.Ceiling(radius * 3.0);
            var dv = new DrawingVisual();
            dv.Effect = new BlurEffect { Radius = radius, KernelType = KernelType.Gaussian, RenderingBias = RenderingBias.Quality };
            using (DrawingContext dc = dv.RenderOpen())
            {
                for (int y = -1; y <= 1; y++)
                    for (int x = -1; x <= 1; x++)
                        dc.DrawImage(src, new Rect(m + x * w, m + y * h, w, h));
            }
            var rtb = new RenderTargetBitmap(w + m * 2, h + m * 2, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(dv);
            var crop = new CroppedBitmap(rtb, new Int32Rect(m, m, w, h));
            crop.Freeze();
            return crop;
        }

        // ---------------- media buttons ----------------

        /// <summary>Transport-button colour: user-picked, otherwise the built-in white.</summary>
        Brush GlyphBrush()
        {
            return new SolidColorBrush(GlyphColor());
        }

        // One key, one colour: the transport row no longer borrows the lyric colour, because that
        // made 歌词颜色 silently repaint the buttons (a user-reported bug). Old configs keep
        // their look — Config.PinFollowedColours() freezes the borrowed value once at load.
        Color GlyphColor()
        {
            Color c;
            if (_cfg.AdaptBtn && ParseHex(_bgBright ? _cfg.ControlsLight : _cfg.ControlsDark, out c)) return c;
            Color? h = TryHex(_cfg.ControlsColor);
            if (h.HasValue) return h.Value;
            return Colors.White;
        }

        Brush GlyphTint(byte alpha)
        {
            Color b = GlyphColor();
            return new SolidColorBrush(Color.FromArgb(alpha, b.R, b.G, b.B));
        }

        // Icons are hand-drawn vector shapes (rounded bars + round-joined triangles) so they
        // stay crisp at any DPI and never depend on an icon font being installed.
        Shape GlyphBar(double x, double y, double w, double h)
        {
            var r = new Rectangle
            {
                Width = w,
                Height = h,
                RadiusX = Math.Min(w, h) / 2.4,
                RadiusY = Math.Min(w, h) / 2.4,
                Fill = GlyphBrush(),
                IsHitTestVisible = false
            };
            Canvas.SetLeft(r, x);
            Canvas.SetTop(r, y);
            return r;
        }

        Shape GlyphTri(string data)
        {
            var p = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse(data),
                Fill = GlyphBrush(),
                Stroke = GlyphBrush(),
                StrokeThickness = 1.5,
                StrokeLineJoin = PenLineJoin.Round,
                IsHitTestVisible = false
            };
            return p;
        }

        void FillGlyph(Canvas c, string kind)
        {
            c.Children.Clear();
            if (kind == "pause")
            {
                c.Children.Add(GlyphBar(2.9, 2.5, 3.4, 10.9));
                c.Children.Add(GlyphBar(9.6, 2.5, 3.4, 10.9));
            }
            else if (kind == "play")
            {
                c.Children.Add(GlyphTri("M 3.4,2.2 L 12.9,7.95 L 3.4,13.7 Z"));
            }
            else if (kind == "prev")
            {
                c.Children.Add(GlyphBar(1.2, 2.5, 2.5, 10.9));
                c.Children.Add(GlyphTri("M 13.0,2.4 L 13.0,13.5 L 5.3,7.95 Z"));
            }
            else
            {
                c.Children.Add(GlyphBar(12.3, 2.5, 2.5, 10.9));
                c.Children.Add(GlyphTri("M 3.0,2.4 L 3.0,13.5 L 10.7,7.95 Z"));
            }
        }

        sealed class Btn
        {
            public Grid Root;
            public Border Glow;
            public Border Ring;
            public string Kind;
            public Canvas Glyph;
            public ScaleTransform IconScale;
            public TranslateTransform IconShift;
        }

        Btn MakeButton(string kind, Action act, int nudge)
        {
            var b = new Btn();
            var root = new Grid
            {
                Width = 30,
                Height = 30,
                Background = Brushes.Transparent,
                Cursor = Cursors.Hand,
                Margin = new Thickness(0, 0, 2, 0)
            };
            b.Root = root;
            b.Kind = kind;

            b.Glow = new Border { CornerRadius = new CornerRadius(15), Background = GlyphTint(31), Opacity = 0.0 };
            root.Children.Add(b.Glow);

            b.Ring = new Border
            {
                CornerRadius = new CornerRadius(15),
                BorderBrush = GlyphTint(140),
                BorderThickness = new Thickness(1),
                Opacity = 0.0,
                RenderTransform = new ScaleTransform(0.6, 0.6),
                RenderTransformOrigin = new Point(0.5, 0.5),
                IsHitTestVisible = false
            };
            root.Children.Add(b.Ring);

            var host = new Grid { RenderTransformOrigin = new Point(0.5, 0.5) };
            b.IconScale = new ScaleTransform(1, 1);
            b.IconShift = new TranslateTransform(0, 0);
            var tg = new TransformGroup();
            tg.Children.Add(b.IconScale);
            tg.Children.Add(b.IconShift);
            host.RenderTransform = tg;

            b.Glyph = new Canvas
            {
                Width = 16,
                Height = 16,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 1, 0, 0)
            };
            FillGlyph(b.Glyph, kind);
            host.Children.Add(b.Glyph);
            root.Children.Add(host);

            root.MouseEnter += delegate
            {
                AnimOpacity(b.Glow, 1.0, 130);
                AnimScale(b.IconScale, 1.12, 160);
            };
            root.MouseLeave += delegate
            {
                AnimOpacity(b.Glow, 0.0, 220);
                AnimScale(b.IconScale, 1.0, 200);
            };
            root.MouseLeftButtonDown += delegate (object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                AnimScale(b.IconScale, 0.86, 70);
                Ripple(b.Ring);
                if (nudge != 0) Nudge(b.IconShift, nudge * 2.5);
                act();
            };
            root.MouseLeftButtonUp += delegate (object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                AnimScale(b.IconScale, root.IsMouseOver ? 1.12 : 1.0, 210);
            };

            _buttons.Add(b);
            return b;
        }

        /// <summary>
        /// Sends play/pause and shows the result straight away. Several clients (NetEase) need a
        /// moment before their SMTC state catches up, and the 200 ms poll would otherwise flip the
        /// icon back to the stale value - which read as "the button does nothing".
        /// </summary>
        void CommandPlayPause()
        {
            _playCmdWant = !_playingShown;
            _playCmdAt = DateTime.Now;
            _playCmdActive = true;
            SetPlayIcon(_playCmdWant, true);
            _smtc.PlayPause();
        }

        void SetPlayIcon(bool playing, bool animate)
        {
            if (_btnPlay == null) return;
            _playingShown = playing;
            FillGlyph(_btnPlay.Glyph, playing ? "pause" : "play");
            if (animate) PopIn(_btnPlay.IconScale);
        }

        void PopIn(ScaleTransform st)
        {
            var a = new DoubleAnimation(0.84, 1.0, TimeSpan.FromMilliseconds(190));
            a.EasingFunction = new BackEase { Amplitude = 0.7, EasingMode = EasingMode.EaseOut };
            st.BeginAnimation(ScaleTransform.ScaleXProperty, a);
            st.BeginAnimation(ScaleTransform.ScaleYProperty, a);
        }

        void AnimScale(ScaleTransform st, double to, int ms)
        {
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            var ax = new DoubleAnimation(to, TimeSpan.FromMilliseconds(ms));
            var ay = new DoubleAnimation(to, TimeSpan.FromMilliseconds(ms));
            ax.EasingFunction = ease;
            ay.EasingFunction = ease;
            st.BeginAnimation(ScaleTransform.ScaleXProperty, ax);
            st.BeginAnimation(ScaleTransform.ScaleYProperty, ay);
        }

        void FadeIn(UIElement el, int ms)
        {
            el.Opacity = 1.0;
            var a = new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(ms));
            a.EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut };
            el.BeginAnimation(UIElement.OpacityProperty, a);
        }

        void FadeInTo(UIElement el, double to, int ms)
        {
            el.Opacity = to;
            var a = new DoubleAnimation(0.0, to, TimeSpan.FromMilliseconds(ms));
            a.EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut };
            el.BeginAnimation(UIElement.OpacityProperty, a);
        }

        void AnimOpacity(UIElement el, double to, int ms)
        {
            var a = new DoubleAnimation(to, TimeSpan.FromMilliseconds(ms));
            a.EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut };
            el.BeginAnimation(UIElement.OpacityProperty, a);
        }

        void Ripple(Border ring)
        {
            var st = (ScaleTransform)ring.RenderTransform;
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            var sx = new DoubleAnimation(0.6, 1.5, TimeSpan.FromMilliseconds(430));
            var sy = new DoubleAnimation(0.6, 1.5, TimeSpan.FromMilliseconds(430));
            var op = new DoubleAnimation(0.5, 0.0, TimeSpan.FromMilliseconds(430));
            sx.EasingFunction = ease;
            sy.EasingFunction = ease;
            op.EasingFunction = ease;
            st.BeginAnimation(ScaleTransform.ScaleXProperty, sx);
            st.BeginAnimation(ScaleTransform.ScaleYProperty, sy);
            ring.BeginAnimation(UIElement.OpacityProperty, op);
        }

        void Nudge(TranslateTransform tr, double to)
        {
            var a = new DoubleAnimationUsingKeyFrames();
            a.Duration = TimeSpan.FromMilliseconds(280);
            a.KeyFrames.Add(new LinearDoubleKeyFrame(to, KeyTime.FromPercent(0.32)));
            a.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromPercent(1.0)));
            tr.BeginAnimation(TranslateTransform.XProperty, a);
        }

        // ---------------- window plumbing ----------------

        void OnSourceInitialized(object sender, EventArgs e)
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            int ex = Native.GetWindowLong(hwnd, Native.GWL_EXSTYLE);
            ex |= Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE;
            if (_cfg.ClickThroughMode != "off") { ex |= Native.WS_EX_TRANSPARENT; _ctTransparent = true; }
            Native.SetWindowLong(hwnd, Native.GWL_EXSTYLE, ex);
            _hwnd = hwnd;
            Native.BringToTop(_hwnd);
            // "transport" mode needs the initial hot test; "full"/"off" are already settled above.
            ApplyClickThrough();
        }

        void OnLoaded(object sender, EventArgs e)
        {
            if (OpenSettingsOnStart)
            {
                OpenSettingsOnStart = false;
                Dispatcher.BeginInvoke(new Action(delegate { OpenSettings(); }));
            }
            Opacity = _cfg.Opacity;
            PlaceInitial();
            AttachDisplayHook();
            double dpx = 1.0;
            try
            {
                var src = PresentationSource.FromVisual(this);
                if (src != null && src.CompositionTarget != null) dpx = src.CompositionTarget.TransformToDevice.M11;
            }
            catch { }
            LyricsService.Log("loaded wa=" + WorkArea() + " dpi=" + dpx.ToString("0.00", CultureInfo.InvariantCulture) +
                              " left=" + Left.ToString("0.0", CultureInfo.InvariantCulture) +
                              " top=" + Top.ToString("0.0", CultureInfo.InvariantCulture) +
                              " scale=" + _cfg.Scale.ToString("0.00", CultureInfo.InvariantCulture));
            Dispatcher.BeginInvoke(new Action(delegate
            {
                LyricsService.Log("measured w=" + ActualWidth.ToString("0.0", CultureInfo.InvariantCulture) +
                                  " h=" + ActualHeight.ToString("0.0", CultureInfo.InvariantCulture));
                ApplyControlsPos();
                ClampToScreen();
                {   // sizing probe: who is narrower, the window or its content?
                    FrameworkElement host = _artHost;
                    LyricsService.Log("size-probe win=" + Width.ToString("0.0", CultureInfo.InvariantCulture)
                        + " act=" + ActualWidth.ToString("0.0", CultureInfo.InvariantCulture)
                        + " card=" + _card.ActualWidth.ToString("0.0", CultureInfo.InvariantCulture)
                        + " content=" + _content.ActualWidth.ToString("0.0", CultureInfo.InvariantCulture)
                        + " art=" + (host == null ? -1 : host.ActualWidth).ToString("0.0", CultureInfo.InvariantCulture)
                        + " artLeft=" + (host == null ? -1 : Canvas.GetLeft(host)).ToString("0.0", CultureInfo.InvariantCulture)
                        + " scale=" + _cfg.Scale.ToString("0.00", CultureInfo.InvariantCulture)
                        + " hostScale=" + ((ScaleTransform)_shadowHost.LayoutTransform).ScaleX.ToString("0.00", CultureInfo.InvariantCulture)
                        + " artPt=" + host.TranslatePoint(new Point(0, 0), this).ToString()
                        + " hostW=" + _shadowHost.ActualWidth.ToString("0.0", CultureInfo.InvariantCulture)
                        + " shape=" + (_cfg.ArtShape ?? "?")
                        + " ell=" + (_artEllipse == null ? "-" : _artEllipse.Visibility + ( _artEllipse.Fill == null ? "/null" : "/fill"))
                        + " sq=" + (_artSquare == null ? "-" : _artSquare.Visibility + (_artSquare.Fill == null ? "/null" : "/fill"))
                        + " artHostOp=" + (_artHost == null ? -1 : _artHost.Opacity).ToString("0.00", CultureInfo.InvariantCulture)
                        + " cardW=" + _card.ActualWidth.ToString("0.0", CultureInfo.InvariantCulture));
                }
                LyricsService.Log("layout title=" + _title.ActualHeight.ToString("0.0", CultureInfo.InvariantCulture) +
                                  " lyric=" + _lyric.ActualHeight.ToString("0.0", CultureInfo.InvariantCulture) +
                                  " bottom=" + _controls.ActualHeight.ToString("0.0", CultureInfo.InvariantCulture) +
                                  " art=" + _artEllipse.ActualHeight.ToString("0.0", CultureInfo.InvariantCulture) +
                                  " barW=" + _barTrack.ActualWidth.ToString("0.0", CultureInfo.InvariantCulture) +
                                  " colW=" + _content.ActualWidth.ToString("0.0", CultureInfo.InvariantCulture) +
                                  " edgeT=" + EdgeX(_title).ToString("0.0", CultureInfo.InvariantCulture) +
                                  " edgeL=" + EdgeX(_lyric).ToString("0.0", CultureInfo.InvariantCulture) +
                                  " edgeB=" + EdgeX(_barTrack).ToString("0.0", CultureInfo.InvariantCulture) +
                                  " edgeC=" + EdgeX(_controls).ToString("0.0", CultureInfo.InvariantCulture) +
                                  " edgeTL=" + EdgeX0(_title).ToString("0.0", CultureInfo.InvariantCulture) +

                                  " leftT=" + EdgeX0(_title).ToString("0.0", CultureInfo.InvariantCulture) +
                                  " leftL=" + EdgeX0(_lyric).ToString("0.0", CultureInfo.InvariantCulture) +
                                  " leftC=" + EdgeX0(_controls).ToString("0.0", CultureInfo.InvariantCulture) +
                                  " btnW=" + _controls.ActualWidth.ToString("0.0", CultureInfo.InvariantCulture) +
                                  " leftB=" + EdgeX0(_barTrack).ToString("0.0", CultureInfo.InvariantCulture));
                LyricsService.Log("bar track y=" + EdgeY(_barTrack).ToString("0.0", CultureInfo.InvariantCulture) +
                                  " h=" + (_barTrack.ActualHeight * DpiScale()).ToString("0.0", CultureInfo.InvariantCulture) +
                                  " | fill y=" + EdgeY(_barFill).ToString("0.0", CultureInfo.InvariantCulture) +
                                  " h=" + (_barFill.ActualHeight * DpiScale()).ToString("0.0", CultureInfo.InvariantCulture) +
                                  " w=" + _barFill.ActualWidth.ToString("0.0", CultureInfo.InvariantCulture));
            }), DispatcherPriority.Loaded);
        }

        EventHandler _displayHook;

        void ScheduleClamp()
        {
            Dispatcher.BeginInvoke(new Action(delegate
            {
                ClampToScreen();
                RememberPosition();
                _cfg.SaveDebounced();
            }), DispatcherPriority.Loaded);
        }

        void AttachDisplayHook()
        {
            if (_displayHook != null) return;
            _displayHook = delegate { ScheduleClamp(); };
            try { Microsoft.Win32.SystemEvents.DisplaySettingsChanged += _displayHook; } catch { }
        }

        void DetachDisplayHook()
        {
            if (_displayHook == null) return;
            try { Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= _displayHook; } catch { }
            _displayHook = null;
        }

        Rect WorkArea()
        {
            // Use the monitor the card is on, not the primary work area: on a secondary
            // screen SystemParameters.WorkArea would clamp and snap the card back to the
            // primary display. GetMonitorInfo returns device pixels; convert with the
            // window's current DPI scale so the result stays in WPF DIPs.
            try
            {
                IntPtr hwnd = new WindowInteropHelper(this).Handle;
                if (hwnd != IntPtr.Zero)
                {
                    IntPtr mon = Native.MonitorFromWindow(hwnd, Native.MONITOR_DEFAULTTONEAREST);
                    Native.MONITORINFO mi = new Native.MONITORINFO();
                    mi.cbSize = Marshal.SizeOf(typeof(Native.MONITORINFO));
                    if (Native.GetMonitorInfo(mon, ref mi))
                    {
                        double sc = DpiScale();
                        if (sc <= 0) sc = 1.0;
                        return new Rect(mi.rcWork.Left / sc, mi.rcWork.Top / sc,
                                        (mi.rcWork.Right - mi.rcWork.Left) / sc,
                                        (mi.rcWork.Bottom - mi.rcWork.Top) / sc);
                    }
                }
            }
            catch { }
            return SystemParameters.WorkArea;
        }

        double ActualW()
        {
            double w = ActualWidth;
            if (w < 1) w = (CardWidthNow() + _pad * 2) * _cfg.Scale;
            return w;
        }

        double ActualH()
        {
            double h = ActualHeight;
            if (h < 1) h = (CardH + _pad * 2) * _cfg.Scale;
            return h;
        }

        void PlaceInitial()
        {
            Rect wa = WorkArea();
            double w = (CardWidthNow() + _pad * 2) * _cfg.Scale;
            double h = (CardH + _pad * 2) * _cfg.Scale;

            double pad = _pad * _cfg.Scale;
            bool ok = !double.IsNaN(_cfg.Left) && !double.IsNaN(_cfg.Top)
                      && _cfg.Left > wa.Left - 40 && _cfg.Left < wa.Right - 80
                      && _cfg.Top > wa.Top - 40 && _cfg.Top < wa.Bottom - 60;
            if (ok)
            {
                // cfg.Left/Top are card coordinates; the window has a ShadowPad gutter around it
                Left = _cfg.Left - _pad * _cfg.Scale;
                Top = _cfg.Top - _pad * _cfg.Scale;
                ClampToScreen();
            }
            else
            {
                // Right edge of the visible card, not the transparent gutter.
                Left = wa.Right - 12 - (w - pad * 2) - pad;
                Top = wa.Top + 12 - pad;
            }
        }

        void ClampToScreen()
        {
            Rect wa = WorkArea();
            double w = ActualW();
            double h = ActualH();
            // Clamp the card, not the window: the transparent gutter may hang off-screen so the
            // card can still be dragged to the very edge.
            double pad = _pad * _cfg.Scale;
            double cw = w - pad * 2, ch = h - pad * 2;
            if (Left + pad + cw > wa.Right) Left = wa.Right - cw - pad - 1;
            if (Top + pad + ch > wa.Bottom) Top = wa.Bottom - ch - pad - 1;
            if (Left + pad < wa.Left) Left = wa.Left - pad;
            if (Top + pad < wa.Top) Top = wa.Top - pad;
        }

        // ---------------- interaction ----------------

        void OnCardMouseDown(object s, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Left) return;
            if (e.ClickCount == 2)
            {
                CommandPlayPause();
                e.Handled = true;
                return;
            }
            if (_cfg.ClickThroughMode != "off") return;
            // the progress row handles its own press (seek); dragging from there used to be
            // impossible because the bar swallowed the event - keep that rule, now via the rect
            if (HitModule(e.GetPosition(_canvas), ModuleKind.Progress, 4.0)) return;
            Native.POINT cur;
            if (!Native.GetCursorPos(out cur)) return;
            double sc0 = DpiScale();
            if (sc0 <= 0) sc0 = 1.0;
            _dragging = true;
            _dragCur = new Point(cur.X / sc0, cur.Y / sc0);
            _dragLeft = Left;
            _dragTop = Top;
            _suspendSize = true;
            _card.CaptureMouse();
            e.Handled = true;
        }

        void OnCardMouseMove(object s, MouseEventArgs e)
        {
            if (!_dragging) return;
            if (e.LeftButton != MouseButtonState.Pressed)
            {
                EndCardDrag();
                return;
            }
            Native.POINT cur;
            if (!Native.GetCursorPos(out cur)) return;
            double sc = DpiScale();
            if (sc <= 0) sc = 1.0;
            Left = _dragLeft + cur.X / sc - _dragCur.X;
            Top = _dragTop + cur.Y / sc - _dragCur.Y;
        }

        void OnCardMouseUp(object s, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Left) return;
            if (!_dragging) return;
            EndCardDrag();
            e.Handled = true;
        }

        void EndCardDrag()
        {
            _dragging = false;
            _suspendSize = false;
            _card.ReleaseMouseCapture();
            CommitCardSize();
            SnapToScreenEdge();
            RememberPosition();
            LyricsService.Log("drag left=" + Left.ToString("0.#") + " top=" + Top.ToString("0.#"));
        }

        // The 128 DIP gutter means the window top sits ~93 px above the card at 125%. DragMove
        // can only follow the cursor, and the cursor cannot leave the screen, so grabbing the
        // card near its title bar leaves the card stuck ~90 px below the top edge. Snap the card
        // (not the window) when the release happens on a screen edge; the gutter is allowed to
        // hang outside, which is exactly what ClampToScreen already permits.
        void SnapToScreenEdge()
        {
            Native.POINT cur;
            if (!Native.GetCursorPos(out cur)) return;
            double s = DpiScale();
            if (s <= 0) s = 1.0;
            double cx = cur.X / s, cy = cur.Y / s;
            Rect wa = WorkArea();
            double pad = _pad * _cfg.Scale;
            double w = ActualW(), h = ActualH();
            double cw = w - pad * 2, ch = h - pad * 2;
            const double edge = 6.0;
            bool snapped = false;
            if (cy <= wa.Top + edge) { Top = wa.Top - pad; snapped = true; }
            else if (cy >= wa.Bottom - edge) { Top = wa.Bottom - ch - pad - 1; snapped = true; }
            if (cx <= wa.Left + edge) { Left = wa.Left - pad; snapped = true; }
            else if (cx >= wa.Right - edge) { Left = wa.Right - cw - pad - 1; snapped = true; }
            if (snapped) LyricsService.Log("edge snap left=" + Left.ToString("0.#") + " top=" + Top.ToString("0.#"));
        }

        void OnRightClick(object s, MouseButtonEventArgs e)
        {
            e.Handled = true;
            if (_card.ContextMenu != null)
            {
                _card.ContextMenu.PlacementTarget = _card;
                _card.ContextMenu.IsOpen = true;
            }
        }

        // Touchpads deliver many small deltas per gesture, mice deliver 120 per notch. Counting
        // whole notches keeps one flick from changing the scale (or volume) thirty times.
        double _wheelPend;

        void OnWheel(object s, MouseWheelEventArgs e)
        {
            e.Handled = true;
            _wheelPend += e.Delta;
            int notches = 0;
            while (_wheelPend >= 120.0) { notches++; _wheelPend -= 120.0; }
            while (_wheelPend <= -120.0) { notches--; _wheelPend += 120.0; }
            ApplyWheel(notches);
        }

        /// <summary>
        /// One notch = 0.06 of card scale, or 2 % of the system volume, or nothing at all --
        /// whichever the user picked on the home page. Split from the event handler so the
        /// --wheel debug flag can drive it without synthesising input.
        /// </summary>
        public void ApplyWheel(int notches)
        {
            if (notches == 0) return;
            string mode = _cfg.WheelAction;
            LyricsService.Log("wheel " + notches + " mode=" + mode);
            if (mode == "off") return;
            if (mode == "volume")
            {
                SystemVolume.Nudge(notches * 0.02);
                return;
            }
            NudgeScale(notches * 0.06);
        }

        /// <summary>
        /// Point-in-module test in card-content units. padY widens a thin row vertically so the
        /// progress bar stays as easy to hit as it was when it owned a border of its own height.
        /// </summary>
        bool HitModule(Point p, ModuleKind kind, double padY)
        {
            LayoutResult lay = _layout;
            if (lay == null) return false;
            ModuleRect r;
            if (!lay.TryFind(kind, out r)) return false;
            return p.X >= r.X && p.X <= r.X + r.W
                && p.Y >= r.Y - padY && p.Y <= r.Y + r.H + padY;
        }

        void OnBarClick(object s, MouseButtonEventArgs e)
        {
            var np = _smtc.Current;
            if (np == null || !np.Has || np.Dur.TotalSeconds < 5) return;
            ModuleRect r;
            if (_layout == null || !_layout.TryFind(ModuleKind.Progress, out r)) return;
            Point p = e.GetPosition(_canvas);
            double frac = (p.X - r.X) / Math.Max(1.0, r.W);
            if (frac < 0) frac = 0;
            if (frac > 1) frac = 1;
            LyricsService.Log("bar seek frac=" + frac.ToString("0.000", CultureInfo.InvariantCulture)
                + " t=" + (frac * np.Dur.TotalSeconds).ToString("0.0", CultureInfo.InvariantCulture)
                + " rect=" + r.X.ToString("0.0", CultureInfo.InvariantCulture) + "," + r.Y.ToString("0.0", CultureInfo.InvariantCulture)
                + " " + r.W.ToString("0.0", CultureInfo.InvariantCulture) + "x" + r.H.ToString("0.0", CultureInfo.InvariantCulture));
            _smtc.Seek(frac * np.Dur.TotalSeconds);
            e.Handled = true;
        }

        // --- hooks used by the settings panel (live preview) ---
        public void ApplyCurrentScale()
        {
            ApplyScale(true);
        }

        public void ApplyCurrentOpacity()
        {
            Opacity = _cfg.Opacity;
        }

        public void SetListenAll(bool on)
        {
            _cfg.ListenAll = on;
            _smtc.ListenAll = on;
            _cfg.Save();
        }

        // Re-runs the cover treatment (saturation / highlight roll-off) on the current cover.
        public void RefreshArt()
        {
            if (_lastArt != null && _lastArt.Length > 0) ApplyArt(_lastArt);
            else ApplyBackdrop();
        }

        SettingsWindow _settings;

        /// <summary>The main page lives in its own window; the card just opens it.</summary>
        public void OpenMainPage()
        {
            try { MainWindow.Open(_cfg, this); }
            catch (Exception ex) { LyricsService.Log("main page failed: " + ex.GetType().Name + ": " + ex.Message); }
        }

        public void OpenSettings()
        {
            // One settings surface only: the appearance page of the main window. The old
            // standalone panel (SettingsWindow) is retired but left compiled so the change
            // can be reverted in a single commit.
            try
            {
                var mw = MainWindow.Open(_cfg, this);
                mw.ShowPage("look");
                LyricsService.Log("settings -> appearance page");
                return;
            }
            catch (Exception ex) { LyricsService.Log("settings page failed: " + ex.Message); }
            if (_settings != null)
            {
                try { _settings.Activate(); _settings.Focus(); } catch { }
                return;
            }
            _settings = new SettingsWindow(_cfg, this);
            _settings.Closed += delegate { _settings = null; Native.BringToTop(_hwnd); };
            _settings.Show();
            Rect wa = WorkArea();
            try
            {
                _settings.Left = wa.Left + (wa.Width - _settings.ActualWidth) / 2;
                _settings.Top = wa.Top + (wa.Height - _settings.ActualHeight) / 2;
            }
            catch { }
            LyricsService.Log("settings at " + _settings.Left + "," + _settings.Top + " size " + _settings.ActualWidth + "x" + _settings.ActualHeight + " dpi " + DpiScale());
        }

        byte[] _holderRef;
        bool _holderVerdict;

        /// <summary>Cached (decoding 30x a second would be silly) test for a player's placeholder tile.
        /// Only players that draw one get tested: on everyone else a bright, flat sleeve is just a
        /// sleeve, and the pixel tests used to eat those (see Players.DrawsPlaceholderArt).</summary>
        bool IsHolderArt(byte[] bytes, string aumid)
        {
            if (!Players.DrawsPlaceholderArt(aumid)) return false;
            if (ReferenceEquals(bytes, _holderRef)) return _holderVerdict;
            string note;
            bool v = CoverArt.LooksLikePlaceholder(bytes, out note);
            LyricsService.Log("art placeholder " + (v ? "yes" : "no") + " (" + note + ")");
            _holderRef = bytes;
            _holderVerdict = v;
            return v;
        }

        public void NudgeScale(double delta)
        {
            _cfg.Scale = Config.Clamp(_cfg.Scale + delta, 0.55, 2.2);
            ApplyScale();
        }

        /// <summary>
        /// Resize the whole card. The scale lives in the shadow host's LayoutTransform, so the
        /// window follows it; easing that transform (120 ms) is what makes a wheel notch glide
        /// instead of snapping. Animating is skipped on startup and while dragging, where a
        /// straight jump is what the user expects.
        /// </summary>
        void ApplyScale(bool animate = true)
        {
            double oldW = (CardWidthNow() + _pad * 2) * ((ScaleTransform)_shadowHost.LayoutTransform).ScaleX;
            var st = (ScaleTransform)_shadowHost.LayoutTransform;
            if (animate && !_suspendSize)
            {
                var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
                var ax = new DoubleAnimation(st.ScaleX, _cfg.Scale, TimeSpan.FromMilliseconds(120)) { EasingFunction = ease };
                var ay = new DoubleAnimation(st.ScaleY, _cfg.Scale, TimeSpan.FromMilliseconds(120)) { EasingFunction = ease };
                st.BeginAnimation(ScaleTransform.ScaleXProperty, ax);
                st.BeginAnimation(ScaleTransform.ScaleYProperty, ay);
            }
            else
            {
                st.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                st.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                st.ScaleX = _cfg.Scale;
                st.ScaleY = _cfg.Scale;
            }
            UpdateLayout();
            double newW = (CardWidthNow() + _pad * 2) * _cfg.Scale;
            if (!double.IsNaN(Left)) Left = Left + (oldW - newW);
            ClampToScreen();
            RememberPosition();
            _cfg.SaveDebounced();
        }

        public void NudgeOpacity(double delta)
        {
            _cfg.Opacity = Config.Clamp(_cfg.Opacity + delta, 0.25, 1.0);
            Opacity = _cfg.Opacity;
            _cfg.SaveDebounced();
        }

        public void NudgeOffset(double delta)
        {
            // Keep the nudge inside a sane band: +/-10s is already far beyond any plausible
            // reporting lag, and it stops a stuck key from walking the value to absurdity.
            _cfg.LyricOffset = Config.Clamp(_cfg.LyricOffset + delta, -10.0, 10.0);
            _cfg.SaveDebounced();
            // A nudge is an explicit instruction, so it has to be visible *now*: the line only
            // changes when the position crosses the next timestamp, and a long line can sit six
            // seconds away -- which made these buttons feel dead. Drop the anti-bounce guard (a
            // nudge may legitimately rewind a line), repaint, and flash the new value.
            LyricsService.Log("nudge " + (delta > 0 ? "+" : "") + delta.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + " offset=" + _cfg.LyricOffset.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture));
            _lineIdx = -1;
            try { UpdateLyric(); } catch { }
            // No text feedback: the card answers with the same little hop it makes when the lyric
            // advances, so the click is felt without printing numbers over the song.
            try
            {
                _lineShownAt = DateTime.Now;
                _lineFaded = false;
                HopLyric();
            }
            catch { }
        }

        /// <summary>Click-through on/off. While it is on the card stops receiving mouse input
        /// altogether (no drag, no clicks, no context menu) and every click lands on the
        /// window below -- the tray menu and the Home page stay available to turn it back off.</summary>
        public void SetClickThrough(bool on) { SetClickThrough(on ? "full" : "off"); }

        /// <summary>"off" | "full" (card ignores the mouse) | "transport" (only the transport row
        /// answers; everything else falls through to the window below).</summary>
        public void SetClickThrough(string mode)
        {
            if (mode != "full" && mode != "transport") mode = "off";
            _cfg.ClickThroughMode = mode;
            _cfg.ClickThrough = mode != "off";
            _cfg.Save();
            ApplyClickThrough();
        }

        bool _ctTransparent;
        bool _ctHot;

        void ApplyClickThrough()
        {
            if (_hwnd == IntPtr.Zero) return;
            string mode = _cfg.ClickThroughMode;
            // A layered window is hit-tested per pixel, so a truly transparent pixel never sees
            // the mouse even with WS_EX_TRANSPARENT cleared. The transport row therefore gets a
            // 1/255 black background while this mode is on: invisible to the eye, solid to the
            // hit test, and it covers the gaps between the three glyphs.
            if (_controls != null)
                _controls.Background = mode == "transport"
                    ? new SolidColorBrush(Color.FromArgb(1, 0, 0, 0))
                    : null;
            if (mode == "full") SetTransparent(true);
            else if (mode == "transport")
            {
                _ctHot = CursorOverTransport();
                SetTransparent(!_ctHot);
                var r = TransportRectOnScreen();
                LyricsService.Log("ct transport rect=" + (int)r.X + "," + (int)r.Y + " " + (int)r.Width + "x" + (int)r.Height);
            }
            else { _ctHot = false; SetTransparent(false); }
            LyricsService.Log("click-through mode=" + mode + " transparent=" + _ctTransparent);
        }

        /// <summary>
        /// Flip WS_EX_TRANSPARENT. The style change alone is cached by the hit-test, so the window
        /// is nudged with SWP_FRAMECHANGED; without it a click can still be eaten for a while.
        /// </summary>
        void SetTransparent(bool on)
        {
            if (_hwnd == IntPtr.Zero || _ctTransparent == on) return;
            int ex = Native.GetWindowLong(_hwnd, Native.GWL_EXSTYLE);
            ex = on ? (ex | Native.WS_EX_TRANSPARENT) : (ex & ~Native.WS_EX_TRANSPARENT);
            Native.SetWindowLong(_hwnd, Native.GWL_EXSTYLE, ex);
            Native.SetWindowPos(_hwnd, IntPtr.Zero, 0, 0, 0, 0,
                Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOZORDER | Native.SWP_FRAMECHANGED);
            _ctTransparent = on;
        }

        /// <summary>True while the mouse sits on the transport row (previous / play / next).
        /// Both corners go through PointToScreen so the answer is in real screen pixels.</summary>
        Rect _ctRect = Rect.Empty;
        double _ctRectW = -1;
        int _ctRectAge = 999;

        /// <summary>
        /// The transport row in screen pixels. PointToScreen is not free, and this is asked 30 times
        /// a second, so the answer is cached and refreshed about three times a second -- the card
        /// cannot move or resize while this mode is on anyway (no drag, no wheel).
        /// </summary>
        Rect TransportRectOnScreen()
        {
            if (_controls == null || _controls.ActualWidth < 1.0) return Rect.Empty;
            bool stale = _ctRect.IsEmpty || _ctRectAge >= 10 || Math.Abs(_ctRectW - _controls.ActualWidth) > 0.5;
            if (stale)
            {
                _ctRectAge = 0;
                _ctRectW = _controls.ActualWidth;
                try
                {
                    Point a = _controls.PointToScreen(new Point(0, 0));
                    Point b = _controls.PointToScreen(new Point(_controls.ActualWidth, _controls.ActualHeight));
                    _ctRect = new Rect(a, b);
                }
                catch { _ctRect = Rect.Empty; }
            }
            else _ctRectAge++;
            return _ctRect;
        }

        bool CursorOverTransport()
        {
            Rect r = TransportRectOnScreen();
            if (r.IsEmpty) return false;
            Native.POINT cur;
            if (!Native.GetCursorPos(out cur)) return false;
            const double pad = 3.0;
            return cur.X >= r.X - pad && cur.X <= r.Right + pad
                && cur.Y >= r.Y - pad && cur.Y <= r.Bottom + pad;
        }

        /// <summary>Cheap per-tick guard for the "transport" mode: one cursor read and a rect test,
        /// and a style flip only when the mouse crosses the row.</summary>
        void UpdateTransportHot()
        {
            if (_cfg.ClickThroughMode != "transport" || _hwnd == IntPtr.Zero) return;
            bool hot = CursorOverTransport();
            if (hot == _ctHot) return;
            _ctHot = hot;
            SetTransparent(!hot);
            LyricsService.Log("click-through transport hot=" + hot);
        }

        public void ToggleClearBg()
        {
            SetClearBg(!_cfg.ClearBg);
        }

        /// <summary>True while the cover is drawn as a disc (the square sleeve never turns).</summary>
        public bool IsRoundArt
        {
            get { return !string.Equals(_cfg.ArtShape, "square", StringComparison.OrdinalIgnoreCase); }
        }

        /// <summary>Circle or square sleeve. Square never turns, so the angle is parked at 0.</summary>
        public void ApplyArtShape()
        {
            bool square = string.Equals(_cfg.ArtShape, "square", StringComparison.OrdinalIgnoreCase);
            if (_artEllipse != null) _artEllipse.Visibility = square ? Visibility.Collapsed : Visibility.Visible;
            if (_artTop != null) _artTop.Visibility = square ? Visibility.Collapsed : Visibility.Visible;
            if (_artSquare != null)
            {
                _artSquare.Visibility = square ? Visibility.Visible : Visibility.Collapsed;
                if (_artSquare.Fill == null && _artBrush != null) _artSquare.Fill = _artBrush;
                if (_artSquare.Fill == null && _artEllipse != null && _artEllipse.Fill != null) _artSquare.Fill = _artEllipse.Fill;
            }
            if (_artSquareRing != null) _artSquareRing.Visibility = square ? Visibility.Visible : Visibility.Collapsed;
            if (square)
            {
                _spinAngle = 0.0;
                if (_artRotate != null) _artRotate.Angle = 0.0;
            }
        }

        public void SetArtShape(string shape)
        {
            _cfg.ArtShape = string.Equals(shape, "square", StringComparison.OrdinalIgnoreCase) ? "square" : "circle";
            _cfg.SaveDebounced();
            ApplyArtShape();
            ApplyLook();
        }

        public void SetArtSpin(bool on)
        {
            _cfg.ArtSpin = on;
            _cfg.SaveDebounced();
            if (!on) SpinStop();
        }

        public void ToggleArtSpin()
        {
            SetArtSpin(!_cfg.ArtSpin);
        }

        public void SetClearBg(bool on)
        {
            _cfg.ClearBg = on;
            ApplyBackdrop();
            _cfg.SaveDebounced();
        }

        /// <summary>
        /// 背景边缘余量: the panel keeps empty space around the content. LayoutEngine bakes the
        /// margin into the card size and pushes the boxes inward; all this method has to do is
        /// move the window back by the same delta, so the *outer* edge grows instead of the text
        /// sliding down-right, and repaint. The caller writes the config.
        /// </summary>
        public void SetBgMargin(double v)
        {
            if (v < 0) v = 0;
            if (v > 40) v = 40;
            _cfg.BgMargin = v;
            Render();   // Render() moves the window by the delta, so only the panel grows
        }

        void RememberPosition()
        {
            if (double.IsNaN(Left) || double.IsNaN(Top)) return;
            _cfg.Left = Left + _pad * _cfg.Scale;
            _cfg.Top = Top + _pad * _cfg.Scale;
        }

        // ---------------- context menu ----------------

        ContextMenu BuildMenu()
        {
            // Deliberately short: the card menu is the quick path (open the main page, fix the
            // lyrics, nudge timing, lock, quit). Everything cosmetic lives in the main page.
            var m = new ContextMenu();
            m.Items.Add(Item(Strings.T("menu.main"), delegate { OpenMainPage(); }));
            m.Items.Add(new Separator());
            m.Items.Add(Item(Strings.T("menu.refetch"), delegate { Refetch(); }));
            m.Items.Add(Item(Strings.T("menu.switchSrc"), delegate
            {
                // one-shot: ask the service to ignore the source that produced the current doc
                LyricsService.SkipSource = (_doc != null) ? _doc.Source : "";
                Refetch();
            }));
            m.Items.Add(Item(Strings.T("menu.pickLyric"), delegate { OpenCandidates(); }));
            m.Items.Add(new Separator());
            m.Items.Add(Item(Strings.T("menu.lyricEarly"), delegate { NudgeOffset(0.1); }));
            m.Items.Add(Item(Strings.T("menu.lyricLate"), delegate { NudgeOffset(-0.1); }));
            m.Items.Add(new Separator());
            // MenuTheme swaps in its own MenuItem template and that template has no submenu popup,
            // so a nested MenuItem can never open (2026-11-29: 交互穿透 was unreachable from the
            // card while the tray and the settings page worked). Keep this group flat: one greyed
            // header row plus three checkable rows, all direct children of the menu.
            var ctHead = new MenuItem { Header = Strings.T("menu.clickthrough"), IsEnabled = false };
            m.Items.Add(ctHead);
            var ctItems = new System.Collections.Generic.List<MenuItem>();
            Action<string, string> addCt = delegate(string mode, string label)
            {
                var mi = new MenuItem { Header = label, IsCheckable = true, IsChecked = _cfg.ClickThroughMode == mode, Tag = mode };
                string m2 = mode;
                mi.Click += delegate { SetClickThrough(m2); foreach (var x in ctItems) x.IsChecked = (x == mi); };
                ctItems.Add(mi);
                m.Items.Add(mi);
            };
            addCt("off", Strings.T("ct.off"));
            addCt("full", Strings.T("ct.full"));
            addCt("transport", Strings.T("ct.transport"));
            m.Items.Add(new Separator());
            m.Items.Add(Item(Strings.T("menu.close"), delegate { Quit(); }));
            m.Items.Add(new Separator());
            var cancelItem = Item(Strings.T("menu.cancel"), null);
            cancelItem.Click += delegate { m.IsOpen = false; };
            m.Items.Add(cancelItem);
            MenuTheme.Apply(m);
            m.Opened += delegate
            {
                // While the menu is open the 1.5s topmost re-check must stand down, otherwise
                // it lifts the card above the menu's own popup window.
                _menuOpen = true;
                // The menu is built once per process (BuildMenu runs at construction and on a
                // language change), so re-sync the tick marks from the live config - otherwise the
                // tick stays where the last click put it even after the tray or the settings page
                // changed the mode (2026-11-29).
                foreach (var x in ctItems) x.IsChecked = string.Equals((string)x.Tag, _cfg.ClickThroughMode, StringComparison.Ordinal);
                // Measure the menu live inside the predicate: at Opened time the popup has not
                // been laid out yet (ActualWidth is the 208px MinWidth), so a rect captured once
                // would mark every click as "outside" and the hook would swallow it - menu items
                // would never fire.
                // This window is WS_EX_NOACTIVATE, so the popup never gets mouse capture and
                // WPF will not close it on an outside click by itself - a low level hook does it.
                // The hook must measure the *popup root*, not the ContextMenu: m.ActualHeight
                // reports 627 while the rendered menu is ~700 tall, which made real item clicks
                // look like outside clicks (they were then swallowed).
                try
                {
                    Native.BeginOutsideClickWatch(
                        delegate(int x, int y)
                        {
                            try
                            {
                                PresentationSource src = PresentationSource.FromVisual(m);
                                FrameworkElement root = (src != null) ? (src.RootVisual as FrameworkElement) : null;
                                if (root == null) return true;
                                Point p = root.PointToScreen(new Point(0, 0));
                                double left = p.X, top = p.Y;
                                double right = p.X + root.ActualWidth, bottom = p.Y + root.ActualHeight;
                                // The custom template draws taller than the popup reports, so grow the
                                // rect by the real item bounds - otherwise lower items read as "outside".
                                foreach (object o in m.Items)
                                {
                                    var fe = o as FrameworkElement;
                                    if (fe == null || !fe.IsVisible || fe.ActualHeight <= 0) continue;
                                    Point b = fe.PointToScreen(new Point(fe.ActualWidth, fe.ActualHeight));
                                    if (b.X > right) right = b.X;
                                    if (b.Y > bottom) bottom = b.Y;
                                }
                                if (right - left < 20 || bottom - top < 20) return true;
                                return x >= left && x <= right && y >= top && y <= bottom;
                            }
                            catch { return true; }
                        },
                        delegate { m.IsOpen = false; });
                }
                catch { }
            };
            // A menu is its own topmost popup; once it closes the card can end up behind the
            // window the user clicked from, so put it back on top right away.
            m.Closed += delegate
            {
                Native.EndOutsideClickWatch();
                _menuOpen = false;
                Native.BringToTop(_hwnd);
            };
            return m;
        }

        static MenuItem Item(string text, Action act)
        {
            var mi = new MenuItem { Header = text };
            if (act != null) mi.Click += delegate { act(); };
            return mi;
        }

        /// <summary>
        /// Show the ranked candidates for the current track and let the user override the pick.
        /// Searching is a network round-trip, so the window opens immediately with a "searching"
        /// line and fills itself from a worker thread.
        /// </summary>
        public void OpenCandidates()
        {
            Snapshot np = _smtc.Current;
            LyricsService.Log("picker requested title=" + (np == null ? "null" : np.Title) + " artist=" + (np == null ? "" : np.Artist));
            if (np == null || string.IsNullOrEmpty(np.Title)) return;
            string t = np.Title;
            string a = np.Artist;
            double d = np.Dur.TotalSeconds;
            string sub = string.IsNullOrEmpty(a) ? t : t + " — " + a;

            CandidateWindow win;
            try
            {
                win = new CandidateWindow(Strings.T("menu.pickLyric"), sub);
            }
            catch (Exception ex)
            {
                LyricsService.Log("picker ctor fail " + ex.GetType().Name + ": " + ex.Message);
                return;
            }
            win.Pick = delegate(LyricChoice ch)
            {
                var doc = _lyr.Fetch(ch, t, a, d);
                if (doc == null || doc.Lines == null || doc.Lines.Count < 3) return;
                _doc = doc;
                _lineIdx = -1;
                _lineText = "";
                _lineShownIdx = -1;
                UpdateLyric();
                LyricsService.Log("lyric picker chose " + ch.Source + " " + doc.Matched);
            };
            try
            {
                win.Show();
                win.Activate();
                LyricsService.Log("picker shown");
            }
            catch (Exception ex)
            {
                LyricsService.Log("picker show fail " + ex.GetType().Name + ": " + ex.Message);
                return;
            }

            var worker = new System.Threading.Thread(delegate()
            {
                List<LyricChoice> list = null;
                try { list = _lyr.Candidates(t, a, d); }
                catch (Exception ex) { LyricsService.Log("cand fail " + ex.GetType().Name); }
                Dispatcher.BeginInvoke(new Action(delegate { win.SetCandidates(list); }));
            });
            worker.IsBackground = true;
            worker.Start();
        }

        public void UserToggle()
        {
            _suppressed = !_suppressed;
            if (_suppressed)
            {
                HideAnimated();
            }
            else
            {
                var np = _smtc.Current;
                if (np != null && np.Has) ShowAnimated();
            }
        }

        public void Quit()
        {
            RememberPosition();
            _cfg.FlushSave();   // a debounced save may still be waiting; write it before shutdown
            // Fade the card out first, then shut down: a window that vanishes instantly reads
            // as a crash, not as "quit".
            var seq = ++_visSeq;
            LyricsService.Log("quit: fade start");
            AnimateCard(0.0, 0.0, 0.988, 90, null);
            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
            t.Tick += delegate
            {
                t.Stop();
                if (seq != _visSeq) return;
                LyricsService.Log("quit: shutdown");
                Application.Current.Shutdown();
            };
            t.Start();
        }

        // ---------------- entrance / exit motion ----------------
        // Apple-ish: short, no bounce, tiny travel. The card settles into place from its own
        // top-right corner instead of popping in, and leaves with a quicker, quieter fade.

        /// <summary>
        /// Frame-clock driver for the bass shake. Capped at ~60 fps: a 144 Hz panel fires this 144
        /// times a second and the effect cannot use that. The offset stays sub-pixel on purpose --
        /// the card is itself scaled by <c>Scale</c> (0.73 by default), so rounding to whole DIPs
        /// is neither a device pixel nor smooth: it holds the offset for two or three frames and
        /// then jumps, which reads as "stuttering". Text is rasterised at the shifted position while
        /// the spring moves and settles crisp again when it stops.
        /// </summary>
        void OnBassFrame(object sender, EventArgs e)
        {
            if (_reactorTargets == null || _cfg == null) return;

            // Master switch: park every target at its base exactly once and skip the whole
            // engine while it is off. The spectrum thread belongs to the bars/probe too, so it
            // is deliberately not stopped here -- only the matrix work is.
            if (!_cfg.MotionEnabled)
            {
                if (!_motionParked)
                {
                    _motionParked = true;
                    if (_cfg.Reactors != null)
                        for (int i = 0; i < _cfg.Reactors.Count; i++) _cfg.Reactors[i].Reset();
                    _reactorTargets.Apply(null);
                }
                MotionPerf.Frame(0.0);
                return;
            }
            _motionParked = false;

            double now = _bassClock.Elapsed.TotalSeconds;
            double dt = now - _bassLast;
            if (dt < 1.0 / 61.0) { MotionPerf.Frame(0.0); return; }
            _bassLast = now;
            // A stalled frame must not hand the explicit-Euler spring a huge step: at 6 Hz the
            // stiffness is ~1421 and dt above ~1/30 s kicks the card instead of shaking it.
            if (dt > 1.0 / 30.0) dt = 1.0 / 30.0;

            long perfStart = System.Diagnostics.Stopwatch.GetTimestamp();
            ReactorEngine.Step(_cfg.Reactors, dt);
            _reactorTargets.Apply(_cfg.Reactors);
            double perfMs = (System.Diagnostics.Stopwatch.GetTimestamp() - perfStart)
                * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            MotionPerf.Frame(perfMs);

            string log = Environment.GetEnvironmentVariable("AMC_REACTOR_LOG");
            if (log == null) log = Environment.GetEnvironmentVariable("AMC_BASS_LOG");
            string bandLog = Environment.GetEnvironmentVariable("AMC_BAND_LOG");
            if (bandLog == "1" && ((int)(now * 2.0) != (int)((now - dt) * 2.0)) && _cfg.Reactors != null)
            {
                double binHz = AudioSpectrum.BinHz;
                for (int i = 0; i < _cfg.Reactors.Count; i++)
                {
                    Reactor r = _cfg.Reactors[i];
                    LyricsService.Log("band i=" + i
                        + " src=" + r.Source
                        + " lo=" + r.LastLo.ToString("0.##", CultureInfo.InvariantCulture)
                        + " hi=" + r.LastHi.ToString("0.##", CultureInfo.InvariantCulture)
                        + " bin=" + binHz.ToString("0.##", CultureInfo.InvariantCulture)
                        + " rms=" + r.LastRms.ToString("0.00000", CultureInfo.InvariantCulture)
                        + " lvl=" + r.LastLevel.ToString("0.00", CultureInfo.InvariantCulture));
                }
            }

            if (log == "1" && ((int)(now * 10.0) != (int)((now - dt) * 10.0)))
            {
                int rows = _cfg.Reactors == null ? 0 : _cfg.Reactors.Count;
                double first = rows > 0 ? _cfg.Reactors[0].X : 0.0;
                LyricsService.Log("reactor low=" + ReactorEngine.LastLow.ToString("0.00", CultureInfo.InvariantCulture)
                    + " mid=" + ReactorEngine.LastMid.ToString("0.00", CultureInfo.InvariantCulture)
                    + " high=" + ReactorEngine.LastHigh.ToString("0.00", CultureInfo.InvariantCulture)
                    + " rows=" + rows
                    + " x0=" + first.ToString("0.00", CultureInfo.InvariantCulture)
                    + " y=" + _bassShift.Y.ToString("0.00", CultureInfo.InvariantCulture)
                    + " rot=" + _reactorCardRotate.Angle.ToString("0.00", CultureInfo.InvariantCulture));
            }
        }

        void EnsureIntroTransforms()
        {
            if (_inScale != null) return;
            _inScale = new ScaleTransform(1.0, 1.0);
            _inShift = new TranslateTransform(0.0, 0.0);
            // The entrance used to be a RenderTransform, which made WPF stretch the already
            // rasterised card: at 0.965-1.0 the glyph edges came out either smeared (Display mode)
            // or stair-stepped (Ideal mode). A LayoutTransform re-lays the card out at every frame,
            // so the text is rasterised at the size it is actually shown at and stays crisp.
            _card.HorizontalAlignment = HorizontalAlignment.Right;
            _card.VerticalAlignment = VerticalAlignment.Top;
            _card.LayoutTransform = _inScale;
            if (_bassShift == null) _bassShift = new TranslateTransform(0.0, 0.0);
            TransformGroup introGroup = new TransformGroup();
            introGroup.Children.Add(_bassShift);
            // Card rotation carries the whole card (background included) so the matrix target
            // named "card" does not secretly rotate only the text. Pivot is the card centre.
            introGroup.Children.Add(_reactorCardRotate);
            introGroup.Children.Add(_inShift);
            _card.RenderTransform = introGroup;
            if (!_bassHooked)
            {
                _bassHooked = true;
                CompositionTarget.Rendering += OnBassFrame;
                _bassClock.Start();
            }
            _card.RenderTransformOrigin = new Point(0.5, 0.5);

            // The entrance scales _card through a RenderTransform, and WPF rasterises the card
            // once and then stretches that bitmap: while the scale is fractional the glyph edges
            // smear and alias. Display-mode glyphs are snapped to the pixel grid (they survive the
            // stretch far better than the default fractional ones) and HighQuality resampling keeps
            // the 220 ms entrance from turning into stair-steps. Grayscale is explicit because a
            // layered window cannot do ClearType anyway.
            // Ideal (the WPF default) stays the default here: with the LayoutTransform the glyphs are
            // rasterised at their real size, so there is no stretch to compensate for and punctuation
            // spacing stays exact. AMC_TEXT_MODE=display opts into pixel-snapped glyphs for A/B tests.
            string tm = Environment.GetEnvironmentVariable("AMC_TEXT_MODE");
            if (string.Equals(tm, "display", StringComparison.OrdinalIgnoreCase))
                TextOptions.SetTextFormattingMode(_card, TextFormattingMode.Display);
            TextOptions.SetTextRenderingMode(_card, TextRenderingMode.Grayscale);
            RenderOptions.SetBitmapScalingMode(_card, BitmapScalingMode.HighQuality);
        }

        /// <summary>Debug hook: freeze the intro scale so the stretched state can be screenshotted.</summary>
        static double ForcedIntroScale()
        {
            string s = Environment.GetEnvironmentVariable("AMC_SCALE_TEST");
            if (string.IsNullOrEmpty(s)) return 0.0;
            double v;
            if (double.TryParse(s, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out v) && v > 0.1 && v < 2.0) return v;
            return 0.0;
        }

        void ClearIntroAnimations()
        {
            if (_inScale == null) return;
            _shadowHost.BeginAnimation(UIElement.OpacityProperty, null);
            _inScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            _inScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            _inShift.BeginAnimation(TranslateTransform.YProperty, null);
        }

        void AnimateCard(double toOpacity, double toShiftY, double toScale, int ms, EventHandler done)
        {
            EnsureIntroTransforms();
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

            // EaseOut in both directions: the fade has to leave at once. EaseIn (the old
            // choice for closing) held the card at full opacity for the first half, which is
            // exactly the "slow version" feel.
            var fo = new DoubleAnimation(_shadowHost.Opacity, toOpacity, TimeSpan.FromMilliseconds(ms));
            fo.EasingFunction = ease;
            _shadowHost.BeginAnimation(UIElement.OpacityProperty, fo);

            var fy = new DoubleAnimation(_inShift.Y, toShiftY, TimeSpan.FromMilliseconds(ms));
            fy.EasingFunction = ease;
            _inShift.BeginAnimation(TranslateTransform.YProperty, fy);

            var fs = new DoubleAnimation(_inScale.ScaleX, toScale, TimeSpan.FromMilliseconds(ms));
            fs.EasingFunction = ease;
            if (done != null) fs.Completed += done;
            _inScale.BeginAnimation(ScaleTransform.ScaleXProperty, fs);
            _inScale.BeginAnimation(ScaleTransform.ScaleYProperty, fs.Clone());
        }

        public void ShowAnimated()
        {
            EnsureIntroTransforms();
            _hiding = false;
            ++_visSeq;
            if (!IsVisible)
            {
                ClearIntroAnimations();
                _shadowHost.Opacity = 0.0;
                _inScale.ScaleX = 0.965;
                _inScale.ScaleY = 0.965;
                _inShift.Y = 8.0;
                Show();
                Native.BringToTop(_hwnd);
            }
            double forced = ForcedIntroScale();
            if (forced > 0.0)
            {
                ClearIntroAnimations();
                _shadowHost.Opacity = 1.0;
                _inScale.ScaleX = forced;
                _inScale.ScaleY = forced;
                _inShift.Y = 0.0;
                return;
            }
            AnimateCard(1.0, 0.0, 1.0, 220, null);
        }

        public void HideAnimated()
        {
            if (!IsVisible) return;
            if (_hiding) return;   // already fading out; a second call would restart the tail
            _hiding = true;
            // Freeze whatever the entrance left on screen into the base values first: clearing
            // an animation snaps back to the base, which would make the card vanish instantly.
            var curOp = _shadowHost.Opacity;
            var curSc = _inScale.ScaleX;
            var curY = _inShift.Y;
            ClearIntroAnimations();
            _shadowHost.Opacity = curOp;
            _inScale.ScaleX = curSc;
            _inScale.ScaleY = curSc;
            _inShift.Y = curY;
            var seq = ++_visSeq;
            // Fast and flat on purpose: no vertical drift, only a hair of shrink, done well
            // inside 100 ms. Closing is a user action and should read as instant.
            AnimateCard(0.0, 0.0, 0.988, 70, delegate
            {
                _hiding = false;
                if (seq == _visSeq) Hide();
            });
        }

        /// <summary>Hard character cap for a module: MaxChars in the template, 0 = no cap.</summary>
        string CapChars(string text, ModuleKind kind)
        {
            if (string.IsNullOrEmpty(text) || Model == null) return text ?? "";
            ModuleConfig mc = Model.Find(kind);
            if (mc == null || mc.MaxChars <= 0 || text.Length <= mc.MaxChars) return text;
            int n = Math.Max(1, mc.MaxChars - 1);
            return text.Substring(0, n).TrimEnd() + "…";
        }

        /// <summary>
        /// The module box IS the text box: a string longer than the box gets an ellipsis at the
        /// box edge. Measured with FormattedText because a width-constrained TextBlock inside a
        /// manually laid out canvas does not trim reliably on its own.
        /// </summary>
        // Fitting is a FormattedText measure plus, when the text is too long, a per-character
        // loop. It used to run twice on every 30 fps tick with the same inputs, which alone was
        // a quarter of a core. Inputs change once per song at most, so memoise the last answer.
        readonly Dictionary<string, string> _fitCache = new Dictionary<string, string>();

        /// <summary>Maps a stored weight number onto a face; unknown values read as regular.</summary>
        static FontWeight WeightOf(int w)
        {
            switch (w)
            {
                case 300: return FontWeights.Light;
                case 500: return FontWeights.Medium;
                case 600: return FontWeights.SemiBold;
                case 700: return FontWeights.Bold;
                default: return FontWeights.Normal;
            }
        }

        string FitToBox(string text, double boxW, double fontSize, FontWeight weight, FontFamily family)
        {
            if (string.IsNullOrEmpty(text)) return "";
            if (boxW <= 2.0 || fontSize <= 0.0) return text;
            string key = fontSize.ToString("F2", CultureInfo.InvariantCulture) + "|"
                       + boxW.ToString("F0", CultureInfo.InvariantCulture) + "|" + weight.ToOpenTypeWeight() + "|"
                       + (family.Source ?? "") + "|" + text;
            string hit;
            if (_fitCache.TryGetValue(key, out hit)) return hit;
            string fitted = FitToBoxSlow(text, boxW, fontSize, weight, family);
            if (_fitCache.Count > 24) _fitCache.Clear();
            _fitCache[key] = fitted;
            return fitted;
        }

        string FitToBoxSlow(string text, double boxW, double fontSize, FontWeight weight, FontFamily family)
        {
            double pw = 1.0;
            try
            {
                var src = PresentationSource.FromVisual(this);
                if (src != null && src.CompositionTarget != null) pw = src.CompositionTarget.TransformToDevice.M11;
            }
            catch { }
            Typeface tf = new Typeface(family, FontStyles.Normal, weight, FontStretches.Normal);
            Func<string, double> w = t => new FormattedText(t, CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight, tf, fontSize, Brushes.White, pw).WidthIncludingTrailingWhitespace;
            if (w(text) <= boxW) return text;
            int cut = text.Length;
            while (cut > 1)
            {
                cut--;
                string cand = text.Substring(0, cut).TrimEnd() + "…";
                if (w(cand) <= boxW) return cand;
            }
            return "…";
        }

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

        /// <summary>Millisecond clock for the frame delta. Stopwatch, not DateTime: the wall
        /// clock only has a 15.6 ms granularity here, which would make dt alternate between 0 and
        /// 15.6 ms and stall the pan.</summary>
        readonly System.Diagnostics.Stopwatch _frameClock = System.Diagnostics.Stopwatch.StartNew();

        double _lastFrame;   // seconds of the previous composition frame
        double _frameAcc;    // frame time not yet spent on a tick

        /// <summary>One composition frame: run the tick 60 times a second. Frames arrive faster
        /// than that on this 179 Hz panel, so the leftover frame time is carried and spent on the
        /// next frame (a plain "skip unless >= 16.7 ms" rule would sync to every third frame and
        /// settle at 50/s). The cap keeps the per-frame work at 60 Hz while a 60 Hz panel still
        /// ticks on every single frame.</summary>
        void OnFrame(object sender, EventArgs e)
        {
            // The settings page picks 30 or 60 as a ceiling, read live. Under that ceiling
            // the card only needs 60 while a long lyric line is scrolling: a layered window
            // pushes a whole bitmap per frame, and measured on this machine 60 fps cost ~27%
            // of a core while 30 fps cost ~18% for a card that looks the same. Everything
            // else (spin, spectrum, reactors) is dt-based and does not care about the cadence.
            double fps = _cfg.FrameCap >= 60 && _panActive ? 60.0 : 30.0;
            double step = 1.0 / fps;
            // One line per change: "the card is at 30 but the scroll looks steppy" is
            // otherwise impossible to confirm or deny from a log. Two lines per long
            // line at most, so it cannot flood the file.
            if (fps != _fpsNow)
            {
                _fpsNow = fps;
                LyricsService.Log("tick fps=" + (int)fps);
            }
            double now = _frameClock.Elapsed.TotalSeconds;
            double frame = now - _lastFrame;
            _lastFrame = now;
            if (frame < 0 || frame > 0.5) frame = step;   // first frame, or resumed after a stall
            _frameAcc += frame;
            if (_frameAcc < step) return;
            _frameAcc -= step;
            if (_frameAcc > step * 2) _frameAcc = 0;      // do not replay a backlog
            double dt = now - _lastBody;
            _lastBody = now;
            if (dt > 0.5) dt = 0.5;
            TickBody(dt);
        }

        /// <summary>Reasons to stay off the desktop: the menu toggled us off, or a fullscreen app owns the screen.</summary>
        bool Hidden() { return _suppressed || _fsHidden; }

        /// <summary>
        /// Once every ~300 ms, ask whether a fullscreen window took over the monitor the card lives on.
        /// Two identical answers in a row before acting, so alt-tabbing does not flicker the card.
        /// </summary>
        void UpdateFullscreenHide()
        {
            if (!HideFullscreen)
            {
                if (_fsHidden)
                {
                    _fsHidden = false;
                    LyricsService.Log("fullscreen hide=off (option disabled)");
                }
                return;
            }
            if (++_fsTick < 18) return;
            _fsTick = 0;
            bool now = FullscreenWatch.IsActiveOnCardMonitor(_hwnd);
            if (now == _fsPending) { if (_fsSame < 3) _fsSame++; }
            else { _fsPending = now; _fsSame = 1; }
            if (_fsSame < 2 || _fsHidden == _fsPending) return;
            _fsHidden = _fsPending;
            LyricsService.Log("fullscreen hide=" + (_fsHidden ? "on" : "off"));
            if (_fsHidden && IsVisible) HideAnimated();
        }

        /// <summary>
        /// Re-samples the pixels just outside the card a few times a second and repaints when the
        /// backdrop crossed from light to dark (or back). Three hertz is plenty: wallpapers and
        /// windows do not flicker that fast, and each sample is a handful of 6 px strips.
        /// </summary>
        void PollBackdrop()
        {
            if (_cfg == null || !_cfg.ClearBg || !_cfg.AnyAdaptive)
            {
                // The card paints its own dark panel, or nobody follows the backdrop: dark is the truth.
                if (_bgBright) { _bgBright = false; ApplyLook(); }
                return;
            }
            if (++_bgTick < 6) return;   // ~10 Hz: a flip lands well inside a blink
            _bgTick = 0;
            try
            {
                // The window now has a wide transparent gutter for reactor overflow. Sampling
                // the window rect would push the 6 px ring 104 DIP farther out than before, so
                // pass the card rect; Backdrop.Ring still lands just outside the card.
                double pad = _pad * _cfg.Scale;
                Point p0 = PointToScreen(new Point(pad, pad));
                Point p1 = PointToScreen(new Point(ActualWidth - pad, ActualHeight - pad));
                int w = (int)(p1.X - p0.X), h = (int)(p1.Y - p0.Y);
                if (w <= 0 || h <= 0) return;
                if (!Backdrop.Poll((int)p0.X, (int)p0.Y, w, h)) return;
                _bgBright = Backdrop.Bright;
                ApplyLook();
                if (_bars != null) Render();
            }
            catch { }
        }

        /// <summary>One lyric/clock step. <paramref name="dt"/> is the seconds since the last
        /// step (already clamped by the caller); it drives the cover spin and the bar envelopes.</summary>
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
                        _runTitle.Text = "Apple Music";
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

            string ttl = string.IsNullOrEmpty(np.Title) ? "Apple Music" : np.Title;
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
            // the rest is here -- same key, forced refetch.
            if (_doc != null && _docKey.Length > 0 && settled)
            {
                bool betterArtist = _docArtistUsed.Length == 0 && artistOut.Length > 0;
                bool betterDur = _docDurUsed <= 0 && durNow > 0;
                if (betterArtist || betterDur)
                {
                    LyricsService.Log("refetch with fuller snapshot artist=" + artistOut + " dur=" + ((int)durNow));
                    _docKey = "";
                }
            }

            if (settled && snapshotReady && key != _docKey && key != _pendingKey)
            {
                LyricsService.Log("fetch start t=" + np.Title + " | a=" + artistOut + " | dur=" + ((int)np.Dur.TotalSeconds));
                _pendingKey = key;
                _doc = null;
                _docKey = "";
                _gateLine = -1;
                _gateOffSong = false;
                _gateLines = 0;
                _gateHeld = 0;
                _gateCaps = 0;
                // Lyrics are fetched on a background thread, which can take a second or
                // two. Keep something in the lyric line meanwhile instead of leaving it blank.
                _lineText = TxtWait;
                ShowWaiting(TxtWait);
                Animate(_lyric, 1.0, 200);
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
            // End of the track, but the player has not published the next title yet. Park on the
            // last frame and stop doing position math: QQ Music keeps the old title for up to a
            // second at the boundary, and every reset to zero here would bounce straight back to
            // "duration" on the next tick -- that was the 30Hz flicker between the last line and
            // "Waiting for music" (log: line idx=35 / idx=-1 alternating every 45ms).
            if (_endHold)
            {
                // Most players reset the reported position to ~0 a moment before they publish the
                // next title, so "position jumped back" alone is not a reason to un-hold: that would
                // flash the first lyric line for half a second at every track change. Only accept it
                // once it has persisted long enough that it cannot be the boundary any more.
                bool moved = target < total - 5.0;
                bool stale = moved && (nowT - _endHoldAt).TotalSeconds > 2.5;
                if (total <= 1 || stale) { _endHold = false; }
                else _pos = total;
            }
            // A player that keeps reporting the same position (NetEase: 0.35 forever, and 0.0 while
            // paused) must never be allowed to yank the bar back - that is what looked like
            // "paused, and the progress restarted".
            bool trustTarget = !np.PosFrozen && !np.PosUntrusted;
            if (_endHold)
            {
                // Latched at the end of the track: nothing to advance, nothing to correct.
            }
            // Snap only for a real discontinuity. This used to be 1.2s, which left a one-second
            // lag to be "slewed" away -- and the slew could run at 3.5x real time, which is what
            // made the lyric sit still and then fly through half a verse.
            else if (_pos < 0 || (trustTarget && Math.Abs(target - _pos) > 0.8))
            {
                _pos = target;
            }
            else
            {
                if (np.Playing) _pos += dt;
                double err = target - _pos;
                // A player whose timestamps proved fake gets no correction at all - the sliver of
                // slew would otherwise drag the bar back to its fake zero over a minute.
                double corr = trustTarget ? err * 0.10 : 0.0;
                if (!trustTarget)
                {
                    // Untrusted player: follow its timeline instead of free-running away from it
                    // (NetEase's own clock can tick slower than wall time, which used to leave the
                    // bar half a minute ahead of the lyrics). Forward only - the position never
                    // decreases, so pausing can not look like a restart.
                    if (np.Playing)
                    {
                        if (target > _pos) _pos = target;
                        // never lead the player's own timeline by more than a hair, or the lyrics
                        // would run a second early on top of the player's own lead
                        else if (_pos - target > 0.35) _pos = target + 0.35;
                    }
                }
                // Correction as a function of elapsed time, not of frames. A per-frame +/-0.04 at
                // 60 Hz added up to 2.4s per second on top of dt -- so a lagging clock caught up by
                // racing the lyrics. Cap the catch-up at 30% faster than real time, and never
                // overshoot the target.
                double slew = dt * 0.30;
                if (corr > slew) corr = slew;
                if (corr < -slew) corr = -slew;
                if (Math.Abs(corr) > Math.Abs(err)) corr = err;
                _pos += corr;
                if (_pos < 0) _pos = 0;
            }
            // Either branch can land us on the end of the track (Snap to the reported duration, or
            // the clock walking past it). Freeze there once, from wherever it happened.
            if (!_endHold && np.Playing && total > 1 && _pos > total - 0.4)
            {
                _pos = total;
                _endHold = true;
                _endHoldAt = nowT;
            }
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

        /// <summary>
        /// Tell the Look-page board when something it shows actually changed. Rendering the whole
        /// preview on every tick would be wasteful; a track change or a new lyric line is enough.
        /// </summary>
        string _pvSig = null;
        void PreviewPing()
        {
            if (LayoutChanged == null) return;
            string sig = (_runTitle != null ? _runTitle.Text : "") + "\u0001"
                       + (_runArtist != null ? _runArtist.Text : "") + "\u0001"
                       + (_lyric != null ? _lyric.Text : "") + "\u0001"
                       + (_playingShown ? "1" : "0") + "\u0001"
                       + ((int)_pos).ToString() + "\u0001"
                       + (_artEllipse != null && _artEllipse.Fill != null ? "a" : "-");
            if (sig == _pvSig) return;
            _pvSig = sig;
            NotifyLayoutChanged();
        }

        static string Fmt(double seconds)
        {
            if (seconds < 0) seconds = 0;
            int s = (int)Math.Floor(seconds);
            int m = s / 60;
            int r = s % 60;
            if (m >= 60) return string.Format("{0}:{1:00}:{2:00}", m / 60, m % 60, r);
            return string.Format("{0}:{1:00}", m, r);
        }

        /// <summary>
        /// Pick the active line for the current position and push it to the lyric TextBlock.
        /// Hysteresis: once a line is showing it stays until the position passes the next line's
        /// timestamp minus 0.35s, so jitter around a boundary cannot flip back and forth.
        /// </summary>
        /// <summary>
        /// True when the next line should wait: it is due, but the 300-3400 Hz level is still in a
        /// gap (nobody singing yet). Releases as soon as the level comes back, or after GateCapMs.
        /// Also turns itself off for the rest of the song when it ends up holding most lines.
        /// </summary>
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

        void UpdateLyric()
        {
            if (_doc == null || _doc.Lines.Count == 0) return;
            // The title changed but the new lyric is still on its way: the document in hand
            // describes the song we just left, and painting its line under the new title is
            // the "previous song's words show for a second" report. Keep the document (a
            // player that bounces back to the same track then needs no second lookup) and
            // show the waiting note until the new one lands.
            if (_docTrackKey.Length > 0 && _docTrackKey != _seenKey)
            {
                if (_lineShownIdx != -1 || _lineText != TxtWait)
                {
                    _lineShownIdx = -1;
                    _lineIdx = -1;
                    _lineText = TxtWait;
                    ShowWaiting(TxtWait);
                    Animate(_lyric, 1.0, 150);
                }
                return;
            }
            // Lead offset: larger = subtitles arrive earlier. A song that starts singing at
            // 0:00 has its first stamp below the lead, so line 0's window falls entirely
            // before 0 s and playback opens on line 1. That is accepted behaviour -- the
            // "keep the first line" clamp was tried, then removed on 2026-12-09.
            double lead = _cfg.LyricOffset;
            double t = _pos + lead;
            var lines = _doc.Lines;
            int idx = -1;
            for (int i = 0; i < lines.Count; i++)
            {
                if (lines[i].Time <= t) idx = i;
                else break;
            }
            // Hysteresis: a small clock correction must not bounce the display back to the
            // previous line, otherwise the lyric flickers between two lines.
            if (_lineIdx >= 0 && _lineIdx < lines.Count && idx < _lineIdx && t > lines[_lineIdx].Time - 0.35)
                idx = _lineIdx;
            // Audio gate: the LRC is often cut on the bar line, so the next line can be due a
            // beat before anyone sings. Waiting for the voice keeps the words and the mouth
            // together; the cap in GateHolds keeps it from ever freezing.
            if (GateHolds(idx)) idx = _lineIdx;
            _lineIdx = idx;
            string text;
            // Before the first line (intros can be a minute long) there is nothing to show yet;
            // a bare note looks like a rendering glitch, so use the same placeholder as
            // while lyrics are loading.
            if (idx < 0) text = TxtWait;
            else text = lines[idx].Text;

            if (idx != _lineShownIdx || text != _lineText)
            {
                LyricsService.Log("line idx=" + idx + " at=" + t.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + " " + text);
                if (AudioVoice.ProbeEnabled)
                {
                    // The measurement the audio-sync idea needs: how the 300-3400 Hz level behaved
                    // around this switch. "pre" covers the 1.2 s before it, "post" the 0.6 s after.
                    string lineAt = (idx >= 0 && idx < lines.Count)
                        ? lines[idx].Time.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture) : "-1";
                    LyricsService.Log("  audio pre at=" + t.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture)
                        + " pos=" + _pos.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture)
                        + " line=" + lineAt + " off=" + _cfg.LyricOffset.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)
                        + " | " + AudioVoice.Window(1.2, 0.06));
                    AudioVoice.SnapshotLater(0.7, 0.6);
                }

                // "card stuck, then a pile of lines scroll past": count the changes per second so
                // the next report arrives with evidence instead of a symptom.
                var nowC = DateTime.Now;
                if ((nowC - _lineChangeAt).TotalSeconds <= 1.0) _lineChangeStreak++;
                else _lineChangeStreak = 1;
                _lineChangeAt = nowC;
                if (_lineChangeStreak == 5)
                    LyricsService.Log("line burst 5 changes within 1s at=" + t.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture));
                _lineText = text;
                _panStartT = t;
                _lineShownIdx = idx;
                _gateLines++;
                _lineShownAt = DateTime.Now;
                _lineFaded = false;
                SetLyricContent(idx, text);
                HopLyric();
            }
            // Word-level karaoke advances without changing the line, so update on every tick.
            UpdateWordHighlight(t);
            PanLyric(t);
            // A line that outstays its welcome (long instrumental, missing next timestamp) dims, so
            // the eye stops treating stale text as current. The owner asked for four more seconds:
            // six felt like the card had gone quiet while he was still reading the line.
            if (!_lineFaded && (DateTime.Now - _lineShownAt).TotalSeconds > 10.0)
            {
                _lineFaded = true;
                Animate(_lyric, 0.55, 900);
            }
        }

        /// <summary>Multi-line mode draws the panned "active row" in its own overlay TextBlock
        /// (so it can scroll on its own). That overlay outlives a line change, so every path
        /// that writes a non-lyric notice must hide it first -- otherwise the previous song's
        /// line keeps hanging above the new text.</summary>
        void HideActiveLyric()
        {
            if (_lyricActive == null) return;
            _lyricActive.Visibility = Visibility.Collapsed;
            _lyricActivePan.X = 0;
            _panActiveKey = null;
        }

        /// <summary>Show a notice (Waiting / Searching / no session / instrumental / no lyrics)
        /// with the multi-line overlay cleared, and drop any inline runs left from a multi-line
        /// render -- setting Text alone does not remove them.</summary>
        void ShowWaiting(string text)
        {
            HideActiveLyric();
            if (_lyric == null) return;
            _lyric.Inlines.Clear();
            _lyric.Text = text;
        }

        void RefreshLyricText()
        {
            if (_lyric == null) return;
            if (!_cfg.LyricMulti) HideActiveLyric();
            if (_cfg.LyricMulti)
            {
                SetLyricContent(_lineIdx, string.IsNullOrEmpty(_lineText) ? TxtWait : _lineText);
                return;
            }
            _lyric.Inlines.Clear();
            string visible = _lineText == null ? "" : _lineText;
            if (_cfg.LyricScroll) visible = visible.TrimEnd();
            else visible = CapChars(visible, ModuleKind.Lyrics);
            _lyric.Text = visible;
            _lyricRendered = _lyric.Text;
            PanLyric(_lastPos);
        }

        /// <summary>Fill the lyric block with one line per row. Each row is a Run so the active
        /// line can be larger and the others can be dimmed/coloured independently; the fixed
        /// LineHeight keeps the active row from nudging its neighbours.</summary>
        void SetLyricContent(int idx, string activeText)
        {
            if (_lyric == null) return;
            _wordModel = null;
            _wordRuns.Clear();
            _wordSung = -1;
            if (!_cfg.LyricMulti || _doc == null)
            {
                HideActiveLyric();
                // 长歌词滚动模式下不逐字上色（作者明确不要卡拉 OK 效果）；
                // TTML 的词级数据仍保留，关掉滚动时可用于逐字显示。
                List<LyricWord> words = _cfg.LyricMulti || _cfg.LyricScroll ? null : WordsFor(idx, activeText);
                _lyric.Inlines.Clear();
                if (words != null)
                {
                    _wordActiveBrush = _lyric.Foreground;
                    _wordInactiveBrush = InactiveBrush(_wordActiveBrush);
                    AddWordRuns(words, _lyric.FontSize);
                    _lyricRendered = _cfg.LyricScroll ? activeText : CapChars(activeText, ModuleKind.Lyrics);
                    return;
                }
                _lyric.Text = _cfg.LyricScroll ? activeText.TrimEnd() : CapChars(activeText, ModuleKind.Lyrics);
                _lyricRendered = _lyric.Text;
                return;
            }
            int rows = LyricWindow.ClampRows(_cfg.LyricRows);
            int activeRow = LyricWindow.ClampActive(_cfg.LyricActiveRow, rows);
            string[] window;
            if (idx < 0)
            {
                window = new string[rows];
                for (int i = 0; i < rows; i++) window[i] = "";
                window[activeRow - 1] = CapChars(activeText, ModuleKind.Lyrics);
            }
            else
            {
                string[] raw = new string[_doc.Lines.Count];
                for (int i = 0; i < _doc.Lines.Count; i++)
                    raw[i] = CapChars(_doc.Lines[i].Text, ModuleKind.Lyrics);
                window = LyricWindow.Window(raw, idx, rows, activeRow);
            }
            _lyricRendered = LyricWindow.Join(window);

            double baseSize = _lyric.FontSize;
            double scale = _cfg.LyricActiveScale < 1.0 ? 1.0 : (_cfg.LyricActiveScale > 2.0 ? 2.0 : _cfg.LyricActiveScale);
            double rowH = LyricWindow.RowHeight(baseSize, _cfg.LyricLineGap, scale);
            _lyric.LineHeight = rowH;
            _lyric.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            _lyric.Inlines.Clear();

            Brush active = _lyric.Foreground;
            bool activePan = _cfg.LyricScroll && idx >= 0;
            List<LyricWord> activeWords = (idx >= 0 && !_cfg.LyricScroll) ? WordsFor(idx, activeText) : null;
            _wordActiveBrush = active;
            _wordInactiveBrush = InactiveBrush(active);
            for (int i = 0; i < rows; i++)
            {
                if (i > 0) _lyric.Inlines.Add(new LineBreak());
                if (i == activeRow - 1 && activeWords != null)
                {
                    AddWordRuns(activeWords, baseSize * scale);
                    continue;
                }
                var run = new Run(i == activeRow - 1 && activePan ? "" : window[i]);
                if (i == activeRow - 1)
                {
                    run.FontSize = baseSize * scale;
                    run.Foreground = active;
                }
                else
                {
                    run.FontSize = baseSize;
                    run.Foreground = _wordInactiveBrush;
                }
                _lyric.Inlines.Add(run);
            }
            if (_lyricActive != null)
            {
                if (activePan)
                {
                    _lyricActive.Visibility = Visibility.Visible;
                    _lyricActive.Text = activeText == null ? "" : activeText.TrimEnd();
                    _lyricActive.FontSize = baseSize * scale;
                    _lyricActive.LineHeight = rowH;
                    _lyricActive.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
                    _lyricActive.Foreground = active;
                    _lyricActive.Height = rowH;
                    Canvas.SetLeft(_lyricActive, 0);
                    Canvas.SetTop(_lyricActive, (activeRow - 1) * rowH);
                    _panActiveKey = null;
                    PanLyric(_lastPos);
                }
                else
                {
                    _lyricActive.Visibility = Visibility.Collapsed;
                    _lyricActivePan.X = 0;
                }
            }
        }

        /// <summary>Words are only usable when the visible (possibly length-capped) text is the
        /// exact join of the spans; otherwise a capped line would highlight the wrong glyphs.</summary>
        List<LyricWord> WordsFor(int idx, string activeText)
        {
            if (_doc == null || idx < 0 || idx >= _doc.Lines.Count) return null;
            LyricLine line = _doc.Lines[idx];
            if (line.Words == null || line.Words.Count < 2) return null;
            if (!string.Equals(CapChars(line.Text, ModuleKind.Lyrics), CapChars(activeText, ModuleKind.Lyrics), StringComparison.Ordinal))
                return null;
            return line.Words;
        }

        Brush InactiveBrush(Brush active)
        {
            Color? custom = TryHex(_cfg.LyricInactiveColor);
            double dim = _cfg.LyricInactiveOpacity < 0.1 ? 0.1 : (_cfg.LyricInactiveOpacity > 1.0 ? 1.0 : _cfg.LyricInactiveOpacity);
            if (custom.HasValue)
            {
                var solid = new SolidColorBrush(custom.Value);
                solid.Opacity = dim;
                return solid;
            }
            Brush copy = active.Clone();
            copy.Opacity = dim;
            return copy;
        }

        void AddWordRuns(List<LyricWord> words, double size)
        {
            _wordModel = words;
            for (int i = 0; i < words.Count; i++)
            {
                var run = new Run(words[i].Text);
                run.FontSize = size;
                run.Foreground = _wordInactiveBrush;
                _wordRuns.Add(run);
                _lyric.Inlines.Add(run);
            }
        }

        /// <summary>Called every tick. Only the sung/unsung boundary is updated, so a line of
        /// Chinese characters does not rebuild brushes every 33 ms.</summary>
        void UpdateWordHighlight(double t)
        {
            if (_wordModel == null || _wordRuns.Count == 0) return;
            int sung = 0;
            while (sung < _wordModel.Count && _wordModel[sung].Start <= t + 0.01) sung++;
            if (sung == _wordSung) return;
            _wordSung = sung;
            for (int i = 0; i < _wordRuns.Count; i++)
                _wordRuns[i].Foreground = i < sung ? _wordActiveBrush : _wordInactiveBrush;
        }

        /// <summary>Long single lines pan left as the line is sung instead of clipping at "…".
        /// The host clips; the block itself is allowed to be wider than the box in both directions.</summary>
        /// <summary>Re-evaluate the current line's width/pan right after a look toggle.</summary>
        public void RefreshLyricGeometry() { PanLyric(_lastPos); }

        /// <summary>Word-level pan progress for TTML lines: 0 at the first sung word, 1 at
        /// the last word's end, interpolated by the word's character span. Returns -1 when
        /// the line has no usable word timing, so the caller falls back to line timestamps.</summary>
        internal static double WordPanProgress(LyricLine line, double t)
        {
            if (line == null || line.Words == null || line.Words.Count < 2) return -1;
            double total = 0;
            foreach (var w in line.Words) if (w != null && w.Text != null) total += w.Text.Length;
            if (total <= 0) return -1;
            double before = 0;
            bool seenTimed = false;
            for (int i = 0; i < line.Words.Count; i++)
            {
                var w = line.Words[i];
                if (w == null || w.Text == null) continue;
                if (w.Start < 0 || double.IsNaN(w.Start)) { before += w.Text.Length; continue; }
                seenTimed = true;
                double a = w.Start;
                double b = w.End > a ? w.End : a + 0.4;
                double next = i + 1 < line.Words.Count && line.Words[i + 1].Start >= a
                    ? line.Words[i + 1].Start : b;
                double p0 = before / total;
                double p1 = (before + w.Text.Length) / total;
                if (t <= a) return seenTimed ? p0 : 0;
                double segEnd = Math.Min(next, b);
                // Reach the tail a hair before the final word ends so the next line cannot
                // replace it before the last glyph has been painted.
                if (i == line.Words.Count - 1) segEnd = b - Math.Min(0.10, Math.Max(0.02, (b - a) * 0.20));
                if (segEnd <= a) segEnd = a + 0.02;
                if (t < segEnd)
                    return p0 + (p1 - p0) * ((t - a) / (segEnd - a));
                before += w.Text.Length;
            }
            return seenTimed ? 1.0 : -1;
        }

        void PanLyric(double t)
        {
            _panActive = false;
            if (_lyric == null || _lyricPan == null) return;
            if (!_cfg.LyricScroll || _doc == null || _lineIdx < 0 || _lineIdx >= _doc.Lines.Count)
            {
                _lyricPan.X = 0;
                _lyricActivePan.X = 0;
                if (_hostLyric != null
                    && (double.IsNaN(_lyric.Width) || Math.Abs(_lyric.Width - _hostLyric.Width) > 0.5))
                    _lyric.Width = _hostLyric.Width;
                return;
            }
            LyricLine line = _doc.Lines[_lineIdx];
            // Use the arranged width, not the requested Width: a stretched host can be wider
            // than the template value, and panning by (text - requestedWidth) would stop with
            // the last glyph near the middle instead of at the box edge.
            double boxW = _hostLyric != null
                ? (_hostLyric.ActualWidth > 2.0 ? _hostLyric.ActualWidth : _hostLyric.Width)
                : 0;
            if (boxW <= 2.0)
            {
                _lyricPan.X = 0;
                return;
            }
            double pw = 1.0;
            try
            {
                var src = PresentationSource.FromVisual(this);
                if (src != null && src.CompositionTarget != null) pw = src.CompositionTarget.TransformToDevice.M11;
            }
            catch { }
            if (_cfg.LyricMulti)
            {
                _lyricPan.X = 0;
                if (double.IsNaN(_lyric.Width) || Math.Abs(_lyric.Width - boxW) > 0.5) _lyric.Width = boxW;
                if (_lyricActive == null || _lyricActive.Visibility != Visibility.Visible) return;
                string at = _lyricActive.Text == null ? "" : _lyricActive.Text.TrimEnd();
                string akey = _lineIdx.ToString(CultureInfo.InvariantCulture) + "|"
                            + _lyricActive.FontSize.ToString("0.###", CultureInfo.InvariantCulture) + "|"
                            + (_lyricActive.FontFamily.Source ?? "") + "|"
                            + boxW.ToString("0.##", CultureInfo.InvariantCulture) + "|" + at;
                if (akey != _panActiveKey)
                {
                    _panActiveKey = akey;
                    _panActiveW = MeasureW(at, _lyricActive.FontSize, WeightOf(_cfg.LyricWeight), pw, _lyricActive.FontFamily);
                }
                double aover = _panActiveW - boxW;
                if (aover <= 0.5)
                {
                    _lyricActivePan.X = 0;
                    if (double.IsNaN(_lyricActive.Width) || Math.Abs(_lyricActive.Width - boxW) > 0.5) _lyricActive.Width = boxW;
                    return;
                }
                double aneed = _panActiveW + 1.0;
                if (double.IsNaN(_lyricActive.Width) || Math.Abs(_lyricActive.Width - aneed) > 0.5)
                    _lyricActive.Width = aneed;
                double ap = WordPanProgress(line, t);
                if (ap < 0)
                {
                    double astart = _panStartT >= 0 ? _panStartT : line.Time;
                    double aend = _lineIdx + 1 < _doc.Lines.Count ? _doc.Lines[_lineIdx + 1].Time : astart + 6.0;
                    if (aend <= astart + 0.2) aend = astart + 6.0;
                    double alead = Math.Min(0.20, (aend - astart) * 0.08);
                    double aden = aend - astart - alead;
                    if (aden < 0.2) aden = 0.2;
                    ap = (t - astart) / aden;
                    if (ap < 0) ap = 0; else if (ap > 1) ap = 1;
                }
                ap = ap * ap * (3.0 - 2.0 * ap);
                _lyricActivePan.X = -aover * ap;
                _panActive = ap < 0.999;
                return;
            }
            // LRC lines often carry trailing spaces; measuring them would park the last visible
            // glyph in the middle while invisible spaces sit at the right edge.
            string panText = line.Text == null ? "" : line.Text.TrimEnd();
            string panKey = _lineIdx.ToString(CultureInfo.InvariantCulture) + "|"
                          + _lyric.FontSize.ToString("0.###", CultureInfo.InvariantCulture) + "|"
                          + (_lyric.FontFamily.Source ?? "") + "|"
                          + boxW.ToString("0.##", CultureInfo.InvariantCulture) + "|" + panText;
            if (panKey != _panKey)
            {
                _panKey = panKey;
                _panTextW = MeasureW(panText, _lyric.FontSize, WeightOf(_cfg.LyricWeight), pw, _lyric.FontFamily);
            }
            double overflow = _panTextW - boxW;
            if (overflow <= 0.5)
            {
                _lyricPan.X = 0;
                if (double.IsNaN(_lyric.Width) || Math.Abs(_lyric.Width - boxW) > 0.5) _lyric.Width = boxW;
                return;
            }
            // A TextBlock that is only as wide as its box clips the rest of the line inside its
            // own layout, so translating it can never reveal the tail. Give it the measured line
            // width; the host still clips the visible window.
            double needW = _panTextW + 1.0;
            if (double.IsNaN(_lyric.Width) || Math.Abs(_lyric.Width - needW) > 0.5)
                _lyric.Width = needW;
            double p = WordPanProgress(line, t);
            if (p < 0)
            {
                double start = _panStartT >= 0 ? _panStartT : line.Time;
                double end = _lineIdx + 1 < _doc.Lines.Count ? _doc.Lines[_lineIdx + 1].Time : start + 6.0;
                if (end <= start + 0.2) end = start + 6.0;
                // Finish slightly before the next line swaps in, so the final position (last glyph
                // just inside the right edge) is actually shown instead of being skipped.
                double lead = Math.Min(0.20, (end - start) * 0.08);
                double denom = end - start - lead;
                if (denom < 0.2) denom = 0.2;
                p = (t - start) / denom;
                if (p < 0) p = 0; else if (p > 1) p = 1;
            }
            p = p * p * (3.0 - 2.0 * p);
            _lyricPan.X = -overflow * p;
            _panActive = p < 0.999;

        }

        /// <summary>The little "new line" gesture: fade up and slide 6px from below. Used both by a
        /// real line change and by a manual offset nudge, so the two feel like the same event.</summary>
        void HopLyric()
        {
            double from = 6.0;
            if (_cfg.LyricMulti)
            {
                from = Math.Max(8.0, LyricWindow.RowHeight(_lyric.FontSize, _cfg.LyricLineGap, _cfg.LyricActiveScale) * 0.65);
                _lyric.Opacity = 0.35;
            }
            Animate(_lyric, 1.0, 260);
            TranslateTransform tt = _lyricShift;
            if (tt == null) return;
            var slide = new DoubleAnimation(from, 0, TimeSpan.FromMilliseconds(300));
            slide.EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut };
            tt.BeginAnimation(TranslateTransform.YProperty, slide);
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

        // Slow vinyl-style spin. One turn takes 36 s so it reads as drift, not motion.
        // Paused with the music and reset when the card goes back to the idle state.
        void SpinResume()
        {
            if (!_cfg.ArtSpin) return;
            if (!_spinOn)
            {
                _spinOn = true;
                LyricsService.Log("art spin start");
            }
        }

        void SpinPause()
        {
            _spinOn = false;
        }

        void SpinStop()
        {
            _spinOn = false;
            _spinAngle = 0.0;
            if (_artRotate != null)
            {
                try { _artRotate.ApplyAnimationClock(RotateTransform.AngleProperty, null); } catch { }
                _artRotate.Angle = 0;
            }
        }

        // ---- artwork fallback -------------------------------------------------
        // A player can publish a track and never hand out a thumbnail (Kugou does this for some
        // records). After a short grace period we ask an online source once per track and paint
        // whatever comes back; a real thumbnail from the player always takes precedence.
        string _artFallbackKey;
        string _artProbeKey;
        DateTime _artProbeAt;
        bool _artFetching;
        DateTime _artFallbackAt = DateTime.MinValue;

        void TryCoverFallback(Snapshot np, string artist, DateTime now)
        {
            if (string.IsNullOrEmpty(np.Title)) return;
            string key = np.Key ?? "";
            if (key != _artProbeKey)
            {
                _artProbeKey = key;
                _artProbeAt = now;
                return;
            }
            if (_artFetching) return;
            // Kugou hands out its "no cover" disc for a while and then publishes the real sleeve
            // minutes later, so a finished attempt must not block the key for good -- retry slowly.
            if (_artFallbackKey == key && (now - _artFallbackAt).TotalSeconds < 20.0) return;
            // Wait longer than Smtc's 2 s artwork settle window. While the poll is still deciding,
            // Art is null on purpose, and firing the online lookup then put a look-alike sleeve on
            // the card a beat before the player's own (correct) one arrived.
            if ((now - _artProbeAt).TotalSeconds < 2.6) return;

            _artFetching = true;
            string title = np.Title;
            var th = new System.Threading.Thread(delegate()
            {
                string album = np.Album ?? "";
                byte[] bytes = CoverArt.Fetch(title, artist, album);
                Dispatcher.BeginInvoke(new Action(delegate()
                {
                    _artFetching = false;
                    _artFallbackAt = DateTime.Now;
                    if (bytes == null)
                    {
                        _artFallbackKey = key;
                        return;
                    }
                    Snapshot cur = _smtc.Current;
                    if (cur == null || (cur.Key ?? "") != key) return;
                    _artFallbackKey = key;
                    _lastArt = null;
                    LyricsService.Log("art fallback " + bytes.Length + " bytes");
                    // A payload that will not decode must not survive in CoverArt's cache: it would
                    // be handed back for this track forever, and the card would never recover.
                    if (!ApplyArt(bytes))
                    {
                        CoverArt.Evict(bytes);
                        LyricsService.Log("art fallback dropped (undecodable)");
                    }
                }));
            });
            th.IsBackground = true;
            th.Name = "cover-fallback";
            th.Start();
        }

        bool ApplyArt(byte[] bytes)
        {
            try
            {
                // Some players/servers ship JPEGs whose APP1 segment makes WIC refuse the file; the
                // same bytes decode once it is gone (see CoverArt.StripBrokenExif).
                bytes = CoverArt.StripBrokenExif(bytes);
                var bi = new BitmapImage();
                bi.BeginInit();
                // NOTE: BitmapCreateOptions.IgnoreImageCache + OnLoad + StreamSource throws
                // ArgumentNullException("key") in ImagingCache.RemoveFromCache on .NET Fx.
                bi.CacheOption = BitmapCacheOption.OnLoad;
                bi.DecodePixelWidth = 192;
                // OnLoad copies the pixels, so the stream can go as soon as EndInit returns:
                // leaving it open keeps the whole encoded payload alive until the GC gets to it.
                var src = new MemoryStream(bytes);
                try
                {
                    bi.StreamSource = src;
                    bi.EndInit();
                }
                finally { src.Dispose(); }
                bi.Freeze();

                BitmapSource shown = bi;
                if (_cfg.ArtTint || _cfg.ArtSat < 0.999 || _cfg.ArtBlackAlpha < 0.999 || _cfg.ArtHiCut > 0.0005
                    || _cfg.ArtBrightness != 1.0 || _cfg.ArtContrast != 1.0 || _cfg.ArtWarmth != 0.0
                    || _cfg.ArtHue != 0.0 || _cfg.ArtVignette > 0.0005)
                {
                    ArtTune tune = new ArtTune();
                    tune.Sat = _cfg.ArtSat; tune.FloorA = _cfg.ArtBlackAlpha; tune.HiCut = _cfg.ArtHiCut;
                    tune.Brightness = _cfg.ArtBrightness; tune.Contrast = _cfg.ArtContrast;
                    tune.Warmth = _cfg.ArtWarmth; tune.Vignette = _cfg.ArtVignette;
                    tune.HueRad = _cfg.ArtHue * Math.PI / 180.0;
                    tune.Tint = _cfg.ArtTint;
                    tune.TintMix = _cfg.ArtTintMix;
                    Color cd, cl;
                    if (ParseHex(_cfg.ArtTintDark, out cd)) { tune.TintDarkR = cd.R; tune.TintDarkG = cd.G; tune.TintDarkB = cd.B; }
                    if (ParseHex(_cfg.ArtTintLight, out cl)) { tune.TintLightR = cl.R; tune.TintLightG = cl.G; tune.TintLightB = cl.B; }
                    shown = FadeArt(bi, tune);
                }
                if (_cfg.ArtBlur > 0.01) shown = BlurImage(shown, _cfg.ArtBlur);
                double luma = AverageLuma(shown);
                if (luma >= 0.56) _artBright = true;
                else if (luma <= 0.46) _artBright = false;

                LyricsService.Log("art apply " + bytes.Length + " bytes");
                var brush = new ImageBrush(shown) { Stretch = Stretch.UniformToFill };
                // Cross-fade: the base ellipse keeps the *old* cover and the new artwork lands on the
                // overlay, fading in. Whatever delay the image brush needs before it paints, the
                // frame still shows the old disc instead of an empty one. The commit (copy the
                // overlay brush down, drop the overlay) happens in Tick once it is fully opaque.
                // Atomic swap. A cross-fade sounded safer, but blending two album covers reads as a
                // ghost/again-flash on screen; the old cover simply stays until this assignment and
                // disappears in the same UI turn, which is what "no flash" means for a 96 px disc.
                bool firstCover = _artEllipse.Fill == null;
                if (_artTop != null)
                {
                    _artTop.BeginAnimation(UIElement.OpacityProperty, null);
                    _artTop.Opacity = 0.0;
                    _artTop.Fill = null;
                }
                _artEllipse.Fill = brush;
                if (_artSquare != null) _artSquare.Fill = brush;
                _artBrush = brush;
                if (firstCover) FadeIn(_artEllipse, 280);
                _artEllipse.Opacity = 1.0;
                _artPending = false;
                _artHost.Opacity = 1.0;
                LyricsService.Log("art shown");

                var c = AverageColor(bi);
                _artBg = Color.FromArgb(238,
                    (byte)Math.Min(255, 12 + c.R * 0.16),
                    (byte)Math.Min(255, 12 + c.G * 0.16),
                    (byte)Math.Min(255, 14 + c.B * 0.18));
                _hasArtBg = true;
                ApplyBackdrop();
                if (_cfg.BarsAdaptMode == "cover") Render();
                if (_coverSpectrum != null) _coverSpectrum.SetColor(ResolveRadialColour());
                return true;
            }
            catch (Exception ex)
            {
                // A half-decoded bitmap can throw anywhere in here. Returning false lets the caller
                // forget the bytes so the next tick tries again -- otherwise _lastArt already matched
                // and the disc stayed empty until the app was restarted.
                LyricsService.Log("applyart fail " + ex.GetType().Name + " " + ex.Message + "\n" + ex.StackTrace);
                return false;
            }
        }

        static Color AverageColor(BitmapSource src)
        {
            try
            {
                var conv = new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0);
                conv.Freeze();
                int w = Math.Min(64, conv.PixelWidth), h = Math.Min(64, conv.PixelHeight);
                int stride = w * 4;
                var px = new byte[stride * h];
                conv.CopyPixels(new Int32Rect(0, 0, w, h), px, stride, 0);
                long r = 0, g = 0, b = 0, n = 0;
                for (int i = 0; i < px.Length; i += 4)
                {
                    byte b0 = px[i], g0 = px[i + 1], r0 = px[i + 2];
                    if (r0 + g0 + b0 < 24) continue;
                    b += b0; g += g0; r += r0; n++;
                }
                if (n == 0) return Color.FromRgb(30, 30, 34);
                return Color.FromRgb((byte)(r / n), (byte)(g / n), (byte)(b / n));
            }
            catch { return Color.FromRgb(30, 30, 34); }
        }

        /// <summary>Perceived brightness (0..1) of the bitmap the disc actually shows.</summary>
        static double AverageLuma(BitmapSource src)
        {
            try
            {
                var conv = new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0);
                conv.Freeze();
                int w = Math.Min(64, conv.PixelWidth), h = Math.Min(64, conv.PixelHeight);
                int stride = w * 4;
                var px = new byte[stride * h];
                conv.CopyPixels(new Int32Rect(0, 0, w, h), px, stride, 0);
                double sum = 0.0;
                int n = 0;
                for (int i = 0; i < px.Length; i += 4)
                {
                    double b0 = px[i], g0 = px[i + 1], r0 = px[i + 2];
                    sum += 0.2126 * r0 + 0.7152 * g0 + 0.0722 * b0;
                    n++;
                }
                return n == 0 ? 0.0 : sum / (n * 255.0);
            }
            catch { return 0.0; }
        }

        /// <summary>Rebuild the context menu after an interface-language change.</summary>
        public void Relang()
        {
            Title = Strings.T("app.title");
            _card.ContextMenu = BuildMenu();
            // the replaced menu and its item handlers are otherwise kept alive forever
            if (TrayRef != null) TrayRef.Relang();
            if (_settings != null) _settings.Relang();
        }

        /// <summary>True when a media session is currently being shown.</summary>
        public bool HasSession
        {
            get { return _smtc != null && _smtc.Current.Has; }
        }

        /// <summary>Switch interface language from the context menu (0 = follow system).</summary>
        public void SetLang(int lang)
        {
            LyricsService.Log("set lang " + lang);
            _cfg.Lang = lang;
            _cfg.Save();
            Strings.Resolve(lang);
            Relang();
        }

        public void ExportLyrics()
        {
            int written, existed, skipped;
            string dir;
            try { dir = LyricsService.ExportToLocal(out written, out existed, out skipped); }
            catch { return; }
            LyricsService.Log("export lrc -> " + dir + " written=" + written + " existed=" + existed + " skipped=" + skipped);
            if (TrayRef != null)
                TrayRef.Balloon(Strings.T("export.title"), Strings.F("export.body", written, existed, skipped));
        }

        public void Refetch()
        {
            var np = _smtc.Current;
            if (np == null || !np.Has) return;
            string artistOut, albumOut;
            TextUtil.SplitArtistAlbum(np.Artist, out artistOut, out albumOut);
            string t = np.Title, a = artistOut;
            double dur = np.Dur.TotalSeconds;
            ShowWaiting("♪ Searching lyrics…");
            _lineText = "♪ Searching lyrics…";
            var th = new System.Threading.Thread(delegate ()
            {
                LyricDoc doc = null;
                try { doc = _lyr.Get(t, a, dur, true); }
                catch { doc = null; }
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    string oldMatched = _doc == null ? "<null>" : _doc.Matched;
                    int oldLines = _doc == null ? 0 : _doc.Lines.Count;
                    bool changed = _doc == null || doc == null || !string.Equals(_doc.Matched, doc.Matched, StringComparison.Ordinal)
                        || _doc.Lines.Count != doc.Lines.Count;
                    LyricsService.Log("doc apply via=manual matched=" + (doc == null ? "<null>" : doc.Matched)
                        + " lines=" + (doc == null ? 0 : doc.Lines.Count)
                        + " score=" + (doc == null ? 0 : doc.Score).ToString("0.###", CultureInfo.InvariantCulture)
                        + " changed=" + (changed ? "1" : "0") + " old=" + oldMatched + "/" + oldLines);
                    _doc = doc;
                    _docKey = t + "|" + a;
                    _pendingKey = "";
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
                    }
                    else
                    {
                        _lineText = "";
                        _lineShownIdx = -1;
                    }
                }));
            });
            th.IsBackground = true;
            th.Start();
        }
    }
}
