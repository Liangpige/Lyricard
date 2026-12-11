using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Amc
{
    public static partial class UiKit
    {

        public static Border Button(UiTheme t, string text, UiButtonKind kind, Action click)
        {
            Color rest, hot;
            Color fg;
            switch (kind)
            {
                case UiButtonKind.Primary:
                    rest = t.Solid; hot = t.SolidHover; fg = t.OnSolid; break;
                case UiButtonKind.Danger:
                    // Monochrome by design: the capsule stays solid, the label carries the warning.
                    rest = t.Solid; hot = t.SolidHover; fg = t.DangerInk; break;
                case UiButtonKind.Ghost:
                    rest = Color.FromArgb(0, t.Surface.R, t.Surface.G, t.Surface.B);
                    hot = t.Hover; fg = t.Text; break;
                default: // Quiet
                    rest = Color.FromArgb(0, 255, 255, 255);
                    hot = t.Hover; fg = t.TextSecondary; break;
            }

            var bg = new SolidColorBrush(rest);
            var border = new Border();
            border.CornerRadius = new CornerRadius(t.RadiusControl);
            border.Background = bg;
            border.BorderBrush = t.Brush(kind == UiButtonKind.Ghost ? t.Border : Color.FromArgb(0, 0, 0, 0));
            border.BorderThickness = new Thickness(t.StrokeWidth);
            border.Padding = new Thickness(14, 7, 14, 7);
            border.Cursor = Cursors.Hand;
            border.Child = UiMotion.Body(Label(t, text, t.FontBody, fg, true));

            // No RenderTransform on the control: it carries a text label and scaling the
            // border stretched the glyphs. The press dip is opacity now (see below).
            ClipRounded(border, t.RadiusControl);

            bool filled = kind == UiButtonKind.Primary || kind == UiButtonKind.Danger;
            border.MouseEnter += delegate { UiMotion.Color(bg, hot, t.MotionFast); };
            border.MouseLeave += delegate { UiMotion.Color(bg, rest, t.MotionBase); };
            border.PreviewMouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                // Press: a quick dim. Release: a slightly slower spring back, so the button
                // reads as rubber rather than as a snap -- without scaling the label.
                UiMotion.Opacity(border, 0.72, 90);
                UiMotion.Color(bg, t.SolidPressed, 90);
                var tint = filled ? Color.FromArgb(26, 0, 0, 0) : Color.FromArgb(30, 255, 255, 255);
                UiMotion.Ripple(border, e, tint, 1.0, t.MotionSlow);
            };
            border.PreviewMouseLeftButtonUp += delegate
            {
                UiMotion.Opacity(border, 1.0, 200);
                UiMotion.Color(bg, hot, 140);
            };
            if (click != null)
            {
                border.MouseLeftButtonUp += delegate { click(); };
            }
            return border;
        }

        /// <summary>HandyControl's toggle: a 42×24 track with a knob that slides, not snaps.</summary>
        public static Border Switch(UiTheme t, bool on, Action<bool> changed)
        {
            return Switch(t, on, true, changed);
        }

        /// <summary>The same switch, but a disabled one goes grey and swallows the click: the
        /// player list needs to show a row without letting anyone bind to it.</summary>
        public static Border Switch(UiTheme t, bool on, bool enabled, Action<bool> changed)
        {
            const double W = 42, H = 24, K = 17, PAD = 3.5;
            Color onTrack = enabled ? t.Solid : Color.FromArgb(255, 52, 52, 58);
            Color offTrack = enabled ? Color.FromArgb(255, 62, 62, 70) : Color.FromArgb(255, 44, 44, 50);
            Color knobOn = enabled ? t.OnSolid : Color.FromArgb(255, 120, 122, 130);
            Color knobOff = enabled ? Color.FromArgb(235, 232, 234, 240) : Color.FromArgb(150, 200, 202, 210);

            var track = new SolidColorBrush(on ? onTrack : offTrack);
            var knobFill = new SolidColorBrush(on ? knobOn : knobOff);

            var host = new Border();
            host.Width = W; host.Height = H;
            host.CornerRadius = new CornerRadius(H / 2);
            host.Background = track;
            host.Cursor = enabled ? Cursors.Hand : Cursors.Arrow;
            host.Focusable = enabled;
            host.FocusVisualStyle = null;

            var knob = new Ellipse();
            knob.Width = knob.Height = K;
            knob.Fill = knobFill;
            knob.HorizontalAlignment = HorizontalAlignment.Left;
            knob.VerticalAlignment = VerticalAlignment.Center;
            knob.Margin = new Thickness(PAD, 0, 0, 0);
            var kt = new TranslateTransform(on ? (W - K - PAD * 2) : 0, 0);

            var ks = new ScaleTransform(1, 1);
            knob.RenderTransformOrigin = new Point(0.5, 0.5);
            var kgroup = new TransformGroup();
            kgroup.Children.Add(kt);
            kgroup.Children.Add(ks);
            knob.RenderTransform = kgroup;

            var grid = new Grid();
            grid.Children.Add(knob);
            host.Child = grid;

            if (!enabled) return host;

            bool state = on;
            bool hover = false;
            Action applyColours = delegate
            {
                Color c = state ? t.Solid : Color.FromArgb(255, 62, 62, 70);
                if (hover && !state) c = Color.FromArgb(255, 76, 76, 86);
                UiMotion.Color(track, c, t.MotionBase);
            };

            host.MouseEnter += delegate { hover = true; applyColours(); };
            host.MouseLeave += delegate { hover = false; applyColours(); };
            host.MouseLeftButtonDown += delegate
            {
                host.Focus();
                UiMotion.Scale(ks, 0.88, 90);
            };
            host.MouseLeftButtonUp += delegate { UiMotion.Scale(ks, 1.0, 200); };
            Action toggle = delegate
            {
                state = !state;
                // Quintic rather than Cubic: the knob arrives instead of drifting in.
                UiMotion.Slide(kt, state ? (W - K - PAD * 2) : 0, 0, 150, UiMotion.Quick);
                UiMotion.Color(knobFill, state ? t.OnSolid : Color.FromArgb(235, 232, 234, 240), t.MotionBase);
                applyColours();
                // The caller usually rebuilds; rebuilding on this frame would turn the slide into a
                // jump, so report once the knob has arrived.
                bool settled = state;
                UiMotion.Defer(t.MotionBase, delegate { if (changed != null) changed(settled); });
            };
            host.MouseLeftButtonUp += delegate { toggle(); };
            host.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key != Key.Space && e.Key != Key.Enter) return;
                e.Handled = true;
                toggle();
            };
            return host;
        }

        public static Grid Segmented(UiTheme t, string[] items, int index, Action<int> changed)
        {
            const double H = 30, MIN_W = 62, PAD = 30;
            var root = new Grid();
            root.HorizontalAlignment = HorizontalAlignment.Left;
            root.Height = H;

            // Width per item, not a fixed column: "Scale the card" is twice as wide as "Off", and a
            // fixed column truncated the English labels.
            var widths = new double[items.Length];
            var offsets = new double[items.Length];
            double total = 0;
            for (int i = 0; i < items.Length; i++)
            {
                widths[i] = Math.Max(MIN_W, MeasureWidth(t, items[i]) + PAD);
                offsets[i] = total;
                total += widths[i];
            }
            root.Width = total;

            var well = new Border();
            well.CornerRadius = new CornerRadius(t.RadiusControl + 2);
            well.Background = t.Brush(t.SurfaceAlt);
            well.BorderBrush = t.Brush(t.Border);
            well.BorderThickness = new Thickness(t.StrokeWidth);
            root.Children.Add(well);

            var pillBg = new SolidColorBrush(t.Solid);
            var pill = new Border();
            pill.Width = widths[index] - 4;
            pill.Height = H - 4;
            pill.CornerRadius = new CornerRadius(t.RadiusControl);
            pill.Background = pillBg;
            pill.HorizontalAlignment = HorizontalAlignment.Left;
            pill.VerticalAlignment = VerticalAlignment.Top;
            pill.Margin = new Thickness(2, 2, 0, 0);
            var pt = new TranslateTransform(offsets[index], 0);
            pill.RenderTransform = pt;
            root.Children.Add(pill);

            var strip = new StackPanel();
            strip.Orientation = Orientation.Horizontal;
            root.Children.Add(strip);

            var labels = new TextBlock[items.Length];
            int current = index;
            for (int i = 0; i < items.Length; i++)
            {
                int idx = i;
                var cell = new Border();
                cell.Width = widths[i];
                cell.Height = H;
                cell.Cursor = Cursors.Hand;
                cell.Background = new SolidColorBrush(Color.FromArgb(0, 0, 0, 0));
                var tb = Label(t, items[i], t.FontBody,
                               i == index ? t.OnSolid : t.TextTertiary, i == index);
                // Own the brush: selecting a segment animates it, and animating the shared frozen
                // token throws.
                tb.Foreground = new SolidColorBrush(i == index ? t.OnSolid : t.TextTertiary);
                tb.TextAlignment = TextAlignment.Center;
                tb.HorizontalAlignment = HorizontalAlignment.Center;
                cell.Child = tb;
                labels[i] = tb;
                cell.MouseLeftButtonUp += delegate
                {
                    if (idx == current) return;
                    int prev = current;
                    current = idx;
                    pill.Width = widths[idx] - 4;
                    UiMotion.Slide(pt, offsets[idx], 0, 200, UiMotion.Quick);
                    UiMotion.Color((SolidColorBrush)labels[prev].Foreground, t.TextTertiary, 150);
                    labels[prev].FontWeight = FontWeights.Normal;
                    labels[idx].FontWeight = FontWeights.SemiBold;
                    var fg = new SolidColorBrush(t.TextTertiary);
                    labels[idx].Foreground = fg;
                    UiMotion.Color(fg, t.OnSolid, 150);
                    // Almost every caller rebuilds the page, which would replace this control in the
                    // middle of the slide. Let the highlight land first, then report.
                    UiMotion.Defer(t.MotionBase, delegate { if (changed != null) changed(idx); });
                };
                strip.Children.Add(cell);
            }
            return root;
        }

        public static Border Chip(UiTheme t, string text, Action remove)
        {
            var bg = new SolidColorBrush(t.SurfaceAlt);
            var b = new Border();
            b.CornerRadius = new CornerRadius(t.RadiusTag);
            b.Background = bg;
            b.Padding = new Thickness(10, 4, remove == null ? 10 : 7, 4);
            b.Margin = new Thickness(0, 0, t.Space2, 0);
            b.Cursor = Cursors.Hand;

            var row = new StackPanel();
            row.Orientation = Orientation.Horizontal;
            row.Children.Add(Label(t, text, t.FontCaption, t.TextSecondary, false));
            if (remove != null)
            {
                var x = Label(t, "\u00d7", 12, t.TextTertiary, false);
                x.Foreground = new SolidColorBrush(t.TextTertiary);
                x.Margin = new Thickness(6, 0, 0, 1);
                x.Cursor = Cursors.Hand;
                x.MouseEnter += delegate { UiMotion.Color((SolidColorBrush)x.Foreground, t.Danger, t.MotionFast); };
                x.MouseLeave += delegate { UiMotion.Color((SolidColorBrush)x.Foreground, t.TextTertiary, t.MotionBase); };
                // Swallow the click: without this the chip's own handler also fires and the
                // preset would be deleted *and* applied in the same press.
                x.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
                {
                    e.Handled = true;
                    remove();
                };
                row.Children.Add(x);
            }
            b.Child = row;
            // A pill this short does not need a rectangular clip: the Border already rounds its
            // own background, and clipping it here made the capsule render with a ragged right end.
            b.ClipToBounds = true;
            b.MouseEnter += delegate { UiMotion.Color(bg, t.Hover, t.MotionFast); };
            b.MouseLeave += delegate { UiMotion.Color(bg, t.SurfaceAlt, t.MotionBase); };
            return b;
        }

        /// <summary>A 18 px rounded box plus a label; the whole row is the hit target.</summary>
        public static Border Checkbox(UiTheme t, string text, bool on, Action<bool> changed)
        {
            bool state = on;
            var fill = new SolidColorBrush(state ? t.Solid : Color.FromArgb(0, 0, 0, 0));
            var edge = new SolidColorBrush(state ? t.Solid : t.Track);

            var mark = new Path();
            mark.Data = Geometry.Parse("M3,7.2 L6,10.4 L11.4,3.6");
            mark.Stroke = t.Brush(t.OnSolid);
            mark.StrokeThickness = 1.8;
            mark.StrokeStartLineCap = PenLineCap.Round;
            mark.StrokeEndLineCap = PenLineCap.Round;
            mark.Width = 14; mark.Height = 14;
            mark.Opacity = state ? 1 : 0;
            mark.IsHitTestVisible = false;

            var box = new Border();
            box.Width = box.Height = 18;
            box.CornerRadius = new CornerRadius(5);
            box.Background = fill;
            box.BorderBrush = edge;
            box.BorderThickness = new Thickness(1.4);
            box.Child = mark;
            box.VerticalAlignment = VerticalAlignment.Center;

            var row = new StackPanel();
            row.Orientation = Orientation.Horizontal;
            row.Children.Add(box);
            var label = Label(t, text, t.FontBody, t.Text, false);
            label.Margin = new Thickness(t.Space2, 0, 0, 0);
            row.Children.Add(label);

            var host = new Border();
            host.Background = new SolidColorBrush(Color.FromArgb(0, 0, 0, 0));
            host.Cursor = Cursors.Hand;
            host.Padding = new Thickness(0, 3, 0, 3);
            host.Child = row;
            host.Focusable = true;
            host.FocusVisualStyle = null;

            Action apply = delegate
            {
                UiMotion.Color(fill, state ? t.Solid : Color.FromArgb(0, 0, 0, 0), 120);
                UiMotion.Color(edge, state ? t.Solid : t.Track, 120);
                UiMotion.Opacity(mark, state ? 1 : 0, 120);
            };
            Action act = delegate
            {
                state = !state;
                apply();
                if (changed != null) changed(state);
            };
            host.MouseLeftButtonUp += delegate { act(); };
            host.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key != Key.Space && e.Key != Key.Enter) return;
                e.Handled = true;
                act();
            };
            return host;
        }

    }
}
