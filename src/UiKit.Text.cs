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

        public static TextBlock Label(UiTheme t, string text, double size, Color colour, bool bold)
        {
            var tb = new TextBlock();
            tb.Text = text;
            tb.FontFamily = new FontFamily(t.FontFamily);
            tb.FontSize = size;
            tb.FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal;
            tb.Foreground = t.Brush(colour);
            tb.TextTrimming = TextTrimming.CharacterEllipsis;
            tb.VerticalAlignment = VerticalAlignment.Center;
            return tb;
        }

        public static TextBlock Hint(UiTheme t, string text)
        {
            var tb = Label(t, text, t.FontCaption, t.TextTertiary, false);
            tb.TextWrapping = TextWrapping.Wrap;
            tb.Margin = new Thickness(0, 2, 0, 0);
            return tb;
        }

        public static Border Divider(UiTheme t)
        {
            var b = new Border();
            b.Height = 1;
            b.Background = t.Brush(t.Border);
            b.Margin = new Thickness(0, t.Space3, 0, t.Space3);
            return b;
        }

        /// <summary>Title over a caption with a control on the right; hover wash like a list item.</summary>
        public static Border ListRow(UiTheme t, string title, string subtitle, UIElement trailing)
        {
            var bg = new SolidColorBrush(Color.FromArgb(0, 0, 0, 0));
            var b = new Border();
            b.CornerRadius = new CornerRadius(t.RadiusControl);
            b.Background = bg;
            b.Padding = new Thickness(t.Space3, 8, t.Space3, 8);
            b.Margin = new Thickness(0, 0, 0, 2);
            b.MouseEnter += delegate { UiMotion.Color(bg, t.Hover, t.MotionFast); };
            b.MouseLeave += delegate { UiMotion.Color(bg, Color.FromArgb(0, 0, 0, 0), t.MotionBase); };

            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var text = new StackPanel();
            text.VerticalAlignment = VerticalAlignment.Center;
            text.Children.Add(Label(t, title, t.FontBody, t.Text, false));
            if (!string.IsNullOrEmpty(subtitle))
            {
                var sub = Label(t, subtitle, t.FontCaption, t.TextTertiary, false);
                sub.Margin = new Thickness(0, 1, 0, 0);
                text.Children.Add(sub);
            }
            g.Children.Add(text);

            if (trailing != null)
            {
                var fe = trailing as FrameworkElement;
                if (fe != null) fe.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(trailing, 1);
                g.Children.Add(trailing);
            }
            b.Child = g;
            return b;
        }

        /// <summary>Inline message: tinted plate, a 3 px tone bar, and the message.</summary>
        public static Border Notice(UiTheme t, UiTone tone, string text)
        {
            Color ink = ToneInk(t, tone);
            var b = new Border();
            b.CornerRadius = new CornerRadius(t.RadiusControl);
            b.Background = t.Brush(Color.FromArgb(26, ink.R, ink.G, ink.B));
            b.Padding = new Thickness(0);
            b.Margin = new Thickness(0, 0, 0, t.Space2);

            var bar = new Border();
            bar.Width = 3;
            bar.Background = t.Brush(ink);
            bar.CornerRadius = new CornerRadius(2, 0, 0, 2);

            var body = Label(t, text, t.FontCaption, ink, false);
            body.TextWrapping = TextWrapping.Wrap;
            body.Margin = new Thickness(t.Space3, 9, t.Space3, 9);

            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.Children.Add(bar);
            Grid.SetColumn(body, 1);
            g.Children.Add(body);
            b.Child = g;
            return b;
        }

        /// <summary>A small tinted tag, for states and counts.</summary>
        public static Border Badge(UiTheme t, string text, UiTone tone)
        {
            Color ink = ToneInk(t, tone);
            var b = new Border();
            b.CornerRadius = new CornerRadius(t.RadiusTag);
            b.Background = t.Brush(Color.FromArgb(34, ink.R, ink.G, ink.B));
            b.Padding = new Thickness(8, 2, 8, 2);
            b.Margin = new Thickness(0, 0, 6, 0);
            b.VerticalAlignment = VerticalAlignment.Center;
            var tb = Label(t, text, 10.5, ink, true);
            b.Child = tb;
            return b;
        }

        /// <summary>An arc that turns while the control is loaded; stop by removing it.</summary>
        public static Grid Spinner(UiTheme t, double size)
        {
            var arc = new Path();
            arc.Data = Geometry.Parse("M11,2 A9,9 0 1,1 2.6,6.5");
            arc.Stroke = t.Brush(t.TextTertiary);
            arc.StrokeThickness = 2;
            arc.StrokeStartLineCap = PenLineCap.Round;
            arc.StrokeEndLineCap = PenLineCap.Round;
            arc.HorizontalAlignment = HorizontalAlignment.Center;
            arc.VerticalAlignment = VerticalAlignment.Center;

            var g = new Grid();
            g.Width = g.Height = size;
            var scale = size / 20.0;
            var st = new ScaleTransform(scale, scale);
            st.CenterX = 10; st.CenterY = 10;
            arc.RenderTransform = st;
            g.Children.Add(arc);

            var spin = new RotateTransform(0, size / 2, size / 2);
            g.RenderTransform = spin;
            g.Loaded += delegate
            {
                var a = new DoubleAnimation(360, TimeSpan.FromMilliseconds(900));
                a.RepeatBehavior = RepeatBehavior.Forever;
                spin.BeginAnimation(RotateTransform.AngleProperty, a);
            };
            return g;
        }

    }
}
