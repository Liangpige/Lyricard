// ---------------------------------------------------------------------------
// CardWindow.State.cs
//
/// Every mutable field of the card, in one place. The constructor, the look pass, the tick
/// and the input handling all read and write this state; keeping it out of the other
/// partials is what keeps those files about behaviour instead of declarations.
using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using WinForms = System.Windows.Forms;

namespace Amc
{
    public partial class CardWindow : Window
    {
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
        LyricTextBlock _lyricActive;
        bool _singleExtraHasTranslation;
        TranslateTransform _lyricActivePan;
        // Active multi-line translation row: its own clipped overlay so a long
        // translation can pan independently of the original lyric row.
        Canvas _lyricTransCanvas;
        LyricTextBlock _lyricTrans;
        TranslateTransform _lyricTransPan;
        string _panActiveKey;
        double _panActiveW;
        string _panTransKey;
        double _panTransW;
        string _panKey;
        double _panTextW;
        double _panStartT = -1;
        TranslateTransform _reactorLyricShift;
        TranslateTransform _reactorBarShift;
        ScaleTransform _reactorBarScale;
        RotateTransform _reactorBarRotate;
        TranslateTransform _reactorTitleShift;
        TranslateTransform _songTitleShift;
        TranslateTransform _reactorArtistShift;
        TranslateTransform _reactorControlsShift;
        TranslateTransform _reactorBarsShift;
        ScaleTransform _reactorBarsScale;
        RotateTransform _reactorBarsRotate;
        ReactorTargets _reactorTargets;
        bool _motionParked;
        bool _bassHooked;
        /// <summary>Display name of the player that last drove the card ("Apple Music", "Spotify").
        /// The idle card used to be hard-coded to Apple Music, which is wrong for the other nine
        /// bound players; this keeps the last real name instead.</summary>
        string _playerName = "";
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
        Rectangle _outline;      // sibling stroke overlay (dashed/gradient capable), see BuildUi
        Rectangle _outlineGlow;
        BitmapSource _artRaw;      // decoded cover, kept for the frosted panel style
        BitmapSource _frostImg;    // blurred copy, rebuilt when the cover or the radius changes
        double _frostBlurKey = -1;
        Rectangle _frostTint;      // colour wash drawn between the frosted picture and the content  // wider, dimmer stroke behind it; only used by the glow style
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
        LyricTextBlock _lyric;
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
        // Peak-hold: one thin cap per bar, plus the value it is falling from. Only allocated when
        // the style asks for caps, so the default row keeps its old object count.
        Rectangle[] _barPeaks;
        double[] _barPeakV;
        string _barsLastStyle = "line";   // geometry key: switching the look rebuilds the row
        string _barsColorKey;
        // Last seed the follow-cover theme produced, so re-decoding the same artwork is a no-op.
        string _themeSeed;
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
        string _docTitle = "";
        string _docArtist = "";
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
        // Title/artist that went with _seenKey: a player that re-publishes metadata flips
        // the key without the song changing, and that must not blank the lyric line.
        string _seenTitle = "";
        string _seenArtist = "";
        // Hash of "aumid|title|artist" for the track on screen; keys the per-song offset map.
        string _songKey = "";
        // "Title — Artist" as shown in the per-song offset list; empty when nothing is playing.
        string _songName = "";
        DateTime _seenSince = DateTime.MinValue;
        string _holdLogged = "";
        DateTime _unstableSince = DateTime.MinValue;
        // The position clock lives in its own class (PlaybackSession.cs) so its rules can be
        // unit tested; these four names are the old field names, now proxied onto it.
        readonly PlaybackSession _clock = new PlaybackSession();
        double _pos { get { return _clock.Position; } set { _clock.Position = value; } }
        double _lastPos { get { return _clock.LastPosition; } set { _clock.LastPosition = value; } }
        bool _endHold { get { return _clock.EndHold; } set { _clock.EndHold = value; } }
        DateTime _endHoldAt { get { return _clock.EndHoldAt; } set { _clock.EndHoldAt = value; } }
        // A VIP preview stops at 60 s and the player jumps straight into the next song: the
        // reported position snaps back to ~0 while the title lags behind for a beat or two.
        // Without a guard the bar and the lyric line lurch twice in 300 ms (""抽搐""). While a
        // switch is settling we hold one clean zero state instead of replaying each partial.
        DateTime _switchUntil = DateTime.MinValue;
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

        // Base font sizes; the personalised look multiplies these.
        double _baseTitleSize = 15.5;
        double _baseArtistSize = 11.5;
        double _baseLyricSize = 15.0;
    }
}
