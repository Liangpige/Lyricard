// ---------------------------------------------------------------------------
// MainWindow.cs
//
/// The control panel (640x480, four pages: home / look / lyrics / about) plus the
/// hand-rolled WPF widgets and motion primitives the rest of the UI shares. No XAML,
/// no third-party toolkit -- every control here is built in code.
// ---------------------------------------------------------------------------
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Markup;
using System.Windows.Shapes;
using System.Threading;
using System.Windows.Threading;

namespace Amc
{
    public partial class MainWindow
    {

        /// <summary>A click on a board module: logged for now, the editing tools arrive in Step 8/9.</summary>
        void OnBoardModuleClicked(ModuleKind kind, FrameworkElement el)
        {
            LyricsService.Log("board hit " + kind + " tag=" + (el == null ? "<null>" : (el.Tag == null ? "?" : el.Tag.ToString())));
        }

        /// <summary>Preview follows the card through its event; nothing here runs on a timer.</summary>
        void OnCardLayoutChanged()
        {
            // The board is a sketch pad with its own draft: it deliberately ignores content ticks.
        }

        void OnCardLookChanged()
        {
            // Font size / cover size changed: the boxes in the board have to grow or shrink with it,
            // otherwise the frame you drag is not the box the card will draw.
            if (_preview != null) _preview.RefreshMetrics();
        }

        /// <summary>Minimise / close glyph drawn as strokes, matching the card's flat style.</summary>
        UIElement Chrome(string kind, Action act)
        {
            var host = new Border
            {
                Width = 31,
                Height = 31,
                CornerRadius = new CornerRadius(10),
                Background = Brushes.Transparent,
                Margin = new Thickness(3, 0, 0, 0),
                Cursor = Cursors.Hand
            };
            var canvas = new Canvas { Width = 31, Height = 31 };

            if (kind == "min")
            {
                var l = new Line { X1 = 11, Y1 = 16, X2 = 20, Y2 = 16, Stroke = new SolidColorBrush(TextDim), StrokeThickness = 1.45 };
                l.StrokeStartLineCap = PenLineCap.Round;
                l.StrokeEndLineCap = PenLineCap.Round;
                canvas.Children.Add(l);
            }
            else
            {
                var x1 = new Line { X1 = 12, Y1 = 12, X2 = 19, Y2 = 19, Stroke = new SolidColorBrush(TextDim), StrokeThickness = 1.45 };
                var x2 = new Line { X1 = 19, Y1 = 12, X2 = 12, Y2 = 19, Stroke = new SolidColorBrush(TextDim), StrokeThickness = 1.45 };
                x1.StrokeStartLineCap = PenLineCap.Round; x1.StrokeEndLineCap = PenLineCap.Round;
                x2.StrokeStartLineCap = PenLineCap.Round; x2.StrokeEndLineCap = PenLineCap.Round;
                canvas.Children.Add(x1);
                canvas.Children.Add(x2);
            }

            host.Child = canvas;
            // Kit motion: a fast wash on the way in, a slower one going out, and the glyph
            // brightens with it so the button reads as one surface.
            var chromeBg = new SolidColorBrush(Color.FromArgb(0, 24, 40, 34));
            host.Background = chromeBg;
            var glyphInk = new SolidColorBrush(TextDim);
            foreach (var child in canvas.Children)
            {
                var ln = child as Line;
                if (ln != null) ln.Stroke = glyphInk;
            }
            host.MouseEnter += delegate
            {
                UiMotion.Color(chromeBg, StudioPalette.PaperDeep, _kit.MotionFast);
                UiMotion.Color(glyphInk, kind == "close" ? StudioPalette.Danger : StudioPalette.Ink, _kit.MotionFast);
            };
            host.MouseLeave += delegate
            {
                UiMotion.Color(chromeBg, Color.FromArgb(0, 24, 40, 34), _kit.MotionBase);
                UiMotion.Color(glyphInk, TextDim, _kit.MotionBase);
            };
            // Minimise/close glyphs are text too -- dip the opacity instead of scaling it.
            host.PreviewMouseLeftButtonDown += delegate { UiMotion.Opacity(host, 0.68, 90); };
            host.PreviewMouseLeftButtonUp += delegate { UiMotion.Opacity(host, 1.0, 200); };
            host.MouseLeftButtonUp += delegate
            {
                // Minimising or hiding swallows the mouse-up that would undo the press dim,
                // so put it back before acting -- otherwise the button stays at 0.86.
                UiMotion.Opacity(host, 1.0, _kit.MotionFast);
                act();
            };
            return host;
        }

    }
}
