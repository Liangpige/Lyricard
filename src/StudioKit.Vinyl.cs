// ---------------------------------------------------------------------------
// StudioKit.Vinyl.cs · the quiet, slow-turning record that signs the studio.
//
// Kept in its own partial file so the control kit remains easy to skim. The one
// glint on the groove is what makes the otherwise symmetric turn perceptible.
// ---------------------------------------------------------------------------
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace Amc
{
    public static partial class StudioKit
    {
        /// <summary>An LP-style disc used as the studio's visual signature. It turns slowly while
        /// the hero is loaded and stops on unload so rebuilds leave no clocks behind.</summary>
        public static FrameworkElement Vinyl(double size, bool spin)
        {
            var holder = new Grid { Width = size + 18, Height = size + 18 };
            var halo = new Ellipse
            {
                Width = size + 16, Height = size + 16,
                Stroke = new SolidColorBrush(Color.FromArgb(38, StudioPalette.Gold.R, StudioPalette.Gold.G, StudioPalette.Gold.B)),
                StrokeThickness = 1,
                Fill = Brushes.Transparent,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            holder.Children.Add(halo);
            var canvas = new Canvas { Width = size, Height = size, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            // Every ring reads the live studio palette. The old warm-brown rim shadows
            // looked wrong on indigo or plum lacquer; each scheme now has its own sheen.
            canvas.Children.Add(DiscEllipse(size, 0, StudioPalette.VinylWax, Fade(StudioPalette.VinylGroove, 210), 0.8));
            canvas.Children.Add(DiscEllipse(size * 0.86, size * 0.07, null, Fade(StudioPalette.VinylShade, 105), 0.9));
            canvas.Children.Add(DiscEllipse(size * 0.76, size * 0.12, null, Fade(StudioPalette.VinylSheen, 74), 0.7));
            canvas.Children.Add(DiscEllipse(size * 0.67, size * 0.165, null, Fade(StudioPalette.VinylShade, 92), 0.9));
            canvas.Children.Add(DiscEllipse(size * 0.57, size * 0.215, null, Fade(StudioPalette.VinylSheen, 55), 0.6));
            canvas.Children.Add(DiscEllipse(size * 0.46, size * 0.27, null, Fade(StudioPalette.VinylShade, 44), 0.8));
            canvas.Children.Add(DiscEllipse(size * 0.36, size * 0.32, StudioPalette.Brass, null, 0));
            canvas.Children.Add(DiscEllipse(size * 0.075, size * 0.4625, StudioPalette.DeepCard, null, 0));
            // One light glint on the groove makes the rotation visible without adding a gradient.
            var glint = new Ellipse { Width = size * 0.042, Height = size * 0.042, Fill = B(Fade(StudioPalette.DeepText, 150)) };
            Canvas.SetLeft(glint, size * 0.70);
            Canvas.SetTop(glint, size * 0.23);
            canvas.Children.Add(glint);
            var rot = new RotateTransform(0, size / 2, size / 2);
            canvas.RenderTransform = rot;
            if (spin)
            {
                var turn = new DoubleAnimation(0, 360, TimeSpan.FromSeconds(22));
                turn.RepeatBehavior = RepeatBehavior.Forever;
                canvas.Loaded += delegate { rot.BeginAnimation(RotateTransform.AngleProperty, turn); };
                canvas.Unloaded += delegate { rot.BeginAnimation(RotateTransform.AngleProperty, null); };
            }
            holder.Children.Add(canvas);
            return holder;
        }

        static Color Fade(Color c, byte a)
        {
            return Color.FromArgb(a, c.R, c.G, c.B);
        }

        static Ellipse DiscEllipse(double d, double offset, Color? fill, Color? stroke, double strokeThickness)
        {
            var e = new Ellipse { Width = d, Height = d };
            if (fill.HasValue) e.Fill = B(fill.Value);
            if (stroke.HasValue) { e.Stroke = B(stroke.Value); e.StrokeThickness = strokeThickness; }
            Canvas.SetLeft(e, offset);
            Canvas.SetTop(e, offset);
            return e;
        }
    }
}
