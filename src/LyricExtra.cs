// ---------------------------------------------------------------------------
// LyricExtra.cs
//
// Pure helpers for translation / romanization rows and the configurable order
// in which they (and the next original line) fill the slots below the active
// lyric line. No WPF and no network here, so smoke tests can exercise them.
// ---------------------------------------------------------------------------
using System;
using System.Collections.Generic;

namespace Amc
{
    public enum LyricExtraKind
    {
        Translation,
        Romanization
    }

    /// <summary>One translation or romanization attached to a sung lyric line.</summary>
    public class LyricExtra
    {
        public LyricExtraKind Kind;
        /// <summary>BCP-47 language tag (zh-Hans / zh-Hant / en / ja-Latn); empty when the source gives none.</summary>
        public string Lang = "";
        public string Text = "";
    }

    public static class LyricExtraUtil
    {
        public const string TokenTranslation = "translation";
        public const string TokenNext = "next";
        public const string TokenRomanization = "romanization";
        public const string DefaultOrder = "translation,next,romanization";

        /// <summary>Parse the comma-separated type order, dropping unknown/duplicate tokens; an empty result becomes the default order.</summary>
        public static string[] ParseOrder(string order)
        {
            List<string> list = new List<string>();
            if (!string.IsNullOrEmpty(order))
            {
                string[] parts = order.Split(',');
                for (int i = 0; i < parts.Length; i++)
                {
                    string token = parts[i].Trim().ToLowerInvariant();
                    if (token != TokenTranslation && token != TokenNext && token != TokenRomanization) continue;
                    if (!list.Contains(token)) list.Add(token);
                }
            }
            if (list.Count == 0)
            {
                list.Add(TokenTranslation);
                list.Add(TokenNext);
                list.Add(TokenRomanization);
            }
            return list.ToArray();
        }

        public static string NormalizeOrder(string order)
        {
            return string.Join(",", ParseOrder(order));
        }

        /// <summary>LRC tag prefix for an extra row: [&gt;lang] translation, [&lt;lang] romanization.</summary>
        public static string Tag(LyricExtraKind kind)
        {
            return kind == LyricExtraKind.Romanization ? "<" : ">";
        }

        public static string KindToken(LyricExtraKind kind)
        {
            return kind == LyricExtraKind.Romanization ? TokenRomanization : TokenTranslation;
        }

        public static bool Add(LyricLine line, LyricExtraKind kind, string lang, string text)
        {
            if (line == null || string.IsNullOrEmpty(text)) return false;
            string label = (lang ?? "").Trim();
            if (line.Extras == null) line.Extras = new List<LyricExtra>();
            for (int i = 0; i < line.Extras.Count; i++)
            {
                LyricExtra old = line.Extras[i];
                if (old != null && old.Kind == kind && SameLang(old.Lang, label) && old.Text == text) return false;
            }
            line.Extras.Add(new LyricExtra { Kind = kind, Lang = label, Text = text });
            return true;
        }

        public static bool HasExtra(LyricLine line, LyricExtraKind kind)
        {
            return PickText(line, kind, "") != null;
        }

        public static int CountExtras(IList<LyricLine> lines)
        {
            int n = 0;
            if (lines == null) return 0;
            for (int i = 0; i < lines.Count; i++)
                if (lines[i] != null && lines[i].Extras != null) n += lines[i].Extras.Count;
            return n;
        }

        /// <summary>
        /// Extras of one kind ordered by language preference. With a configured language:
        /// exact tag, language prefix, untagged. With an empty language: zh-Hans, zh-Hant,
        /// zh, untagged, then source order. Multiple entries of the same language keep source order.
        /// </summary>
        public static List<LyricExtra> GetExtras(LyricLine line, LyricExtraKind kind, string language)
        {
            List<LyricExtra> hits = new List<LyricExtra>();
            if (line == null || line.Extras == null) return hits;
            string want = NormLang(language);
            bool custom = want.Length > 0;
            if (custom)
            {
                for (int i = 0; i < line.Extras.Count; i++)
                {
                    LyricExtra e = line.Extras[i];
                    if (e != null && e.Kind == kind && Score(e.Lang, want) > 0) hits.Add(e);
                }
                hits.Sort(delegate(LyricExtra a, LyricExtra b)
                {
                    int d = Score(b.Lang, want).CompareTo(Score(a.Lang, want));
                    return d != 0 ? d : IndexOf(line, a).CompareTo(IndexOf(line, b));
                });
                return hits;
            }
            for (int i = 0; i < line.Extras.Count; i++)
            {
                LyricExtra e = line.Extras[i];
                if (e != null && e.Kind == kind) hits.Add(e);
            }
            hits.Sort(delegate(LyricExtra a, LyricExtra b)
            {
                int d = AutoScore(b.Lang).CompareTo(AutoScore(a.Lang));
                return d != 0 ? d : IndexOf(line, a).CompareTo(IndexOf(line, b));
            });
            return hits;
        }

        public static string PickText(LyricLine line, LyricExtraKind kind, string language)
        {
            List<LyricExtra> hits = GetExtras(line, kind, language);
            for (int i = 0; i < hits.Count; i++)
                if (!string.IsNullOrEmpty(hits[i].Text)) return hits[i].Text;
            return null;
        }

        /// <summary>A translation made only of punctuation/symbols (for example QQ's "//")
        /// carries no actual translation. Real text in any script has letter/digit chars.</summary>
        public static bool IsPlaceholderText(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            string s = text.Trim();
            if (s.Length == 0) return false;
            for (int i = 0; i < s.Length; i++)
                if (char.IsLetterOrDigit(s[i])) return false;
            return true;
        }

        /// <summary>Pick a translation/romanization for display. Real text wins over a
        /// placeholder; when only a placeholder translation exists and the switch is on,
        /// return the original sung line so the translation row can show it instead.
        /// A translation identical to the original is treated as hidden unless
        /// showSameText is on; identical romanization is still filtered out by Sanitize.</summary>
        public static string PickDisplay(LyricLine line, LyricExtraKind kind, string language,
            bool placeholderOriginal, bool showSameText)
        {
            List<LyricExtra> hits = GetExtras(line, kind, language);
            bool placeholderFound = false;
            string original = line != null ? (line.Text ?? "").Trim() : "";
            for (int i = 0; i < hits.Count; i++)
            {
                if (hits[i] == null || string.IsNullOrEmpty(hits[i].Text)) continue;
                if (kind == LyricExtraKind.Translation && IsPlaceholderText(hits[i].Text))
                {
                    placeholderFound = true;
                    continue;
                }
                if (kind == LyricExtraKind.Translation && !showSameText &&
                    string.Equals(hits[i].Text.Trim(), original, StringComparison.Ordinal)) continue;
                return hits[i].Text;
            }
            if (kind == LyricExtraKind.Translation && placeholderFound && placeholderOriginal &&
                line != null)
                return line.Text ?? "";
            return null;
        }

        static int IndexOf(LyricLine line, LyricExtra e)
        {
            if (line == null || line.Extras == null) return 0;
            for (int i = 0; i < line.Extras.Count; i++)
                if (object.ReferenceEquals(line.Extras[i], e)) return i;
            return 0;
        }

        static int Score(string lang, string want)
        {
            string a = NormLang(lang);
            if (a.Length == 0) return 1;
            if (a == want) return 3;
            if (a.StartsWith(want + "-", StringComparison.Ordinal) ||
                want.StartsWith(a + "-", StringComparison.Ordinal)) return 2;
            return 0;
        }

        static int AutoScore(string lang)
        {
            string a = NormLang(lang);
            if (a == "zh-hans") return 5;
            if (a == "zh-hant") return 4;
            if (a == "zh") return 3;
            if (a.Length == 0) return 2;
            return 1;
        }

        static bool SameLang(string a, string b)
        {
            return NormLang(a) == NormLang(b);
        }

        static string NormLang(string lang)
        {
            return (lang ?? "").Trim().Replace('_', '-').ToLowerInvariant();
        }
    }
}
