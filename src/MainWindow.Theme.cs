using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace Amc
{
    public partial class MainWindow
    {
        // ---------------------------------------------------------------------
        // 主题配色 · the control room's own lighting
        //
        // These five palettes repaint the editor only (sidebar, header, cards, sheets,
        // buttons). They are not card looks: card colours live in ThemeKit / the look
        // presets and are intentionally absent here. Config persists just an id.
        // ---------------------------------------------------------------------

        /// <summary>Switches the studio palette, persists the id and rebuilds the whole UI.
        /// The short opacity settle hides the hard widget swap without looking like a blink.</summary>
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
                var settle = new DoubleAnimation(0.72, 1.0, new Duration(TimeSpan.FromMilliseconds(260)));
                settle.EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut };
                _shell.BeginAnimation(UIElement.OpacityProperty, settle);
            }
            try { LyricsService.Log("studio theme -> " + want); } catch { }
        }

        public UIElement ThemePage()
        {
            var root = new StackPanel();
            root.Children.Add(ThemeHero());
            root.Children.Add(ThemePickerCard());
            return root;
        }

        Border ThemeHero()
        {
            var hero = new Border
            {
                CornerRadius = new CornerRadius(18),
                Background = StudioKit.DeepWash(),
                ClipToBounds = true,
                Margin = new Thickness(0, 0, 0, 12),
                MinHeight = 112
            };
            var grid = new Grid { Margin = new Thickness(22, 14, 18, 14) };
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var copy = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            copy.Children.Add(StudioKit.Overline("ATELIER LIGHT  /  FIVE ROOMS", StudioPalette.Gold));
            TextBlock title = StudioKit.Serif(Strings.T("studio.theme.hero.title"), 24.0,
                StudioPalette.DeepText, FontWeights.Normal);
            title.Margin = new Thickness(0, 5, 0, 4);
            copy.Children.Add(title);
            copy.Children.Add(StudioKit.Wrap(StudioKit.Label(Strings.T("studio.theme.hero.subtitle"),
                10.3, StudioPalette.DeepMuted, FontWeights.Normal), 17));
            Grid.SetColumn(copy, 0);
            grid.Children.Add(copy);

            Canvas folio = ThemeFolio();
            folio.Margin = new Thickness(14, 0, 4, 0);
            Grid.SetColumn(folio, 1);
            grid.Children.Add(folio);
            hero.Child = grid;
            return hero;
        }

        // Five little swatch books fanned like a hand of cards. Each one wears its own
        // palette (including its sidebar ink), so the hero itself previews what changes.
        Canvas ThemeFolio()
        {
            var canvas = new Canvas
            {
                Width = 132, Height = 84, IsHitTestVisible = false,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            };
            Color halo = StudioPalette.DeepText;
            for (int r = 0; r < 2; r++)
            {
                double d = r == 0 ? 108 : 78;
                var orbit = new Ellipse
                {
                    Width = d, Height = d, StrokeThickness = 1,
                    Stroke = new SolidColorBrush(Color.FromArgb((byte)(r == 0 ? 22 : 15), halo.R, halo.G, halo.B))
                };
                Canvas.SetLeft(orbit, (132 - d) / 2);
                Canvas.SetTop(orbit, (84 - d) / 2);
                canvas.Children.Add(orbit);
            }

            int[] order = { 0, 4, 1, 3, 2 };
            for (int k = 0; k < order.Length; k++)
            {
                int i = order[k];
                StudioPalette.Scheme s = StudioPalette.Schemes[i];
                var card = new Border
                {
                    Width = 38, Height = 62, CornerRadius = new CornerRadius(6),
                    Background = StudioKit.B(s.Sidebar), BorderBrush = StudioKit.B(s.LineStrong),
                    BorderThickness = new Thickness(1), Padding = new Thickness(5),
                    RenderTransformOrigin = new Point(0.5, 1.0),
                    RenderTransform = new RotateTransform((i - 2) * 13.0)
                };
                var stack = new StackPanel();
                var swatch = new Border
                {
                    Height = 26, CornerRadius = new CornerRadius(3),
                    Background = new LinearGradientBrush(s.TealFill, s.TealHover, 35)
                };
                stack.Children.Add(swatch);
                stack.Children.Add(new Border
                {
                    Height = 3, Width = 18, HorizontalAlignment = HorizontalAlignment.Left,
                    CornerRadius = new CornerRadius(1.5), Background = StudioKit.B(s.Ink),
                    Opacity = 0.86, Margin = new Thickness(0, 5, 0, 0)
                });
                stack.Children.Add(new Border
                {
                    Height = 2, Width = 11, HorizontalAlignment = HorizontalAlignment.Left,
                    CornerRadius = new CornerRadius(1), Background = StudioKit.B(s.Accent),
                    Margin = new Thickness(0, 4, 0, 0)
                });
                card.Child = stack;
                Canvas.SetLeft(card, 46 + (i - 2) * 6);
                Canvas.SetTop(card, 10);
                canvas.Children.Add(card);
            }
            return canvas;
        }

        Border ThemePickerCard()
        {
            StudioPalette.Scheme current = StudioPalette.Find(StudioPalette.CurrentId);
            var stack = new StackPanel();
            Border badge = StudioKit.Pill(Strings.F("studio.theme.current", Strings.T(current.NameKey)),
                StudioPalette.TealSoft, StudioPalette.Teal);
            stack.Children.Add(StudioKit.HeadingRow(Strings.T("studio.theme.pick"), badge));

            TextBlock lead = StudioKit.Wrap(StudioKit.Label(Strings.T("studio.theme.lead"), 10.7,
                StudioPalette.Muted, FontWeights.Normal), 17.5);
            lead.Margin = new Thickness(0, 0, 0, 12);
            stack.Children.Add(lead);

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
            stack.Children.Add(row);
            return StudioKit.Card(stack, 18, 16);
        }

        Border ThemeTile(StudioPalette.Scheme s, bool selected)
        {
            Color rest = selected
                ? StudioPalette.Mix(s.SurfaceAlt, s.Teal, 0.14)
                : s.SurfaceAlt;
            Color lift = selected
                ? StudioPalette.Mix(s.SurfaceAlt, s.Teal, 0.22)
                : StudioPalette.Mix(s.SurfaceAlt, s.Teal, 0.09);
            Color edge = selected ? s.Teal : s.LineStrong;
            SolidColorBrush bg = StudioKit.B(rest);
            SolidColorBrush outline = StudioKit.B(edge);
            var tile = new Border
            {
                Height = 99, CornerRadius = new CornerRadius(12), Background = bg,
                BorderBrush = outline, BorderThickness = new Thickness(selected ? 1.4 : 1.0),
                Cursor = Cursors.Hand, Focusable = true, FocusVisualStyle = null
            };
            var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            stack.Children.Add(ThemeTileMark(s));
            var nameRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 7, 0, 1) };
            if (selected)
            {
                nameRow.Children.Add(new Ellipse
                {
                    Width = 4, Height = 4, Fill = StudioKit.B(s.Teal),
                    VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 5, 0)
                });
            }
            nameRow.Children.Add(StudioKit.Label(Strings.T(s.NameKey), 11.5, s.Ink,
                selected ? FontWeights.Bold : FontWeights.SemiBold));
            stack.Children.Add(nameRow);
            stack.Children.Add(StudioKit.Label(Strings.T(s.NoteKey), 9.0, s.Muted, FontWeights.Normal));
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

        // A tiny elevation of the room: bound sidebar, a title rule, an accent rule. It reads
        // at 46×30 because the hues, not fine text, carry its meaning.
        Border ThemeTileMark(StudioPalette.Scheme s)
        {
            var mark = new Border
            {
                Width = 46, Height = 30, CornerRadius = new CornerRadius(6),
                Background = StudioKit.B(s.Paper), BorderBrush = StudioKit.B(s.LineStrong),
                BorderThickness = new Thickness(1), Padding = new Thickness(4),
                HorizontalAlignment = HorizontalAlignment.Center
            };
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(9) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            var spine = new Border
            {
                CornerRadius = new CornerRadius(2.5),
                Background = new LinearGradientBrush(s.TealFill, s.TealHover, 90)
            };
            g.Children.Add(spine);
            var copy = new StackPanel { Margin = new Thickness(5, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            copy.Children.Add(new Border { Height = 4, Width = 17, HorizontalAlignment = HorizontalAlignment.Left, CornerRadius = new CornerRadius(2), Background = StudioKit.B(s.Teal) });
            copy.Children.Add(new Border { Height = 3, Width = 10, HorizontalAlignment = HorizontalAlignment.Left, CornerRadius = new CornerRadius(1.5), Background = StudioKit.B(s.Accent), Margin = new Thickness(0, 4, 0, 0) });
            copy.Children.Add(new Border { Height = 2, Width = 19, HorizontalAlignment = HorizontalAlignment.Left, CornerRadius = new CornerRadius(1), Background = StudioKit.B(s.Gold), Opacity = 0.76, Margin = new Thickness(0, 3, 0, 0) });
            Grid.SetColumn(copy, 1);
            g.Children.Add(copy);
            mark.Child = g;
            return mark;
        }
    }
}
