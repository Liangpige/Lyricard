// ---------------------------------------------------------------------------
// MotionPage.Feel.cs  ·  feel scale, range body and frequency math.
// ---------------------------------------------------------------------------
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Amc
{
    public partial class MainWindow
    {
        static int FeelIndex(Reactor r)
        {
            if (Math.Abs(r.Attack - 0.030) < 0.001 && Math.Abs(r.Release - 0.260) < 0.002) return 1;
            if (Math.Abs(r.Attack - 0.004) < 0.001 && Math.Abs(r.Release - 0.060) < 0.002) return 2;
            return 0;
        }

        UIElement RangeBody(Reactor r, ReactorTarget t, TextBlock summary)
        {
            var box = new StackPanel();

            box.Children.Add(SliderRow(Strings.T("motion.base"), t.BaseMin, t.BaseMax, r.Base, t.BaseStep,
                delegate(double v) { return ValueText(t, v); },
                delegate(double v) { r.Base = v; r.HasBase = true; },
                delegate { summary.Text = ReactorSummary(r, t); _cfg.SaveDebounced(); }));

            box.Children.Add(SliderRow(Strings.T("motion.amount"), 0, t.AmountMax, r.Amount, t.AmountStep,
                delegate(double v) { return AmountText(t, v); },
                delegate(double v) { r.Amount = v; },
                delegate { summary.Text = ReactorSummary(r, t); _cfg.SaveDebounced(); }));

            box.Children.Add(LineRow(Strings.T("motion.invert"), Toggle(r.Invert, delegate(bool v)
            {
                r.Invert = v;
                _cfg.SaveDebounced();
                summary.Text = ReactorSummary(r, t);
            })));

            TextBlock hint = Hint(Strings.T("motion.invertHint"));
            hint.Margin = new Thickness(0, 2, 0, 0);
            box.Children.Add(hint);

            // Level meter: the row's envelope, not the raw FFT, so it matches what the card does.
            var meter = new Grid { Width = 180, Height = 4, HorizontalAlignment = HorizontalAlignment.Left };
            var track = new Border();
            track.CornerRadius = new CornerRadius(2);
            track.Background = new SolidColorBrush(Color.FromArgb(30, 255, 255, 255));
            meter.Children.Add(track);
            var fill = new Border();
            fill.CornerRadius = new CornerRadius(2);
            fill.HorizontalAlignment = HorizontalAlignment.Left;
            fill.Background = new SolidColorBrush(Color.FromArgb(200, 255, 255, 255));
            fill.Width = 2;
            meter.Children.Add(fill);
            var mr = new MotionMeter();
            mr.R = r; mr.Fill = fill; mr.Width = 180.0;
            _motionMeters.Add(mr);
            box.Children.Add(LineRow(Strings.T("reactor.meter"), meter));
            return box;
        }

        /// <summary>0..1 slider position on a log frequency axis (20 Hz - 16 kHz).</summary>
        static double FreqPos(double hz)
        {
            if (hz < 20.0) hz = 20.0;
            if (hz > 16000.0) hz = 16000.0;
            return Math.Log(hz / 20.0) / Math.Log(800.0);
        }

        static double FreqAt(double pos)
        {
            if (pos < 0.0) pos = 0.0;
            if (pos > 1.0) pos = 1.0;
            return 20.0 * Math.Pow(800.0, pos);
        }

        static string HzText(double hz)
        {
            return hz >= 1000.0 ? Num(hz / 1000.0, "0.##") + " kHz" : Num(hz, "0") + " Hz";
        }

        /// <summary>A log frequency slider. Dragging one edge pushes the other to keep >= 5 Hz.</summary>
    }
}
