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



        FrameworkElement[] AdaptPairRows(string lightLabel, string light, Action<string> setLight, string darkLabel, string dark, Action<string> setDark, bool alpha = false)
        {
            return new FrameworkElement[]
            {
                ColorRow(lightLabel, light, alpha, delegate(string v) { setLight(v); _cfg.SaveDebounced(); _card.ApplyLook(); }),
                ColorRow(darkLabel, dark, alpha, delegate(string v) { setDark(v); _cfg.SaveDebounced(); _card.ApplyLook(); })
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
    }
}
