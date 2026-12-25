// ---------------------------------------------------------------------------
// Config.cs
//
/// Every persisted setting, in one flat INI-style file next to the exe (data\config.ini).
/// Loading never fails: unknown keys are ignored and out-of-range values are clamped, so
/// a hand-edited or half-written file can always boot.
// ---------------------------------------------------------------------------
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;

namespace Amc
{
    /// <summary>
    /// All persisted settings, read from / written to <c>data\config.ini</c> next to the exe.
    /// The field initialisers double as the factory defaults - they are the look the author tuned,
    /// so a fresh install looks exactly like the original.
    /// </summary>
    public partial class Config
    {
        public double Left = double.NaN;
        public double Top = double.NaN;
        // ---- defaults: the owner's tuned look (2026-11-22), used for a fresh install
        //      and by the "restore defaults" button ----
        public double Scale = 0.73;
        public double Opacity = 0.94;
        // Click-through: the card ignores the mouse entirely and clicks fall through to
        // whatever is underneath it. Replaces the old "lock position" flag (which only
        // stopped dragging) -- being able to use the card as a transparent overlay beats
        // accidentally dragging it.
        public bool ClickThrough = false;

        /// <summary>What "click-through" means: "off", "full" (nothing on the card answers the
        /// mouse) or "transport" (the card is see-through except for the transport row, so the
        /// play button keeps working while the rest of the desktop does).</summary>
        public string ClickThroughMode = "off";

        // Hide the card while a window is fullscreen on its monitor. Off by default: a
        // mis-detection here looks exactly like "the card vanished for no reason".
        public bool HideFullscreen = false;

        /// <summary>Hide the card while the current player is paused; show it again on play.</summary>
        // Default on since 2026-12-09 (the author's own preference): pausing the player
        // takes the card off the desktop instead of leaving a frozen card behind.
        public bool HidePaused = true;

        /// <summary>
        /// NetEase fallback: when its SMTC publisher is broken, read the track from the client's
        /// own window title instead. Off by default; see the settings page for the trade-offs.
        /// </summary>
        public bool NetEaseWindowMode = false;
        /// <summary>Look the song up in the AMLL TTML database before the platform LRC sources.</summary>
        public bool TtmlLyrics = true;

        /// <summary>Read KuGou's ini for its position. False = ignore the file entirely.</summary>

        /// <summary>Log-only probe for the audio assisted sync idea; writes level windows into amc.log.</summary>
        public bool AudioProbe = false;

        /// <summary>Wait for the voice before switching a lyric line (experimental, off by default).</summary>
        public bool AudioGate = false;

        /// <summary>Whether the first-run "free software, do not pay for it" notice was already shown.</summary>
        public bool FirstRunShown = false;
        public string MissPurge = "";
        /// <summary>Read the progress from a CEF player's debug port instead of its SMTC timeline.</summary>
        public bool CdpProgress = false;
        /// <summary>Port that player was started with (--remote-debugging-port).</summary>
        public int CdpPort = 9222;
        /// <summary>What a mouse-wheel notch over the card does: scale | volume | off.</summary>
        public string WheelAction = "off";
        // Default off: a fresh copy should never touch somebody else's Run key on first launch.
        public bool AutoStart = false;
        // Update policy: one silent check at startup (never a poller), and a version the user
        // asked us to stop nagging about.
        public bool AutoCheckUpdate = true;
        public string SkippedVersion = "";
        // Default 0: a first-time install must be neutral -- we tuned +1.6s by ear against
        // Apple Music's own reporting lag during development, which is not something a new
        // user should inherit. Existing configs keep whatever they already saved.
        public double LyricOffset = 0.0;

        // Per-song offset on top of LyricOffset, keyed by a hash of "aumid|title|artist".
        // Sources disagree by up to a second on where a line starts (a kugou rip and a qq rip
        // of the same song are not the same file), so a single global nudge can never make
        // every song right. Tuning once per song should stick -- that is what this map is.
        public Dictionary<string, double> SongOffsets = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        // Display name per song key ("Title — Artist"), so the list window can show something
        // readable instead of an FNV hash. Kept beside the map rather than inside the value so
        // an older build can still parse SongOffset.<key>=<number>.
        public Dictionary<string, string> SongNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        // Master switch for per-song offsets; on by default because "tune this song" is what
        // the nudge buttons do when a song is playing.
        public bool SongOffsetOn = true;

        /// <summary>Upper bound on the card's own tick, 30 or 60 Hz (外观 -> 歌词 page). 60 keeps
        /// a long line's pan smooth; 30 halves the bitmaps a layered window has to push.</summary>
        public int FrameCap = 60;
        // Housekeeping: lyric cache is cheap to rebuild, so let the user throw it away on a
        // schedule instead of watching data\ grow forever.
        public bool AutoCleanCache = true;
        public int CacheCleanDays = 30;
        /// <summary>Size cap for the lyric cache in MB; 0 disables the cap. Only the network cache
        /// (<c>data\lyrics</c>) is trimmed, never the user's own <c>data\lrc</c>.</summary>
        public int CacheMaxMb = 50;
        public string LastCacheClean = "";
        public bool ListenAll = false;
        public bool ClearBg = true;
        /// <summary>
        /// 【主题配色】is the colour scheme of the control panel itself (chrome, surfaces,
        /// accents), never the desktop card. Values are ids in StudioPalette.Schemes.
        /// Deliberately separate from LookPairs()/card presets: rebuilding a card look must
        /// not recolour the studio, and switching rooms must not touch the card.
        /// </summary>
        public string StudioTheme = "ink";

        /// <summary>
        /// 【主题配色】跟随封面: when on, every new cover re-derives the whole palette instead of
        /// colouring just the song that was playing when the button was pressed.
        /// Deliberately NOT part of the presets: a preset is an explicit palette, and applying one
        /// must not silently turn the follow mode back off (or on).
        /// </summary>
        public bool ThemeFromCover = false;
        /// <summary>Extra space between the content and the panel edge, in DIP. 0 keeps the
        /// panel hugging the module union, which is how every template before v0.5.9 was
        /// drawn; the value grows the panel outward on all four sides.</summary>
        public double BgMargin = 0;
        /// <summary>Hairline around the panel. Off draws no outline at all, which also stops
        /// the sub-pixel 1 px stroke from crawling while reactors rotate the card.</summary>
        public bool BgBorder = false;
        /// <summary>Outline stroke width in DIP (1..4). Drawn as an overlay inside the card so
        /// the layout (BorderThickness is a layout property) never moves.</summary>
        public double BgBorderWidth = 1;

        /// <summary>"solid" | "dashed" | "gradient" | "glow" — how the hairline is painted.</summary>
        public string BgBorderStyle = "solid";

        /// <summary>Stroke colour; empty keeps the old 10% white.</summary>
        public string BgBorderColor = "";

        /// <summary>Second stop for the gradient style (empty reuses the panel's gradient end).</summary>
        public string BgBorderColor2 = "";

        /// <summary>Blur radius (0–40) used by the "frost" panel style.</summary>
        public double BgFrostBlur = 18;

        /// <summary>How much BgColor tints the frosted cover behind the card (0 = pure picture).</summary>
        public double BgFrostMix = 0.35;
        /// <summary>Panel alpha (0..1). The default is 238/255 -- the exact alpha every version
        /// up to v0.5.9 baked into the brushes in code, so untouched configs look identical.</summary>
        public double BgOpacity = 238.0 / 255.0;
        /// <summary>Where the panel colour comes from. "art" tints it with the cover's average
        /// colour (what the card always did), "solid" uses BgColor alone, "gradient" runs
        /// BgColor -> BgGradColor at BgGradAngle.</summary>
        public string BgSource = "art";
        /// <summary>Base panel colour. Empty = the built-in near-black (#121215).</summary>
        public string BgColor = "";
        /// <summary>Far end of the gradient. Empty = the built-in #0C0C0F.</summary>
        public string BgGradColor = "";
        /// <summary>Gradient direction in degrees (0 = left to right, 90 = top to bottom).</summary>
        public double BgGradAngle = 45;
        /// <summary>How much of the cover colour reaches the panel in "art" mode (0..1):
        /// 0 = BgColor only, 1 = the cover tint the card has always used.</summary>
        public double BgFollow = 1.0;
        /// <summary>Panel corner radius in DIP (0..40). 18 is the rounded square the card
        /// shipped with.</summary>
        public double BgRadius = 18;
        // Cover treatment: saturation kept (0..1) and the lowest opacity that the
        // darkest pixels of the cover may fall to (0..1). 1.0 / 1.0 = untouched.
        public double ArtSat = 0.2;
        public bool BassReact = false;
        public double BassGain = 1.0;
        // The rest of the shake. Frequency/damping describe the spring the way it is felt; the
        // offsets are in DIP so the numbers on the panel mean something on screen.
        public double BassAttack = 0.012;
        public double BassRelease = 0.120;
        public double BassFreq = 2.5;
        public double BassZeta = 0.75;
        public double BassOffset = 6.0;
        public double BassScale = 0.015;
        public int BassPreset = 3;
        /// <summary>The modulation matrix. Replaces the single bass shake; the Bass* keys above are
        /// only read once, to seed the two rows that reproduce the old feel.</summary>
        public List<Reactor> Reactors = new List<Reactor>();
        bool _reactorConfigured;
        int _reactorDeclared = -1;
        /// <summary>Gaussian blur radius on the sleeve, in pixels. 0 turns it off.</summary>
        public double ArtBlur = 0.0;
        public double ArtBlackAlpha = 1.0;
        public double ArtHiCut = 0.08;
        public bool ArtSpin = true;

        /// <summary>"circle" (the disc) or "square" (a plain sleeve). A square sleeve does not turn:
        /// rotating a rectangle reads as a wobbling tile, not as a record.</summary>
        public string ArtShape = "circle";
        public bool ArtShadow = true;   // removed: kept only so old configs still parse
        /// <summary>Soft halo behind the text. Off by default (the card looks clean on dark
        /// wallpapers); turn it on when the desktop is light and white text disappears.</summary>
        public bool TextShadow;
        /// <summary>Colour of the bottom transport buttons ("" = built-in white).</summary>
        public string ControlsColor = "";

        // ---- adaptive colours: follow the backdrop ------------------------------------------
        // The card floats over whatever is behind it, so a single hand-picked white disappears on
        // a light wallpaper. When one of these switches is on, that module takes its colour from
        // the light/dark pair below instead; the hand-picked value is left untouched, so turning
        // the switch back off is lossless.
        public bool AdaptTitle = false;
        public bool AdaptArtist = false;
        public bool AdaptLyric = false;
        public bool AdaptBar = false;      // progress fill and track together
        public bool AdaptBtn = false;
        public bool AdaptBars = false;
        // "backdrop", "cover" or "off": which source the light/dark spectrum pair follows.
        // AdaptBars is kept in sync (true whenever the mode is not off) so old builds still work.
        public string BarsAdaptMode = "off";

        public string TitleLight = "#FF1B1B1F";
        public string TitleDark = "#FFFFFFFF";
        public string ArtistLight = "#FF1B1B1F";
        public string ArtistDark = "#FFFFFFFF";
        public string LyricLight = "#FF1B1B1F";
        public string LyricDark = "#FFFFFFFF";
        public string BarFillLight = "#FF4A4F57";
        public string BarFillDark = "#FFFFFFFF";
        public string BarTrackLight = "";
        public string BarTrackDark = "";
        public string ControlsLight = "#FF1B1B1F";
        public string ControlsDark = "#FFFFFFFF";
        public string BarsLight = "#FF1B1B1F";
        public string BarsDark = "#FFFFFFFF";

        /// <summary>True while at least one module follows the backdrop (the sampler is skipped otherwise).</summary>
        public bool AnyAdaptive
        {
            get
            {
                return AdaptTitle || AdaptArtist || AdaptLyric || AdaptBar || AdaptBtn
                    || (AdaptBars && BarsAdaptMode == "backdrop")
                    || (RadialOn && RadialAdaptMode == "backdrop");
            }
        }

        /// <summary>
        /// Media apps allowed to drive the card (PlayerInfo.Key, or "aumid:..." / "exe:..." for
        /// players outside the built-in list). Empty = legacy behaviour: Apple Music first,
        /// other players only when "listen to all players" is on.
        /// </summary>
        public List<string> BoundPlayers = new List<string>();
        /// <summary>Set when loading had to drop something (a retired player binding, ...), so the
        /// caller can rewrite the file once and stop carrying the stale line around.</summary>
        public bool Pruned;
        // False until a BoundPlayers line is seen; an explicitly empty list means
        // "bind nothing" (no card at all), while a missing line keeps the legacy
        // Apple-Music-first behaviour.
        /// <summary>
        /// True once the user has explicitly saved the player list. Needed because an empty
        /// <c>BoundPlayers=</c> used to be written on every save, which then read back as
        /// "configured, but nothing is bound" -- i.e. the card silently never appeared again.
        /// </summary>
        public bool BoundConfigured = false;

        // Interface language: 0 = follow the system, 1 = 中文, 2 = English.
        public int Lang = 0;
        // ---- personalisation (all defaults reproduce the original look) ----
        public double TitleScale = 1.0;
        public double ArtistScale = 1.0;
        public double LyricScale = 1.0;
        public bool LyricScroll = true;
        /// <summary>Draw the lyric line(s) as vector outlines instead of hinted text. Off = unchanged.</summary>
        public bool LyricOutline = false;
        /// <summary>Per-module entry when the track changes (title slide, cover grow, lyric fade).</summary>
        public bool AnimSongChange = true;
        public bool AnimTitleSlide = true;
        public bool AnimCoverFade = true;
        public bool AnimLyricFade = true;

        public bool LyricMulti = false;
        public int LyricRows = LyricWindow.DefaultRows;
        public int LyricActiveRow = LyricWindow.DefaultActiveRow;
        public string LyricInactiveColor = "";
        public double LyricInactiveOpacity = 0.45;
        public double LyricActiveScale = 1.15;
        public double LyricLineGap = 4;
        /// <summary>Show translation / next-line / romanization rows below the active lyric line.</summary>
        public bool LyricExtra = false;
        /// <summary>Show a translation row below the original line when multi-line lyrics are off.
        /// The lyric module still reserves two rows; without a translation the original is centred.</summary>
        public bool LyricSingleExtra = false;
        /// <summary>Style of the single-line translation row (multi-line uses its own inactive/active settings).</summary>
        public double LyricSingleOpacity = 0.45;
        public double LyricSingleScale = 1.0;
        public double LyricSingleGap = 4;
        /// <summary>Scroll a long translation by its own measured width, independently of
        /// the original lyric pan (multi-line active translation and single-line translation).</summary>
        public bool LyricExtraScroll = false;
        /// <summary>When a translation is only a placeholder such as "//", show the original
        /// sung line in the translation row instead of hiding that translation.</summary>
        public bool LyricExtraPlaceholderOriginal = false;
        /// <summary>Show a translation even when it is identical to the original line.</summary>
        public bool LyricExtraSameText = false;
        /// <summary>Priority order of extra row kinds: translation, next, romanization.</summary>
        public string LyricExtraOrder = LyricExtraUtil.DefaultOrder;
        /// <summary>BCP-47 preference for translation/romanization; empty = auto.</summary>
        public string LyricExtraLang = "";
        // Font weight per text module: 300 light, 400 regular, 500 medium, 600 semibold, 700 bold.
        public int TitleWeight = 600;
        public int ArtistWeight = 400;
        public int LyricWeight = 400;
        // Font family per text module. Empty means "the card's built-in face"; the picker stores
        // the canonical family name (not the localised display name) so configs stay portable.
        public string TitleFont = "";
        public string ArtistFont = "";
        public string LyricFont = "";
        // Text gradients: start = the module's colour above, end = these keys, angle in degrees
        // (0 = left→right, 90 = top→bottom). Off by default so old configs look unchanged.
        public bool TitleGradient;
        public string TitleGradientColor = "";
        public double TitleGradientAngle;
        public bool ArtistGradient;
        public string ArtistGradientColor = "";
        public double ArtistGradientAngle;
        public bool LyricGradient;
        public string LyricGradientColor = "";
        public double LyricGradientAngle;
        public string TitleColor = "";
        public string ArtistColor = "";
        public string LyricColor = "";
        public double BarThickness = 3.0;
        public bool BarsGradient = false;
        public string BarsColor2 = "";
        public string ProgressBarStyle = "line";   // line | pill | glow | segment
        public double ProgressBarRadius = 0.0;     // only used by line/segment

        // ---- music bars (音乐律动条) ---------------------------------------
        // Bar count is derived from the module's width unless the user pins it; attack/release are
        // the per-frame easing factors, thickness is the bar width in DIP, and BarsColor is "" when
        // the row should follow the progress-bar colours instead.
        public int BarsCount = 0;              // 0 = as many as the width allows
        public double BarsAttack = 0.6;       // 0..1, higher = snappier rise
        public double BarsRelease = 0.4;      // 0..1, higher = faster fall
        public double BarsThickness = 4.0;     // bar width in DIP
        public double BarsLength = 320.0;      // module width in DIP
        public double BarsMaxHeight = 14.0;    // module height in DIP
        public double BarsMinHeight = 1.0;     // silent-line height in DIP, so the row never disappears
        public string BarsStyle = "line";      // line | dot (round ticks) | mirror (gap in the middle)
        public bool BarsPeak;                  // true: a thinning cap floats on top of each bar
        public string BarsColor = "";          // "" = white; no longer follows the bar colours
        public double BarScale = 1.0;
        public string BarColor = "";
        public string BarFillColor = "";
        public double ArtSize = 92.0;

        // Cover grading. Everything is computed once per cover (192x192), never per frame, so these
        // cost exactly nothing while the card is running.
        public double ArtBrightness = 1.0;
        public double ArtContrast = 1.0;
        public double ArtWarmth = 0.0;   // -1 cool .. +1 warm
        public double ArtHue = 0.0;      // -180 .. +180 degrees
        public double ArtVignette = 0.0; // 0 .. 0.8
        public bool RadialOn = true;

        /// <summary>Hide the cover artwork itself but keep the radial spectrum ring
        /// (2026-12-14, asked for from the radial-spectrum card).</summary>
        public bool HideCover = false;

        /// <summary>Colours the picker used lately, newest first, ";" separated. Not part of
        /// LookPairs: presets describe the card, not the user's colour history.</summary>
        public string RecentColors = "";

        /// <summary>While the colour page previews on the card, the 400 ms debounced save
        /// must stay quiet: nothing reaches config.ini until 确认 calls Save().</summary>
        public static bool SuppressAutoSave;
        public bool RadialFollowSpin = true;
        public bool RadialInside = true;
        public double RadialLength = 12.0;
        public double RadialThickness = 1.0;
        public double RadialGap = 0.0;
        public double RadialGain = 0.9;
        public double RadialMinLength = 0.5;   // silent-line length in DIP
        public string RadialBandsMode = "mirror"; // bands64 | mirror | center
        public string RadialEdgeStyle = "top";    // top | bottom | topbottom | left | right | leftright
        public string RadialDualSymmetry = "mirror"; // mirror | center (dual-edge styles only)
        public bool RadialReverse = false;
        public string RadialColor = "#FFC9CCD2";
        public string RadialAdaptMode = "cover";     // backdrop | cover | off
        public string RadialLight = "#4A4F57";
        public string RadialDark = "#C9CCD2";

        // Duotone: map luminance onto a dark->light ramp. Off by default; while it is on the
        // saturation slider is disabled because the ramp already defines the hue.
        public bool ArtTint = false;
        public string ArtTintDark = "#3A0A0A";
        public string ArtTintLight = "#FFB4B4";
        public double ArtTintMix = 1.0;
        /// <summary>Legacy: superseded by ModuleConfig.MaxChars. Parsed so old files still load, never applied.</summary>
        public int ArtistMaxChars = 15;

        // user saved looks (settings panel -> 预设). Data is a "k=v;k=v;" blob of the
        // look fields, so adding a field later does not need a new file format.
        public class LookPreset
        {
            public string Name = "";
            public string Data = "";
        }

        public System.Collections.Generic.List<LookPreset> Presets =
            new System.Collections.Generic.List<LookPreset>();

        public class MotionPreset
        {
            public string Name = "";
            public string Data = "";
        }

        /// <summary>Saved 律动 setups. Deliberately separate from <see cref="Presets"/>: a look
        /// preset describes the card's static appearance, a motion preset describes what moves.</summary>
        public System.Collections.Generic.List<MotionPreset> MotionPresets =
            new System.Collections.Generic.List<MotionPreset>();

        /// <summary>Global switch for the whole modulation matrix. Separate from every per-row
        /// On flag and from the look presets: turning it off parks every target at its base and
        /// stops the per-frame engine work without touching the card's static appearance.</summary>
        public bool MotionEnabled = true;

        /// <summary>Revision of <see cref="PresetSeed"/> already delivered to this config. A
        /// shipped preset bundle carries a revision; a config below it receives the missing
        /// presets once, and later revisions never touch a config that has seen this one.</summary>
        public int PresetSeedRevision;

        // Two presets the author ships with the app. They are seeded only on a first run
        // (no config.ini yet), so deleting them later stays deleted.
        static readonly string[] BuiltInPresets =
        {
            "\u8001\u7248\u672C\u5E03\u5C40|Scale=0.73;Opacity=0.94;ClearBg=True;ThemeFromCover=False;BgMargin=0;BgBorder=False;BgBorderWidth=1;BgBorderStyle=solid;BgBorderColor=;BgBorderColor2=;BgFrostBlur=18;BgFrostMix=0.35;BgOpacity=0.9333;BgSource=art;BgColor=;BgGradColor=;BgGradAngle=45;BgFollow=1;BgRadius=18;ArtSat=0.2;ArtBlur=0;ArtBlackAlpha=1;ArtHiCut=0.08;ArtSpin=True;ArtShape=circle;ArtShadow=True;TextShadow=False;ControlsColor=#FFC9CCD2;AdaptTitle=False;AdaptArtist=False;AdaptLyric=False;AdaptBar=False;AdaptBtn=False;AdaptBars=False;BarsAdaptMode=off;TitleLight=#FF1B1B1F;TitleDark=#FFFFFFFF;ArtistLight=#FF1B1B1F;ArtistDark=#FFFFFFFF;LyricLight=#FF1B1B1F;LyricDark=#FFFFFFFF;BarFillLight=#FF4A4F57;BarFillDark=#FFFFFFFF;BarTrackLight=;BarTrackDark=;ControlsLight=#FF1B1B1F;ControlsDark=#FFFFFFFF;BarsLight=#FF1B1B1F;BarsDark=#FFFFFFFF;TitleScale=1;ArtistScale=1;LyricScale=1.05;LyricScroll=False;AnimSongChange=False;AnimTitleSlide=False;AnimCoverFade=False;AnimLyricFade=False;LyricMulti=False;LyricRows=3;LyricActiveRow=2;LyricInactiveColor=;LyricInactiveOpacity=0.45;LyricActiveScale=1.15;LyricLineGap=4;TitleWeight=600;ArtistWeight=400;LyricWeight=400;TitleFont=;ArtistFont=;LyricFont=;TitleGradient=False;ArtistGradient=False;LyricGradient=False;TitleGradientColor=;ArtistGradientColor=;LyricGradientColor=;TitleGradientAngle=0;ArtistGradientAngle=0;LyricGradientAngle=0;TitleColor=;ArtistColor=;LyricColor=;BarThickness=3;BarsGradient=False;BarsColor2=;ProgressBarStyle=line;ProgressBarRadius=0;BarScale=1;BarColor=;BarFillColor=;ArtSize=96;ArtBrightness=1;ArtContrast=1;ArtWarmth=0;ArtHue=0;ArtVignette=0;RadialOn=False;RadialFollowSpin=False;RadialInside=False;RadialLength=26;RadialThickness=2;RadialGap=6;RadialGain=1;RadialMinLength=1.5;RadialBandsMode=mirror;RadialEdgeStyle=top;RadialDualSymmetry=mirror;RadialReverse=False;RadialColor=#FFC9CCD2;RadialAdaptMode=off;RadialLight=#FFFFFFFF;RadialDark=#FF1B1B1F;ArtTint=False;ArtTintDark=#3A0A0A;ArtTintLight=#FFB4B4;ArtTintMix=1;BarsCount=0;BarsAttack=0.6;BarsRelease=0.4;BarsThickness=5;BarsStyle=line;BarsPeak=False;BarsLength=300;BarsMaxHeight=18;BarsMinHeight=1;BarsColor=;ArtistMaxChars=15;Template=IyBMeXJpY2FyZCBjYXJkIGxheW91dA0KU2NoZW1hVmVyc2lvbj0yDQpDYXJkVz0wDQpUaXRsZUFydGlzdElubGluZT1UcnVlDQpDYXJkSD0wDQoNCltDb3Zlcl0NCkVuYWJsZWQ9VHJ1ZQ0KWD0zNTYNClk9NDANClc9OTYNCkg9OTYNCkZvbnRTaXplPTANCkNvbG9yPQ0KQWxpZ249QXV0bw0KWkluZGV4PTANCk1heENoYXJzPTANCg0KW1RpdGxlXQ0KRW5hYmxlZD1UcnVlDQpYPTQwDQpZPTQwDQpXPTMyMA0KSD0tMQ0KRm9udFNpemU9MA0KQ29sb3I9DQpBbGlnbj1SaWdodA0KWkluZGV4PTENCk1heENoYXJzPTM0DQoNCltBcnRpc3RdDQpFbmFibGVkPVRydWUNClg9MzINClk9MTAwDQpXPTIwMA0KSD0tMQ0KRm9udFNpemU9MA0KQ29sb3I9DQpBbGlnbj1SaWdodA0KWkluZGV4PTINCk1heENoYXJzPTE2DQoNCltMeXJpY3NdDQpFbmFibGVkPVRydWUNClg9MjQNClk9NjQNClc9MzIwDQpIPS0xDQpGb250U2l6ZT0wDQpDb2xvcj0NCkFsaWduPVJpZ2h0DQpaSW5kZXg9Mw0KTWF4Q2hhcnM9NDINCg0KW1Byb2dyZXNzXQ0KRW5hYmxlZD1UcnVlDQpYPTE2DQpZPTkyDQpXPTMyMA0KSD0zDQpGb250U2l6ZT0wDQpDb2xvcj0NCkFsaWduPUF1dG8NClpJbmRleD00DQpNYXhDaGFycz0wDQoNCltDb250cm9sc10NCkVuYWJsZWQ9VHJ1ZQ0KWD0yMzYNClk9MTAwDQpXPTEwMg0KSD0zMA0KRm9udFNpemU9MA0KQ29sb3I9DQpBbGlnbj1BdXRvDQpaSW5kZXg9NQ0KTWF4Q2hhcnM9MA0KDQpbTXVzaWNCYXJzXQ0KRW5hYmxlZD1GYWxzZQ0KWD0xMzANClk9MTAwDQpXPTMwMA0KSD0xOA0KRm9udFNpemU9MA0KQ29sb3I9DQpBbGlnbj1BdXRvDQpaSW5kZXg9Ng0KTWF4Q2hhcnM9MA0K",
            "\u4F5C\u8005\u81EA\u75282|Scale=0.73;Opacity=0.8;ClearBg=True;ThemeFromCover=False;BgMargin=0;BgBorder=False;BgBorderWidth=1;BgBorderStyle=solid;BgBorderColor=;BgBorderColor2=;BgFrostBlur=18;BgFrostMix=0.35;BgOpacity=0.9333;BgSource=art;BgColor=;BgGradColor=;BgGradAngle=45;BgFollow=1;BgRadius=18;ArtSat=0.2;ArtBlur=0;ArtBlackAlpha=1;ArtHiCut=0.08;ArtSpin=True;ArtShape=circle;ArtShadow=True;TextShadow=False;ControlsColor=;AdaptTitle=False;AdaptArtist=False;AdaptLyric=False;AdaptBar=False;AdaptBtn=False;AdaptBars=False;BarsAdaptMode=off;TitleLight=#FF1B1B1F;TitleDark=#FFFFFFFF;ArtistLight=#FF1B1B1F;ArtistDark=#FFFFFFFF;LyricLight=#FF1B1B1F;LyricDark=#FFFFFFFF;BarFillLight=#FF4A4F57;BarFillDark=#FFFFFFFF;BarTrackLight=;BarTrackDark=;ControlsLight=#FF1B1B1F;ControlsDark=#FFFFFFFF;BarsLight=#FF1B1B1F;BarsDark=#FFFFFFFF;TitleScale=1;ArtistScale=1;LyricScale=1;LyricScroll=True;AnimSongChange=True;AnimTitleSlide=True;AnimCoverFade=True;AnimLyricFade=True;LyricMulti=False;LyricRows=3;LyricActiveRow=2;LyricInactiveColor=;LyricInactiveOpacity=0.45;LyricActiveScale=1.15;LyricLineGap=4;TitleWeight=700;ArtistWeight=400;LyricWeight=400;TitleFont=;ArtistFont=;LyricFont=;TitleGradient=False;ArtistGradient=False;LyricGradient=False;TitleGradientColor=;ArtistGradientColor=;LyricGradientColor=;TitleGradientAngle=0;ArtistGradientAngle=0;LyricGradientAngle=0;TitleColor=;ArtistColor=;LyricColor=;BarThickness=3;BarsGradient=False;BarsColor2=;ProgressBarStyle=line;ProgressBarRadius=0;BarScale=1;BarColor=;BarFillColor=;ArtSize=100;ArtBrightness=1;ArtContrast=1;ArtWarmth=0;ArtHue=0;ArtVignette=0;RadialOn=True;RadialFollowSpin=True;RadialInside=True;RadialLength=12;RadialThickness=1;RadialGap=0;RadialGain=0.9;RadialMinLength=0.5;RadialBandsMode=mirror;RadialEdgeStyle=top;RadialDualSymmetry=mirror;RadialReverse=False;RadialColor=#FF999997;RadialAdaptMode=cover;RadialLight=#4A4F57;RadialDark=#C9CCD2;ArtTint=False;ArtTintDark=#3A0A0A;ArtTintLight=#FFB4B4;ArtTintMix=1;BarsCount=0;BarsAttack=0.6;BarsRelease=0.4;BarsThickness=4;BarsStyle=line;BarsPeak=False;BarsLength=330;BarsMaxHeight=16;BarsMinHeight=1;BarsColor=;ArtistMaxChars=15;Template=IyBMeXJpY2FyZCBjYXJkIGxheW91dA0KU2NoZW1hVmVyc2lvbj0yDQpDYXJkVz0wDQpUaXRsZUFydGlzdElubGluZT1UcnVlDQpDYXJkSD0wDQoNCltDb3Zlcl0NCkVuYWJsZWQ9RmFsc2UNClg9MzU2DQpZPTMyDQpXPTk2DQpIPTk2DQpGb250U2l6ZT0wDQpDb2xvcj0NCkFsaWduPUF1dG8NClpJbmRleD0wDQpNYXhDaGFycz0wDQoNCltUaXRsZV0NCkVuYWJsZWQ9VHJ1ZQ0KWD0yMA0KWT0zMg0KVz0zMjANCkg9LTENCkZvbnRTaXplPTANCkNvbG9yPQ0KQWxpZ249TGVmdA0KWkluZGV4PTENCk1heENoYXJzPTI4DQoNCltBcnRpc3RdDQpFbmFibGVkPVRydWUNClg9ODQNClk9MTAwDQpXPTIwMA0KSD0tMQ0KRm9udFNpemU9MA0KQ29sb3I9DQpBbGlnbj1SaWdodA0KWkluZGV4PTINCk1heENoYXJzPTE2DQoNCltMeXJpY3NdDQpFbmFibGVkPVRydWUNClg9MjANClk9NTYNClc9MzIwDQpIPS0xDQpGb250U2l6ZT0wDQpDb2xvcj0NCkFsaWduPUxlZnQNClpJbmRleD0zDQpNYXhDaGFycz00NA0KDQpbUHJvZ3Jlc3NdDQpFbmFibGVkPUZhbHNlDQpYPTIwDQpZPTk2DQpXPTMyMA0KSD0zDQpGb250U2l6ZT0wDQpDb2xvcj0NCkFsaWduPUF1dG8NClpJbmRleD00DQpNYXhDaGFycz0wDQoNCltDb250cm9sc10NCkVuYWJsZWQ9VHJ1ZQ0KWD0yNzINClk9MzINClc9ODkNCkg9MjYNCkZvbnRTaXplPTANCkNvbG9yPQ0KQWxpZ249QXV0bw0KWkluZGV4PTUNCk1heENoYXJzPTANCg0KW011c2ljQmFyc10NCkVuYWJsZWQ9VHJ1ZQ0KWD0yMA0KWT03Ng0KVz0zMzANCkg9MTYNCkZvbnRTaXplPTANCkNvbG9yPQ0KQWxpZ249QXV0bw0KWkluZGV4PTYNCk1heENoYXJzPTANCg==",
            "\u4F5C\u8005\u81EA\u75283|Scale=0.73;Opacity=0.8;ClearBg=True;ThemeFromCover=False;BgMargin=0;BgBorder=False;BgBorderWidth=1;BgBorderStyle=solid;BgBorderColor=;BgBorderColor2=;BgFrostBlur=18;BgFrostMix=0.35;BgOpacity=0.9333;BgSource=art;BgColor=;BgGradColor=;BgGradAngle=45;BgFollow=1;BgRadius=18;ArtSat=0.2;ArtBlur=0;ArtBlackAlpha=1;ArtHiCut=0.08;ArtSpin=True;ArtShape=circle;ArtShadow=True;TextShadow=False;ControlsColor=;AdaptTitle=False;AdaptArtist=False;AdaptLyric=False;AdaptBar=False;AdaptBtn=False;AdaptBars=False;BarsAdaptMode=off;TitleLight=#FF1B1B1F;TitleDark=#FFFFFFFF;ArtistLight=#FF1B1B1F;ArtistDark=#FFFFFFFF;LyricLight=#FF1B1B1F;LyricDark=#FFFFFFFF;BarFillLight=#FF4A4F57;BarFillDark=#FFFFFFFF;BarTrackLight=;BarTrackDark=;ControlsLight=#FF1B1B1F;ControlsDark=#FFFFFFFF;BarsLight=#FF1B1B1F;BarsDark=#FFFFFFFF;TitleScale=1;ArtistScale=1;LyricScale=1;LyricScroll=True;AnimSongChange=True;AnimTitleSlide=True;AnimCoverFade=True;AnimLyricFade=True;LyricMulti=False;LyricRows=3;LyricActiveRow=2;LyricInactiveColor=;LyricInactiveOpacity=0.45;LyricActiveScale=1.15;LyricLineGap=4;TitleWeight=700;ArtistWeight=400;LyricWeight=400;TitleFont=;ArtistFont=;LyricFont=;TitleGradient=False;ArtistGradient=False;LyricGradient=False;TitleGradientColor=;ArtistGradientColor=;LyricGradientColor=;TitleGradientAngle=0;ArtistGradientAngle=0;LyricGradientAngle=0;TitleColor=;ArtistColor=;LyricColor=;BarThickness=3;BarsGradient=False;BarsColor2=;ProgressBarStyle=line;ProgressBarRadius=0;BarScale=1;BarColor=;BarFillColor=;ArtSize=84;ArtBrightness=1;ArtContrast=1;ArtWarmth=0;ArtHue=0;ArtVignette=0;RadialOn=True;HideCover=True;RadialFollowSpin=True;RadialInside=True;RadialLength=12;RadialThickness=1;RadialGap=0;RadialGain=0.9;RadialMinLength=0.5;RadialBandsMode=bands64;RadialEdgeStyle=top;RadialDualSymmetry=mirror;RadialReverse=True;RadialColor=;RadialAdaptMode=off;RadialLight=#4A4F57;RadialDark=#C9CCD2;ArtTint=False;ArtTintDark=#3A0A0A;ArtTintLight=#FFB4B4;ArtTintMix=1;BarsCount=0;BarsAttack=0.6;BarsRelease=0.4;BarsThickness=4;BarsStyle=line;BarsPeak=False;BarsLength=320;BarsMaxHeight=16;BarsMinHeight=1;BarsColor=;ArtistMaxChars=15;Template=IyBMeXJpY2FyZCBjYXJkIGxheW91dA0KU2NoZW1hVmVyc2lvbj0yDQpDYXJkVz0wDQpUaXRsZUFydGlzdElubGluZT1UcnVlDQpDYXJkSD0wDQoNCltDb3Zlcl0NCkVuYWJsZWQ9VHJ1ZQ0KWD0yNzYNClk9MjgNClc9ODQNCkg9ODQNCkZvbnRTaXplPTANCkNvbG9yPQ0KQWxpZ249QXV0bw0KWkluZGV4PTANCk1heENoYXJzPTANCg0KW1RpdGxlXQ0KRW5hYmxlZD1UcnVlDQpYPTIwDQpZPTMyDQpXPTMyMA0KSD0tMQ0KRm9udFNpemU9MA0KQ29sb3I9DQpBbGlnbj1MZWZ0DQpaSW5kZXg9MQ0KTWF4Q2hhcnM9MjgNCg0KW0FydGlzdF0NCkVuYWJsZWQ9VHJ1ZQ0KWD0xNjgNClk9ODgNClc9MjAwDQpIPS0xDQpGb250U2l6ZT0wDQpDb2xvcj0NCkFsaWduPVJpZ2h0DQpaSW5kZXg9Mg0KTWF4Q2hhcnM9MTYNCg0KW0x5cmljc10NCkVuYWJsZWQ9VHJ1ZQ0KWD0yMA0KWT01Ng0KVz0zMjANCkg9LTENCkZvbnRTaXplPTANCkNvbG9yPQ0KQWxpZ249TGVmdA0KWkluZGV4PTMNCk1heENoYXJzPTQyDQoNCltQcm9ncmVzc10NCkVuYWJsZWQ9VHJ1ZQ0KWD0yMA0KWT04MA0KVz0zMjANCkg9Mw0KRm9udFNpemU9MA0KQ29sb3I9DQpBbGlnbj1BdXRvDQpaSW5kZXg9NA0KTWF4Q2hhcnM9MA0KDQpbQ29udHJvbHNdDQpFbmFibGVkPVRydWUNClg9MTINClk9ODQNClc9ODkNCkg9MjYNCkZvbnRTaXplPTANCkNvbG9yPQ0KQWxpZ249QXV0bw0KWkluZGV4PTUNCk1heENoYXJzPTANCg0KW011c2ljQmFyc10NCkVuYWJsZWQ9RmFsc2UNClg9MjANClk9NzYNClc9MzIwDQpIPTE2DQpGb250U2l6ZT0wDQpDb2xvcj0NCkFsaWduPUF1dG8NClpJbmRleD02DQpNYXhDaGFycz0wDQo=",
            "\u4F5C\u8005\u81EA\u7528|Scale=0.73;Opacity=0.94;ClearBg=True;ThemeFromCover=False;BgMargin=0;BgBorder=False;BgBorderWidth=1;BgBorderStyle=solid;BgBorderColor=;BgBorderColor2=;BgFrostBlur=18;BgFrostMix=0.35;BgOpacity=0.9333;BgSource=art;BgColor=;BgGradColor=;BgGradAngle=45;BgFollow=1;BgRadius=18;ArtSat=0.2;ArtBlur=0;ArtBlackAlpha=1;ArtHiCut=0.08;ArtSpin=True;ArtShape=circle;ArtShadow=True;TextShadow=False;ControlsColor=;AdaptTitle=False;AdaptArtist=False;AdaptLyric=False;AdaptBar=False;AdaptBtn=False;AdaptBars=False;BarsAdaptMode=off;TitleLight=#FF1B1B1F;TitleDark=#FFFFFFFF;ArtistLight=#FF1B1B1F;ArtistDark=#FFFFFFFF;LyricLight=#FF1B1B1F;LyricDark=#FFFFFFFF;BarFillLight=#FF4A4F57;BarFillDark=#FFFFFFFF;BarTrackLight=;BarTrackDark=;ControlsLight=#FF1B1B1F;ControlsDark=#FFFFFFFF;BarsLight=#FF1B1B1F;BarsDark=#FFFFFFFF;TitleScale=1;ArtistScale=1;LyricScale=1;LyricScroll=True;AnimSongChange=True;AnimTitleSlide=True;AnimCoverFade=True;AnimLyricFade=True;LyricMulti=False;LyricRows=3;LyricActiveRow=2;LyricInactiveColor=;LyricInactiveOpacity=0.45;LyricActiveScale=1.15;LyricLineGap=4;TitleWeight=600;ArtistWeight=400;LyricWeight=400;TitleFont=;ArtistFont=;LyricFont=;TitleGradient=False;ArtistGradient=False;LyricGradient=False;TitleGradientColor=;ArtistGradientColor=;LyricGradientColor=;TitleGradientAngle=0;ArtistGradientAngle=0;LyricGradientAngle=0;TitleColor=;ArtistColor=;LyricColor=;BarThickness=3;BarsGradient=False;BarsColor2=;ProgressBarStyle=line;ProgressBarRadius=0;BarScale=1;BarColor=;BarFillColor=;ArtSize=92;ArtBrightness=1;ArtContrast=1;ArtWarmth=0;ArtHue=0;ArtVignette=0;RadialOn=True;HideCover=False;RadialFollowSpin=True;RadialInside=True;RadialLength=12;RadialThickness=1;RadialGap=0;RadialGain=0.9;RadialMinLength=0.5;RadialBandsMode=mirror;RadialEdgeStyle=top;RadialDualSymmetry=mirror;RadialReverse=False;RadialColor=#FFC9CCD2;RadialAdaptMode=cover;RadialLight=#4A4F57;RadialDark=#C9CCD2;ArtTint=False;ArtTintDark=#3A0A0A;ArtTintLight=#FFB4B4;ArtTintMix=1;BarsCount=0;BarsAttack=0.6;BarsRelease=0.4;BarsThickness=4;BarsStyle=line;BarsPeak=False;BarsLength=320;BarsMaxHeight=14;BarsMinHeight=1;BarsColor=;ArtistMaxChars=15;Template=IyBMeXJpY2FyZCBjYXJkIGxheW91dA0KU2NoZW1hVmVyc2lvbj0yDQpDYXJkVz0wDQpUaXRsZUFydGlzdElubGluZT1UcnVlDQpDYXJkSD0wDQoNCltDb3Zlcl0NCkVuYWJsZWQ9VHJ1ZQ0KWD0zNTYNClk9MzINClc9OTINCkg9OTINCkZvbnRTaXplPTANCkNvbG9yPQ0KQWxpZ249QXV0bw0KWkluZGV4PTANCk1heENoYXJzPTANCg0KW1RpdGxlXQ0KRW5hYmxlZD1UcnVlDQpYPTQwDQpZPTMyDQpXPTMyMA0KSD0tMQ0KRm9udFNpemU9MA0KQ29sb3I9DQpBbGlnbj1SaWdodA0KWkluZGV4PTENCk1heENoYXJzPTM0DQoNCltBcnRpc3RdDQpFbmFibGVkPVRydWUNClg9MzINClk9MTAwDQpXPTIwMA0KSD0tMQ0KRm9udFNpemU9MA0KQ29sb3I9DQpBbGlnbj1SaWdodA0KWkluZGV4PTINCk1heENoYXJzPTE2DQoNCltMeXJpY3NdDQpFbmFibGVkPVRydWUNClg9MjgNClk9NjANClc9MzIwDQpIPS0xDQpGb250U2l6ZT0wDQpDb2xvcj0NCkFsaWduPVJpZ2h0DQpaSW5kZXg9Mw0KTWF4Q2hhcnM9NDINCg0KW1Byb2dyZXNzXQ0KRW5hYmxlZD1UcnVlDQpYPTIwDQpZPTk2DQpXPTMyMA0KSD0zDQpGb250U2l6ZT0wDQpDb2xvcj0NCkFsaWduPUF1dG8NClpJbmRleD00DQpNYXhDaGFycz0wDQoNCltDb250cm9sc10NCkVuYWJsZWQ9VHJ1ZQ0KWD0yNTYNClk9MTAwDQpXPTg5DQpIPTI2DQpGb250U2l6ZT0wDQpDb2xvcj0NCkFsaWduPUF1dG8NClpJbmRleD01DQpNYXhDaGFycz0wDQoNCltNdXNpY0JhcnNdDQpFbmFibGVkPVRydWUNClg9MjANClk9ODANClc9MzIwDQpIPTE0DQpGb250U2l6ZT0wDQpDb2xvcj0NCkFsaWduPUF1dG8NClpJbmRleD02DQpNYXhDaGFycz0wDQo=",
            "\u4F5C\u8005\u81EA\u75284|Scale=0.73;Opacity=0.8;ClearBg=True;ThemeFromCover=False;BgMargin=0;BgBorder=False;BgBorderWidth=1;BgBorderStyle=solid;BgBorderColor=;BgBorderColor2=;BgFrostBlur=18;BgFrostMix=0.35;BgOpacity=0.9333;BgSource=art;BgColor=;BgGradColor=;BgGradAngle=45;BgFollow=1;BgRadius=18;ArtSat=0.2;ArtBlur=0;ArtBlackAlpha=1;ArtHiCut=0.08;ArtSpin=True;ArtShape=square;ArtShadow=True;TextShadow=False;ControlsColor=;AdaptTitle=False;AdaptArtist=False;AdaptLyric=False;AdaptBar=False;AdaptBtn=False;AdaptBars=False;BarsAdaptMode=off;TitleLight=#FF1B1B1F;TitleDark=#FFFFFFFF;ArtistLight=#FF1B1B1F;ArtistDark=#FFFFFFFF;LyricLight=#FF1B1B1F;LyricDark=#FFFFFFFF;BarFillLight=#FF4A4F57;BarFillDark=#FFFFFFFF;BarTrackLight=;BarTrackDark=;ControlsLight=#FF1B1B1F;ControlsDark=#FFFFFFFF;BarsLight=#FF1B1B1F;BarsDark=#FFFFFFFF;TitleScale=1;ArtistScale=1;LyricScale=1;LyricScroll=True;AnimSongChange=True;AnimTitleSlide=True;AnimCoverFade=True;AnimLyricFade=True;LyricMulti=False;LyricRows=3;LyricActiveRow=2;LyricInactiveColor=;LyricInactiveOpacity=0.45;LyricActiveScale=1.15;LyricLineGap=4;TitleWeight=700;ArtistWeight=400;LyricWeight=400;TitleFont=;ArtistFont=;LyricFont=;TitleGradient=False;ArtistGradient=False;LyricGradient=False;TitleGradientColor=;ArtistGradientColor=;LyricGradientColor=;TitleGradientAngle=0;ArtistGradientAngle=0;LyricGradientAngle=0;TitleColor=;ArtistColor=;LyricColor=;BarThickness=3;BarsGradient=False;BarsColor2=;ProgressBarStyle=line;ProgressBarRadius=0;BarScale=1;BarColor=;BarFillColor=;ArtSize=124;ArtBrightness=1;ArtContrast=1;ArtWarmth=0;ArtHue=0;ArtVignette=0;RadialOn=True;HideCover=True;RadialFollowSpin=False;RadialInside=True;RadialLength=10;RadialThickness=1;RadialGap=0;RadialGain=0.9;RadialMinLength=0.5;RadialBandsMode=mirror;RadialEdgeStyle=topbottom;RadialDualSymmetry=center;RadialReverse=True;RadialColor=;RadialAdaptMode=off;RadialLight=#4A4F57;RadialDark=#C9CCD2;ArtTint=False;ArtTintDark=#3A0A0A;ArtTintLight=#FFB4B4;ArtTintMix=1;BarsCount=0;BarsAttack=0.6;BarsRelease=0.4;BarsThickness=4;BarsStyle=line;BarsPeak=False;BarsLength=320;BarsMaxHeight=16;BarsMinHeight=1;BarsColor=;ArtistMaxChars=15;Template=IyBMeXJpY2FyZCBjYXJkIGxheW91dA0KU2NoZW1hVmVyc2lvbj0yDQpDYXJkVz0wDQpUaXRsZUFydGlzdElubGluZT1GYWxzZQ0KQ2FyZEg9MA0KDQpbQ292ZXJdDQpFbmFibGVkPVRydWUNClg9MTE2DQpZPTI0DQpXPTEyNA0KSD0xMjQNCkZvbnRTaXplPTANCkNvbG9yPQ0KQWxpZ249QXV0bw0KWkluZGV4PTANCk1heENoYXJzPTANCg0KW1RpdGxlXQ0KRW5hYmxlZD1UcnVlDQpYPTU2DQpZPTM2DQpXPTMyMA0KSD0tMQ0KRm9udFNpemU9MA0KQ29sb3I9DQpBbGlnbj1DZW50ZXINClpJbmRleD0xDQpNYXhDaGFycz0yOA0KDQpbQXJ0aXN0XQ0KRW5hYmxlZD1UcnVlDQpYPTEyOA0KWT01Ng0KVz0yMDANCkg9LTENCkZvbnRTaXplPTANCkNvbG9yPQ0KQWxpZ249Q2VudGVyDQpaSW5kZXg9Mg0KTWF4Q2hhcnM9MTYNCg0KW0x5cmljc10NCkVuYWJsZWQ9VHJ1ZQ0KWD0yMA0KWT04MA0KVz0zMjANCkg9LTENCkZvbnRTaXplPTANCkNvbG9yPQ0KQWxpZ249Q2VudGVyDQpaSW5kZXg9Mw0KTWF4Q2hhcnM9NDINCg0KW1Byb2dyZXNzXQ0KRW5hYmxlZD1UcnVlDQpYPTE2DQpZPTEwOA0KVz0zMjANCkg9Mw0KRm9udFNpemU9MA0KQ29sb3I9DQpBbGlnbj1BdXRvDQpaSW5kZXg9NA0KTWF4Q2hhcnM9MA0KDQpbQ29udHJvbHNdDQpFbmFibGVkPVRydWUNClg9MTMyDQpZPTExNg0KVz04OQ0KSD0yNg0KRm9udFNpemU9MA0KQ29sb3I9DQpBbGlnbj1BdXRvDQpaSW5kZXg9NQ0KTWF4Q2hhcnM9MA0KDQpbTXVzaWNCYXJzXQ0KRW5hYmxlZD1GYWxzZQ0KWD0xNg0KWT05Mg0KVz0zMjANCkg9MTYNCkZvbnRTaXplPTANCkNvbG9yPQ0KQWxpZ249QXV0bw0KWkluZGV4PTYNCk1heENoYXJzPTANCg=="
        };



        static string _dir;

        public static string Dir
        {
            get
            {
                if (_dir == null)
                {
                    _dir = EnsurePortable();
                    if (_dir == null) _dir = Ensure(Environment.SpecialFolder.ApplicationData);
                    if (_dir == null) _dir = Ensure(Environment.SpecialFolder.LocalApplicationData);
                    if (_dir == null) _dir = Path.Combine(Path.GetTempPath(), "AppleMusicCard");
                    try { if (!Directory.Exists(_dir)) Directory.CreateDirectory(_dir); } catch { }
                }
                return _dir;
            }
        }



        public static string ConfigPath
        {
            get { return Path.Combine(Dir, "config.ini"); }
        }

        /// <summary>Push the two CDP keys into the service that owns the port settings.</summary>
        void CdpProgress_Apply()
        {
            CdpBridge.Enabled = CdpProgress;
            CdpBridge.Port = CdpPort > 0 && CdpPort < 65536 ? CdpPort : 9222;
            CdpBridge.Apply();
        }

        /// <summary>
        /// Read the config, falling back to <c>config.ini.bak</c> when the main file is missing or
        /// truncated. A cut-off write used to make Load quietly return every default (all the
        /// user's appearance settings gone), so the previous copy is the safer answer.
        /// </summary>
        static bool _loadedFromBak;












        // ---- user presets -------------------------------------------------







        // ---- modulation matrix --------------------------------------------


        Reactor ReactorAt(int idx)
        {
            while (Reactors.Count <= idx) Reactors.Add(Reactor.Create("cover/offset"));
            return Reactors[idx];
        }






        /// <summary>
        /// Write the config through a temp file and swap it in, keeping the previous copy as
        /// <c>config.ini.bak</c>. The old plain <c>File.WriteAllText</c> could leave a half
        /// written file when the process died (or a scanner held the handle), and the next start
        /// then silently fell back to defaults - the user lost every appearance setting.
        /// </summary>

        static readonly object _saveLock = new object();
        static Timer _saveTimer;




    }
}
