// ---------------------------------------------------------------------------
// MainWindow.cs
//
/// The control panel (640x480, four pages: home / look / lyrics / about) plus the
/// hand-rolled WPF widgets and motion primitives the rest of the UI shares. No XAML,
/// no third-party toolkit -- every control here is built in code.
// ---------------------------------------------------------------------------
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Markup;
using System.Windows.Shapes;
using System.Threading;
using System.Windows.Threading;

namespace Amc
{
    public partial class MainWindow
    {

        static TextBlock Label(string text, double size, Color color, FontWeight weight)
        {
            return new TextBlock
            {
                Text = text,
                FontSize = size,
                Foreground = new SolidColorBrush(color),
                FontWeight = weight,
                VerticalAlignment = VerticalAlignment.Center,
                FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI")
            };
        }

        TextBlock Body(string text, double size)
        {
            var t = Label(text, size, TextDim, FontWeights.Normal);
            t.TextWrapping = TextWrapping.Wrap;
            t.Margin = new Thickness(0, 0, 0, 14);
            return t;
        }

        /// <summary>
        /// Group heading. Every heading but the first on a page is preceded by a hairline, which is
        /// what actually separates "groups" visually on a dark surface -- spacing alone was mushy.
        /// </summary>
        /// <summary>Bare 1px divider, same weight as the one <see cref="Section"/> draws, for
        /// cases where two unrelated controls sit close together without a group heading.</summary>
        UIElement Rule()
        {
            var r = new Rectangle
            {
                Height = 1,
                Fill = new SolidColorBrush(Color.FromArgb(16, 255, 255, 255)),
                Margin = new Thickness(0, 16, 0, 12)
            };
            r.Tag = "rule";
            return r;
        }

        UIElement Section(string text)
        {
            var t = Label(text, 11, TextFaint, FontWeights.Normal);
            t.Margin = new Thickness(0, 12, 0, 6);
            // Tagged so PageFrame can regroup the page into cards without every call site
            // knowing about it.
            t.Tag = "section";
            if (_sectionCount++ == 0) return t;
            var box = new StackPanel();
            var rule = new Rectangle
            {
                Height = 1,
                Fill = new SolidColorBrush(Color.FromArgb(16, 255, 255, 255)),
                Margin = new Thickness(0, 14, 0, 0)
            };
            rule.Tag = "rule";
            box.Children.Add(rule);
            box.Children.Add(t);
            // Tag the wrapper too: the heading is what the card grouper keys on, and for every
            // heading but the first that wrapper is the element the page actually receives.
            box.Tag = "section";
            return box;
        }

        /// <summary>Page shell: big title, then the content. Gives every page a top edge.</summary>
        /// <summary>
        /// Re-groups a page into the kit's big frames: everything from one section heading up to
        /// the next becomes a rounded panel, so the page is a stack of cards instead of a run of
        /// hairlines. Preamble items (the board, its button row) stay outside, and pairing inside
        /// a card is still handled by <see cref="TwoColumn"/>.
        /// </summary>
        UIElement Cards(UIElement body)
        {
            StackPanel src = body as StackPanel;
            if (src == null) return body;

            var items = new System.Collections.Generic.List<UIElement>();
            foreach (UIElement child in src.Children) items.Add(child);
            src.Children.Clear();

            var dst = new StackPanel();
            var loose = new System.Collections.Generic.List<UIElement>();
            string title = null;
            var rows = new System.Collections.Generic.List<UIElement>();

            Action flush = delegate
            {
                if (title == null)
                {
                    for (int i = 0; i < loose.Count; i++) dst.Children.Add(loose[i]);
                    loose.Clear();
                    rows.Clear();
                    return;
                }

                if (rows.Count == 0) { title = null; return; }   // a heading with nothing under it
                var card = new Border();
                card.CornerRadius = new CornerRadius(10);
                card.Background = new SolidColorBrush(Color.FromArgb(255, 23, 23, 27));
                card.BorderBrush = new SolidColorBrush(Color.FromArgb(18, 255, 255, 255));
                card.BorderThickness = new Thickness(1);
                card.Padding = new Thickness(14, 12, 14, 8);
                card.Margin = new Thickness(0, 0, 0, 12);

                var inner = new StackPanel();
                var cap = Label(title, 11.5, TextDim, FontWeights.Normal);
                cap.Margin = new Thickness(0, 0, 0, 10);
                inner.Children.Add(cap);

                var box = new StackPanel();
                for (int i = 0; i < rows.Count; i++) box.Children.Add(rows[i]);
                rows.Clear();
                inner.Children.Add(TwoColumn(box));

                card.Child = inner;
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
                    if (head == null)
                    {
                        StackPanel sp = child as StackPanel;
                        if (sp != null)
                            foreach (UIElement ic in sp.Children)
                            {
                                TextBlock tb = ic as TextBlock;
                                if (tb != null) { head = tb; break; }
                            }
                    }
                    title = head == null ? "" : head.Text;
                    continue;
                }
                if (tag == "rule") continue;        // the card edge does that job now
                if (title == null) loose.Add(child);
                else rows.Add(child);
            }
            flush();
            return dst;
        }

        UIElement PageFrame(string key, UIElement body)
        {
            var box = new StackPanel();
            // The appearance tab is a shell around ten pages: its heading names the stop on
            // screen as well as the tab, so the stop's own caption underneath is not the only
            // thing telling you where you are.
            string heading = key == "look" && _lookPage == "color"
                ? _cpTitle
                : key == "look"
                ? Strings.T("nav.appearance") + " \u00b7 " + Strings.T(_lookPage)
                : key == "settings"
                    ? Strings.T("nav.settings") + " \u00b7 " + Strings.T(_settingsPage)
                    : Strings.T("nav." + key);
            var title = Label(heading, 17, TextMain, FontWeights.SemiBold);
            title.Margin = new Thickness(0, 0, 0, 12);
            box.Children.Add(title);
            box.Children.Add(Cards(body));
            return box;
        }

        /// <summary>
        /// Two controls per line wherever the section has room for it. Rows are tagged at creation and
        /// paired here in one pass, so every page gets the same rhythm without touching each call site.
        /// Wide rows (colour palettes) and anything that is not a row -- headings, hairlines, buttons,
        /// prose -- stay alone, which also means a pair never straddles a divider.
        /// </summary>
        UIElement TwoColumn(UIElement body)
        {
            StackPanel src = body as StackPanel;
            if (src == null) return body;
            var items = new System.Collections.Generic.List<UIElement>();
            foreach (UIElement child in src.Children) items.Add(child);
            src.Children.Clear();          // detach first: a child cannot have two logical parents
            var dst = new StackPanel();
            var pending = new System.Collections.Generic.List<FrameworkElement>();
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

        static void FlushPairs(StackPanel target, System.Collections.Generic.List<FrameworkElement> pending)
        {
            for (int i = 0; i < pending.Count; i += 2)
            {
                if (i + 1 >= pending.Count) { target.Children.Add(pending[i]); break; }
                var g = new Grid { Margin = new Thickness(0, 0, 0, 10) };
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

        /// <summary>Label above its control, matching the settings panel's stacked layout.</summary>
        FrameworkElement Row(string label, UIElement control)
        {
            return Row(label, control, false);
        }

        /// <summary>A row whose label is dimmer -- used for players that are merely placeholders.</summary>
        FrameworkElement Row(string label, UIElement control, bool muted)
        {
            var box = new StackPanel { Margin = new Thickness(0, 0, 0, 10), Tag = "row" };
            var l = Label(label, 11.5, muted ? TextFaint : TextDim, FontWeights.Normal);
            l.Margin = new Thickness(0, 0, 0, 3);
            box.Children.Add(l);
            if (control is FrameworkElement) ((FrameworkElement)control).HorizontalAlignment = HorizontalAlignment.Left;
            box.Children.Add(control);
            return box;
        }

        /// <summary>
        /// The kit ships its own palette; the look page has to keep this window's ramp, so the
        /// semantic tokens are re-pointed at the same colours the rest of the UI uses. Nothing but
        /// the control shapes should change when a page moves onto the kit.
        /// </summary>
        static UiTheme KitTheme()
        {
            UiTheme t = UiTheme.Dark();
            t.Window = Bg;
            t.Surface = NavBg;
            t.SurfaceAlt = Color.FromArgb(255, 28, 28, 32);
            t.Hover = Color.FromArgb(255, 36, 36, 41);
            t.Pressed = Color.FromArgb(255, 46, 46, 52);
            t.Border = Hair;
            t.BorderStrong = Color.FromArgb(52, 255, 255, 255);
            t.Text = TextMain;
            t.TextSecondary = Color.FromArgb(210, 224, 226, 230);
            t.TextTertiary = TextDim;
            t.Solid = Color.FromArgb(255, 236, 238, 242);
            t.SolidHover = Color.FromArgb(255, 255, 255, 255);
            t.SolidPressed = Color.FromArgb(255, 214, 217, 223);
            t.OnSolid = Color.FromRgb(20, 20, 22);
            t.Accent = t.Solid;
            t.AccentHover = t.SolidHover;
            t.OnAccent = t.OnSolid;
            t.AccentSoft = Color.FromArgb(26, 255, 255, 255);
            t.Danger = Color.FromArgb(255, 229, 72, 77);
            t.DangerInk = t.Danger;
            t.Track = Color.FromArgb(255, 62, 62, 70);
            t.TrackOn = t.Solid;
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

        /// <summary>One row of colour dots; the first dot means "use the built-in colour".</summary>
        /// <summary>Repaints the selection ring on a swatch row without rebuilding the page.</summary>
        static void RepaintDots(WrapPanel dots, string current)
        {
            foreach (UIElement child in dots.Children)
            {
                Border d = child as Border;
                if (d == null || d.Tag == null) continue;
                string v = d.Tag as string;
                bool on = string.Equals(v ?? "", current ?? "", StringComparison.OrdinalIgnoreCase);
                d.BorderThickness = new Thickness(on ? 2 : 1);
                d.BorderBrush = new SolidColorBrush(on
                    ? Color.FromArgb(255, 236, 238, 242)
                    : Color.FromArgb(40, 255, 255, 255));
            }
        }

        /// <summary>Nine quick swatches plus a "…" that opens the full-page colour picker
        /// (ColorPage) for anything the quick row does not cover. Alpha is offered only when
        /// <paramref name="alpha"/> is set, i.e. for fill-type colours (bar / bars / radial /
        /// panel / outline); the text colours stay opaque.</summary>
        FrameworkElement ColorRow(string label, string current, Action<string> apply)
        {
            return ColorRow(label, current, false, apply);
        }

        FrameworkElement ColorRow(string label, string current, bool alpha, Action<string> apply)
        {
            string sel0 = current ?? "";
            Color here;
            // The quick dots are always opaque, so the selected ring compares RGB only.
            Color? picked = (sel0.Length > 0 && TryHex(sel0, out here)) ? (Color?)Color.FromRgb(here.R, here.G, here.B) : null;
            var palette = new List<Color>();
            for (int i = 1; i < Swatches.Length; i++)   // [0] is the reset slot, the kit draws it
            {
                Color one;
                if (TryHex(Swatches[i], out one)) palette.Add(one);
            }
            WrapPanel dots = null;
            dots = UiKit.ColorSwatches(_kit, picked, palette.ToArray(),
                delegate(Color c) { string hex = "#" + c.ToString().Substring(3); apply(hex); PaintSwatches(dots, hex); },
                delegate { apply(""); PaintSwatches(dots, ""); },
                delegate { OpenColorPage(label, sel0, delegate(string v) { apply(v ?? ""); PaintSwatches(dots, v ?? ""); }, alpha); });
            return Row(label, dots);
        }

        /// <summary>
        /// Moves the selected ring without rebuilding the page: the row is built once per render, so
        /// a pick that only writes the config would leave the ring on the old dot until the next
        /// rebuild (切页 / 改语言 / 其它触发 RebuildAll 的操作)。
        /// </summary>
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
                dot.BorderBrush = on ? _kit.Brush(TextMain) : null;
            }
        }

        /// <summary>− value + stepper; every look value in this app uses the same one.</summary>
        UIElement Stepper(double value, double min, double max, double step, string fmt, Action<double> apply)
        {
            return UiKit.Stepper(_kit, value, min, max, step, fmt, apply);
        }

        Border Pill(string text, Action act, bool primary)
        {
            var kb = UiKit.Button(_kit, text, primary ? UiButtonKind.Primary : UiButtonKind.Ghost,
                                  delegate { try { act(); } catch { } });
            kb.Margin = new Thickness(0, 0, 8, 0);
            return kb;
        }

        /// <summary>A 42x22 switch, same shape as the settings panel uses.</summary>
        UIElement Toggle(bool on, Action<bool> apply)
        {
            return Toggle(on, apply, true);
        }

        UIElement Toggle(bool on, Action<bool> apply, bool enabled)
        {
            return UiKit.Switch(_kit, on, enabled, apply);
        }

        TextBlock Hint(string text)
        {
            var t = Label(text, 11, TextFaint, FontWeights.Normal);
            t.TextWrapping = TextWrapping.Wrap;
            t.Margin = new Thickness(0, 0, 0, 12);
            return t;
        }

        UIElement Segmented(string[] labels, int selected, Action<int> pick)
        {
            return UiKit.Segmented(_kit, labels, selected, pick);
        }

        /// <summary>Repaint a segmented row so the chosen pill is the lit one.</summary>
        static void SelectInRow(Panel row, int selected)
        {
            if (row == null) return;
            for (int i = 0; i < row.Children.Count; i++)
            {
                Border b = row.Children[i] as Border;
                if (b == null) continue;
                bool on = (i == selected);
                SolidColorBrush sb = b.Background as SolidColorBrush;
                if (sb != null)
                {
                    sb.Color = on ? Color.FromArgb(255, 236, 238, 242)
                                  : Color.FromArgb(20, 255, 255, 255);
                }
                TextBlock tb = b.Child as TextBlock;
                if (tb != null)
                {
                    tb.Foreground = on ? (Brush)new SolidColorBrush(Color.FromRgb(20, 20, 22))
                                       : new SolidColorBrush(TextDim);
                    tb.FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal;
                }
            }
        }

    }
}
