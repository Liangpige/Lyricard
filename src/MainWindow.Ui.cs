// ---------------------------------------------------------------------------
// MainWindow.Ui.cs
//
// Compatibility layer for the page builders that still speak the old form-helper
// vocabulary (Section / Row / Stepper / Pill / Cards). Those helpers now delegate
// to the studio kit and the warm-paper design, so the older appearance builders
// inherit the new look without rewriting their entire configuration code.
// ---------------------------------------------------------------------------
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Amc
{
    public partial class MainWindow
    {
        static TextBlock Label(string text, double size, Color color, FontWeight weight)
        {
            return StudioKit.Label(text, size, color, weight);
        }

        TextBlock Body(string text, double size)
        {
            var t = Label(text, size, TextDim, FontWeights.Normal);
            t.TextWrapping = TextWrapping.Wrap;
            t.LineHeight = Math.Max(16, size + 6);
            t.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            t.Margin = new Thickness(0, 0, 0, 10);
            return t;
        }

        UIElement Rule()
        {
            var r = new Rectangle
            {
                Height = 1,
                Fill = StudioKit.B(StudioPalette.Line),
                Margin = new Thickness(0, 10, 0, 10)
            };
            r.Tag = "rule";
            return r;
        }

        /// <summary>Group heading; Cards() turns it into the title of the next paper card.</summary>
        UIElement Section(string text)
        {
            var t = Label(text, 13, StudioPalette.Ink, FontWeights.SemiBold);
            t.Tag = "section";
            _sectionCount++;
            return t;
        }

        /// <summary>Wraps each group of old form rows in the studio's paper card and gives
        /// every group a small editorial index (01, 02, ...). Preamble items before the first
        /// heading (the board preview, for example) stay outside and span the sheet.</summary>
        UIElement Cards(UIElement body)
        {
            StackPanel src = body as StackPanel;
            if (src == null) return body;
            var items = new List<UIElement>();
            foreach (UIElement child in src.Children) items.Add(child);
            src.Children.Clear();

            var dst = new StackPanel();
            var loose = new List<UIElement>();
            var rows = new List<UIElement>();
            string title = null;
            int cardNo = 0;

            Action flush = delegate
            {
                if (title == null)
                {
                    for (int i = 0; i < loose.Count; i++) dst.Children.Add(loose[i]);
                    loose.Clear();
                    rows.Clear();
                    return;
                }
                if (rows.Count == 0) { title = null; rows.Clear(); return; }
                cardNo++;
                var inner = new StackPanel();
                var head = new Grid { Margin = new Thickness(0, 0, 0, 11) };
                head.ColumnDefinitions.Add(new ColumnDefinition());
                head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var titleRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                titleRow.Children.Add(StudioKit.Mark(StudioPalette.Accent));
                titleRow.Children.Add(StudioKit.Label(title, 13, StudioPalette.Ink, FontWeights.SemiBold));
                Grid.SetColumn(titleRow, 0);
                head.Children.Add(titleRow);
                var index = StudioKit.Label(cardNo.ToString("00", CultureInfo.InvariantCulture), 11.5,
                    StudioPalette.Faint, FontWeights.Bold, "Georgia");
                index.FontStyle = FontStyles.Italic;
                index.Opacity = 0.78;
                Grid.SetColumn(index, 1);
                head.Children.Add(index);
                inner.Children.Add(head);

                var box = new StackPanel();
                for (int i = 0; i < rows.Count; i++)
                {
                    FrameworkElement rfe = rows[i] as FrameworkElement;
                    if (rfe != null && (rfe.Tag as string) == "rule") continue;
                    box.Children.Add(rows[i]);
                }
                rows.Clear();
                inner.Children.Add(TwoColumn(box));
                var card = StudioKit.Card(inner, 17, 15);
                dst.Children.Add(card);
                title = null;
            };

            foreach (UIElement child in items)
            {
                FrameworkElement fe = child as FrameworkElement;
                string tag = fe == null ? null : fe.Tag as string;
                if (tag == "section")
                {
                    flush();
                    TextBlock head = child as TextBlock;
                    title = head == null ? "" : head.Text;
                    continue;
                }
                if (tag == "rule") continue;
                if (title == null) loose.Add(child);
                else rows.Add(child);
            }
            flush();
            return dst;
        }

        UIElement PageFrame(string key, UIElement body)
        {
            // The bespoke home / lyrics / about builders compose their own editorial layout.
            // Appearance, motion and settings still emit form groups, so those get the shared
            // paper-card grouping. ColorStop also emits groups and travels through this branch.
            if (key == "look" || key == "motion" || key == "settings") return Cards(body);
            return body;
        }

        /// <summary>Pairs tagged form rows into two columns. Wide things (colour palettes,
        /// hints, button bars, board previews) stay full-width so nothing gets cramped.</summary>
        UIElement TwoColumn(UIElement body)
        {
            StackPanel src = body as StackPanel;
            if (src == null) return body;
            var items = new List<UIElement>();
            foreach (UIElement child in src.Children) items.Add(child);
            src.Children.Clear();
            var dst = new StackPanel();
            var pending = new List<FrameworkElement>();
            foreach (UIElement child in items)
            {
                FrameworkElement fe = child as FrameworkElement;
                bool pair = fe != null && (fe.Tag as string) == "row";
                if (pair) { pending.Add(fe); continue; }
                FlushPairs(dst, pending);
                StackPanel inner = child as StackPanel;
                bool innerHasRows = false;
                if (inner != null && inner.Tag == null)
                {
                    foreach (UIElement ic in inner.Children)
                    {
                        FrameworkElement ife = ic as FrameworkElement;
                        if (ife != null && (ife.Tag as string) == "row") { innerHasRows = true; break; }
                    }
                }
                dst.Children.Add(innerHasRows ? TwoColumn(inner) : child);
            }
            FlushPairs(dst, pending);
            return dst;
        }

        static void FlushPairs(StackPanel target, List<FrameworkElement> pending)
        {
            for (int i = 0; i < pending.Count; i += 2)
            {
                if (i + 1 >= pending.Count)
                {
                    pending[i].Margin = new Thickness(0, 0, 0, 6);
                    target.Children.Add(pending[i]);
                    break;
                }
                var g = new Grid { Margin = new Thickness(0, 0, 0, 6) };
                g.ColumnDefinitions.Add(new ColumnDefinition());
                g.ColumnDefinitions.Add(new ColumnDefinition());
                FrameworkElement a = pending[i], b = pending[i + 1];
                a.Margin = new Thickness(0, 0, 10, 0);
                b.Margin = new Thickness(10, 0, 0, 0);
                Grid.SetColumn(a, 0);
                Grid.SetColumn(b, 1);
                g.Children.Add(a);
                g.Children.Add(b);
                target.Children.Add(g);
            }
            pending.Clear();
        }

        FrameworkElement Row(string label, UIElement control)
        {
            return Row(label, control, false);
        }

        /// <summary>A horizontal form row: label left, compact control right. The studio
        /// layout stays dense enough to pair two rows under one card.</summary>
        FrameworkElement Row(string label, UIElement control, bool muted)
        {
            var g = new Grid { Margin = new Thickness(0, 0, 0, 6), Tag = "row", MinHeight = 34 };
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var l = Label(label, 11.8, muted ? StudioPalette.Faint : StudioPalette.Ink, FontWeights.Normal);
            l.TextWrapping = TextWrapping.Wrap;
            l.Margin = new Thickness(0, 0, 10, 0);
            l.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(l, 0);
            g.Children.Add(l);
            FrameworkElement cf = control as FrameworkElement;
            if (cf != null)
            {
                cf.HorizontalAlignment = HorizontalAlignment.Right;
                cf.VerticalAlignment = VerticalAlignment.Center;
            }
            Grid.SetColumn(control, 1);
            g.Children.Add(control);
            return g;
        }

        /// <summary>Repoints the legacy theme's semantic tokens at the studio palette. It is
        /// still used by swatch wells, color picker wells and the custom scroll viewer.</summary>
        static UiTheme KitTheme()
        {
            UiTheme t = UiTheme.Dark();
            t.Window = StudioPalette.Paper;
            t.Surface = StudioPalette.Surface;
            t.SurfaceAlt = StudioPalette.SurfaceAlt;
            t.Hover = StudioPalette.SurfaceHover;
            t.Pressed = StudioPalette.TealPress;
            t.Border = StudioPalette.Line;
            t.BorderStrong = StudioPalette.LineStrong;
            t.Text = StudioPalette.Ink;
            t.TextSecondary = StudioPalette.Muted;
            t.TextTertiary = StudioPalette.Faint;
            t.Accent = StudioPalette.Teal;
            t.AccentHover = StudioPalette.Mix(StudioPalette.Teal, StudioPalette.OnAccent, 0.20);
            t.AccentSoft = StudioPalette.TealSoft;
            t.OnAccent = StudioPalette.OnAccent;
            t.Solid = StudioPalette.TealFill;
            t.SolidHover = StudioPalette.TealHover;
            t.SolidPressed = StudioPalette.TealPress;
            t.OnSolid = StudioPalette.OnAccent;
            t.Danger = StudioPalette.Danger;
            t.DangerInk = StudioPalette.Danger;
            t.Success = StudioPalette.Success;
            t.Warning = StudioPalette.Brass;
            t.Track = StudioPalette.TrackOff;
            t.TrackOn = StudioPalette.TealFill;
            t.RadiusCard = 15;
            t.RadiusControl = 10;
            return t;
        }

        static bool TryHex(string hex, out Color c)
        {
            c = Colors.White;
            if (string.IsNullOrEmpty(hex)) return false;
            string h = hex.TrimStart('#');
            if (h.Length == 6) h = "FF" + h;
            if (h.Length != 8) return false;
            try
            {
                c = Color.FromArgb(
                    Convert.ToByte(h.Substring(0, 2), 16),
                    Convert.ToByte(h.Substring(2, 2), 16),
                    Convert.ToByte(h.Substring(4, 2), 16),
                    Convert.ToByte(h.Substring(6, 2), 16));
                return true;
            }
            catch { return false; }
        }

        static void RepaintDots(WrapPanel dots, string current)
        {
            foreach (UIElement child in dots.Children)
            {
                Border d = child as Border;
                if (d == null || d.Tag == null) continue;
                string v = d.Tag as string;
                bool on = string.Equals(v ?? "", current ?? "", StringComparison.OrdinalIgnoreCase);
                d.BorderThickness = new Thickness(on ? 2 : 1);
                d.BorderBrush = new SolidColorBrush(on ? StudioPalette.Ink : StudioPalette.Line);
            }
        }

        FrameworkElement ColorRow(string label, string current, Action<string> apply)
        {
            return ColorRow(label, current, false, apply);
        }

        /// <summary>A full-width colour line: small label above a row of breathing dots.
        /// The custom swatches still come from the shared UiKit picker so the inline and
        /// full-page colour experiences stay identical.</summary>
        FrameworkElement ColorRow(string label, string current, bool alpha, Action<string> apply)
        {
            string sel0 = current ?? "";
            Color here;
            Color? picked = (sel0.Length > 0 && TryHex(sel0, out here)) ? (Color?)Color.FromRgb(here.R, here.G, here.B) : null;
            var palette = new List<Color>();
            for (int i = 1; i < Swatches.Length; i++)
            {
                Color one;
                if (TryHex(Swatches[i], out one)) palette.Add(one);
            }
            WrapPanel dots = null;
            dots = UiKit.ColorSwatches(_kit, picked, palette.ToArray(),
                delegate(Color c) { string hex = "#" + c.ToString().Substring(3); apply(hex); PaintSwatches(dots, hex); },
                delegate { apply(""); PaintSwatches(dots, ""); },
                delegate { OpenColorPage(label, sel0, delegate(string v) { apply(v ?? ""); PaintSwatches(dots, v ?? ""); }, alpha); });
            var box = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
            var cap = Label(label, 11.2, StudioPalette.Muted, FontWeights.Normal);
            cap.Margin = new Thickness(0, 0, 0, 5);
            box.Children.Add(cap);
            dots.HorizontalAlignment = HorizontalAlignment.Left;
            box.Children.Add(dots);
            return box;
        }

        void PaintSwatches(WrapPanel row, string value)
        {
            if (row == null) return;
            Color want = Colors.Transparent;
            bool has = value != null && value.Length > 0 && TryHex(value, out want);
            foreach (UIElement el in row.Children)
            {
                Border dot = el as Border;
                if (dot == null || !(dot.Tag is Color)) continue;
                bool on = has && ((Color)dot.Tag) == want;
                dot.BorderThickness = new Thickness(on ? 2 : 0);
                dot.BorderBrush = on ? _kit.Brush(StudioPalette.Ink) : null;
            }
        }

        UIElement Stepper(double value, double min, double max, double step, string fmt, Action<double> apply)
        {
            return StudioKit.Stepper(value, min, max, step, fmt, apply);
        }

        Border Pill(string text, Action act, bool primary)
        {
            var kb = StudioKit.Button(text, act, primary ? "primary" : "soft");
            kb.Margin = new Thickness(0, 0, 8, 0);
            return kb;
        }

        UIElement Toggle(bool on, Action<bool> apply)
        {
            return Toggle(on, apply, true);
        }

        UIElement Toggle(bool on, Action<bool> apply, bool enabled)
        {
            return StudioKit.Toggle(on, apply, enabled);
        }

        TextBlock Hint(string text)
        {
            var t = StudioKit.Hint(text);
            t.Margin = new Thickness(0, 0, 0, 8);
            return t;
        }

        UIElement Segmented(string[] labels, int selected, Action<int> pick)
        {
            return StudioKit.Segmented(labels, selected, pick);
        }
    }
}
