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
        // ---------------------------------------------------------------- text ----




        // ---------------------------------------------------------------- cards ---

        /// <summary>A surface with a title row and a body. Round, hairline, no drop shadow (the
        /// app runs on a transparent window where WPF shadows are expensive and get clipped).</summary>
        public static Border Card(UiTheme t, string title, string caption, UIElement body)
        {
            var root = new Border();
            root.CornerRadius = new CornerRadius(t.RadiusCard);
            root.Background = t.Brush(t.Surface);
            root.BorderBrush = t.Brush(t.Border);
            root.BorderThickness = new Thickness(t.StrokeWidth);
            root.Padding = new Thickness(t.Space4);
            root.SnapsToDevicePixels = true;

            var stack = new StackPanel();
            if (title != null)
            {
                stack.Children.Add(Label(t, title, t.FontTitle, t.Text, true));
                if (caption != null)
                {
                    var cap = Label(t, caption, t.FontCaption, t.TextTertiary, false);
                    cap.Margin = new Thickness(0, 3, 0, 0);
                    stack.Children.Add(cap);
                }
                if (body != null) stack.Children.Add(new Border { Height = t.Space3 });
            }
            if (body != null) stack.Children.Add(body);
            root.Child = stack;
            return root;
        }

        /// <summary>Small uppercase-ish label that opens a group of rows.</summary>
        public static TextBlock Group(UiTheme t, string text)
        {
            var tb = Label(t, text, t.FontCaption, t.TextTertiary, false);
            tb.Margin = new Thickness(2, t.Space3, 0, t.Space2);
            return tb;
        }

        // --------------------------------------------------------------- button ---


        // --------------------------------------------------------------- switch ---



        // -------------------------------------------------------------- stepper ---



        // ------------------------------------------------------------ segmented ---

        /// <summary>HandyControl-ish tab strip: the highlight slides to the picked item.</summary>
        /// <summary>Pixel width of a label at the theme's body size, for controls that size to text.</summary>
        static double MeasureWidth(UiTheme t, string text)
        {
            var dpi = 1.0;
            try
            {
                var src = System.Windows.Media.VisualTreeHelper.GetDpi(new System.Windows.Controls.Border());
                dpi = src.PixelsPerDip > 0 ? src.PixelsPerDip : 1.0;
            }
            catch { }
            var ft = new FormattedText(text ?? "",
                System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                new Typeface(new FontFamily(t.FontFamily), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal),
                t.FontBody, Brushes.Black, dpi);
            return ft.Width;
        }


        // ---------------------------------------------------------------- chips ---


        // --------------------------------------------------------------- input ----


        // -------------------------------------------------------------- scroll -----






        // ------------------------------------------------------------ checkbox ----


        // --------------------------------------------------------------- input ----



        // -------------------------------------------------------------- slider ----


        // -------------------------------------------------------- progress bar ----



        // ------------------------------------------------------- colour swatches ---



        // ------------------------------------------------------------- list row ---


        // --------------------------------------------------------------- notice ---



        static Color ToneInk(UiTheme t, UiTone tone)
        {
            switch (tone)
            {
                case UiTone.Ok: return t.Success;
                case UiTone.Warn: return t.Warning;
                case UiTone.Danger: return t.Danger;
                default: return t.TextSecondary;
            }
        }

        // -------------------------------------------------------------- spinner ---


        static Color Lighten(Color c, int by)
        {
            return Color.FromArgb(c.A,
                (byte)Math.Min(255, c.R + by),
                (byte)Math.Min(255, c.G + by),
                (byte)Math.Min(255, c.B + by));
        }
    }
}
