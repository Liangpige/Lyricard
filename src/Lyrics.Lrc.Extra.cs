// ---------------------------------------------------------------------------
// Lyrics.Lrc.Extra.cs
//
// LRC helpers that deal with the optional translated / romanized rows. Kept
// apart from the main LRC parser so that file stays under the size budget.
// ---------------------------------------------------------------------------
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Amc
{
    public partial class LyricsService
    {
        sealed class LrcRowRaw
        {
            public double Time;
            public string Text = "";
            public int Order;
            public bool Tagged;
            public LyricExtraKind Kind;
            public string Lang = "";
        }

        static readonly Regex LrcTagRx = new Regex(@"^\[([<>])([^\]]*)\]\s*(.*)$");

        static string FormatLrc(LyricDoc doc)
        {
            var sb = new StringBuilder();
            sb.AppendLine("#src=" + doc.Source);
            sb.AppendLine("#matched=" + doc.Matched);
            sb.AppendLine("#score=" + doc.Score.ToString("0.###", CultureInfo.InvariantCulture));
            if (doc.Instrumental) sb.AppendLine("#instr=1");
            // Every newly written cache is tagged as having checked extras, even when the
            // song has none; otherwise an old-cache upgrade would re-search this song forever.
            sb.AppendLine("#extra=1");
            foreach (var l in doc.Lines)
            {
                int min = (int)(l.Time / 60);
                double sec = l.Time - min * 60;
                string stamp = string.Format(CultureInfo.InvariantCulture, "[{0:00}:{1:00.00}]", min, sec);
                sb.AppendLine(stamp + l.Text);
                if (l.Extras == null) continue;
                foreach (var x in l.Extras)
                {
                    if (x == null || string.IsNullOrEmpty(x.Text)) continue;
                    sb.AppendLine(stamp + "[" + LyricExtraUtil.Tag(x.Kind) + (x.Lang ?? "") + "]" + x.Text);
                }
            }
            return sb.ToString();
        }

        static bool IsIgnorableLrcBody(string body)
        {
            if (string.IsNullOrEmpty(body)) return true;
            // A body that is nothing but a bracketed tag ("[ar:…]", "[ti:…]") is metadata.
            if (body[0] == '[' && body[body.Length - 1] == ']') return true;
            if (MetaRx.IsMatch(body)) return true;
            if (CreditRx.IsMatch(body)) return true;
            if (IsCredit(body)) return true;
            return false;
        }

        static LyricExtraKind GuessExtraKind(string main, string extra)
        {
            int a = ScriptOf(main);
            int b = ScriptOf(extra);
            if ((a == 1 || a == 2) && b == 4) return LyricExtraKind.Romanization;
            return LyricExtraKind.Translation;
        }

        static bool HasWordChar(string s)
        {
            foreach (char c in s)
                if (char.IsLetterOrDigit(c)) return true;
            return false;
        }
    }
}
