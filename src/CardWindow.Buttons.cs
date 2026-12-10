// ---------------------------------------------------------------------------
// CardWindow.Buttons.cs
//
/// The three transport buttons: their glyphs, their colours and the hover/press feel.
// ---------------------------------------------------------------------------
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Amc
{
    public partial class CardWindow : Window
    {
        // ---------------- media buttons ----------------

        // One key, one colour: the transport row no longer borrows the lyric colour, because that
        // made 歌词颜色 silently repaint the buttons (a user-reported bug). Old configs keep
        // their look — Config.PinFollowedColours() freezes the borrowed value once at load.
        Color GlyphColor()
        {
            Color c;
            if (_cfg.AdaptBtn && ParseHex(_bgBright ? _cfg.ControlsLight : _cfg.ControlsDark, out c)) return c;
            Color? h = TryHex(_cfg.ControlsColor);
            if (h.HasValue) return h.Value;
            return Colors.White;
        }

        // Icons are hand-drawn vector shapes (rounded bars + round-joined triangles) so they
        // stay crisp at any DPI and never depend on an icon font being installed.
        Shape GlyphBar(double x, double y, double w, double h)
        {
            var r = new Rectangle
            {
                Width = w,
                Height = h,
                RadiusX = Math.Min(w, h) / 2.4,
                RadiusY = Math.Min(w, h) / 2.4,
                Fill = GlyphBrush(),
                IsHitTestVisible = false
            };
            Canvas.SetLeft(r, x);
            Canvas.SetTop(r, y);
            return r;
        }

        Shape GlyphTri(string data)
        {
            var p = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse(data),
                Fill = GlyphBrush(),
                Stroke = GlyphBrush(),
                StrokeThickness = 1.5,
                StrokeLineJoin = PenLineJoin.Round,
                IsHitTestVisible = false
            };
            return p;
        }

        sealed class Btn
        {
            public Grid Root;
            public Border Glow;
            public Border Ring;
            public string Kind;
            public Canvas Glyph;
            public ScaleTransform IconScale;
            public TranslateTransform IconShift;
        }

        Btn MakeButton(string kind, Action act, int nudge)
        {
            var b = new Btn();
            var root = new Grid
            {
                Width = 30,
                Height = 30,
                Background = Brushes.Transparent,
                Cursor = Cursors.Hand,
                Margin = new Thickness(0, 0, 2, 0)
            };
            b.Root = root;
            b.Kind = kind;

            b.Glow = new Border { CornerRadius = new CornerRadius(15), Background = GlyphTint(31), Opacity = 0.0 };
            root.Children.Add(b.Glow);

            b.Ring = new Border
            {
                CornerRadius = new CornerRadius(15),
                BorderBrush = GlyphTint(140),
                BorderThickness = new Thickness(1),
                Opacity = 0.0,
                RenderTransform = new ScaleTransform(0.6, 0.6),
                RenderTransformOrigin = new Point(0.5, 0.5),
                IsHitTestVisible = false
            };
            root.Children.Add(b.Ring);

            var host = new Grid { RenderTransformOrigin = new Point(0.5, 0.5) };
            b.IconScale = new ScaleTransform(1, 1);
            b.IconShift = new TranslateTransform(0, 0);
            var tg = new TransformGroup();
            tg.Children.Add(b.IconScale);
            tg.Children.Add(b.IconShift);
            host.RenderTransform = tg;

            b.Glyph = new Canvas
            {
                Width = 16,
                Height = 16,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 1, 0, 0)
            };
            FillGlyph(b.Glyph, kind);
            host.Children.Add(b.Glyph);
            root.Children.Add(host);

            root.MouseEnter += delegate
            {
                AnimOpacity(b.Glow, 1.0, 130);
                AnimScale(b.IconScale, 1.12, 160);
            };
            root.MouseLeave += delegate
            {
                AnimOpacity(b.Glow, 0.0, 220);
                AnimScale(b.IconScale, 1.0, 200);
            };
            root.MouseLeftButtonDown += delegate (object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                AnimScale(b.IconScale, 0.86, 70);
                Ripple(b.Ring);
                if (nudge != 0) Nudge(b.IconShift, nudge * 2.5);
                act();
            };
            root.MouseLeftButtonUp += delegate (object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                AnimScale(b.IconScale, root.IsMouseOver ? 1.12 : 1.0, 210);
            };

            _buttons.Add(b);
            return b;
        }
    }
}
