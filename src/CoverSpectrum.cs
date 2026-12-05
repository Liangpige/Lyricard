using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Amc
{
    /// <summary>
    /// A radial spectrum that lives around the cover. It is not a layout module: the host is a
    /// child of the cover's Grid, so the matrix's cover offsets/scales/rotations carry it along
    /// for free. The 32 log bands are mirrored left/right, which keeps the ring symmetric.
    /// </summary>
    public sealed class CoverSpectrum
    {
        public const int BandCount = 32;

        readonly Canvas _host;
        readonly Line[] _lines;
        readonly double[] _env;
        readonly SolidColorBrush _brush;
        double _side = 96.0;
        double _hostSide = 96.0;
        double _margin = 0.0;
        double _gap = 6.0;
        double _length = 26.0;
        double _minLength = 1.5;
        double _gain = 1.0;
        double _thick = 2.0;
        bool _on;
        bool _followSpin = true;
        bool _inside;
        bool _square;
        string _edge = "top";
        string _dualSym = "mirror";
        bool _reverse;
        string _mode = "mirror";
        double _spin;
        readonly RotateTransform _rotate;
        long _last;

        public CoverSpectrum()
        {
            _host = new Canvas
            {
                IsHitTestVisible = false,
                ClipToBounds = false,
                Visibility = Visibility.Collapsed,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            _rotate = new RotateTransform(0.0, 48.0, 48.0);
            _host.RenderTransform = _rotate;
            _lines = new Line[BandCount * 2];
            _env = new double[BandCount * 2];
            _brush = new SolidColorBrush(Color.FromArgb(255, 201, 204, 210));
            for (int i = 0; i < _lines.Length; i++)
            {
                Line ln = new Line
                {
                    Stroke = _brush,
                    StrokeThickness = 2.0,
                    StrokeStartLineCap = PenLineCap.Flat,
                    StrokeEndLineCap = PenLineCap.Flat,
                    IsHitTestVisible = false
                };
                _host.Children.Add(ln);
                _lines[i] = ln;
            }
            _last = Stopwatch.GetTimestamp();
        }

        public Canvas Host { get { return _host; } }

        /// <summary>Recolours the existing lines without rebuilding them.</summary>
        public void SetColor(string hex)
        {
            Color c = ParseColor(hex);
            if (_brush.Color != c) _brush.Color = c;
        }

        /// <summary>Pushes look values onto the pre-created lines. Never rebuilds the children.</summary>
        public void Configure(bool on, bool followSpin, bool inside, double length, double thickness, double gap, double gain, double minLength, string mode, bool square, string edgeStyle, string dualSym, bool reverse, string color)
        {
            _followSpin = followSpin;
            _inside = inside;
            _square = square;
            _edge = string.IsNullOrEmpty(edgeStyle) ? "top" : edgeStyle;
            if (_edge != "bottom" && _edge != "topbottom" && _edge != "left" && _edge != "right" && _edge != "leftright") _edge = "top";
            _dualSym = dualSym == "center" ? "center" : "mirror";
            _reverse = reverse;
            _mode = string.IsNullOrEmpty(mode) ? "mirror" : mode;
            if (_mode != "bands64" && _mode != "center") _mode = "mirror";
            Panel.SetZIndex(_host, inside ? 10 : 0);
            _on = on;
            _length = Math.Max(0.0, Math.Min(80.0, length));
            _minLength = Math.Max(0.0, Math.Min(10.0, minLength));
            _gap = Math.Max(0.0, Math.Min(40.0, gap));
            _gain = Math.Max(0.2, Math.Min(3.0, gain));
            _thick = Math.Max(0.5, Math.Min(6.0, thickness));
            ApplyHostSize();
            for (int i = 0; i < _lines.Length; i++) _lines[i].StrokeThickness = _thick;
            SetColor(color);
            _host.Visibility = _on ? Visibility.Visible : Visibility.Collapsed;
            if (!_on)
            {
                for (int i = 0; i < _lines.Length; i++)
                {
                    _lines[i].X2 = _lines[i].X1;
                    _lines[i].Y2 = _lines[i].Y1;
                }
            }
        }

        public void Resize(double side)
        {
            _side = Math.Max(2.0, side);
            ApplyHostSize();
        }

        /// <summary>The host is larger than the sleeve so bars can live outside it without being clipped.</summary>
        void ApplyHostSize()
        {
            _margin = Math.Max(4.0, _gap + _length + 4.0);
            _hostSide = _side + _margin * 2.0;
            _host.Width = _hostSide;
            _host.Height = _hostSide;
            _rotate.CenterX = _hostSide * 0.5;
            _rotate.CenterY = _hostSide * 0.5;
        }

        /// <summary>One frame. Only Line coordinates change; nothing here touches the layout system.</summary>
        public void Step(bool playing, double coverSpin)
        {
            if (!_on) return;
            double spin = _followSpin ? coverSpin : 0.0;
            if (Math.Abs(spin - _spin) >= 0.05)
            {
                _spin = spin;
                _rotate.Angle = spin;
            }
            long now = Stopwatch.GetTimestamp();
            double dt = (now - _last) / (double)Stopwatch.Frequency;
            _last = now;
            if (dt <= 0.0 || dt > 0.2) dt = 1.0 / 60.0;

            if (_square)
            {
                _rotate.Angle = 0.0;
                StepSquare(dt, playing);
                return;
            }

            double cx = _hostSide * 0.5;
            double baseR = _inside ? Math.Max(2.0, _side * 0.5 - _gap) : (_side * 0.5 + _gap);

            // bands64: 64 independent bands around the full circle.
            // mirror:  32 bands mirrored across the vertical centreline (the old look).
            // center:  32 bands mirrored through the centre (opposite lines share a band).
            int bands = _mode == "bands64" ? 64 : 32;
            double lo = 40.0, hi = 16000.0;
            for (int i = 0; i < bands; i++)
            {
                double f0 = lo * Math.Pow(hi / lo, (double)i / bands);
                double f1 = lo * Math.Pow(hi / lo, (double)(i + 1) / bands);
                bool ok = false;
                double rms = playing ? AudioSpectrum.BandRms(f0, f1, out ok) : 0.0;
                if (!ok) rms = 0.0;

                double tilt = 1.0 + 1.8 * ((double)i / (bands - 1));
                double target = 0.0;
                double v = rms * 14.0 * _gain * tilt;
                if (v > 0.002) target = Math.Pow(Math.Min(1.0, v), 0.8);

                double k = 1.0 - Math.Exp(-(target > _env[i] ? 30.0 : 9.0) * dt);
                _env[i] += (target - _env[i]) * k;

                double len = _length * _env[i];
                if (len < _minLength) len = _minLength;
                double r = _inside ? Math.Max(2.0, baseR - len) : baseR + len;

                int pi = _reverse ? (bands - 1 - i) : i;
                if (_mode == "bands64")
                {
                    double a = -Math.PI / 2.0 + pi * (Math.PI * 2.0 / 64.0);
                    SetLine(_lines[i], cx, cx, baseR, r, a);
                }
                else if (_mode == "center")
                {
                    double a = -Math.PI / 2.0 + pi * (Math.PI * 2.0 / 64.0);
                    SetLine(_lines[i], cx, cx, baseR, r, a);
                    SetLine(_lines[32 + i], cx, cx, baseR, r, a + Math.PI);
                }
                else
                {
                    double span = Math.PI / 32.0;
                    double aL = -Math.PI / 2.0 - (pi + 0.5) * span;
                    double aR = -Math.PI / 2.0 + (pi + 0.5) * span;
                    SetLine(_lines[i], cx, cx, baseR, r, aL);
                    SetLine(_lines[32 + i], cx, cx, baseR, r, aR);
                }
            }
        }

        /// <summary>Square sleeve: bars grow out of one or two edges, no ring and no rotation.</summary>
        void StepSquare(double dt, bool playing)
        {
            bool top = _edge == "top" || _edge == "topbottom";
            bool bottom = _edge == "bottom" || _edge == "topbottom";
            bool left = _edge == "left" || _edge == "leftright";
            bool right = _edge == "right" || _edge == "leftright";
            int slot = 0;
            if (top) { DrawSquareEdge(0, slot, dt, playing); slot++; }
            if (bottom) { DrawSquareEdge(1, slot, dt, playing); slot++; }
            if (left) { DrawSquareEdge(2, slot, dt, playing); slot++; }
            if (right) { DrawSquareEdge(3, slot, dt, playing); slot++; }
            for (int j = slot * BandCount; j < _lines.Length; j++)
            {
                _lines[j].X2 = _lines[j].X1;
                _lines[j].Y2 = _lines[j].Y1;
            }
        }

        void DrawSquareEdge(int edge, int slot, double dt, bool playing)
        {
            const int bands = BandCount;
            double edgeLen = _side;
            double origin = _margin;
            for (int i = 0; i < bands; i++)
            {
                double f0 = 40.0 * Math.Pow(16000.0 / 40.0, (double)i / bands);
                double f1 = 40.0 * Math.Pow(16000.0 / 40.0, (double)(i + 1) / bands);
                bool ok = false;
                double rms = playing ? AudioSpectrum.BandRms(f0, f1, out ok) : 0.0;
                if (!ok) rms = 0.0;

                double tilt = 1.0 + 1.8 * ((double)i / (bands - 1));
                double target = 0.0;
                double v = rms * 14.0 * _gain * tilt;
                if (v > 0.002) target = Math.Pow(Math.Min(1.0, v), 0.8);

                int ei = slot * bands + i;
                double k = 1.0 - Math.Exp(-(target > _env[ei] ? 30.0 : 9.0) * dt);
                _env[ei] += (target - _env[ei]) * k;

                double len = _length * _env[ei];
                if (len < _minLength) len = _minLength;

                int pi = _reverse ? (bands - 1 - i) : i;
                if (slot == 1 && _dualSym == "center") pi = bands - 1 - pi;
                double p = origin + (pi + 0.5) * edgeLen / bands;
                Line ln = _lines[ei];
                if (edge == 0)
                {
                    double y0 = _inside ? origin + _gap : origin - _gap;
                    double y1 = _inside ? y0 + len : y0 - len;
                    ln.X1 = p; ln.Y1 = y0; ln.X2 = p; ln.Y2 = y1;
                }
                else if (edge == 1)
                {
                    double y0 = _inside ? origin + _side - _gap : origin + _side + _gap;
                    double y1 = _inside ? y0 - len : y0 + len;
                    ln.X1 = p; ln.Y1 = y0; ln.X2 = p; ln.Y2 = y1;
                }
                else if (edge == 2)
                {
                    double x0 = _inside ? origin + _gap : origin - _gap;
                    double x1 = _inside ? x0 + len : x0 - len;
                    ln.X1 = x0; ln.Y1 = p; ln.X2 = x1; ln.Y2 = p;
                }
                else
                {
                    double x0 = _inside ? origin + _side - _gap : origin + _side + _gap;
                    double x1 = _inside ? x0 - len : x0 + len;
                    ln.X1 = x0; ln.Y1 = p; ln.X2 = x1; ln.Y2 = p;
                }
            }
        }

        static void SetLine(Line ln, double cx, double cy, double r0, double r1, double angle)
        {
            ln.X1 = cx + Math.Cos(angle) * r0;
            ln.Y1 = cy + Math.Sin(angle) * r0;
            ln.X2 = cx + Math.Cos(angle) * r1;
            ln.Y2 = cy + Math.Sin(angle) * r1;
        }

        static Color ParseColor(string s)
        {
            if (string.IsNullOrEmpty(s)) return Color.FromArgb(255, 201, 204, 210);
            try
            {
                object o = ColorConverter.ConvertFromString(s);
                if (o is Color) return (Color)o;
            }
            catch { }
            return Color.FromArgb(255, 201, 204, 210);
        }
    }
}
