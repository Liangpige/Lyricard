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

        /// <summary>A scroll viewport with a thin indicator drawn by the kit.</summary>
        /// <remarks>
        /// The bar cannot be a themed ScrollBar: a hand-built template needs a Track, and Track does
        /// not implement IAddChild, so FrameworkElementFactory cannot give it children -- the only
        /// border that could stand in as PART_Thumb then stretched over the whole rail and stopped
        /// showing the position. Squeezing the stock bar's width had no visible effect either (its
        /// template keeps the system width). So the bar is hidden and the kit draws the position
        /// itself, in a grid next to the content.
        /// </remarks>
        public static ScrollViewer Scroll(UiTheme t, UIElement child, Color background, out FrameworkElement hostView)
        {
            Color brass = StudioPalette.Brass;
            Color hover = StudioPalette.Mix(brass, StudioPalette.Ink, 0.28);
            return Scroll(t, child, background, out hostView,
                Color.FromArgb(105, brass.R, brass.G, brass.B), Color.FromArgb(205, hover.R, hover.G, hover.B));
        }

        /// <summary>Same thin indicator, with the ink colours chosen by the caller. The default
        /// is aged brass on the studio's ink-green charcoal; documents keep their own shade.</summary>
        public static ScrollViewer Scroll(UiTheme t, UIElement child, Color background, out FrameworkElement hostView,
            Color thumbColor, Color thumbHover)
        {
            var sv = new ScrollViewer();
            sv.Background = t.Brush(background);
            sv.VerticalScrollBarVisibility = ScrollBarVisibility.Hidden;
            sv.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            sv.PanningMode = PanningMode.VerticalOnly;
            sv.CanContentScroll = false;   // pixel offsets, so the ease is not quantised to items
            sv.Content = child;

            var thumb = new Border();
            thumb.Width = 4;
            thumb.CornerRadius = new CornerRadius(2);
            thumb.HorizontalAlignment = HorizontalAlignment.Right;
            thumb.VerticalAlignment = VerticalAlignment.Top;
            thumb.Background = t.Brush(thumbColor);
            thumb.Visibility = Visibility.Collapsed;
            thumb.Cursor = Cursors.Hand;
            // A little air from the frame, so the handle reads as an object rather than an edge.
            thumb.Margin = new Thickness(0, 4, 4, 4);

            var host = new Grid();
            host.Children.Add(sv);
            host.Children.Add(thumb);
            WireThumb(t, sv, thumb, thumbColor, thumbHover);
            SmoothWheel(sv);
            // Callers add hostView (the shell places a Border and a ContentControl around it) while
            // keeping the ScrollViewer itself, which is what the page asks for offsets.
            hostView = host;
            return sv;
        }

        /// <summary>Wheel scrolling eases into place instead of hopping a fixed number of lines.</summary>
        /// <remarks>
        /// WPF's own wheel handler moves the offset once per notch, which on a tall page reads as a
        /// snap. Here the offset is animated: every frame covers a share of what is left, so a notch
        /// settles in about a fifth of a second and a spun wheel still tracks the finger.
        /// The indicator listens to ScrollChanged, so the handle rides the same animation.
        /// </remarks>
        /// <summary>Glides the viewport to <paramref name="y"/> over <paramref name="ms"/>.</summary>
        public static void ScrollTo(ScrollViewer sv, double y, double ms)
        {
            if (sv == null) return;
            if (ms <= 0)
            {
                sv.ScrollToVerticalOffset(y);
                return;
            }
            double from = sv.VerticalOffset;
            double span = y - from;
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            EventHandler frame = null;
            frame = delegate
            {
                double elapsed = (System.Diagnostics.Stopwatch.GetTimestamp() - t0) / (double)System.Diagnostics.Stopwatch.Frequency;
                double p = Math.Min(1.0, elapsed / (ms / 1000.0));
                // cubic ease-out: quick to leave, slow to land, which is what a jump to a stop
                // should feel like.
                double k = 1.0 - Math.Pow(1.0 - p, 3.0);
                sv.ScrollToVerticalOffset(from + span * k);
                if (p >= 1.0) CompositionTarget.Rendering -= frame;
            };
            CompositionTarget.Rendering += frame;
        }

        static void SmoothWheel(ScrollViewer sv)
        {
            const double Step = 60;        // distance of one notch
            const double Settle = 0.075;   // seconds, time constant of the ease
            double target = 0;
            long lastTick = 0;
            bool easing = false;
            var clock = System.Diagnostics.Stopwatch.StartNew();

            // The frame handler is created once and only added or removed, never nulled: a wheel
            // notch after a finished ease has to find it again.
            EventHandler frame = null;
            Action stop = null;

            frame = delegate
            {
                if (!easing) return;
                long now = clock.ElapsedTicks;
                double dt = lastTick == 0 ? 1.0 / 60.0 : (now - lastTick) / (double)System.Diagnostics.Stopwatch.Frequency;
                lastTick = now;
                if (dt <= 0) dt = 1.0 / 60.0;
                if (dt > 0.05) dt = 0.05;      // never lurch after a stall

                // Frame-rate independent ease: the distance covered per second is the same whether
                // this machine renders at 60 or 144 Hz.
                double k = 1.0 - Math.Exp(-dt / Settle);
                double cur = sv.VerticalOffset;
                double left = target - cur;
                if (Math.Abs(left) < 0.6)
                {
                    stop();
                    return;
                }
                sv.ScrollToVerticalOffset(cur + left * k);
            };

            stop = delegate
            {
                if (!easing) return;
                easing = false;
                CompositionTarget.Rendering -= frame;
                sv.ScrollToVerticalOffset(target);
            };

            sv.PreviewMouseWheel += delegate(object s, MouseWheelEventArgs e)
            {
                if (sv.ScrollableHeight <= 0) return;
                // Take over from wherever the viewport actually is, so a notch arriving mid-ease
                // continues the motion instead of restarting it.
                if (!easing) target = sv.VerticalOffset;
                target -= e.Delta / 120.0 * Step;
                if (target < 0) target = 0;
                if (target > sv.ScrollableHeight) target = sv.ScrollableHeight;
                if (!easing)
                {
                    easing = true;
                    lastTick = 0;
                    CompositionTarget.Rendering += frame;
                }
                e.Handled = true;
            };

            // Anything else that moves the viewport (the handle, a restored page) takes over; a new
            // page resizes the viewport, and an ease still running would drag it off the restored spot.
            sv.ScrollChanged += delegate
            {
                if (!easing) target = sv.VerticalOffset;
            };
            sv.SizeChanged += delegate
            {
                stop();
                target = sv.VerticalOffset;
            };
        }

        static void WireThumb(UiTheme t, ScrollViewer sv, Border thumb, Color thumbColor, Color thumbHover)
        {
            Action place = delegate
            {
                double track = sv.ViewportHeight - 8;
                double extent = sv.ExtentHeight;
                if (track <= 0 || extent <= sv.ViewportHeight + 0.5)
                {
                    thumb.Visibility = Visibility.Collapsed;
                    return;
                }
                thumb.Visibility = Visibility.Visible;
                double h = Math.Max(28, track * sv.ViewportHeight / extent);
                if (h > track) h = track;
                double max = Math.Max(0.001, extent - sv.ViewportHeight);
                double y = (track - h) * (sv.VerticalOffset / max);
                thumb.Height = h;
                thumb.Margin = new Thickness(0, 4 + y, 4, 4);
            };

            sv.ScrollChanged += delegate { place(); };
            sv.SizeChanged += delegate { place(); };

            double grab = 0;
            bool dragging = false;
            thumb.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                grab = e.GetPosition(thumb).Y;
                dragging = true;
                thumb.CaptureMouse();
                e.Handled = true;
            };
            thumb.MouseMove += delegate(object s, MouseEventArgs e)
            {
                if (!dragging) return;
                double track = sv.ViewportHeight - 8;
                double max = Math.Max(0.001, sv.ExtentHeight - sv.ViewportHeight);
                double room = Math.Max(1, track - thumb.Height);
                double y = e.GetPosition(thumb.Parent as IInputElement).Y - grab - 4;
                if (y < 0) y = 0;
                if (y > room) y = room;
                sv.ScrollToVerticalOffset(y / room * max);
            };
            thumb.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                dragging = false;
                thumb.ReleaseMouseCapture();
            };
            thumb.MouseEnter += delegate { UiMotion.Color((SolidColorBrush)thumb.Background, thumbHover, t.MotionFast); };
            thumb.MouseLeave += delegate { UiMotion.Color((SolidColorBrush)thumb.Background, thumbColor, t.MotionBase); };
            place();
        }

        /// <summary>HandyControl rounds every control edge; WPF needs the clip spelled out for
        /// children that animate (ripples) so they cannot paint past the corner.</summary>
        public static void ClipRounded(Border b, double radius)
        {
            b.SizeChanged += delegate
            {
                if (b.ActualWidth <= 0 || b.ActualHeight <= 0) return;
                b.Clip = new RectangleGeometry(new Rect(0, 0, b.ActualWidth, b.ActualHeight), radius, radius);
            };
        }

    }
}
