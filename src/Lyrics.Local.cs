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
    public partial class LyricsService
    {

        /// <summary>
        /// Search every source for the current track and hand back the ranked candidates instead
        /// of silently picking one. The card only shows a single line, so when the guess is wrong
        /// the user has no way to tell which song we actually matched - this list is that view.
        /// </summary>
        public List<LyricChoice> Candidates(string title, string artist, double duration)
        {
            // Every source is queried in parallel: each one may need a second, looser attempt,
            // and doing them one after another kept the picker on "searching" for ~8 seconds.
            // The slot arrays must follow the list length: they were hard-coded to two while the
            // third source was added, so the loop threw IndexOutOfRangeException on "kugou" and
            // the candidate list stayed empty (v0.5.9 and earlier).
            string[] sources = new string[] { "qq", "netease", "kugou" };
            var results = new List<Cand>[sources.Length];
            var threads = new System.Threading.Thread[sources.Length];
            for (int i = 0; i < sources.Length; i++)
            {
                int slot = i;
                string src = sources[i];
                threads[i] = new System.Threading.Thread(delegate()
                {
                    try { results[slot] = Search(src, title, artist, duration); }
                    catch (Exception ex) { Log("  " + src + " search fail " + ex.GetType().Name + " " + ex.Message + " | " + Frames(ex)); results[slot] = new List<Cand>(); }
                });
                threads[i].IsBackground = true;
                threads[i].Start();
            }
            var outp = new List<LyricChoice>();
            for (int i = 0; i < threads.Length; i++)
            {
                threads[i].Join(3500);
                List<Cand> list = results[i];
                if (list == null) continue;
                foreach (Cand c in list)
                {
                    // Below this the entry is noise (same word in an unrelated title); keeping it
                    // would only make the list longer, not more useful.
                    if (c.Score < 0.35) continue;
                    outp.Add(new LyricChoice
                    {
                        Source = sources[i],
                        Id = c.Id,
                        Title = c.Name,
                        Artist = c.Artist,
                        Dur = c.Dur,
                        Score = c.Score
                    });
                }
            }
            outp.Sort(delegate (LyricChoice x, LyricChoice y) { return y.Score.CompareTo(x.Score); });
            // The same recording is usually offered by both sources; keep the higher score once.
            var seen = new Dictionary<string, bool>();
            var dedup = new List<LyricChoice>();
            foreach (LyricChoice c in outp)
            {
                string k = TextUtil.Clean(c.Title) + "|" + TextUtil.Clean(c.Artist);
                if (seen.ContainsKey(k)) continue;
                seen[k] = true;
                dedup.Add(c);
            }
            if (dedup.Count > 12) dedup.RemoveRange(12, dedup.Count - 12);
            Log("  candidates " + dedup.Count + " for " + title);
            return dedup;
        }

        static bool HasCjk(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            foreach (char c in s)
            {
                if (c >= 0x3040 && c <= 0x30FF) return true;   // kana
                if (c >= 0x3400 && c <= 0x9FFF) return true;   // CJK ideographs
                if (c >= 0xAC00 && c <= 0xD7AF) return true;   // hangul
            }
            return false;
        }

        // CJK titles are best served by the Chinese services, latin titles by lrclib.
        static string[] PreferredSources(string title)
        {
            if (HasCjk(title)) return new string[] { "qq", "netease", "kugou", "lrclib" };
            return new string[] { "lrclib", "qq", "netease", "kugou" };
        }

        // Apple Music sometimes reports "Artist — Album"; only the artist half identifies a song.
        static string ArtistOnly(string artist)
        {
            string a = artist ?? "";
            string album;
            TextUtil.SplitArtistAlbum(a, out a, out album);
            return a;
        }

        // "A, B" / "A feat. B" / "A & B" -> "A": the lead artist. A file name often carries just
        // the lead while the player lists every collaborator (and vice versa).
        static string PrimaryArtist(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            string[] marks = new string[] { ",", "、", " feat", " ft.", " & ", " / ", " vs ", " x " };
            int cut = raw.Length;
            foreach (string m in marks)
            {
                int i = raw.IndexOf(m, StringComparison.OrdinalIgnoreCase);
                if (i > 0 && i < cut) cut = i;
            }
            return raw.Substring(0, cut);
        }

        // Position of the " - " / " – " / " — " separator in a raw file name, -1 when absent.
        // Kind is 3 chars for all three spellings.
        static int FindSep(string name, int start, out int len)
        {
            len = 3;
            int a = name.IndexOf(" - ", start, StringComparison.Ordinal);
            int b = name.IndexOf(" – ", start, StringComparison.Ordinal);
            int c = name.IndexOf(" — ", start, StringComparison.Ordinal);
            int i = a;
            if (i < 0 || (b >= 0 && b < i)) i = b;
            if (i < 0 || (c >= 0 && c < i)) i = c;
            return i > 0 ? i : -1;
        }

        static LyricDoc TryLocal(string title, string artist, double duration)
        {
            try
            {
                string dir = LocalDir;
                if (!Directory.Exists(dir)) return null;
                string want = TextUtil.Clean(TextUtil.StripBrackets(title));
                if (want.Length == 0) return null;
                // The playing artist, with the "Artist — Album" tail Apple Music sometimes puts
                // in the artist field removed. Used to tell two same-titled songs apart.
                string rawArtist = TextUtil.StripBrackets(ArtistOnly(artist));
                string wantArtist = TextUtil.Clean(rawArtist);
                string wantLead = TextUtil.Clean(PrimaryArtist(rawArtist));
                string bestPath = null;
                double bestSim = 0;
                double bestArtistSim = -1;
                foreach (string f in Directory.GetFiles(dir, "*.lrc"))
                {
                    string name = Path.GetFileNameWithoutExtension(f);
                    string n = TextUtil.Clean(name);
                    double sim = TextUtil.Similar(want, n);
                    // "Title - Artist.lrc" or "Artist - Title.lrc": score both halves, treating
                    // the one that matches the title as the title and the other as the artist.
                    // Clean() turns the separator into a space, so the split has to happen on the
                    // raw file name -- matching on `n` alone never finds " - " at all.
                    string artistPart = null;
                    string artistRaw = null;
                    int sepLen;
                    int cut;
                    int scan = 0;
                    bool split = false;
                    double splitSim = -1;
                    while ((cut = FindSep(name, scan, out sepLen)) > 0)
                    {
                        string rawLeft = TextUtil.StripBrackets(name.Substring(0, cut));
                        string rawRight = TextUtil.StripBrackets(name.Substring(cut + sepLen));
                        string left = TextUtil.Clean(rawLeft);
                        string right = TextUtil.Clean(rawRight);
                        double sl = TextUtil.Similar(want, left);
                        double sr = TextUtil.Similar(want, right);
                        if (sl > splitSim) { splitSim = sl; artistPart = right; artistRaw = rawRight; }
                        if (sr > splitSim) { splitSim = sr; artistPart = left; artistRaw = rawLeft; }
                        split = true;
                        scan = cut + sepLen;
                    }
                    if (split) sim = Math.Max(sim, splitSim);
                    else if (n.StartsWith(want, StringComparison.Ordinal))
                    {
                        // Bare "Title (Live).lrc" carries no artist: keep the prefix shortcut,
                        // but stay below the 1.0 a file naming the right artist scores.
                        sim = Math.Max(sim, 0.90);
                    }
                    double asim = -1;
                    if (artistPart != null && artistPart.Length > 0 && wantArtist.Length > 0)
                    {
                        asim = TextUtil.Similar(wantArtist, artistPart);
                        // Collabs: "A, B" vs "A feat. B" share only the lead name, so compare the
                        // leading artist too (the edit distance punishes the extra names).
                        string leadPart = TextUtil.Clean(PrimaryArtist(artistRaw));
                        if (wantLead.Length > 0 && leadPart.Length > 0)
                            asim = Math.Max(asim, TextUtil.Similar(wantLead, leadPart));
                        if (wantArtist.Length >= 2 && artistPart.Length >= 2 &&
                            (artistPart.Contains(wantArtist) || wantArtist.Contains(artistPart)))
                            asim = Math.Max(asim, 0.95);
                        if (asim < 0.45 && sim >= 0.80)
                        {
                            // Same title, a different artist: this file belongs to another song.
                            // Without this the two files tie at 0.95 and directory order decides.
                            sim = 0.60;
                            Log("  local skip same-title other artist " +
                                Path.GetFileName(f) + " asim=" + F2(asim));
                        }
                    }
                    // Equal scores: prefer the file whose artist half actually matches.
                    if (sim > bestSim + 1e-6 ||
                        (Math.Abs(sim - bestSim) <= 1e-6 && asim > bestArtistSim))
                    {
                        bestSim = sim; bestPath = f; bestArtistSim = asim;
                    }
                }
                if (bestPath == null || bestSim < 0.80) return null;
                var doc = Parse(ReadTextSmart(bestPath), "local", title, artist);
                if (doc.Lines.Count == 0 && !doc.Instrumental)
                {
                    Log("  local file has no timed lines (plain text?) " +
                        Path.GetFileName(bestPath) + " sim=" + F2(bestSim));
                    return doc;
                }
                doc.Matched = Path.GetFileNameWithoutExtension(bestPath);
                // A user-supplied file is trusted: no duration sanity check (pass 0 to skip it).
                doc = Sanitize(doc, title, artist, 0);
                Log("  local candidate " + Path.GetFileName(bestPath) + " sim=" + F2(bestSim) + " lines=" + doc.Lines.Count);
                return doc;
            }
            catch { return null; }
        }

        /// <summary>Cheap fingerprint of the user's .lrc folder (names, sizes, write stamps).
        /// The card polls it about once a second so a file edited or dropped in during playback
        /// can be picked up without a network lookup or a "searching" flash.</summary>
        public static string LocalSignature()
        {
            return LocalSignatureOf(LocalDir);
        }

        /// <summary>Copy a user-chosen .lrc into data\lrc under the song/artist filename so the
        /// existing authoritative-local lookup and the hot-reload watcher pick it up. Returns the
        /// destination file name (not the full path) in message; never logs a source path.</summary>
        internal static bool ImportLocalFile(string sourcePath, string title, string artist, out string message)
        {
            message = "";
            try
            {
                if (string.IsNullOrEmpty(sourcePath) || !File.Exists(sourcePath))
                {
                    message = "file not found";
                    return false;
                }
                if (string.IsNullOrEmpty(title)) title = Path.GetFileNameWithoutExtension(sourcePath);
                string safeTitle = LocalFileName(title);
                string safeArtist = LocalFileName(artist ?? "");
                string baseName = safeArtist.Length > 0 ? safeTitle + " - " + safeArtist : safeTitle;
                if (baseName.Length == 0) baseName = "lyric";
                Directory.CreateDirectory(LocalDir);
                string dest = Path.Combine(LocalDir, baseName + ".lrc");
                if (!string.Equals(Path.GetFullPath(sourcePath), Path.GetFullPath(dest), StringComparison.OrdinalIgnoreCase))
                    File.Copy(sourcePath, dest, true);
                message = Path.GetFileName(dest);
                Log("  import local " + message);
                return true;
            }
            catch (Exception ex)
            {
                message = ex.Message;
                return false;
            }
        }

        static string LocalFileName(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var bad = Path.GetInvalidFileNameChars();
            var sb = new StringBuilder(s.Length);
            bool space = false;
            foreach (char c in s)
            {
                if (c == '\r' || c == '\n' || c == '\t') continue;
                if (Array.IndexOf(bad, c) >= 0)
                {
                    if (!space) { sb.Append(' '); space = true; }
                    continue;
                }
                sb.Append(c);
                space = c == ' ';
            }
            return sb.ToString().Trim().TrimEnd('.');
        }

        internal static string LocalSignatureOf(string dir)
        {
            try
            {
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return "";
                string[] files = Directory.GetFiles(dir, "*.lrc");
                Array.Sort(files, StringComparer.OrdinalIgnoreCase);
                unchecked
                {
                    ulong h = 1469598103934665603UL;
                    foreach (string f in files)
                    {
                        FileInfo fi = new FileInfo(f);
                        if (!fi.Exists) continue;
                        string line = fi.Name + "|" + fi.Length.ToString(CultureInfo.InvariantCulture)
                            + "|" + fi.LastWriteTimeUtc.Ticks.ToString(CultureInfo.InvariantCulture) + "\n";
                        for (int i = 0; i < line.Length; i++)
                        {
                            h ^= line[i];
                            h *= 1099511628211UL;
                        }
                    }
                    return h.ToString("x16", CultureInfo.InvariantCulture);
                }
            }
            catch { return ""; }
        }

        /// <summary>Read only the user's own .lrc folder. Used by the live folder watcher; it must
        /// never fall through to the network or write a cache entry.</summary>
        public LyricDoc GetLocalOnly(string title, string artist, double duration)
        {
            try
            {
                LyricDoc own = TryLocal(title, artist, duration);
                if (own == null || (own.Lines.Count < 3 && !own.Instrumental)) return null;
                own.Score = 1.0;
                Log("  take local " + own.Matched + " lines=" + own.Lines.Count +
                    " instr=" + own.Instrumental + " (hot reload)");
                RememberDoc(title, artist, own);
                return own;
            }
            catch { return null; }
        }

    }
}
