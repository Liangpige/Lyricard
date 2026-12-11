// ---------------------------------------------------------------------------
// MotionPage.Slider.cs  ·  anchor row, target defaults and the generic slider row.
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
        UIElement AnchorRow(Reactor r)
        {
            var dots = new Grid { Width = 48.0, Height = 48.0, HorizontalAlignment = HorizontalAlignment.Left };
            for (int i = 0; i < 3; i++) dots.ColumnDefinitions.Add(new ColumnDefinition());
            for (int j = 0; j < 3; j++) dots.RowDefinitions.Add(new RowDefinition());

            var wrap = new StackPanel { Orientation = Orientation.Horizontal };
            var marks = new List<Border>();
            for (int j = 0; j < 3; j++)
            {
                for (int i = 0; i < 3; i++)
                {
                    double ox = i * 0.5, oy = j * 0.5;
                    bool on = Math.Abs(r.OriginX - ox) < 0.01 && Math.Abs(r.OriginY - oy) < 0.01;
                    var dot = new Border
                    {
                        Width = 10.0,
                        Height = 10.0,
                        Margin = new Thickness(3),
                        CornerRadius = new CornerRadius(5),
                        Background = new SolidColorBrush(on ? Color.FromRgb(246, 247, 249) : Color.FromArgb(60, 255, 255, 255)),
                        BorderBrush = new SolidColorBrush(Color.FromArgb((byte)(on ? 220 : 30), 255, 255, 255)),
                        BorderThickness = new Thickness(1),
                        Cursor = Cursors.Hand
                    };
                    Grid.SetColumn(dot, i);
                    Grid.SetRow(dot, j);
                    dots.Children.Add(dot);
                    marks.Add(dot);
                    dot.MouseLeftButtonUp += delegate
                    {
                        r.OriginX = ox;
                        r.OriginY = oy;
                        for (int k = 0; k < marks.Count; k++)
                        {
                            bool sel = k == marks.IndexOf(dot);
                            marks[k].Background = new SolidColorBrush(sel ? Color.FromRgb(246, 247, 249) : Color.FromArgb(60, 255, 255, 255));
                            marks[k].BorderBrush = new SolidColorBrush(Color.FromArgb((byte)(sel ? 220 : 30), 255, 255, 255));
                        }
                        _cfg.SaveDebounced();
                    };
                }
            }
            wrap.Children.Add(dots);
            TextBlock hint = Hint(Strings.T("reactor.originHint"));
            hint.MaxWidth = 420.0;
            hint.Margin = new Thickness(12, 0, 0, 0);
            hint.VerticalAlignment = VerticalAlignment.Center;
            wrap.Children.Add(hint);
            return LineRow(Strings.T("reactor.origin"), wrap);
        }

        void ApplyTargetDefaults(Reactor r, ReactorTarget t)
        {
            r.Target = t.Id;
            r.Base = t.Base;
            r.HasBase = true;
            if (t.Property == "offset") { r.Angle = 90.0; r.HasAngle = true; }
            r.Amount = t.DefaultAmount;
            r.Invert = t.DefaultInvert;
            r.Mode = "add";
        }

        // ---- small pieces --------------------------------------------------

        UIElement LineRow(string label, UIElement control)
        {
            var g = new Grid { Margin = new Thickness(0, 3, 0, 3) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            TextBlock l = Label(label, 11, TextDim, FontWeights.Normal);
            l.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(l, 0);
            g.Children.Add(l);
            FrameworkElement fe = control as FrameworkElement;
            if (fe != null)
            {
                fe.HorizontalAlignment = HorizontalAlignment.Left;
                fe.VerticalAlignment = VerticalAlignment.Center;
            }
            Grid.SetColumn(control, 1);
            g.Children.Add(control);
            return g;
        }

        /// <summary>A 200 px slider plus its live readout. Save only on mouse-up.</summary>
        UIElement SliderRow(string label, double min, double max, double value, double step,
                            Func<double, string> show, Action<double> apply, Action commit)
        {
            double v0 = Snap(value, step, min, max);
            var wrap = new StackPanel { Orientation = Orientation.Horizontal };
            TextBlock read = Label(show(v0), 11, TextDim, FontWeights.Normal);
            read.MinWidth = 66;
            read.Margin = new Thickness(8, 0, 0, 0);
            read.VerticalAlignment = VerticalAlignment.Center;

            Grid slider = UiKit.Slider(_kit, min, max, v0, delegate(double v)
            {
                double snapped = Snap(v, step, min, max);
                apply(snapped);
                read.Text = show(snapped);
            });
            slider.MouseLeftButtonUp += delegate { commit(); };
            wrap.Children.Add(slider);
            wrap.Children.Add(read);
            return LineRow(label, wrap);
        }

    }
}
