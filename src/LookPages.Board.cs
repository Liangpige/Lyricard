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

        /// <summary>画板: the draft board, its four buttons, and every size the template owns.</summary>
        void BoardStop(StackPanel box)
        {
            // ---- board: a sketch pad, never a live mirror --------------------
            // Everything dragged here goes into a private draft; the card itself does not
            // move until the user presses Apply, which is what keeps this silky.
            var board = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(12, 255, 255, 255)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(16, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(14, 16, 14, 16),
                Margin = new Thickness(0, 2, 0, 14)
            };
            // 1:1 with the card, so the panel scrolls instead of silently rescaling the drawing
            var boardScroll = new ScrollViewer
            {
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Content = _preview,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center
            };
            var boardHost = new Grid { MinHeight = 150 };
            boardHost.Children.Add(boardScroll);
            board.Child = boardHost;
            box.Children.Add(board);

            var boardBar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 16) };
            boardBar.Children.Add(Pill(Strings.T("board.apply"), delegate { _preview.RaiseApply(); }, true));
            boardBar.Children.Add(Pill(Strings.T("board.cancel"), delegate { _preview.RaiseCancel(); }, false));
            boardBar.Children.Add(Pill(Strings.T("board.addModule"), delegate { _preview.ShowAddMenu(); }, false));
            boardBar.Children.Add(Pill(Strings.T("board.refresh"), delegate { _preview.RefreshFromCard(); }, false));
            box.Children.Add(boardBar);

            // 画板下的一句话说明：拖是改位置，尺寸在下面那些选项里改。
            var dragHint = Hint(Strings.T("board.dragHint"));
            dragHint.Margin = new Thickness(0, -6, 0, 12);
            box.Children.Add(dragHint);

            // Length caps: the character cap *is* the width while the box is on auto, so these
            // three steer the frames you just saw above.
            // 封面形状 came here from the 封面 page. It is not a template size (it lives in
            // config.ini and applies at once), but the board is the place where you actually see
            // the disc turn into a square sleeve, so the switch belongs next to the sketch.
            box.Children.Add(Section(Strings.T("lbl.artshape")));
            box.Children.Add(Segmented(
                new string[] { Strings.T("artshape.circle"), Strings.T("artshape.square") },
                string.Equals(_cfg.ArtShape, "square", StringComparison.OrdinalIgnoreCase) ? 1 : 0,
                delegate(int i) { _card.SetArtShape(i == 1 ? "square" : "circle"); RebuildAll(); }));

            box.Children.Add(Section(Strings.T("page.look.size")));
            var capStack = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
            capStack.Children.Add(Row(Strings.T("cap.title"), Stepper(CapOf(ModuleKind.Title), 0, 80, 2, "0",
                delegate(double v) { SetCap(ModuleKind.Title, (int)Math.Round(v)); })));
            capStack.Children.Add(Row(Strings.T("cap.artist"), Stepper(CapOf(ModuleKind.Artist), 0, 60, 2, "0",
                delegate(double v) { SetCap(ModuleKind.Artist, (int)Math.Round(v)); })));
            capStack.Children.Add(Row(Strings.T("cap.lyrics"), Stepper(CapOf(ModuleKind.Lyrics), 0, 80, 2, "0",
                delegate(double v) { SetCap(ModuleKind.Lyrics, (int)Math.Round(v)); })));
            capStack.Children.Add(Row(Strings.T("lbl.coverSize"), Stepper(_cfg.ArtSize, 56, 160, 4, "0", delegate(double v)
            {
                _cfg.ArtSize = v;
                // one size for both views: write it into the Cover module, so the board's circle
                // grows with the disc instead of staying at the old radius
                CardConfig m2 = _card.Model;
                ModuleConfig cov = m2 == null ? null : m2.Find(ModuleKind.Cover);
                if (m2 != null)
                {
                    if (cov != null) { cov.W = v; cov.H = v; }
                    _card.InvalidateModel();
                    // the cover size is the template's Cover module: persist it, do not just repaint
                    bool okSize = _card.SaveModel();
                    LyricsService.Log("artsize=" + v.ToString("0") + " saved=" + (okSize ? 1 : 0));
                }
                _card.ApplyLook();
                _cfg.SaveDebounced();
                // patch the draft instead of re-copying the model, so a drag the user has not
                // applied yet survives the stepper; only fall back when there is no module
                if (cov != null) _preview.ResizeModule(ModuleKind.Cover, cov.X, cov.Y, cov.W, cov.H);
                else _preview.RefreshFromCard();
            })));
            // Same story as the cover: these steer the Progress and MusicBars modules, so they
            // sit with the draft controls instead of pretending to be instant repaints.
            capStack.Children.Add(Row(Strings.T("lbl.barLength"), Stepper(_cfg.BarScale, 0.5, 3.0, 0.05, "0%", delegate(double v)
            {
                double oldScale = _cfg.BarScale <= 0 ? 1.0 : _cfg.BarScale;
                _cfg.BarScale = v;
                // The bar's length is the Progress module's width. Scale the width that is already
                // there instead of recomputing from a constant, so a width dragged in the board is
                // kept: newW = oldW * (new / old).
                // The bar's length is the Progress module's width. Scale the width that is already
                // there instead of recomputing from a constant, so a width dragged in the board is
                // kept: newW = oldW * (new / old). "already there" means the draft the user sees,
                // so a drag that has not been applied yet still counts as the base.
                CardConfig m2 = _card.Model;
                ModuleConfig pr = m2 == null ? null : m2.Find(ModuleKind.Progress);
                if (m2 != null)
                {
                    if (pr != null)
                    {
                        CardConfig draft = _preview == null ? null : _preview.DraftSnapshot();
                        ModuleConfig dp = draft == null ? null : draft.Find(ModuleKind.Progress);
                        double curW = (dp != null && dp.W > 0) ? dp.W : pr.W;
                        double baseW = curW > 0 ? curW / oldScale : 320.0;
                        pr.W = Math.Max(40.0, Math.Round(baseW * v));
                    }
                    _card.InvalidateModel();
                    // the width lives in the template, so write it there and let the board follow
                    _card.SaveModel();
                }
                _card.ApplyLook();
                _cfg.SaveDebounced();
                if (pr != null) _preview.ResizeModule(ModuleKind.Progress, pr.X, pr.Y, pr.W, pr.H);
                else _preview.RefreshFromCard();
            })));
            // The transport row is a template size as well: its height is the button hit box, so
            // the 暂停/播放 box in the board above grows with it (width follows so the three
            // buttons still fit inside).
            capStack.Children.Add(Row(Strings.T("lbl.btnSize"), Stepper(ControlsSizeOf(), 18, 60, 2, "0",
                delegate(double v) { ControlsModule(v); })));
            box.Children.Add(TwoColumn(capStack));

            // The spectrum's length and height are template sizes too (they write straight into
            // the MusicBars module); the rest of the spectrum is pure look and lives on 频谱.
            box.Children.Add(Row(Strings.T("lbl.barsLength"), Stepper(_cfg.BarsLength, 40, 420, 10, "0", delegate(double v)
            {
                _cfg.BarsLength = v;
                BarsModule(v, -1);
                _cfg.SaveDebounced();
            })));
            box.Children.Add(Row(Strings.T("lbl.barsHeight"), Stepper(_cfg.BarsMaxHeight, 8, 90, 2, "0", delegate(double v)
            {
                _cfg.BarsMaxHeight = v;
                BarsModule(-1, v);
                _cfg.SaveDebounced();
            })));

            // The board edits a draft template: nothing above this line touches the card until
            // 应用. Everything else in this tab is a live setting that repaints as you drag it.
            box.Children.Add(Rule());
            var applyNote = Label(Strings.T("board.applyNote"),
                                  11.5, TextDim, FontWeights.Normal);
            applyNote.TextWrapping = TextWrapping.Wrap;
            applyNote.Margin = new Thickness(0, 0, 0, 4);
            box.Children.Add(applyNote);
            box.Children.Add(Rule());
        }
    }
}
