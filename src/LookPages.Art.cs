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

        /// <summary>封面: shape, spin, and the whole grading chain (size is a template size).</summary>
        void ArtStop(StackPanel box)
        {
            box.Children.Add(Section(Strings.T("rail.art")));
            // 封面形状 moved to the board (the place where you watch the disc turn into a sleeve).
            box.Children.Add(Row(Strings.T("lbl.spin"), Toggle(_cfg.ArtSpin, delegate(bool v)
            { _card.SetArtSpin(v); _cfg.SaveDebounced(); })));
            box.Children.Add(Row(Strings.T("lbl.artBlur"), Stepper(_cfg.ArtBlur, 0, 40, 2, "0", delegate(double v)
            { _cfg.ArtBlur = v; _card.RefreshArt(); _cfg.SaveDebounced(); })));
            if (_cfg.ArtTint)
                box.Children.Add(Label(Strings.T("artSat.off"), 11.5, TextDim, FontWeights.Normal));
            else
                box.Children.Add(Row(Strings.T("lbl.artSat"), Stepper(_cfg.ArtSat, 0, 1, 0.05, "0.00", delegate(double v)
                { _cfg.ArtSat = v; _card.RefreshArt(); _cfg.SaveDebounced(); })));
            box.Children.Add(Row(Strings.T("lbl.artHiCut"), Stepper(_cfg.ArtHiCut, 0, 0.6, 0.02, "0.00", delegate(double v)
            { _cfg.ArtHiCut = v; _card.RefreshArt(); _cfg.SaveDebounced(); })));
            // Duotone sits right above the grading sliders: it decides the hue, they shape the tone.
            box.Children.Add(Row(Strings.T("lbl.artTint"), Toggle(_cfg.ArtTint, delegate(bool v)
            { _card.SetArtTint(v); RebuildAll(); })));
            box.Children.Add(Row(Strings.T("lbl.artTintPreset"), Segmented(
                new string[] { Strings.T("tint.warm"), Strings.T("tint.cool"), Strings.T("tint.violet") },
                TintPresetIndex(),
                delegate(int i)
                {
                    if (i == 0) { _cfg.ArtTintDark = "#3A0A0A"; _cfg.ArtTintLight = "#FFB4B4"; }
                    else if (i == 1) { _cfg.ArtTintDark = "#061826"; _cfg.ArtTintLight = "#A9D6FF"; }
                    else { _cfg.ArtTintDark = "#1A0A2E"; _cfg.ArtTintLight = "#D9B8FF"; }
                    _cfg.ArtTint = true;
                    _card.SetArtTint(true);
                    _cfg.SaveDebounced();
                    RebuildAll();
                })));
            box.Children.Add(Row(Strings.T("lbl.artTintMix"), Stepper(_cfg.ArtTintMix, 0, 1, 0.05, "0.00", delegate(double v)
            { _cfg.ArtTintMix = v; _cfg.SaveDebounced(); _card.RefreshArt(); })));
            box.Children.Add(Row(Strings.T("lbl.artBright"), Stepper(_cfg.ArtBrightness, 0.5, 1.6, 0.02, "0.00", delegate(double v)
            { _cfg.ArtBrightness = v; _card.RefreshArt(); _cfg.SaveDebounced(); })));
            box.Children.Add(Row(Strings.T("lbl.artContrast"), Stepper(_cfg.ArtContrast, 0.5, 1.8, 0.02, "0.00", delegate(double v)
            { _cfg.ArtContrast = v; _card.RefreshArt(); _cfg.SaveDebounced(); })));
            box.Children.Add(Row(Strings.T("lbl.artWarmth"), Stepper(_cfg.ArtWarmth, -1, 1, 0.05, "0.00", delegate(double v)
            { _cfg.ArtWarmth = v; _card.RefreshArt(); _cfg.SaveDebounced(); })));
            box.Children.Add(Row(Strings.T("lbl.artHue"), Stepper(_cfg.ArtHue, -180, 180, 5, "0", delegate(double v)
            { _cfg.ArtHue = v; _card.RefreshArt(); _cfg.SaveDebounced(); })));
            box.Children.Add(Row(Strings.T("lbl.artVignette"), Stepper(_cfg.ArtVignette, 0, 0.8, 0.02, "0.00", delegate(double v)
            { _cfg.ArtVignette = v; _card.RefreshArt(); _cfg.SaveDebounced(); })));

            // ---- cover radial spectrum (a look feature of the cover, not a layout module) ----
            box.Children.Add(Section(Strings.T("page.look.radial")));
            var radialRows = new List<FrameworkElement>();
            FrameworkElement radialToggleRow = null;
            radialToggleRow = Row(Strings.T("lbl.radialOn"), Toggle(_cfg.RadialOn, delegate(bool v)
            {
                Border card = CardOf(radialToggleRow);
                _cfg.RadialOn = v; _card.ApplyLook(); _cfg.SaveDebounced();
                List<FrameworkElement> units = new List<FrameworkElement>();
                for (int i = 0; i < radialRows.Count; i++) units.Add(UnitOf(radialRows[i], radialToggleRow));
                if (v)
                {
                    double from = card != null ? card.ActualHeight : -1;
                    for (int i = 0; i < units.Count; i++) if (units[i] != null) units[i].Visibility = Visibility.Visible;
                    // Same two-layer restore as the other collapsible cards: unit plus rows.
                    for (int i = 0; i < radialRows.Count; i++) if (radialRows[i] != null) radialRows[i].Visibility = Visibility.Visible;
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
            box.Children.Add(radialToggleRow);
            // Hide the artwork itself (the ring/spectrum stays). Kept outside radialRows so
            // it is still reachable while the spectrum master switch is off.
            FrameworkElement hideCoverRow = Row(Strings.T("lbl.hideCover"), Toggle(_cfg.HideCover, delegate(bool v)
            {
                _cfg.HideCover = v; _card.ApplyLook(); _cfg.SaveDebounced();
            }));
            hideCoverRow.Tag = null;   // full-width row: never joins a two-column pair
            box.Children.Add(hideCoverRow);
            int radialStart = box.Children.Count;
            {
            box.Children.Add(Row(Strings.T("lbl.radialPlace"), Segmented(new string[] { Strings.T("radial.outside"), Strings.T("radial.inside") },
                _cfg.RadialInside ? 1 : 0, delegate(int idx)
                { _cfg.RadialInside = idx == 1; _card.ApplyLook(); _cfg.SaveDebounced(); })));
            box.Children.Add(Row(Strings.T("lbl.radialReverse"), Toggle(_cfg.RadialReverse, delegate(bool v)
            { _cfg.RadialReverse = v; _card.ApplyLook(); _cfg.SaveDebounced(); })));
            bool square = !_card.IsRoundArt;
            if (!square)
            {
                int bandIdx = _cfg.RadialBandsMode == "bands64" ? 0 : (_cfg.RadialBandsMode == "center" ? 2 : 1);
                box.Children.Add(Row(Strings.T("lbl.radialBands"), Segmented(new string[] { Strings.T("radial.b64"), Strings.T("radial.mirror"), Strings.T("radial.center") },
                    bandIdx, delegate(int idx)
                    { _cfg.RadialBandsMode = idx == 0 ? "bands64" : (idx == 2 ? "center" : "mirror"); _card.ApplyLook(); _cfg.SaveDebounced(); })));
            }
            else
            {
                int edgeIdx = _cfg.RadialEdgeStyle == "bottom" ? 1 : (_cfg.RadialEdgeStyle == "topbottom" ? 2 : (_cfg.RadialEdgeStyle == "left" ? 3 : (_cfg.RadialEdgeStyle == "right" ? 4 : (_cfg.RadialEdgeStyle == "leftright" ? 5 : 0))));
                FrameworkElement edgeRow = Row(Strings.T("lbl.radialEdge"), Segmented(new string[] { Strings.T("radial.edge.top"), Strings.T("radial.edge.bottom"), Strings.T("radial.edge.topbottom"), Strings.T("radial.edge.left"), Strings.T("radial.edge.right"), Strings.T("radial.edge.leftright") },
                    edgeIdx, delegate(int idx)
                    {
                        _cfg.RadialEdgeStyle = idx == 1 ? "bottom" : (idx == 2 ? "topbottom" : (idx == 3 ? "left" : (idx == 4 ? "right" : (idx == 5 ? "leftright" : "top"))));
                        _card.ApplyLook(); _cfg.SaveDebounced(); RebuildAll();
                    }));
                edgeRow.Tag = null;
                box.Children.Add(edgeRow);
                if (_cfg.RadialEdgeStyle == "topbottom" || _cfg.RadialEdgeStyle == "leftright")
                {
                    int symIdx = _cfg.RadialDualSymmetry == "center" ? 1 : 0;
                    box.Children.Add(Row(Strings.T("lbl.radialDual"), Segmented(new string[] { Strings.T("radial.dual.mirror"), Strings.T("radial.dual.center") },
                        symIdx, delegate(int idx)
                        { _cfg.RadialDualSymmetry = idx == 1 ? "center" : "mirror"; _card.ApplyLook(); _cfg.SaveDebounced(); })));
                }
            }
            FrameworkElement followRow = Row(Strings.T("lbl.radialFollow"), Toggle(_cfg.RadialFollowSpin, delegate(bool v)
            { _cfg.RadialFollowSpin = v; _card.ApplyLook(); _cfg.SaveDebounced(); }));
            if (!square) box.Children.Add(followRow);
            box.Children.Add(Row(Strings.T("lbl.radialLength"), Stepper(_cfg.RadialLength, 0, 80, 2, "0", delegate(double v)
            { _cfg.RadialLength = v; _card.ApplyLook(); _cfg.SaveDebounced(); })));
            box.Children.Add(Row(Strings.T("lbl.minHeight"), Stepper(_cfg.RadialMinLength, 0, 10, 0.5, "0.0", delegate(double v)
            { _cfg.RadialMinLength = v; _card.ApplyLook(); _cfg.SaveDebounced(); })));
            box.Children.Add(Row(Strings.T("lbl.radialThick"), Stepper(_cfg.RadialThickness, 0.5, 6, 0.5, "0.0", delegate(double v)
            { _cfg.RadialThickness = v; _card.ApplyLook(); _cfg.SaveDebounced(); })));
            box.Children.Add(Row(Strings.T("lbl.radialGap"), Stepper(_cfg.RadialGap, 0, 40, 2, "0", delegate(double v)
            { _cfg.RadialGap = v; _card.ApplyLook(); _cfg.SaveDebounced(); })));
            box.Children.Add(Row(Strings.T("lbl.radialGain"), Stepper(_cfg.RadialGain, 0.2, 3, 0.05, "0.00", delegate(double v)
            { _cfg.RadialGain = v; _card.ApplyLook(); _cfg.SaveDebounced(); })));
            FrameworkElement radialColorRow = ColorRow(Strings.T("lbl.radialColor"), _cfg.RadialColor, true, delegate(string v)
            { _cfg.RadialColor = v; _card.ApplyLook(); _cfg.SaveDebounced(); });
            box.Children.Add(radialColorRow);
            FrameworkElement radialLightRow = ColorRow(Strings.T("lbl.toneLight"), _cfg.RadialLight, true, delegate(string v) { _cfg.RadialLight = v; _card.ApplyLook(); _cfg.SaveDebounced(); });
            FrameworkElement radialDarkRow = ColorRow(Strings.T("lbl.toneDark"), _cfg.RadialDark, true, delegate(string v) { _cfg.RadialDark = v; _card.ApplyLook(); _cfg.SaveDebounced(); });
            ToneRow(box, _cfg.RadialAdaptMode, delegate(string m) { _cfg.RadialAdaptMode = m; },
                new FrameworkElement[] { radialLightRow, radialDarkRow }, radialColorRow);
            box.Children.Add(Hint(Strings.T(square ? "radial.squareHint" : "radial.hint")));
            }
            for (int ri = radialStart; ri < box.Children.Count; ri++) radialRows.Add((FrameworkElement)box.Children[ri]);
            if (!_cfg.RadialOn)
            {
                List<FrameworkElement> hidden = new List<FrameworkElement>();
                for (int ri = 0; ri < radialRows.Count; ri++) hidden.Add(radialRows[ri]);
                UiMotion.Defer(20, delegate
                {
                    for (int ri = 0; ri < hidden.Count; ri++)
                    {
                        FrameworkElement u = UnitOf(hidden[ri], radialToggleRow);
                        if (u != null) u.Visibility = Visibility.Collapsed;
                    }
                });
            }
            // the cover glow was removed: the halo bled over the title and lyrics
        }
    }
}
