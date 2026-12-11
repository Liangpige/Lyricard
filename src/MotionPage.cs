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
            var card = new Border();
            card.CornerRadius = new CornerRadius(10);
            card.Background = new SolidColorBrush(Color.FromArgb(255, 23, 23, 27));
            card.BorderBrush = new SolidColorBrush(Color.FromArgb(18, 255, 255, 255));
            card.BorderThickness = new Thickness(1);
            card.Padding = new Thickness(14, 12, 14, 12);
            card.Margin = new Thickness(0, 0, 0, 12);
            card.Child = content;
            return card;
        }

        TextBlock MotionCaption(string key)
        {
            TextBlock cap = Label(Strings.T(key), 11.5, TextDim, FontWeights.Normal);
            cap.Margin = new Thickness(0, 0, 0, 10);
            return cap;
        }

        UIElement MotionIntroCard()
        {
            var box = new StackPanel();
            box.Children.Add(MotionCaption("motion.caption"));
            TextBlock hint = Hint(Strings.T("motion.hint"));
            hint.Margin = new Thickness(0, 0, 0, 10);
            box.Children.Add(hint);

            var test = Pill(Strings.T("motion.test"), delegate
            {
                ReactorEngine.TestPulse();
                LyricsService.Log("reactor test pulse");
            }, false);
            test.IsEnabled = _cfg.MotionEnabled;
            test.Opacity = _cfg.MotionEnabled ? 1.0 : 0.45;

            var master = new StackPanel { Orientation = Orientation.Horizontal };
            master.Margin = new Thickness(0, 0, 0, 8);
            master.Children.Add(Label(Strings.T("motion.master"), 11.5, TextDim, FontWeights.Normal));
            var masterToggle = (FrameworkElement)Toggle(_cfg.MotionEnabled, delegate(bool v)
            {
                _cfg.MotionEnabled = v;
                _cfg.SaveDebounced();
                test.IsEnabled = v;
                test.Opacity = v ? 1.0 : 0.45;
                UpdateMotionPerf();
            });
            masterToggle.Margin = new Thickness(10, 0, 10, 0);
            master.Children.Add(masterToggle);
            TextBlock masterHint = Hint(Strings.T("motion.masterHint"));
            masterHint.VerticalAlignment = VerticalAlignment.Center;
            master.Children.Add(masterHint);
            box.Children.Add(master);

            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(test);
            TextBlock testHint = Hint(Strings.T("motion.testHint"));
            testHint.Margin = new Thickness(10, 0, 0, 0);
            testHint.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(testHint);
            box.Children.Add(row);

            _perfText = Hint("");
            _perfText.Margin = new Thickness(0, 8, 0, 0);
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
            TextBlock head = Label(Strings.T("motion.conflict.title"), 11.5, Color.FromArgb(255, 240, 190, 120), FontWeights.SemiBold);
            head.Margin = new Thickness(0, 0, 0, 6);
            box.Children.Add(head);
            box.Children.Add(Hint(text));
            Border card = MotionBox(box);
            card.Background = new SolidColorBrush(Color.FromArgb(255, 34, 28, 20));
            card.BorderBrush = new SolidColorBrush(Color.FromArgb(60, 240, 190, 120));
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
