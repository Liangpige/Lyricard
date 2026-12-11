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
    /// <summary>
    /// A small set of motion helpers. Everything is a WPF animation on the property that
    /// actually needs to move, so the effects stay interruptible: hovering out mid-tween
    /// runs the reverse from wherever the value happens to be.
    /// </summary>
    public static class UiMotion
    {
        public static readonly IEasingFunction Out = new CubicEase { EasingMode = EasingMode.EaseOut };
        public static readonly IEasingFunction InOut = new CubicEase { EasingMode = EasingMode.EaseInOut };
        /// <summary>Snappier than Cubic: slides arrive without a long tail of travel.</summary>
        public static readonly IEasingFunction Quick = new QuinticEase { EasingMode = EasingMode.EaseOut };

        /// <summary>Runs work once a tween of the given length has had time to land.</summary>
        internal static void Defer(int ms, Action work)
        {
            var timer = new DispatcherTimer();
            timer.Interval = TimeSpan.FromMilliseconds(ms + 15);
            timer.Tick += delegate(object s, EventArgs e)
            {
                timer.Stop();
                if (work != null) work();
            };
            timer.Start();
        }

        /// <summary>Animate a brush's colour. The brush must be unfrozen (created for one control).</summary>
        public static void Color(SolidColorBrush brush, Color to, int ms)
        {
            if (brush == null) return;
            // Theme brushes are handed out frozen (one instance per colour). Animating a frozen
            // Freezable throws, so interactive elements must own a mutable copy -- and this guard
            // keeps a stray frozen brush from taking the window down.
            if (brush.IsFrozen) return;
            var a = new ColorAnimation(to, TimeSpan.FromMilliseconds(ms));
            a.EasingFunction = Out;
            brush.BeginAnimation(SolidColorBrush.ColorProperty, a);
        }

        public static void Opacity(UIElement el, double to, int ms)
        {
            var a = new DoubleAnimation(to, TimeSpan.FromMilliseconds(ms));
            a.EasingFunction = Out;
            el.BeginAnimation(UIElement.OpacityProperty, a);
        }

        public static void Scale(ScaleTransform st, double to, int ms)
        {
            if (st == null) return;
            var ax = new DoubleAnimation(to, TimeSpan.FromMilliseconds(ms));
            ax.EasingFunction = Out;
            var ay = new DoubleAnimation(to, TimeSpan.FromMilliseconds(ms));
            ay.EasingFunction = Out;
            st.BeginAnimation(ScaleTransform.ScaleXProperty, ax);
            st.BeginAnimation(ScaleTransform.ScaleYProperty, ay);
        }

        public static void Slide(TranslateTransform tt, double x, double y, int ms)
        {
            Slide(tt, x, y, ms, Out);
        }

        public static void Slide(TranslateTransform tt, double x, double y, int ms, IEasingFunction ease)
        {
            Slide(tt, x, y, ms, ease, 0);
        }

        /// <summary>Same slide, held back by <paramref name="delay"/> ms (staggered lists).</summary>
        public static void Slide(TranslateTransform tt, double x, double y, int ms, IEasingFunction ease, int delay)
        {
            if (tt == null) return;
            var wait = TimeSpan.FromMilliseconds(delay);
            var ax = new DoubleAnimation(x, TimeSpan.FromMilliseconds(ms));
            ax.EasingFunction = ease;
            ax.BeginTime = wait;
            var ay = new DoubleAnimation(y, TimeSpan.FromMilliseconds(ms));
            ay.EasingFunction = ease;
            ay.BeginTime = wait;
            tt.BeginAnimation(TranslateTransform.XProperty, ax);
            tt.BeginAnimation(TranslateTransform.YProperty, ay);
        }

        /// <summary>
        /// HandyControl's click feedback: a soft circle grows out of the pointer and fades.
        /// The host must be clipped to its own rounded shape (UiKit does that for buttons).
        /// </summary>
        public static void Ripple(Border host, MouseButtonEventArgs e, Color tint, double peak, int ms)
        {
            if (host == null) return;
            var pos = e.GetPosition(host);
            double w = host.ActualWidth, h = host.ActualHeight;
            if (w <= 0 || h <= 0) return;

            double dx = Math.Max(pos.X, w - pos.X);
            double dy = Math.Max(pos.Y, h - pos.Y);
            double r = Math.Sqrt(dx * dx + dy * dy);

            var layer = RippleLayer(host);

            var dot = new Ellipse();
            dot.Width = dot.Height = r * 2;
            dot.Fill = new SolidColorBrush(tint);
            dot.IsHitTestVisible = false;
            dot.RenderTransformOrigin = new Point(0.5, 0.5);
            var st = new ScaleTransform(0.05, 0.05);
            dot.RenderTransform = st;
            Canvas.SetLeft(dot, pos.X - r);
            Canvas.SetTop(dot, pos.Y - r);
            layer.Children.Add(dot);

            if (peak > 0) dot.Opacity = peak < 1.0 ? peak : 1.0;
            var grow = new DoubleAnimation(1.0, TimeSpan.FromMilliseconds(ms));
            grow.EasingFunction = Quick;
            var fade = new DoubleAnimation(0.0, TimeSpan.FromMilliseconds(ms));
            fade.BeginTime = TimeSpan.FromMilliseconds(ms * 0.20);
            fade.EasingFunction = Out;
            fade.Completed += delegate { layer.Children.Remove(dot); };
            st.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
            st.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
            dot.BeginAnimation(UIElement.OpacityProperty, fade);
            if (peak < 0) return;
        }

        /// <summary>Wraps button content in the Grid + ripple canvas the Button style expects.</summary>
        internal static Grid Body(UIElement content)
        {
            var g = new Grid();
            g.Children.Add(content);
            g.Children.Add(RippleCanvas());
            return g;
        }

        static Canvas RippleCanvas()
        {
            var c = new Canvas();
            c.Name = "ripple";
            c.IsHitTestVisible = false;
            c.ClipToBounds = true;
            c.Background = Brushes.Transparent;
            return c;
        }

        /// <summary>
        /// The transparent canvas a ripple is painted on. A Canvas measures to zero, so a dot
        /// bigger than the button cannot stretch the button -- a Grid child with negative margins
        /// did exactly that.
        /// </summary>
        static Canvas RippleLayer(Border host)
        {
            var panel = host.Child as Grid;
            if (panel == null)
            {
                var old = host.Child;
                host.Child = null;
                panel = new Grid();
                if (old != null) panel.Children.Add(old);
                host.Child = panel;
            }
            for (int i = 0; i < panel.Children.Count; i++)
            {
                var c = panel.Children[i] as Canvas;
                if (c != null && c.Name == "ripple") return c;
            }
            var layer = RippleCanvas();
            panel.Children.Add(layer);
            return layer;
        }

        /// <summary>Fade in and rise a few pixels: the entrance used by pages and cards.</summary>
        public static void Enter(FrameworkElement el, int ms, double lift)
        {
            Enter(el, ms, lift, 0);
        }

        /// <summary>Same entrance, held back by <paramref name="delay"/> ms (used to stagger cards).</summary>
        public static void Enter(FrameworkElement el, int ms, double lift, int delay)
        {
            if (el == null) return;
            var wait = TimeSpan.FromMilliseconds(delay);

            // A finished animation keeps holding its end value, and a new one without an explicit
            // From would start there -- so the second entrance of any element played as a no-op
            // (opacity already 1, transform already 0). Drop the old clock, pin the base value,
            // then animate 0 -> 1 from a known start.
            el.BeginAnimation(UIElement.OpacityProperty, null);
            el.Opacity = 0;

            var tt = el.RenderTransform as TranslateTransform;
            if (tt == null) { tt = new TranslateTransform(0, lift); el.RenderTransform = tt; }
            tt.BeginAnimation(TranslateTransform.YProperty, null);
            tt.Y = lift;

            var fade = new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(ms));
            fade.BeginTime = wait;
            fade.EasingFunction = Out;
            el.BeginAnimation(UIElement.OpacityProperty, fade);

            var ax = new DoubleAnimation(lift, 0.0, TimeSpan.FromMilliseconds(ms));
            ax.BeginTime = wait;
            ax.EasingFunction = Out;
            tt.BeginAnimation(TranslateTransform.YProperty, ax);
        }
    }
}
