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
    public partial class MainWindow
    {

        public static MainWindow Open(Config cfg, CardWindow card)
        {
            if (_open == null)
            {
                _open = new MainWindow(cfg, card);
                _open.Closed += delegate { _open = null; };
            }
            if (!_open.IsVisible) _open.Show();
            _open.StartPlayersWatch();
            _open.StartSongOffsetWatch();
            if (_open.WindowState == WindowState.Minimized) _open.WindowState = WindowState.Normal;
            _open.Activate();

            // First manual launch only: say out loud that this is free software. The logon launch
            // never reaches here, so an autostart never interrupts anybody.
            if (!cfg.FirstRunShown)
            {
                cfg.FirstRunShown = true;
                cfg.Save();
                try
                {
                    MessageBox.Show(_open, Strings.T("firstrun.text"), Strings.T("firstrun.title"),
                        MessageBoxButton.OK, MessageBoxImage.Information);
                }
                catch { }
            }
            return _open;
        }

        /// <summary>The tray's "settings" entry lands on the appearance page, which replaced
        /// the old standalone panel.</summary>
        /// <summary>
        /// Opens the window straight on one page ("home" / "look" / "lyrics" / "settings" / "about").
        /// Used by the card's "打开主页面" and by <c>--settings</c>, which has to land on
        /// 「外观」 rather than on the home page -- otherwise the flag looks like it did nothing.
        /// </summary>
        public void ShowPage(string key)
        {
            SetPage(key);
        }

        UIElement BuildUi()
        {
            // RebuildAll() re-runs this method on every language/binding change, so the
            // per-tab bookkeeping has to start empty -- otherwise the old (detached) tabs
            // stay referenced and the drag hit-test keeps scanning them forever.
            _tabBoxes.Clear();
            _tabText.Clear();
            _tabLine.Clear();
            _noDragZones.Clear();

            var root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(NavH) });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            var nav = new Border
            {
                Background = new SolidColorBrush(NavBg),
                BorderBrush = new SolidColorBrush(Hair),
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(20, 0, 12, 0)
            };
            nav.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                // DragMove captures the mouse until the button goes up, which would swallow the
                // MouseLeftButtonUp that our tabs rely on -- so ignore presses that start on a tab.
                if (e.ButtonState != MouseButtonState.Pressed) return;
                DependencyObject hit = e.OriginalSource as DependencyObject;
                while (hit != null && hit != nav)
                {
                    // tabs and the window buttons both live in the strip; a drag started on them
                    // would swallow their mouse-up and make them feel dead.
                    if (_tabBoxes.Contains(hit as FrameworkElement)) return;
                    if (_noDragZones.Contains(hit as FrameworkElement)) return;
                    hit = VisualTreeHelper.GetParent(hit);
                }
                try { DragMove(); } catch { }
            };

            var navRow = new Grid();
            navRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            navRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            navRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            navRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var brand = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            brand.Children.Add(Label("Lyricard", 15.5, TextMain, FontWeights.SemiBold));
            var sub = Label(Strings.T("app.version"), 11, TextFaint, FontWeights.Normal);
            sub.Margin = new Thickness(7, 1, 0, 0);
            brand.Children.Add(sub);
            Grid.SetColumn(brand, 0);
            navRow.Children.Add(brand);

            var tabs = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(38, 0, 0, 0)
            };
            tabs.Children.Add(Tab("home", Strings.T("nav.home")));
            tabs.Children.Add(Tab("look", Strings.T("nav.appearance")));
            tabs.Children.Add(Tab("motion", Strings.T("nav.motion")));
            tabs.Children.Add(Tab("lyrics", Strings.T("nav.lyrics")));
            tabs.Children.Add(Tab("settings", Strings.T("nav.settings")));
            tabs.Children.Add(Tab("about", Strings.T("nav.about")));
            Grid.SetColumn(tabs, 1);
            navRow.Children.Add(tabs);

            var controls = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Right
            };
            // Teaser for a release found by the silent probe: it only exists while an update is
            // actually waiting, and disappears for a skipped version.
            _navUpdate = new Border
            {
                Height = 26,
                CornerRadius = new CornerRadius(13),
                Background = new SolidColorBrush(_kit.Accent),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0),
                Visibility = Visibility.Collapsed,
                Cursor = Cursors.Hand
            };
            var navUpdText = Label(Strings.T("nav.update"), 11.5, _kit.OnAccent, FontWeights.SemiBold);
            navUpdText.Margin = new Thickness(11, 0, 11, 0);
            _navUpdate.Child = navUpdText;
            _navUpdate.MouseLeftButtonUp += delegate { UpdateButton(); };
            controls.Children.Add(_navUpdate);
            RefreshNavUpdate();
            // The startup probe runs before this window may exist (and may finish later), so a
            // cheap 2 s watch is what reliably turns the button on; it stops once it is visible.
            _updWatch = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            _updWatch.Tick += delegate
            {
                RefreshNavUpdate();
                if (_navUpdate != null && _navUpdate.Visibility == Visibility.Visible)
                    _updWatch.Stop();
            };
            _updWatch.Start();

            controls.Children.Add(Chrome("min", delegate { MinimizeAnimated(); }));
            controls.Children.Add(Chrome("close", delegate { Hide(); }));
            Grid.SetColumn(controls, 3);
            navRow.Children.Add(controls);
            _noDragZones.Add(controls);

            nav.Child = navRow;
            Grid.SetRow(nav, 0);
            root.Children.Add(nav);

            _host = new ContentControl();
            // The kit draws the bar, so the page and the preview window cannot drift apart
            // (the XAML style that used to live here silently never applied).
            // The kit template does not forward Padding to its presenter, so the gutter is a
            // wrapper instead of a ScrollViewer property.
            var gutter = new Border { Padding = new Thickness(24, 20, 24, 20), Child = _host };

            // The rail is auto-width, so every page but the appearance one leaves the column at
            // zero and nothing shifts.
            _railHost = new ContentControl
            {
                Margin = new Thickness(24, 24, 4, 20),
                VerticalAlignment = VerticalAlignment.Top
            };
            FrameworkElement scrollHost;
            var body = UiKit.Scroll(_kit, gutter, Bg, out scrollHost);

            var columns = new Grid();
            columns.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Grid.SetColumn(_railHost, 0);
            columns.Children.Add(_railHost);
            Grid.SetColumn(scrollHost, 1);
            columns.Children.Add(scrollHost);
            Grid.SetRow(columns, 1);
            root.Children.Add(columns);
            _scroll = body;

            // Rounded chrome: the frame paints the panel and the hairline, the content is clipped
            // to the same radius so the nav strip cannot square the corners off again.
            var clip = new RectangleGeometry();
            root.Clip = clip;
            root.SizeChanged += delegate
            {
                clip.Rect = new Rect(0, 0, root.ActualWidth, root.ActualHeight);
                clip.RadiusX = clip.RadiusY = CornerR - 1;
            };

            return new Border
            {
                Background = new SolidColorBrush(Bg),
                BorderBrush = new SolidColorBrush(Hair),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(CornerR),
                Child = root
            };
        }

        /// <summary>A nav tab: text plus a 2px underline when active.</summary>
        UIElement Tab(string key, string text)
        {
            // padding + transparent background: without them the only clickable pixels are the
            // glyphs themselves, which makes the strip feel dead between words.
            // Grid, not StackPanel: the label is centred in the 34 px strip and the underline
            // is pinned to the bottom edge. A vertical stack would have shifted the text up by
            // half the underline's height, which made the tabs sit visibly higher than the
            // "Lyricard v0.x" lockup on the left.
            var inner = new Grid();
            var box = new Border
            {
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0),
                Padding = new Thickness(9, 0, 9, 0),
                CornerRadius = new CornerRadius(7),
                Cursor = Cursors.Hand,
                Background = Brushes.Transparent,
                Child = inner
            };
            var t = Label(text, 12.5, TextDim, FontWeights.Normal);
            t.VerticalAlignment = VerticalAlignment.Center;
            // Optical alignment with the "Lyricard v0.x" lockup: the 12.5 px tab text sits
            // ~1.5 px higher than the 15.5 px wordmark when both are mathematically centred,
            // so nudge it down by 2 DIP (a centred element shifts by half the top margin).
            t.Margin = new Thickness(0, 2, 0, 0);
            inner.Children.Add(t);

            var line = new Rectangle
            {
                Height = 2,
                RadiusX = 1,
                RadiusY = 1,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Bottom,
                Fill = Brushes.Transparent,
                // Starts invisible: SetPage paints every line white before it fades the inactive
                // ones out, and on a fresh tab that white used to be visible for a frame.
                Opacity = 0
            };
            inner.Children.Add(line);
            box.Height = 34;
            // The active tab already carries the underline, so it does not light up on
            // hover -- only the inactive ones do.
            var hoverBrush = new SolidColorBrush(Color.FromArgb(0, 255, 255, 255));
            box.Background = hoverBrush;
            box.MouseEnter += delegate
            {
                UiMotion.Color(hoverBrush, Color.FromArgb((byte)(key == _page ? 0 : 18), 255, 255, 255), _kit.MotionFast);
                // The word lifts towards full white too: a background wash alone reads as a
                // tooltip, the text shift is what makes the strip feel alive.
                UiMotion.Color((SolidColorBrush)t.Foreground, TextMain, _kit.MotionFast);
            };
            box.MouseLeave += delegate
            {
                UiMotion.Color(hoverBrush, Color.FromArgb(0, 255, 255, 255), _kit.MotionBase);
                UiMotion.Color((SolidColorBrush)t.Foreground, key == _page ? TextMain : TextDim, _kit.MotionBase);
            };

            // Press feedback is opacity only: scaling a tab also scales its label, and WPF
            // stretches the rasterised glyphs, which is exactly the blur this tab used to show.
            box.PreviewMouseLeftButtonDown += delegate { UiMotion.Opacity(box, 0.72, 90); };
            box.PreviewMouseLeftButtonUp += delegate { UiMotion.Opacity(box, 1.0, 200); };

            box.MouseLeftButtonUp += delegate { SetPage(key); };
            _tabBoxes.Add(box);
            _tabText[key] = t;
            _tabLine[key] = line;
            return box;
        }

        void SetPage(string key)
        {
            // A re-render of the page we are already on (toggling an option, applying a preset,
            // clearing the cache) must not replay the page-in animation -- that read as a twitch.
            bool samePage = (key == _page) && (_host != null);
            double keepScroll = _pendingScroll > 0.5
                ? _pendingScroll
                : (_scroll == null ? 0.0 : _scroll.VerticalOffset);
            _pendingScroll = 0.0;
            LyricsService.Log("main page -> " + key + (samePage ? " (refresh)" : ""));
            _page = key;
            // Opening the appearance tab from another page lays the rail down once; switching
            // stops inside it must not replay that (the rail is rebuilt, the motion is not).
            if (!samePage && (key == "look" || key == "settings")) _railFresh = true;
            foreach (var kv in _tabText)
            {
                bool on = (kv.Key == key);
                kv.Value.Foreground = new SolidColorBrush(on ? TextMain : TextDim);
                kv.Value.FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal;
                // The underline fades rather than pops: the bar stays white and only its opacity
                // changes, so switching tabs reads as one continuous 140 ms move.
                var line = _tabLine[kv.Key];
                line.Fill = new SolidColorBrush(TextMain);
                if (!(line.RenderTransform is ScaleTransform))
                {
                    // The underline grows out of its own centre as the tab takes focus and
                    // shrinks back when it loses it. The bar keeps its full width, so only the
                    // visible span changes and the row never looks like it jumped.
                    line.RenderTransformOrigin = new Point(0.5, 1.0);
                    line.RenderTransform = new ScaleTransform(1.0, 1.0);
                }
                var stx = (ScaleTransform)line.RenderTransform;
                if (samePage)
                {
                    // Re-rendering the page we are already on must not touch the strip: snapping
                    // here keeps the underline exactly where it was instead of re-fading it.
                    line.BeginAnimation(UIElement.OpacityProperty, null);
                    stx.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                    line.Opacity = on ? 1.0 : 0.0;
                    stx.ScaleX = on ? 1.0 : 0.55;
                    continue;
                }
                var lo = new DoubleAnimation(on ? 1.0 : 0.0, TimeSpan.FromMilliseconds(on ? 150 : 90));
                lo.EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut };
                line.BeginAnimation(UIElement.OpacityProperty, lo);
                var lx = new DoubleAnimation(on ? 1.0 : 0.55, TimeSpan.FromMilliseconds(on ? 200 : 90));
                lx.EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut };
                stx.BeginAnimation(ScaleTransform.ScaleXProperty, lx);
            }

            UIElement body;
            if (key == "look") body = LookPage();
            else if (key == "motion") body = MotionPage();
            else if (key == "lyrics") body = LyricsPage();
            else if (key == "settings") body = SettingsPage();
            else if (key == "about") body = AboutPage();
            else body = HomePage();
            _sectionCount = 0;
            // The rail belongs to the appearance page alone; the other pages leave the column empty.
            if (_railHost != null)
            {
                // The rail's column is auto-width, so an empty host still costs its own margin
                // and every other page would start 28 px further right than it ends. Collapsing
                // the host takes the whole column away instead.
                // Both the appearance tab and the settings tab are shells with a rail.
                bool railed = (key == "look" && _lookPage != "color") || key == "settings";
                if (!railed) _railHost.Content = null;
                _railHost.Visibility = railed ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
            }
            _host.Content = PageFrame(key, body);

            if (samePage)
            {
                // A rail stop switch is a real page change even though the tab stays: give the
                // new stop the same fade-and-rise every other page entrance gets. Refreshes of
                // the page we are already looking at stay still on purpose.
                if (_pageSwitch)
                {
                    _pageSwitch = false;
                    UiMotion.Enter(_host, _kit.MotionSlow, 8);
                }
                // Picking another rail stop opens that stop at its top: the offset on screen
                // belonged to the page we just left and means nothing here.
                if (_scrollTopOnce)
                {
                    _scrollTopOnce = false;
                    if (_scroll != null) Dispatcher.BeginInvoke(new Action(delegate { _scroll.ScrollToVerticalOffset(0); }));
                    return;
                }
                // Content swapped in place: restore where the user was looking instead of jumping
                // back to the top, and skip the fade/lift entirely.
                if (_scroll != null && keepScroll > 0.5)
                {
                    Dispatcher.BeginInvoke(new Action(delegate { _scroll.ScrollToVerticalOffset(keepScroll); }));
                }
                return;
            }

            // Page transition: the kit entrance, so a tab change moves like everything else.
            UiMotion.Enter(_host, _kit.MotionSlow, 8);
        }

        /// <summary>Re-read every string (language switch) and rebuild the whole window.</summary>
        public void RebuildAll()
        {
            // The ScrollViewer dies with the old Content, so capture the offset first and let
            // SetPage put the freshly built page back at the same place (and skip the transition).
            _pendingScroll = _scroll == null ? 0.0 : _scroll.VerticalOffset;
            _songNowLabel = null;
            if (_railHost != null) _railHost.Content = null;
            Title = Strings.T("app.title");
            if (_shell == null) Content = BuildUi(); else SwapShellChild();
            SetPage(_page);
        }

        UIElement LookPage()
        {
            // The board is a draft, not a mirror, and every stop rebuilds this page: create it
            // here, let BoardStop draw it only while 画板 is the current stop (预设 still touches
            // it -- applying a preset refreshes the board through _preview), and carry the working
            // draft across the rebuild so switching stops does not bin what was dragged.
            // 应用 / 取消 / 刷新 / 模板尺寸 and presets clear it explicitly.
            if (_preview != null)
            {
                _boardDraft = _preview.DraftSnapshot();
                _card.LayoutChanged -= OnCardLayoutChanged;
                _card.LookChanged -= OnCardLookChanged;
            }
            _preview = new CardPreview();
            _preview.FitWidth = 430;
            _preview.ApplyRequested += delegate
            {
                bool saved = _card.SaveModel();
                _boardDraft = null;
                LyricsService.Log("board apply -> layout.ini saved=" + (saved ? "1" : "0"));
                RebuildAll();
            };
            _preview.CancelRequested += delegate { _boardDraft = null; RebuildAll(); };

            // AMC_APPLY_PRESET=<n> applies preset n once at start-up and logs what it did. Preset
            // chips live at the bottom of a scrolled page, which makes them the one control that is
            // awkward to drive from a script; this hook keeps them testable.
            string presetEnv = Environment.GetEnvironmentVariable("AMC_APPLY_PRESET");
            int presetIdx;
            if (presetEnv != null && int.TryParse(presetEnv, out presetIdx) && presetIdx >= 0 && presetIdx < _cfg.Presets.Count)
            {
                Config.LookPreset target = _cfg.Presets[presetIdx];
                Dispatcher.BeginInvoke(new Action(delegate { ApplyPreset(target); }), System.Windows.Threading.DispatcherPriority.Background);
            }

            _card.LookChanged += OnCardLookChanged;
            _preview.BeginDraft(_card, _boardDraft);

            // One stop at a time: only the current stop's rows are built into the page. Building
            // all ten and slicing the finished panel is what broke the card grouping before.
            var box = new StackPanel();
            if (On("color"))
            {
                ColorStop(box);
                _lookBox = box;
                return box;
            }
            if (On("rail.board")) BoardStop(box);
            else if (On("rail.card")) CardStop(box);
            else if (On("rail.title")) TitleStop(box);
            else if (On("rail.artist")) ArtistStop(box);
            else if (On("rail.lyrics")) LyricStop(box);
            else if (On("sec.bar")) BarStop(box);
            else if (On("rail.buttons")) ButtonStop(box);
            else if (On("sec.spectrum")) SpectrumStop(box);
            else if (On("rail.art")) ArtStop(box);
            else PresetStop(box);

            _lookBox = box;
            BuildRail();
            return box;
        }

    }
}
