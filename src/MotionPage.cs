// ---------------------------------------------------------------------------
// MotionPage.cs  ·  律动 (top-level tab)
//
// The matrix used to live as the eleventh stop under 外观, which made it look like
// another look setting and buried it under a rail that already had ten entries.
// It is a different kind of thing: it reacts to audio and changes over time, so it
// gets its own tab and its own presets.
//
// Editing model (the part that used to be hostile): a row has a resting value
// (Base) and an amplitude (Amount), plus a direction switch. The old 下限/上限
// pair forced users to do arithmetic with -40..40 before they could hear anything.
// Safety rails still exist in ReactorCatalog, but they never appear in the UI.
//
// Every row is folded into three groups: trigger, feel, range. A collapsed row is
// only "低频 → 卡片", so twelve rows still scan.
// ---------------------------------------------------------------------------
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace Amc
{
    public partial class MainWindow
    {
        sealed class MotionMeter
        {
            public Reactor R;
            public Border Fill;
            public double Width;
        }

        readonly List<MotionMeter> _motionMeters = new List<MotionMeter>();
        DispatcherTimer _motionTimer;
        DispatcherTimer _perfTimer;
        TextBlock _perfText;

        // ---- page ---------------------------------------------------------

        public UIElement MotionPage()
        {
            _motionMeters.Clear();
            if (_motionTimer != null) { _motionTimer.Stop(); _motionTimer = null; }
            if (_perfTimer != null) { _perfTimer.Stop(); _perfTimer = null; }
            MotionPerf.Reset();

            var root = new StackPanel();
            root.Children.Add(MotionIntroCard());
            root.Children.Add(MotionPresetCard());

            string conflict = ConflictSummary();
            if (conflict != null) root.Children.Add(MotionWarningCard(conflict));

            if (_cfg.Reactors.Count == 0)
            {
                root.Children.Add(MotionNoteCard(Strings.T("motion.empty")));
            }
            else
            {
                for (int i = 0; i < _cfg.Reactors.Count; i++) root.Children.Add(ReactorCard(i));
            }
            root.Children.Add(AddReactorRow());

            if (_motionMeters.Count > 0) StartMotionMeter();
            root.Unloaded += delegate
            {
                if (_motionTimer != null) { _motionTimer.Stop(); _motionTimer = null; }
                if (_perfTimer != null) { _perfTimer.Stop(); _perfTimer = null; }
                _perfText = null;
            };
            return root;
        }

        Border MotionBox(UIElement content)
        {
            return StudioKit.Card(content, 20, 18);
        }

        FrameworkElement MotionCaption(string key)
        {
            FrameworkElement heading = StudioKit.Heading(Strings.T(key));
            heading.Margin = new Thickness(0, 0, 0, 10);
            return heading;
        }

        UIElement MotionIntroCard()
        {
            var stack = new StackPanel();

            // A small, self-contained instrument: the bars are decorative, the controls
            // beneath them are real. Keeping the hero out of the control card gives the
            // motion page its own rhythm without burying the master switch below the fold.
            var hero = new Border
            {
                CornerRadius = new CornerRadius(18),
                Background = StudioKit.DeepWash(),
                ClipToBounds = true,
                Margin = new Thickness(0, 0, 0, 12)
            };
            var heroGrid = new Grid { Margin = new Thickness(22, 17, 20, 17) };
            heroGrid.ColumnDefinitions.Add(new ColumnDefinition());
            heroGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var copy = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            copy.Children.Add(StudioKit.Overline("MOTION LAB  /  LISTEN CLOSELY", StudioPalette.Gold));
            TextBlock heroTitle = StudioKit.Label(Strings.T("motion.hero.title"), 23.5,
                StudioPalette.DeepText, FontWeights.SemiBold, StudioPalette.DisplayFont);
            heroTitle.Margin = new Thickness(0, 6, 0, 5);
            copy.Children.Add(heroTitle);
            TextBlock heroTag = StudioKit.Wrap(StudioKit.Label(Strings.T("motion.hero.tagline"),
                10.8, StudioPalette.DeepMuted, FontWeights.Normal), 17.5);
            copy.Children.Add(heroTag);
            Grid.SetColumn(copy, 0);
            heroGrid.Children.Add(copy);

            var bars = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(20, 0, 0, 0) };
            double[] heights = { 22, 38, 54, 32, 60, 44, 26, 52, 36, 58, 30, 20 };
            // Brass and cream carry the equaliser; terracotta appears on only two bars,
            // like a stamped accent on an otherwise monochrome engraving.
            Color[] inks = { StudioPalette.Gold, StudioPalette.DeepText, StudioPalette.Gold,
                             StudioPalette.DeepMuted, StudioPalette.Gold, StudioPalette.Accent };
            var transforms = new List<ScaleTransform>();
            for (int i = 0; i < heights.Length; i++)
            {
                ScaleTransform st = new ScaleTransform(1, 1);
                transforms.Add(st);
                var bar = new Border
                {
                    Width = 4,
                    Height = heights[i],
                    CornerRadius = new CornerRadius(2),
                    Background = StudioKit.B(inks[i % inks.Length]),
                    Margin = new Thickness(0, 0, 4, 0),
                    RenderTransformOrigin = new Point(0.5, 0.5),
                    RenderTransform = st,
                    IsHitTestVisible = false
                };
                DoubleAnimation beat = new DoubleAnimation();
                beat.From = 0.32 + (i % 4) * 0.08;
                beat.To = 1.0;
                beat.Duration = new Duration(TimeSpan.FromMilliseconds(520 + (i % 5) * 110));
                beat.AutoReverse = true;
                beat.RepeatBehavior = RepeatBehavior.Forever;
                beat.BeginTime = TimeSpan.FromMilliseconds(i * 55);
                st.BeginAnimation(ScaleTransform.ScaleYProperty, beat);
                bars.Children.Add(bar);
            }
            bars.ToolTip = Strings.T("motion.hero.title");
            Grid.SetColumn(bars, 1);
            heroGrid.Children.Add(bars);
            hero.Child = heroGrid;
            // Detached pages should not keep a dozen clocks alive.
            hero.Unloaded += delegate
            {
                for (int i = 0; i < transforms.Count; i++)
                    transforms[i].BeginAnimation(ScaleTransform.ScaleYProperty, null);
            };
            stack.Children.Add(hero);
            stack.Children.Add(MotionControlCard());
            return stack;
        }

        UIElement MotionControlCard()
        {
            var box = new StackPanel();
            var header = new Grid();
            header.ColumnDefinitions.Add(new ColumnDefinition());
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            FrameworkElement caption = StudioKit.Heading(Strings.T("motion.caption"));
            caption.Margin = new Thickness(0, 0, 0, 0);
            caption.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(caption, 0);
            header.Children.Add(caption);

            var master = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            TextBlock masterLabel = StudioKit.Label(Strings.T("motion.master"), 10.8, StudioPalette.Muted, FontWeights.Medium);
            masterLabel.VerticalAlignment = VerticalAlignment.Center;
            master.Children.Add(masterLabel);

            var test = StudioKit.Button(Strings.T("motion.test"), delegate
            {
                ReactorEngine.TestPulse();
                LyricsService.Log("reactor test pulse");
            }, "primary", true);
            test.IsEnabled = _cfg.MotionEnabled;
            test.Opacity = _cfg.MotionEnabled ? 1.0 : 0.45;
            test.Margin = new Thickness(0, 0, 0, 0);
            var masterToggle = (FrameworkElement)Toggle(_cfg.MotionEnabled, delegate(bool v)
            {
                _cfg.MotionEnabled = v;
                _cfg.SaveDebounced();
                test.IsEnabled = v;
                test.Opacity = v ? 1.0 : 0.45;
                UpdateMotionPerf();
            });
            masterToggle.Margin = new Thickness(8, 0, 0, 0);
            master.Children.Add(masterToggle);
            Grid.SetColumn(master, 1);
            header.Children.Add(master);
            header.Margin = new Thickness(0, 0, 0, 10);
            box.Children.Add(header);

            TextBlock hint = StudioKit.Hint(Strings.T("motion.hint"));
            hint.Margin = new Thickness(0, 0, 0, 7);
            box.Children.Add(hint);
            TextBlock masterHint = StudioKit.Hint(Strings.T("motion.masterHint"));
            masterHint.Margin = new Thickness(0, 0, 0, 13);
            box.Children.Add(masterHint);

            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(test);
            TextBlock testHint = StudioKit.Label(Strings.T("motion.testHint"), 10.8, StudioPalette.Faint, FontWeights.Normal);
            testHint.Margin = new Thickness(11, 0, 0, 0);
            testHint.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(testHint);
            box.Children.Add(row);

            _perfText = StudioKit.Label("", 9.9, StudioPalette.Faint, FontWeights.Normal);
            _perfText.Margin = new Thickness(0, 10, 0, 0);
            box.Children.Add(_perfText);
            UpdateMotionPerf();
            if (_perfTimer == null)
            {
                _perfTimer = new DispatcherTimer();
                _perfTimer.Interval = TimeSpan.FromMilliseconds(500);
                _perfTimer.Tick += delegate { UpdateMotionPerf(); };
            }
            _perfTimer.Start();
            return MotionBox(box);
        }

        void UpdateMotionPerf()
        {
            if (_perfText == null) return;
            if (!_cfg.MotionEnabled)
            {
                _perfText.Text = Strings.T("motion.perfOff");
                return;
            }
            if (MotionPerf.Fps <= 0.0)
            {
                _perfText.Text = Strings.T("motion.perfWait");
                return;
            }
            _perfText.Text = string.Format(CultureInfo.InvariantCulture,
                Strings.T("motion.perfFmt"),
                MotionPerf.Fps.ToString("0", CultureInfo.InvariantCulture),
                MotionPerf.AvgStepMs.ToString("0.00", CultureInfo.InvariantCulture));
        }

        UIElement MotionNoteCard(string text)
        {
            return MotionBox(Hint(text));
        }

        UIElement MotionWarningCard(string text)
        {
            var box = new StackPanel();
            TextBlock head = StudioKit.Label(Strings.T("motion.conflict.title"), 12.3,
                StudioPalette.Gold, FontWeights.SemiBold);
            head.Margin = new Thickness(0, 0, 0, 6);
            box.Children.Add(head);
            box.Children.Add(Hint(text));
            Border card = MotionBox(box);
            card.Background = StudioKit.B(StudioPalette.GoldSoft);
            card.BorderBrush = StudioKit.B(StudioPalette.Gold);
            return card;
        }


        static double Snap(double v, double step, double min, double max)
        {
            if (step > 0) v = Math.Round(v / step) * step;
            if (v < min) v = min;
            if (v > max) v = max;
            return v;
        }

        string ReactorTitle(Reactor r)
        {
            return BandLabel(r.Source) + " \u2192 " + ModuleLabel(ReactorCatalog.Get(r.Target).Module);
        }

        string ReactorSummary(Reactor r, ReactorTarget t)
        {
            string s = Strings.T("reactor.prop." + t.Property) + "  " + AmountText(t, r.Amount);
            if (r.Beat) s += "  " + Strings.T("reactor.trigger.beat");
            if (t.Property == "offset") s += "  " + Num(r.Angle, "0") + "\u00b0";
            if (t.Scalable && r.Mode == "scale") s += "  " + Strings.T("reactor.mode.scale");
            if (r.Invert) s += "  " + Strings.T("motion.inverted");
            if (ConflictCount(r.Target) > 1) s = "\u26a0 " + s;
            return s;
        }

        static string BandLabel(string source)
        {
            return Strings.T("reactor.band." + ReactorBands.KeyOf(source));
        }

        string ModuleLabel(string module)
        {
            if (module == "card") return Strings.T("reactor.mod.card");
            if (module == "cover") return Strings.T("reactor.mod.cover");
            if (module == "lyrics") return Strings.T("reactor.mod.lyrics");
            if (module == "progress") return Strings.T("reactor.mod.progress");
            if (module == "title") return Strings.T("reactor.mod.title");
            if (module == "artist") return Strings.T("reactor.mod.artist");
            if (module == "controls") return Strings.T("reactor.mod.controls");
            if (module == "bars") return Strings.T("reactor.mod.bars");
            return module;
        }

        static string Num(double v, string fmt)
        {
            return v.ToString(fmt, CultureInfo.InvariantCulture);
        }

        static string ValueText(ReactorTarget t, double v)
        {
            if (t.Percent) return Num(v * 100.0, "0.#") + "%";
            return Num(v, "0.#") + t.Unit;
        }

        static string AmountText(ReactorTarget t, double v)
        {
            if (t.Percent) return Num(v * 100.0, "0.#") + "%";
            return Num(v, "0.#") + t.Unit;
        }

        int ConflictCount(string target)
        {
            int n = 0;
            for (int i = 0; i < _cfg.Reactors.Count; i++)
                if (_cfg.Reactors[i].On && _cfg.Reactors[i].Target == target) n++;
            return n;
        }

        string ConflictSummary()
        {
            var counts = new Dictionary<string, int>();
            var order = new List<string>();
            for (int i = 0; i < _cfg.Reactors.Count; i++)
            {
                Reactor r = _cfg.Reactors[i];
                if (!r.On) continue;
                if (!counts.ContainsKey(r.Target)) { counts[r.Target] = 0; order.Add(r.Target); }
                counts[r.Target] = counts[r.Target] + 1;
            }
            var parts = new List<string>();
            for (int i = 0; i < order.Count; i++)
            {
                if (counts[order[i]] < 2) continue;
                ReactorTarget t = ReactorCatalog.Get(order[i]);
                parts.Add(ModuleLabel(t.Module) + " \u00b7 " + Strings.T("reactor.prop." + t.Property)
                          + " \u00d7" + counts[order[i]].ToString(CultureInfo.InvariantCulture));
            }
            if (parts.Count == 0) return null;
            return string.Join("\u3001", parts.ToArray());
        }

        // ---- meters --------------------------------------------------------

        void StartMotionMeter()
        {
            _motionTimer = new DispatcherTimer();
            _motionTimer.Interval = TimeSpan.FromMilliseconds(50);
            _motionTimer.Tick += delegate
            {
                for (int i = 0; i < _motionMeters.Count; i++)
                {
                    MotionMeter m = _motionMeters[i];
                    if (m.R == null || m.Fill == null) continue;
                    double lvl = m.R.Meter;
                    if (lvl < 0) lvl = 0;
                    if (lvl > 1) lvl = 1;
                    m.Fill.Width = 2.0 + (m.Width - 4.0) * lvl;
                }
            };
            _motionTimer.Start();
        }
    }
}
