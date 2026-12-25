using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Amc
{
    /// <summary>Hand-drawn line icons for the studio sidebar. Every icon is a 20 DIP canvas
    /// whose strokes share one brush, so a tab can fade its icon with its label.</summary>
    public static class StudioIcons
    {
        public static Canvas Make(string key, SolidColorBrush brush)
        {
            var c = new Canvas { Width = 20, Height = 20, SnapsToDevicePixels = false };
            if (key == "home")
            {
                c.Children.Add(Stroke(brush, "M 2.6,8.7 L 10,2.8 L 17.4,8.7", false));
                c.Children.Add(Stroke(brush, "M 4.7,8.4 L 4.7,16.8 L 15.3,16.8 L 15.3,8.4", false));
                c.Children.Add(Stroke(brush, "M 8.3,16.8 L 8.3,12.6 L 11.7,12.6 L 11.7,16.8", false));
            }
            else if (key == "look")
            {
                c.Children.Add(Stroke(brush, "M 10,1.8 L 11.8,8.2 L 18.2,10 L 11.8,11.8 L 10,18.2 L 8.2,11.8 L 1.8,10 L 8.2,8.2 Z", false));
                c.Children.Add(Dot(brush, 14.5, 4.0, 1.3));
            }
            else if (key == "theme")
            {
                // Four ink wells on a rounded swatch: a small, quiet colour series.
                c.Children.Add(Stroke(brush, "M 5.4,3 L 14.6,3 Q 17,3 17,5.4 L 17,14.6 Q 17,17 14.6,17 L 5.4,17 Q 3,17 3,14.6 L 3,5.4 Q 3,3 5.4,3 Z", false));
                c.Children.Add(Dot(brush, 7.4, 7.4, 1.55));
                c.Children.Add(Dot(brush, 12.6, 7.4, 1.55));
                c.Children.Add(Dot(brush, 7.4, 12.6, 1.55));
                c.Children.Add(Dot(brush, 12.6, 12.6, 1.55));
            }
            else if (key == "motion")
            {
                c.Children.Add(Stroke(brush, "M 2.5,12.5 L 2.5,8.2 M 6.3,15.8 L 6.3,4.4 M 10,17.3 L 10,2.8 M 13.7,14.5 L 13.7,5.7 M 17.5,11.2 L 17.5,8.8", false));
            }
            else if (key == "lyrics")
            {
                c.Children.Add(Stroke(brush, "M 3,5.2 L 17,5.2 M 3,10 L 13.8,10 M 3,14.8 L 10.2,14.8", false));
                c.Children.Add(Dot(brush, 16.6, 14.8, 1.65));
            }
            else if (key == "settings")
            {
                c.Children.Add(Stroke(brush, "M 2.8,5.8 L 17.2,5.8 M 2.8,14.2 L 17.2,14.2", false));
                c.Children.Add(Ring(brush, 6.3, 5.8, 2.8));
                c.Children.Add(Ring(brush, 13.6, 14.2, 2.8));
                c.Children.Add(Dot(brush, 6.3, 5.8, 0.9));
                c.Children.Add(Dot(brush, 13.6, 14.2, 0.9));
            }
            else if (key == "about")
            {
                var ring = new Ellipse { Width = 15.4, Height = 15.4, Stroke = brush, StrokeThickness = 1.55 };
                Canvas.SetLeft(ring, 2.3); Canvas.SetTop(ring, 2.3);
                c.Children.Add(ring);
                c.Children.Add(Dot(brush, 10, 6.4, 1.0));
                c.Children.Add(Stroke(brush, "M 10,9.2 L 10,14.0", false));
            }
            return c;
        }

        static Path Stroke(SolidColorBrush brush, string data, bool fill)
        {
            var p = new Path
            {
                Data = Geometry.Parse(data),
                Stroke = brush,
                StrokeThickness = 1.55,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
                Fill = fill ? brush : null,
                SnapsToDevicePixels = false
            };
            return p;
        }

        static Ellipse Dot(SolidColorBrush brush, double cx, double cy, double r)
        {
            var e = new Ellipse { Width = r * 2, Height = r * 2, Fill = brush };
            Canvas.SetLeft(e, cx - r);
            Canvas.SetTop(e, cy - r);
            return e;
        }

        static Ellipse Ring(SolidColorBrush brush, double cx, double cy, double r)
        {
            var e = new Ellipse { Width = r * 2, Height = r * 2, Stroke = brush, StrokeThickness = 1.55, Fill = StudioKit.B(StudioPalette.SurfaceAlt) };
            Canvas.SetLeft(e, cx - r);
            Canvas.SetTop(e, cy - r);
            return e;
        }
    }
}
