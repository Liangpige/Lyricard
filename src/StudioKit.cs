using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace Amc
{
    /// <summary>
    /// A small, self-contained control set for the studio-style control panel. It is
    /// deliberately separate from UiKit: the old kit was a dark monochrome form builder;
    /// these controls are quiet and editorial, with a few restrained hover/selection motions.
    /// C# 5, code-only, no external dependencies.
    /// </summary>
    public static partial class StudioKit
    {
        /// <summary>Corner radius shared by every action button and close glyph.
        /// Controls are quietly tailored rectangles, never capsules; only true
        /// switches, knobs and swatches keep their circular form.</summary>
        public const double ButtonRadius = 8.0;

        public static SolidColorBrush B(Color c)
        {
            return new SolidColorBrush(c);
        }

        public static TextBlock Label(string text, double size, Color color, FontWeight weight)
        {
            return Label(text, size, color, weight, StudioPalette.UiFont);
        }

        public static TextBlock Label(string text, double size, Color color, FontWeight weight, string family)
        {
            var t = new TextBlock
            {
                Text = text,
                FontSize = size,
                Foreground = B(color),
                FontWeight = weight,
                VerticalAlignment = VerticalAlignment.Center,
                FontFamily = new FontFamily(family)
            };
            TextOptions.SetTextFormattingMode(t, TextFormattingMode.Display);
            return t;
        }

        public static TextBlock Wrap(TextBlock text, double lineHeight)
        {
            text.TextWrapping = TextWrapping.Wrap;
            text.LineHeight = lineHeight;
            text.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            return text;
        }

        public static TextBlock Hint(string text)
        {
            var t = Label(text, 10.8, StudioPalette.Faint, FontWeights.Normal);
            Wrap(t, 16.5);
            return t;
        }

        public static TextBlock Overline(string text, Color color)
        {
            var t = Label(text, 9.6, color, FontWeights.Bold);
            t.FontFamily = new FontFamily("Segoe UI, Microsoft YaHei UI");
            return t;
        }

        public static Border Card(UIElement child)
        {
            return Card(child, 18, 16);
        }

        public static Border Card(UIElement child, double leftRight, double topBottom)
        {
            var b = new Border
            {
                CornerRadius = new CornerRadius(15),
                Background = B(StudioPalette.Surface),
                BorderBrush = B(StudioPalette.Line),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(leftRight, topBottom, leftRight, topBottom),
                Margin = new Thickness(0, 0, 0, 12),
                Child = child
            };
            return b;
        }

        /// <summary>A printed-looking small square used before card headings.</summary>
        public static FrameworkElement Mark(Color color)
        {
            return new Border
            {
                Width = 12,
                Height = 3,
                CornerRadius = new CornerRadius(2),
                Background = B(color),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0)
            };
        }

        /// <summary>Card heading: a short accent rule followed by a semi-bold title.</summary>
        public static FrameworkElement Heading(string title)
        {
            return Heading(title, StudioPalette.Brass);
        }

        public static FrameworkElement Heading(string title, Color accent)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 11) };
            row.Children.Add(Mark(accent));
            row.Children.Add(Label(title, 13.2, StudioPalette.Ink, FontWeights.SemiBold));
            return row;
        }

        public static FrameworkElement HeadingRow(string title, UIElement right)
        {
            var g = new Grid { Margin = new Thickness(0, 0, 0, 11) };
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            row.Children.Add(Mark(StudioPalette.Brass));
            row.Children.Add(Label(title, 13.2, StudioPalette.Ink, FontWeights.SemiBold));
            Grid.SetColumn(row, 0);
            g.Children.Add(row);
            if (right is FrameworkElement) ((FrameworkElement)right).VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(right, 1);
            g.Children.Add(right);
            return g;
        }

        /// <summary>Small metadata tag. Kept rectangular like the rest of the chrome.</summary>
        public static Border Pill(string text, Color bg, Color fg)
        {
            return new Border
            {
                Background = B(bg),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(9, 3, 9, 4),
                Child = Label(text, 10.2, fg, FontWeights.SemiBold)
            };
        }

        /// <summary>One of the studio's action buttons. Returns a Border so older callers can keep
        /// assigning Margin / IsEnabled / Opacity just like before.</summary>
        public static Border Button(string text, Action act, string kind)
        {
            return Button(text, act, kind, false);
        }

        public static Border Button(string text, Action act, string kind, bool small)
        {
            Color baseBg, hoverBg, border, fg;
            if (kind == "primary")
            {
                // Quiet primary action: celadon foil on charcoal, never a neon wash.
                baseBg = StudioPalette.TealFill; hoverBg = StudioPalette.TealHover;
                border = StudioPalette.TealFill; fg = StudioPalette.OnAccent;
            }
            else if (kind == "dark")
            {
                baseBg = StudioPalette.TealFill; hoverBg = StudioPalette.TealHover;
                border = StudioPalette.TealFill; fg = StudioPalette.OnAccent;
            }
            else if (kind == "danger")
            {
                baseBg = StudioPalette.DangerSoft; hoverBg = Color.FromRgb(66, 38, 31);
                border = StudioPalette.DangerLine; fg = StudioPalette.Danger;
            }
            else if (kind == "gold")
            {
                baseBg = StudioPalette.Gold; hoverBg = Color.FromRgb(222, 201, 162);
                border = StudioPalette.Gold; fg = StudioPalette.Paper;
            }
            else if (kind == "ghost")
            {
                baseBg = Color.FromArgb(0, StudioPalette.Paper.R, StudioPalette.Paper.G, StudioPalette.Paper.B);
                hoverBg = StudioPalette.SurfaceHover;
                border = baseBg; fg = StudioPalette.Muted;
            }
            else
            {
                baseBg = StudioPalette.SurfaceAlt; hoverBg = StudioPalette.SurfaceHover;
                border = StudioPalette.LineStrong; fg = StudioPalette.Ink;
            }

            var bgBrush = new SolidColorBrush(baseBg);
            var fgBrush = new SolidColorBrush(fg);
            var borderBrush = new SolidColorBrush(border);
            var label = Label(text, small ? 11.1 : 12.1, fg, FontWeights.SemiBold);
            label.Foreground = fgBrush;
            var host = new Border
            {
                Background = bgBrush,
                BorderBrush = borderBrush,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(ButtonRadius),
                Height = small ? 28 : 32,
                Padding = new Thickness(small ? 11 : 15, 0, small ? 11 : 15, 0),
                Cursor = Cursors.Hand,
                Focusable = false,
                Child = label,
                RenderTransformOrigin = new Point(0.5, 0.5)
            };
            host.MouseEnter += delegate
            {
                if (!host.IsEnabled) return;
                UiMotion.Color(bgBrush, hoverBg, 110);
            };
            host.MouseLeave += delegate
            {
                UiMotion.Color(bgBrush, baseBg, 170);
                UiMotion.Opacity(host, 1.0, 140);
            };
            host.PreviewMouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                if (!host.IsEnabled) return;
                UiMotion.Opacity(host, 0.74, 70);
            };
            host.PreviewMouseLeftButtonUp += delegate { UiMotion.Opacity(host, 1.0, 150); };
            host.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                if (!host.IsEnabled) return;
                e.Handled = true;
                UiMotion.Opacity(host, 1.0, 150);
                try { if (act != null) act(); } catch { }
            };
            return host;
        }

        /// <summary>An accessible pill switch: real colour interpolation, sliding thumb, local state.</summary>
        public static UIElement Toggle(bool on, Action<bool> apply, bool enabled)
        {
            var trackBrush = new SolidColorBrush(on ? StudioPalette.TealFill : StudioPalette.TrackOff);
            var thumb = new Border
            {
                Width = 18,
                Height = 18,
                CornerRadius = new CornerRadius(9),
                Background = B(on ? StudioPalette.OnAccent : Color.FromRgb(201, 196, 183)),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(4, 0, 0, 0),
                IsHitTestVisible = false
            };
            var slider = new TranslateTransform(on ? 20 : 0, 0);
            thumb.RenderTransform = slider;
            var track = new Border
            {
                Width = 46,
                Height = 26,
                CornerRadius = new CornerRadius(13),
                Background = trackBrush,
                Child = thumb,
                Cursor = enabled ? Cursors.Hand : Cursors.Arrow,
                Opacity = enabled ? 1.0 : 0.36,
                Focusable = false,
                IsEnabled = enabled,
                VerticalAlignment = VerticalAlignment.Center
            };
            bool state = on;
            track.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                if (!enabled) return;
                e.Handled = true;
                state = !state;
                UiMotion.Color(trackBrush, state ? StudioPalette.TealFill : StudioPalette.TrackOff, 165);
                var move = new DoubleAnimation(state ? 20 : 0, TimeSpan.FromMilliseconds(190));
                move.EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut };
                slider.BeginAnimation(TranslateTransform.XProperty, move);
                UiMotion.Opacity(track, 0.8, 70);
                UiMotion.Opacity(track, 1.0, 170);
                try { if (apply != null) apply(state); } catch { }
            };
            return track;
        }

        public static UIElement Segmented(string[] labels, int selected, Action<int> pick)
        {
            var outer = new Border
            {
                Background = B(StudioPalette.PaperDeep),
                BorderBrush = B(StudioPalette.Line),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(3),
                HorizontalAlignment = HorizontalAlignment.Left
            };
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            var items = new List<SegItem>();
            int chosenIndex = selected;
            for (int i = 0; i < labels.Length; i++)
            {
                var item = new SegItem();
                item.Bg = new SolidColorBrush(Color.FromArgb(0, StudioPalette.Paper.R, StudioPalette.Paper.G, StudioPalette.Paper.B));
                item.Fg = new SolidColorBrush(StudioPalette.Muted);
                item.Txt = Label(labels[i], 11.8, StudioPalette.Muted, FontWeights.SemiBold);
                item.Txt.Foreground = item.Fg;
                item.Txt.HorizontalAlignment = HorizontalAlignment.Center;
                var b = new Border
                {
                    Height = 30,
                    CornerRadius = new CornerRadius(9),
                    Padding = new Thickness(12, 0, 12, 0),
                    Background = item.Bg,
                    Child = item.Txt,
                    Cursor = Cursors.Hand,
                    Focusable = false
                };
                item.Box = b;
                int index = i;
                b.MouseEnter += delegate
                {
                    if (index == chosenIndex) return;
                    UiMotion.Color(item.Bg, StudioPalette.SurfaceHover, 110);
                    UiMotion.Color(item.Fg, StudioPalette.Ink, 110);
                };
                b.MouseLeave += delegate
                {
                    if (index == chosenIndex) return;
                    UiMotion.Color(item.Bg, Color.FromArgb(0, StudioPalette.Paper.R, StudioPalette.Paper.G, StudioPalette.Paper.B), 170);
                    UiMotion.Color(item.Fg, StudioPalette.Muted, 170);
                };
                b.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
                {
                    if (index == chosenIndex) return;
                    e.Handled = true;
                    chosenIndex = index;
                    PaintSegments(items, index, true);
                    UiMotion.Opacity(outer, 0.82, 60);
                    UiMotion.Opacity(outer, 1.0, 170);
                    try { if (pick != null) pick(index); } catch { }
                };
                items.Add(item);
                row.Children.Add(b);
            }
            PaintSegments(items, selected, false);
            outer.Child = row;
            return outer;
        }

        sealed class SegItem
        {
            public Border Box;
            public TextBlock Txt;
            public SolidColorBrush Bg;
            public SolidColorBrush Fg;
        }

        static void PaintSegments(List<SegItem> items, int chosen, bool animate)
        {
            for (int i = 0; i < items.Count; i++)
            {
                bool on = i == chosen;
                SegItem item = items[i];
                Color bg = on ? StudioPalette.TealFill : Color.FromArgb(0, StudioPalette.Paper.R, StudioPalette.Paper.G, StudioPalette.Paper.B);
                Color fg = on ? StudioPalette.OnAccent : StudioPalette.Muted;
                if (animate)
                {
                    UiMotion.Color(item.Bg, bg, 170);
                    UiMotion.Color(item.Fg, fg, 170);
                }
                else
                {
                    item.Bg.BeginAnimation(SolidColorBrush.ColorProperty, null);
                    item.Fg.BeginAnimation(SolidColorBrush.ColorProperty, null);
                    item.Bg.Color = bg;
                    item.Fg.Color = fg;
                }
            }
        }

        public static UIElement ToggleRow(string title, string hint, bool on, Action<bool> apply, bool enabled)
        {
            var box = new StackPanel();
            var head = new Grid();
            head.ColumnDefinitions.Add(new ColumnDefinition());
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var label = Label(title, 12.1, enabled ? StudioPalette.Ink : StudioPalette.Faint, FontWeights.Medium);
            head.Children.Add(label);
            UIElement sw = Toggle(on, apply, enabled);
            Grid.SetColumn(sw, 1);
            head.Children.Add(sw);
            box.Children.Add(head);
            if (!string.IsNullOrEmpty(hint))
            {
                TextBlock h = Hint(hint);
                h.Margin = new Thickness(0, 6, 0, 0);
                box.Children.Add(h);
            }
            return box;
        }

        /// <summary>The stepper used throughout the appearance pages: an inclusive field with
        /// a real value readout and disabled ends instead of dead clicks.</summary>
        public static UIElement Stepper(double value, double min, double max, double step, string fmt, Action<double> apply)
        {
            double cur = value;
            if (cur < min) cur = min;
            if (cur > max) cur = max;
            var valueText = Label(cur.ToString(fmt, CultureInfo.InvariantCulture), 12.0,
                StudioPalette.Ink, FontWeights.SemiBold, StudioDisplayFontForNumbers());
            valueText.HorizontalAlignment = HorizontalAlignment.Center;
            valueText.MinWidth = 42;
            valueText.TextAlignment = TextAlignment.Center;
            var minusText = Label("\u2212", 15, StudioPalette.Ink, FontWeights.Medium, "Segoe UI");
            minusText.HorizontalAlignment = HorizontalAlignment.Center;
            var plusText = Label("+", 15, StudioPalette.Ink, FontWeights.Medium, "Segoe UI");
            plusText.HorizontalAlignment = HorizontalAlignment.Center;
            Color clear = Color.FromArgb(0, StudioPalette.Paper.R, StudioPalette.Paper.G, StudioPalette.Paper.B);
            var minusBg = new SolidColorBrush(clear);
            var plusBg = new SolidColorBrush(clear);
            var minus = new Border
            {
                Width = 30, Height = 28, CornerRadius = new CornerRadius(8), Background = minusBg,
                Child = minusText, Cursor = Cursors.Hand, VerticalAlignment = VerticalAlignment.Center
            };
            var plus = new Border
            {
                Width = 30, Height = 28, CornerRadius = new CornerRadius(8), Background = plusBg,
                Child = plusText, Cursor = Cursors.Hand, VerticalAlignment = VerticalAlignment.Center
            };
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(minus, 0); grid.Children.Add(minus);
            Grid.SetColumn(valueText, 1); grid.Children.Add(valueText);
            Grid.SetColumn(plus, 2); grid.Children.Add(plus);
            var host = new Border
            {
                Background = B(StudioPalette.SurfaceAlt),
                BorderBrush = B(StudioPalette.Line),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(11),
                Padding = new Thickness(2, 2, 2, 2),
                Child = grid,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center
            };
            Action sync = delegate
            {
                valueText.Text = cur.ToString(fmt, CultureInfo.InvariantCulture);
                minus.Opacity = cur > min + 1e-9 ? 1.0 : 0.26;
                plus.Opacity = cur < max - 1e-9 ? 1.0 : 0.26;
            };
            minus.MouseEnter += delegate { if (cur > min + 1e-9) UiMotion.Color(minusBg, StudioPalette.SurfaceHover, 100); };
            minus.MouseLeave += delegate { UiMotion.Color(minusBg, clear, 150); };
            plus.MouseEnter += delegate { if (cur < max - 1e-9) UiMotion.Color(plusBg, StudioPalette.SurfaceHover, 100); };
            plus.MouseLeave += delegate { UiMotion.Color(plusBg, clear, 150); };
            minus.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                if (cur <= min + 1e-9) return;
                double next = Math.Round(Math.Max(min, cur - step), 6);
                if (next == cur) return;
                cur = next; sync();
                UiMotion.Opacity(minus, 0.55, 60); UiMotion.Opacity(minus, cur > min + 1e-9 ? 1.0 : 0.26, 140);
                try { if (apply != null) apply(cur); } catch { }
            };
            plus.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                if (cur >= max - 1e-9) return;
                double next = Math.Round(Math.Min(max, cur + step), 6);
                if (next == cur) return;
                cur = next; sync();
                UiMotion.Opacity(plus, 0.55, 60); UiMotion.Opacity(plus, cur < max - 1e-9 ? 1.0 : 0.26, 140);
                try { if (apply != null) apply(cur); } catch { }
            };
            sync();
            return host;
        }

        static string StudioDisplayFontForNumbers()
        {
            // A serif numeral next to sans text gives the settings pages an editorial voice.
            return "Georgia, Microsoft YaHei UI, Segoe UI";
        }

        /// <summary>Soft gradient for the deep-green feature cards.</summary>
        public static LinearGradientBrush DeepWash()
        {
            var g = new LinearGradientBrush();
            g.StartPoint = new Point(0, 0);
            g.EndPoint = new Point(1, 1);
            g.GradientStops.Add(new GradientStop(StudioPalette.DeepCard, 0));
            g.GradientStops.Add(new GradientStop(StudioPalette.DeepCardAlt, 1));
            return g;
        }

        public static Border SearchBox(string placeholder, double width)
        {
            return new Border
            {
                Width = width, Height = 32, CornerRadius = new CornerRadius(10),
                Background = B(StudioPalette.SurfaceAlt), BorderBrush = B(StudioPalette.Line),
                BorderThickness = new Thickness(1), Padding = new Thickness(10, 0, 10, 0),
                Child = Label(placeholder, 11.5, StudioPalette.Faint, FontWeights.Normal)
            };
        }

        /// <summary>Editorial serif for page and dialog titles; the UI sans stays on controls.</summary>
        public static TextBlock Serif(string text, double size, Color color, FontWeight weight)
        {
            TextBlock t = Label(text, size, color, weight, "Noto Serif SC, SimSun");
            return t;
        }

        /// <summary>A quiet close glyph for the floating studio sheets.</summary>
        public static Border CloseGlyph(Action onClose)
        {
            Color clear = Color.FromArgb(0, StudioPalette.Ink.R, StudioPalette.Ink.G, StudioPalette.Ink.B);
            var bg = new SolidColorBrush(clear);
            var b = new Border
            {
                Width = 30, Height = 30, CornerRadius = new CornerRadius(ButtonRadius),
                Background = bg, Cursor = Cursors.Hand,
                Child = new TextBlock
                {
                    Text = "\u00d7", FontSize = 18, Foreground = B(StudioPalette.Muted),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, -2, 0, 0)
                }
            };
            b.MouseEnter += delegate { UiMotion.Color(bg, StudioPalette.SurfaceHover, 140); };
            b.MouseLeave += delegate { UiMotion.Color(bg, clear, 180); };
            // Close on press: a DragMove on the title swallows the subsequent mouse-up.
            b.PreviewMouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                onClose();
            };
            return b;
        }

        /// <summary>Floating-sheet masthead: an overline, a serif title and a close glyph.
        /// Only the title stack drags the window, so the close button stays reliable.</summary>
        public static DockPanel DialogHeader(Window host, string overline, string title, Action onClose)
        {
            var head = new DockPanel { LastChildFill = true };
            Border close = CloseGlyph(onClose);
            DockPanel.SetDock(close, Dock.Right);
            head.Children.Add(close);
            var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            TextBlock over = Overline(overline, StudioPalette.Brass);
            over.Margin = new Thickness(1, 0, 0, 2);
            titles.Children.Add(over);
            titles.Children.Add(Serif(title, 18.5, StudioPalette.Ink, FontWeights.Medium));
            titles.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                if (e.ButtonState == MouseButtonState.Pressed) { try { host.DragMove(); } catch { } }
            };
            head.Children.Add(titles);
            return head;
        }
    }
}
