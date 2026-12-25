// ---------------------------------------------------------------------------
// MainWindow.cs
//
/// The control panel (640x480, four pages: home / look / lyrics / about) plus the
/// hand-rolled WPF widgets and motion primitives the rest of the UI shares. No XAML,
/// no third-party toolkit -- every control here is built in code.
// ---------------------------------------------------------------------------
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Markup;
using System.Windows.Shapes;
using System.Threading;
using System.Windows.Threading;

namespace Amc
{
    public partial class MainWindow : Window
    {
        public const double WinW = 800;
        public const double WinH = 540;
        const double NavH = 58;
        // Small and quiet, the way the harness window rounds itself; big enough to read at
        // 125% scaling but nowhere near the card's 18.
        const double CornerR = 14;

        // Studio palette slots for the older inline builders. These are deliberately
        // properties, not readonly snapshots: choosing a room in 主题配色 updates
        // StudioPalette, then RebuildAll reads the new values through these names.
        static Color Bg { get { return StudioPalette.Paper; } }
        static Color NavBg { get { return StudioPalette.Surface; } }
        static Color Hair { get { return StudioPalette.Line; } }
        static Color TextMain { get { return StudioPalette.Ink; } }
        static Color TextDim { get { return StudioPalette.Muted; } }
        static Color TextFaint { get { return StudioPalette.Faint; } }

        static MainWindow _open;

        readonly Config _cfg;
        readonly CardWindow _card;

        /// <summary>The UI kit, mapped onto this window's monochrome palette. Every page builds its
        /// controls from it now; the older inline primitives stay behind as a fallback.</summary>
        UiTheme _kit;

        ContentControl _host;
        readonly Dictionary<string, TextBlock> _tabText = new Dictionary<string, TextBlock>();
        readonly Dictionary<string, Rectangle> _tabLine = new Dictionary<string, Rectangle>();
        readonly List<FrameworkElement> _tabBoxes = new List<FrameworkElement>();
        readonly List<FrameworkElement> _noDragZones = new List<FrameworkElement>();
        // Sidebar tab parts and the mutable brushes they share with the icon canvas.
        readonly Dictionary<string, SolidColorBrush> _studioNavBg = new Dictionary<string, SolidColorBrush>();
        readonly Dictionary<string, SolidColorBrush> _studioNavFg = new Dictionary<string, SolidColorBrush>();
        readonly Dictionary<string, SolidColorBrush> _studioNavIco = new Dictionary<string, SolidColorBrush>();
        readonly Dictionary<string, TextBlock> _studioNavText = new Dictionary<string, TextBlock>();
        readonly Dictionary<string, Canvas> _studioNavIcon = new Dictionary<string, Canvas>();
        System.Windows.Interop.HwndSourceHook _dpiHook;
        string _page = "home";
        // Dynamic heading in the top-right header, rewritten whenever the page changes.
        TextBlock _studioTitleText;
        TextBlock _studioKickerText;

        public MainWindow(Config cfg, CardWindow card)
        {
            _cfg = cfg;
            _card = card;
            _kit = KitTheme();

            Title = Strings.T("app.title");
            Width = WinW;
            Height = WinH;
            MinWidth = WinW;
            MinHeight = WinH;
            MaxWidth = WinW;
            MaxHeight = WinH;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            // The panel draws its own rounded corners, so the window itself must be
            // see-through; a layered window also means the corners get antialiased.
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = true;
            UseLayoutRounding = true;
            // The page lives in the same process as the card: if the display scale changed while
            // we were hidden, both windows are stale and only a fresh process fixes it (DpiWatch).
            SourceInitialized += delegate
            {
                _dpiHook = DpiWatch.Attach(this);
                HookWindow();
            };
            try { Icon = AppIcon(); } catch (Exception ex) { LyricsService.Log("thin scrollbar skipped: " + ex.Message); }

            // Deliberately NOT topmost: the desktop card is the always-on-top thing, this window
            // behaves like any other app window.
            Topmost = false;

            InstallShell();
            SetPage("home");


            PreviewKeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Escape) { Hide(); e.Handled = true; }
            };
        }







        /// <summary>Closing the main page must not kill the card, so it hides instead.</summary>
        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            e.Cancel = true;
            Hide();
            base.OnClosing(e);
        }

        // ---- small building blocks ---------------------------------------------------------



        int _sectionCount;









        /// <summary>Thin dark scrollbar used by the page body (see BuildUi).</summary>
        // palette shared by every colour row: neutral first, then accents
        static readonly string[] Swatches = new string[]
        {
            "", "#FFFFFFFF", "#FFC9CCD2", "#FF8D939C", "#FF4A4F57", "#FF1B1B1F",
            "#FFE5484D", "#FFFFB224", "#FF3FB950", "#FF3B82F6"
        };












        // ---- shell -------------------------------------------------------------------------




        bool _showOthers;
        ScrollViewer _scroll;
        // The appearance page keeps its own section rail in the shell's first column.
        ContentControl _railHost;
        StackPanel _lookBox;
        readonly List<RailRow> _railItems = new List<RailRow>();
        int _railSelected = -1;
        // Set when the appearance page is opened from elsewhere: the rail staggers in once.
        bool _railFresh;
        // Set when a rail stop is picked: the page fades in even though it is the same page.
        bool _pageSwitch;
        string _lookPage = "rail.board";
        string _settingsPage = "sec.general";
        double _pendingScroll;
        // Set when a rail stop is picked: the next render of the look page opens at its top
        // instead of keeping the offset of the stop we just left.
        bool _scrollTopOnce;
        // The home page's player list used to be a snapshot taken when the page was drawn, so a
        // player started afterwards stayed "not detected" until the page was re-entered. Poll the
        // process table (cheap) and rebuild only when the set of running players actually changes.
        DispatcherTimer _playersTick;
        DispatcherTimer _songOffTick;
        TextBlock _songNowLabel;
        string _playersSig;

        // ---- update state (see Updater.cs) ----
        TextBlock _updText;
        Border _updPill;
        Border _navUpdate;
        DispatcherTimer _updWatch;
        UpdateInfo _pending;
        string _updStateText = "";
        bool _updBusy;




        // ---- pages -------------------------------------------------------------------------

        static readonly string[] WheelModes = new string[] { "scale", "volume", "off" };









        static readonly string[] ClickThroughModes = { "off", "full", "transport" };


        /// <summary>Segmented control: one row of pills, exactly one selected.</summary>
        static readonly ModuleAlign[] AlignValues = new ModuleAlign[]
            { ModuleAlign.Left, ModuleAlign.Center, ModuleAlign.Right };














        CardPreview _preview;

        /// <summary>Unsaved board edits, kept alive while the look page is rebuilt (stop / tab switches).</summary>
        CardConfig _boardDraft;























    }
}
