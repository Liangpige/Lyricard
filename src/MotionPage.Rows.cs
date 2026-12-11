// ---------------------------------------------------------------------------
// MotionPage.Rows.cs  ·  trigger and feel bodies of one reactor row.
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

            box.Children.Add(LineRow(Strings.T("reactor.trigger"), Segmented(
                new[] { Strings.T("reactor.trigger.continuous"), Strings.T("reactor.trigger.beat") },
                r.Beat ? 1 : 0, delegate(int i)
                {
                    bool beat = i == 1;
                    if (beat != r.Beat)
                    {
                        r.Beat = beat;
                        LyricsService.Log("reactor trigger " + (beat ? "beat" : "level"));
                        if (beat)
                        {
                            // A beat row is punched, not breathed: fast attack, short fall, and a
                            // threshold that is a real rise above the running average.
                            if (r.Attack > 0.05) r.Attack = 0.008;
                            if (r.Release < 0.08 || r.Release > 0.6) r.Release = 0.16;
                            // In level mode Threshold is "how loud before it moves" and usually
                            // sits near 0; in beat mode it is "how far above the running average
                            // counts as a kick", where 0 would fire on every frame.
                            r.Threshold = 0.35;
                        }
                        _cfg.SaveDebounced();
                    }
                    RebuildAll();
                })));
            if (r.Beat)
            {
                TextBlock beatHint = Hint(Strings.T("reactor.trigger.hint"));
                beatHint.Margin = new Thickness(0, 4, 0, 0);
                box.Children.Add(beatHint);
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
            var propRow = LineRow(Strings.T("reactor.prop"), Segmented(propLabels, pi, delegate(int i)
            {
                ApplyTargetDefaults(r, props[i]);
                _cfg.SaveDebounced();
                RebuildAll();
            }));
            // Multi-target entry point. Sits on the same line so a row that drives three
            // properties still reads as one line of prose in the panel.
            Reactor rowRef = r;
            var more = Pill(Strings.T("reactor.targets.btn"), delegate
            {
                ReactorTargetsWindow.Open(this, _cfg, rowRef, RebuildAll);
            }, false);
            more.VerticalAlignment = VerticalAlignment.Center;
            more.Margin = new Thickness(12, 0, 0, 0);
            int extra = ReactorCatalog.ExtraCount(r);
            var moreText = new TextBlock
            {
                Text = extra > 0 ? Strings.F("reactor.targets.more", extra.ToString(CultureInfo.InvariantCulture)) : "",
                Foreground = new SolidColorBrush(TextDim),
                FontSize = 11,
                Margin = new Thickness(8, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            var propHost = new StackPanel { Orientation = Orientation.Horizontal };
            propHost.Children.Add(propRow);
            propHost.Children.Add(more);
            propHost.Children.Add(moreText);
            box.Children.Add(propHost);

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

            // Colour of the wash. Only the flash rows care; the picker writes the single
            // FlashColor key that CardWindow reads when it paints the overlay.
            if (t.Property == "flash")
            {
                box.Children.Add(ColorRow(Strings.T("reactor.flashcolor"), _cfg.FlashColor,
                    delegate(string hex)
                    {
                        _cfg.FlashColor = hex ?? "";
                        _card.ApplyLook();
                        _cfg.SaveDebounced();
                    }));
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

    }
}
