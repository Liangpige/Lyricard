using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Amc
{
    public partial class MainWindow
    {
        // ---------------------------------------------------------------------
        // 主题配色 · the control room's own lighting
        //
        // These five palettes repaint the editor only (sidebar, header, sheets,
        // buttons). Card colours stay in ThemeKit / the look presets.
        // ---------------------------------------------------------------------

        /// <summary>Switches the studio palette, persists the id and rebuilds the whole UI.</summary>
        public void StudioThemePreset(string key)
        {
            if (string.IsNullOrEmpty(key)) return;
            string want = StudioPalette.Normalize(key);
            bool changed = (StudioPalette.CurrentId != want) || (StudioPalette.Normalize(_cfg.StudioTheme) != want);
            StudioPalette.Apply(want);
            _cfg.StudioTheme = want;
            if (!changed) return;

            _cfg.SaveDebounced();
            _kit = KitTheme();
            RebuildAll();
            if (_shell != null)
            {
                _shell.BeginAnimation(UIElement.OpacityProperty, null);
                var settle = new DoubleAnimation(0.8, 1.0, new Duration(TimeSpan.FromMilliseconds(220)));
                settle.EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut };
                _shell.BeginAnimation(UIElement.OpacityProperty, settle);
            }
            try { LyricsService.Log("studio theme -> " + want); } catch { }
        }

        /// <summary>Five palette swatches on the bare page. No hero, no badge, no mood copy:
        /// colour is the content, so the swatches carry the choice.</summary>
        public UIElement ThemePage()
        {
            StudioPalette.Scheme current = StudioPalette.Find(StudioPalette.CurrentId);
            var root = new StackPanel();
            TextBlock lead = StudioKit.Wrap(StudioKit.Label(Strings.T("studio.theme.lead"), 11.0,
                StudioPalette.Muted, FontWeights.Normal), 17.5);
            lead.Margin = new Thickness(0, 0, 0, 15);
            root.Children.Add(lead);

            var row = new Grid();
            for (int i = 0; i < StudioPalette.Schemes.Length; i++)
            {
                StudioPalette.Scheme s = StudioPalette.Schemes[i];
                bool selected = s.Id == current.Id;
                Border tile = ThemeTile(s, selected);
                tile.Margin = new Thickness(0, 0, i == StudioPalette.Schemes.Length - 1 ? 0 : 8, 0);
                Grid.SetColumn(tile, i);
                row.ColumnDefinitions.Add(new ColumnDefinition());
                row.Children.Add(tile);
            }
            root.Children.Add(row);
            return root;
        }

        void ThemeSwatch(StackPanel row, Color fill, Color edge)
        {
            row.Children.Add(new Border
            {
                Width = 19, Height = 19, CornerRadius = new CornerRadius(6),
                Background = StudioKit.B(fill),
                BorderBrush = StudioKit.B(edge), BorderThickness = new Thickness(1)
            });
        }

        Border ThemeTile(StudioPalette.Scheme s, bool selected)
        {
            Color rest = selected ? StudioPalette.Mix(s.SurfaceAlt, s.Teal, 0.16) : s.Surface;
            Color lift = StudioPalette.Mix(s.SurfaceAlt, s.Teal, 0.24);
            Color edge = selected ? s.Teal : s.Line;
            SolidColorBrush bg = StudioKit.B(rest);
            SolidColorBrush outline = StudioKit.B(edge);
            var tile = new Border
            {
                Height = 106, CornerRadius = new CornerRadius(12), Background = bg,
                BorderBrush = outline, BorderThickness = new Thickness(selected ? 1.5 : 1.0),
                Cursor = Cursors.Hand, Focusable = true, FocusVisualStyle = null
            };
            var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };

            // Three chips are enough to read the temperature of a palette: primary,
            // clay accent and its text ink. No miniature fake window, no mood adjectives.
            var marks = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            ThemeSwatch(marks, s.TealFill, s.Teal);
            Border accent = new Border
            {
                Width = 19, Height = 19, CornerRadius = new CornerRadius(6), Margin = new Thickness(5, 0, 5, 0),
                Background = StudioKit.B(s.Accent)
            };
            marks.Children.Add(accent);
            ThemeSwatch(marks, s.Ink, s.LineStrong);
            stack.Children.Add(marks);
            TextBlock name = StudioKit.Label(Strings.T(s.NameKey), 11.4, s.Ink,
                selected ? FontWeights.SemiBold : FontWeights.Normal);
            name.HorizontalAlignment = HorizontalAlignment.Center;
            name.Margin = new Thickness(0, 11, 0, 0);
            stack.Children.Add(name);
            tile.Child = stack;

            tile.MouseEnter += delegate { if (!selected) { UiMotion.Color(bg, lift, 120); UiMotion.Color(outline, s.Teal, 120); } };
            tile.MouseLeave += delegate { tile.Opacity = 1.0; if (!selected) { UiMotion.Color(bg, rest, 140); UiMotion.Color(outline, edge, 140); } };
            tile.MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e) { e.Handled = true; tile.Opacity = 0.94; };
            tile.MouseLeftButtonUp += delegate(object sender, MouseButtonEventArgs e)
            {
                e.Handled = true;
                tile.Opacity = 1.0;
                StudioThemePreset(s.Id);
            };
            tile.KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Key == Key.Enter || e.Key == Key.Space) { e.Handled = true; StudioThemePreset(s.Id); }
            };
            return tile;
        }
    }
}
