using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace Amc
{
    public static partial class StudioKit
    {
        /// <summary>
        /// A quiet tactile switch. The thumb glides with a short decelerating curve, eases
        /// through both track and thumb colours, and briefly widens/flattens under the finger
        /// before settling back to its circular resting shape.
        ///
        /// The setting is applied only after that brief gesture has finished. Many studio
        /// rows rebuild their page from the config value inside the callback; applying it
        /// immediately would replace this control before the transition became visible.
        /// Keeping the callback on the switch also coalesces rapid taps: only the final
        /// state is applied, once settled.
        /// </summary>
        public static UIElement Toggle(bool on, Action<bool> apply, bool enabled)
        {
            const double travel = 20.0;
            const int settleMs = 230;
            Color knobOn = StudioPalette.OnAccent;
            Color knobOff = StudioPalette.Mix(StudioPalette.SidebarText, StudioPalette.TrackOff, 0.22);
            var trackBrush = new SolidColorBrush(on ? StudioPalette.TealFill : StudioPalette.TrackOff);
            var thumbBrush = new SolidColorBrush(on ? knobOn : knobOff);
            var slider = new TranslateTransform(on ? travel : 0, 0);
            var squash = new ScaleTransform(1, 1);
            var motion = new TransformGroup();
            motion.Children.Add(squash);
            motion.Children.Add(slider);
            var thumb = new Border
            {
                Width = 18,
                Height = 18,
                CornerRadius = new CornerRadius(9),
                Background = thumbBrush,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(4, 0, 0, 0),
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = motion,
                IsHitTestVisible = false
            };
            var track = new Border
            {
                Width = 46,
                Height = 26,
                CornerRadius = new CornerRadius(13),
                Background = trackBrush,
                Child = thumb,
                Cursor = enabled ? Cursors.Hand : Cursors.Arrow,
                Opacity = enabled ? 1.0 : 0.36,
                Focusable = false,
                IsEnabled = enabled,
                VerticalAlignment = VerticalAlignment.Center
            };
            bool state = on;
            int gesture = 0;
            var settle = new DispatcherTimer();
            settle.Interval = TimeSpan.FromMilliseconds(settleMs);
            settle.Tick += delegate(object s, EventArgs ev)
            {
                settle.Stop();
                try { if (apply != null) apply(state); } catch { }
            };
            track.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                if (!enabled) return;
                e.Handled = true;
                state = !state;
                int mine = ++gesture;
                UiMotion.Color(trackBrush, state ? StudioPalette.TealFill : StudioPalette.TrackOff, 205);
                UiMotion.Color(thumbBrush, state ? knobOn : knobOff, 205);
                var move = new DoubleAnimation(state ? travel : 0.0, TimeSpan.FromMilliseconds(220));
                move.EasingFunction = new QuinticEase { EasingMode = EasingMode.EaseOut };
                slider.BeginAnimation(TranslateTransform.XProperty, move);

                // A shallow ink-like squash at the start of the gesture; the recovery is
                // slower than the press so the knob appears to settle, not bounce.
                var widen = new DoubleAnimation(1.15, TimeSpan.FromMilliseconds(62));
                widen.EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut };
                var flatten = new DoubleAnimation(0.93, TimeSpan.FromMilliseconds(62));
                flatten.EasingFunction = widen.EasingFunction;
                widen.Completed += delegate(object ws, EventArgs we)
                {
                    if (mine != gesture) return;
                    var relaxX = new DoubleAnimation(1.0, TimeSpan.FromMilliseconds(155));
                    relaxX.EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut };
                    var relaxY = new DoubleAnimation(1.0, TimeSpan.FromMilliseconds(155));
                    relaxY.EasingFunction = relaxX.EasingFunction;
                    squash.BeginAnimation(ScaleTransform.ScaleXProperty, relaxX);
                    squash.BeginAnimation(ScaleTransform.ScaleYProperty, relaxY);
                };
                squash.BeginAnimation(ScaleTransform.ScaleXProperty, widen);
                squash.BeginAnimation(ScaleTransform.ScaleYProperty, flatten);
                settle.Stop();
                settle.Start();
            };
            return track;
        }
    }
}
