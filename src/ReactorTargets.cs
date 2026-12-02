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
        public string Property;     // offsetX | offsetY | scale | opacity | rotation
        public double Base;         // resting value with no modulation
        public double BaseMin, BaseMax, BaseStep;
        public double Min, Max;     // safety clamp on the final value (not editable)
        public double AmountMax, AmountStep;
        public double DefaultAmount;
        public bool DefaultInvert;  // opacity rows default to "fade down"
        public bool Scalable;       // scale/opacity accept the multiplicative mode
        public bool Percent;        // amounts are ratios: 0.05 shows as 5 %
        public string Unit;         // "px", "°", "" (percent implies %)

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
            new ReactorTarget("card/offsetX",     "card",     "offsetX",  0.0, -40.0,  40.0, 1.0, -60.0,  60.0, 40.0, 0.5,   4.0, false, false, false, "px"),
            new ReactorTarget("card/offsetY",     "card",     "offsetY",  0.0, -40.0,  40.0, 1.0, -60.0,  60.0, 40.0, 0.5,   6.0, false, false, false, "px"),
            new ReactorTarget("card/rotation",    "card",     "rotation", 0.0,  -8.0,   8.0, 0.5, -20.0,  20.0,  8.0, 0.5,   2.0, false, false, false, "\u00b0"),
            new ReactorTarget("cover/offsetX",    "cover",    "offsetX",  0.0, -40.0,  40.0, 1.0, -60.0,  60.0, 40.0, 0.5,   3.0, false, false, false, "px"),
            new ReactorTarget("cover/offsetY",    "cover",    "offsetY",  0.0, -40.0,  40.0, 1.0, -60.0,  60.0, 40.0, 0.5,   6.0, false, false, false, "px"),
            new ReactorTarget("cover/scale",      "cover",    "scale",    1.0,   0.5,   1.5, 0.005, 0.30, 2.0,  0.50, 0.005, 0.03, false, true, true, ""),
            new ReactorTarget("cover/rotation",   "cover",    "rotation", 0.0, -15.0,  15.0, 0.5, -30.0,  30.0, 12.0, 0.5,   3.0, false, false, false, "\u00b0"),
            new ReactorTarget("lyrics/offsetX",   "lyrics",   "offsetX",  0.0, -40.0,  40.0, 1.0, -60.0,  60.0, 40.0, 0.5,   3.0, false, false, false, "px"),
            new ReactorTarget("lyrics/offsetY",   "lyrics",   "offsetY",  0.0, -40.0,  40.0, 1.0, -60.0,  60.0, 40.0, 0.5,   4.0, false, false, false, "px"),
            new ReactorTarget("lyrics/opacity",   "lyrics",   "opacity",  1.0,   0.05,  1.0, 0.01, 0.0,   1.0,  0.60, 0.02,  0.30, true,  true, true, ""),
            new ReactorTarget("progress/offsetX", "progress", "offsetX",  0.0, -40.0,  40.0, 1.0, -60.0,  60.0, 40.0, 0.5,   3.0, false, false, false, "px"),
            new ReactorTarget("progress/offsetY", "progress", "offsetY",  0.0, -40.0,  40.0, 1.0, -60.0,  60.0, 40.0, 0.5,   4.0, false, false, false, "px"),
            new ReactorTarget("progress/scale",   "progress", "scale",    1.0,   0.5,   1.5, 0.005, 0.30, 2.0,  0.50, 0.005, 0.05, false, true, true, ""),
            new ReactorTarget("progress/opacity", "progress", "opacity",  1.0,   0.05,  1.0, 0.01, 0.0,   1.0,  0.60, 0.02,  0.30, true,  true, true, ""),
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
                              TranslateTransform coverShiftX, TranslateTransform coverShiftY,
                              ScaleTransform coverScale, RotateTransform coverRotate,
                              TranslateTransform lyricShiftX, TranslateTransform lyricShiftY, FrameworkElement lyricHost,
                              TranslateTransform barShiftX, TranslateTransform barShiftY,
                              ScaleTransform barScale, FrameworkElement barHost)
        {
            if (cardShift != null)
            {
                BindTo("card/offsetX", delegate(double v) { cardShift.X = v; });
                BindTo("card/offsetY", delegate(double v) { cardShift.Y = v; });
            }
            if (cardRotate != null) BindTo("card/rotation", delegate(double v) { cardRotate.Angle = v; });
            if (coverShiftX != null) BindTo("cover/offsetX", delegate(double v) { coverShiftX.X = v; });
            if (coverShiftY != null) BindTo("cover/offsetY", delegate(double v) { coverShiftY.Y = v; });
            if (coverScale != null) BindTo("cover/scale", delegate(double v) { coverScale.ScaleX = coverScale.ScaleY = v; });
            if (coverRotate != null) BindTo("cover/rotation", delegate(double v) { coverRotate.Angle = v; });
            if (lyricShiftX != null) BindTo("lyrics/offsetX", delegate(double v) { lyricShiftX.X = v; });
            if (lyricShiftY != null) BindTo("lyrics/offsetY", delegate(double v) { lyricShiftY.Y = v; });
            if (lyricHost != null) BindTo("lyrics/opacity", delegate(double v) { lyricHost.Opacity = v; });
            if (barShiftX != null) BindTo("progress/offsetX", delegate(double v) { barShiftX.X = v; });
            if (barShiftY != null) BindTo("progress/offsetY", delegate(double v) { barShiftY.Y = v; });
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
        /// Compose every row that targets each property, then write the result. The first
        /// row's Base anchors the property; "add" rows sum their amount, "scale" rows
        /// multiply (base * (1 + amount*level)), invert flips the row's own signal so the
        /// neutral value never flips. Multiple rows targeting one property stack.
        /// </summary>
        public void Apply(List<Reactor> rows)
        {
            for (int b = 0; b < _binds.Count; b++)
            {
                Bind bind = _binds[b];
                ReactorTarget t = ReactorCatalog.Get(bind.Id);
                double anchor = t.Base;
                double add = 0.0;
                double mul = 1.0;
                bool any = false;
                if (rows != null)
                {
                    for (int i = 0; i < rows.Count; i++)
                    {
                        Reactor r = rows[i];
                        if (!r.On || r.Target != bind.Id) continue;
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
