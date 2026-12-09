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

    }
}
