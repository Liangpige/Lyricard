// ---------------------------------------------------------------------------
// SongOffsetWindow.cs
//
/// Lists every song that carries its own lyric offset, and lets them be edited or
/// deleted. Opened from 【歌词】 → 单曲歌词偏移单独调节 → 查看已有.
// ---------------------------------------------------------------------------
// Why this exists: the nudge buttons on the card tune *one* song once the switch is on,
// and after a few weeks of that the config is full of one-line entries nobody can see.
// This window is the only place that shows the whole set, so it has to be boring and
// direct: a name, the value, two steppers and a cross, plus a "delete all" at the end.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Amc
{
    public class SongOffsetWindow : Window
    {
        static readonly Color Bg = Color.FromRgb(19, 19, 22);
        static readonly Color Hair = Color.FromRgb(42, 42, 48);
        static readonly Color Ink = Color.FromRgb(232, 232, 234);
        static readonly Color Muted = Color.FromRgb(150, 150, 158);

        readonly Config _cfg;
        readonly Action _changed;
        StackPanel _rows;
        TextBlock _foot;

        SongOffsetWindow(Config cfg, Action changed)
        {
            _cfg = cfg;
            _changed = changed;

            Title = Strings.T("page.look.songoff");
            Width = 470;
            Height = 430;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            Topmost = true;
            Background = new SolidColorBrush(Bg);
            WindowStartupLocation = WindowStartupLocation.CenterScreen;

            var root = new Border
            {
                BorderBrush = new SolidColorBrush(Hair),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(18, 14, 18, 14)
            };
            var panel = new StackPanel();

            var head = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 0, 0, 10) };
            var title = new TextBlock
            {
                Text = Strings.T("page.look.songoff"),
                Foreground = new SolidColorBrush(Ink),
                FontSize = 15,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            };
            var close = new TextBlock
            {
                Text = "\u00d7",
                Foreground = new SolidColorBrush(Muted),
                FontSize = 18,
                Margin = new Thickness(10, -2, 0, 0),
                Cursor = Cursors.Hand,
                VerticalAlignment = VerticalAlignment.Center
            };
            // Close on the press, not the release: the header's DragMove would swallow the
            // mouse-up (the window never sees it after a captured drag) and the X looked dead.
            close.PreviewMouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                Close();
            };
            DockPanel.SetDock(close, Dock.Right);
            head.Children.Add(close);
            head.Children.Add(title);
            // Only the title drags, never the whole header: a DragMove started on the header
            // captures the mouse and eats the close button's events.
            title.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e) { try { DragMove(); } catch { } };
            panel.Children.Add(head);

            _rows = new StackPanel();
            var scroll = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Height = 300,
                Content = _rows
            };
            panel.Children.Add(scroll);

            _foot = new TextBlock
            {
                Foreground = new SolidColorBrush(Muted),
                FontSize = 11,
                Margin = new Thickness(0, 8, 0, 0),
                TextWrapping = TextWrapping.Wrap
            };
            panel.Children.Add(_foot);

            var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
            bar.Children.Add(Pill(Strings.T("preset.clearAll"), delegate
            {
                if (_cfg.SongOffsets.Count == 0) return;
                MessageBox.Show(this, Strings.T("songoff.clearAsk"), Title, MessageBoxButton.OK, MessageBoxImage.Warning);
                _cfg.ForgetAllSongOffsets();
                _cfg.Save();
                Notify();
                Build();
            }));
            panel.Children.Add(bar);

            root.Child = panel;
            Content = root;
            Build();
        }

        internal static void Show(Config cfg, Action changed)
        {
            var w = new SongOffsetWindow(cfg, changed);
            w.Show();
        }

        void Notify()
        {
            try { if (_changed != null) _changed(); } catch { }
        }

        void Build()
        {
            _rows.Children.Clear();
            List<string> keys = new List<string>(_cfg.SongOffsets.Keys);
            keys.Sort(delegate(string a, string b)
            { return string.Compare(_cfg.SongNameFor(a), _cfg.SongNameFor(b), StringComparison.CurrentCultureIgnoreCase); });

            if (keys.Count == 0)
            {
                _rows.Children.Add(new TextBlock
                {
                    Text = Strings.T("songoff.empty"),
                    Foreground = new SolidColorBrush(Muted),
                    FontSize = 12,
                    Margin = new Thickness(2, 12, 0, 0),
                    TextWrapping = TextWrapping.Wrap
                });
            }
            for (int i = 0; i < keys.Count; i++) _rows.Children.Add(RowFor(keys[i]));

            _foot.Text = Strings.F("songoff.count", keys.Count.ToString(CultureInfo.InvariantCulture));
        }

        FrameworkElement RowFor(string key)
        {
            string name = _cfg.SongNameFor(key);
            double value = _cfg.SongOffsetFor(key);

            var row = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 0, 0, 4) };

            var cross = new TextBlock
            {
                Text = "\u00d7",
                Foreground = new SolidColorBrush(Muted),
                FontSize = 15,
                Margin = new Thickness(6, 0, 0, 0),
                Cursor = Cursors.Hand,
                VerticalAlignment = VerticalAlignment.Center
            };
            cross.MouseLeftButtonUp += delegate
            {
                _cfg.ForgetSongOffset(key);
                _cfg.Save();
                Notify();
                Build();
            };
            DockPanel.SetDock(cross, Dock.Right);
            row.Children.Add(cross);

            var step = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            step.Children.Add(StepButton("\u2212", delegate { Nudge(key, -0.1); }));
            var val = new TextBlock
            {
                Text = (value > 0 ? "+" : "") + value.ToString("0.0", CultureInfo.InvariantCulture) + "s",
                Foreground = new SolidColorBrush(Ink),
                FontSize = 12,
                Width = 42,
                TextAlignment = TextAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            step.Children.Add(val);
            step.Children.Add(StepButton("+", delegate { Nudge(key, 0.1); }));
            DockPanel.SetDock(step, Dock.Right);
            row.Children.Add(step);

            var label = new TextBlock
            {
                Text = name,
                Foreground = new SolidColorBrush(Ink),
                FontSize = 12,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(2, 0, 8, 0),
                ToolTip = name
            };
            row.Children.Add(label);
            return row;
        }

        void Nudge(string key, double delta)
        {
            double now = Config.Clamp(_cfg.SongOffsetFor(key) + delta, -10.0, 10.0);
            _cfg.SetSongOffset(key, _cfg.SongNameFor(key), now);
            _cfg.Save();
            Notify();
            Build();
        }

        Border StepButton(string text, Action act)
        {
            var b = new Border
            {
                Width = 22,
                Height = 22,
                CornerRadius = new CornerRadius(6),
                Background = new SolidColorBrush(Color.FromRgb(32, 32, 37)),
                BorderBrush = new SolidColorBrush(Hair),
                BorderThickness = new Thickness(1),
                Child = new TextBlock
                {
                    Text = text,
                    Foreground = new SolidColorBrush(Ink),
                    FontSize = 12,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                },
                Cursor = Cursors.Hand,
                Margin = new Thickness(2, 0, 2, 0)
            };
            b.MouseLeftButtonUp += delegate { act(); };
            return b;
        }

        Border Pill(string text, Action act)
        {
            var b = new Border
            {
                Padding = new Thickness(12, 6, 12, 6),
                CornerRadius = new CornerRadius(8),
                Background = new SolidColorBrush(Color.FromRgb(32, 32, 37)),
                BorderBrush = new SolidColorBrush(Hair),
                BorderThickness = new Thickness(1),
                Cursor = Cursors.Hand,
                Margin = new Thickness(0, 0, 8, 0),
                Child = new TextBlock { Text = text, Foreground = new SolidColorBrush(Ink), FontSize = 12 }
            };
            b.MouseLeftButtonUp += delegate { act(); };
            return b;
        }
    }
}
