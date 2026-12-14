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

        /// <summary>频谱: bar count, stroke, attack/release and colour (length/height are on 画板).</summary>
        void SpectrumStop(StackPanel box)
        {
            box.Children.Add(Section(Strings.T("sec.spectrum")));
            box.Children.Add(Row(Strings.T("lbl.barsCount"), Stepper(_cfg.BarsCount, 0, 96, 1, "0", delegate(double v)
            {
                _cfg.BarsCount = (int)Math.Round(v);
                _card.ApplyLook();
                _cfg.SaveDebounced();
            })));
            box.Children.Add(Row(Strings.T("lbl.barsThickness"), Stepper(_cfg.BarsThickness, 2, 14, 1, "0", delegate(double v)
            {
                _cfg.BarsThickness = v;
                _card.ApplyLook();
                _cfg.SaveDebounced();
            })));
            box.Children.Add(Row(Strings.T("lbl.minHeight"), Stepper(_cfg.BarsMinHeight, 0, 10, 0.5, "0.0", delegate(double v)
            {
                _cfg.BarsMinHeight = v;
                _cfg.SaveDebounced();
            })));
            box.Children.Add(Row(Strings.T("lbl.barsAttack"), Stepper(_cfg.BarsAttack, 0.05, 1.0, 0.05, "0.00", delegate(double v)
            {
                _cfg.BarsAttack = v;
                _cfg.SaveDebounced();
            })));
            box.Children.Add(Row(Strings.T("lbl.barsRelease"), Stepper(_cfg.BarsRelease, 0.02, 1.0, 0.02, "0.00", delegate(double v)
            {
                _cfg.BarsRelease = v;
                _cfg.SaveDebounced();
            })));
            FrameworkElement barsColorRow = ColorRow(Strings.T("lbl.barsColor"), _cfg.BarsColor, true, delegate(string v)
            {
                _cfg.BarsColor = v;
                _card.ApplyLook();
                _cfg.SaveDebounced();
            });
            box.Children.Add(barsColorRow);
            // Look of the row. Three styles share one renderer: line (the old default), dot (round
            // ticks) and mirror (grows out of the vertical centre).
            box.Children.Add(Row(Strings.T("lbl.barsStyle"), Segmented(
                new string[] { Strings.T("bars.style.line"), Strings.T("bars.style.dot"), Strings.T("bars.style.mirror") },
                _cfg.BarsStyle == "dot" ? 1 : (_cfg.BarsStyle == "mirror" ? 2 : 0),
                delegate(int i)
                {
                    _cfg.BarsStyle = i == 1 ? "dot" : (i == 2 ? "mirror" : "line");
                    _card.ApplyLook();
                    _cfg.SaveDebounced();
                })));
            box.Children.Add(Row(Strings.T("lbl.barsPeak"), Toggle(_cfg.BarsPeak, delegate(bool v)
            {
                _cfg.BarsPeak = v;
                _card.ApplyLook();
                _cfg.SaveDebounced();
            })));
            box.Children.Add(Row(Strings.T("lbl.barsGradient"), Toggle(_cfg.BarsGradient, delegate(bool v)
            {
                _cfg.BarsGradient = v;
                if (v && string.IsNullOrEmpty(_cfg.BarsColor2)) _cfg.BarsColor2 = "#FF8FB3FF";
                _card.ApplyLook();
                _cfg.SaveDebounced();
                RebuildAll();
            })));
            if (_cfg.BarsGradient)
                box.Children.Add(ColorRow(Strings.T("lbl.barsEnd"), _cfg.BarsColor2, true, delegate(string v)
                {
                    _cfg.BarsColor2 = v;
                    _card.ApplyLook();
                    _cfg.SaveDebounced();
                }));
            FrameworkElement[] barsAdapt = AdaptPairRows(Strings.T("lbl.adaptLight"), _cfg.BarsLight, delegate(string v) { _cfg.BarsLight = v; },
                Strings.T("lbl.adaptDark"), _cfg.BarsDark, delegate(string v) { _cfg.BarsDark = v; }, true);
            AdaptSection(box, _cfg.AdaptBars, delegate(bool on) { _cfg.AdaptBars = on; }, barsAdapt, barsColorRow);
        }
    }
}
