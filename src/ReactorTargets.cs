// ---------------------------------------------------------------------------
// ReactorTargets.cs
//
// The "what can a reactor drive" catalogue, and the binding layer that pushes the
// matrix's current values onto the card's transforms. The catalogue is also what
// the editor builds its pickers from, so adding a property is one entry here plus
// one binding below -- the engine never learns about modules by name.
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
        public string Property;     // offsetY | scale | opacity | rotation
        public double Base;         // value with no modulation
        public double Min, Max;     // hard clamp on the final value
        public double AmountMin, AmountMax, AmountStep, MinStep;
        public double DefaultAmount;
        public bool Percent;        // amounts are ratios: 0.03 shows as 3 %
        public string Unit;         // "px", "°", "" (percent implies %)

        public ReactorTarget(string id, string module, string property,
                             double baseValue, double min, double max,
                             double amountMin, double amountMax, double amountStep,
                             double defaultAmount, double minStep, bool percent, string unit)
        {
            Id = id; Module = module; Property = property;
            Base = baseValue; Min = min; Max = max;
            AmountMin = amountMin; AmountMax = amountMax; AmountStep = amountStep;
            DefaultAmount = defaultAmount; MinStep = minStep;
            Percent = percent; Unit = unit;
        }
    }

    public static class ReactorCatalog
    {
        public static readonly ReactorTarget[] All =
        {
            new ReactorTarget("card/offsetY",    "card",     "offsetY",  0.0, -40.0,  40.0, -30.0, 30.0, 0.5,   6.0,  1.0, false, "px"),
            new ReactorTarget("card/rotation",   "card",     "rotation", 0.0,  -8.0,   8.0,  -8.0,  8.0, 0.5,   2.0,  0.5, false, "\u00b0"),
            new ReactorTarget("cover/offsetY",   "cover",    "offsetY",  0.0, -40.0,  40.0, -30.0, 30.0, 0.5,   6.0,  1.0, false, "px"),
            new ReactorTarget("cover/scale",     "cover",    "scale",    1.0,   0.5,   1.5,  -0.2,  0.2, 0.005, 0.03, 0.01, true,  ""),
            new ReactorTarget("cover/rotation",  "cover",    "rotation", 0.0, -15.0,  15.0, -12.0, 12.0, 0.5,   3.0,  0.5, false, "\u00b0"),
            new ReactorTarget("lyrics/offsetY",  "lyrics",   "offsetY",  0.0, -40.0,  40.0, -30.0, 30.0, 0.5,   4.0,  1.0, false, "px"),
            new ReactorTarget("lyrics/opacity",  "lyrics",   "opacity",  1.0,   0.05,  1.0,  -1.0,  0.0, 0.02, -0.35, 0.01, true,  ""),
            new ReactorTarget("progress/offsetY","progress", "offsetY",  0.0, -40.0,  40.0, -30.0, 30.0, 0.5,   4.0,  1.0, false, "px"),
            new ReactorTarget("progress/scale",  "progress", "scale",    1.0,   0.5,   1.5,  -0.2,  0.2, 0.005, 0.05, 0.01, true,  ""),
            new ReactorTarget("progress/opacity","progress", "opacity",  1.0,   0.05,  1.0,  -1.0,  0.0, 0.02, -0.30, 0.01, true,  ""),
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

        public static List<ReactorTarget> ForModule(string module)
        {
            var list = new List<ReactorTarget>();
            for (int i = 0; i < All.Length; i++) if (All[i].Module == module) list.Add(All[i]);
            return list;
        }

        public static string[] Modules()
        {
            return new string[] { "card", "cover", "lyrics", "progress" };
        }

        /// <summary>The target's neutral value: what the property sits at without any modulation.</summary>
        public static double BaseOf(string id) { return Get(id).Base; }
    }

    /// <summary>The transforms and elements the catalogue can drive. Lives on CardWindow.</summary>
    public class ReactorTargets
    {
        class Bind
        {
            public string Id;
            public Action<double> Set;
        }

        readonly List<Bind> _binds = new List<Bind>();

        public ReactorTargets(TranslateTransform cardShift, RotateTransform cardRotate,
                              TranslateTransform coverShift, ScaleTransform coverScale, RotateTransform coverRotate,
                              TranslateTransform lyricShift, FrameworkElement lyricHost,
                              TranslateTransform barShift, ScaleTransform barScale, FrameworkElement barHost)
        {
            if (cardShift != null) BindTo("card/offsetY", delegate(double v) { cardShift.Y = v; });
            if (cardRotate != null) BindTo("card/rotation", delegate(double v) { cardRotate.Angle = v; });
            if (coverShift != null) BindTo("cover/offsetY", delegate(double v) { coverShift.Y = v; });
            if (coverScale != null) BindTo("cover/scale", delegate(double v) { coverScale.ScaleX = coverScale.ScaleY = v; });
            if (coverRotate != null) BindTo("cover/rotation", delegate(double v) { coverRotate.Angle = v; });
            if (lyricShift != null) BindTo("lyrics/offsetY", delegate(double v) { lyricShift.Y = v; });
            if (lyricHost != null) BindTo("lyrics/opacity", delegate(double v) { lyricHost.Opacity = v; });
            if (barShift != null) BindTo("progress/offsetY", delegate(double v) { barShift.Y = v; });
            if (barScale != null) BindTo("progress/scale", delegate(double v) { barScale.ScaleX = barScale.ScaleY = v; });
            if (barHost != null) BindTo("progress/opacity", delegate(double v) { barHost.Opacity = v; });
        }

        void BindTo(string id, Action<double> set)
        {
            var b = new Bind();
            b.Id = id;
            b.Set = set;
            _binds.Add(b);
        }

        /// <summary>
        /// Compose every row that targets each property, then write the result. Rows with
        /// "scale" multiply the value; "add" rows sum. Invert flips the row's own signal, not
        /// the base: pressing invert must not flip the neutral value.
        /// </summary>
        public void Apply(List<Reactor> rows)
        {
            for (int b = 0; b < _binds.Count; b++)
            {
                Bind bind = _binds[b];
                ReactorTarget t = ReactorCatalog.Get(bind.Id);
                double value = t.Base;
                bool any = false;
                if (rows != null)
                {
                    for (int i = 0; i < rows.Count; i++)
                    {
                        Reactor r = rows[i];
                        if (!r.On || r.Target != bind.Id) continue;
                        any = true;
                        double amount = r.Amount;
                        double x = r.X;
                        if (r.Invert) x = 1.0 - x;
                        if (r.Mode == "scale")
                        {
                            value *= (1.0 - amount) + amount * x;
                        }
                        else
                        {
                            double signed = r.Invert ? -r.X : r.X;
                            value += amount * signed;
                        }
                    }
                }
                if (!any) value = t.Base;
                if (value < t.Min) value = t.Min;
                if (value > t.Max) value = t.Max;
                bind.Set(value);
            }
        }
    }
}
