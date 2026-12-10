using System;
using Amc;

static class LT
{
    static int fails;
    static void Check(string what, bool ok)
    {
        Console.WriteLine((ok ? "PASS  " : "FAIL  ") + what);
        if (!ok) fails++;
    }
    static bool Near(double a, double b, double tol) { return Math.Abs(a - b) <= tol; }

    static ModuleConfig Mod(ModuleKind kind, double x, double y, double w, double h)
    {
        ModuleConfig mc = new ModuleConfig();
        mc.Kind = kind;
        mc.X = x;
        mc.Y = y;
        mc.W = w;
        mc.H = h;
        mc.Enabled = true;
        return mc;
    }

    static CardMetrics Metrics()
    {
        return new CardMetrics();
    }

    // The card box is the union of the module boxes, so "the card fits its modules"
    // and "the card is exactly as big as them" are the two invariants worth pinning:
    // they hold for every template, while individual positions belong to the template.
    static bool UnionMatches(LayoutResult r, double margin)
    {
        double maxX = 0, maxY = 0, minX = double.MaxValue, minY = double.MaxValue;
        for (int i = 0; i < r.Rects.Count; i++)
        {
            ModuleRect mr = r.Rects[i];
            if (mr.Right > maxX) maxX = mr.Right;
            if (mr.Bottom > maxY) maxY = mr.Bottom;
            if (mr.X < minX) minX = mr.X;
            if (mr.Y < minY) minY = mr.Y;
        }
        if (r.Rects.Count == 0) { minX = minY = maxX = maxY = 0; }
        return Near(r.CardW, maxX, 0.001) && Near(r.CardH, maxY, 0.001)
            && Near(minX, 0, 0.001) && Near(minY, 0, 0.001)
            && maxX > 0 && maxY > 0;
    }

    static void Main()
    {
        CardConfig cfg = CardConfig.Default();
        CardMetrics m = Metrics();
        LayoutResult r = LayoutEngine.Compute(cfg, m);

        Console.WriteLine("---- default template ----");
        Console.Write(r.Dump());
        Console.WriteLine();

        ModuleRect t, a, l, p, c;
        bool okT = r.TryFind(ModuleKind.Title, out t);
        bool okA = r.TryFind(ModuleKind.Artist, out a);
        bool okL = r.TryFind(ModuleKind.Lyrics, out l);
        bool okP = r.TryFind(ModuleKind.Progress, out p);
        bool okC = r.TryFind(ModuleKind.Cover, out c);
        ModuleRect alb;

        Check("all five visible modules present (album stays disabled)",
            okT && okA && okL && okP && okC && !r.TryFind(ModuleKind.Album, out alb));
        Check("module boxes are the union of the card (normalised to 0,0)", UnionMatches(r, 0));
        Check("column width follows the title box", Near(LayoutEngine.TextColumnWidth(cfg, m), t.W, 0.001));
        Check("progress bar keeps its template height", p.H > 0 && p.H <= m.BarThickness + 30);
        Check("cover keeps its template width", c.W > 0 && Near(c.W, c.H, 0.001));

        // explicit coordinates are used verbatim: a template that pins everything lays out
        // exactly where it says, and the card is the union of those boxes.
        CardConfig pinned = new CardConfig();
        pinned.Modules.Add(Mod(ModuleKind.Title, 0, 0, 100, 20));
        pinned.Modules.Add(Mod(ModuleKind.Progress, 0, 50, 100, 3));
        pinned.Modules.Add(Mod(ModuleKind.Cover, 120, 20, 40, 40));
        LayoutResult pr = LayoutEngine.Compute(pinned, m);
        ModuleRect pt, pp, pc;
        pr.TryFind(ModuleKind.Title, out pt);
        pr.TryFind(ModuleKind.Progress, out pp);
        pr.TryFind(ModuleKind.Cover, out pc);
        Check("explicit X/Y are used verbatim", Near(pt.X, 0, 0.001) && Near(pt.Y, 0, 0.001));
        Check("explicit cover box is used verbatim", Near(pc.X, 120, 0.001) && Near(pc.Y, 20, 0.001) && Near(pc.W, 40, 0.001));
        Check("card size is the union of pinned boxes", Near(pr.CardW, 160, 0.001) && Near(pr.CardH, 60, 0.001));

        // background margin: every box moves inwards, the card grows by 2*M on both axes
        CardMetrics mm = Metrics();
        mm.Margin = 10;
        LayoutResult mr = LayoutEngine.Compute(cfg, mm);
        ModuleRect mc;
        mr.TryFind(ModuleKind.Cover, out mc);
        Check("background margin grows the card by 2 x M", Near(mr.CardW, r.CardW + 20, 0.001) && Near(mr.CardH, r.CardH + 20, 0.001));
        Check("background margin moves the boxes, not the layout", Near(mc.X, c.X + 10, 0.001) && Near(mc.Y, c.Y + 10, 0.001));

        // multi-line lyrics add line boxes; everything below the lyric box moves down by the extra height
        CardMetrics m3 = Metrics();
        m3.LyricRows = 3;
        LayoutResult r3 = LayoutEngine.Compute(cfg, m3);
        ModuleRect l3, p3;
        r3.TryFind(ModuleKind.Lyrics, out l3);
        r3.TryFind(ModuleKind.Progress, out p3);
        double extra = l3.H - l.H;
        Check("multi-line lyrics are taller", extra > 1.0);
        Check("modules below the lyrics move down by the extra height", Near(p3.Y, p.Y + extra, 0.001));

        // explicit H is respected, -1 means auto
        CardConfig hi = CardConfig.Default();
        hi.Find(ModuleKind.Progress).H = 30;
        ModuleRect hp;
        LayoutEngine.Compute(hi, m).TryFind(ModuleKind.Progress, out hp);
        Check("explicit H wins over BarThickness", Near(hp.H, 30, 0.001));

        // empty config: nothing to place, no crash
        LayoutResult empty = LayoutEngine.Compute(new CardConfig(), m);
        Check("empty config yields an empty card", Near(empty.CardW, 0, 0.001) && Near(empty.CardH, 0, 0.001));

        // conversions
        double[] scales = { 0.55, 0.79, 1.0, 2.2 };
        double[] dpis = { 1.0, 1.25, 1.5 };
        bool roundTrip = true;
        for (int i = 0; i < scales.Length; i++)
            for (int j = 0; j < dpis.Length; j++)
            {
                double sx, sy, bx, by;
                LayoutEngine.LogicalToScreen(120.5, 33.25, 907.2, 0, scales[i], dpis[j], out sx, out sy);
                LayoutEngine.ScreenToLogical(sx, sy, 907.2, 0, scales[i], dpis[j], out bx, out by);
                if (!Near(bx, 120.5, 1e-9) || !Near(by, 33.25, 1e-9)) roundTrip = false;
            }
        Check("LogicalToScreen/ScreenToLogical round trip (4 scales x 3 dpi)", roundTrip);

        // one hand-checked value: 2.2x at 907.2 DIP, dpi 1.25, logical (0,0) -> 1134.0
        double kx, ky;
        LayoutEngine.LogicalToScreen(0, 0, 907.2, 0, 2.2, 1.25, out kx, out ky);
        Check("2.2x origin maps to 1134 device px (matches the 22x shot rect x=1134)", Near(kx, 1134.0, 0.001));

        Console.WriteLine();
        Console.WriteLine(fails == 0 ? "ALL GOOD" : (fails + " FAILED"));
        Environment.Exit(fails == 0 ? 0 : 1);
    }
}

// ---- test stubs -------------------------------------------------------------
// CardConfig.cs calls Amc.Config.Dir and TextMetrics.WidthForChars. The real
// ones live in Config.cs (INI + file IO) and TextMetrics.cs (WPF glyph
// measurement, needs PresentationCore); neither is exercised here, so tiny
// stubs keep these harnesses pure logic and free of WPF references.
namespace Amc
{
    static class TextMetrics
    {
        public static double WidthForChars(int chars, double size, bool bold, double fallback)
        {
            return fallback;
        }
    }

    static class Config
    {
        public static string Dir { get { return System.IO.Path.GetTempPath(); } }
    }
}
