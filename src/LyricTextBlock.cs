// ---------------------------------------------------------------------------
// LyricTextBlock.cs
//
// Opt-in vector-outline rendering for lyric lines. WPF lays text out with
// fractional font metrics but rasterises glyphs with pixel hinting. While a
// TranslateTransform is animating, the compositor resamples the text and it can
// look softer; when the animation ends the glyphs snap back by a fraction of a
// pixel, which reads as the lyric jumping at the end of a line transition.
// Drawing the glyph geometry instead keeps the same edges at rest and in motion,
// at the cost of slightly softer strokes. The switch therefore defaults off and
// is used only by the two lyric elements, never by title/artist.
//
// A real TextBlock stays inside the wrapper: it remains the single source of
// layout (measuring, trimming, wrapping, alignment, LineHeight and the pan
// width). Only the painting is replaced when Outline is true.
// ---------------------------------------------------------------------------
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace Amc
{
    /// <summary>
    /// Drop-in replacement for the lyric TextBlock. Off: the inner TextBlock paints
    /// exactly as before. On: the inner TextBlock stays measured/layouted but hidden,
    /// and a sibling layer paints FormattedText.BuildGeometry outlines instead.
    /// </summary>
    public class LyricTextBlock : Grid
    {
        readonly TextBlock _text;
        readonly LyricOutlineLayer _layer;
        bool _outline;

        public LyricTextBlock()
        {
            _text = new TextBlock
            {
                Margin = new Thickness(0),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Top
            };
            _layer = new LyricOutlineLayer(this)
            {
                IsHitTestVisible = false,
                Visibility = Visibility.Collapsed,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch
            };
            Children.Add(_text);
            Children.Add(_layer);
            SizeChanged += delegate { _layer.InvalidateVisual(); };
        }

        internal TextBlock SourceText { get { return _text; } }

        /// <summary>When true the text is painted as vector outlines (same look in motion and at rest).</summary>
        public bool Outline
        {
            get { return _outline; }
            set
            {
                if (_outline == value) return;
                _outline = value;
                // Hidden (not Collapsed): the TextBlock must keep driving layout.
                _text.Visibility = value ? Visibility.Hidden : Visibility.Visible;
                _layer.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
                _layer.InvalidateVisual();
            }
        }

        public string Text
        {
            get { return _text.Text; }
            set { _text.Text = value; InvalidateOutline(); }
        }

        public InlineCollection Inlines { get { return _text.Inlines; } }

        public double FontSize
        {
            get { return _text.FontSize; }
            set { _text.FontSize = value; InvalidateOutline(); }
        }

        public FontWeight FontWeight
        {
            get { return _text.FontWeight; }
            set { _text.FontWeight = value; InvalidateOutline(); }
        }

        public FontFamily FontFamily
        {
            get { return _text.FontFamily; }
            set { _text.FontFamily = value; InvalidateOutline(); }
        }

        public Brush Foreground
        {
            get { return _text.Foreground; }
            set { _text.Foreground = value; InvalidateOutline(); }
        }

        public TextTrimming TextTrimming
        {
            get { return _text.TextTrimming; }
            set { _text.TextTrimming = value; InvalidateOutline(); }
        }

        public TextWrapping TextWrapping
        {
            get { return _text.TextWrapping; }
            set { _text.TextWrapping = value; InvalidateOutline(); }
        }

        public TextAlignment TextAlignment
        {
            get { return _text.TextAlignment; }
            set { _text.TextAlignment = value; InvalidateOutline(); }
        }

        public double LineHeight
        {
            get { return _text.LineHeight; }
            set { _text.LineHeight = value; InvalidateOutline(); }
        }

        public LineStackingStrategy LineStackingStrategy
        {
            get { return _text.LineStackingStrategy; }
            set { _text.LineStackingStrategy = value; InvalidateOutline(); }
        }

        /// <summary>Call after mutating Inlines or a Run's properties directly (adding runs,
        /// word-highlight foreground swaps): those changes bypass the wrapper's property setters.</summary>
        public void InvalidateOutline()
        {
            if (_layer != null) _layer.InvalidateVisual();
        }

        protected override Size MeasureOverride(Size availableSize)
        {
            // A TextBlock with an explicit Width trims/wraps at that width even when a
            // Canvas measures it with infinity. Mirror that: the inner block is measured
            // with the wrapper's Width when one is set.
            double w = availableSize.Width;
            if (!double.IsNaN(Width)) w = Width;
            else if (!double.IsNaN(MaxWidth) && w > MaxWidth) w = MaxWidth;
            _text.Measure(new Size(w, availableSize.Height));
            _layer.Measure(availableSize);
            return _text.DesiredSize;
        }

        sealed class LyricOutlineLayer : FrameworkElement
        {
            readonly LyricTextBlock _owner;
            double _lastPpd = -1;

            public LyricOutlineLayer(LyricTextBlock owner)
            {
                _owner = owner;
                // Never snap the outline layer to whole device pixels: that would bring
                // the same end-of-animation jump back, just in a different place.
                SnapsToDevicePixels = false;
                UseLayoutRounding = false;
            }

            sealed class TextStyle
            {
                public double Size;
                public FontWeight Weight;
                public FontFamily Family;
                public Brush Brush;
            }

            sealed class RunBox
            {
                public string Text;
                public TextStyle Style;
            }

            sealed class LineBox
            {
                public readonly List<RunBox> Runs = new List<RunBox>();
            }

            static object Local(TextElement element, DependencyProperty property)
            {
                return element.ReadLocalValue(property);
            }

            static TextStyle StyleFor(TextElement element, TextStyle fallback)
            {
                var s = new TextStyle();
                object v = Local(element, TextElement.FontSizeProperty);
                s.Size = v == DependencyProperty.UnsetValue ? fallback.Size : (double)v;
                v = Local(element, TextElement.FontWeightProperty);
                s.Weight = v == DependencyProperty.UnsetValue ? fallback.Weight : (FontWeight)v;
                v = Local(element, TextElement.FontFamilyProperty);
                s.Family = v == DependencyProperty.UnsetValue ? fallback.Family : (FontFamily)v;
                v = Local(element, TextElement.ForegroundProperty);
                s.Brush = (v == DependencyProperty.UnsetValue || v == null) ? fallback.Brush : (Brush)v;
                return s;
            }

            static void AddText(string text, TextStyle style, List<LineBox> lines, ref LineBox current)
            {
                if (string.IsNullOrEmpty(text)) return;
                int start = 0;
                for (int i = 0; i < text.Length; i++)
                {
                    char ch = text[i];
                    if (ch != '\r' && ch != '\n') continue;
                    if (start < i) AddRun(text.Substring(start, i - start), style, current);
                    if (ch == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                    current = new LineBox();
                    lines.Add(current);
                    start = i + 1;
                }
                if (start < text.Length) AddRun(text.Substring(start), style, current);
            }

            static void AddRun(string text, TextStyle style, LineBox line)
            {
                if (text.Length == 0) return;
                var run = new RunBox();
                run.Text = text;
                run.Style = style;
                line.Runs.Add(run);
            }

            static void Collect(InlineCollection source, TextStyle parent, List<LineBox> lines, ref LineBox current)
            {
                foreach (Inline inline in source)
                {
                    var lineBreak = inline as LineBreak;
                    if (lineBreak != null)
                    {
                        current = new LineBox();
                        lines.Add(current);
                        continue;
                    }
                    var run = inline as Run;
                    if (run != null)
                    {
                        AddText(run.Text, StyleFor(run, parent), lines, ref current);
                        continue;
                    }
                    var span = inline as Span;
                    if (span != null)
                        Collect(span.Inlines, StyleFor(span, parent), lines, ref current);
                }
            }

            static List<LineBox> BuildLines(TextBlock tb, TextStyle baseStyle)
            {
                var lines = new List<LineBox>();
                var current = new LineBox();
                lines.Add(current);
                if (tb.Inlines.Count > 0)
                {
                    Collect(tb.Inlines, baseStyle, lines, ref current);
                }
                else if (!string.IsNullOrEmpty(tb.Text))
                {
                    AddText(tb.Text, baseStyle, lines, ref current);
                }
                return lines;
            }

            protected override void OnRender(DrawingContext dc)
            {
                // The card always formats lyrics as NoWrap. Explicit LineBreak rows are
                // handled below as separate lines; wrapping is deliberately not emulated.
                TextBlock tb = _owner.SourceText;
                if (tb == null || tb.ActualWidth <= 0.0) return;
                var baseStyle = new TextStyle
                {
                    Size = tb.FontSize > 0 ? tb.FontSize : 15.0,
                    Weight = tb.FontWeight,
                    Family = tb.FontFamily,
                    Brush = tb.Foreground != null ? tb.Foreground : Brushes.White
                };
                double ppd = 1.0;
                try { ppd = VisualTreeHelper.GetDpi(this).PixelsPerDip; }
                catch { ppd = 1.0; }
                _lastPpd = ppd;
                TextFormattingMode mode = TextOptions.GetTextFormattingMode(tb);
                List<LineBox> lines = BuildLines(tb, baseStyle);

                double lh = tb.LineHeight;
                bool block = tb.LineStackingStrategy == LineStackingStrategy.BlockLineHeight
                             && !double.IsNaN(lh) && lh > 0.0;
                double y = 0.0;
                double boxW = tb.ActualWidth;
                for (int li = 0; li < lines.Count; li++)
                {
                    LineBox line = lines[li];
                    string full = "";
                    for (int i = 0; i < line.Runs.Count; i++) full += line.Runs[i].Text;
                    var typeface = new Typeface(baseStyle.Family, FontStyles.Normal, baseStyle.Weight, FontStretches.Normal);
                    var ft = new FormattedText(full, CultureInfo.CurrentCulture, tb.FlowDirection,
                        typeface, baseStyle.Size, baseStyle.Brush, null, mode, ppd);
                    int pos = 0;
                    for (int i = 0; i < line.Runs.Count; i++)
                    {
                        RunBox rb = line.Runs[i];
                        int len = rb.Text.Length;
                        if (len <= 0) continue;
                        ft.SetFontFamily(rb.Style.Family, pos, len);
                        ft.SetFontSize(rb.Style.Size, pos, len);
                        ft.SetFontWeight(rb.Style.Weight, pos, len);
                        if (rb.Style.Brush != null) ft.SetForegroundBrush(rb.Style.Brush, pos, len);
                        pos += len;
                    }
                    if (boxW > 0.5)
                    {
                        // MaxTextWidth is also what makes centre/right alignment work; for
                        // plain left-aligned unclipped text leave the line unconstrained so
                        // it never gets truncated here (the host clips, as TextBlock did).
                        if (tb.TextTrimming != TextTrimming.None || tb.TextAlignment != TextAlignment.Left)
                            ft.MaxTextWidth = boxW;
                    }
                    ft.TextAlignment = tb.TextAlignment;
                    if (tb.TextTrimming != TextTrimming.None) ft.Trimming = tb.TextTrimming;
                    // NoWrap: one explicit LineBreak row is one FormattedText line.
                    ft.MaxLineCount = 1;

                    double advance = block ? lh : ft.Height;
                    double top = block ? y + (lh - ft.Height) * 0.5 : y;
                    if (full.Length > 0)
                    {
                        var origin = new Point(0, top);
                        Geometry geo = ft.BuildGeometry(origin);
                        if (geo != null)
                            DrawLine(dc, ft, geo, origin, line, baseStyle, y, advance, block);
                    }
                    y += advance;
                }
            }

            void DrawLine(DrawingContext dc, FormattedText ft, Geometry geo, Point origin,
                          LineBox line, TextStyle baseStyle, double lineTop, double lineBoxH, bool block)
            {
                Brush baseBrush = baseStyle.Brush;
                for (int i = line.Runs.Count - 1; i >= 0; i--)
                {
                    RunBox rb = line.Runs[i];
                    if (rb.Text.Length > 0 && rb.Style.Brush != null)
                    {
                        baseBrush = rb.Style.Brush;
                        break;
                    }
                }
                // Painting the whole line with the last run's colour covers the ellipsis
                // (and anything else the range clip might miss) with the natural colour.
                dc.DrawGeometry(baseBrush, null, geo);
                int count = 0;
                for (int i = 0; i < line.Runs.Count; i++) if (line.Runs[i].Text.Length > 0) count++;
                if (count <= 1) return;

                // Repaint each run's glyphs clipped to that run's horizontal highlight
                // box. The glyph outlines still come from the single shaped line, so
                // kerning/shaping across the whole line is preserved.
                int pos = 0;
                double clipTop = block ? lineTop : origin.Y - 2.0;
                double clipH = block ? lineBoxH : ft.Height + 4.0;
                for (int i = 0; i < line.Runs.Count; i++)
                {
                    RunBox rb = line.Runs[i];
                    int len = rb.Text.Length;
                    if (len <= 0) continue;
                    Geometry highlight = ft.BuildHighlightGeometry(origin, pos, len);
                    pos += len;
                    if (highlight == null || rb.Style.Brush == null) continue;
                    Rect b = highlight.Bounds;
                    if (b.Width <= 0.01) continue;
                    var clip = new RectangleGeometry(new Rect(b.Left - 0.35, clipTop, b.Width + 0.7, clipH));
                    dc.PushClip(clip);
                    dc.DrawGeometry(rb.Style.Brush, null, geo);
                    dc.Pop();
                }
            }
        }
    }
}
