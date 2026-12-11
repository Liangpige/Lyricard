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

        public static Grid Stepper(UiTheme t, double value, double min, double max, double step,
                                   string format, Action<double> changed)
        {
            var g = new Grid();
            g.HorizontalAlignment = HorizontalAlignment.Left;
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            double v = value;
            var readout = Label(t, v.ToString(format), t.FontBody, t.Text, true);
            readout.MinWidth = 46;
            readout.TextAlignment = TextAlignment.Center;
            readout.Margin = new Thickness(t.Space2, 0, t.Space2, 0);

            Action<double> set = delegate(double nv)
            {
                if (nv < min) nv = min;
                if (nv > max) nv = max;
                v = nv;
                readout.Text = v.ToString(format);
                if (changed != null) changed(v);
            };

            var minus = Square(t, "-", delegate { set(v - step); });
            var plus = Square(t, "+", delegate { set(v + step); });
            Grid.SetColumn(minus, 0); Grid.SetColumn(readout, 1); Grid.SetColumn(plus, 2);
            g.Children.Add(minus); g.Children.Add(readout); g.Children.Add(plus);
            return g;
        }

        static Border Square(UiTheme t, string glyph, Action click)
        {
            var bg = new SolidColorBrush(Color.FromArgb(0, 255, 255, 255));
            var b = new Border();
            b.Width = b.Height = 26;
            b.CornerRadius = new CornerRadius(t.RadiusControl);
            b.Background = bg;
            b.Cursor = Cursors.Hand;
            var tb = Label(t, glyph, 14, t.TextSecondary, false);
            tb.TextAlignment = TextAlignment.Center;
            tb.HorizontalAlignment = HorizontalAlignment.Center;
            b.Child = tb;
            ClipRounded(b, t.RadiusControl);
            b.MouseEnter += delegate { UiMotion.Color(bg, t.Hover, t.MotionFast); };
            b.MouseLeave += delegate { UiMotion.Color(bg, Color.FromArgb(0, 255, 255, 255), t.MotionBase); };
            b.MouseLeftButtonUp += delegate { click(); };
            return b;
        }

        /// <summary>Search field: pill, magnifier, placeholder, accent border on focus.</summary>
        public static Border Search(UiTheme t, string placeholder, Action<string> changed)
        {
            var bg = new SolidColorBrush(t.SurfaceAlt);
            var edge = new SolidColorBrush(t.Border);
            var b = new Border();
            b.Height = 34;
            b.MinWidth = 220;
            b.HorizontalAlignment = HorizontalAlignment.Left;
            // A pill is half the height, not "a huge number": WPF clamps oversized radii to an
            // ellipse-ish blob, which is exactly what this looked like before.
            b.CornerRadius = new CornerRadius(17);
            b.Background = bg;
            b.BorderBrush = edge;
            b.BorderThickness = new Thickness(t.StrokeWidth);
            b.Padding = new Thickness(10, 0, 10, 0);

            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var lens = new Path();
            lens.Data = Geometry.Parse("M7.5,1 A6.5,6.5 0 1,0 7.6,1 Z M12.2,12.2 L17,17");
            lens.Width = 14; lens.Height = 14;
            lens.Stroke = t.Brush(t.TextTertiary);
            lens.StrokeThickness = 1.5;
            lens.StrokeStartLineCap = PenLineCap.Round;
            lens.StrokeEndLineCap = PenLineCap.Round;
            lens.VerticalAlignment = VerticalAlignment.Center;
            lens.Margin = new Thickness(0, 0, 8, 0);
            row.Children.Add(lens);

            var box = new TextBox();
            box.Background = Brushes.Transparent;
            box.BorderThickness = new Thickness(0);
            box.Foreground = t.Brush(t.Text);
            box.CaretBrush = t.Brush(t.Solid);
            box.FontFamily = new FontFamily(t.FontFamily);
            box.FontSize = t.FontBody;
            box.VerticalContentAlignment = VerticalAlignment.Center;
            box.Padding = new Thickness(0);
            Grid.SetColumn(box, 1);
            row.Children.Add(box);

            var ph = Label(t, placeholder, t.FontBody, t.TextTertiary, false);
            ph.IsHitTestVisible = false;
            Grid.SetColumn(ph, 1);
            row.Children.Add(ph);

            b.Child = row;
            // Clip with the real radius (half the height). A RectangleGeometry given a huge radius
            // is not clamped the way Border.CornerRadius is -- it rendered as a fat ellipse.
            ClipRounded(b, 17);

            box.TextChanged += delegate
            {
                ph.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
                if (changed != null) changed(box.Text);
            };
            box.GotKeyboardFocus += delegate
            {
                UiMotion.Color(edge, t.Solid, t.MotionFast);
                b.BorderThickness = new Thickness(t.StrokeWidth + 0.5);
            };
            box.LostKeyboardFocus += delegate
            {
                UiMotion.Color(edge, t.Border, t.MotionBase);
                b.BorderThickness = new Thickness(t.StrokeWidth);
            };
            b.MouseLeftButtonDown += delegate { box.Focus(); };
            return b;
        }

        /// <summary>One-line text field: sunken well, hairline that turns solid on focus.</summary>
        public static Border Input(UiTheme t, string placeholder, string text, Action<string> changed)
        {
            var edge = new SolidColorBrush(t.Border);
            var b = new Border();
            b.Height = 32;
            b.MinWidth = 220;
            b.HorizontalAlignment = HorizontalAlignment.Left;
            b.CornerRadius = new CornerRadius(t.RadiusControl);
            b.Background = new SolidColorBrush(t.SurfaceAlt);
            b.BorderBrush = edge;
            b.BorderThickness = new Thickness(t.StrokeWidth);
            b.Padding = new Thickness(10, 0, 10, 0);

            var box = new TextBox();
            box.Text = text == null ? "" : text;
            box.Background = Brushes.Transparent;
            box.BorderThickness = new Thickness(0);
            box.Foreground = t.Brush(t.Text);
            box.CaretBrush = t.Brush(t.Solid);
            box.FontFamily = new FontFamily(t.FontFamily);
            box.FontSize = t.FontBody;
            box.VerticalContentAlignment = VerticalAlignment.Center;
            box.Padding = new Thickness(0);

            var ph = Label(t, placeholder, t.FontBody, t.TextTertiary, false);
            ph.IsHitTestVisible = false;
            ph.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;

            var g = new Grid();
            g.Children.Add(box);
            g.Children.Add(ph);
            b.Child = g;
            ClipRounded(b, t.RadiusControl);

            box.TextChanged += delegate
            {
                ph.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
                if (changed != null) changed(box.Text);
            };
            box.GotKeyboardFocus += delegate
            {
                UiMotion.Color(edge, t.Solid, t.MotionFast);
                b.BorderThickness = new Thickness(t.StrokeWidth + 0.5);
            };
            box.LostKeyboardFocus += delegate
            {
                UiMotion.Color(edge, t.Border, t.MotionBase);
                b.BorderThickness = new Thickness(t.StrokeWidth);
            };
            b.MouseLeftButtonDown += delegate { box.Focus(); };

            // Expose the TextBox so a caller can read the value without keeping a second reference.
            b.Tag = box;
            return b;
        }

        /// <summary>The text currently in an <see cref="Input"/>.</summary>
        public static string InputText(Border field)
        {
            var box = field == null ? null : field.Tag as TextBox;
            return box == null ? "" : box.Text;
        }

        /// <summary>Rail + knob, dragged with the mouse; values are continuous, not stepped.</summary>
        public static Grid Slider(UiTheme t, double min, double max, double value, Action<double> changed)
        {
            const double KNOB = 14;

            var rail = new Border();
            rail.Height = 4;
            rail.CornerRadius = new CornerRadius(2);
            rail.Background = t.Brush(t.Track);
            rail.VerticalAlignment = VerticalAlignment.Center;

            var fill = new Border();
            fill.Height = 4;
            fill.CornerRadius = new CornerRadius(2);
            fill.Background = t.Brush(t.Solid);
            fill.HorizontalAlignment = HorizontalAlignment.Left;
            fill.VerticalAlignment = VerticalAlignment.Center;

            var knob = new Border();
            knob.Width = knob.Height = KNOB;
            knob.CornerRadius = new CornerRadius(KNOB / 2);
            knob.Background = new SolidColorBrush(t.Solid);
            knob.HorizontalAlignment = HorizontalAlignment.Left;
            knob.VerticalAlignment = VerticalAlignment.Center;
            knob.IsHitTestVisible = false;

            var host = new Grid();
            host.Height = 22;
            host.Width = 200;
            host.Background = new SolidColorBrush(Color.FromArgb(0, 0, 0, 0));
            host.Cursor = Cursors.Hand;
            host.Children.Add(rail);
            host.Children.Add(fill);
            host.Children.Add(knob);

            double frac = max > min ? (value - min) / (max - min) : 0;
            if (frac < 0) frac = 0;
            if (frac > 1) frac = 1;

            Action layout = delegate
            {
                double w = host.ActualWidth;
                if (w <= 0) return;
                fill.Width = Math.Max(0, frac * w);
                knob.Margin = new Thickness(Math.Max(0, Math.Min(w - KNOB, frac * (w - KNOB))), 0, 0, 0);
            };
            host.SizeChanged += delegate { layout(); };
            host.Loaded += delegate { layout(); };
            layout();

            bool dragging = false;
            Action<MouseEventArgs> seek = delegate(MouseEventArgs e)
            {
                double w = host.ActualWidth;
                if (w <= 0) return;
                double x = e.GetPosition(host).X - KNOB / 2;
                double span = Math.Max(1, w - KNOB);
                double f = x / span;
                if (f < 0) f = 0;
                if (f > 1) f = 1;
                if (Math.Abs(f - frac) < 0.0001) return;
                frac = f;
                layout();
                if (changed != null) changed(min + frac * (max - min));
            };
            host.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                dragging = true;
                host.CaptureMouse();
                seek(e);
                UiMotion.Scale(knob.RenderTransform as ScaleTransform, 0.9, 90);
            };
            host.MouseMove += delegate(object s, MouseEventArgs e)
            {
                if (dragging) seek(e);
            };
            host.MouseLeftButtonUp += delegate
            {
                if (!dragging) return;
                dragging = false;
                host.ReleaseMouseCapture();
            };
            host.MouseEnter += delegate { UiMotion.Color((SolidColorBrush)fill.Background, t.SolidHover, t.MotionFast); };
            host.MouseLeave += delegate { UiMotion.Color((SolidColorBrush)fill.Background, t.Solid, t.MotionBase); };
            return host;
        }

        public static Border ProgressBar(UiTheme t, double fraction)
        {
            var rail = new Border();
            rail.Height = 6;
            rail.CornerRadius = new CornerRadius(3);
            rail.Background = t.Brush(t.Track);
            ClipRounded(rail, 3);

            var fill = new Border();
            fill.Name = "fill";
            fill.Height = 6;
            fill.CornerRadius = new CornerRadius(3);
            fill.Background = t.Brush(t.Solid);
            fill.HorizontalAlignment = HorizontalAlignment.Left;

            var g = new Grid();
            g.Children.Add(fill);
            rail.Child = g;
            SetProgress(rail, fraction);
            rail.SizeChanged += delegate
            {
                double f = rail.Tag is double ? (double)rail.Tag : 0;
                SetProgress(rail, f);
            };
            return rail;
        }

        public static void SetProgress(Border bar, double fraction)
        {
            if (bar == null) return;
            if (fraction < 0) fraction = 0;
            if (fraction > 1) fraction = 1;
            bar.Tag = fraction;
            var g = bar.Child as Grid;
            if (g == null || g.Children.Count == 0) return;
            var fill = g.Children[0] as Border;
            if (fill == null) return;
            double w = bar.ActualWidth;
            fill.Width = w > 0 ? fraction * w : 0;
        }

        /// <summary>A palette row: round chips, a ring on the current colour, optional reset.</summary>
        public static WrapPanel ColorSwatches(UiTheme t, Color? current, Color[] palette,
                                             Action<Color> pick, Action reset)
        {
            return ColorSwatches(t, current, palette, pick, reset, null);
        }

        /// <summary>Same row, plus an ellipsis chip that opens a bigger palette.</summary>
        public static WrapPanel ColorSwatches(UiTheme t, Color? current, Color[] palette,
                                             Action<Color> pick, Action reset, Action more)
        {
            // 20 px with a 4 px gap: the app's rows carry ten slots (clear + eight colours + the
            // "..." chip) and must stay on one line inside a card, where the padding costs ~28 px.
            const double D = 20;
            var row = new WrapPanel();
            row.Orientation = Orientation.Horizontal;

            if (reset != null)
            {
                var clear = new Border();
                clear.Width = clear.Height = D;
                clear.CornerRadius = new CornerRadius(D / 2);
                clear.BorderBrush = t.Brush(t.Track);
                clear.BorderThickness = new Thickness(1);
                clear.Margin = new Thickness(0, 0, 4, 0);
                clear.Cursor = Cursors.Hand;
                var x = Label(t, "\u00d7", 12, t.TextTertiary, false);
                x.HorizontalAlignment = HorizontalAlignment.Center;
                x.TextAlignment = TextAlignment.Center;
                clear.Child = x;
                clear.MouseLeftButtonUp += delegate { reset(); };
                row.Children.Add(clear);
            }

            if (palette != null)
            {
                for (int i = 0; i < palette.Length; i++)
                {
                    Color c = palette[i];
                    bool on = current.HasValue && current.Value == c;

                    var dot = new Border();
                    dot.Width = dot.Height = D;
                    dot.CornerRadius = new CornerRadius(D / 2);
                    dot.Background = t.Brush(c);
                    dot.Margin = new Thickness(0, 0, 4, 0);
                    dot.Cursor = Cursors.Hand;
                    dot.BorderThickness = new Thickness(on ? 2 : 0);
                    dot.BorderBrush = t.Brush(t.Text);
                    dot.Tag = c;

                    var st = new ScaleTransform(1, 1);
                    dot.RenderTransformOrigin = new Point(0.5, 0.5);
                    dot.RenderTransform = st;
                    dot.MouseEnter += delegate { UiMotion.Scale(st, 1.12, 110); };
                    dot.MouseLeave += delegate { UiMotion.Scale(st, 1.0, 160); };
                    dot.MouseLeftButtonUp += delegate { if (pick != null) pick(c); };
                    row.Children.Add(dot);
                }
            }

            if (more != null)
            {
                var ell = new Border();
                ell.Width = ell.Height = D;
                ell.CornerRadius = new CornerRadius(D / 2);
                ell.Background = t.Brush(t.SurfaceAlt);
                ell.BorderBrush = t.Brush(t.Track);
                ell.BorderThickness = new Thickness(1);
                ell.Margin = new Thickness(0);
                ell.Cursor = Cursors.Hand;
                var dots = Label(t, "\u2026", 12, t.TextSecondary, false);
                dots.HorizontalAlignment = HorizontalAlignment.Center;
                dots.TextAlignment = TextAlignment.Center;
                ell.Child = dots;
                ell.MouseLeftButtonUp += delegate { more(); };
                row.Children.Add(ell);
            }
            // The last swatch never needs a trailing gap; without this the extra 5 px is enough
            // to push the "..." chip onto a second line in the two-column layout.
            if (row.Children.Count > 0)
                ((FrameworkElement)row.Children[row.Children.Count - 1]).Margin = new Thickness(0);
            return row;
        }

    }
}
