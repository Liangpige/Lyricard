// ---------------------------------------------------------------------------
// Lyrics.cs
//
/// Lyric fetching, parsing and matching: local .lrc first, then QQ / NetEase / lrclib
/// in parallel. Also holds the scoring rules that decide whether a candidate is good
/// enough to show (a wrong lyric is worse than no lyric).
// ---------------------------------------------------------------------------
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace Amc
{
    /// <summary>One timed lyric line (row-level LRC, no per-word timing).</summary>
    public class LyricLine
    {
        public double Time;
        public string Text = "";
        /// <summary>Per-character/phrase timing from AMLL TTML; empty for plain LRC.</summary>
        public List<LyricWord> Words;
        /// <summary>Translations/romanizations attached to this sung line, in source order.</summary>
        public List<LyricExtra> Extras;
    }

    /// <summary>One timed span inside a lyric line (a character or a short phrase).</summary>
    public class LyricWord
    {
        public double Start;
        public double End;
        public string Text = "";
    }

    public class LyricDoc
    {
        public List<LyricLine> Lines = new List<LyricLine>();
        public string Source = "";
        public string Matched = "";
        public bool Instrumental;
        /// <summary>Score the matcher gave this document when it was picked (0 when unknown).</summary>
        public double Score;
        /// <summary>True once this document was fetched with the extra-line request (cache marker #extra=1).</summary>
        public bool ExtraChecked;
        /// <summary>Cache format version for extras (#extra=N). 3 keeps translations
        /// identical to the original so the "show same-text translations" switch can work.</summary>
        public int ExtraFormat;
    }

    /// <summary>One search hit before the lyric body is fetched, with its match components.</summary>
    public class Cand
    {
        public string Src = "";
        public string Id = "";
        public string Name = "";
        public string Artist = "";
        public string Album = "";        // the catalogue's album name (netease/lrclib/itunes)
        public string AlbumArtist = "";  // usually empty: only QQ/Apple expose it
        public double Dur;
        public double Score;
        public double TitleSim;
        public double ArtistSim;
        public double AlbumSim;          // -1 when either side has no album
        public TextUtil.MatchType Match = TextUtil.MatchType.None;
        public double DurSim;    // -1 when either side has no running time
        public bool VersionDiff; // same base title but different version tag (live/remix/伴奏…)
        public bool InstrName;   // provider says "纯音乐 / 伴奏 / instrumental" in the title
    }

    /// <summary>
    /// The lyric pipeline: local .lrc first, then QQ / NetEase / lrclib queried in parallel, the
    /// first acceptable result wins (with a short grace window for a better one), everything is
    /// sanitised and cached under <c>data\lyrics</c>.
    /// </summary>
    /// <summary>One row in the manual lyric picker.</summary>
    public class LyricChoice
    {
        public string Source = "";
        public string Id = "";
        public string Title = "";
        public string Artist = "";
        public double Dur;
        public double Score;
    }
}
