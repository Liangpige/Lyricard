// ---------------------------------------------------------------------------
// MainWindow.Nav.cs
//
// The studio shell: a bottle-green binding with the six destinations, a pinned
// editorial header, an optional horizontal stop rail, and a scrollable paper sheet.
// Every page keeps its old public entry points; only the chrome and page bodies moved.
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

        /// <summary>Opens the window straight on one page. Used by the tray, the card's
        /// command, and the --page / --settings diagnostics.</summary>
        public void ShowPage(string key)
        {
            SetPage(key);
        }

        static string StudioKicker(string key)
        {
            if (key == "look") return "APPEARANCE";
            if (key == "theme") return "COLOUR STUDIO";
            if (key == "motion") return "MOTION LAB";
            if (key == "lyrics") return "LYRIC ENGINE";
            if (key == "settings") return "SETTINGS";
            if (key == "about") return "COLOPHON";
            return "CONTROL ROOM";
        }

        /// <summary>Small print-style record mark for the binding's masthead.</summary>
        static FrameworkElement StudioBrandMark()
        {
            var c = new Canvas { Width = 28, Height = 28, VerticalAlignment = VerticalAlignment.Center };
            var disc = new Ellipse { Width = 28, Height = 28, Fill = new SolidColorBrush(StudioPalette.VinylWax) };
            Canvas.SetLeft(disc, 0); Canvas.SetTop(disc, 0); c.Children.Add(disc);
            var sheen = StudioPalette.VinylSheen;
            var ring = new Ellipse { Width = 20, Height = 20, Stroke = new SolidColorBrush(Color.FromArgb(115, sheen.R, sheen.G, sheen.B)), StrokeThickness = 1 };
            Canvas.SetLeft(ring, 4); Canvas.SetTop(ring, 4); c.Children.Add(ring);
            var label = new Ellipse { Width = 10, Height = 10, Fill = new SolidColorBrush(StudioPalette.Gold) };
            Canvas.SetLeft(label, 9); Canvas.SetTop(label, 9); c.Children.Add(label);
            var hole = new Ellipse { Width = 3, Height = 3, Fill = new SolidColorBrush(StudioPalette.Sidebar) };
            Canvas.SetLeft(hole, 12.5); Canvas.SetTop(hole, 12.5); c.Children.Add(hole);
            return c;
        }

        UIElement BuildUi()
        {
            _tabBoxes.Clear();
            _tabText.Clear();
            _tabLine.Clear();
            _noDragZones.Clear();
            _studioNavBg.Clear();
            _studioNavFg.Clear();
            _studioNavIco.Clear();
            _studioNavText.Clear();
            _studioNavIcon.Clear();

            var root = new Grid { Background = StudioKit.B(StudioPalette.Paper) };
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(186) });
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            // ---- binding / sidebar ----------------------------------------------------------
            var side = new Border
            {
                Background = StudioKit.B(StudioPalette.Sidebar),
                Child = null
            };
            var sideGrid = new Grid { Margin = new Thickness(14, 23, 14, 16) };
            sideGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            sideGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            sideGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            sideGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            sideGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var brand = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(7, 0, 0, 0) };
            brand.Children.Add(StudioBrandMark());
            var wordmark = StudioKit.Label("Lyricard", 18.5, StudioPalette.SidebarText, FontWeights.Bold, StudioPalette.DisplayFont);
            wordmark.FontStyle = FontStyles.Italic;
            wordmark.Margin = new Thickness(9, 0, 0, 1);
            brand.Children.Add(wordmark);
            sideGrid.Children.Add(brand);

            var subBrand = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(9, 7, 0, 0) };
            subBrand.Children.Add(StudioKit.Label(Strings.T("app.version"), 9.4, StudioPalette.SidebarFaint, FontWeights.SemiBold, "Segoe UI"));
            var dot = StudioKit.Label("\u00b7", 10, StudioPalette.SidebarFaint, FontWeights.Normal);
            dot.Margin = new Thickness(5, 0, 5, 0);
            subBrand.Children.Add(dot);
            subBrand.Children.Add(StudioKit.Label("\u6d6e\u58f0  /  STUDIO", 9.0, StudioPalette.SidebarFaint, FontWeights.SemiBold, "Segoe UI, Microsoft YaHei UI"));
            Grid.SetRow(subBrand, 1);
            sideGrid.Children.Add(subBrand);

            var tabs = new StackPanel { Margin = new Thickness(0, 27, 0, 0) };
            tabs.Children.Add(Tab("home", Strings.T("nav.home")));
            tabs.Children.Add(Tab("look", Strings.T("nav.appearance")));
            tabs.Children.Add(Tab("theme", Strings.T("nav.theme")));
            tabs.Children.Add(Tab("motion", Strings.T("nav.motion")));
            tabs.Children.Add(Tab("lyrics", Strings.T("nav.lyrics")));
            tabs.Children.Add(Tab("settings", Strings.T("nav.settings")));
            tabs.Children.Add(Tab("about", Strings.T("nav.about")));
            Grid.SetRow(tabs, 2);
            sideGrid.Children.Add(tabs);

            // A small sleeve note pinned near the bottom gives the binding its voice.
            var note = new Border
            {
                Background = StudioKit.B(StudioPalette.SidebarRaised),
                CornerRadius = new CornerRadius(13),
                Padding = new Thickness(13, 11, 12, 12),
                Margin = new Thickness(3, 0, 3, 0)
            };
            var noteStack = new StackPanel();
            var noteTop = new StackPanel { Orientation = Orientation.Horizontal };
            var noteDot = new Ellipse { Width = 5, Height = 5, Fill = StudioKit.B(StudioPalette.Gold), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
            noteTop.Children.Add(noteDot);
            noteTop.Children.Add(StudioKit.Overline("SLEEVE NOTES", StudioPalette.Gold));
            noteStack.Children.Add(noteTop);
            // Break the sleeve note by breath, not by the width of the binding.
            var noteLine = StudioKit.Label("\u628a\u6bcf\u4e00\u53e5\uff0c\n\u7559\u5728\u6070\u597d\u7684\u65f6\u523b\u3002", 10.4, StudioPalette.SidebarText, FontWeights.Normal);
            noteLine.Margin = new Thickness(0, 8, 0, 0);
            noteLine.LineHeight = 18;
            noteLine.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            noteLine.TextWrapping = TextWrapping.Wrap;
            noteStack.Children.Add(noteLine);
            note.Child = noteStack;
            Grid.SetRow(note, 4);
            sideGrid.Children.Add(note);
            side.Child = sideGrid;
            side.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                if (e.ButtonState != MouseButtonState.Pressed) return;
                DependencyObject hit = e.OriginalSource as DependencyObject;
                while (hit != null && hit != side)
                {
                    if (_tabBoxes.Contains(hit as FrameworkElement)) return;
                    hit = VisualTreeHelper.GetParent(hit);
                }
                try { DragMove(); } catch { }
            };
            Grid.SetColumn(side, 0);
            root.Children.Add(side);

            // ---- paper / header -------------------------------------------------------------
            var right = new Grid { Background = StudioKit.B(StudioPalette.Paper) };
            right.RowDefinitions.Add(new RowDefinition { Height = new GridLength(65) });
            right.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            right.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            var header = new Grid { Background = Brushes.Transparent, Margin = new Thickness(28, 12, 20, 0) };
            header.ColumnDefinitions.Add(new ColumnDefinition());
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            _studioKickerText = StudioKit.Overline("CONTROL ROOM", StudioPalette.Brass);
            _studioKickerText.Margin = new Thickness(1, 0, 0, 2);
            titles.Children.Add(_studioKickerText);
            _studioTitleText = StudioKit.Label(Strings.T("nav.home"), 20.5, StudioPalette.Ink, FontWeights.SemiBold);
            _studioTitleText.FontFamily = new FontFamily("Noto Serif SC, SimSun");
            titles.Children.Add(_studioTitleText);
            Grid.SetColumn(titles, 0);
            header.Children.Add(titles);

            var controls = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
            _navUpdate = new Border
            {
                Height = 26,
                CornerRadius = new CornerRadius(StudioKit.ButtonRadius),
                Background = StudioKit.B(StudioPalette.Teal),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0),
                Visibility = Visibility.Collapsed,
                Cursor = Cursors.Hand
            };
            var navUpdText = StudioKit.Label(Strings.T("nav.update"), 10.5, StudioPalette.OnAccent, FontWeights.SemiBold);
            navUpdText.Margin = new Thickness(11, 0, 11, 0);
            _navUpdate.Child = navUpdText;
            _navUpdate.MouseLeftButtonUp += delegate { UpdateButton(); };
            controls.Children.Add(_navUpdate);
            RefreshNavUpdate();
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
            Grid.SetColumn(controls, 1);
            header.Children.Add(controls);
            _noDragZones.Add(controls);
            header.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                if (e.ButtonState != MouseButtonState.Pressed) return;
                DependencyObject hit = e.OriginalSource as DependencyObject;
                while (hit != null && hit != header)
                {
                    if (_noDragZones.Contains(hit as FrameworkElement)) return;
                    hit = VisualTreeHelper.GetParent(hit);
                }
                try { DragMove(); } catch { }
            };
            Grid.SetRow(header, 0);
            right.Children.Add(header);

            // Horizontal stop rail. It lives in its own auto row above the scrolling sheet, so
            // Home/Lyrics/etc lose both the rail width and its gutter entirely when collapsed.
            _railHost = new ContentControl
            {
                Margin = new Thickness(28, 0, 28, 0),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Top,
                Visibility = Visibility.Collapsed,
                Focusable = false
            };
            Grid.SetRow(_railHost, 1);
            right.Children.Add(_railHost);

            _host = new ContentControl { Focusable = false };
            var gutter = new Border { Padding = new Thickness(28, 10, 28, 28), Child = _host };
            FrameworkElement scrollHost;
            var body = UiKit.Scroll(_kit, gutter, StudioPalette.Paper, out scrollHost);
            Grid.SetRow(scrollHost, 2);
            right.Children.Add(scrollHost);
            _scroll = body;
            Grid.SetColumn(right, 1);
            root.Children.Add(right);

            var clip = new RectangleGeometry();
            root.Clip = clip;
            root.SizeChanged += delegate
            {
                clip.Rect = new Rect(0, 0, root.ActualWidth, root.ActualHeight);
                clip.RadiusX = clip.RadiusY = CornerR - 1;
            };
            return new Border
            {
                Background = StudioKit.B(StudioPalette.Paper),
                BorderBrush = StudioKit.B(StudioPalette.LineStrong),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(CornerR),
                Child = root
            };
        }

        /// <summary>A sidebar destination: line icon, label, and shared brushes. The whole
        /// 41 px rounded row is hit-testable; the active state is a raised green slip with a brass icon.</summary>
        UIElement Tab(string key, string text)
        {
            var bg = new SolidColorBrush(Color.FromArgb(0, StudioPalette.SidebarRaised.R, StudioPalette.SidebarRaised.G, StudioPalette.SidebarRaised.B));
            var fg = new SolidColorBrush(StudioPalette.SidebarDim);
            var ico = new SolidColorBrush(StudioPalette.SidebarDim);
            var label = StudioKit.Label(text, 11.7, StudioPalette.SidebarDim, FontWeights.SemiBold);
            label.Foreground = fg;
            var icon = StudioIcons.Make(key, ico);
            icon.Margin = new Thickness(0, 0, 11, 0);
            var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 0, 0) };
            row.Children.Add(icon);
            row.Children.Add(label);
            var box = new Border
            {
                Height = 41,
                CornerRadius = new CornerRadius(12),
                Background = bg,
                Child = row,
                Cursor = Cursors.Hand,
                Focusable = false,
                Margin = new Thickness(0, 0, 0, 4)
            };
            box.MouseEnter += delegate
            {
                if (_page == key) return;
                UiMotion.Color(bg, StudioPalette.SidebarRaised, 130);
                UiMotion.Color(fg, StudioPalette.SidebarText, 130);
                UiMotion.Color(ico, StudioPalette.SidebarText, 130);
            };
            box.MouseLeave += delegate
            {
                if (_page == key) return;
                UiMotion.Color(bg, Color.FromArgb(0, StudioPalette.SidebarRaised.R, StudioPalette.SidebarRaised.G, StudioPalette.SidebarRaised.B), 190);
                UiMotion.Color(fg, StudioPalette.SidebarDim, 190);
                UiMotion.Color(ico, StudioPalette.SidebarDim, 190);
            };
            box.PreviewMouseLeftButtonDown += delegate { UiMotion.Opacity(box, 0.72, 70); };
            box.PreviewMouseLeftButtonUp += delegate { UiMotion.Opacity(box, 1.0, 170); };
            box.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                UiMotion.Opacity(box, 1.0, 170);
                if (_page != key) SetPage(key);
            };
            _tabBoxes.Add(box);
            _studioNavBg[key] = bg;
            _studioNavFg[key] = fg;
            _studioNavIco[key] = ico;
            _studioNavText[key] = label;
            _studioNavIcon[key] = icon;
            return box;
        }

        void PaintNav(string active, bool animate)
        {
            Color clear = Color.FromArgb(0, StudioPalette.SidebarRaised.R, StudioPalette.SidebarRaised.G, StudioPalette.SidebarRaised.B);
            foreach (var kv in _studioNavBg)
            {
                bool on = kv.Key == active;
                SolidColorBrush bg = kv.Value;
                SolidColorBrush fg = _studioNavFg[kv.Key];
                SolidColorBrush ico = _studioNavIco[kv.Key];
                Color bgTo = on ? StudioPalette.SidebarRaised : clear;
                Color fgTo = on ? StudioPalette.SidebarText : StudioPalette.SidebarDim;
                Color icoTo = on ? StudioPalette.Gold : StudioPalette.SidebarDim;
                if (animate)
                {
                    UiMotion.Color(bg, bgTo, 180);
                    UiMotion.Color(fg, fgTo, 170);
                    UiMotion.Color(ico, icoTo, 170);
                }
                else
                {
                    bg.BeginAnimation(SolidColorBrush.ColorProperty, null); bg.Color = bgTo;
                    fg.BeginAnimation(SolidColorBrush.ColorProperty, null); fg.Color = fgTo;
                    ico.BeginAnimation(SolidColorBrush.ColorProperty, null); ico.Color = icoTo;
                }
            }
        }

        void SetPage(string key)
        {
            // Re-rendering the page we are already on (toggling an option, applying a preset,
            // clearing the cache) must not replay the page-in animation; that read as a twitch.
            bool samePage = (key == _page) && (_host != null);
            double keepScroll = _pendingScroll > 0.5
                ? _pendingScroll
                : (_scroll == null ? 0.0 : _scroll.VerticalOffset);
            _pendingScroll = 0.0;
            LyricsService.Log("main page -> " + key + (samePage ? " (refresh)" : ""));
            _page = key;
            PaintNav(key, !samePage);
            if (_studioTitleText != null) _studioTitleText.Text = Strings.T(key == "look" ? "nav.appearance" : "nav." + key);
            if (_studioKickerText != null)
            {
                _studioKickerText.Text = StudioKicker(key);
                _studioKickerText.Foreground = StudioKit.B(StudioPalette.Brass);
            }

            // Opening a railed tab from elsewhere lays its stops down once; switching stops in the
            // same tab only recolours the active chip.
            if (!samePage && (key == "look" || key == "settings")) _railFresh = true;

            UIElement body;
            if (key == "look") body = LookPage();
            else if (key == "theme") body = ThemePage();
            else if (key == "motion") body = MotionPage();
            else if (key == "lyrics") body = LyricsPage();
            else if (key == "settings") body = SettingsPage();
            else if (key == "about") body = AboutPage();
            else body = HomePage();
            _sectionCount = 0;
            if (_railHost != null)
            {
                bool railed = (key == "look" && _lookPage != "color") || key == "settings";
                if (!railed) _railHost.Content = null;
                _railHost.Visibility = railed ? Visibility.Visible : Visibility.Collapsed;
                if (railed) _railHost.Margin = new Thickness(28, 0, 28, 2);
            }
            _host.Content = PageFrame(key, body);

            if (samePage)
            {
                // A stop switch is a real page change even though the tab stays: give the new
                // sheet the same fade-and-rise, staggered by its own short distance.
                if (_pageSwitch)
                {
                    _pageSwitch = false;
                    UiMotion.Enter(_host, _kit.MotionSlow, 9);
                }
                if (_scrollTopOnce)
                {
                    _scrollTopOnce = false;
                    if (_scroll != null) Dispatcher.BeginInvoke(new Action(delegate { _scroll.ScrollToVerticalOffset(0); }));
                    return;
                }
                if (_scroll != null && keepScroll > 0.5)
                {
                    Dispatcher.BeginInvoke(new Action(delegate { _scroll.ScrollToVerticalOffset(keepScroll); }));
                }
                return;
            }

            UiMotion.Enter(_host, _kit.MotionSlow, 11);
        }

        /// <summary>Re-read every string (language switch) and rebuild the whole window.</summary>
        public void RebuildAll()
        {
            _pendingScroll = _scroll == null ? 0.0 : _scroll.VerticalOffset;
            _songNowLabel = null;
            if (_railHost != null) _railHost.Content = null;
            Title = Strings.T("app.title");
            if (_shell == null) Content = BuildUi(); else SwapShellChild();
            SetPage(_page);
        }

        // Developer-only entry points used by the --settings-sub / --look-sub and
        // --studio-scroll startup switches. They select a real UI state, so a screenshot
        // exercises the same builders as a mouse click does.
        public void ShowStudioState(string page, string sub)
        {
            if (page == "look" && !string.IsNullOrEmpty(sub)) _lookPage = sub;
            if (page == "settings" && !string.IsNullOrEmpty(sub)) _settingsPage = sub;
            ShowPage(page);
        }

        public void ScrollStudio(double offset)
        {
            if (_scroll != null) _scroll.ScrollToVerticalOffset(Math.Max(0, offset));
        }

        UIElement LookPage()
        {
            if (_preview != null)
            {
                _boardDraft = _preview.DraftSnapshot();
                _card.LayoutChanged -= OnCardLayoutChanged;
                _card.LookChanged -= OnCardLookChanged;
            }
            _preview = new CardPreview();
            _preview.FitWidth = 482;
            _preview.ApplyRequested += delegate
            {
                bool saved = _card.SaveModel();
                _boardDraft = null;
                LyricsService.Log("board apply -> layout.ini saved=" + (saved ? "1" : "0"));
                RebuildAll();
            };
            _preview.CancelRequested += delegate { _boardDraft = null; RebuildAll(); };

            string presetEnv = Environment.GetEnvironmentVariable("AMC_APPLY_PRESET");
            int presetIdx;
            if (presetEnv != null && int.TryParse(presetEnv, out presetIdx) && presetIdx >= 0 && presetIdx < _cfg.Presets.Count)
            {
                Config.LookPreset target = _cfg.Presets[presetIdx];
                Dispatcher.BeginInvoke(new Action(delegate { ApplyPreset(target); }), System.Windows.Threading.DispatcherPriority.Background);
            }

            _card.LookChanged += OnCardLookChanged;
            _preview.BeginDraft(_card, _boardDraft);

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
