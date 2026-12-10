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
    public class Config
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
        public bool KugouIni = true;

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
        /// <summary>Extra space between the content and the panel edge, in DIP. 0 keeps the
        /// panel hugging the module union, which is how every template before v0.5.9 was
        /// drawn; the value grows the panel outward on all four sides.</summary>
        public double BgMargin = 0;
        /// <summary>Hairline around the panel. Off draws no outline at all, which also stops
        /// the sub-pixel 1 px stroke from crawling while reactors rotate the card.</summary>
        public bool BgBorder = true;
        /// <summary>Outline stroke width in DIP (1..4). Drawn as an overlay inside the card so
        /// the layout (BorderThickness is a layout property) never moves.</summary>
        public double BgBorderWidth = 1;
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
        public bool ArtShadow = false;   // removed: kept only so old configs still parse
        /// <summary>Soft halo behind the text. Off by default (the card looks clean on dark
        /// wallpapers); turn it on when the desktop is light and white text disappears.</summary>
        public bool TextShadow;
        /// <summary>Colour of the bottom transport buttons ("" = built-in white).</summary>
        public string ControlsColor = "#FFC9CCD2";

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
        public string BarsAdaptMode = "";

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
        public double LyricScale = 1.05;
        public bool LyricScroll = true;
        public bool LyricMulti = false;
        public int LyricRows = LyricWindow.DefaultRows;
        public int LyricActiveRow = LyricWindow.DefaultActiveRow;
        public string LyricInactiveColor = "";
        public double LyricInactiveOpacity = 0.45;
        public double LyricActiveScale = 1.15;
        public double LyricLineGap = 4;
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
        public double BarsThickness = 5.0;     // bar width in DIP
        public double BarsLength = 300.0;      // module width in DIP
        public double BarsMaxHeight = 18.0;    // module height in DIP
        public double BarsMinHeight = 1.0;     // silent-line height in DIP, so the row never disappears
        public string BarsColor = "";          // "" = white; no longer follows the bar colours
        public double BarScale = 1.0;
        public string BarColor = "";
        public string BarFillColor = "";
        public double ArtSize = 96.0;

        // Cover grading. Everything is computed once per cover (192x192), never per frame, so these
        // cost exactly nothing while the card is running.
        public double ArtBrightness = 1.0;
        public double ArtContrast = 1.0;
        public double ArtWarmth = 0.0;   // -1 cool .. +1 warm
        public double ArtHue = 0.0;      // -180 .. +180 degrees
        public double ArtVignette = 0.0; // 0 .. 0.8
        public bool RadialOn = false;
        public bool RadialFollowSpin = true;
        public bool RadialInside = false;
        public double RadialLength = 26.0;
        public double RadialThickness = 2.0;
        public double RadialGap = 6.0;
        public double RadialGain = 1.0;
        public double RadialMinLength = 1.5;   // silent-line length in DIP
        public string RadialBandsMode = "mirror"; // bands64 | mirror | center
        public string RadialEdgeStyle = "top";    // top | bottom | topbottom | left | right | leftright
        public string RadialDualSymmetry = "mirror"; // mirror | center (dual-edge styles only)
        public bool RadialReverse = false;
        public string RadialColor = "#FFC9CCD2";
        public string RadialAdaptMode = "off";     // backdrop | cover | off
        public string RadialLight = "#FFFFFFFF";
        public string RadialDark = "#FF1B1B1F";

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
            "\u8001\u7248\u672C\u5E03\u5C40|Scale=0.73;Opacity=0.94;ClearBg=True;ArtSat=0.2;ArtBlackAlpha=1;ArtHiCut=0.08;ArtSpin=True;ArtShape=circle;ArtShadow=True;TextShadow=False;ControlsColor=#FFC9CCD2;TitleScale=1;ArtistScale=1;LyricScale=1.05;TitleColor=;ArtistColor=;LyricColor=;BarThickness=3;BarScale=1;BarColor=;BarFillColor=;ArtSize=96;ArtBrightness=1;ArtContrast=1;ArtWarmth=0;ArtHue=0;ArtVignette=0;ArtTint=False;ArtTintDark=#3A0A0A;ArtTintLight=#FFB4B4;ArtTintMix=1;BarsCount=0;BarsAttack=0.6;BarsRelease=0.4;BarsThickness=5;BarsLength=300;BarsMaxHeight=18;BarsColor=;ArtistMaxChars=15;Template=IyBMeXJpY2FyZCBjYXJkIGxheW91dA0KU2NoZW1hVmVyc2lvbj0yDQpDYXJkVz0wDQpUaXRsZUFydGlzdElubGluZT1UcnVlDQpDYXJkSD0wDQoNCltDb3Zlcl0NCkVuYWJsZWQ9VHJ1ZQ0KWD0zNTYNClk9NDANClc9OTYNCkg9OTYNCkZvbnRTaXplPTANCkNvbG9yPQ0KQWxpZ249QXV0bw0KWkluZGV4PTANCk1heENoYXJzPTANCg0KW1RpdGxlXQ0KRW5hYmxlZD1UcnVlDQpYPTQwDQpZPTQwDQpXPTMyMA0KSD0tMQ0KRm9udFNpemU9MA0KQ29sb3I9DQpBbGlnbj1SaWdodA0KWkluZGV4PTENCk1heENoYXJzPTM0DQoNCltBcnRpc3RdDQpFbmFibGVkPVRydWUNClg9MzINClk9MTAwDQpXPTIwMA0KSD0tMQ0KRm9udFNpemU9MA0KQ29sb3I9DQpBbGlnbj1SaWdodA0KWkluZGV4PTINCk1heENoYXJzPTE2DQoNCltMeXJpY3NdDQpFbmFibGVkPVRydWUNClg9MjQNClk9NjQNClc9MzIwDQpIPS0xDQpGb250U2l6ZT0wDQpDb2xvcj0NCkFsaWduPVJpZ2h0DQpaSW5kZXg9Mw0KTWF4Q2hhcnM9NDINCg0KW1Byb2dyZXNzXQ0KRW5hYmxlZD1UcnVlDQpYPTE2DQpZPTkyDQpXPTMyMA0KSD0zDQpGb250U2l6ZT0wDQpDb2xvcj0NCkFsaWduPUF1dG8NClpJbmRleD00DQpNYXhDaGFycz0wDQoNCltDb250cm9sc10NCkVuYWJsZWQ9VHJ1ZQ0KWD0yMzYNClk9MTAwDQpXPTEwMg0KSD0zMA0KRm9udFNpemU9MA0KQ29sb3I9DQpBbGlnbj1BdXRvDQpaSW5kZXg9NQ0KTWF4Q2hhcnM9MA0KDQpbTXVzaWNCYXJzXQ0KRW5hYmxlZD1GYWxzZQ0KWD0xMzANClk9MTAwDQpXPTMwMA0KSD0xOA0KRm9udFNpemU9MA0KQ29sb3I9DQpBbGlnbj1BdXRvDQpaSW5kZXg9Ng0KTWF4Q2hhcnM9MA0K",
            "\u9ED8\u8BA42|Scale=0.73;Opacity=0.94;ClearBg=True;ArtSat=0.2;ArtBlackAlpha=1;ArtHiCut=0.08;ArtSpin=True;ArtShape=circle;ArtShadow=True;TextShadow=False;ControlsColor=;TitleScale=1;ArtistScale=1;LyricScale=1;TitleColor=;ArtistColor=;LyricColor=;BarThickness=3;BarScale=1;BarColor=;BarFillColor=;ArtSize=100;ArtBrightness=1;ArtContrast=1;ArtWarmth=0;ArtHue=0;ArtVignette=0;ArtTint=False;ArtTintDark=#3A0A0A;ArtTintLight=#FFB4B4;ArtTintMix=1;BarsCount=0;BarsAttack=0.6;BarsRelease=0.4;BarsThickness=4;BarsLength=320;BarsMaxHeight=16;BarsColor=;ArtistMaxChars=15;Template=IyBMeXJpY2FyZCBjYXJkIGxheW91dA0KU2NoZW1hVmVyc2lvbj0yDQpDYXJkVz0wDQpUaXRsZUFydGlzdElubGluZT1UcnVlDQpDYXJkSD0wDQoNCltDb3Zlcl0NCkVuYWJsZWQ9VHJ1ZQ0KWD0zNTYNClk9MzINClc9OTYNCkg9OTYNCkZvbnRTaXplPTANCkNvbG9yPQ0KQWxpZ249QXV0bw0KWkluZGV4PTANCk1heENoYXJzPTANCg0KW1RpdGxlXQ0KRW5hYmxlZD1UcnVlDQpYPTQwDQpZPTMyDQpXPTMyMA0KSD0tMQ0KRm9udFNpemU9MA0KQ29sb3I9DQpBbGlnbj1SaWdodA0KWkluZGV4PTENCk1heENoYXJzPTM0DQoNCltBcnRpc3RdDQpFbmFibGVkPVRydWUNClg9MzINClk9MTAwDQpXPTIwMA0KSD0tMQ0KRm9udFNpemU9MA0KQ29sb3I9DQpBbGlnbj1SaWdodA0KWkluZGV4PTINCk1heENoYXJzPTE2DQoNCltMeXJpY3NdDQpFbmFibGVkPVRydWUNClg9MjgNClk9NTYNClc9MzIwDQpIPS0xDQpGb250U2l6ZT0wDQpDb2xvcj0NCkFsaWduPVJpZ2h0DQpaSW5kZXg9Mw0KTWF4Q2hhcnM9NDINCg0KW1Byb2dyZXNzXQ0KRW5hYmxlZD1UcnVlDQpYPTIwDQpZPTk2DQpXPTMyMA0KSD0zDQpGb250U2l6ZT0wDQpDb2xvcj0NCkFsaWduPUF1dG8NClpJbmRleD00DQpNYXhDaGFycz0wDQoNCltDb250cm9sc10NCkVuYWJsZWQ9VHJ1ZQ0KWD0yNDANClk9MTAwDQpXPTEwMg0KSD0zMA0KRm9udFNpemU9MA0KQ29sb3I9DQpBbGlnbj1BdXRvDQpaSW5kZXg9NQ0KTWF4Q2hhcnM9MA0KDQpbTXVzaWNCYXJzXQ0KRW5hYmxlZD1UcnVlDQpYPTI0DQpZPTc2DQpXPTMyMA0KSD0xNg0KRm9udFNpemU9MA0KQ29sb3I9DQpBbGlnbj1BdXRvDQpaSW5kZXg9Ng0KTWF4Q2hhcnM9MA0K",
            "\u9ED8\u8BA43|Scale=0.79;Opacity=0.94;ClearBg=True;ArtSat=0.2;ArtBlackAlpha=1;ArtHiCut=0.08;ArtSpin=True;ArtShape=square;ArtShadow=True;TextShadow=False;ControlsColor=;TitleScale=1;ArtistScale=1;LyricScale=1;TitleColor=;ArtistColor=;LyricColor=;BarThickness=3;BarScale=1;BarColor=;BarFillColor=;ArtSize=84;ArtBrightness=1;ArtContrast=1;ArtWarmth=0;ArtHue=0;ArtVignette=0;ArtTint=False;ArtTintDark=#3A0A0A;ArtTintLight=#FFB4B4;ArtTintMix=1;BarsCount=0;BarsAttack=0.6;BarsRelease=0.4;BarsThickness=5;BarsLength=290;BarsMaxHeight=16;BarsColor=;ArtistMaxChars=15;Template=IyBMeXJpY2FyZCBjYXJkIGxheW91dA0KU2NoZW1hVmVyc2lvbj0yDQpDYXJkVz0wDQpUaXRsZUFydGlzdElubGluZT1GYWxzZQ0KQ2FyZEg9MA0KDQpbQ292ZXJdDQpFbmFibGVkPVRydWUNClg9MzQwDQpZPTIwDQpXPTg0DQpIPTg0DQpGb250U2l6ZT0wDQpDb2xvcj0NCkFsaWduPUF1dG8NClpJbmRleD0wDQpNYXhDaGFycz0wDQoNCltUaXRsZV0NCkVuYWJsZWQ9VHJ1ZQ0KWD0xNg0KWT0yMA0KVz0zMjANCkg9LTENCkZvbnRTaXplPTANCkNvbG9yPQ0KQWxpZ249TGVmdA0KWkluZGV4PTENCk1heENoYXJzPTM0DQoNCltBcnRpc3RdDQpFbmFibGVkPVRydWUNClg9MTYNClk9NDgNClc9MjAwDQpIPS0xDQpGb250U2l6ZT0wDQpDb2xvcj0NCkFsaWduPUxlZnQNClpJbmRleD0yDQpNYXhDaGFycz00Mg0KDQpbTHlyaWNzXQ0KRW5hYmxlZD1UcnVlDQpYPTE2DQpZPTY4DQpXPTMyMA0KSD0tMQ0KRm9udFNpemU9MA0KQ29sb3I9DQpBbGlnbj1MZWZ0DQpaSW5kZXg9Mw0KTWF4Q2hhcnM9NDINCg0KW1Byb2dyZXNzXQ0KRW5hYmxlZD1UcnVlDQpYPTE2DQpZPTkyDQpXPTMyMA0KSD0zDQpGb250U2l6ZT0wDQpDb2xvcj0NCkFsaWduPUF1dG8NClpJbmRleD00DQpNYXhDaGFycz0wDQoNCltDb250cm9sc10NCkVuYWJsZWQ9VHJ1ZQ0KWD0xNg0KWT0xMDANClc9MTAyDQpIPTMwDQpGb250U2l6ZT0wDQpDb2xvcj0NCkFsaWduPUF1dG8NClpJbmRleD01DQpNYXhDaGFycz0wDQoNCltNdXNpY0JhcnNdDQpFbmFibGVkPVRydWUNClg9MTIwDQpZPTEwMA0KVz0zMDANCkg9MTgNCkZvbnRTaXplPTANCkNvbG9yPQ0KQWxpZ249QXV0bw0KWkluZGV4PTYNCk1heENoYXJzPTANCg=="
        };

        // Give a brand-new install the two presets above. Only called when there is no
        // config.ini at all, so someone who clears the list keeps it cleared.
        void SeedBuiltInPresets()
        {
            foreach (string line in BuiltInPresets)
            {
                int bar = line.IndexOf('|');
                if (bar <= 0) continue;
                var p = new LookPreset();
                p.Name = line.Substring(0, bar);
                p.Data = line.Substring(bar + 1);
                Presets.Add(p);
            }
        }

        // restore every appearance / behaviour value to the tuned defaults (position is kept)
        public void ResetLookDefaults()
        {
            Scale = 0.73;
            Opacity = 0.94;
            ClearBg = true;
            BgMargin = 0;
            BgBorder = true;
            BgBorderWidth = 1;
            BgOpacity = 238.0 / 255.0;
            BgSource = "art";
            BgColor = "";
            BgGradColor = "";
            BgGradAngle = 45;
            BgFollow = 1.0;
            BgRadius = 18;
            ArtSpin = true;
            ArtShape = "circle";
            ArtShadow = false;
            TextShadow = false;
            ControlsColor = "#FFC9CCD2";
            AdaptTitle = false;
            AdaptArtist = false;
            AdaptLyric = false;
            AdaptBar = false;
            AdaptBtn = false;
            AdaptBars = false;
            BarsAdaptMode = "off";
            TitleLight = "#FF1B1B1F"; TitleDark = "#FFFFFFFF";
            ArtistLight = "#FF1B1B1F"; ArtistDark = "#FFFFFFFF";
            LyricLight = "#FF1B1B1F"; LyricDark = "#FFFFFFFF";
            BarFillLight = "#FF4A4F57"; BarFillDark = "#FFFFFFFF";
            BarTrackLight = ""; BarTrackDark = "";
            ControlsLight = "#FF1B1B1F"; ControlsDark = "#FFFFFFFF";
            BarsLight = "#FF1B1B1F"; BarsDark = "#FFFFFFFF";
            ArtSat = 0.2;
            ArtBlur = 0.0;
            ArtBlackAlpha = 1.0;
            ArtHiCut = 0.08;
            TitleScale = 1.0;
            ArtistScale = 1.0;
            LyricScale = 1.05;
            LyricScroll = true;
            LyricMulti = false;
            LyricRows = LyricWindow.DefaultRows;
            LyricActiveRow = LyricWindow.DefaultActiveRow;
            LyricInactiveColor = "";
            LyricInactiveOpacity = 0.45;
            LyricActiveScale = 1.15;
            LyricLineGap = 4;
            TitleWeight = 600;
            ArtistWeight = 400;
            LyricWeight = 400;
            TitleFont = "";
            ArtistFont = "";
            LyricFont = "";
            TitleGradient = false; TitleGradientColor = ""; TitleGradientAngle = 0;
            ArtistGradient = false; ArtistGradientColor = ""; ArtistGradientAngle = 0;
            LyricGradient = false; LyricGradientColor = ""; LyricGradientAngle = 0;
            TitleColor = "";
            ArtistColor = "";
            LyricColor = "";
            BarThickness = 3.0;
            BarsGradient = false;
            BarsColor2 = "";
            ProgressBarStyle = "line";
            ProgressBarRadius = 0.0;
            BarScale = 1.0;
            BarColor = "";
            BarFillColor = "";
            ArtSize = 96.0;
            ArtBrightness = 1.0;
            ArtContrast = 1.0;
            ArtWarmth = 0.0;
            ArtHue = 0.0;
            ArtVignette = 0.0;
            RadialOn = false;
            RadialFollowSpin = true;
            RadialInside = false;
            RadialLength = 26.0;
            RadialThickness = 2.0;
            RadialGap = 6.0;
            RadialGain = 1.0;
            RadialMinLength = 1.5;
            RadialBandsMode = "mirror";
            RadialEdgeStyle = "top";
            RadialDualSymmetry = "mirror";
            RadialReverse = false;
            RadialColor = "#FFC9CCD2";
            RadialAdaptMode = "off";
            RadialLight = "#FFFFFFFF";
            RadialDark = "#FF1B1B1F";
            ArtTint = false;
            ArtTintDark = "#3A0A0A";
            ArtTintLight = "#FFB4B4";
            ArtTintMix = 1.0;
            ArtistMaxChars = 15;
            BarsCount = 0;
            BarsAttack = 0.6;
            BarsRelease = 0.4;
            BarsThickness = 5.0;
            BarsLength = 300.0;
            BarsMaxHeight = 18.0;
            BarsMinHeight = 1.0;
            BarsColor = "";
        }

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

        // Portable first: keep config + lyric cache next to the exe.
        static string EnsurePortable()
        {
            try
            {
                string exe = System.Reflection.Assembly.GetExecutingAssembly().Location;
                if (string.IsNullOrEmpty(exe)) return null;
                string root = Path.GetDirectoryName(exe);
                if (string.IsNullOrEmpty(root)) return null;
                string d = Path.Combine(root, "data");
                if (!Directory.Exists(d)) Directory.CreateDirectory(d);
                string probe = Path.Combine(d, ".write-test");
                File.WriteAllText(probe, "1");
                File.Delete(probe);
                return d;
            }
            catch { return null; }
        }

        static string Ensure(Environment.SpecialFolder kind)
        {
            try
            {
                string root = Environment.GetFolderPath(kind);
                if (string.IsNullOrEmpty(root)) return null;
                string d = Path.Combine(root, "AppleMusicCard");
                if (!Directory.Exists(d)) Directory.CreateDirectory(d);
                return d;
            }
            catch { return null; }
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

        static string[] ReadConfigLines()
        {
            bool usedBackup;
            string[] lines = ConfigStore.ReadConfig(ConfigPath, out usedBackup);
            if (usedBackup)
            {
                _loadedFromBak = true;
                LyricsService.Log("config damaged, restored from config.ini.bak");
            }
            return lines;
        }

        public static Config Load()
        {
            var c = new Config();
            try
            {
                if (!File.Exists(ConfigPath) && !File.Exists(ConfigPath + ".bak"))
                {
                    c.SeedBuiltInPresets();
                    PresetSeed.Apply(c);
                    c.FinishReactors();
                    c.ClampAll();
                    c.Save();          // write the seeds out, so the presets exist before the first edit
                    return c;
                }
                foreach (string raw in ReadConfigLines())
                {
                    string k, v;
                    if (!ConfigStore.TryParse(raw, out k, out v)) continue;
                    if (k.StartsWith("MotionPreset", StringComparison.Ordinal))
                    {
                        if (!string.Equals(k, "MotionPresetCount", StringComparison.Ordinal))
                        {
                            int bar = v.IndexOf('|');
                            var mp = new MotionPreset();
                            if (bar > 0) { mp.Name = v.Substring(0, bar).Trim(); mp.Data = v.Substring(bar + 1); }
                            else { mp.Name = v.Trim(); }
                            if (mp.Name.Length > 0) c.MotionPresets.Add(mp);
                        }
                        continue;
                    }
                    if (k == "PresetSeedRev")
                    {
                        c.ApplyKey(k, v);
                        continue;
                    }
                    if (k.StartsWith("Preset"))
                    {
                        int bar = v.IndexOf('|');
                        var p = new LookPreset();
                        if (bar > 0) { p.Name = v.Substring(0, bar).Trim(); p.Data = v.Substring(bar + 1); }
                        else { p.Name = v.Trim(); }
                        if (p.Name.Length > 0) c.Presets.Add(p);
                        continue;
                    }
                    c.ApplyKey(k, v);
                    continue;
                }
            }
            catch { }
            bool presetSeeded = PresetSeed.Apply(c);
            bool hadReactors = c._reactorConfigured;
            c.FinishReactors();
            c.ClampAll();
            c.PinFollowedColours();
            // We booted on the backup because the main file was cut short. Write the recovered
            // settings back out now, otherwise the damaged file stays behind and every launch
            // pays the fallback again.
            if (_loadedFromBak)
            {
                _loadedFromBak = false;
                c.Save();
            }
            TtmlSource.Enabled = c.TtmlLyrics || c.LyricScroll;
            c.CdpProgress_Apply();
            // 0.4.8: builds before c1325dd cached "no lyrics" even when the fetch died on the
            // wire. Those markers survive the upgrade and keep locking songs for six hours,
            // so clear them once per build stamp.
            if (c.MissPurge != "0.4.8")
            {
                c.MissPurge = "0.4.8";
                int purged = LyricsService.PurgeMisses();
                if (purged > 0) LyricsService.Log("purged " + purged + " stale no-lyrics markers");
                c.Save();
            }
            // Persist the one-time migration so the next launch reads Reactor keys instead of
            // re-deriving the same two rows from the legacy Bass* values.
            if (!hadReactors) c.Save();
            if (presetSeeded) c.Save();
            return c;
        }

        /// <summary>
        /// Both keys behind the "follow" rules used to be derived from another colour: the transport
        /// row borrowed the lyric colour, the spectrum borrowed the bar colours. That coupling is
        /// gone, but an old config that never set the key would jump to white — so freeze the value
        /// it has been showing into its own key, once, and save.
        /// </summary>
        void PinFollowedColours()
        {
            bool dirty = false;
            if (string.IsNullOrEmpty(ControlsColor) && !string.IsNullOrEmpty(LyricColor))
            {
                ControlsColor = LyricColor;
                dirty = true;
            }
            if (string.IsNullOrEmpty(BarsColor))
            {
                if (!string.IsNullOrEmpty(BarFillColor)) { BarsColor = BarFillColor; dirty = true; }
                else if (!string.IsNullOrEmpty(BarColor)) { BarsColor = Dim(BarColor, 0.8); dirty = true; }
            }
            if (dirty) Save();
        }

        /// <summary>Records (or clears) a per-song offset and the name used by the list window.</summary>
        public void SetSongOffset(string songKey, string displayName, double value)
        {
            if (string.IsNullOrEmpty(songKey)) return;
            if (Math.Abs(value) <= 0.001) { SongOffsets.Remove(songKey); SongNames.Remove(songKey); return; }
            SongOffsets[songKey] = value;
            if (!string.IsNullOrEmpty(displayName)) SongNames[songKey] = displayName;
        }

        public void ForgetSongOffset(string songKey)
        {
            if (string.IsNullOrEmpty(songKey)) return;
            SongOffsets.Remove(songKey);
            SongNames.Remove(songKey);
        }

        public void ForgetAllSongOffsets()
        {
            SongOffsets.Clear();
            SongNames.Clear();
        }

        public string SongNameFor(string songKey)
        {
            string n;
            if (!string.IsNullOrEmpty(songKey) && SongNames.TryGetValue(songKey, out n) && !string.IsNullOrEmpty(n)) return n;
            return songKey ?? "";
        }

        /// <summary>Offset that applies to one song (0 when the song was never tuned).</summary>
        public double SongOffsetFor(string songKey)
        {
            double v;
            if (!string.IsNullOrEmpty(songKey) && SongOffsets.TryGetValue(songKey, out v)) return v;
            return 0.0;
        }

        /// <summary>Stable short key for a song; FNV-1a over UTF-8 so it never depends on culture.</summary>
        public static string SongKey(string aumid, string title, string artist)
        {
            string raw = (aumid ?? "") + "|" + (title ?? "") + "|" + (artist ?? "");
            uint h = 2166136261u;
            byte[] bytes = System.Text.Encoding.UTF8.GetBytes(raw);
            for (int i = 0; i < bytes.Length; i++) { h ^= bytes[i]; h *= 16777619u; }
            return h.ToString("x8");
        }

        /// <summary>Darkens "#RRGGBB" by k; returns the input untouched when it is not a plain hex colour.</summary>
        static string Dim(string hex, double k)
        {
            if (string.IsNullOrEmpty(hex) || hex.Length != 7 || hex[0] != '#') return hex;
            int r, g, b;
            if (!int.TryParse(hex.Substring(1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out r)) return hex;
            if (!int.TryParse(hex.Substring(3, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out g)) return hex;
            if (!int.TryParse(hex.Substring(5, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out b)) return hex;
            return "#" + ((int)(r * k)).ToString("X2") + ((int)(g * k)).ToString("X2") + ((int)(b * k)).ToString("X2");
        }

        void ApplyKey(string k, string v)
        {
                    if (k != null && k.StartsWith("Reactor", StringComparison.OrdinalIgnoreCase))
                    {
                        ApplyReactorKey(k, v);
                        return;
                    }
                    if (k != null && k.StartsWith("SongName.", StringComparison.OrdinalIgnoreCase))
                    {
                        if (!string.IsNullOrEmpty(v)) SongNames[k.Substring("SongName.".Length)] = v;
                        return;
                    }
                    if (k != null && k.StartsWith("SongOffset.", StringComparison.OrdinalIgnoreCase))
                    {
                        double sd;
                        if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out sd) && Math.Abs(sd) > 0.001)
                            SongOffsets[k.Substring("SongOffset.".Length)] = sd;
                        return;
                    }
                    if (k != null && k.StartsWith("PlayerPath.", StringComparison.OrdinalIgnoreCase))
                    {
                        Players.LearnPath(k.Substring("PlayerPath.".Length), v);
                        return;
                    }
                    double d;
                    bool b;
                    int n;
                    switch (k)
                    {
                        case "Left": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) Left = d; break;
                        case "Top": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) Top = d; break;
                        case "Scale": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) Scale = d; break;
                        case "Opacity": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) Opacity = d; break;
                        case "LyricOffset": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) LyricOffset = d; break;
                        case "SongOffsetOn": SongOffsetOn = !(string.Equals(v, "False", StringComparison.OrdinalIgnoreCase) || string.Equals(v, "0", StringComparison.Ordinal)); break;
                        // Only two states exist; anything else (missing, garbage) means 60.
                        case "FrameCap": if (int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out n) && n < 45) FrameCap = 30; else FrameCap = 60; break;
                        case "ClickThrough":
                            if (bool.TryParse(v, out b)) { ClickThrough = b; if (b && ClickThroughMode == "off") ClickThroughMode = "full"; }
                            break;
                        case "NetEaseWindowMode":
                            if (bool.TryParse(v, out b)) NetEaseWindowMode = b;
                            SmtcService.WindowMode = NetEaseWindowMode;
                            break;
                        case "TtmlLyrics":
                            if (bool.TryParse(v, out b)) TtmlLyrics = b;
                            TtmlSource.Enabled = TtmlLyrics;
                            break;
                        case "KugouIni":
                            if (bool.TryParse(v, out b)) KugouIni = b;
                            SmtcService.KugouIni = KugouIni;
                            break;

                        case "AudioProbe":
                            if (bool.TryParse(v, out b)) AudioProbe = b;
                            break;
                        case "AudioGate":
                            if (bool.TryParse(v, out b)) AudioGate = b;
                            break;
                        case "FirstRunShown":
                            if (bool.TryParse(v, out b)) FirstRunShown = b;
                            break;
                        case "MissPurge":
                            MissPurge = v ?? "";
                            break;
                        case "CdpProgress":
                            if (bool.TryParse(v, out b)) CdpProgress = b;
                            CdpProgress_Apply();
                            break;
                        case "CdpPort":
                            if (int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) CdpPort = n;
                            CdpProgress_Apply();
                            break;
                        case "HideFullscreen":
                            if (bool.TryParse(v, out b)) HideFullscreen = b;
                            break;
                        case "HidePaused":
                            if (bool.TryParse(v, out b)) HidePaused = b;
                            break;
                        case "ClickThroughMode":
                            if (v == "off" || v == "full" || v == "transport") ClickThroughMode = v;
                            break;
                        case "WheelAction":
                            if (v == "scale" || v == "volume" || v == "off") WheelAction = v;
                            break;
                        // legacy: "Locked=..." only disabled dragging; ignore it so old files
                        // do not silently turn the card into a non-interactive overlay.
                        case "Locked": break;
                        case "AutoStart": if (bool.TryParse(v, out b)) AutoStart = b; break;
                        case "AutoCheckUpdate": if (bool.TryParse(v, out b)) AutoCheckUpdate = b; break;
                        case "SkippedVersion": SkippedVersion = v; break;
                        case "AutoCleanCache": if (bool.TryParse(v, out b)) AutoCleanCache = b; break;
                        case "CacheCleanDays": if (int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) CacheCleanDays = n; break;
                        case "CacheMaxMb":
                            // 0 = no cap; anything else is clamped to a sane 10..500 MB so a typo
                            // cannot wipe the cache on every start.
                            if (int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out n))
                                CacheMaxMb = n <= 0 ? 0 : Math.Max(10, Math.Min(500, n));
                            break;
                        case "LastCacheClean": LastCacheClean = v; break;
                        case "ListenAll": if (bool.TryParse(v, out b)) ListenAll = b; break;
                        case "BoundPlayers":
                            BoundConfigured = true;
                            BoundPlayers.Clear();
                            if (!string.IsNullOrEmpty(v))
                            {
                                string[] parts = v.Split(new char[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
                                for (int i = 0; i < parts.Length; i++)
                                {
                                    string one = parts[i].Trim();
                                    // A plain key is only meaningful while that player is still in
                                    // the built-in table. Dropping stale ones here is what keeps a
                                    // removed player (AIMP, foobar2000 ...) from lingering as a
                                    // ghost "custom" row after an upgrade. aumid:/exe: entries are
                                    // the user's own and always survive.
                                    if (one.Length == 0) continue;
                                    if (one.StartsWith(Players.AumidPrefix, StringComparison.Ordinal) ||
                                        one.StartsWith(Players.ExePrefix, StringComparison.Ordinal))
                                    {
                                        BoundPlayers.Add(one);
                                        continue;
                                    }
                                    if (Players.ByKey(one) != null) BoundPlayers.Add(one);
                                    else { Pruned = true; LyricsService.Log("config: dropped retired player binding " + one); }
                                }
                            }
                            break;
                        case "ClearBg": if (bool.TryParse(v, out b)) ClearBg = b; break;
                        case "BgMargin":
                            if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d))
                                BgMargin = Math.Max(0.0, Math.Min(40.0, d));
                            break;
                        case "BgBorder": if (bool.TryParse(v, out b)) BgBorder = b; break;
                        case "BgBorderWidth":
                            if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d))
                                BgBorderWidth = Math.Max(1.0, Math.Min(4.0, d));
                            break;
                        case "BgOpacity":
                            if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d))
                                BgOpacity = Math.Max(0.0, Math.Min(1.0, d));
                            break;
                        case "BgSource":
                            BgSource = (v == "solid" || v == "gradient") ? v : "art";
                            break;
                        case "BgColor": BgColor = v ?? ""; break;
                        case "BgGradColor": BgGradColor = v ?? ""; break;
                        case "BgGradAngle":
                            if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d))
                                BgGradAngle = Math.Max(0, Math.Min(360, d));
                            break;
                        case "BgFollow":
                            if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d))
                                BgFollow = Math.Max(0.0, Math.Min(1.0, d));
                            break;
                        case "BgRadius":
                            if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d))
                                BgRadius = Math.Max(0.0, Math.Min(40.0, d));
                            break;
                        case "ArtSat": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) ArtSat = d; break;
                        case "BassReact": BassReact = (v == "True" || v == "true" || v == "1"); break;
                        case "MotionEnabled": MotionEnabled = (v == "True" || v == "true" || v == "1"); break;
                        case "PresetSeedRev":
                            {
                                int rev;
                                if (int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out rev)) PresetSeedRevision = rev;
                            }
                            break;
                        case "BassGain": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) BassGain = d; break;
                        case "BassAttack": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) BassAttack = d; break;
                        case "BassRelease": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) BassRelease = d; break;
                        case "BassFreq": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) BassFreq = d; break;
                        case "BassZeta": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) BassZeta = d; break;
                        case "BassOffset": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) BassOffset = d; break;
                        case "BassScale": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) BassScale = d; break;
                        case "BassPreset": if (int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) BassPreset = n; break;
                        case "ArtBlur": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) ArtBlur = d; break;
                        case "ArtBlackAlpha": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) ArtBlackAlpha = d; break;
                        case "ArtHiCut": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) ArtHiCut = d; break;
                        case "ArtSpin": if (bool.TryParse(v, out b)) ArtSpin = b; break;
                        case "ArtShape":
                            ArtShape = string.Equals(v, "square", StringComparison.OrdinalIgnoreCase) ? "square" : "circle";
                            break;
                        case "ArtShadow": if (bool.TryParse(v, out b)) ArtShadow = b; break;
                        case "TextShadow": if (bool.TryParse(v, out b)) TextShadow = b; break;
                        case "ControlsColor": ControlsColor = v; break;
                        case "Lang":
                            {
                                string lv = (v ?? "").Trim().ToLowerInvariant();
                                if (lv == "zh" || lv == "cn" || lv == "1") Lang = 1;
                                else if (lv == "en" || lv == "2") Lang = 2;
                                else Lang = 0;
                            }
                            break;
                        case "TitleScale": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) TitleScale = d; break;
                        case "TitleWeight": if (int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) TitleWeight = n; break;
                        case "ArtistWeight": if (int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) ArtistWeight = n; break;
                        case "LyricWeight": if (int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) LyricWeight = n; break;
                        case "TitleFont": TitleFont = v ?? ""; break;
                        case "ArtistFont": ArtistFont = v ?? ""; break;
                        case "LyricFont": LyricFont = v ?? ""; break;
                        case "TitleGradient": if (bool.TryParse(v, out b)) TitleGradient = b; break;
                        case "ArtistGradient": if (bool.TryParse(v, out b)) ArtistGradient = b; break;
                        case "LyricGradient": if (bool.TryParse(v, out b)) LyricGradient = b; break;
                        case "TitleGradientColor": TitleGradientColor = v ?? ""; break;
                        case "ArtistGradientColor": ArtistGradientColor = v ?? ""; break;
                        case "LyricGradientColor": LyricGradientColor = v ?? ""; break;
                        case "TitleGradientAngle": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) TitleGradientAngle = d; break;
                        case "ArtistGradientAngle": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) ArtistGradientAngle = d; break;
                        case "LyricGradientAngle": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) LyricGradientAngle = d; break;
                        case "ArtistScale": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) ArtistScale = d; break;
                        case "LyricScale": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) LyricScale = d; break;
                        case "LyricScroll": LyricScroll = v == "True" || v == "true" || v == "1"; break;
                        case "LyricMulti": LyricMulti = v == "True" || v == "true" || v == "1"; break;
                        case "LyricRows": if (int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) LyricRows = n; break;
                        case "LyricActiveRow": if (int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) LyricActiveRow = n; break;
                        case "LyricInactiveColor": LyricInactiveColor = v; break;
                        case "LyricInactiveOpacity": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) LyricInactiveOpacity = d; break;
                        case "LyricActiveScale": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) LyricActiveScale = d; break;
                        case "LyricLineGap": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) LyricLineGap = d; break;
                        case "TitleColor": TitleColor = v; break;
                        case "ArtistColor": ArtistColor = v; break;
                        case "LyricColor": LyricColor = v; break;
                        case "BarsCount": { int bn; if (int.TryParse(v, out bn)) BarsCount = bn; } break;
                        case "BarsAttack": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) BarsAttack = d; break;
                        case "BarsRelease": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) BarsRelease = d; break;
                        case "BarsThickness": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) BarsThickness = d; break;
                        case "BarsLength": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) BarsLength = d; break;
                        case "BarsMaxHeight": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) BarsMaxHeight = d; break;
                        case "BarsMinHeight": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) BarsMinHeight = d; break;
                        case "BarsColor": BarsColor = v; break;
                        case "AdaptTitle": if (bool.TryParse(v, out b)) AdaptTitle = b; break;
                        case "AdaptArtist": if (bool.TryParse(v, out b)) AdaptArtist = b; break;
                        case "AdaptLyric": if (bool.TryParse(v, out b)) AdaptLyric = b; break;
                        case "AdaptBar": if (bool.TryParse(v, out b)) AdaptBar = b; break;
                        case "AdaptBtn": if (bool.TryParse(v, out b)) AdaptBtn = b; break;
                        case "AdaptBars":
                            if (bool.TryParse(v, out b)) AdaptBars = b;
                            if (string.IsNullOrEmpty(BarsAdaptMode)) BarsAdaptMode = b ? "backdrop" : "off";
                            break;
                        case "BarsAdaptMode":
                            BarsAdaptMode = v;
                            if (BarsAdaptMode != "backdrop" && BarsAdaptMode != "cover") BarsAdaptMode = "off";
                            AdaptBars = BarsAdaptMode != "off";
                            break;
                        case "TitleLight": TitleLight = v; break;
                        case "TitleDark": TitleDark = v; break;
                        case "ArtistLight": ArtistLight = v; break;
                        case "ArtistDark": ArtistDark = v; break;
                        case "LyricLight": LyricLight = v; break;
                        case "LyricDark": LyricDark = v; break;
                        case "BarFillLight": BarFillLight = v; break;
                        case "BarFillDark": BarFillDark = v; break;
                        case "BarTrackLight": BarTrackLight = v; break;
                        case "BarTrackDark": BarTrackDark = v; break;
                        case "ControlsLight": ControlsLight = v; break;
                        case "ControlsDark": ControlsDark = v; break;
                        case "BarsLight": BarsLight = v; break;
                        case "BarsDark": BarsDark = v; break;
                case "BarThickness": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) BarThickness = d; break;
                case "BarsGradient": if (bool.TryParse(v, out b)) BarsGradient = b; break;
                case "BarsColor2": BarsColor2 = v; break;
                case "ProgressBarStyle": ProgressBarStyle = ProgressBar.Normalize(v); break;
                case "ProgressBarRadius": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) ProgressBarRadius = d; break;
                        case "BarScale": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) BarScale = d; break;
                        case "BarColor": BarColor = v; break;
                        case "BarFillColor": BarFillColor = v; break;
                        case "ArtSize": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) ArtSize = d; break;
                        case "ArtBrightness": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) ArtBrightness = d; break;
                        case "ArtContrast": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) ArtContrast = d; break;
                        case "ArtWarmth": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) ArtWarmth = d; break;
                        case "ArtHue": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) ArtHue = d; break;
                        case "ArtVignette": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) ArtVignette = d; break;
                        case "RadialOn": if (bool.TryParse(v, out b)) RadialOn = b; break;
                        case "RadialFollowSpin": if (bool.TryParse(v, out b)) RadialFollowSpin = b; break;
                        case "RadialInside": if (bool.TryParse(v, out b)) RadialInside = b; break;
                        case "RadialLength": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) RadialLength = d; break;
                        case "RadialThickness": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) RadialThickness = d; break;
                        case "RadialGap": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) RadialGap = d; break;
                        case "RadialGain": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) RadialGain = d; break;
                        case "RadialMinLength": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) RadialMinLength = d; break;
                        case "RadialBandsMode": RadialBandsMode = v; break;
                        case "RadialEdgeStyle": RadialEdgeStyle = v; break;
                        case "RadialDualSymmetry": RadialDualSymmetry = v; break;
                        case "RadialReverse": if (bool.TryParse(v, out b)) RadialReverse = b; break;
                        case "RadialColor": RadialColor = v; break;
                        case "RadialAdaptMode": RadialAdaptMode = v; break;
                        case "RadialLight": RadialLight = v; break;
                        case "RadialDark": RadialDark = v; break;
                        case "ArtTint": if (bool.TryParse(v, out b)) ArtTint = b; break;
                        case "ArtTintDark": ArtTintDark = v; break;
                        case "ArtTintLight": ArtTintLight = v; break;
                        case "ArtTintMix": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) ArtTintMix = d; break;
                        case "ArtistMaxChars": if (int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) ArtistMaxChars = n; break;

                    }
        }

        // ---- user presets -------------------------------------------------

        public System.Collections.Generic.List<string> LookPairs()
        {
            var l = new System.Collections.Generic.List<string>();
            l.Add("Scale=" + Scale.ToString("0.###", CultureInfo.InvariantCulture));
            l.Add("Opacity=" + Opacity.ToString("0.###", CultureInfo.InvariantCulture));
            l.Add("ClearBg=" + ClearBg);
            l.Add("BgMargin=" + BgMargin.ToString("0.###", CultureInfo.InvariantCulture));
            l.Add("BgBorder=" + BgBorder);
            l.Add("BgBorderWidth=" + BgBorderWidth.ToString("0.###", CultureInfo.InvariantCulture));
            l.Add("BgOpacity=" + BgOpacity.ToString("0.####", CultureInfo.InvariantCulture));
            l.Add("BgSource=" + BgSource);
            l.Add("BgColor=" + BgColor);
            l.Add("BgGradColor=" + BgGradColor);
            l.Add("BgGradAngle=" + BgGradAngle.ToString("0.###", CultureInfo.InvariantCulture));
            l.Add("BgFollow=" + BgFollow.ToString("0.###", CultureInfo.InvariantCulture));
            l.Add("BgRadius=" + BgRadius.ToString("0.###", CultureInfo.InvariantCulture));
            l.Add("ArtSat=" + ArtSat.ToString("0.###", CultureInfo.InvariantCulture));
            l.Add("ArtBlur=" + ArtBlur.ToString("0.###", CultureInfo.InvariantCulture));
            l.Add("ArtBlackAlpha=" + ArtBlackAlpha.ToString("0.###", CultureInfo.InvariantCulture));
            l.Add("ArtHiCut=" + ArtHiCut.ToString("0.###", CultureInfo.InvariantCulture));
            l.Add("ArtSpin=" + ArtSpin);
            l.Add("ArtShape=" + ArtShape);
            l.Add("ArtShadow=" + ArtShadow);
            l.Add("TextShadow=" + TextShadow);
            l.Add("ControlsColor=" + ControlsColor);
            l.Add("AdaptTitle=" + AdaptTitle);
            l.Add("AdaptArtist=" + AdaptArtist);
            l.Add("AdaptLyric=" + AdaptLyric);
            l.Add("AdaptBar=" + AdaptBar);
            l.Add("AdaptBtn=" + AdaptBtn);
            l.Add("AdaptBars=" + AdaptBars);
            l.Add("BarsAdaptMode=" + BarsAdaptMode);
            l.Add("TitleLight=" + TitleLight);
            l.Add("TitleDark=" + TitleDark);
            l.Add("ArtistLight=" + ArtistLight);
            l.Add("ArtistDark=" + ArtistDark);
            l.Add("LyricLight=" + LyricLight);
            l.Add("LyricDark=" + LyricDark);
            l.Add("BarFillLight=" + BarFillLight);
            l.Add("BarFillDark=" + BarFillDark);
            l.Add("BarTrackLight=" + BarTrackLight);
            l.Add("BarTrackDark=" + BarTrackDark);
            l.Add("ControlsLight=" + ControlsLight);
            l.Add("ControlsDark=" + ControlsDark);
            l.Add("BarsLight=" + BarsLight);
            l.Add("BarsDark=" + BarsDark);
            l.Add("TitleScale=" + TitleScale.ToString("0.###", CultureInfo.InvariantCulture));
            l.Add("ArtistScale=" + ArtistScale.ToString("0.###", CultureInfo.InvariantCulture));
            l.Add("LyricScale=" + LyricScale.ToString("0.###", CultureInfo.InvariantCulture));
            l.Add("LyricScroll=" + (LyricScroll ? "True" : "False"));
            l.Add("LyricMulti=" + (LyricMulti ? "True" : "False"));
            l.Add("LyricRows=" + LyricRows.ToString(CultureInfo.InvariantCulture));
            l.Add("LyricActiveRow=" + LyricActiveRow.ToString(CultureInfo.InvariantCulture));
            l.Add("LyricInactiveColor=" + LyricInactiveColor);
            l.Add("LyricInactiveOpacity=" + LyricInactiveOpacity.ToString("0.###", CultureInfo.InvariantCulture));
            l.Add("LyricActiveScale=" + LyricActiveScale.ToString("0.###", CultureInfo.InvariantCulture));
            l.Add("LyricLineGap=" + LyricLineGap.ToString("0.###", CultureInfo.InvariantCulture));
            l.Add("TitleWeight=" + TitleWeight.ToString(CultureInfo.InvariantCulture));
            l.Add("ArtistWeight=" + ArtistWeight.ToString(CultureInfo.InvariantCulture));
            l.Add("LyricWeight=" + LyricWeight.ToString(CultureInfo.InvariantCulture));
            l.Add("TitleFont=" + TitleFont);
            l.Add("ArtistFont=" + ArtistFont);
            l.Add("LyricFont=" + LyricFont);
            l.Add("TitleGradient=" + (TitleGradient ? "True" : "False"));
            l.Add("ArtistGradient=" + (ArtistGradient ? "True" : "False"));
            l.Add("LyricGradient=" + (LyricGradient ? "True" : "False"));
            l.Add("TitleGradientColor=" + TitleGradientColor);
            l.Add("ArtistGradientColor=" + ArtistGradientColor);
            l.Add("LyricGradientColor=" + LyricGradientColor);
            l.Add("TitleGradientAngle=" + TitleGradientAngle.ToString("0.###", CultureInfo.InvariantCulture));
            l.Add("ArtistGradientAngle=" + ArtistGradientAngle.ToString("0.###", CultureInfo.InvariantCulture));
            l.Add("LyricGradientAngle=" + LyricGradientAngle.ToString("0.###", CultureInfo.InvariantCulture));
            l.Add("TitleColor=" + TitleColor);
            l.Add("ArtistColor=" + ArtistColor);
            l.Add("LyricColor=" + LyricColor);
            l.Add("BarThickness=" + BarThickness.ToString("0.###", CultureInfo.InvariantCulture));
            l.Add("BarsGradient=" + (BarsGradient ? "True" : "False"));
            l.Add("BarsColor2=" + (BarsColor2 ?? ""));
            l.Add("ProgressBarStyle=" + ProgressBar.Normalize(ProgressBarStyle));
            l.Add("ProgressBarRadius=" + ProgressBarRadius.ToString("0.###", CultureInfo.InvariantCulture));
            l.Add("BarScale=" + BarScale.ToString("0.###", CultureInfo.InvariantCulture));
            l.Add("BarColor=" + BarColor);
            l.Add("BarFillColor=" + BarFillColor);
            l.Add("ArtSize=" + ArtSize.ToString("0.###", CultureInfo.InvariantCulture));
            l.Add("ArtBrightness=" + ArtBrightness.ToString("0.###", CultureInfo.InvariantCulture));
            l.Add("ArtContrast=" + ArtContrast.ToString("0.###", CultureInfo.InvariantCulture));
            l.Add("ArtWarmth=" + ArtWarmth.ToString("0.###", CultureInfo.InvariantCulture));
            l.Add("ArtHue=" + ArtHue.ToString("0.###", CultureInfo.InvariantCulture));
            l.Add("ArtVignette=" + ArtVignette.ToString("0.###", CultureInfo.InvariantCulture));
            l.Add("RadialOn=" + RadialOn);
            l.Add("RadialFollowSpin=" + RadialFollowSpin);
            l.Add("RadialInside=" + RadialInside);
            l.Add("RadialLength=" + RadialLength.ToString("0.###", CultureInfo.InvariantCulture));
            l.Add("RadialThickness=" + RadialThickness.ToString("0.###", CultureInfo.InvariantCulture));
            l.Add("RadialGap=" + RadialGap.ToString("0.###", CultureInfo.InvariantCulture));
            l.Add("RadialGain=" + RadialGain.ToString("0.###", CultureInfo.InvariantCulture));
            l.Add("RadialMinLength=" + RadialMinLength.ToString("0.###", CultureInfo.InvariantCulture));
            l.Add("RadialBandsMode=" + RadialBandsMode);
            l.Add("RadialEdgeStyle=" + RadialEdgeStyle);
            l.Add("RadialDualSymmetry=" + RadialDualSymmetry);
            l.Add("RadialReverse=" + (RadialReverse ? "True" : "False"));
            l.Add("RadialColor=" + RadialColor);
            l.Add("RadialAdaptMode=" + RadialAdaptMode);
            l.Add("RadialLight=" + RadialLight);
            l.Add("RadialDark=" + RadialDark);
            l.Add("ArtTint=" + ArtTint);
            l.Add("ArtTintDark=" + ArtTintDark);
            l.Add("ArtTintLight=" + ArtTintLight);
            l.Add("ArtTintMix=" + ArtTintMix.ToString("0.###", CultureInfo.InvariantCulture));
            l.Add("BarsCount=" + BarsCount);
            l.Add("BarsAttack=" + BarsAttack.ToString("0.###", CultureInfo.InvariantCulture));
            l.Add("BarsRelease=" + BarsRelease.ToString("0.###", CultureInfo.InvariantCulture));
            l.Add("BarsThickness=" + BarsThickness.ToString("0.###", CultureInfo.InvariantCulture));
            l.Add("BarsLength=" + BarsLength.ToString("0.###", CultureInfo.InvariantCulture));
            l.Add("BarsMaxHeight=" + BarsMaxHeight.ToString("0.###", CultureInfo.InvariantCulture));
            l.Add("BarsMinHeight=" + BarsMinHeight.ToString("0.###", CultureInfo.InvariantCulture));
            l.Add("BarsColor=" + BarsColor);
            l.Add("ArtistMaxChars=" + ArtistMaxChars);
            return l;
        }

        public LookPreset CaptureLook(string name)
        {
            var p = new LookPreset();
            p.Name = name;
            p.Data = string.Join(";", LookPairs().ToArray());
            return p;
        }

        /// <summary>The matrix as config lines. Shared by Save and the motion presets.</summary>
        public List<string> ReactorPairs()
        {
            var l = new List<string>();
            l.Add("ReactorCount=" + Reactors.Count.ToString(CultureInfo.InvariantCulture));
            for (int i = 0; i < Reactors.Count; i++)
            {
                Reactor r = Reactors[i];
                l.Add("Reactor" + i + ".Source=" + r.Source);
                l.Add("Reactor" + i + ".StartFreq=" + r.StartFreq.ToString("0.#", CultureInfo.InvariantCulture));
                l.Add("Reactor" + i + ".EndFreq=" + r.EndFreq.ToString("0.#", CultureInfo.InvariantCulture));
                l.Add("Reactor" + i + ".Target=" + r.Target);
                l.Add("Reactor" + i + ".Mode=" + r.Mode);
                l.Add("Reactor" + i + ".Base=" + r.Base.ToString("0.####", CultureInfo.InvariantCulture));
                l.Add("Reactor" + i + ".Angle=" + r.Angle.ToString("0.##", CultureInfo.InvariantCulture));
                l.Add("Reactor" + i + ".OriginX=" + r.OriginX.ToString("0.###", CultureInfo.InvariantCulture));
                l.Add("Reactor" + i + ".OriginY=" + r.OriginY.ToString("0.###", CultureInfo.InvariantCulture));
                l.Add("Reactor" + i + ".Amount=" + r.Amount.ToString("0.####", CultureInfo.InvariantCulture));
                l.Add("Reactor" + i + ".Attack=" + r.Attack.ToString("0.####", CultureInfo.InvariantCulture));
                l.Add("Reactor" + i + ".Release=" + r.Release.ToString("0.####", CultureInfo.InvariantCulture));
                l.Add("Reactor" + i + ".Freq=" + r.Freq.ToString("0.####", CultureInfo.InvariantCulture));
                l.Add("Reactor" + i + ".Zeta=" + r.Zeta.ToString("0.####", CultureInfo.InvariantCulture));
                l.Add("Reactor" + i + ".Threshold=" + r.Threshold.ToString("0.####", CultureInfo.InvariantCulture));
                l.Add("Reactor" + i + ".Gain=" + r.Gain.ToString("0.####", CultureInfo.InvariantCulture));
                l.Add("Reactor" + i + ".Curve=" + r.Curve.ToString("0.####", CultureInfo.InvariantCulture));
                l.Add("Reactor" + i + ".Smoothing=" + r.Smoothing.ToString("0.####", CultureInfo.InvariantCulture));
                l.Add("Reactor" + i + ".Invert=" + (r.Invert ? "True" : "False"));
                l.Add("Reactor" + i + ".On=" + (r.On ? "True" : "False"));
            }
            return l;
        }

        public MotionPreset CaptureMotion(string name)
        {
            var p = new MotionPreset();
            p.Name = name;
            p.Data = string.Join(";", ReactorPairs().ToArray());
            return p;
        }

        public void ApplyMotionPreset(MotionPreset pres)
        {
            if (pres == null || pres.Data == null) return;
            Reactors.Clear();
            _reactorConfigured = true;
            _reactorDeclared = -1;
            foreach (string pair in pres.Data.Split(';'))
            {
                int eq = pair.IndexOf('=');
                if (eq <= 0) continue;
                string k = pair.Substring(0, eq).Trim();
                string v = pair.Substring(eq + 1).Trim();
                // The master switch is not part of a motion preset (owner 2026-12-02).
                // Old presets still contain it; ignore instead of applying.
                if (k.StartsWith("Motion", StringComparison.OrdinalIgnoreCase)) continue;
                ApplyReactorKey(k, v);
            }
            ClampReactors();
        }

        public void ApplyLookPreset(LookPreset pres)
        {
            if (pres == null || pres.Data == null) return;
            // Start from the documented defaults so a preset saved before a new appearance key
            // existed still describes the whole look. Without this, applying an old preset left
            // whatever font/gradient/bar-style happened to be selected, so presets were not
            // reproducible across versions. Position and the motion matrix are not touched by
            // ResetLookDefaults.
            ResetLookDefaults();
            foreach (string pair in pres.Data.Split(';'))
            {
                int eq = pair.IndexOf('=');
                if (eq <= 0) continue;
                string k = pair.Substring(0, eq).Trim();
                // Presets saved by the brief period when the matrix lived under 外观 still carry
                // Reactor keys. Applying a look must not reshuffle the 律动 page, so skip them;
                // the motion presets have their own store now.
                if (k.StartsWith("Reactor", StringComparison.OrdinalIgnoreCase)) continue;
                // The master switch belongs to 律动 too; an old look preset must never flip it.
                if (k.StartsWith("Motion", StringComparison.OrdinalIgnoreCase)) continue;
                // Timing calibration is not an appearance property; presets must not reset it.
                if (string.Equals(k, "LyricOffset", StringComparison.OrdinalIgnoreCase)) continue;
                // Same reason: the frame budget is a machine setting, not part of a look.
                if (string.Equals(k, "FrameCap", StringComparison.OrdinalIgnoreCase)) continue;
                ApplyKey(k, pair.Substring(eq + 1).Trim());
            }
            ClampAll();
        }

        // ---- modulation matrix --------------------------------------------

        void ApplyReactorKey(string k, string v)
        {
            _reactorConfigured = true;
            if (string.Equals(k, "ReactorCount", StringComparison.OrdinalIgnoreCase))
            {
                int n;
                if (int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out n))
                {
                    if (n < 0) n = 0;
                    if (n > 12) n = 12;
                    _reactorDeclared = n;
                }
                return;
            }

            int dot = k.IndexOf('.');
            if (dot <= 7) return;
            int idx;
            if (!int.TryParse(k.Substring(7, dot - 7), NumberStyles.Integer, CultureInfo.InvariantCulture, out idx)) return;
            if (idx < 0 || idx > 11) return;

            Reactor r = ReactorAt(idx);
            string f = k.Substring(dot + 1);
            double d;
            switch (f)
            {
                case "Source":
                {
                    r.Source = ReactorBands.KeyOf((v == null ? "" : v.Trim().ToLowerInvariant()));
                    double lo, hi;
                    if (r.Source == "custom")
                    {
                        // A row that only says custom gets the old mid band as a starting point;
                        // the StartFreq/EndFreq lines that follow override it.
                        if (r.StartFreq < 20.0 || r.EndFreq <= r.StartFreq) { r.StartFreq = 100.0; r.EndFreq = 2000.0; }
                    }
                    else
                    {
                        ReactorBands.Range(r.Source, out lo, out hi);
                        r.StartFreq = lo;
                        r.EndFreq = hi;
                    }
                    break;
                }
                case "StartFreq": if (ParseD(v, out d)) r.StartFreq = d; break;
                case "EndFreq": if (ParseD(v, out d)) r.EndFreq = d; break;
                case "Target":
                {
                    bool legacyX = v.EndsWith("/offsetX", StringComparison.OrdinalIgnoreCase);
                    bool legacyY = v.EndsWith("/offsetY", StringComparison.OrdinalIgnoreCase);
                    string tv = ReactorCatalog.NormalizeId(v);
                    if (ReactorCatalog.Exists(tv))
                    {
                        r.Target = tv;
                        // Reset to the target's neutral base unless an explicit Base key follows.
                        r.Base = ReactorCatalog.Get(tv).Base;
                        r.HasBase = false;
                        // The first matrix stored direction as separate X/Y targets; keep the
                        // axis the user picked as a 0/90 degree angle.
                        if (legacyX || legacyY)
                        {
                            r.Angle = legacyX ? 0.0 : 90.0;
                            r.HasAngle = true;
                        }
                    }
                    break;
                }
                case "Mode": r.Mode = string.Equals(v, "scale", StringComparison.OrdinalIgnoreCase) ? "scale" : "add"; break;
                case "Base": if (ParseD(v, out d)) { r.Base = d; r.HasBase = true; } break;
                case "OriginX": if (ParseD(v, out d)) r.OriginX = d; break;
                case "OriginY": if (ParseD(v, out d)) r.OriginY = d; break;
                case "Angle":
                    if (ParseD(v, out d))
                    {
                        d = d % 360.0;
                        if (d < 0.0) d += 360.0;
                        r.Angle = d;
                        r.HasAngle = true;
                    }
                    break;
                case "Amount":
                    if (ParseD(v, out d))
                    {
                        // 0.4.9 configs encoded "fade down" as a negative amount. The editor has a
                        // direction switch now, so fold the sign into Invert and keep Amount >= 0.
                        if (d < 0.0) { d = -d; r.Invert = true; }
                        r.Amount = d;
                    }
                    break;
                case "Attack": if (ParseD(v, out d)) r.Attack = d; break;
                case "Release": if (ParseD(v, out d)) r.Release = d; break;
                case "Freq": if (ParseD(v, out d)) r.Freq = d; break;
                case "Zeta": if (ParseD(v, out d)) r.Zeta = d; break;
                case "Threshold": if (ParseD(v, out d)) r.Threshold = d; break;
                case "Gain": if (ParseD(v, out d)) r.Gain = d; break;
                case "Curve": if (ParseD(v, out d)) r.Curve = d; break;
                case "Smoothing": if (ParseD(v, out d)) r.Smoothing = d; break;
                case "Invert": r.Invert = v == "True" || v == "true" || v == "1"; break;
                case "On": r.On = v == "True" || v == "true" || v == "1"; break;
                // Min/Max are safety rails now; older configs still parse, the values are ignored.
            }
        }

        Reactor ReactorAt(int idx)
        {
            while (Reactors.Count <= idx) Reactors.Add(Reactor.Create("cover/offset"));
            return Reactors[idx];
        }

        static bool ParseD(string v, out double d)
        {
            return double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d);
        }

        /// <summary>
        /// Called once after loading. A config without any Reactor keys is the old single-band
        /// shake: turn it into the two rows that reproduce it (card Y and cover swell), both
        /// sharing the old spring. A config with a ReactorCount is trimmed to that count so a
        /// preset that removed a row does not leave orphan fields behind.
        /// </summary>
        void FinishReactors()
        {
            if (!_reactorConfigured)
            {
                double gain = BassGain > 0.0 ? BassGain : 1.0;
                Reactor slide = Reactor.Create("card/offset");
                slide.Angle = 90.0;
                slide.HasAngle = true;
                slide.Amount = BassOffset * gain;
                slide.Attack = BassAttack;
                slide.Release = BassRelease;
                slide.Freq = BassFreq;
                slide.Zeta = BassZeta;
                slide.On = BassReact;

                Reactor swell = Reactor.Create("cover/scale");
                swell.Amount = BassScale * gain;
                swell.Attack = BassAttack;
                swell.Release = BassRelease;
                swell.Freq = BassFreq;
                swell.Zeta = BassZeta;
                swell.On = BassReact;

                Reactors.Clear();
                Reactors.Add(slide);
                Reactors.Add(swell);
                _reactorConfigured = true;
            }

            if (_reactorDeclared >= 0)
            {
                while (Reactors.Count > _reactorDeclared) Reactors.RemoveAt(Reactors.Count - 1);
                while (Reactors.Count < _reactorDeclared) Reactors.Add(Reactor.Create("cover/offset"));
            }
        }

        void ClampReactors()
        {
            for (int i = 0; i < Reactors.Count; i++)
            {
                Reactor r = Reactors[i];
                r.Target = ReactorCatalog.NormalizeId(r.Target);
                if (!ReactorCatalog.Exists(r.Target)) r.Target = "card/offset";
                ReactorTarget t = ReactorCatalog.Get(r.Target);
                r.Source = ReactorBands.KeyOf(r.Source);
                double bandLo, bandHi;
                if (r.Source == "custom")
                {
                    r.StartFreq = Clamp(r.StartFreq, 20.0, 16000.0);
                    r.EndFreq = Clamp(r.EndFreq, 20.0, 16000.0);
                    if (r.EndFreq < r.StartFreq + 5.0) r.EndFreq = r.StartFreq + 5.0;
                    if (r.EndFreq > 16000.0) { r.EndFreq = 16000.0; r.StartFreq = r.EndFreq - 5.0; }
                }
                else
                {
                    ReactorBands.Range(r.Source, out bandLo, out bandHi);
                    r.StartFreq = bandLo;
                    r.EndFreq = bandHi;
                }
                if (r.Mode != "scale" && r.Mode != "add") r.Mode = "add";
                if (r.Mode == "scale" && !t.Scalable) r.Mode = "add";
                if (!r.HasBase) { r.Base = t.Base; r.HasBase = true; }
                r.Base = Clamp(r.Base, t.BaseMin, t.BaseMax);
                if (t.Property == "offset" && !r.HasAngle) { r.Angle = 90.0; r.HasAngle = true; }
                r.Angle = r.Angle % 360.0;
                if (r.Angle < 0.0) r.Angle += 360.0;
                r.OriginX = Clamp(r.OriginX, 0.0, 1.0);
                r.OriginY = Clamp(r.OriginY, 0.0, 1.0);
                r.Amount = Clamp(r.Amount, 0.0, t.AmountMax);
                r.Attack = Clamp(r.Attack, 0.002, 0.500);
                r.Release = Clamp(r.Release, 0.002, 0.500);
                r.Freq = Clamp(r.Freq, 0.5, 8.0);
                r.Zeta = Clamp(r.Zeta, 0.1, 2.0);
                r.Threshold = Clamp(r.Threshold, 0.0, 1.0);
                r.Gain = Clamp(r.Gain, 0.1, 5.0);
                r.Curve = Clamp(r.Curve, 0.1, 2.0);
                r.Smoothing = Clamp(r.Smoothing, 0.0, 0.95);
            }
        }

        void ClampAll()
        {
            Scale = Clamp(Scale, 0.55, 2.2);
            Opacity = Clamp(Opacity, 0.25, 1.0);
            ArtSat = Clamp(ArtSat, 0.0, 1.0);
            ArtBlur = Clamp(ArtBlur, 0.0, 40.0);
            ArtBlackAlpha = Clamp(ArtBlackAlpha, 0.0, 1.0);
            ArtHiCut = Clamp(ArtHiCut, 0.0, 0.6);
            TitleScale = Clamp(TitleScale, 0.60, 1.60);
            ArtistScale = Clamp(ArtistScale, 0.60, 1.60);
            LyricScale = Clamp(LyricScale, 0.60, 1.60);
            LyricRows = LyricWindow.ClampRows(LyricRows);
            LyricActiveRow = LyricWindow.ClampActive(LyricActiveRow, LyricRows);
            LyricInactiveOpacity = Clamp(LyricInactiveOpacity, 0.1, 1.0);
            LyricActiveScale = Clamp(LyricActiveScale, 1.0, 2.0);
            LyricLineGap = Clamp(LyricLineGap, 0, 24);
            TitleWeight = ClampWeight(TitleWeight);
            ArtistWeight = ClampWeight(ArtistWeight);
            LyricWeight = ClampWeight(LyricWeight);
            if (TitleFont != null && TitleFont.Length > 128) TitleFont = TitleFont.Substring(0, 128);
            if (ArtistFont != null && ArtistFont.Length > 128) ArtistFont = ArtistFont.Substring(0, 128);
            if (LyricFont != null && LyricFont.Length > 128) LyricFont = LyricFont.Substring(0, 128);
            TitleGradientAngle = Clamp(TitleGradientAngle, 0.0, 360.0);
            ArtistGradientAngle = Clamp(ArtistGradientAngle, 0.0, 360.0);
            LyricGradientAngle = Clamp(LyricGradientAngle, 0.0, 360.0);
            BarThickness = Clamp(BarThickness, 2.0, 8.0);
            ProgressBarStyle = ProgressBar.Normalize(ProgressBarStyle);
            ProgressBarRadius = Clamp(ProgressBarRadius, 0.0, 20.0);
            BarScale = Clamp(BarScale, 0.5, 3.0);
            ArtSize = Clamp(ArtSize, 56.0, 160.0);
            RadialLength = Clamp(RadialLength, 0.0, 80.0);
            RadialThickness = Clamp(RadialThickness, 0.5, 6.0);
            RadialGap = Clamp(RadialGap, 0.0, 40.0);
            RadialGain = Clamp(RadialGain, 0.2, 3.0);
            RadialMinLength = Clamp(RadialMinLength, 0.0, 10.0);
            if (RadialBandsMode != "bands64" && RadialBandsMode != "center") RadialBandsMode = "mirror";
            if (RadialEdgeStyle != "bottom" && RadialEdgeStyle != "topbottom" && RadialEdgeStyle != "left"
                && RadialEdgeStyle != "right" && RadialEdgeStyle != "leftright") RadialEdgeStyle = "top";
            if (RadialDualSymmetry != "center") RadialDualSymmetry = "mirror";
            BarsMinHeight = Clamp(BarsMinHeight, 0.0, 10.0);
            if (BarsAdaptMode != "backdrop" && BarsAdaptMode != "cover") BarsAdaptMode = "off";
            AdaptBars = BarsAdaptMode != "off";
            if (RadialAdaptMode != "backdrop" && RadialAdaptMode != "cover") RadialAdaptMode = "off";
            ArtistMaxChars = (int)Clamp(ArtistMaxChars, 4, 40);
            BassGain = Clamp(BassGain, 0.1, 5.0);
            BassAttack = Clamp(BassAttack, 0.002, 0.060);
            BassRelease = Clamp(BassRelease, 0.030, 0.500);
            BassFreq = Clamp(BassFreq, 1.0, 6.0);
            BassZeta = Clamp(BassZeta, 0.2, 1.5);
            BassOffset = Clamp(BassOffset, 1.0, 20.0);
            BassScale = Clamp(BassScale, 0.010, 0.050);
            BassPreset = (int)Clamp(BassPreset, 0, 3);
            ClampReactors();
        }

        /// <summary>Font weight lives on a five step ladder; anything else folds onto it.</summary>
        static int ClampWeight(int w)
        {
            if (w <= 300) return 300;
            if (w >= 700) return 700;
            if (w < 350) return 300;
            if (w < 450) return 400;
            if (w < 550) return 500;
            if (w < 650) return 600;
            return 700;
        }

        /// <summary>
        /// Write the config through a temp file and swap it in, keeping the previous copy as
        /// <c>config.ini.bak</c>. The old plain <c>File.WriteAllText</c> could leave a half
        /// written file when the process died (or a scanner held the handle), and the next start
        /// then silently fell back to defaults - the user lost every appearance setting.
        /// </summary>

        static readonly object _saveLock = new object();
        static Timer _saveTimer;

        /// <summary>
        /// Coalesce a burst of edits into one write. The appearance page calls Save() from every
        /// slider/stepper callback, so dragging one slider used to rewrite the whole file dozens
        /// of times a second. Call <see cref="FlushSave"/> before exiting.
        /// </summary>
        public void SaveDebounced()
        {
            lock (_saveLock)
            {
                if (_saveTimer != null) _saveTimer.Dispose();
                _saveTimer = new Timer(delegate
                {
                    lock (_saveLock)
                    {
                        if (_saveTimer != null) { _saveTimer.Dispose(); _saveTimer = null; }
                    }
                    Save();
                }, null, 400, Timeout.Infinite);
            }
        }

        /// <summary>Drop a pending debounced save and write now (app exit, uninstall).</summary>
        public void FlushSave()
        {
            Timer pending = null;
            lock (_saveLock)
            {
                if (_saveTimer != null) { pending = _saveTimer; _saveTimer = null; }
            }
            if (pending != null)
            {
                try { pending.Dispose(); } catch { }
            }
            Save();
        }

        public void Save()
        {
            try
            {
                var sb = new StringBuilder();
                sb.AppendLine("# Apple Music 桌面卡片配置");
                // Unset means "let the placement code decide"; writing "NaN" here only invites
                // confusion (and any strict parser downstream would choke on it).
                if (!double.IsNaN(Left)) sb.AppendLine("Left=" + Left.ToString("0.##", CultureInfo.InvariantCulture));
                if (!double.IsNaN(Top)) sb.AppendLine("Top=" + Top.ToString("0.##", CultureInfo.InvariantCulture));
                sb.AppendLine("Scale=" + Scale.ToString("0.###", CultureInfo.InvariantCulture));
                sb.AppendLine("Opacity=" + Opacity.ToString("0.###", CultureInfo.InvariantCulture));
                sb.AppendLine("LyricOffset=" + LyricOffset.ToString("0.###", CultureInfo.InvariantCulture));
                sb.AppendLine("SongOffsetOn=" + (SongOffsetOn ? "True" : "False"));
                foreach (KeyValuePair<string, double> kv in SongOffsets)
                    if (Math.Abs(kv.Value) > 0.001)
                        sb.AppendLine("SongOffset." + kv.Key + "=" + kv.Value.ToString("0.##", CultureInfo.InvariantCulture));
                foreach (KeyValuePair<string, string> kv in SongNames)
                    if (!string.IsNullOrEmpty(kv.Value))
                        sb.AppendLine("SongName." + kv.Key + "=" + kv.Value);
                sb.AppendLine("FrameCap=" + FrameCap);
                sb.AppendLine("ClickThrough=" + ClickThrough);
                sb.AppendLine("ClickThroughMode=" + ClickThroughMode);
                sb.AppendLine("HideFullscreen=" + HideFullscreen);
                sb.AppendLine("HidePaused=" + HidePaused);
                sb.AppendLine("NetEaseWindowMode=" + NetEaseWindowMode);
                sb.AppendLine("TtmlLyrics=" + TtmlLyrics);
                sb.AppendLine("KugouIni=" + KugouIni);
                sb.AppendLine("AudioProbe=" + AudioProbe);
                sb.AppendLine("AudioGate=" + AudioGate);
                sb.AppendLine("FirstRunShown=" + FirstRunShown);
                sb.AppendLine("MissPurge=" + MissPurge);
                foreach (var kv in Players.LearnedPairs())
                    sb.AppendLine("PlayerPath." + kv.Key + "=" + kv.Value);
                sb.AppendLine("CdpProgress=" + CdpProgress);
                sb.AppendLine("CdpPort=" + CdpPort.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("WheelAction=" + WheelAction);
                sb.AppendLine("AutoStart=" + AutoStart);
                sb.AppendLine("AutoCheckUpdate=" + AutoCheckUpdate);
                sb.AppendLine("SkippedVersion=" + SkippedVersion);
                sb.AppendLine("AutoCleanCache=" + AutoCleanCache);
                sb.AppendLine("CacheCleanDays=" + CacheCleanDays);
                sb.AppendLine("CacheMaxMb=" + CacheMaxMb);
                sb.AppendLine("LastCacheClean=" + LastCacheClean);
                sb.AppendLine("ListenAll=" + ListenAll);
                sb.AppendLine("ClearBg=" + ClearBg);
                sb.AppendLine("BgMargin=" + BgMargin.ToString("0.###", CultureInfo.InvariantCulture));
                sb.AppendLine("BgBorder=" + BgBorder);
                sb.AppendLine("BgBorderWidth=" + BgBorderWidth.ToString("0.###", CultureInfo.InvariantCulture));
                sb.AppendLine("BgOpacity=" + BgOpacity.ToString("0.####", CultureInfo.InvariantCulture));
                sb.AppendLine("BgSource=" + BgSource);
                sb.AppendLine("BgColor=" + BgColor);
                sb.AppendLine("BgGradColor=" + BgGradColor);
                sb.AppendLine("BgGradAngle=" + BgGradAngle.ToString("0.###", CultureInfo.InvariantCulture));
                sb.AppendLine("BgFollow=" + BgFollow.ToString("0.###", CultureInfo.InvariantCulture));
                sb.AppendLine("BgRadius=" + BgRadius.ToString("0.###", CultureInfo.InvariantCulture));
                sb.AppendLine("ArtSat=" + ArtSat.ToString("0.###", CultureInfo.InvariantCulture));
                sb.AppendLine("BassReact=" + (BassReact ? "True" : "False"));
                sb.AppendLine("BassGain=" + BassGain.ToString("0.###", CultureInfo.InvariantCulture));
                sb.AppendLine("BassAttack=" + BassAttack.ToString("0.####", CultureInfo.InvariantCulture));
                sb.AppendLine("BassRelease=" + BassRelease.ToString("0.####", CultureInfo.InvariantCulture));
                sb.AppendLine("BassFreq=" + BassFreq.ToString("0.###", CultureInfo.InvariantCulture));
                sb.AppendLine("BassZeta=" + BassZeta.ToString("0.###", CultureInfo.InvariantCulture));
                sb.AppendLine("BassOffset=" + BassOffset.ToString("0.###", CultureInfo.InvariantCulture));
                sb.AppendLine("BassScale=" + BassScale.ToString("0.####", CultureInfo.InvariantCulture));
                sb.AppendLine("BassPreset=" + BassPreset.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("MotionEnabled=" + (MotionEnabled ? "True" : "False"));
                foreach (string line in ReactorPairs()) sb.AppendLine(line);
                sb.AppendLine("MotionPresetCount=" + MotionPresets.Count.ToString(CultureInfo.InvariantCulture));
                for (int i = 0; i < MotionPresets.Count; i++)
                {
                    MotionPreset mp = MotionPresets[i];
                    sb.AppendLine("MotionPreset" + i + "=" + mp.Name + "|" + mp.Data);
                }
                sb.AppendLine("ArtBlur=" + ArtBlur.ToString("0.###", CultureInfo.InvariantCulture));
                sb.AppendLine("ArtBlackAlpha=" + ArtBlackAlpha.ToString("0.###", CultureInfo.InvariantCulture));
                sb.AppendLine("ArtHiCut=" + ArtHiCut.ToString("0.###", CultureInfo.InvariantCulture));
                sb.AppendLine("ArtSpin=" + ArtSpin);
                sb.AppendLine("ArtShape=" + ArtShape);
                sb.AppendLine("ArtShadow=" + ArtShadow);
                sb.AppendLine("TextShadow=" + TextShadow);
                sb.AppendLine("ControlsColor=" + ControlsColor);
                sb.AppendLine("AdaptTitle=" + AdaptTitle);
                sb.AppendLine("AdaptArtist=" + AdaptArtist);
                sb.AppendLine("AdaptLyric=" + AdaptLyric);
                sb.AppendLine("AdaptBar=" + AdaptBar);
                sb.AppendLine("AdaptBtn=" + AdaptBtn);
                sb.AppendLine("AdaptBars=" + AdaptBars);
                sb.AppendLine("BarsAdaptMode=" + BarsAdaptMode);
                sb.AppendLine("TitleLight=" + TitleLight);
                sb.AppendLine("TitleDark=" + TitleDark);
                sb.AppendLine("ArtistLight=" + ArtistLight);
                sb.AppendLine("ArtistDark=" + ArtistDark);
                sb.AppendLine("LyricLight=" + LyricLight);
                sb.AppendLine("LyricDark=" + LyricDark);
                sb.AppendLine("BarFillLight=" + BarFillLight);
                sb.AppendLine("BarFillDark=" + BarFillDark);
                sb.AppendLine("BarTrackLight=" + BarTrackLight);
                sb.AppendLine("BarTrackDark=" + BarTrackDark);
                sb.AppendLine("ControlsLight=" + ControlsLight);
                sb.AppendLine("ControlsDark=" + ControlsDark);
                sb.AppendLine("BarsLight=" + BarsLight);
                sb.AppendLine("BarsDark=" + BarsDark);
                sb.AppendLine("Lang=" + (Lang == 1 ? "zh" : Lang == 2 ? "en" : "auto"));
                // Only persist the key when the user has actually made a choice. Writing an empty
                // list would read back as "configured, nobody bound", permanently killing the card.
                if (BoundConfigured || BoundPlayers.Count > 0)
                    sb.AppendLine("BoundPlayers=" + string.Join(",", BoundPlayers.ToArray()));
                sb.AppendLine("TitleScale=" + TitleScale.ToString("0.###", CultureInfo.InvariantCulture));
                sb.AppendLine("ArtistScale=" + ArtistScale.ToString("0.###", CultureInfo.InvariantCulture));
                sb.AppendLine("LyricScale=" + LyricScale.ToString("0.###", CultureInfo.InvariantCulture));
                sb.AppendLine("LyricScroll=" + (LyricScroll ? "True" : "False"));
                sb.AppendLine("LyricMulti=" + (LyricMulti ? "True" : "False"));
                sb.AppendLine("LyricRows=" + LyricRows.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("LyricActiveRow=" + LyricActiveRow.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("LyricInactiveColor=" + LyricInactiveColor);
                sb.AppendLine("LyricInactiveOpacity=" + LyricInactiveOpacity.ToString("0.###", CultureInfo.InvariantCulture));
                sb.AppendLine("LyricActiveScale=" + LyricActiveScale.ToString("0.###", CultureInfo.InvariantCulture));
                sb.AppendLine("LyricLineGap=" + LyricLineGap.ToString("0.###", CultureInfo.InvariantCulture));
                sb.AppendLine("TitleWeight=" + TitleWeight.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("ArtistWeight=" + ArtistWeight.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("LyricWeight=" + LyricWeight.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("TitleFont=" + TitleFont);
                sb.AppendLine("ArtistFont=" + ArtistFont);
                sb.AppendLine("LyricFont=" + LyricFont);
                sb.AppendLine("TitleGradient=" + (TitleGradient ? "True" : "False"));
                sb.AppendLine("ArtistGradient=" + (ArtistGradient ? "True" : "False"));
                sb.AppendLine("LyricGradient=" + (LyricGradient ? "True" : "False"));
                sb.AppendLine("TitleGradientColor=" + TitleGradientColor);
                sb.AppendLine("ArtistGradientColor=" + ArtistGradientColor);
                sb.AppendLine("LyricGradientColor=" + LyricGradientColor);
                sb.AppendLine("TitleGradientAngle=" + TitleGradientAngle.ToString("0.###", CultureInfo.InvariantCulture));
                sb.AppendLine("ArtistGradientAngle=" + ArtistGradientAngle.ToString("0.###", CultureInfo.InvariantCulture));
                sb.AppendLine("LyricGradientAngle=" + LyricGradientAngle.ToString("0.###", CultureInfo.InvariantCulture));
                sb.AppendLine("TitleColor=" + TitleColor);
                sb.AppendLine("ArtistColor=" + ArtistColor);
                sb.AppendLine("LyricColor=" + LyricColor);
                sb.AppendLine("BarThickness=" + BarThickness.ToString("0.###", CultureInfo.InvariantCulture));
                sb.AppendLine("BarsGradient=" + (BarsGradient ? "True" : "False"));
                sb.AppendLine("BarsColor2=" + (BarsColor2 ?? ""));
                sb.AppendLine("ProgressBarStyle=" + ProgressBar.Normalize(ProgressBarStyle));
                sb.AppendLine("ProgressBarRadius=" + ProgressBarRadius.ToString("0.###", CultureInfo.InvariantCulture));
            sb.AppendLine("BarsCount=" + BarsCount.ToString(CultureInfo.InvariantCulture));
            sb.AppendLine("BarsAttack=" + BarsAttack.ToString("0.###", CultureInfo.InvariantCulture));
            sb.AppendLine("BarsRelease=" + BarsRelease.ToString("0.###", CultureInfo.InvariantCulture));
            sb.AppendLine("BarsThickness=" + BarsThickness.ToString("0.##", CultureInfo.InvariantCulture));
            sb.AppendLine("BarsLength=" + BarsLength.ToString("0.#", CultureInfo.InvariantCulture));
            sb.AppendLine("BarsMaxHeight=" + BarsMaxHeight.ToString("0.#", CultureInfo.InvariantCulture));
            sb.AppendLine("BarsColor=" + (BarsColor ?? ""));
                sb.AppendLine("BarScale=" + BarScale.ToString("0.###", CultureInfo.InvariantCulture));
                sb.AppendLine("BarColor=" + BarColor);
                sb.AppendLine("BarFillColor=" + BarFillColor);
                sb.AppendLine("ArtSize=" + ArtSize.ToString("0.###", CultureInfo.InvariantCulture));
                sb.AppendLine("RadialOn=" + RadialOn);
                sb.AppendLine("RadialFollowSpin=" + RadialFollowSpin);
                sb.AppendLine("RadialInside=" + RadialInside);
                sb.AppendLine("RadialLength=" + RadialLength.ToString("0.###", CultureInfo.InvariantCulture));
                sb.AppendLine("RadialThickness=" + RadialThickness.ToString("0.###", CultureInfo.InvariantCulture));
                sb.AppendLine("RadialGap=" + RadialGap.ToString("0.###", CultureInfo.InvariantCulture));
                sb.AppendLine("RadialGain=" + RadialGain.ToString("0.###", CultureInfo.InvariantCulture));
                sb.AppendLine("RadialMinLength=" + RadialMinLength.ToString("0.###", CultureInfo.InvariantCulture));
                sb.AppendLine("RadialBandsMode=" + RadialBandsMode);
                sb.AppendLine("RadialEdgeStyle=" + RadialEdgeStyle);
                sb.AppendLine("RadialDualSymmetry=" + RadialDualSymmetry);
                sb.AppendLine("RadialReverse=" + (RadialReverse ? "True" : "False"));
                sb.AppendLine("RadialColor=" + (RadialColor ?? ""));
                sb.AppendLine("RadialAdaptMode=" + RadialAdaptMode);
                sb.AppendLine("RadialLight=" + (RadialLight ?? ""));
                sb.AppendLine("RadialDark=" + (RadialDark ?? ""));
                sb.AppendLine("ArtistMaxChars=" + ArtistMaxChars);
                sb.AppendLine("PresetSeedRev=" + PresetSeedRevision.ToString(CultureInfo.InvariantCulture));
                for (int i = 0; i < Presets.Count; i++)
                    sb.AppendLine("Preset" + i + "=" + Presets[i].Name + "|" + Presets[i].Data);
                ConfigStore.WriteAtomic(ConfigPath, sb.ToString());
            }
            catch { }
        }

        public static double Clamp(double v, double lo, double hi)
        {
            if (v < lo) return lo;
            if (v > hi) return hi;
            return v;
        }
    }
}
