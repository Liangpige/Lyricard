// ---------------------------------------------------------------------------
// ColorPage.Paint.cs · painting and pointer-mapping helpers for the colour study.
//
// These are deliberately tiny: swatches, the two preview captions, the hue and
// alpha thumbs, and the mapping from pointer coordinates back to HSV/A. They
// live in their own partial file to keep ColorPage.cs focused on its layout
// and on the commit/cancel contract.
// ---------------------------------------------------------------------------
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Amc
{
    public partial class MainWindow
    {
        StackPanel CpPreviewGroup(string label, Border swatch)
        {
            var g = new StackPanel();
            TextBlock cap = StudioKit.Overline(label, StudioPalette.Faint);
            cap.Margin = new Thickness(1, 0, 0, 5);
            g.Children.Add(cap);
            g.Children.Add(swatch);
            return g;
        }

        static Color CpColorOf(string hex)
        {
            Color c;
            if (!ColorPicker.ParseHex(hex, out c)) return Color.FromRgb(0xF2, 0xF3, 0xF5);
            return c;
        }

        Border CpGradientBar(Brush fill)
        {
            return new Border
            {
                Width = CpW,
                Height = 14.0,
                CornerRadius = new CornerRadius(4),
                Background = fill,
                BorderThickness = new Thickness(1),
                BorderBrush = StudioKit.B(StudioPalette.LineStrong),
                HorizontalAlignment = HorizontalAlignment.Left
            };
        }

        Border CpBarMark(FrameworkElement host)
        {
            return new Border
            {
                Width = 10.0,
                Height = 18.0,
                CornerRadius = new CornerRadius(3),
                BorderThickness = new Thickness(2),
                BorderBrush = StudioKit.B(StudioPalette.Ink),
                Background = StudioKit.B(StudioPalette.Surface),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center
            };
        }

        Border CpDot(Color c, double size)
        {
            var outer = new Border
            {
                Width = size,
                Height = size,
                CornerRadius = new CornerRadius(size / 2.0),
                Background = CpChecker(),
                BorderThickness = new Thickness(1),
                BorderBrush = StudioKit.B(StudioPalette.LineStrong)
            };
            outer.Child = new Border { CornerRadius = new CornerRadius(size / 2.0 - 1.0), Background = new SolidColorBrush(c) };
            return outer;
        }

        void CpSquareFromPoint(Canvas layer, MouseEventArgs e)
        {
            Point p = e.GetPosition(layer);
            _cpS = ColorPicker.Clamp(p.X / (CpW - 1.0), 0.0, 1.0);
            _cpV = 1.0 - ColorPicker.Clamp(p.Y / (CpH - 1.0), 0.0, 1.0);
            CpLiveApply();
        }

        void CpHueFromPoint(Grid host, MouseEventArgs e)
        {
            Point p = e.GetPosition(host);
            double t = ColorPicker.Clamp((p.X - 5.0) / (CpW - 10.0), 0.0, 1.0);
            _cpH = t * 360.0;
            ColorPicker.FillSquare(_cpBmp, _cpH);
            CpLiveApply();
        }

        void CpAlphaFromPoint(Grid host, MouseEventArgs e)
        {
            Point p = e.GetPosition(host);
            double t = ColorPicker.Clamp((p.X - 5.0) / (CpW - 10.0), 0.0, 1.0);
            _cpA = (int)Math.Round(t * 255.0);
            CpLiveApply();
        }

        void CpCommitHex()
        {
            if (_cpSync || _cpHex == null) return;
            Color c;
            if (!ColorPicker.ParseHex(_cpHex.Text, out c))
            {
                CpSyncUi();
                _cpHex.Text = ColorPicker.FormatHex(CpColor(), _cpAlphaOk);
                return;
            }
            _cpA = _cpAlphaOk ? (int)c.A : 255;
            ColorPicker.RgbToHsv(c.R / 255.0, c.G / 255.0, c.B / 255.0, out _cpH, out _cpS, out _cpV);
            CpFlushLive();
        }

        void RefreshAlphaPreview()
        {
            CpSyncUi();
        }
    }
}
