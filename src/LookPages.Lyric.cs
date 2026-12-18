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

        /// <summary>歌词: size, alignment and colour.</summary>
        void LyricStop(StackPanel box)
        {
            box.Children.Add(Section(Strings.T("rail.lyrics")));
            box.Children.Add(Row(Strings.T("lbl.lyricSize"), Stepper(_cfg.LyricScale, 0.6, 1.6, 0.05, "0.00", delegate(double v)
            { _cfg.LyricScale = v; _card.ApplyLook(); _cfg.SaveDebounced(); })));
            box.Children.Add(WeightRow(Strings.T("lbl.lyricWeight"), _cfg.LyricWeight, delegate(int w)
            { _cfg.LyricWeight = w; _card.ApplyLook(); _cfg.SaveDebounced(); }));
            box.Children.Add(FontRow(Strings.T("lbl.lyricFont"), _cfg.LyricFont, delegate(string v) { _cfg.LyricFont = v; }));
            box.Children.Add(Row(Strings.T("lbl.alignLyrics"), Segmented(new string[] { Strings.T("align.left"), Strings.T("align.center"), Strings.T("align.right") },
                AlignIndex(ModuleKind.Lyrics), delegate(int idx) { SetModuleAlign(ModuleKind.Lyrics, idx); })));
            FrameworkElement lyricColorRow = ColorRow(Strings.T("lbl.lyricColor"), _cfg.LyricColor, delegate(string v)
            { _cfg.LyricColor = v; _card.ApplyLook(); _cfg.SaveDebounced(); });
            box.Children.Add(lyricColorRow);
            GradientBlock(box, _cfg.LyricGradient, delegate(bool v) { _cfg.LyricGradient = v; },
                _cfg.LyricGradientColor, delegate(string v) { _cfg.LyricGradientColor = v; },
                _cfg.LyricGradientAngle, delegate(double v) { _cfg.LyricGradientAngle = v; });
            // ---- lyric-only vector outline rendering (opt-in) ----
            box.Children.Add(Row(Strings.T("lbl.lyricOutline"), Toggle(_cfg.LyricOutline, delegate(bool v)
            {
                _cfg.LyricOutline = v;
                _card.ApplyLook();
                _cfg.SaveDebounced();
            })));
            box.Children.Add(Hint(Strings.T("lyricOutline.hint")));
            FrameworkElement[] lyricAdapt = AdaptPairRows(Strings.T("lbl.adaptLight"), _cfg.LyricLight, delegate(string v) { _cfg.LyricLight = v; },
                Strings.T("lbl.adaptDark"), _cfg.LyricDark, delegate(string v) { _cfg.LyricDark = v; });
            AdaptSection(box, _cfg.AdaptLyric, delegate(bool on) { _cfg.AdaptLyric = on; }, lyricAdapt, lyricColorRow);

            // ---- long single-line lyrics: pan instead of ellipsis ----
            box.Children.Add(Section(Strings.T("page.look.scroll")));
            box.Children.Add(Row(Strings.T("lbl.lyricScroll"), Toggle(_cfg.LyricScroll, delegate(bool v)
            {
                _cfg.LyricScroll = v;
                // Long-line panning needs TTML's longer/word-timed source; keep that lookup
                // enabled while scrolling is on, even if the user turned it off earlier.
                TtmlSource.Enabled = v || _cfg.TtmlLyrics;
                _card.ApplyLook();
                _card.NotifyLayoutChanged();
                _card.RefreshLyricGeometry();
                _cfg.SaveDebounced();
            })));
            box.Children.Add(Hint(Strings.T("scroll.hint")));

            // ---- multi-line lyrics (opt-in; grows the card and the board module) ----
            box.Children.Add(Section(Strings.T("page.look.multilyric")));
            FrameworkElement multiToggle = null;
            var multiRows = new List<FrameworkElement>();
            multiToggle = Row(Strings.T("lbl.multiLyric"), Toggle(_cfg.LyricMulti, delegate(bool v)
            {
                Border card = CardOf(multiToggle);
                _cfg.LyricMulti = v;
                _card.ApplyLook();
                _cfg.SaveDebounced();
                List<FrameworkElement> units = new List<FrameworkElement>();
                for (int i = 0; i < multiRows.Count; i++) units.Add(UnitOf(multiRows[i], multiToggle));
                if (v)
                {
                    double from = card != null ? card.ActualHeight : -1;
                    for (int i = 0; i < units.Count; i++) if (units[i] != null) units[i].Visibility = Visibility.Visible;
                    // Restore the rows as well: a collapse hides the two-column unit *and* every
                    // row inside it, so bringing back the unit alone left settings invisible.
                    for (int i = 0; i < multiRows.Count; i++) if (multiRows[i] != null) multiRows[i].Visibility = Visibility.Visible;
                    if (card != null) card.UpdateLayout();
                    AnimateCardGrow(card, from, 240);
                }
                else
                {
                    AnimateCardShrink(card, units, 220, delegate
                    {
                        for (int i = 0; i < units.Count; i++) if (units[i] != null) units[i].Visibility = Visibility.Collapsed;
                        if (card != null)
                        {
                            card.BeginAnimation(FrameworkElement.HeightProperty, null);
                            card.Height = double.NaN;
                            card.ClipToBounds = false;
                        }
                    });
                }
            }));
            box.Children.Add(multiToggle);
            FrameworkElement rowsRow = Row(Strings.T("lbl.lyricRows"), Stepper(_cfg.LyricRows, 1, 5, 1, "0", delegate(double v)
            {
                _cfg.LyricRows = LyricWindow.ClampRows((int)Math.Round(v));
                _cfg.LyricActiveRow = LyricWindow.ClampActive(_cfg.LyricActiveRow, _cfg.LyricRows);
                _card.ApplyLook();
                _cfg.SaveDebounced();
                RebuildAll();
            }));
            box.Children.Add(rowsRow); multiRows.Add(rowsRow);
            FrameworkElement activeRow = Row(Strings.T("lbl.lyricActiveRow"), Stepper(_cfg.LyricActiveRow, 1, _cfg.LyricRows, 1, "0", delegate(double v)
            {
                _cfg.LyricActiveRow = LyricWindow.ClampActive((int)Math.Round(v), LyricWindow.ClampRows(_cfg.LyricRows));
                _card.ApplyLook();
                _cfg.SaveDebounced();
            }));
            box.Children.Add(activeRow); multiRows.Add(activeRow);
            FrameworkElement inactiveColor = Row(Strings.T("lbl.lyricInactiveColor"), ColorRow("", _cfg.LyricInactiveColor, delegate(string v)
            {
                _cfg.LyricInactiveColor = v;
                _card.ApplyLook();
                _cfg.SaveDebounced();
            }));
            box.Children.Add(inactiveColor); multiRows.Add(inactiveColor);
            FrameworkElement inactiveOpacity = Row(Strings.T("lbl.lyricInactiveOpacity"), Stepper(_cfg.LyricInactiveOpacity, 0.1, 1.0, 0.05, "0.00", delegate(double v)
            {
                _cfg.LyricInactiveOpacity = v;
                _card.ApplyLook();
                _cfg.SaveDebounced();
            }));
            box.Children.Add(inactiveOpacity); multiRows.Add(inactiveOpacity);
            FrameworkElement activeScale = Row(Strings.T("lbl.lyricActiveScale"), Stepper(_cfg.LyricActiveScale, 1.0, 2.0, 0.05, "0.00", delegate(double v)
            {
                _cfg.LyricActiveScale = v;
                _card.ApplyLook();
                _cfg.SaveDebounced();
                RebuildAll();
            }));
            box.Children.Add(activeScale); multiRows.Add(activeScale);
            FrameworkElement lineGap = Row(Strings.T("lbl.lyricLineGap"), Stepper(_cfg.LyricLineGap, 0, 24, 1, "0", delegate(double v)
            {
                _cfg.LyricLineGap = v;
                _card.ApplyLook();
                _cfg.SaveDebounced();
                RebuildAll();
            }));
            box.Children.Add(lineGap); multiRows.Add(lineGap);
            FrameworkElement multiHint = Hint(Strings.T("multi.hint"));
            box.Children.Add(multiHint); multiRows.Add(multiHint);
            if (!_cfg.LyricMulti)
                for (int i = 0; i < multiRows.Count; i++) multiRows[i].Visibility = Visibility.Collapsed;
            else
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    // TwoColumn() reparents rows after this builder returns; make sure a stale
                    // collapse animation cannot leave the active-row / styling rows hidden.
                    for (int i = 0; i < multiRows.Count; i++)
                    {
                        FrameworkElement r = multiRows[i];
                        if (r == null) continue;
                        r.Visibility = Visibility.Visible;
                        FrameworkElement p = VisualTreeHelper.GetParent(r) as FrameworkElement;
                        if (p != null) p.Visibility = Visibility.Visible;
                    }
                }));

            // ---- translation / extra lyric rows: own card, independent of the
            // multi-line switch (the hint says multi-line lyrics must be on) ----
            box.Children.Add(Section(Strings.T("page.look.lyricExtra")));
            LyricExtraBlock(box);
        }
    }
}
