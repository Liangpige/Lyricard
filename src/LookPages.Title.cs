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

        void TitleStop(StackPanel box)
        {
            box.Children.Add(Section(Strings.T("rail.title")));
            box.Children.Add(Row(Strings.T("lbl.titleSize"), Stepper(_cfg.TitleScale, 0.6, 1.6, 0.05, "0.00", delegate(double v)
            { _cfg.TitleScale = v; _card.ApplyLook(); _cfg.SaveDebounced(); })));
            box.Children.Add(WeightRow(Strings.T("lbl.titleWeight"), _cfg.TitleWeight, delegate(int w)
            { _cfg.TitleWeight = w; _card.ApplyLook(); _cfg.SaveDebounced(); }));
            box.Children.Add(FontRow(Strings.T("lbl.titleFont"), _cfg.TitleFont, delegate(string v) { _cfg.TitleFont = v; }));

            // Alignment lives on the module (layout.ini), not on the appearance settings: the box is
            // the text box, so "left/centre/right" is how the text sits inside it.
            box.Children.Add(Row(Strings.T("lbl.alignTitle"), Segmented(new string[] { Strings.T("align.left"), Strings.T("align.center"), Strings.T("align.right") },
                AlignIndex(ModuleKind.Title), delegate(int idx) { SetModuleAlign(ModuleKind.Title, idx); })));
            FrameworkElement titleColorRow = ColorRow(Strings.T("lbl.titleColor"), _cfg.TitleColor, delegate(string v)
            { _cfg.TitleColor = v; _card.ApplyLook(); _cfg.SaveDebounced(); });
            box.Children.Add(titleColorRow);
            GradientBlock(box, _cfg.TitleGradient, delegate(bool v) { _cfg.TitleGradient = v; },
                _cfg.TitleGradientColor, delegate(string v) { _cfg.TitleGradientColor = v; },
                _cfg.TitleGradientAngle, delegate(double v) { _cfg.TitleGradientAngle = v; });
            // Same line or two lines: the switch rewrites the template, so it belongs with the
            // title row rather than with the instant colours.
            box.Children.Add(Row(Strings.T("lbl.sameLine"), Toggle(SameLine(), delegate(bool on)
            {
                CardConfig m = _card.Model;
                if (m == null) return;
                m.TitleArtistInline = on;
                bool saved = m.Save(CardConfig.DefaultPath);
                LyricsService.Log("toggle inline=" + (on ? "1" : "0") + " saved=" + (saved ? "1" : "0"));
                _card.ReloadModel();
                _card.RefreshArtistLine();
                // Same reason as the alignment row: the draft predates this template edit.
                SyncBoardDraft();
                RebuildAll();
            })));
            FrameworkElement[] titleAdapt = AdaptPairRows(Strings.T("lbl.adaptLight"), _cfg.TitleLight, delegate(string v) { _cfg.TitleLight = v; },
                Strings.T("lbl.adaptDark"), _cfg.TitleDark, delegate(string v) { _cfg.TitleDark = v; });
            AdaptSection(box, _cfg.AdaptTitle, delegate(bool on) { _cfg.AdaptTitle = on; }, titleAdapt, titleColorRow);
        }


        /// <summary>艺人: size, alignment and colour (its length cap is a template size).</summary>
        void ArtistStop(StackPanel box)
        {
            box.Children.Add(Section(Strings.T("rail.artist")));
            box.Children.Add(Row(Strings.T("lbl.artistSize"), Stepper(_cfg.ArtistScale, 0.6, 1.6, 0.05, "0.00", delegate(double v)
            { _cfg.ArtistScale = v; _card.ApplyLook(); _cfg.SaveDebounced(); })));
            box.Children.Add(WeightRow(Strings.T("lbl.artistWeight"), _cfg.ArtistWeight, delegate(int w)
            { _cfg.ArtistWeight = w; _card.ApplyLook(); _cfg.SaveDebounced(); }));
            box.Children.Add(FontRow(Strings.T("lbl.artistFont"), _cfg.ArtistFont, delegate(string v) { _cfg.ArtistFont = v; }));
            box.Children.Add(Row(Strings.T("lbl.alignArtist"), Segmented(new string[] { Strings.T("align.left"), Strings.T("align.center"), Strings.T("align.right") },
                AlignIndex(ModuleKind.Artist), delegate(int idx) { SetModuleAlign(ModuleKind.Artist, idx); })));
            // the artist length cap now lives on the module itself (MaxChars in layout.ini)
            FrameworkElement artistColorRow = ColorRow(Strings.T("lbl.artistColor"), _cfg.ArtistColor, delegate(string v)
            { _cfg.ArtistColor = v; _card.ApplyLook(); _cfg.SaveDebounced(); });
            box.Children.Add(artistColorRow);
            GradientBlock(box, _cfg.ArtistGradient, delegate(bool v) { _cfg.ArtistGradient = v; },
                _cfg.ArtistGradientColor, delegate(string v) { _cfg.ArtistGradientColor = v; },
                _cfg.ArtistGradientAngle, delegate(double v) { _cfg.ArtistGradientAngle = v; });
            FrameworkElement[] artistAdapt = AdaptPairRows(Strings.T("lbl.adaptLight"), _cfg.ArtistLight, delegate(string v) { _cfg.ArtistLight = v; },
                Strings.T("lbl.adaptDark"), _cfg.ArtistDark, delegate(string v) { _cfg.ArtistDark = v; });
            AdaptSection(box, _cfg.AdaptArtist, delegate(bool on) { _cfg.AdaptArtist = on; }, artistAdapt, artistColorRow);
        }
    }
}
