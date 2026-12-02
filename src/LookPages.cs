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

namespace Amc
{
    public partial class MainWindow
    {
        /// <summary>The appearance tab's stops, in the order the user listed them.</summary>
        static readonly string[] RailOrder =
        {
            "rail.board", "rail.card", "rail.title", "rail.artist", "rail.lyrics",
            "sec.bar", "rail.buttons", "sec.spectrum", "rail.art", "rail.motion", "rail.preset"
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
                _cfg.Save();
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
                _cfg.Save();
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
                _cfg.Save();
            })));
            box.Children.Add(Row(Strings.T("lbl.barsHeight"), Stepper(_cfg.BarsMaxHeight, 8, 90, 2, "0", delegate(double v)
            {
                _cfg.BarsMaxHeight = v;
                BarsModule(-1, v);
                _cfg.Save();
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

        /// <summary>卡片: the whole-widget look -- scale, opacity, see-through, text shadow.</summary>
        void CardStop(StackPanel box)
        {
            box.Children.Add(Section(Strings.T("rail.card")));
            box.Children.Add(Row(Strings.T("lbl.scale"), Stepper(_cfg.Scale, 0.55, 2.2, 0.05, "0.00", delegate(double v)
            { _cfg.Scale = v; _card.ApplyCurrentScale(); _cfg.Save(); })));
            box.Children.Add(Row(Strings.T("lbl.opacity"), Stepper(_cfg.Opacity, 0.25, 1.0, 0.02, "0.00", delegate(double v)
            { _cfg.Opacity = v; _card.ApplyCurrentOpacity(); _cfg.Save(); })));
            box.Children.Add(Row(Strings.T("lbl.clearBg"), Toggle(_cfg.ClearBg, delegate(bool v)
            { _card.SetClearBg(v); _cfg.Save(); })));
            // Text shadow is a whole-card treatment (light wallpapers need it), so it sits with
            // the other card-wide switches instead of on one of the text stops.
            box.Children.Add(Row(Strings.T("lbl.textShadow"), Toggle(_cfg.TextShadow, delegate(bool v)
            { _cfg.TextShadow = v; _card.ApplyBackdropNow(); _cfg.Save(); })));
        }

        /// <summary>律动: a list of frequency-driven connections, one row per reactor.</summary>
        void MotionStop(StackPanel box)
        {
            box.Children.Add(Section(Strings.T("rail.motion")));
            box.Children.Add(Hint(Strings.T("reactor.hint")));

            _meterRows.Clear();
            var list = new StackPanel();
            for (int i = 0; i < _cfg.Reactors.Count; i++)
                list.Children.Add(ReactorCard(i));
            box.Children.Add(list);

            if (_cfg.Reactors.Count == 0) box.Children.Add(Hint(Strings.T("reactor.empty")));

            Border add = Pill(Strings.T("reactor.add"), delegate
            {
                if (_cfg.Reactors.Count >= 12) return;
                Reactor r = Reactor.Create("cover/offsetY");
                r.Open = true;
                _cfg.Reactors.Add(r);
                _cfg.Save();
                LyricsService.Log("reactor add target=" + r.Target);
                RebuildAll();
            }, false);
            add.HorizontalAlignment = HorizontalAlignment.Left;
            box.Children.Add(add);
            if (_cfg.Reactors.Count >= 12) box.Children.Add(Hint(Strings.T("reactor.max")));

            StartMeterTimer();
            box.Unloaded += delegate
            {
                if (_reactorTimer != null) { _reactorTimer.Stop(); _reactorTimer = null; }
            };
        }

        DispatcherTimer _reactorTimer;
        readonly List<MeterRow> _meterRows = new List<MeterRow>();

        class MeterRow
        {
            public Reactor R;
            public Border Fill;
            public double Width;
        }

        void StartMeterTimer()
        {
            if (_reactorTimer != null) { _reactorTimer.Stop(); _reactorTimer = null; }
            if (_meterRows.Count == 0) return;
            var timer = new DispatcherTimer();
            timer.Interval = TimeSpan.FromMilliseconds(50);
            timer.Tick += delegate
            {
                for (int i = 0; i < _meterRows.Count; i++)
                {
                    MeterRow m = _meterRows[i];
                    double lv = m.R.Meter;
                    if (lv < 0.0) lv = 0.0;
                    if (lv > 1.0) lv = 1.0;
                    m.Fill.Width = 2.0 + (m.Width - 4.0) * lv;
                }
            };
            timer.Start();
            _reactorTimer = timer;
        }

        static string Num(double v, string fmt)
        {
            return v.ToString(fmt, CultureInfo.InvariantCulture);
        }

        FrameworkElement ReactorCard(int idx)
        {
            Reactor r = _cfg.Reactors[idx];
            ReactorTarget t = ReactorCatalog.Get(r.Target);

            var card = new Border();
            card.Background = new SolidColorBrush(Color.FromArgb(18, 255, 255, 255));
            card.BorderBrush = new SolidColorBrush(Color.FromArgb(34, 255, 255, 255));
            card.BorderThickness = new Thickness(1);
            card.CornerRadius = new CornerRadius(8);
            card.Padding = new Thickness(12, 10, 12, 10);
            card.Margin = new Thickness(0, 0, 0, 10);
            card.Tag = null;

            var body = new StackPanel();
            var head = new DockPanel { LastChildFill = true };

            var right = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            right.Children.Add(Toggle(r.On, delegate(bool v) { r.On = v; _cfg.Save(); }));
            Border del = Pill("\u00d7", delegate
            {
                _cfg.Reactors.RemoveAt(idx);
                _cfg.Save();
                LyricsService.Log("reactor delete");
                RebuildAll();
            }, false);
            del.Margin = new Thickness(8, 0, 0, 0);
            right.Children.Add(del);
            DockPanel.SetDock(right, Dock.Right);
            head.Children.Add(right);

            var left = new StackPanel { Cursor = Cursors.Hand };
            TextBlock title = Label(ReactorTitle(r), 12.5, TextMain, FontWeights.SemiBold);
            left.Children.Add(title);
            TextBlock summary = Label(ReactorSummary(r, t), 11, TextDim, FontWeights.Normal);
            summary.Margin = new Thickness(0, 3, 0, 0);
            left.Children.Add(summary);
            left.MouseLeftButtonUp += delegate
            {
                r.Open = !r.Open;
                _cfg.Save();
                RebuildAll();
            };
            head.Children.Add(left);
            body.Children.Add(head);

            if (r.Open) body.Children.Add(ReactorControls(r, t, summary));
            card.Child = body;
            return card;
        }

        string ReactorTitle(Reactor r)
        {
            return Strings.T(r.Source == "high" ? "reactor.high" : "reactor.low")
                + " \u2192 " + ModuleLabel(ReactorCatalog.Get(r.Target).Module);
        }

        string ReactorSummary(Reactor r, ReactorTarget t)
        {
            return Strings.T("reactor.prop." + t.Property) + "   " + AmountText(t, r.Amount)
                + "   " + (r.Mode == "scale" ? Strings.T("reactor.mode.scale") : Strings.T("reactor.mode.add"))
                + (r.Invert ? "  \u00b7 " + Strings.T("reactor.invert") : "");
        }

        string ModuleLabel(string module)
        {
            return Strings.T("reactor.mod." + module);
        }

        string AmountText(ReactorTarget t, double v)
        {
            if (t.Percent) return Num(v * 100.0, "0.#") + "%";
            string s = Num(v, "0.##");
            if (!string.IsNullOrEmpty(t.Unit)) s = s + " " + t.Unit;
            return s;
        }

        UIElement ReactorControls(Reactor r, ReactorTarget t, TextBlock summary)
        {
            var box = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
            Action refresh = delegate { summary.Text = ReactorSummary(r, ReactorCatalog.Get(r.Target)); };
            Action save = delegate { _cfg.Save(); };

            box.Children.Add(Row(Strings.T("reactor.source"), Segmented(
                new string[] { Strings.T("reactor.low"), Strings.T("reactor.high") },
                r.Source == "high" ? 1 : 0,
                delegate(int i)
                {
                    r.Source = i == 1 ? "high" : "low";
                    _cfg.Save();
                    RebuildAll();
                })));

            string[] modules = ReactorCatalog.Modules();
            int mi = 0;
            for (int i = 0; i < modules.Length; i++) if (modules[i] == t.Module) mi = i;
            string[] moduleLabels = new string[modules.Length];
            for (int i = 0; i < modules.Length; i++) moduleLabels[i] = ModuleLabel(modules[i]);
            box.Children.Add(Row(Strings.T("reactor.target"), Segmented(moduleLabels, mi, delegate(int i)
            {
                System.Collections.Generic.List<ReactorTarget> props = ReactorCatalog.ForModule(modules[i]);
                ReactorTarget first = props[0];
                r.Target = first.Id;
                r.Amount = first.DefaultAmount;
                r.Min = first.Min;
                r.Max = first.Max;
                _cfg.Save();
                RebuildAll();
            })));

            System.Collections.Generic.List<ReactorTarget> group = ReactorCatalog.ForModule(t.Module);
            string[] propLabels = new string[group.Count];
            int pi = 0;
            for (int i = 0; i < group.Count; i++)
            {
                propLabels[i] = Strings.T("reactor.prop." + group[i].Property);
                if (group[i].Id == t.Id) pi = i;
            }
            box.Children.Add(Row(Strings.T("reactor.prop"), Segmented(propLabels, pi, delegate(int i)
            {
                ReactorTarget pick = group[i];
                r.Target = pick.Id;
                r.Amount = pick.DefaultAmount;
                r.Min = pick.Min;
                r.Max = pick.Max;
                _cfg.Save();
                RebuildAll();
            })));

            box.Children.Add(Row(Strings.T("reactor.mode"), Segmented(
                new string[] { Strings.T("reactor.mode.add"), Strings.T("reactor.mode.scale") },
                r.Mode == "scale" ? 1 : 0,
                delegate(int i)
                {
                    r.Mode = i == 1 ? "scale" : "add";
                    _cfg.Save();
                    RebuildAll();
                })));
            box.Children.Add(Row(Strings.T("reactor.invert"), Toggle(r.Invert, delegate(bool v)
            {
                r.Invert = v;
                _cfg.Save();
            })));

            box.Children.Add(ReactorSlider(Strings.T("reactor.amount"), t.AmountMin, t.AmountMax,
                r.Amount, t.AmountStep, delegate(double v) { return AmountText(t, v); },
                delegate(double v) { r.Amount = v; refresh(); }, save));

            box.Children.Add(Row(Strings.T("reactor.min"), Stepper(r.Min, t.Min, t.Max, t.MinStep, "0.00",
                delegate(double v) { r.Min = v; _cfg.Save(); })));
            box.Children.Add(Row(Strings.T("reactor.max"), Stepper(r.Max, t.Min, t.Max, t.MinStep, "0.00",
                delegate(double v) { r.Max = v; _cfg.Save(); })));

            box.Children.Add(ReactorSlider(Strings.T("lbl.bassattack"), 0.002, 0.060, r.Attack, 0.002,
                delegate(double v) { return Num(Math.Round(v * 1000.0), "0") + " ms"; },
                delegate(double v) { r.Attack = v; }, save));
            box.Children.Add(ReactorSlider(Strings.T("lbl.bassrelease"), 0.030, 0.500, r.Release, 0.005,
                delegate(double v) { return Num(Math.Round(v * 1000.0), "0") + " ms"; },
                delegate(double v) { r.Release = v; }, save));
            box.Children.Add(ReactorSlider(Strings.T("lbl.bassfreq"), 1.0, 6.0, r.Freq, 0.1,
                delegate(double v) { return Num(v, "0.0") + " Hz"; },
                delegate(double v) { r.Freq = v; }, save));
            box.Children.Add(ReactorSlider(Strings.T("lbl.basszeta"), 0.2, 1.5, r.Zeta, 0.05,
                delegate(double v) { return Num(v, "0.00"); },
                delegate(double v) { r.Zeta = v; }, save));

            var track = new Border();
            track.Width = 180;
            track.Height = 4;
            track.CornerRadius = new CornerRadius(2);
            track.Background = new SolidColorBrush(Color.FromArgb(40, 224, 226, 230));
            var fill = new Border();
            fill.Width = 2;
            fill.Height = 4;
            fill.CornerRadius = new CornerRadius(2);
            fill.HorizontalAlignment = HorizontalAlignment.Left;
            fill.Background = new SolidColorBrush(_kit.Solid);
            var meter = new Grid();
            meter.Width = 180;
            meter.Height = 4;
            meter.Children.Add(track);
            meter.Children.Add(fill);
            BoxRow(box, Strings.T("reactor.meter"), meter);
            MeterRow mr = new MeterRow();
            mr.R = r;
            mr.Fill = fill;
            mr.Width = 180;
            _meterRows.Add(mr);
            return box;
        }

        void BoxRow(StackPanel box, string label, UIElement control)
        {
            box.Children.Add(Row(label, control));
        }

        UIElement ReactorSlider(string label, double min, double max, double value, double step,
                                Func<double, string> show, Action<double> apply, Action commit)
        {
            TextBlock readout = Label(show(value), 11, TextDim, FontWeights.Normal);
            readout.Width = 64;
            readout.Margin = new Thickness(10, 0, 0, 0);
            readout.VerticalAlignment = VerticalAlignment.Center;

            bool changedValue = false;
            Grid slider = UiKit.Slider(_kit, min, max, value, delegate(double raw)
            {
                double v = Math.Round(raw / step) * step;
                if (v < min) v = min;
                if (v > max) v = max;
                v = Math.Round(v, 4);
                changedValue = true;
                apply(v);
                readout.Text = show(v);
            });
            slider.MouseLeftButtonUp += delegate
            {
                if (!changedValue) return;
                changedValue = false;
                commit();
            };

            var line = new StackPanel { Orientation = Orientation.Horizontal };
            line.Children.Add(slider);
            line.Children.Add(readout);
            return Row(label, line);
        }

        /// <summary>歌名: size, alignment, colour, and whether the artist shares its line.</summary>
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
            { _cfg.TitleScale = v; _card.ApplyLook(); _cfg.Save(); })));
            box.Children.Add(WeightRow(Strings.T("lbl.titleWeight"), _cfg.TitleWeight, delegate(int w)
            { _cfg.TitleWeight = w; _card.ApplyLook(); _cfg.Save(); }));

            // Alignment lives on the module (layout.ini), not on the appearance settings: the box is
            // the text box, so "left/centre/right" is how the text sits inside it.
            box.Children.Add(Row(Strings.T("lbl.alignTitle"), Segmented(new string[] { Strings.T("align.left"), Strings.T("align.center"), Strings.T("align.right") },
                AlignIndex(ModuleKind.Title), delegate(int idx) { SetModuleAlign(ModuleKind.Title, idx); })));
            FrameworkElement titleColorRow = ColorRow(Strings.T("lbl.titleColor"), _cfg.TitleColor, delegate(string v)
            { _cfg.TitleColor = v; _card.ApplyLook(); _cfg.Save(); });
            box.Children.Add(titleColorRow);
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
            AdaptSection(box, _cfg.AdaptTitle, delegate(bool on) { _cfg.AdaptTitle = on; }, titleColorRow);
            AdaptPair(box, Strings.T("lbl.adaptLight"), _cfg.TitleLight, delegate(string v) { _cfg.TitleLight = v; },
                Strings.T("lbl.adaptDark"), _cfg.TitleDark, delegate(string v) { _cfg.TitleDark = v; });
        }

        // ---- colours that follow the backdrop ---------------------------------------------
        // Six pages share one block: a switch plus the light/dark pairs for that module. The
        // hand-picked colour of the page stays untouched and comes back the moment the switch is
        // turned off, so the two ways of colouring a module can be compared without losing either.
        void AdaptSection(StackPanel box, bool follow, Action<bool> setFollow, params FrameworkElement[] dependents)
        {
            box.Children.Add(Section(Strings.T("lbl.adapt")));
            DimRows(dependents, follow);   // the hand-picked rows are inert while the switch is on
            FrameworkElement row = Row(Strings.T("lbl.adaptFollow"), Toggle(follow, delegate(bool on)
            {
                setFollow(on);
                DimRows(dependents, on);
                Backdrop.Reset();          // decide again from scratch (the old verdict may be stale)
                _cfg.Save();
                _card.ApplyLook();
                if (_preview != null) _preview.RefreshMetrics();
            }));
            row.Tag = null;                // a lone switch: full width, so the colours pair on the next line
            box.Children.Add(row);
        }

        /// <summary>
        /// Grey out the colours the backdrop switch has taken over: they are still stored (turning the
        /// switch off brings them back), but editing them would look like it did something.
        /// </summary>
        static void DimRows(FrameworkElement[] rows, bool dim)
        {
            if (rows == null) return;
            for (int i = 0; i < rows.Length; i++)
            {
                FrameworkElement fe = rows[i];
                if (fe == null) continue;
                fe.Opacity = dim ? 0.38 : 1.0;
                fe.IsHitTestVisible = !dim;
            }
        }

        void AdaptPair(StackPanel box, string lightLabel, string light, Action<string> setLight, string darkLabel, string dark, Action<string> setDark)
        {
            box.Children.Add(ColorRow(lightLabel, light, delegate(string v)
            { setLight(v); _cfg.Save(); _card.ApplyLook(); }));
            box.Children.Add(ColorRow(darkLabel, dark, delegate(string v)
            { setDark(v); _cfg.Save(); _card.ApplyLook(); }));
        }

        /// <summary>艺人: size, alignment and colour (its length cap is a template size).</summary>
        void ArtistStop(StackPanel box)
        {
            box.Children.Add(Section(Strings.T("rail.artist")));
            box.Children.Add(Row(Strings.T("lbl.artistSize"), Stepper(_cfg.ArtistScale, 0.6, 1.6, 0.05, "0.00", delegate(double v)
            { _cfg.ArtistScale = v; _card.ApplyLook(); _cfg.Save(); })));
            box.Children.Add(WeightRow(Strings.T("lbl.artistWeight"), _cfg.ArtistWeight, delegate(int w)
            { _cfg.ArtistWeight = w; _card.ApplyLook(); _cfg.Save(); }));
            box.Children.Add(Row(Strings.T("lbl.alignArtist"), Segmented(new string[] { Strings.T("align.left"), Strings.T("align.center"), Strings.T("align.right") },
                AlignIndex(ModuleKind.Artist), delegate(int idx) { SetModuleAlign(ModuleKind.Artist, idx); })));
            // the artist length cap now lives on the module itself (MaxChars in layout.ini)
            FrameworkElement artistColorRow = ColorRow(Strings.T("lbl.artistColor"), _cfg.ArtistColor, delegate(string v)
            { _cfg.ArtistColor = v; _card.ApplyLook(); _cfg.Save(); });
            box.Children.Add(artistColorRow);
            AdaptSection(box, _cfg.AdaptArtist, delegate(bool on) { _cfg.AdaptArtist = on; }, artistColorRow);
            AdaptPair(box, Strings.T("lbl.adaptLight"), _cfg.ArtistLight, delegate(string v) { _cfg.ArtistLight = v; },
                Strings.T("lbl.adaptDark"), _cfg.ArtistDark, delegate(string v) { _cfg.ArtistDark = v; });
        }

        /// <summary>歌词: size, alignment and colour.</summary>
        void LyricStop(StackPanel box)
        {
            box.Children.Add(Section(Strings.T("rail.lyrics")));
            box.Children.Add(Row(Strings.T("lbl.lyricSize"), Stepper(_cfg.LyricScale, 0.6, 1.6, 0.05, "0.00", delegate(double v)
            { _cfg.LyricScale = v; _card.ApplyLook(); _cfg.Save(); })));
            box.Children.Add(WeightRow(Strings.T("lbl.lyricWeight"), _cfg.LyricWeight, delegate(int w)
            { _cfg.LyricWeight = w; _card.ApplyLook(); _cfg.Save(); }));
            box.Children.Add(Row(Strings.T("lbl.alignLyrics"), Segmented(new string[] { Strings.T("align.left"), Strings.T("align.center"), Strings.T("align.right") },
                AlignIndex(ModuleKind.Lyrics), delegate(int idx) { SetModuleAlign(ModuleKind.Lyrics, idx); })));
            FrameworkElement lyricColorRow = ColorRow(Strings.T("lbl.lyricColor"), _cfg.LyricColor, delegate(string v)
            { _cfg.LyricColor = v; _card.ApplyLook(); _cfg.Save(); });
            box.Children.Add(lyricColorRow);
            AdaptSection(box, _cfg.AdaptLyric, delegate(bool on) { _cfg.AdaptLyric = on; }, lyricColorRow);
            AdaptPair(box, Strings.T("lbl.adaptLight"), _cfg.LyricLight, delegate(string v) { _cfg.LyricLight = v; },
                Strings.T("lbl.adaptDark"), _cfg.LyricDark, delegate(string v) { _cfg.LyricDark = v; });
        }

        /// <summary>进度条: thickness, track and fill (its length is a template size).</summary>
        void BarStop(StackPanel box)
        {
            box.Children.Add(Section(Strings.T("sec.bar")));
            box.Children.Add(Row(Strings.T("lbl.barThickness"), Stepper(_cfg.BarThickness, 2, 8, 0.5, "0.0", delegate(double v)
            { _cfg.BarThickness = v; _card.ApplyLook(); _cfg.Save(); })));
            FrameworkElement barColorRow = ColorRow(Strings.T("lbl.barColor"), _cfg.BarColor, delegate(string v)
            { _cfg.BarColor = v; _card.ApplyLook(); _cfg.Save(); });
            box.Children.Add(barColorRow);
            FrameworkElement barFillRow = ColorRow(Strings.T("lbl.barFill"), _cfg.BarFillColor, delegate(string v)
            { _cfg.BarFillColor = v; _card.ApplyLook(); _cfg.Save(); });
            box.Children.Add(barFillRow);
            AdaptSection(box, _cfg.AdaptBar, delegate(bool on) { _cfg.AdaptBar = on; }, barColorRow, barFillRow);
            AdaptPair(box, Strings.T("lbl.adaptFillLight"), _cfg.BarFillLight, delegate(string v) { _cfg.BarFillLight = v; },
                Strings.T("lbl.adaptFillDark"), _cfg.BarFillDark, delegate(string v) { _cfg.BarFillDark = v; });
            AdaptPair(box, Strings.T("lbl.adaptTrackLight"), _cfg.BarTrackLight, delegate(string v) { _cfg.BarTrackLight = v; },
                Strings.T("lbl.adaptTrackDark"), _cfg.BarTrackDark, delegate(string v) { _cfg.BarTrackDark = v; });
            box.Children.Add(Hint(Strings.T("lbl.adaptTrackHint")));
        }

        /// <summary>按钮: the colour of the transport row under the lyrics.</summary>
        void ButtonStop(StackPanel box)
        {
            box.Children.Add(Section(Strings.T("rail.buttons")));
            FrameworkElement controlsColorRow = ColorRow(Strings.T("lbl.controlsColor"), _cfg.ControlsColor, delegate(string v)
            { _cfg.ControlsColor = v; _card.ApplyLook(); _cfg.Save(); });
            box.Children.Add(controlsColorRow);
            AdaptSection(box, _cfg.AdaptBtn, delegate(bool on) { _cfg.AdaptBtn = on; }, controlsColorRow);
            AdaptPair(box, Strings.T("lbl.adaptLight"), _cfg.ControlsLight, delegate(string v) { _cfg.ControlsLight = v; },
                Strings.T("lbl.adaptDark"), _cfg.ControlsDark, delegate(string v) { _cfg.ControlsDark = v; });
        }

        /// <summary>频谱: bar count, stroke, attack/release and colour (length/height are on 画板).</summary>
        void SpectrumStop(StackPanel box)
        {
            box.Children.Add(Section(Strings.T("sec.spectrum")));
            box.Children.Add(Row(Strings.T("lbl.barsCount"), Stepper(_cfg.BarsCount, 0, 96, 1, "0", delegate(double v)
            {
                _cfg.BarsCount = (int)Math.Round(v);
                _card.ApplyLook();
                _cfg.Save();
            })));
            box.Children.Add(Row(Strings.T("lbl.barsThickness"), Stepper(_cfg.BarsThickness, 2, 14, 1, "0", delegate(double v)
            {
                _cfg.BarsThickness = v;
                _card.ApplyLook();
                _cfg.Save();
            })));
            box.Children.Add(Row(Strings.T("lbl.barsAttack"), Stepper(_cfg.BarsAttack, 0.05, 1.0, 0.05, "0.00", delegate(double v)
            {
                _cfg.BarsAttack = v;
                _cfg.Save();
            })));
            box.Children.Add(Row(Strings.T("lbl.barsRelease"), Stepper(_cfg.BarsRelease, 0.02, 1.0, 0.02, "0.00", delegate(double v)
            {
                _cfg.BarsRelease = v;
                _cfg.Save();
            })));
            FrameworkElement barsColorRow = ColorRow(Strings.T("lbl.barsColor"), _cfg.BarsColor, delegate(string v)
            {
                _cfg.BarsColor = v;
                _card.ApplyLook();
                _cfg.Save();
            });
            box.Children.Add(barsColorRow);
            AdaptSection(box, _cfg.AdaptBars, delegate(bool on) { _cfg.AdaptBars = on; }, barsColorRow);
            AdaptPair(box, Strings.T("lbl.adaptLight"), _cfg.BarsLight, delegate(string v) { _cfg.BarsLight = v; },
                Strings.T("lbl.adaptDark"), _cfg.BarsDark, delegate(string v) { _cfg.BarsDark = v; });
        }

        /// <summary>封面: shape, spin, and the whole grading chain (size is a template size).</summary>
        void ArtStop(StackPanel box)
        {
            box.Children.Add(Section(Strings.T("rail.art")));
            // 封面形状 moved to the board (the place where you watch the disc turn into a sleeve).
            box.Children.Add(Row(Strings.T("lbl.spin"), Toggle(_cfg.ArtSpin, delegate(bool v)
            { _card.SetArtSpin(v); _cfg.Save(); })));
            box.Children.Add(Row(Strings.T("lbl.artBlur"), Stepper(_cfg.ArtBlur, 0, 40, 2, "0", delegate(double v)
            { _cfg.ArtBlur = v; _card.RefreshArt(); _cfg.Save(); })));
            if (_cfg.ArtTint)
                box.Children.Add(Label(Strings.T("artSat.off"), 11.5, TextDim, FontWeights.Normal));
            else
                box.Children.Add(Row(Strings.T("lbl.artSat"), Stepper(_cfg.ArtSat, 0, 1, 0.05, "0.00", delegate(double v)
                { _cfg.ArtSat = v; _card.RefreshArt(); _cfg.Save(); })));
            box.Children.Add(Row(Strings.T("lbl.artHiCut"), Stepper(_cfg.ArtHiCut, 0, 0.6, 0.02, "0.00", delegate(double v)
            { _cfg.ArtHiCut = v; _card.RefreshArt(); _cfg.Save(); })));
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
                    _cfg.Save();
                    RebuildAll();
                })));
            box.Children.Add(Row(Strings.T("lbl.artTintMix"), Stepper(_cfg.ArtTintMix, 0, 1, 0.05, "0.00", delegate(double v)
            { _cfg.ArtTintMix = v; _cfg.Save(); _card.RefreshArt(); })));
            box.Children.Add(Row(Strings.T("lbl.artBright"), Stepper(_cfg.ArtBrightness, 0.5, 1.6, 0.02, "0.00", delegate(double v)
            { _cfg.ArtBrightness = v; _card.RefreshArt(); _cfg.Save(); })));
            box.Children.Add(Row(Strings.T("lbl.artContrast"), Stepper(_cfg.ArtContrast, 0.5, 1.8, 0.02, "0.00", delegate(double v)
            { _cfg.ArtContrast = v; _card.RefreshArt(); _cfg.Save(); })));
            box.Children.Add(Row(Strings.T("lbl.artWarmth"), Stepper(_cfg.ArtWarmth, -1, 1, 0.05, "0.00", delegate(double v)
            { _cfg.ArtWarmth = v; _card.RefreshArt(); _cfg.Save(); })));
            box.Children.Add(Row(Strings.T("lbl.artHue"), Stepper(_cfg.ArtHue, -180, 180, 5, "0", delegate(double v)
            { _cfg.ArtHue = v; _card.RefreshArt(); _cfg.Save(); })));
            box.Children.Add(Row(Strings.T("lbl.artVignette"), Stepper(_cfg.ArtVignette, 0, 0.8, 0.02, "0.00", delegate(double v)
            { _cfg.ArtVignette = v; _card.RefreshArt(); _cfg.Save(); })));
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
                _cfg.Save();
                SetPage("look");
            }, false);
            savePill.Margin = new Thickness(8, 0, 0, 0);
            saveRow.Children.Add(savePill);
            box.Children.Add(saveRow);

            var resetPill = Pill(Strings.T("preset.reset"), delegate
            {
                _cfg.ResetLookDefaults();
                _cfg.Save();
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

            var chips = new WrapPanel { Margin = new Thickness(0, 0, 0, 4) };
            if (_cfg.Presets.Count == 0) chips.Children.Add(Hint(Strings.T("preset.empty")));
            else for (int i = 0; i < _cfg.Presets.Count; i++) chips.Children.Add(PresetChip(_cfg.Presets[i]));
            box.Children.Add(chips);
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
