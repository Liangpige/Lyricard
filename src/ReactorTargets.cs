// ---------------------------------------------------------------------------
// ReactorTargets.cs
//
// The "what can a reactor drive" catalogue, and the binding layer that pushes the
// matrix's current values onto the card's transforms. The catalogue is also what
// the editor builds its pickers from, so adding a property is one entry here plus
// one binding below -- the engine never learns about modules by name.
//
// Editing model: every target has a neutral Base and an Amount range. The row's
// Base is where the property rests; Amount is how far the signal can push it,
// with Invert choosing the direction. Min/Max here are safety rails only (opacity
// must not go negative, a scale must not collapse to zero); they are never shown.
//
// Free offsets are vectors: a row has an angle, and its scalar value is projected
// onto (cos, sin) before all rows for that module are summed. 0 is right, 90 down.
// ---------------------------------------------------------------------------
using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;

namespace Amc
{
    public class ReactorTarget
    {
        public string Id;
        public string Module;       // card | cover | lyrics | progress
        public string Property;     // offset | scale | opacity | rotation
        public double Base;         // resting value with no modulation
        public double BaseMin, BaseMax, BaseStep;
        public double Min, Max;     // safety clamp on the final value (not editable)
        public double AmountMax, AmountStep;
        public double DefaultAmount;
        public bool DefaultInvert;  // opacity rows default to "fade down"
        public bool Scalable;       // scale/opacity accept the multiplicative mode
        public bool Percent;        // amounts are ratios: 0.05 shows as 5 %
        public string Unit;         // "px", "\u00b0", "" (percent implies %)

        public ReactorTarget(string id, string module, string property,
                             double baseValue, double baseMin, double baseMax, double baseStep,
                             double min, double max,
                             double amountMax, double amountStep, double defaultAmount,
                             bool defaultInvert, bool scalable, bool percent, string unit)
        {
            Id = id; Module = module; Property = property;
            Base = baseValue;
            BaseMin = baseMin; BaseMax = baseMax; BaseStep = baseStep;
            Min = min; Max = max;
            AmountMax = amountMax; AmountStep = amountStep; DefaultAmount = defaultAmount;
            DefaultInvert = defaultInvert; Scalable = scalable; Percent = percent; Unit = unit;
        }
    }

    public static class ReactorCatalog
    {
        public static readonly ReactorTarget[] All =
        {
            new ReactorTarget("card/offset",      "card",     "offset",   0.0, -40.0,  40.0, 1.0, -48.0,  48.0, 40.0, 0.5,   6.0, false, false, false, "px"),
            new ReactorTarget("card/rotation",    "card",     "rotation", 0.0,  -8.0,   8.0, 0.5, -20.0,  20.0,  8.0, 0.5,   2.0, false, false, false, "\u00b0"),
            new ReactorTarget("cover/offset",     "cover",    "offset",   0.0, -40.0,  40.0, 1.0, -48.0,  48.0, 40.0, 0.5,   6.0, false, false, false, "px"),
            new ReactorTarget("cover/scale",      "cover",    "scale",    1.0,   0.5,   1.5, 0.005, 0.30, 2.0,  0.50, 0.005, 0.03, false, true, true, ""),
            new ReactorTarget("cover/rotation",   "cover",    "rotation", 0.0, -15.0,  15.0, 0.5, -30.0,  30.0, 12.0, 0.5,   3.0, false, false, false, "\u00b0"),
            new ReactorTarget("title/offset",     "title",    "offset",   0.0, -40.0,  40.0, 1.0, -48.0,  48.0, 40.0, 0.5,   4.0, false, false, false, "px"),
            new ReactorTarget("title/opacity",    "title",    "opacity",  1.0,   0.05,  1.0, 0.01, 0.0,   1.0,  0.60, 0.02,  0.30, true,  true, true, ""),
            new ReactorTarget("artist/offset",    "artist",   "offset",   0.0, -40.0,  40.0, 1.0, -48.0,  48.0, 40.0, 0.5,   4.0, false, false, false, "px"),
            new ReactorTarget("artist/opacity",   "artist",   "opacity",  1.0,   0.05,  1.0, 0.01, 0.0,   1.0,  0.60, 0.02,  0.30, true,  true, true, ""),
            new ReactorTarget("lyrics/offset",    "lyrics",   "offset",   0.0, -40.0,  40.0, 1.0, -48.0,  48.0, 40.0, 0.5,   4.0, false, false, false, "px"),
            new ReactorTarget("lyrics/opacity",   "lyrics",   "opacity",  1.0,   0.05,  1.0, 0.01, 0.0,   1.0,  0.60, 0.02,  0.30, true,  true, true, ""),
            new ReactorTarget("progress/offset",  "progress", "offset",   0.0, -40.0,  40.0, 1.0, -48.0,  48.0, 40.0, 0.5,   4.0, false, false, false, "px"),
            new ReactorTarget("progress/scale",   "progress", "scale",    1.0,   0.5,   1.5, 0.005, 0.30, 2.0,  0.50, 0.005, 0.05, false, true, true, ""),
            new ReactorTarget("progress/rotation", "progress", "rotation", 0.0, -10.0, 10.0, 0.5, -20.0,  20.0,  6.0, 0.5,   1.5, false, false, false, "\u00b0"),
            new ReactorTarget("progress/opacity", "progress", "opacity",  1.0,   0.05,  1.0, 0.01, 0.0,   1.0,  0.60, 0.02,  0.30, true,  true, true, ""),
            new ReactorTarget("controls/offset",  "controls", "offset",   0.0, -40.0,  40.0, 1.0, -48.0,  48.0, 40.0, 0.5,   4.0, false, false, false, "px"),
            new ReactorTarget("controls/opacity", "controls", "opacity",  1.0,   0.05,  1.0, 0.01, 0.0,   1.0,  0.60, 0.02,  0.30, true,  true, true, ""),
            new ReactorTarget("bars/offset",      "bars",     "offset",   0.0, -40.0,  40.0, 1.0, -48.0,  48.0, 40.0, 0.5,   6.0, false, false, false, "px"),
            new ReactorTarget("bars/scale",       "bars",     "scale",    1.0,   0.5,   1.5, 0.005, 0.30, 2.0,  0.50, 0.005, 0.06, false, true, true, ""),
            new ReactorTarget("bars/rotation",    "bars",     "rotation", 0.0, -15.0,  15.0, 0.5, -30.0,  30.0, 10.0, 0.5,   2.5, false, false, false, "\u00b0"),
            new ReactorTarget("bars/opacity",     "bars",     "opacity",  1.0,   0.05,  1.0, 0.01, 0.0,   1.0,  0.60, 0.02,  0.30, true,  true, true, ""),
            // A wash of colour over the module. Base stays 0 (invisible when the band rests) and
            // the amount is the peak opacity, so a loud hit briefly tints the card or the cover.
            new ReactorTarget("card/flash",       "card",     "flash",    0.0,   0.0,   0.0, 0.01, 0.0,   1.0,  1.00, 0.01,  0.35, false, false, true, ""),
            new ReactorTarget("cover/flash",      "cover",    "flash",    0.0,   0.0,   0.0, 0.01, 0.0,   1.0,  1.00, 0.01,  0.45, false, false, true, ""),
        };

        public static ReactorTarget Get(string id)
        {
            ReactorTarget t;
            return TryGet(id, out t) ? t : All[0];
        }

        public static bool Exists(string id)
        {
            ReactorTarget t;
            return TryGet(id, out t);
        }

        public static bool TryGet(string id, out ReactorTarget target)
        {
            target = null;
            if (id != null)
                for (int i = 0; i < All.Length; i++)
                    if (string.Equals(All[i].Id, id, StringComparison.OrdinalIgnoreCase)) { target = All[i]; return true; }
            return false;
        }

        /// <summary>
        /// Turns the two-axis targets of the first matrix (card/offsetX, cover/offsetY, ...)
        /// into the free-offset target. The caller keeps the old axis as the row's angle.
        /// </summary>
        public static string NormalizeId(string id)
        {
            if (string.IsNullOrEmpty(id)) return id;
            int slash = id.LastIndexOf('/');
            if (slash < 0) return id;
            string prop = id.Substring(slash + 1);
            if (string.Equals(prop, "offsetX", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(prop, "offsetY", StringComparison.OrdinalIgnoreCase))
                return id.Substring(0, slash + 1) + "offset";
            return id;
        }

        public static List<ReactorTarget> ForModule(string module)
        {
            var list = new List<ReactorTarget>();
            for (int i = 0; i < All.Length; i++) if (All[i].Module == module) list.Add(All[i]);
            return list;
        }

        public static string[] Modules()
        {
            return new string[] { "card", "cover", "title", "artist", "lyrics", "progress", "controls", "bars" };
        }

        /// <summary>The target's neutral value: what the property sits at without any modulation.</summary>
        public static double BaseOf(string id) { return Get(id).Base; }

        /// <summary>
        /// Does this row write that target? True for the primary id and for any extra id the
        /// row carries in <see cref="Reactor.Targets"/> (comma separated, set by the
        /// 多目标… picker). One row can therefore drive several modules.
        /// </summary>
        public static bool Drives(Reactor r, string id)
        {
            if (r == null || string.IsNullOrEmpty(id)) return false;
            if (string.Equals(r.Target, id, StringComparison.OrdinalIgnoreCase)) return true;
            if (string.IsNullOrEmpty(r.Targets)) return false;
            string[] parts = r.Targets.Split(',');
            for (int i = 0; i < parts.Length; i++)
                if (string.Equals(parts[i].Trim(), id, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        /// <summary>Count of extra ids, for the row summary ("+2").</summary>
        public static int ExtraCount(Reactor r)
        {
            if (r == null || string.IsNullOrEmpty(r.Targets)) return 0;
            int n = 0;
            string[] parts = r.Targets.Split(',');
            for (int i = 0; i < parts.Length; i++) if (parts[i].Trim().Length > 0) n++;
            return n;
        }
    }

    /// <summary>The transforms and elements the catalogue can drive. Lives on CardWindow.</summary>
    public class ReactorTargets
    {
        class Bind
        {
            public string Id;
            public string Module;
            public FrameworkElement Host;
            public Action<double> Set;
            public Action<double, double> SetXY;
        }

        static string ModuleOf(string id)
        {
            if (string.IsNullOrEmpty(id)) return "";
            int slash = id.IndexOf('/');
            return slash < 0 ? id : id.Substring(0, slash);
        }

        readonly List<Bind> _binds = new List<Bind>();

        public ReactorTargets(TranslateTransform cardShift, RotateTransform cardRotate, FrameworkElement cardHost,
                              TranslateTransform coverShift, ScaleTransform coverScale, RotateTransform coverRotate, FrameworkElement coverHost,
                              TranslateTransform lyricShift, FrameworkElement lyricHost,
                              TranslateTransform barShift, ScaleTransform barScale, RotateTransform barRotate, FrameworkElement barHost,
                              TranslateTransform titleShift, FrameworkElement titleHost,
                              TranslateTransform artistShift, FrameworkElement artistHost,
                              TranslateTransform controlsShift, FrameworkElement controlsHost,
                              TranslateTransform barsShift, ScaleTransform barsScale, RotateTransform barsRotate, FrameworkElement barsHost,
                              FrameworkElement cardFlash, FrameworkElement coverFlash)
        {
            if (cardShift != null) BindXY("card/offset", cardShift);
            if (cardRotate != null) BindTo("card/rotation", delegate(double v) { cardRotate.Angle = v; }, cardHost);
            if (coverShift != null) BindXY("cover/offset", coverShift);
            if (coverScale != null) BindTo("cover/scale", delegate(double v) { coverScale.ScaleX = coverScale.ScaleY = v; }, coverHost);
            if (coverRotate != null) BindTo("cover/rotation", delegate(double v) { coverRotate.Angle = v; }, coverHost);
            if (lyricShift != null) BindXY("lyrics/offset", lyricShift);
            if (lyricHost != null) BindTo("lyrics/opacity", delegate(double v) { lyricHost.Opacity = v; }, lyricHost);
            if (barShift != null) BindXY("progress/offset", barShift);
            if (barScale != null) BindTo("progress/scale", delegate(double v) { barScale.ScaleX = barScale.ScaleY = v; }, barHost);
            if (barRotate != null) BindTo("progress/rotation", delegate(double v) { barRotate.Angle = v; }, barHost);
            if (barHost != null) BindTo("progress/opacity", delegate(double v) { barHost.Opacity = v; }, barHost);
            if (titleShift != null) BindXY("title/offset", titleShift);
            if (titleHost != null) BindTo("title/opacity", delegate(double v) { titleHost.Opacity = v; }, titleHost);
            if (artistShift != null) BindXY("artist/offset", artistShift);
            if (artistHost != null) BindTo("artist/opacity", delegate(double v) { artistHost.Opacity = v; }, artistHost);
            if (controlsShift != null) BindXY("controls/offset", controlsShift);
            if (controlsHost != null) BindTo("controls/opacity", delegate(double v) { controlsHost.Opacity = v; }, controlsHost);
            if (barsShift != null) BindXY("bars/offset", barsShift);
            if (barsScale != null) BindTo("bars/scale", delegate(double v) { barsScale.ScaleX = barsScale.ScaleY = v; }, barsHost);
            if (barsRotate != null) BindTo("bars/rotation", delegate(double v) { barsRotate.Angle = v; }, barsHost);
            if (barsHost != null) BindTo("bars/opacity", delegate(double v) { barsHost.Opacity = v; }, barsHost);
            if (cardFlash != null) BindTo("card/flash", delegate(double v) { cardFlash.Opacity = v; }, cardFlash);
            if (coverFlash != null) BindTo("cover/flash", delegate(double v) { coverFlash.Opacity = v; }, coverFlash);
        }

        void BindTo(string id, Action<double> set, FrameworkElement host)
        {
            var b = new Bind();
            b.Id = id;
            b.Module = ModuleOf(id);
            b.Host = host;
            b.Set = set;
            _binds.Add(b);
        }

        void BindXY(string id, TranslateTransform t)
        {
            var b = new Bind();
            b.Id = id;
            b.Module = ModuleOf(id);
            b.SetXY = delegate(double x, double y) { t.X = x; t.Y = y; };
            _binds.Add(b);
        }

        static double Clamp01(double value)
        {
            return value < 0.0 ? 0.0 : (value > 1.0 ? 1.0 : value);
        }

        /// <summary>
        /// Compose every row that targets each property, then write the result. Free offsets
        /// project each row onto its own angle and sum the vectors. Scalar rows use the first
        /// row's Base as the anchor, "add" rows sum their amount, "scale" rows multiply.
        /// </summary>
        public void Apply(List<Reactor> rows)
        {
            for (int b = 0; b < _binds.Count; b++)
            {
                Bind bind = _binds[b];
                ReactorTarget t = ReactorCatalog.Get(bind.Id);

                if (bind.Host != null)
                {
                    Point origin = new Point(0.5, 0.5);
                    if (rows != null)
                    {
                        for (int i = 0; i < rows.Count; i++)
                        {
                            Reactor r = rows[i];
                            if (!r.On) continue;
                            if (ModuleOf(r.Target) != bind.Module && ModuleOf(r.Targets) != bind.Module) continue;
                            origin = new Point(Clamp01(r.OriginX), Clamp01(r.OriginY));
                            break;
                        }
                    }
                    bind.Host.RenderTransformOrigin = origin;
                }

                if (bind.SetXY != null)
                {
                    double x = 0.0, y = 0.0;
                    if (rows != null)
                    {
                        for (int i = 0; i < rows.Count; i++)
                        {
                            Reactor r = rows[i];
                            if (!r.On || !ReactorCatalog.Drives(r, bind.Id)) continue;
                            double offset = r.Base + (r.Invert ? -1.0 : 1.0) * r.Amount * r.X;
                            double rad = r.Angle * Math.PI / 180.0;
                            x += offset * Math.Cos(rad);
                            y += offset * Math.Sin(rad);
                        }
                    }
                    if (x < t.Min) x = t.Min;
                    if (x > t.Max) x = t.Max;
                    if (y < t.Min) y = t.Min;
                    if (y > t.Max) y = t.Max;
                    bind.SetXY(x, y);
                    continue;
                }

                double anchor = t.Base;
                double add = 0.0;
                double mul = 1.0;
                bool any = false;
                if (rows != null)
                {
                    for (int i = 0; i < rows.Count; i++)
                    {
                        Reactor r = rows[i];
                        if (!r.On || !ReactorCatalog.Drives(r, bind.Id)) continue;
                        if (!any) { anchor = r.Base; any = true; }
                        double level = r.Invert ? -r.X : r.X;
                        if (r.Mode == "scale" && t.Scalable) mul *= (1.0 + r.Amount * level);
                        else add += r.Amount * level;
                    }
                }
                double value = any ? anchor * mul + add : t.Base;
                if (value < t.Min) value = t.Min;
                if (value > t.Max) value = t.Max;
                bind.Set(value);
            }
        }
    }
}
