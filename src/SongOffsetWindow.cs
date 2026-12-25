// ---------------------------------------------------------------------------
// SongOffsetWindow.cs
//
// 【歌词】 → 单曲歌词偏移单独调节 → 查看已有
// The per-song offsets are a small ledger: a title, how far it is nudged, and two
// quiet steppers. The window is intentionally light and unadorned so it reads
// like a page from the same binder as the main studio, not a stray popup.
//
// Behaviour kept from the dark original:
//  * Show(cfg, changed) opens modeless so it can sit beside the lyric page.
//  * ±0.1 s, clamped to ±10 s; every step saves immediately and notifies the card.
//  * × removes one entry; "全部删除" confirms once, clears all, saves, refreshes.
//  * The list is sorted by display name (current culture, case-insensitive).
// ---------------------------------------------------------------------------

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
        readonly Config _cfg;
        readonly Action _changed;
        StackPanel _rows;
        FrameworkElement _rowsHost;
        TextBlock _foot;

        SongOffsetWindow(Config cfg, Action changed)
        {
            _cfg = cfg;
            _changed = changed;

            Title = Strings.T("page.look.songoff");
            Width = 510;
            Height = 490;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            AllowsTransparency = true;
            ShowInTaskbar = false;
            Topmost = true;
            Background = Brushes.Transparent;
            UseLayoutRounding = true;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;

            var shell = new Grid { Margin = new Thickness(14) };
            var frame = new Border
            {
                Background = StudioKit.B(StudioPalette.Surface),
                BorderBrush = StudioKit.B(StudioPalette.LineStrong),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(18),
                Padding = new Thickness(24, 19, 24, 20)
            };
            var panel = new StackPanel();
            frame.Child = panel;
            shell.Children.Add(frame);
            Content = shell;

            DockPanel head = StudioKit.DialogHeader(this, "PER-SONG LEDGER", Strings.T("page.look.songoff"), delegate { Close(); });
            head.Margin = new Thickness(0, 0, 0, 10);
            panel.Children.Add(head);

            TextBlock intro = StudioKit.Hint(Strings.T("page.look.songoff") + "  ·  0.1 s  /  step    ·    Esc");
            intro.Margin = new Thickness(0, 0, 6, 11);
            panel.Children.Add(intro);
            panel.Children.Add(new Border { Height = 1, Background = StudioKit.B(StudioPalette.Line), Margin = new Thickness(0, 0, 0, 9) });

            _rows = new StackPanel();
            _rows.Margin = new Thickness(0, 0, 10, 0);
            UiKit.Scroll(UiTheme.Light(), _rows, StudioPalette.Surface, out _rowsHost);
            _rowsHost.Height = 270;
            panel.Children.Add(_rowsHost);

            _foot = StudioKit.Label("", 10.8, StudioPalette.Muted, FontWeights.Normal);
            _foot.Margin = new Thickness(2, 9, 0, 0);
            _foot.TextWrapping = TextWrapping.Wrap;
            panel.Children.Add(_foot);

            var bar = new Grid { Margin = new Thickness(0, 12, 0, 0) };
            bar.ColumnDefinitions.Add(new ColumnDefinition());
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            TextBlock tip = StudioKit.Label("", 10.2, StudioPalette.Faint, FontWeights.Normal, "Consolas, Segoe UI");
            tip.VerticalAlignment = VerticalAlignment.Center;
            tip.Text = "LEDGER / STUDIO";
            bar.Children.Add(tip);
            Border clear = StudioKit.Button(Strings.T("preset.clearAll"), delegate
            {
                if (_cfg.SongOffsets.Count == 0) return;
                MessageBox.Show(this, Strings.T("songoff.clearAsk"), Title, MessageBoxButton.OK, MessageBoxImage.Warning);
                _cfg.ForgetAllSongOffsets();
                _cfg.Save();
                Notify();
                Build();
            }, "danger", true);
            Grid.SetColumn(clear, 1);
            bar.Children.Add(clear);
            panel.Children.Add(bar);

            KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Escape) { e.Handled = true; Close(); }
            };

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

            _rowsHost.Height = keys.Count == 0 ? 88 : Math.Min(270, Math.Max(54, keys.Count * 53));
            Height = 220 + _rowsHost.Height;

            if (keys.Count == 0)
            {
                var empty = new Border
                {
                    Background = StudioKit.B(StudioPalette.SurfaceAlt),
                    CornerRadius = new CornerRadius(12),
                    Padding = new Thickness(15, 17, 15, 17),
                    Margin = new Thickness(0, 4, 2, 4),
                    Child = StudioKit.Label(Strings.T("songoff.empty"), 12, StudioPalette.Muted, FontWeights.Normal)
                };
                ((TextBlock)((Border)empty).Child).TextWrapping = TextWrapping.Wrap;
                _rows.Children.Add(empty);
            }
            for (int i = 0; i < keys.Count; i++) _rows.Children.Add(RowFor(keys[i]));

            _foot.Text = Strings.F("songoff.count", keys.Count.ToString(CultureInfo.InvariantCulture));
        }

        FrameworkElement RowFor(string key)
        {
            string name = _cfg.SongNameFor(key);
            double value = _cfg.SongOffsetFor(key);

            var row = new Border
            {
                Background = StudioKit.B(StudioPalette.SurfaceAlt),
                BorderBrush = StudioKit.B(StudioPalette.Line),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(11),
                Padding = new Thickness(13, 7, 8, 7),
                Margin = new Thickness(0, 0, 2, 6)
            };
            var line = new Grid();
            line.ColumnDefinitions.Add(new ColumnDefinition());
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            TextBlock label = StudioKit.Label(name, 12.2, StudioPalette.Ink, FontWeights.Medium);
            label.TextTrimming = TextTrimming.CharacterEllipsis;
            label.VerticalAlignment = VerticalAlignment.Center;
            label.Margin = new Thickness(1, 0, 10, 0);
            label.ToolTip = name;
            line.Children.Add(label);

            var step = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            step.Children.Add(StepButton("\u2212", delegate { Nudge(key, -0.1); }));
            var val = StudioKit.Label((value > 0 ? "+" : "") + value.ToString("0.0", CultureInfo.InvariantCulture) + "s", 12.0,
                value < 0 ? StudioPalette.Teal : StudioPalette.Ink, FontWeights.Medium);
            val.Width = 50;
            val.TextAlignment = TextAlignment.Center;
            val.VerticalAlignment = VerticalAlignment.Center;
            step.Children.Add(val);
            step.Children.Add(StepButton("+", delegate { Nudge(key, 0.1); }));
            Grid.SetColumn(step, 1);
            line.Children.Add(step);

            Border cross = StudioKit.CloseGlyph(delegate
            {
                _cfg.ForgetSongOffset(key);
                _cfg.Save();
                Notify();
                Build();
            });
            cross.Width = 28;
            cross.Height = 28;
            cross.Margin = new Thickness(4, 0, 0, 0);
            cross.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(cross, 2);
            line.Children.Add(cross);

            row.Child = line;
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
            var dot = StudioKit.B(StudioPalette.SurfaceAlt);
            var b = new Border
            {
                Width = 27,
                Height = 27,
                CornerRadius = new CornerRadius(9),
                Background = dot,
                BorderBrush = StudioKit.B(StudioPalette.LineStrong),
                BorderThickness = new Thickness(1),
                Cursor = Cursors.Hand,
                Margin = new Thickness(2, 0, 2, 0),
                Child = StudioKit.Label(text, 13, StudioPalette.Ink, FontWeights.Medium)
            };
            ((TextBlock)b.Child).HorizontalAlignment = HorizontalAlignment.Center;
            ((TextBlock)b.Child).VerticalAlignment = VerticalAlignment.Center;
            b.MouseEnter += delegate { UiMotion.Color(dot, StudioPalette.PaperDeep, 120); };
            b.MouseLeave += delegate { UiMotion.Color(dot, StudioPalette.SurfaceAlt, 160); };
            b.MouseLeftButtonUp += delegate { act(); };
            return b;
        }
    }
}
