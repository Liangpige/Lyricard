// ---------------------------------------------------------------------------
// LookPages.cs
//
// The appearance tab is eleven stops, one page each:
//   画板 / 卡片 / 歌名 / 艺人 / 歌词 / 进度条 / 按钮 / 频谱 / 封面 / 律动 / 预设
// Every builder here fills the right-hand column for exactly one stop; LookPage()
// in MainWindow.cs only picks which one runs. A new stop is therefore a builder
// plus one entry in RailOrder -- never a slice of an already finished page, which
// is what broke the card grouping when it was tried.
// ---------------------------------------------------------------------------
using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using System.Collections.Generic;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Amc
{
    public partial class MainWindow
    {

        /// <summary>进度条: thickness, track and fill (its length is a template size).</summary>
        void BarStop(StackPanel box)
        {
            box.Children.Add(Section(Strings.T("sec.bar")));
            box.Children.Add(Row(Strings.T("lbl.progressStyle"), Segmented(
                new string[] { Strings.T("bar.style.line"), Strings.T("bar.style.pill"), Strings.T("bar.style.glow"), Strings.T("bar.style.segment") },
                BarStyleIndex(),
                delegate(int i)
                {
                    _cfg.ProgressBarStyle = BarStyleAt(i);
                    _card.ApplyLook();
                    _cfg.SaveDebounced();
                    RebuildAll();
                })));
            if (_cfg.ProgressBarStyle == ProgressBar.Line || _cfg.ProgressBarStyle == ProgressBar.Segment)
                box.Children.Add(Row(Strings.T("lbl.barRadius"), Stepper(_cfg.ProgressBarRadius, 0, 20, 1, "0", delegate(double v)
                { _cfg.ProgressBarRadius = v; _card.ApplyLook(); _cfg.SaveDebounced(); })));
            box.Children.Add(Row(Strings.T("lbl.barThickness"), Stepper(_cfg.BarThickness, 2, 8, 0.5, "0.0", delegate(double v)
            { _cfg.BarThickness = v; _card.ApplyLook(); _cfg.SaveDebounced(); })));
            FrameworkElement barColorRow = ColorRow(Strings.T("lbl.barColor"), _cfg.BarColor, true, delegate(string v)
            { _cfg.BarColor = v; _card.ApplyLook(); _cfg.SaveDebounced(); });
            box.Children.Add(barColorRow);
            FrameworkElement barFillRow = ColorRow(Strings.T("lbl.barFill"), _cfg.BarFillColor, true, delegate(string v)
            { _cfg.BarFillColor = v; _card.ApplyLook(); _cfg.SaveDebounced(); });
            box.Children.Add(barFillRow);
            FrameworkElement[] barFillAdapt = AdaptPairRows(Strings.T("lbl.adaptFillLight"), _cfg.BarFillLight, delegate(string v) { _cfg.BarFillLight = v; },
                Strings.T("lbl.adaptFillDark"), _cfg.BarFillDark, delegate(string v) { _cfg.BarFillDark = v; }, true);
            FrameworkElement[] barTrackAdapt = AdaptPairRows(Strings.T("lbl.adaptTrackLight"), _cfg.BarTrackLight, delegate(string v) { _cfg.BarTrackLight = v; },
                Strings.T("lbl.adaptTrackDark"), _cfg.BarTrackDark, delegate(string v) { _cfg.BarTrackDark = v; }, true);
            FrameworkElement[] barAdapt = new FrameworkElement[4];
            barFillAdapt.CopyTo(barAdapt, 0); barTrackAdapt.CopyTo(barAdapt, 2);
            AdaptSection(box, _cfg.AdaptBar, delegate(bool on) { _cfg.AdaptBar = on; }, barAdapt, barColorRow, barFillRow);
            box.Children.Add(Hint(Strings.T("lbl.adaptTrackHint")));
        }


        /// <summary>按钮: the colour of the transport row under the lyrics.</summary>
        void ButtonStop(StackPanel box)
        {
            box.Children.Add(Section(Strings.T("rail.buttons")));
            FrameworkElement controlsColorRow = ColorRow(Strings.T("lbl.controlsColor"), _cfg.ControlsColor, delegate(string v)
            { _cfg.ControlsColor = v; _card.ApplyLook(); _cfg.SaveDebounced(); });
            box.Children.Add(controlsColorRow);
            FrameworkElement[] btnAdapt = AdaptPairRows(Strings.T("lbl.adaptLight"), _cfg.ControlsLight, delegate(string v) { _cfg.ControlsLight = v; },
                Strings.T("lbl.adaptDark"), _cfg.ControlsDark, delegate(string v) { _cfg.ControlsDark = v; });
            AdaptSection(box, _cfg.AdaptBtn, delegate(bool on) { _cfg.AdaptBtn = on; }, btnAdapt, controlsColorRow);
        }
    }
}
