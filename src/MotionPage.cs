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

        UIElement AddReactorRow()
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            var add = Pill(Strings.T("motion.add"), delegate
            {
                if (_cfg.Reactors.Count >= 12) return;
                Reactor r = Reactor.Create("cover/offset");
                r.Open = true;
                r.SecTrigger = true;
                _cfg.Reactors.Add(r);
                _cfg.SaveDebounced();
                LyricsService.Log("reactor add target=" + r.Target);
                RebuildAll();
            }, false);
            row.Children.Add(add);
            TextBlock note = Hint(Strings.T(_cfg.Reactors.Count >= 12 ? "motion.max" : "motion.addHint"));
            note.Margin = new Thickness(10, 0, 0, 0);
            note.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(note);
            return row;
        }

        // ---- presets ------------------------------------------------------

        UIElement MotionPresetCard()
        {
            var box = new StackPanel();
            box.Children.Add(MotionCaption("motion.preset"));
            TextBlock hint = Hint(Strings.T("motion.presetHint"));
            hint.Margin = new Thickness(0, 0, 0, 8);
            box.Children.Add(hint);

            var saveRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
            var nameBox = new TextBox
            {
                Width = 180,
                Height = 28,
                FontSize = 12,
                Padding = new Thickness(8, 3, 8, 3),
                Foreground = new SolidColorBrush(TextMain),
                Background = new SolidColorBrush(Color.FromArgb(255, 28, 28, 32)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                CaretBrush = new SolidColorBrush(TextMain),
                ToolTip = Strings.T("motion.presetName")
            };
            saveRow.Children.Add(nameBox);
            var save = Pill(Strings.T("motion.save"), delegate
            {
                string nm = nameBox.Text == null ? "" : nameBox.Text.Trim();
                if (nm.Length == 0) nm = Strings.F("motion.defaultName", _cfg.MotionPresets.Count + 1);
                if (nm.Length > 14) nm = nm.Substring(0, 14);
                if (_cfg.MotionPresets.Count >= 10) _cfg.MotionPresets.RemoveAt(0);
                _cfg.MotionPresets.Add(_cfg.CaptureMotion(nm));
                _cfg.SaveDebounced();
                RebuildAll();
            }, false);
            save.Margin = new Thickness(8, 0, 0, 0);
            saveRow.Children.Add(save);
            box.Children.Add(saveRow);

            var chips = new WrapPanel();
            if (_cfg.MotionPresets.Count == 0) chips.Children.Add(Hint(Strings.T("motion.presetEmpty")));
            else
                for (int i = 0; i < _cfg.MotionPresets.Count; i++) chips.Children.Add(MotionChip(_cfg.MotionPresets[i]));
            box.Children.Add(chips);
            return MotionBox(box);
        }

        UIElement MotionChip(Config.MotionPreset preset)
        {
            // Same chip as the appearance presets: the name and the cross are one rounded
            // surface, and the cross is the only part that deletes.
            var kc = UiKit.Chip(_kit, preset.Name, delegate
            {
                _cfg.MotionPresets.Remove(preset);
                _cfg.SaveDebounced();
                RebuildAll();
            });
            kc.MouseLeftButtonUp += delegate
            {
                _cfg.ApplyMotionPreset(preset);
                _cfg.SaveDebounced();
                RebuildAll();
            };
            kc.Margin = new Thickness(0, 0, 6, 6);
            return kc;
        }

        // ---- one reactor ---------------------------------------------------

        FrameworkElement ReactorCard(int idx)
        {
            Reactor r = _cfg.Reactors[idx];
            ReactorTarget t = ReactorCatalog.Get(r.Target);

            var body = new StackPanel();
            var head = new DockPanel();

            var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(right, Dock.Right);
            head.Children.Add(right);

            UIElement on = Toggle(r.On, delegate(bool v)
            {
                r.On = v;
                _cfg.SaveDebounced();
                RebuildAll();
            });
            right.Children.Add(on);

            var del = Pill("\u00d7", delegate
            {
                _cfg.Reactors.RemoveAt(idx);
                _cfg.SaveDebounced();
                LyricsService.Log("reactor delete");
                RebuildAll();
            }, false);
            del.Margin = new Thickness(8, 0, 0, 0);
            right.Children.Add(del);

            TextBlock chevron = Label(r.Open ? "\u2303" : "\u2304", 12, TextDim, FontWeights.Normal);
            chevron.Margin = new Thickness(10, 0, 2, 0);
            chevron.VerticalAlignment = VerticalAlignment.Center;
            right.Children.Add(chevron);

            var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            TextBlock title = Label(ReactorTitle(r), 12.5, TextMain, FontWeights.SemiBold);
            TextBlock summary = Label(ReactorSummary(r, t), 11, TextDim, FontWeights.Normal);
            summary.Margin = new Thickness(0, 2, 0, 0);
            left.Children.Add(title);
            left.Children.Add(summary);
            left.Cursor = Cursors.Hand;
            left.MouseLeftButtonUp += delegate
            {
                r.Open = !r.Open;
                if (r.Open && !r.SecTrigger && !r.SecFeel && !r.SecRange) r.SecTrigger = true;
                RebuildAll();
            };
            head.Children.Add(left);
            body.Children.Add(head);

            if (r.Open)
            {
                body.Children.Add(Fold(Strings.T("motion.sec.trigger"), r.SecTrigger, delegate
                {
                    r.SecTrigger = !r.SecTrigger; RebuildAll();
                }, TriggerBody(r, t, title, summary)));

                body.Children.Add(Fold(Strings.T("motion.sec.feel"), r.SecFeel, delegate
                {
                    r.SecFeel = !r.SecFeel; RebuildAll();
                }, FeelBody(r, summary)));

                body.Children.Add(Fold(Strings.T("motion.sec.range"), r.SecRange, delegate
                {
                    r.SecRange = !r.SecRange; RebuildAll();
                }, RangeBody(r, t, summary)));
            }

            return MotionBox(body);
        }

        /// <summary>One collapsible group. The header is the whole click target, not just the arrow.</summary>
        UIElement Fold(string title, bool open, Action toggle, UIElement body)
        {
            var wrap = new StackPanel();
            var head = new Border();
            head.CornerRadius = new CornerRadius(8);
            head.Background = new SolidColorBrush(Color.FromArgb(8, 255, 255, 255));
            head.Padding = new Thickness(10, 7, 10, 7);
            head.Margin = new Thickness(0, 8, 0, 0);
            head.Cursor = Cursors.Hand;
            var hp = new DockPanel();
            TextBlock arrow = Label(open ? "\u2303" : "\u2304", 11, TextDim, FontWeights.Normal);
            DockPanel.SetDock(arrow, Dock.Right);
            hp.Children.Add(arrow);
            hp.Children.Add(Label(title, 11.5, TextMain, FontWeights.Medium));
            head.Child = hp;
            head.MouseLeftButtonUp += delegate { toggle(); };
            wrap.Children.Add(head);
            if (open)
            {
                FrameworkElement bf = body as FrameworkElement;
                if (bf != null) bf.Margin = new Thickness(2, 8, 2, 2);
                wrap.Children.Add(body);
            }
            return wrap;
        }

        UIElement TriggerBody(Reactor r, ReactorTarget t, TextBlock title, TextBlock summary)
        {
            var box = new StackPanel();
            Action refresh = delegate
            {
                title.Text = ReactorTitle(r);
                summary.Text = ReactorSummary(r, ReactorCatalog.Get(r.Target));
            };

            string[] bandKeys = ReactorBands.Keys;
            string[] bands = new string[bandKeys.Length];
            int bi = 0;
            for (int i = 0; i < bandKeys.Length; i++)
            {
                bands[i] = Strings.T("reactor.band." + bandKeys[i]);
                if (bandKeys[i] == ReactorBands.KeyOf(r.Source)) bi = i;
            }
            box.Children.Add(LineRow(Strings.T("reactor.source"), Segmented(bands, bi, delegate(int i)
            {
                r.Source = bandKeys[i];
                double lo, hi;
                ReactorBands.Range(r.Source, out lo, out hi);
                if (r.Source == "custom")
                {
                    if (r.StartFreq < 20.0 || r.EndFreq <= r.StartFreq) { r.StartFreq = 100.0; r.EndFreq = 2000.0; }
                }
                else { r.StartFreq = lo; r.EndFreq = hi; }
                _cfg.SaveDebounced();
                RebuildAll();
            })));

            if (r.Source == "custom")
            {
                BandStrip strip = new BandStrip(r);
                TextBlock startRead = Label("", 11, TextDim, FontWeights.Normal);
                TextBlock endRead = Label("", 11, TextDim, FontWeights.Normal);
                Action sync = delegate
                {
                    startRead.Text = HzText(r.StartFreq);
                    endRead.Text = HzText(r.EndFreq);
                    strip.Refresh();
                };
                box.Children.Add(FreqRow(r, true, startRead, sync));
                box.Children.Add(FreqRow(r, false, endRead, sync));
                strip.Margin = new Thickness(0, 6, 0, 0);
                strip.HorizontalAlignment = HorizontalAlignment.Left;
                box.Children.Add(strip);
                TextBlock bandHint = Hint(Strings.T("reactor.bandHint"));
                bandHint.Margin = new Thickness(0, 4, 0, 0);
                box.Children.Add(bandHint);
            }

            string[] mods = ReactorCatalog.Modules();
            string[] modLabels = { Strings.T("reactor.mod.card"), Strings.T("reactor.mod.cover"),
                                   Strings.T("reactor.mod.title"), Strings.T("reactor.mod.artist"),
                                   Strings.T("reactor.mod.lyrics"), Strings.T("reactor.mod.progress"),
                                   Strings.T("reactor.mod.controls"), Strings.T("reactor.mod.bars") };
            int mi = 0;
            for (int i = 0; i < mods.Length; i++) if (mods[i] == t.Module) { mi = i; break; }
            box.Children.Add(LineRow(Strings.T("reactor.target"), Segmented(modLabels, mi, delegate(int i)
            {
                ReactorTarget first = ReactorCatalog.ForModule(mods[i])[0];
                ApplyTargetDefaults(r, first);
                _cfg.SaveDebounced();
                RebuildAll();
            })));

            List<ReactorTarget> props = ReactorCatalog.ForModule(t.Module);
            var propLabels = new string[props.Count];
            int pi = 0;
            for (int i = 0; i < props.Count; i++)
            {
                propLabels[i] = Strings.T("reactor.prop." + props[i].Property);
                if (props[i].Id == r.Target) pi = i;
            }
            box.Children.Add(LineRow(Strings.T("reactor.prop"), Segmented(propLabels, pi, delegate(int i)
            {
                ApplyTargetDefaults(r, props[i]);
                _cfg.SaveDebounced();
                RebuildAll();
            })));

            if (t.Property == "offset")
            {
                box.Children.Add(SliderRow(Strings.T("reactor.angle"), 0.0, 360.0, r.Angle, 1.0,
                    delegate(double v) { return Num(v, "0") + "\u00b0"; },
                    delegate(double v) { r.Angle = v; refresh(); },
                    delegate { summary.Text = ReactorSummary(r, ReactorCatalog.Get(r.Target)); _cfg.SaveDebounced(); }));
                TextBlock angleHint = Hint(Strings.T("reactor.angleHint"));
                angleHint.Margin = new Thickness(0, 4, 0, 0);
                box.Children.Add(angleHint);
            }

            if (t.Property == "scale" || t.Property == "rotation")
            {
                box.Children.Add(AnchorRow(r));
            }

            if (t.Scalable)
            {
                box.Children.Add(LineRow(Strings.T("reactor.mode"), Segmented(
                    new string[] { Strings.T("reactor.mode.add"), Strings.T("reactor.mode.scale") },
                    r.Mode == "scale" ? 1 : 0, delegate(int i)
                    {
                        r.Mode = i == 1 ? "scale" : "add";
                        _cfg.SaveDebounced(); refresh();
                    })));
            }
            else
            {
                TextBlock note = Hint(Strings.T("motion.addOnly"));
                note.Margin = new Thickness(0, 4, 0, 0);
                box.Children.Add(note);
            }
            return box;
        }

        UIElement FeelBody(Reactor r, TextBlock summary)
        {
            var box = new StackPanel();

            string[] feel = { Strings.T("motion.feel.bouncy"), Strings.T("motion.feel.smooth"), Strings.T("motion.feel.hard") };
            box.Children.Add(LineRow(Strings.T("motion.feel"), Segmented(feel, FeelIndex(r), delegate(int i)
            {
                if (i == 0)
                {
                    r.Attack = 0.008; r.Release = 0.100; r.Freq = 2.8; r.Zeta = 0.50;
                    r.Threshold = 0.02; r.Gain = 1.0; r.Curve = 1.0; r.Smoothing = 0.20;
                }
                else if (i == 1)
                {
                    r.Attack = 0.030; r.Release = 0.260; r.Freq = 1.8; r.Zeta = 0.90;
                    r.Threshold = 0.03; r.Gain = 0.8; r.Curve = 0.9; r.Smoothing = 0.55;
                }
                else
                {
                    r.Attack = 0.004; r.Release = 0.060; r.Freq = 4.0; r.Zeta = 0.70;
                    r.Threshold = 0.06; r.Gain = 1.6; r.Curve = 1.25; r.Smoothing = 0.05;
                }
                _cfg.SaveDebounced();
                RebuildAll();
            })));

            box.Children.Add(SliderRow(Strings.T("reactor.threshold"), 0.0, 1.0, r.Threshold, 0.01,
                delegate(double v) { return Num(v, "0.00"); },
                delegate(double v) { r.Threshold = v; },
                delegate { _cfg.SaveDebounced(); }));

            box.Children.Add(SliderRow(Strings.T("reactor.gain"), 0.1, 5.0, r.Gain, 0.05,
                delegate(double v) { return Num(v, "0.00"); },
                delegate(double v) { r.Gain = v; },
                delegate { _cfg.SaveDebounced(); }));

            box.Children.Add(SliderRow(Strings.T("reactor.curve"), 0.1, 2.0, r.Curve, 0.05,
                delegate(double v) { return Num(v, "0.00"); },
                delegate(double v) { r.Curve = v; },
                delegate { _cfg.SaveDebounced(); }));

            box.Children.Add(SliderRow(Strings.T("reactor.smoothing"), 0.0, 0.95, r.Smoothing, 0.05,
                delegate(double v) { return Num(v, "0.00"); },
                delegate(double v) { r.Smoothing = v; },
                delegate { _cfg.SaveDebounced(); }));

            box.Children.Add(SliderRow(Strings.T("lbl.bassattack"), 2, 60, r.Attack * 1000.0, 1,
                delegate(double v) { return Num(v, "0") + " ms"; },
                delegate(double v) { r.Attack = v / 1000.0; },
                delegate { _cfg.SaveDebounced(); }));

            box.Children.Add(SliderRow(Strings.T("lbl.bassrelease"), 30, 500, r.Release * 1000.0, 5,
                delegate(double v) { return Num(v, "0") + " ms"; },
                delegate(double v) { r.Release = v / 1000.0; },
                delegate { _cfg.SaveDebounced(); }));

            box.Children.Add(SliderRow(Strings.T("motion.stiffness"), 60, 1600, r.Stiffness, 10,
                delegate(double v) { return Num(v, "0"); },
                delegate(double v) { r.Stiffness = v; summary.Text = ReactorSummary(r, ReactorCatalog.Get(r.Target)); },
                delegate { _cfg.SaveDebounced(); }));

            box.Children.Add(SliderRow(Strings.T("lbl.basszeta"), 0.10, 2.00, r.Zeta, 0.05,
                delegate(double v) { return Num(v, "0.00"); },
                delegate(double v) { r.Zeta = v; },
                delegate { _cfg.SaveDebounced(); }));

            return box;
        }

        static int FeelIndex(Reactor r)
        {
            if (Math.Abs(r.Attack - 0.030) < 0.001 && Math.Abs(r.Release - 0.260) < 0.002) return 1;
            if (Math.Abs(r.Attack - 0.004) < 0.001 && Math.Abs(r.Release - 0.060) < 0.002) return 2;
            return 0;
        }

        UIElement RangeBody(Reactor r, ReactorTarget t, TextBlock summary)
        {
            var box = new StackPanel();

            box.Children.Add(SliderRow(Strings.T("motion.base"), t.BaseMin, t.BaseMax, r.Base, t.BaseStep,
                delegate(double v) { return ValueText(t, v); },
                delegate(double v) { r.Base = v; r.HasBase = true; },
                delegate { summary.Text = ReactorSummary(r, t); _cfg.SaveDebounced(); }));

            box.Children.Add(SliderRow(Strings.T("motion.amount"), 0, t.AmountMax, r.Amount, t.AmountStep,
                delegate(double v) { return AmountText(t, v); },
                delegate(double v) { r.Amount = v; },
                delegate { summary.Text = ReactorSummary(r, t); _cfg.SaveDebounced(); }));

            box.Children.Add(LineRow(Strings.T("motion.invert"), Toggle(r.Invert, delegate(bool v)
            {
                r.Invert = v;
                _cfg.SaveDebounced();
                summary.Text = ReactorSummary(r, t);
            })));

            TextBlock hint = Hint(Strings.T("motion.invertHint"));
            hint.Margin = new Thickness(0, 2, 0, 0);
            box.Children.Add(hint);

            // Level meter: the row's envelope, not the raw FFT, so it matches what the card does.
            var meter = new Grid { Width = 180, Height = 4, HorizontalAlignment = HorizontalAlignment.Left };
            var track = new Border();
            track.CornerRadius = new CornerRadius(2);
            track.Background = new SolidColorBrush(Color.FromArgb(30, 255, 255, 255));
            meter.Children.Add(track);
            var fill = new Border();
            fill.CornerRadius = new CornerRadius(2);
            fill.HorizontalAlignment = HorizontalAlignment.Left;
            fill.Background = new SolidColorBrush(Color.FromArgb(200, 255, 255, 255));
            fill.Width = 2;
            meter.Children.Add(fill);
            var mr = new MotionMeter();
            mr.R = r; mr.Fill = fill; mr.Width = 180.0;
            _motionMeters.Add(mr);
            box.Children.Add(LineRow(Strings.T("reactor.meter"), meter));
            return box;
        }

        /// <summary>0..1 slider position on a log frequency axis (20 Hz - 16 kHz).</summary>
        static double FreqPos(double hz)
        {
            if (hz < 20.0) hz = 20.0;
            if (hz > 16000.0) hz = 16000.0;
            return Math.Log(hz / 20.0) / Math.Log(800.0);
        }

        static double FreqAt(double pos)
        {
            if (pos < 0.0) pos = 0.0;
            if (pos > 1.0) pos = 1.0;
            return 20.0 * Math.Pow(800.0, pos);
        }

        static string HzText(double hz)
        {
            return hz >= 1000.0 ? Num(hz / 1000.0, "0.##") + " kHz" : Num(hz, "0") + " Hz";
        }

        /// <summary>A log frequency slider. Dragging one edge pushes the other to keep >= 5 Hz.</summary>
        UIElement FreqRow(Reactor r, bool start, TextBlock read, Action sync)
        {
            read.MinWidth = 66;
            read.Margin = new Thickness(8, 0, 0, 0);
            read.VerticalAlignment = VerticalAlignment.Center;
            read.Text = HzText(start ? r.StartFreq : r.EndFreq);

            var wrap = new StackPanel { Orientation = Orientation.Horizontal };
            Grid slider = UiKit.Slider(_kit, 0.0, 1.0, FreqPos(start ? r.StartFreq : r.EndFreq), delegate(double pos)
            {
                double f = FreqAt(pos);
                double width = r.EndFreq - r.StartFreq;
                if (width < 5.0) width = 5.0;
                if (start)
                {
                    r.StartFreq = f;
                    // Carry the far edge instead of collapsing to a 5 Hz sliver: dragging
                    // one slider past the other keeps the band's width.
                    if (r.StartFreq > r.EndFreq - 5.0) r.EndFreq = Math.Min(16000.0, r.StartFreq + width);
                    if (r.EndFreq > 16000.0) { r.EndFreq = 16000.0; r.StartFreq = Math.Min(r.StartFreq, 15995.0); }
                }
                else
                {
                    r.EndFreq = f;
                    if (r.EndFreq < r.StartFreq + 5.0) r.StartFreq = Math.Max(20.0, r.EndFreq - width);
                    if (r.StartFreq < 20.0) { r.StartFreq = 20.0; r.EndFreq = Math.Max(r.EndFreq, 25.0); }
                }
                sync();
            });
            slider.MouseLeftButtonUp += delegate { _cfg.SaveDebounced(); };
            wrap.Children.Add(slider);
            wrap.Children.Add(read);
            return LineRow(Strings.T(start ? "reactor.startFreq" : "reactor.endFreq"), wrap);
        }

        /// <summary>Static log grid with the row's selected band painted on top.</summary>
        sealed class BandStrip : Canvas
        {
            readonly Reactor _r;
            readonly System.Windows.Shapes.Rectangle _fill;

            public BandStrip(Reactor r)
            {
                _r = r;
                Width = 264.0;
                Height = 46.0;
                ClipToBounds = true;
                Background = new SolidColorBrush(Color.FromRgb(24, 24, 28));
                _fill = new System.Windows.Shapes.Rectangle();
                _fill.Fill = new SolidColorBrush(Color.FromArgb(92, 86, 146, 255));
                _fill.Height = 46.0;
                Children.Add(_fill);

                double[] ticks = { 20.0, 50.0, 100.0, 200.0, 500.0, 1000.0, 2000.0, 4000.0, 8000.0, 16000.0 };
                string[] labels = { "20", "50", "100", "200", "500", "1k", "2k", "4k", "8k", "16k" };
                for (int i = 0; i < ticks.Length; i++)
                {
                    double x = XOf(ticks[i]);
                    var line = new System.Windows.Shapes.Rectangle();
                    line.Width = 1.0;
                    line.Height = 46.0;
                    line.Fill = new SolidColorBrush(Color.FromArgb(26, 255, 255, 255));
                    Canvas.SetLeft(line, x);
                    Children.Add(line);
                    if (i % 2 == 0)
                    {
                        TextBlock lab = Label(labels[i], 8, Color.FromArgb(110, 255, 255, 255), FontWeights.Normal);
                        Canvas.SetLeft(lab, Math.Min(236.0, x + 2.0));
                        Canvas.SetTop(lab, 30.0);
                        Children.Add(lab);
                    }
                }
                Refresh();
            }

            static double XOf(double hz)
            {
                return Math.Log(hz / 20.0) / Math.Log(800.0) * 264.0;
            }

            public void Refresh()
            {
                double lo = _r.StartFreq < 20.0 ? 20.0 : (_r.StartFreq > 16000.0 ? 16000.0 : _r.StartFreq);
                double hi = _r.EndFreq < lo + 5.0 ? lo + 5.0 : (_r.EndFreq > 16000.0 ? 16000.0 : _r.EndFreq);
                double x = XOf(lo);
                Canvas.SetLeft(_fill, x);
                _fill.Width = Math.Max(2.0, XOf(hi) - x);
            }
        }


        /// <summary>3x3 pivot picker. The chosen corner is where scale/rotation happen.</summary>
        UIElement AnchorRow(Reactor r)
        {
            var dots = new Grid { Width = 48.0, Height = 48.0, HorizontalAlignment = HorizontalAlignment.Left };
            for (int i = 0; i < 3; i++) dots.ColumnDefinitions.Add(new ColumnDefinition());
            for (int j = 0; j < 3; j++) dots.RowDefinitions.Add(new RowDefinition());

            var wrap = new StackPanel { Orientation = Orientation.Horizontal };
            var marks = new List<Border>();
            for (int j = 0; j < 3; j++)
            {
                for (int i = 0; i < 3; i++)
                {
                    double ox = i * 0.5, oy = j * 0.5;
                    bool on = Math.Abs(r.OriginX - ox) < 0.01 && Math.Abs(r.OriginY - oy) < 0.01;
                    var dot = new Border
                    {
                        Width = 10.0,
                        Height = 10.0,
                        Margin = new Thickness(3),
                        CornerRadius = new CornerRadius(5),
                        Background = new SolidColorBrush(on ? Color.FromRgb(246, 247, 249) : Color.FromArgb(60, 255, 255, 255)),
                        BorderBrush = new SolidColorBrush(Color.FromArgb((byte)(on ? 220 : 30), 255, 255, 255)),
                        BorderThickness = new Thickness(1),
                        Cursor = Cursors.Hand
                    };
                    Grid.SetColumn(dot, i);
                    Grid.SetRow(dot, j);
                    dots.Children.Add(dot);
                    marks.Add(dot);
                    dot.MouseLeftButtonUp += delegate
                    {
                        r.OriginX = ox;
                        r.OriginY = oy;
                        for (int k = 0; k < marks.Count; k++)
                        {
                            bool sel = k == marks.IndexOf(dot);
                            marks[k].Background = new SolidColorBrush(sel ? Color.FromRgb(246, 247, 249) : Color.FromArgb(60, 255, 255, 255));
                            marks[k].BorderBrush = new SolidColorBrush(Color.FromArgb((byte)(sel ? 220 : 30), 255, 255, 255));
                        }
                        _cfg.SaveDebounced();
                    };
                }
            }
            wrap.Children.Add(dots);
            TextBlock hint = Hint(Strings.T("reactor.originHint"));
            hint.MaxWidth = 420.0;
            hint.Margin = new Thickness(12, 0, 0, 0);
            hint.VerticalAlignment = VerticalAlignment.Center;
            wrap.Children.Add(hint);
            return LineRow(Strings.T("reactor.origin"), wrap);
        }

        void ApplyTargetDefaults(Reactor r, ReactorTarget t)
        {
            r.Target = t.Id;
            r.Base = t.Base;
            r.HasBase = true;
            if (t.Property == "offset") { r.Angle = 90.0; r.HasAngle = true; }
            r.Amount = t.DefaultAmount;
            r.Invert = t.DefaultInvert;
            r.Mode = "add";
        }

        // ---- small pieces --------------------------------------------------

        UIElement LineRow(string label, UIElement control)
        {
            var g = new Grid { Margin = new Thickness(0, 3, 0, 3) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            TextBlock l = Label(label, 11, TextDim, FontWeights.Normal);
            l.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(l, 0);
            g.Children.Add(l);
            FrameworkElement fe = control as FrameworkElement;
            if (fe != null)
            {
                fe.HorizontalAlignment = HorizontalAlignment.Left;
                fe.VerticalAlignment = VerticalAlignment.Center;
            }
            Grid.SetColumn(control, 1);
            g.Children.Add(control);
            return g;
        }

        /// <summary>A 200 px slider plus its live readout. Save only on mouse-up.</summary>
        UIElement SliderRow(string label, double min, double max, double value, double step,
                            Func<double, string> show, Action<double> apply, Action commit)
        {
            double v0 = Snap(value, step, min, max);
            var wrap = new StackPanel { Orientation = Orientation.Horizontal };
            TextBlock read = Label(show(v0), 11, TextDim, FontWeights.Normal);
            read.MinWidth = 66;
            read.Margin = new Thickness(8, 0, 0, 0);
            read.VerticalAlignment = VerticalAlignment.Center;

            Grid slider = UiKit.Slider(_kit, min, max, v0, delegate(double v)
            {
                double snapped = Snap(v, step, min, max);
                apply(snapped);
                read.Text = show(snapped);
            });
            slider.MouseLeftButtonUp += delegate { commit(); };
            wrap.Children.Add(slider);
            wrap.Children.Add(read);
            return LineRow(label, wrap);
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
