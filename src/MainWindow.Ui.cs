// ---------------------------------------------------------------------------
// MainWindow.Ui.cs
//
// Form composition for the page builders that speak the Section / Row / Stepper /
// Pill vocabulary. Cards() turns those flat instructions into compact grouped
// surfaces, and Row() keeps every label beside its own control instead of pushing
// the two to opposite ends of the page. Values live in config / StudioPalette;
// the builders do not need to know about either the grouping or the spacing.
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

        /// <summary>Turns form rows into a short stack of quiet surfaces. Each section is one
        /// group: the title is stronger than its row labels, a small celadon tick makes the
        /// title scannable, and the panel edge says where the group ends. Inside a group,
        /// neighbouring fields share a line when both fit the fixed half-column; wider
        /// controls keep the full width. A hint directly after a field travels with it.
        /// Leading rows without a Section become one untitled panel; other preamble items
        /// (the board preview and its buttons) stay outside and span the sheet.</summary>
        UIElement Cards(UIElement body)
        {
            StackPanel src = body as StackPanel;
            if (src == null) return body;
            var items = new List<UIElement>();
            foreach (UIElement child in src.Children) items.Add(child);
            src.Children.Clear();

            var dst = new StackPanel();
            var rows = new List<UIElement>();
            string title = null;

            Action flush = delegate
            {
                if (rows.Count == 0) { title = null; return; }
                var content = new StackPanel();
                if (!string.IsNullOrEmpty(title))
                {
                    var head = new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        Margin = new Thickness(0, 0, 0, 8)
                    };
                    head.Children.Add(new Border
                    {
                        Width = 3,
                        Height = 11,
                        CornerRadius = new CornerRadius(2),
                        Background = StudioKit.B(StudioPalette.Teal),
                        VerticalAlignment = VerticalAlignment.Center,
                        Margin = new Thickness(0, 0, 8, 0)
                    });
                    head.Children.Add(StudioKit.Label(title, 12.4, StudioPalette.Ink, FontWeights.SemiBold));
                    content.Children.Add(head);
                }
                // Keep a field's own note beside it, so pairing two fields does not leave
                // the note stranded under the wrong column. Unrelated wide blocks end it.
                var fields = new List<FrameworkElement>();
                StackPanel field = null;
                for (int i = 0; i < rows.Count; i++)
                {
                    FrameworkElement rfe = rows[i] as FrameworkElement;
                    if (rfe == null) continue;
                    string rowTag = rfe.Tag as string;
                    if (rowTag == "rule") continue;
                    if (rowTag == "row")
                    {
                        field = new StackPanel { Tag = "formField" };
                        field.Children.Add(rfe);
                        fields.Add(field);
                    }
                    else if (field != null && rowTag == "studioHint")
                    {
                        rfe.MaxWidth = FormColumnW;
                        rfe.HorizontalAlignment = HorizontalAlignment.Left;
                        field.Children.Add(rfe);
                    }
                    else
                    {
                        field = null;
                        fields.Add(rfe);
                    }
                }
                FrameworkElement waiting = null;
                for (int i = 0; i < fields.Count; i++)
                {
                    FrameworkElement candidate = fields[i];
                    bool isField = (candidate.Tag as string) == "formField";
                    bool fitsHalf = false;
                    if (isField)
                    {
                        // Measure the real label + control, not a guess from the caption.
                        candidate.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                        fitsHalf = candidate.DesiredSize.Width <= FormColumnW + 0.5;
                        // A full-row field has the whole inner width for its note; letting
                        // the note wrap at half width left the other half visibly empty.
                        if (!fitsHalf) WidenNotes(candidate, FormFullW);
                    }
                    if (!fitsHalf)
                    {
                        if (waiting != null) { WidenNotes(waiting, FormFullW); content.Children.Add(waiting); waiting = null; }
                        content.Children.Add(candidate);
                    }
                    else if (waiting == null) waiting = candidate;
                    else
                    {
                        content.Children.Add(FormPair(waiting, candidate));
                        waiting = null;
                    }
                }
                if (waiting != null) { WidenNotes(waiting, FormFullW); content.Children.Add(waiting); }
                dst.Children.Add(new Border
                {
                    Background = StudioKit.B(StudioPalette.Surface),
                    BorderBrush = StudioKit.B(StudioPalette.Line),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(12),
                    Padding = new Thickness(16, 13, 16, 12),
                    Margin = new Thickness(0, 0, 0, 10),
                    Child = content
                });
                rows.Clear();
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
                if (title == null && tag != "row" && rows.Count == 0)
                {
                    // A run of rows before the first heading is already a group (title /
                    // artist / spectrum start that way). Anything else is page preamble.
                    // Once that first row has appeared, later hints and custom sub-rows
                    // belong to the same panel rather than floating below it.
                    flush();
                    dst.Children.Add(child);
                }
                else rows.Add(child);
            }
            flush();
            return dst;
        }

        // The surface's inner width is fixed: 800 - 168 sidebar - 52 gutter - 2 border
        // - 32 padding = 546 DIP. Two 263 DIP columns plus an 18 DIP channel use 544 of
        // it. These are DIPs, so DPI changes do not change the decision; only a field
        // that truly measures wider goes full row.
        const double FormColumnW = 263.0;
        const double FormColumnGap = 18.0;
        const double FormFullW = FormColumnW * 2 + FormColumnGap;

        /// <summary>Give the notes of an unpaired field the whole line to breathe.
        /// The label/control row itself keeps its compact, left-aligned size.</summary>
        static void WidenNotes(FrameworkElement candidate, double width)
        {
            StackPanel panel = candidate as StackPanel;
            if (panel == null) return;
            for (int h = 1; h < panel.Children.Count; h++)
            {
                FrameworkElement note = panel.Children[h] as FrameworkElement;
                if (note != null) note.MaxWidth = width;
            }
        }

        static UIElement FormPair(FrameworkElement left, FrameworkElement right)
        {
            var g = new Grid { Tag = "formPair" };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(FormColumnW) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(FormColumnGap) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(FormColumnW) });
            Grid.SetColumn(left, 0);
            Grid.SetColumn(right, 2);
            g.Children.Add(left);
            g.Children.Add(right);
            return g;
        }

        UIElement PageFrame(string key, UIElement body)
        {
            // The bespoke home / lyrics / about builders compose their own editorial layout.
            // Appearance, motion and settings still emit form groups, so those get the shared
            // paper-card grouping. ColorStop also emits groups and travels through this branch.
            if (key == "look" || key == "motion" || key == "settings") return Cards(body);
            return body;
        }

        FrameworkElement Row(string label, UIElement control)
        {
            return Row(label, control, false);
        }

        /// <summary>A compact inline form row: the label and its own control share a
        /// left-aligned cluster, never opposite edges of the page. Cards() measures this
        /// natural width to decide whether the field can share a line with its neighbour.</summary>
        FrameworkElement Row(string label, UIElement control, bool muted)
        {
            var g = new Grid { Margin = new Thickness(0, 0, 0, 5), Tag = "row", MinHeight = 32 };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var l = Label(label, 11.8, muted ? StudioPalette.Faint : StudioPalette.Muted, FontWeights.Normal);
            l.TextWrapping = TextWrapping.Wrap;
            l.MaxWidth = 190;
            l.Margin = new Thickness(0, 0, 12, 0);
            l.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(l, 0);
            g.Children.Add(l);
            FrameworkElement cf = control as FrameworkElement;
            if (cf != null)
            {
                cf.HorizontalAlignment = HorizontalAlignment.Left;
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

        /// <summary>Colour belongs on the same line as its name: the swatches start right
        /// after the label. The swatch strip is usually wider than a half column, so
        /// Cards() naturally gives it a whole line. The custom swatches still come from
        /// the shared UiKit picker so the inline and full-page colour experiences match.</summary>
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
            var g = new Grid { Margin = new Thickness(0, 0, 0, 5), Tag = "row", MinHeight = 32 };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var cap = Label(label, 11.8, StudioPalette.Muted, FontWeights.Normal);
            cap.TextWrapping = TextWrapping.Wrap;
            cap.MaxWidth = 190;
            cap.Margin = new Thickness(0, 0, 12, 0);
            cap.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(cap, 0);
            g.Children.Add(cap);
            dots.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(dots, 1);
            g.Children.Add(dots);
            return g;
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
