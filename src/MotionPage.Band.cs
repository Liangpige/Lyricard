// ---------------------------------------------------------------------------
// MotionPage.Band.cs  ·  band strip, frequency row and live meter.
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
        UIElement FreqRow(Reactor r, bool start, TextBlock read, Action sync)
        {
            read.MinWidth = 66;
            read.Margin = new Thickness(8, 0, 0, 0);
            read.VerticalAlignment = VerticalAlignment.Center;
            read.Text = HzText(start ? r.StartFreq : r.EndFreq);

            var wrap = new StackPanel { Orientation = Orientation.Horizontal };
            Grid slider = UiKit.Slider(_kit, 0.0, 1.0, FreqPos(start ? r.StartFreq : r.EndFreq), delegate(double pos)
            {
                double f = FreqAt(pos);
                double width = r.EndFreq - r.StartFreq;
                if (width < 5.0) width = 5.0;
                if (start)
                {
                    r.StartFreq = f;
                    // Carry the far edge instead of collapsing to a 5 Hz sliver: dragging
                    // one slider past the other keeps the band's width.
                    if (r.StartFreq > r.EndFreq - 5.0) r.EndFreq = Math.Min(16000.0, r.StartFreq + width);
                    if (r.EndFreq > 16000.0) { r.EndFreq = 16000.0; r.StartFreq = Math.Min(r.StartFreq, 15995.0); }
                }
                else
                {
                    r.EndFreq = f;
                    if (r.EndFreq < r.StartFreq + 5.0) r.StartFreq = Math.Max(20.0, r.EndFreq - width);
                    if (r.StartFreq < 20.0) { r.StartFreq = 20.0; r.EndFreq = Math.Max(r.EndFreq, 25.0); }
                }
                sync();
            });
            slider.MouseLeftButtonUp += delegate { _cfg.SaveDebounced(); };
            wrap.Children.Add(slider);
            wrap.Children.Add(read);
            return LineRow(Strings.T(start ? "reactor.startFreq" : "reactor.endFreq"), wrap);
        }

        /// <summary>Static log grid with the row's selected band painted on top.</summary>
        sealed class BandStrip : Canvas
        {
            readonly Reactor _r;
            readonly System.Windows.Shapes.Rectangle _fill;

            public BandStrip(Reactor r)
            {
                _r = r;
                Width = 264.0;
                Height = 46.0;
                // An oscilloscope window inside the paper card: deep bottle-glass green
                // with a muted terracotta band and hairline log ticks.
                Clip = new RectangleGeometry(new Rect(0, 0, 264.0, 46.0), 8.0, 8.0);
                Background = StudioKit.B(StudioPalette.DeepCard);
                _fill = new System.Windows.Shapes.Rectangle();
                _fill.Fill = new SolidColorBrush(Color.FromArgb(170, StudioPalette.Accent.R,
                    StudioPalette.Accent.G, StudioPalette.Accent.B));
                _fill.Height = 46.0;
                Children.Add(_fill);

                double[] ticks = { 20.0, 50.0, 100.0, 200.0, 500.0, 1000.0, 2000.0, 4000.0, 8000.0, 16000.0 };
                string[] labels = { "20", "50", "100", "200", "500", "1k", "2k", "4k", "8k", "16k" };
                for (int i = 0; i < ticks.Length; i++)
                {
                    double x = XOf(ticks[i]);
                    var line = new System.Windows.Shapes.Rectangle();
                    line.Width = 1.0;
                    line.Height = 46.0;
                    line.Fill = new SolidColorBrush(Color.FromArgb(30, StudioPalette.DeepText.R,
                        StudioPalette.DeepText.G, StudioPalette.DeepText.B));
                    Canvas.SetLeft(line, x);
                    Children.Add(line);
                    if (i % 2 == 0)
                    {
                        TextBlock lab = Label(labels[i], 8, StudioPalette.DeepMuted, FontWeights.Normal);
                        Canvas.SetLeft(lab, Math.Min(236.0, x + 2.0));
                        Canvas.SetTop(lab, 30.0);
                        Children.Add(lab);
                    }
                }
                Refresh();
            }

            static double XOf(double hz)
            {
                return Math.Log(hz / 20.0) / Math.Log(800.0) * 264.0;
            }

            public void Refresh()
            {
                double lo = _r.StartFreq < 20.0 ? 20.0 : (_r.StartFreq > 16000.0 ? 16000.0 : _r.StartFreq);
                double hi = _r.EndFreq < lo + 5.0 ? lo + 5.0 : (_r.EndFreq > 16000.0 ? 16000.0 : _r.EndFreq);
                double x = XOf(lo);
                Canvas.SetLeft(_fill, x);
                _fill.Width = Math.Max(2.0, XOf(hi) - x);
            }
        }


        /// <summary>3x3 pivot picker. The chosen corner is where scale/rotation happen.</summary>
    }
}
