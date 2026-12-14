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

        /// <summary>卡片: the whole-widget look -- scale and opacity -- plus the panel card.
        /// 透明背景 is that card's master switch: while it is on there is no panel to paint, so
        /// every other panel row collapses and leaves just the switch visible.</summary>
        /// <summary>
        /// Applies a theme from a seed colour (or from the cover average) and then repaints. Nothing
        /// is stored as a "theme": the derived colours land in the normal keys, so the user can keep
        /// tweaking them and presets capture the result like any other look.
        /// </summary>
        void ApplyTheme(string hex, bool fromCover)
        {
            Color seed;
            if (fromCover)
            {
                if (!_card.CoverSeed(out seed)) { LyricsService.Log("theme: no cover to sample"); return; }
            }
            else seed = ThemeKit.Parse(hex, Colors.White);

            ThemeKit.Apply(_cfg, seed, Backdrop.Bright);
            _card.ApplyLook();
            _cfg.SaveDebounced();
            LyricsService.Log("theme applied seed=" + ThemeKit.Hex(seed) + " light=" + Backdrop.Bright);
            RebuildAll();
        }

        void CardStop(StackPanel box)
        {
            box.Children.Add(Section(Strings.T("rail.card")));
            box.Children.Add(Row(Strings.T("lbl.scale"), Stepper(_cfg.Scale, 0.55, 2.2, 0.05, "0.00", delegate(double v)
            { _cfg.Scale = v; _card.ApplyCurrentScale(); _cfg.SaveDebounced(); })));
            box.Children.Add(Row(Strings.T("lbl.opacity"), Stepper(_cfg.Opacity, 0.25, 1.0, 0.02, "0.00", delegate(double v)
            { _cfg.Opacity = v; _card.ApplyCurrentOpacity(); _cfg.SaveDebounced(); })));
            // Text shadow is a whole-card treatment (light wallpapers need it), so it sits with
            // the other card-wide settings instead of on one of the text stops.
            box.Children.Add(Row(Strings.T("lbl.textShadow"), Toggle(_cfg.TextShadow, delegate(bool v)
            { _cfg.TextShadow = v; _card.ApplyBackdropNow(); _cfg.SaveDebounced(); })));

            // ---- 换歌动效: one master + three per-module switches ----
            box.Children.Add(Section(Strings.T("sec.songAnim")));
            box.Children.Add(Hint(Strings.T("hint.songAnim")));
            box.Children.Add(Row(Strings.T("lbl.songAnim"), Toggle(_cfg.AnimSongChange, delegate(bool v)
            { _cfg.AnimSongChange = v; _cfg.SaveDebounced(); })));
            box.Children.Add(Row(Strings.T("lbl.animTitle"), Toggle(_cfg.AnimTitleSlide, delegate(bool v)
            { _cfg.AnimTitleSlide = v; _cfg.SaveDebounced(); })));
            box.Children.Add(Row(Strings.T("lbl.animCover"), Toggle(_cfg.AnimCoverFade, delegate(bool v)
            { _cfg.AnimCoverFade = v; _cfg.SaveDebounced(); })));
            box.Children.Add(Row(Strings.T("lbl.animLyric"), Toggle(_cfg.AnimLyricFade, delegate(bool v)
            { _cfg.AnimLyricFade = v; _cfg.SaveDebounced(); })));

            // ---- 面板: master switch first, the rest of the card paints the panel ----
            // ---- 主题配色: one seed colour drives text, controls, bars and the radial spectrum ----
            box.Children.Add(Section(Strings.T("sec.theme")));
            box.Children.Add(Hint(Strings.T("hint.theme")));
            var themeRow = new StackPanel { Orientation = Orientation.Horizontal };
            themeRow.Tag = "";   // full width: the pills do not pair into a two-column row
            for (int i = 0; i < ThemeKit.Presets.Length; i++)
            {
                string hex = ThemeKit.Presets[i].Hex;
                themeRow.Children.Add(Pill(Strings.T(ThemeKit.Presets[i].Key), delegate { ApplyTheme(hex, false); }, false));
            }
            box.Children.Add(themeRow);
            // Follow mode: recolours on every new cover, instead of colouring only the current song.
            box.Children.Add(Row(Strings.T("theme.follow"), Toggle(_cfg.ThemeFromCover, delegate(bool on)
            {
                _cfg.ThemeFromCover = on;
                if (on) _card.FollowCoverNow();
                _cfg.SaveDebounced();
                RebuildAll();
            })));

            box.Children.Add(Section(Strings.T("sec.bg")));
            FrameworkElement panelToggle = null;
            var panelRows = new List<FrameworkElement>();
            panelToggle = Row(Strings.T("lbl.clearBg"), Toggle(_cfg.ClearBg, delegate(bool v)
            {
                Border card = CardOf(panelToggle);
                _cfg.ClearBg = v;
                _card.SetClearBg(v);
                _cfg.SaveDebounced();
                List<FrameworkElement> units = new List<FrameworkElement>();
                for (int i = 0; i < panelRows.Count; i++) units.Add(UnitOf(panelRows[i], panelToggle));
                if (v)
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
                else
                {
                    double from = card != null ? card.ActualHeight : -1;
                    for (int i = 0; i < units.Count; i++) if (units[i] != null) units[i].Visibility = Visibility.Visible;
                    // Restore both layers. The initial collapse (page built while the card was
                    // transparent) hides the two-column unit *and* the rows inside it; a row left
                    // collapsed stays invisible even after its unit comes back, which read as
                    // "expanding the panel lost some settings" (2026-12-11).
                    for (int i = 0; i < panelRows.Count; i++) if (panelRows[i] != null) panelRows[i].Visibility = Visibility.Visible;
                    if (card != null) card.UpdateLayout();
                    AnimateCardGrow(card, from, 240);
                }
            }));
            box.Children.Add(panelToggle);

            // 背景边缘余量 resizes the panel instead of the content, so it belongs to this card
            // and collapses with it while the background is transparent.
            FrameworkElement marginRow = Row(Strings.T("lbl.bgMargin"), Stepper(_cfg.BgMargin, 0, 40, 2, "0", delegate(double v)
            { _card.SetBgMargin(v); _cfg.SaveDebounced(); }));
            box.Children.Add(marginRow); panelRows.Add(marginRow);
            FrameworkElement marginHint = Hint(Strings.T("look.bgMargin.hint"));
            box.Children.Add(marginHint); panelRows.Add(marginHint);

            // Optional hairline: at scale 0.75 the 1 px stroke is sub-pixel and its coverage
            // crawls while the card rotates, so the outline is a per-user choice. The width
            // is drawn by an overlay (CardWindow._outline) so it never insets the content.
            FrameworkElement borderWidthRow = Row(Strings.T("lbl.bgBorderWidth"), Stepper(_cfg.BgBorderWidth, 1, 4, 0.5, "0.0", delegate(double v)
            { _cfg.BgBorderWidth = v; _card.ApplyBackdropNow(); _cfg.SaveDebounced(); }));
            FrameworkElement borderRow = Row(Strings.T("lbl.bgBorder"), Toggle(_cfg.BgBorder, delegate(bool v)
            { _cfg.BgBorder = v; _card.ApplyBackdropNow(); _cfg.SaveDebounced(); DimRows(new FrameworkElement[] { borderWidthRow }, !v); }));
            box.Children.Add(borderRow); panelRows.Add(borderRow);
            box.Children.Add(borderWidthRow); panelRows.Add(borderWidthRow);

            // Hairline look. Dashed needs a Shape (Border cannot dash), gradient reads the panel's
            // angle, glow paints a second wider stroke behind the normal one.
            string[] borderStyles = new string[] { "solid", "dashed", "gradient", "glow" };
            int borderIdx = 0;
            for (int i = 0; i < borderStyles.Length; i++) if (_cfg.BgBorderStyle == borderStyles[i]) borderIdx = i;
            FrameworkElement borderStyleRow = Row(Strings.T("lbl.bgBorderStyle"), Segmented(
                new string[] { Strings.T("border.solid"), Strings.T("border.dashed"), Strings.T("border.gradient"), Strings.T("border.glow") },
                borderIdx, delegate(int i)
                {
                    _cfg.BgBorderStyle = borderStyles[i];
                    _card.ApplyBackdropNow();
                    _cfg.SaveDebounced();
                    RebuildAll();
                }));
            FrameworkElement borderColorRow = ColorRow(Strings.T("lbl.bgBorderColor"), _cfg.BgBorderColor, true, delegate(string v)
            { _cfg.BgBorderColor = v; _card.ApplyBackdropNow(); _cfg.SaveDebounced(); });
            FrameworkElement borderColor2Row = ColorRow(Strings.T("lbl.bgBorderColor2"), _cfg.BgBorderColor2, true, delegate(string v)
            { _cfg.BgBorderColor2 = v; _card.ApplyBackdropNow(); _cfg.SaveDebounced(); });
            box.Children.Add(borderStyleRow); panelRows.Add(borderStyleRow);
            box.Children.Add(borderColorRow); panelRows.Add(borderColorRow);
            if (_cfg.BgBorderStyle == "gradient") { box.Children.Add(borderColor2Row); panelRows.Add(borderColor2Row); }

            DimRows(new FrameworkElement[] { borderWidthRow, borderStyleRow, borderColorRow, borderColor2Row }, !_cfg.BgBorder);

            // Panel look: alpha, where the colour comes from, corner radius and how far the cover
            // tints it.
            var bgRows = new List<FrameworkElement>();
            bgRows.Add(Row(Strings.T("lbl.bgOpacity"), Stepper(_cfg.BgOpacity, 0.20, 1.0, 0.02, "0.00", delegate(double v)
            { _cfg.BgOpacity = v; _card.ApplyBackdropNow(); _cfg.SaveDebounced(); })));
            bgRows.Add(Row(Strings.T("lbl.bgSource"), Segmented(
                new string[] { Strings.T("opt.bgArt"), Strings.T("opt.bgSolid"), Strings.T("opt.bgGrad"), Strings.T("opt.bgFrost") },
                _cfg.BgSource == "solid" ? 1 : (_cfg.BgSource == "gradient" ? 2 : (_cfg.BgSource == "frost" ? 3 : 0)), delegate(int i)
                {
                    _cfg.BgSource = i == 1 ? "solid" : (i == 2 ? "gradient" : (i == 3 ? "frost" : "art"));
                    _card.ApplyBackdropNow();
                    _cfg.SaveDebounced();
                    RebuildAll();
                })));
            if ((_cfg.BgSource ?? "") == "frost")
            {
                bgRows.Add(Row(Strings.T("lbl.bgFrostBlur"), Stepper(_cfg.BgFrostBlur, 0, 40, 2, "0", delegate(double v)
                { _cfg.BgFrostBlur = v; _card.ApplyBackdropNow(); _cfg.SaveDebounced(); })));
                bgRows.Add(Row(Strings.T("lbl.bgFrostMix"), Stepper(_cfg.BgFrostMix, 0, 1, 0.05, "0.00", delegate(double v)
                { _cfg.BgFrostMix = v; _card.ApplyBackdropNow(); _cfg.SaveDebounced(); })));
            }
            bgRows.Add(Row(Strings.T("lbl.bgRadius"), Stepper(_cfg.BgRadius, 0, 40, 2, "0", delegate(double v)
            { _cfg.BgRadius = v; _card.ApplyBackdropNow(); _cfg.SaveDebounced(); })));
            bgRows.Add(Row(Strings.T("lbl.bgFollow"), Stepper(_cfg.BgFollow, 0, 1, 0.05, "0.00", delegate(double v)
            { _cfg.BgFollow = v; _card.ApplyBackdropNow(); _cfg.SaveDebounced(); })));
            bgRows.Add(ColorRow(Strings.T("lbl.bgColor"), _cfg.BgColor, true, delegate(string v)
            { _cfg.BgColor = v; _card.ApplyBackdropNow(); _cfg.SaveDebounced(); }));
            bgRows.Add(ColorRow(Strings.T("lbl.bgGradColor"), _cfg.BgGradColor, true, delegate(string v)
            { _cfg.BgGradColor = v; _card.ApplyBackdropNow(); _cfg.SaveDebounced(); }));
            bgRows.Add(Row(Strings.T("lbl.bgGradAngle"), Stepper(_cfg.BgGradAngle, 0, 360, 15, "0", delegate(double v)
            { _cfg.BgGradAngle = v; _card.ApplyBackdropNow(); _cfg.SaveDebounced(); })));
            foreach (FrameworkElement r in bgRows) { box.Children.Add(r); panelRows.Add(r); }
            FrameworkElement bgHint = Hint(Strings.T("look.bg.hint"));
            box.Children.Add(bgHint); panelRows.Add(bgHint);

            if (_cfg.ClearBg)
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    // TwoColumn() reparents rows after this builder returns; collapse the whole
                    // two-column unit, not just the row, or an empty grid keeps the gap.
                    for (int i = 0; i < panelRows.Count; i++)
                    {
                        FrameworkElement u = UnitOf(panelRows[i], panelToggle);
                        if (u != null) u.Visibility = Visibility.Collapsed;
                        if (panelRows[i] != null) panelRows[i].Visibility = Visibility.Collapsed;
                    }
                }));
        }
    }
}
