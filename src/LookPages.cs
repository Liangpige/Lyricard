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
        /// <summary>The appearance tab's stops, in the order the user listed them.</summary>
        static readonly string[] RailOrder =
        {
            "rail.board", "rail.card", "rail.title", "rail.artist", "rail.lyrics",
            "sec.bar", "rail.buttons", "sec.spectrum", "rail.art", "rail.preset"
        };

        /// <summary>The settings tab's stops: how the app behaves, then the optional extras.</summary>
        static readonly string[] SettingsRailOrder =
        {
            "sec.general", "sec.compat"
        };

        /// <summary>Stops of the tab on screen, and the stop it currently shows.</summary>
        string[] RailStops { get { return _page == "look" ? RailOrder : SettingsRailOrder; } }
        string RailStop { get { return _page == "look" ? _lookPage : _settingsPage; } }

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

        /// <summary>卡片: the whole-widget look -- scale and opacity -- plus the panel card.
        /// 透明背景 is that card's master switch: while it is on there is no panel to paint, so
        /// every other panel row collapses and leaves just the switch visible.</summary>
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

            // ---- 面板: master switch first, the rest of the card paints the panel ----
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
            DimRows(new FrameworkElement[] { borderWidthRow }, !_cfg.BgBorder);

            // Panel look: alpha, where the colour comes from, corner radius and how far the cover
            // tints it.
            var bgRows = new List<FrameworkElement>();
            bgRows.Add(Row(Strings.T("lbl.bgOpacity"), Stepper(_cfg.BgOpacity, 0.20, 1.0, 0.02, "0.00", delegate(double v)
            { _cfg.BgOpacity = v; _card.ApplyBackdropNow(); _cfg.SaveDebounced(); })));
            bgRows.Add(Row(Strings.T("lbl.bgSource"), Segmented(
                new string[] { Strings.T("opt.bgArt"), Strings.T("opt.bgSolid"), Strings.T("opt.bgGrad") },
                _cfg.BgSource == "solid" ? 1 : (_cfg.BgSource == "gradient" ? 2 : 0), delegate(int i)
                {
                    _cfg.BgSource = i == 1 ? "solid" : (i == 2 ? "gradient" : "art");
                    _card.ApplyBackdropNow();
                    _cfg.SaveDebounced();
                    RebuildAll();
                })));
            bgRows.Add(Row(Strings.T("lbl.bgRadius"), Stepper(_cfg.BgRadius, 0, 40, 2, "0", delegate(double v)
            { _cfg.BgRadius = v; _card.ApplyBackdropNow(); _cfg.SaveDebounced(); })));
            bgRows.Add(Row(Strings.T("lbl.bgFollow"), Stepper(_cfg.BgFollow, 0, 1, 0.05, "0.00", delegate(double v)
            { _cfg.BgFollow = v; _card.ApplyBackdropNow(); _cfg.SaveDebounced(); })));
            bgRows.Add(ColorRow(Strings.T("lbl.bgColor"), _cfg.BgColor, delegate(string v)
            { _cfg.BgColor = v; _card.ApplyBackdropNow(); _cfg.SaveDebounced(); }));
            bgRows.Add(ColorRow(Strings.T("lbl.bgGradColor"), _cfg.BgGradColor, delegate(string v)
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

        static readonly int[] WeightSteps = { 300, 400, 500, 600, 700 };

        /// <summary>Five step ladder shared by the title, artist and lyric pages.</summary>
        int WeightIndex(int w)
        {
            for (int i = 0; i < WeightSteps.Length; i++) if (WeightSteps[i] == w) return i;
            return 1;
        }

        /// <summary>Five options need the whole card width, so the row opts out of two-column pairing.</summary>
        UIElement WeightRow(string label, int current, Action<int> pick)
        {
            FrameworkElement row = Row(label, WeightSegmented(current, pick));
            row.Tag = null;
            return row;
        }

        /// <summary>A compact font chooser: the pill shows the current face and opens the system
        /// font library. The row itself is full width so a long Chinese family name never squeezes
        /// the alignment pills beside it.</summary>
        UIElement FontRow(string label, string current, Action<string> set)
        {
            Border b = Pill(FontLibraryWindow.DisplayName(current), delegate
            {
                FontLibraryWindow.Open(current, delegate(string fam)
                {
                    set(fam ?? "");
                    _card.ApplyLook();
                    _cfg.SaveDebounced();
                    RebuildAll();
                });
            }, false);
            b.MinWidth = 150;
            FrameworkElement row = Row(label, b);
            row.Tag = null;
            return row;
        }

        UIElement WeightSegmented(int current, Action<int> pick)
        {
            return Segmented(new string[]
            {
                Strings.T("weight.light"), Strings.T("weight.regular"), Strings.T("weight.medium"),
                Strings.T("weight.semibold"), Strings.T("weight.bold")
            }, WeightIndex(current), delegate(int idx) { pick(WeightSteps[idx]); });
        }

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
                RebuildAll();
            })));
            FrameworkElement[] titleAdapt = AdaptPairRows(Strings.T("lbl.adaptLight"), _cfg.TitleLight, delegate(string v) { _cfg.TitleLight = v; },
                Strings.T("lbl.adaptDark"), _cfg.TitleDark, delegate(string v) { _cfg.TitleDark = v; });
            AdaptSection(box, _cfg.AdaptTitle, delegate(bool on) { _cfg.AdaptTitle = on; }, titleAdapt, titleColorRow);
        }

        // ---- colours that follow the backdrop ---------------------------------------------
        // Six pages share one block: a switch plus the light/dark pairs for that module. The
        // hand-picked colour of the page stays untouched and comes back the moment the switch is
        // turned off, so the two ways of colouring a module can be compared without losing either.
        /// <summary>Gradient switch plus its end colour and angle. The start colour is always the
        /// module colour above, so it keeps following the adaptive palette when that is on.</summary>
        void GradientBlock(StackPanel box, bool on, Action<bool> setOn, string color, Action<string> setColor,
                           double angle, Action<double> setAngle)
        {
            box.Children.Add(Row(Strings.T("lbl.gradient"), Toggle(on, delegate(bool v)
            {
                if (v && string.IsNullOrEmpty(color)) setColor("#FF8FB3FF");
                setOn(v);
                _card.ApplyLook();
                _cfg.SaveDebounced();
                RebuildAll();
            })));
            if (!on) return;
            box.Children.Add(ColorRow(Strings.T("lbl.gradientEnd"), color, delegate(string v)
            { setColor(v); _card.ApplyLook(); _cfg.SaveDebounced(); }));
            box.Children.Add(Row(Strings.T("lbl.gradientAngle"), Stepper(angle, 0, 360, 15, "0",
                delegate(double v) { setAngle(v); _card.ApplyLook(); _cfg.SaveDebounced(); })));
            box.Children.Add(Hint(Strings.T("gradient.hint")));
        }

        void AdaptSection(StackPanel box, bool follow, Action<bool> setFollow, FrameworkElement[] adaptive, params FrameworkElement[] dependents)
        {
            box.Children.Add(Section(Strings.T("lbl.adapt")));
            DimRows(dependents, follow);   // the hand-picked rows are inert while the switch is on
            DimRows(adaptive, !follow);    // the adaptive colours are inert while the switch is off
            FrameworkElement row = Row(Strings.T("lbl.adaptFollow"), Toggle(follow, delegate(bool on)
            {
                setFollow(on);
                DimRows(dependents, on);
                DimRows(adaptive, !on);
                Backdrop.Reset();          // decide again from scratch (the old verdict may be stale)
                _cfg.SaveDebounced();
                _card.ApplyLook();
                if (_preview != null) _preview.RefreshMetrics();
            }));
            row.Tag = null;                // a lone switch: full width, so the colours pair on the next line
            box.Children.Add(row);
            for (int i = 0; adaptive != null && i < adaptive.Length; i++) box.Children.Add(adaptive[i]);
        }

        /// <summary>
        /// Grey out the colours the backdrop switch has taken over: they are still stored (turning the
        /// switch off brings them back), but editing them would look like it did something.
        /// </summary>
        static Border CardOf(DependencyObject node)
        {
            while (node != null)
            {
                Border b = node as Border;
                if (b != null && b.Child is StackPanel) return b;
                node = VisualTreeHelper.GetParent(node);
            }
            return null;
        }

        static FrameworkElement UnitOf(FrameworkElement row, FrameworkElement keep)
        {
            if (row == null) return null;
            DependencyObject p = VisualTreeHelper.GetParent(row);
            Grid g = p as Grid;
            if (g != null && g.ColumnDefinitions.Count == 2 && (keep == null || !g.Children.Contains(keep))) return g;
            return row;
        }

        void AnimateCardShrink(Border card, List<FrameworkElement> rows, int ms, Action done)
        {
            if (card == null || rows == null) { if (done != null) done(); return; }
            double from = card.ActualHeight;
            for (int i = 0; i < rows.Count; i++) if (rows[i] != null) rows[i].Visibility = Visibility.Collapsed;
            card.UpdateLayout();
            double to = card.ActualHeight;
            for (int i = 0; i < rows.Count; i++) if (rows[i] != null) rows[i].Visibility = Visibility.Visible;
            card.UpdateLayout();
            if (from <= 0 || to <= 0 || to >= from) { if (done != null) done(); return; }
            card.ClipToBounds = true;
            var a = new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(ms));
            a.EasingFunction = UiMotion.InOut;
            a.Completed += delegate { if (done != null) done(); };
            card.BeginAnimation(FrameworkElement.HeightProperty, a);
        }

        static void AnimateCardGrow(Border card, double from, int ms)
        {
            if (card == null || from <= 0) return;
            double to = card.ActualHeight;
            if (to <= from) return;
            card.ClipToBounds = true;
            card.Height = from;
            var a = new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(ms));
            a.EasingFunction = UiMotion.Out;
            FrameworkElement target = card;
            a.Completed += delegate
            {
                target.BeginAnimation(FrameworkElement.HeightProperty, null);
                target.Height = double.NaN;
                target.ClipToBounds = false;
            };
            card.BeginAnimation(FrameworkElement.HeightProperty, a);
        }

        static void DimRows(FrameworkElement[] rows, bool dim)
        {
            if (rows == null) return;
            for (int i = 0; i < rows.Length; i++)
            {
                FrameworkElement fe = rows[i];
                if (fe == null) continue;
                UiMotion.Opacity(fe, dim ? 0.38 : 1.0, 160);
                fe.IsHitTestVisible = !dim;
            }
        }


        FrameworkElement[] AdaptPairRows(string lightLabel, string light, Action<string> setLight, string darkLabel, string dark, Action<string> setDark)
        {
            return new FrameworkElement[]
            {
                ColorRow(lightLabel, light, delegate(string v) { setLight(v); _cfg.SaveDebounced(); _card.ApplyLook(); }),
                ColorRow(darkLabel, dark, delegate(string v) { setDark(v); _cfg.SaveDebounced(); _card.ApplyLook(); })
            };
        }

        static int ToneIndex(string mode)
        {
            if (mode == "backdrop") return 0;
            if (mode == "cover") return 1;
            return 2;
        }

        static string ToneMode(int idx)
        {
            return idx == 0 ? "backdrop" : (idx == 1 ? "cover" : "off");
        }

        /// <summary>One 3-way rule (backdrop / cover / off) for the spectrum colours.</summary>
        void ToneRow(StackPanel box, string mode, Action<string> set, FrameworkElement[] adaptive, params FrameworkElement[] manual)
        {
            DimRows(manual, mode != "off");
            DimRows(adaptive, mode == "off");
            FrameworkElement row = Row(Strings.T("lbl.toneMode"), Segmented(new string[]
            {
                Strings.T("tone.backdrop"), Strings.T("tone.cover"), Strings.T("tone.off")
            }, ToneIndex(mode), delegate(int idx)
            {
                string m = ToneMode(idx);
                set(m);
                DimRows(manual, m != "off");
                DimRows(adaptive, m == "off");
                Backdrop.Reset();
                _cfg.SaveDebounced();
                _card.ApplyLook();
                if (_preview != null) _preview.RefreshMetrics();
            }));
            row.Tag = null;
            box.Children.Add(row);
            box.Children.Add(Hint(Strings.T("tone.hint")));
            for (int i = 0; adaptive != null && i < adaptive.Length; i++) box.Children.Add(adaptive[i]);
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
        }

        int BarStyleIndex()
        {
            string style = ProgressBar.Normalize(_cfg.ProgressBarStyle);
            if (style == ProgressBar.Pill) return 1;
            if (style == ProgressBar.GlowStyle) return 2;
            if (style == ProgressBar.Segment) return 3;
            return 0;
        }

        string BarStyleAt(int i)
        {
            if (i == 1) return ProgressBar.Pill;
            if (i == 2) return ProgressBar.GlowStyle;
            if (i == 3) return ProgressBar.Segment;
            return ProgressBar.Line;
        }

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
            FrameworkElement barColorRow = ColorRow(Strings.T("lbl.barColor"), _cfg.BarColor, delegate(string v)
            { _cfg.BarColor = v; _card.ApplyLook(); _cfg.SaveDebounced(); });
            box.Children.Add(barColorRow);
            FrameworkElement barFillRow = ColorRow(Strings.T("lbl.barFill"), _cfg.BarFillColor, delegate(string v)
            { _cfg.BarFillColor = v; _card.ApplyLook(); _cfg.SaveDebounced(); });
            box.Children.Add(barFillRow);
            FrameworkElement[] barFillAdapt = AdaptPairRows(Strings.T("lbl.adaptFillLight"), _cfg.BarFillLight, delegate(string v) { _cfg.BarFillLight = v; },
                Strings.T("lbl.adaptFillDark"), _cfg.BarFillDark, delegate(string v) { _cfg.BarFillDark = v; });
            FrameworkElement[] barTrackAdapt = AdaptPairRows(Strings.T("lbl.adaptTrackLight"), _cfg.BarTrackLight, delegate(string v) { _cfg.BarTrackLight = v; },
                Strings.T("lbl.adaptTrackDark"), _cfg.BarTrackDark, delegate(string v) { _cfg.BarTrackDark = v; });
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
            FrameworkElement barsColorRow = ColorRow(Strings.T("lbl.barsColor"), _cfg.BarsColor, delegate(string v)
            {
                _cfg.BarsColor = v;
                _card.ApplyLook();
                _cfg.SaveDebounced();
            });
            box.Children.Add(barsColorRow);
            box.Children.Add(Row(Strings.T("lbl.barsGradient"), Toggle(_cfg.BarsGradient, delegate(bool v)
            {
                _cfg.BarsGradient = v;
                if (v && string.IsNullOrEmpty(_cfg.BarsColor2)) _cfg.BarsColor2 = "#FF8FB3FF";
                _card.ApplyLook();
                _cfg.SaveDebounced();
                RebuildAll();
            })));
            if (_cfg.BarsGradient)
                box.Children.Add(ColorRow(Strings.T("lbl.barsEnd"), _cfg.BarsColor2, delegate(string v)
                {
                    _cfg.BarsColor2 = v;
                    _card.ApplyLook();
                    _cfg.SaveDebounced();
                }));
            FrameworkElement[] barsAdapt = AdaptPairRows(Strings.T("lbl.adaptLight"), _cfg.BarsLight, delegate(string v) { _cfg.BarsLight = v; },
                Strings.T("lbl.adaptDark"), _cfg.BarsDark, delegate(string v) { _cfg.BarsDark = v; });
            AdaptSection(box, _cfg.AdaptBars, delegate(bool on) { _cfg.AdaptBars = on; }, barsAdapt, barsColorRow);
        }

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
            FrameworkElement radialColorRow = ColorRow(Strings.T("lbl.radialColor"), _cfg.RadialColor, delegate(string v)
            { _cfg.RadialColor = v; _card.ApplyLook(); _cfg.SaveDebounced(); });
            box.Children.Add(radialColorRow);
            FrameworkElement radialLightRow = ColorRow(Strings.T("lbl.toneLight"), _cfg.RadialLight, delegate(string v) { _cfg.RadialLight = v; _card.ApplyLook(); _cfg.SaveDebounced(); });
            FrameworkElement radialDarkRow = ColorRow(Strings.T("lbl.toneDark"), _cfg.RadialDark, delegate(string v) { _cfg.RadialDark = v; _card.ApplyLook(); _cfg.SaveDebounced(); });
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

        /// <summary>预设: snapshot the whole look -- and the template -- under a name.</summary>
        void PresetStop(StackPanel box)
        {
            // The preset block is a page of its own: it snapshots the whole look, so it belongs
            // to no single group on the other stops.
            box.Children.Add(Section(Strings.T("rail.preset")));

            var saveRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 10) };
            var nameBox = new TextBox
            {
                Width = 200,
                Height = 28,
                FontSize = 12,
                Padding = new Thickness(8, 3, 8, 3),
                Foreground = new SolidColorBrush(TextMain),
                Background = new SolidColorBrush(Color.FromArgb(255, 28, 28, 32)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                CaretBrush = new SolidColorBrush(TextMain),
                ToolTip = Strings.T("preset.prompt")
            };
            saveRow.Children.Add(nameBox);
            var savePill = Pill(Strings.T("preset.save"), delegate
            {
                string nm = (nameBox.Text == null) ? "" : nameBox.Text.Trim();
                if (nm.Length == 0) nm = Strings.F("preset.defaultName", _cfg.Presets.Count + 1);
                if (nm.Length > 14) nm = nm.Substring(0, 14);
                if (_cfg.Presets.Count >= 10) _cfg.Presets.RemoveAt(0);
                Config.LookPreset np = _cfg.CaptureLook(nm);
                string tmpl = ReadTemplateText();
                if (tmpl != null) np.Data += ";Template=" + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(tmpl));
                _cfg.Presets.Add(np);
                _cfg.SaveDebounced();
                SetPage("look");
            }, false);
            savePill.Margin = new Thickness(8, 0, 0, 0);
            saveRow.Children.Add(savePill);
            box.Children.Add(saveRow);

            var resetPill = Pill(Strings.T("preset.reset"), delegate
            {
                _cfg.ResetLookDefaults();
                _cfg.SaveDebounced();
                _card.ApplyLook();
                _card.ApplyCurrentScale();
                _card.ApplyCurrentOpacity();
                _card.RefreshArt();
                RebuildAll();
            }, false);
            var resetRow = new StackPanel { Orientation = Orientation.Horizontal };
            resetRow.Children.Add(resetPill);
            box.Children.Add(resetRow);
            box.Children.Add(Hint(Strings.T("preset.resetHint")));

            box.Children.Add(Section(Strings.T("preset.table")));
            box.Children.Add(Hint(Strings.T("preset.tableHint")));
            box.Children.Add(PresetTableHeader());
            if (_cfg.Presets.Count == 0)
            {
                box.Children.Add(Hint(Strings.T("preset.empty")));
            }
            else
            {
                for (int i = 0; i < _cfg.Presets.Count; i++)
                    box.Children.Add(PresetTableRow(_cfg.Presets[i]));
            }
        }

        /// <summary>Column headings for the preset table: name, apply, delete.</summary>
        FrameworkElement PresetTableHeader()
        {
            var g = new Grid { Margin = new Thickness(10, 0, 10, 4) };
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(100) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(48) });
            var a = Body(Strings.T("preset.col.name"), 10.5); a.Opacity = 0.5; Grid.SetColumn(a, 0); g.Children.Add(a);
            var b = Body(Strings.T("preset.col.action"), 10.5); b.Opacity = 0.5; Grid.SetColumn(b, 1); g.Children.Add(b);
            return g;
        }

        /// <summary>One preset as a table row; the name is editable in place.</summary>
        FrameworkElement PresetTableRow(Config.LookPreset p)
        {
            var row = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(18, 255, 255, 255)),
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(10, 6, 8, 6),
                Margin = new Thickness(0, 0, 0, 5)
            };
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(100) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(48) });

            var name = new TextBox
            {
                Text = p.Name,
                MaxLength = 14,
                FontSize = 13,
                Foreground = new SolidColorBrush(TextMain),
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(0),
                VerticalContentAlignment = VerticalAlignment.Center,
                ToolTip = Strings.T("preset.renameHint")
            };
            name.LostFocus += delegate
            {
                string nm = (name.Text ?? "").Trim();
                if (nm.Length == 0) nm = p.Name;
                if (nm.Length > 14) nm = nm.Substring(0, 14);
                if (nm == p.Name) return;
                p.Name = nm;
                _cfg.SaveDebounced();
            };
            name.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key != Key.Enter) return;
                _cfg.SaveDebounced();
                Keyboard.ClearFocus();
                e.Handled = true;
            };
            Grid.SetColumn(name, 0); g.Children.Add(name);

            var apply = Pill(Strings.T("preset.apply"), delegate { ApplyPreset(p); }, true);
            apply.HorizontalAlignment = HorizontalAlignment.Right;
            Grid.SetColumn(apply, 1); g.Children.Add(apply);

            var del = Pill("×", delegate
            {
                _cfg.Presets.Remove(p);
                _cfg.SaveDebounced();
                SetPage("look");
            }, false);
            del.HorizontalAlignment = HorizontalAlignment.Right;
            del.Width = 40;
            del.Margin = new Thickness(0);
            Grid.SetColumn(del, 2); g.Children.Add(del);

            row.Child = g;
            return row;
        }
        // ------------------------------------------------------------------
        // The stop rail: ten fixed rows on the left of the appearance page.
        // It is rebuilt with the page, so every animation here is written to
        // survive being started on a brand-new element.
        // ------------------------------------------------------------------

        /// <summary>One rail row: the clickable pill, its label, and the brushes we animate.</summary>
        sealed class RailRow
        {
            public Border Item;
            public TextBlock Text;
            public SolidColorBrush Bg;
            public SolidColorBrush Fg;
            public TranslateTransform Nudge;
        }

        static readonly Color RailTint = Color.FromArgb(18, 255, 255, 255);
        static readonly Color RailHover = Color.FromArgb(14, 255, 255, 255);
        static readonly Color RailTextOn = Color.FromArgb(255, 255, 255, 255);
        static readonly Color RailTextHover = Color.FromArgb(255, 206, 206, 206);
        static readonly Color RailClear = Color.FromArgb(0, 255, 255, 255);

        /// <summary>Left-side stops for the appearance page; each stop opens its own page.</summary>
        void BuildRail()
        {
            _railItems.Clear();
            // Fresh items start unpainted: force UpdateRailSelection to paint them even when the
            // selected stop did not move (coming back from another page keeps the same stop).
            _railSelected = -1;
            // Only the first rail of a visit staggers in. A stop switch swaps the page, and
            // replaying ten staggered rows on every click would read as a twitch.
            bool fresh = _railFresh;
            _railFresh = false;

            var rail = new StackPanel { Width = 106 };
            int at = 0;
            // Fixed order, independent of where the blocks sit in the document: the rail is the
            // table of contents, so it reads the way the user listed the pages.
            string[] stops = RailStops;
            foreach (string key in stops)
            {
                var row = new RailRow();
                row.Bg = new SolidColorBrush(RailClear);
                row.Fg = new SolidColorBrush(TextDim);
                row.Nudge = new TranslateTransform(0, 0);
                var item = new Border
                {
                    Height = 32,
                    Margin = new Thickness(0, 0, 0, 8),
                    CornerRadius = new CornerRadius(7),
                    Padding = new Thickness(10, 0, 8, 0),
                    Background = row.Bg,
                    Cursor = Cursors.Hand
                };
                row.Item = item;
                row.Text = Label(Strings.T(key), 12.5, TextDim, FontWeights.Normal);
                row.Text.Foreground = row.Fg;
                row.Text.VerticalAlignment = VerticalAlignment.Center;
                row.Text.RenderTransform = row.Nudge;
                item.Child = row.Text;

                int index = at;
                item.MouseEnter += delegate
                {
                    if (index == _railSelected) return;
                    UiMotion.Color(row.Bg, RailHover, _kit.MotionFast);
                    UiMotion.Color(row.Fg, RailTextHover, _kit.MotionFast);
                };
                item.MouseLeave += delegate
                {
                    if (index == _railSelected) return;
                    UiMotion.Color(row.Bg, RailClear, _kit.MotionBase);
                    UiMotion.Color(row.Fg, TextDim, _kit.MotionBase);
                };
                item.MouseLeftButtonUp += delegate
                {
                    // Each stop is its own page, not a place to scroll to.
                    if (RailStop == key) return;
                    if (_page == "look") _lookPage = key;
                    else _settingsPage = key;
                    _railSelected = -1;
                    // Open the new stop at its top: SetPage would otherwise keep the offset the
                    // previous stop was scrolled to.
                    _scrollTopOnce = true;
                    // Content fades in while the rail stays put and only recolours its pill.
                    _pageSwitch = true;
                    RebuildAll();
                };
                _railItems.Add(row);
                rail.Children.Add(item);

                if (fresh)
                {
                    // Rows assemble themselves from the left, one after the other, so opening
                    // the appearance page reads as the list being laid down.
                    item.Opacity = 0;
                    row.Nudge.X = -6;
                    UiMotion.Enter(item, _kit.MotionBase + 80, 0, index * 20);
                    UiMotion.Slide(row.Nudge, 0, 0, _kit.MotionBase + 80, UiMotion.Out, index * 20);
                }
                at++;
            }
            _railHost.Content = rail;
            UpdateRailSelection(fresh);
        }

        /// <summary>Highlights the stop whose page is on screen.</summary>
        void UpdateRailSelection()
        {
            UpdateRailSelection(false);
        }

        /// <summary>
        /// Paints the current stop. <paramref name="instant"/> is used while the rail is being
        /// laid down: the stagger owns those rows, and a second fade on top of it would fight.
        /// </summary>
        void UpdateRailSelection(bool instant)
        {
            if (_lookBox == null || _railItems.Count == 0) return;
            string[] stops = RailStops;
            string active = RailStop;
            int best = 0;
            for (int i = 0; i < stops.Length && i < _railItems.Count; i++)
                if (stops[i] == active) { best = i; break; }
            if (best == _railSelected) return;
            _railSelected = best;
            for (int i = 0; i < _railItems.Count; i++)
            {
                bool on = i == best;
                RailRow row = _railItems[i];
                Color bg = on ? RailTint : RailClear;
                Color fg = on ? RailTextOn : TextDim;
                if (instant)
                {
                    row.Bg.Color = bg;
                    row.Fg.Color = fg;
                    row.Nudge.X = on ? 2.0 : 0.0;
                }
                else
                {
                    // The pill breathes in and the label nudges right: the highlight follows the
                    // click instead of teleporting across the rail.
                    UiMotion.Color(row.Bg, bg, _kit.MotionBase);
                    UiMotion.Color(row.Fg, fg, _kit.MotionBase);
                    UiMotion.Slide(row.Nudge, on ? 2.0 : 0.0, 0, _kit.MotionBase);
                }
            }
        }
    }
}
