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

        /// <summary>Fetch the body for one explicit candidate (the user picked it).</summary>
        public LyricDoc Fetch(LyricChoice ch, string title, string artist, double duration)
        {
            if (ch == null) return null;
            var c = new Cand { Src = ch.Source, Id = ch.Id, Name = ch.Title, Artist = ch.Artist, Dur = ch.Dur };
            LyricDoc doc = FetchLyric(c);
            if (doc == null) return null;
            doc = Sanitize(doc, title, artist, duration);
            doc.Matched = ch.Title + " - " + ch.Artist;
            Log("  manual pick " + ch.Source + " " + doc.Matched + " lines=" + doc.Lines.Count);
            return doc;
        }

        // Search + fetch inside one source. Stops at the first candidate that survives the
        // "same song" gate AND yields >= 3 lyric lines.
        static SrcResult TrySource(string src, string title, string artist, double duration, string album = "")
        {
            var res = new SrcResult();
            res.Src = src;
            if (src == "lrclib")
            {
                var lr = TryLrclib(title, artist, duration);
                if (lr != null)
                {
                    lr = Sanitize(lr, title, artist, duration);
                    if (lr.Lines.Count >= 3) { lr.Matched = title + " - " + artist; res.Doc = lr; res.Score = 0.90; }
                    else if (lr.Instrumental) res.Instr = lr;
                }
                return res;
            }

            List<Cand> cands = Search(src, title, artist, duration, album);
            Cand fallback = null;
            int tried = 0;
            foreach (var c in cands)
            {
                if (tried >= 4) break;
                tried++;
                // One weighted verdict instead of three separate booleans: the old code let a
                // strong title paper over a wrong artist as long as *either* artist or length
                // looked plausible, which is how a same-name song ended up on screen.
                // Tight on purpose: 0.80 of the available signal, and the title itself must be close.
                // Album bonus: an exact title on the exact album is the same recording even when
                // the artist field is a mess ("Various Artists", "群星", a compilation rebrand).
                // Only that one extra door opens - everything else still needs the 0.80 gate.
                bool albumBonus = TextUtil.AlbumBonus(c.TitleSim, c.AlbumSim, c.DurSim);

                bool accept = (c.Score >= 0.80 && c.TitleSim >= 0.72) || albumBonus;
                if (accept && c.Dur > 0) RememberDuration(title, artist, c.Dur);
                if (!accept)
                {
                    Log("  skip " + c.Src + " " + c.Name + " - " + c.Artist
                        + " ts=" + F2(c.TitleSim) + " as=" + F2(c.ArtistSim)
                        + " dd=" + (c.DurSim < 0 ? "na" : F2(c.DurSim))
                        + " al=" + (c.AlbumSim < 0 ? "na" : F2(c.AlbumSim))
                        + (c.VersionDiff ? " ver" : "") + " norm=" + F2(c.Score));
                    // Covers and obscure uploads often have no candidate with a matching
                    // artist at all. Remember the best exact-title one so that a total miss
                    // can still fall back to the original song's lyrics instead of nothing.
                    if (c.TitleSim >= 0.98 && (fallback == null || c.Score > fallback.Score))
                        fallback = c;
                    continue;
                }
                Log("  pick " + c.Src + " " + c.Name + " - " + c.Artist
                    + " mt=" + c.Match + (albumBonus ? " (album bonus)" : "") + " score=" + F2(c.Score));
                var doc = FetchLyric(c);
                if (doc == null) { Log("  nolyr " + c.Src + " " + c.Name); continue; }
                doc = Sanitize(doc, title, artist, duration);
                doc.Matched = c.Name + " - " + c.Artist;
                if (c.InstrName && doc.Lines.Count < 3) doc.Instrumental = true;
                if (doc.Lines.Count >= 3) { res.Doc = doc; res.Score = c.Score; return res; }
                if (doc.Instrumental && res.Instr == null) res.Instr = doc;
                Log("  reject " + c.Src + " " + c.Name + " lines=" + doc.Lines.Count + " instr=" + doc.Instrumental);
            }

            // Nothing looked like the same recording. A cover or a niche upload still plays
            // the same song, so show the exact-title candidate we set aside instead of an
            // empty lyric line. Logged, because this is the one path that can pair a song
            // with a different artist's lyrics.
            if (fallback != null)
            {
                // Last-resort path: skip TTML here. The LRC alone is enough for a cover or a
                // niche upload, and waiting for a second request is exactly the latency that
                // makes a song's first line miss its window.
                var fb = FetchLyric(fallback, true);
                if (fb != null)
                {
                    fb = Sanitize(fb, title, artist, duration);
                    fb.Matched = fallback.Name + " - " + fallback.Artist;
                    if (fb.Lines.Count >= 3)
                    {
                        Log("  fallback exact-title " + fallback.Name + " - " + fallback.Artist
                            + " (no artist match)");
                        res.Doc = fb;
                        res.Score = fallback.Score - 0.15;
                        return res;
                    }
                }
            }
            return res;
        }

        static List<Cand> SearchRaw(string src, string q, string title, string artist, double duration, string album = "")
        {
            var outp = new List<Cand>();
            if (src == "kugou")
            {
                // Kugou's search answer mixes encodings per field: the same page can be UTF-8
                // for one song and GB18030 for the next. Both readings are parsed below and the
                // scorer decides - a mojibake title scores ~0 and is dropped, a good one is a
                // source we would otherwise not have. (Until 0.4.8 Chinese titles skipped Kugou
                // entirely, which cost one of four sources on exactly the songs that need them.)
                string url = "https://mobiles.kugou.com/api/v3/search/song?format=json&showtype=1&page=1&pagesize=12&keyword="
                             + Uri.EscapeDataString(q);
                byte[] bytes = GetBytes(url, "https://www.kugou.com/", 6);
                if (bytes == null || bytes.Length == 0) return outp;
                // The same endpoint answers UTF-8 for some songs and GB18030 for others, and a
                // wrong guess turns every title into mojibake that scores 0. Decode both ways and
                // keep whichever reading actually matches what we asked for.
                string asUtf8 = Encoding.UTF8.GetString(bytes);
                string asGbk = null;
                try { asGbk = Encoding.GetEncoding(936).GetString(bytes); }
                catch { }
                AddKugou(outp, asUtf8, title, artist, duration);
                if (outp.Count == 0 && asGbk != null) AddKugou(outp, asGbk, title, artist, duration);
                return outp;
            }

            if (src == "netease")
            {
                string url = "https://music.163.com/api/search/get/web?type=1&limit=12&s=" + Uri.EscapeDataString(q);
                string body = Get(url, null);
                if (string.IsNullOrEmpty(body)) return outp;
                var root = J.Parse(body);
                var songs = root["result"] != null ? root["result"].Arr("songs") : null;
                if (songs == null) return outp;
                foreach (var s in songs)
                {
                    string nm = s.Str("name");
                    var al = s.Arr("artists");
                    string ar = "";
                    if (al != null)
                    {
                        var names = new List<string>();
                        foreach (var a in al) names.Add(a.Str("name"));
                        ar = string.Join(" / ", names.ToArray());
                    }
                    double durMs = s.Num("duration", 0);
                    var c = new Cand();
                    c.Src = "netease";
                    c.Id = ((long)s.Num("id", 0)).ToString(CultureInfo.InvariantCulture);
                    c.Name = nm;
                    c.Artist = ar;
                    // NetEase returns the album as a nested object; it is the only extra
                    // signal we get for free, so the fifth dimension works for this source.
                    var alb = s["album"];
                    if (alb != null) c.Album = alb.Str("name");
                    c.InstrName = LooksInstrumental(nm);
                    c.Dur = durMs / 1000.0;
                    Score(title, artist, duration, c, album);
                    if (c.Score >= 0.5) outp.Add(c);
                }
                return outp;
            }

            if (src == "itunes")
            {
                // Apple's public Search API: no key, no auth, one request. It carries the same
                // track length as NetEase to the millisecond (both read the label's delivery),
                // and it knows releases the Chinese catalogues miss - which is exactly the case
                // where our own probe used to give up and fall back to a lyric-timestamp guess.
                string url = "https://itunes.apple.com/search?media=music&entity=song&limit=12&term="
                             + Uri.EscapeDataString(q);
                string body = Get(url, null);
                if (string.IsNullOrEmpty(body)) return outp;
                int ib = body.IndexOf('{');
                if (ib < 0) return outp;
                var root = J.Parse(body.Substring(ib));
                var songs = root != null ? root.Arr("results") : null;
                if (songs == null) return outp;
                // Apple's catalogue carries a lot of covers and karaoke uploads of Chinese
                // titles, and those come with a different running time (a 240 s cover of a
                // 275 s song). An artist name can also arrive romanised ("Chen Li"), so a
                // per-hit score cannot tell the right one from the cover. What does hold up is
                // agreement: the real master is listed several times at the same length, while
                // the wrong uploads each sit at their own. So only accept an exact-title hit
                // when at least two of them agree within 1.5 s - otherwise hand nothing back
                // and let the caller keep its own guess.
                var hits = new List<Cand>();
                foreach (var s in songs)
                {
                    string nm = s.Str("trackName");
                    string ar = s.Str("artistName");
                    double durMs = s.Num("trackTimeMillis", 0);
                    if (string.IsNullOrEmpty(nm) || durMs <= 0) continue;
                    var c = new Cand();
                    c.Src = "itunes";
                    c.Id = ((long)s.Num("trackId", 0)).ToString(CultureInfo.InvariantCulture);
                    c.Name = nm;
                    c.Artist = ar;
                    c.Album = s.Str("collectionName");   // iTunes Search always ships it
                    c.InstrName = LooksInstrumental(nm);
                    c.Dur = durMs / 1000.0;
                    Score(title, artist, duration, c, album);
                    if (c.TitleSim >= 0.95) hits.Add(c);
                }
                for (int i = 0; i < hits.Count; i++)
                {
                    int agree = 1;
                    for (int j = 0; j < hits.Count; j++)
                    {
                        if (i == j) continue;
                        if (Math.Abs(hits[j].Dur - hits[i].Dur) <= 1.5) agree++;
                    }
                    bool solo = hits.Count == 1 && hits[i].ArtistSim >= 0.5;
                    if (agree >= 2 || solo) outp.Add(hits[i]);
                }
                return outp;
            }

            string qurl = "https://c.y.qq.com/soso/fcgi-bin/client_search_cp?format=json&n=10&w=" + Uri.EscapeDataString(q);
            string qbody = Get(qurl, "https://y.qq.com/");
            if (string.IsNullOrEmpty(qbody)) return outp;
            int kb = qbody.IndexOf('{');
            if (kb < 0) return outp;
            var qroot = J.Parse(qbody.Substring(kb));
            var qsongs = (qroot["data"] != null && qroot["data"]["song"] != null) ? qroot["data"]["song"].Arr("list") : null;
            if (qsongs == null) return outp;
            foreach (var s in qsongs)
            {
                string nm = s.Str("songname");
                var singer = s.Arr("singer");
                string ar = "";
                if (singer != null)
                {
                    var names = new List<string>();
                    foreach (var a in singer) names.Add(a.Str("name"));
                    ar = string.Join(" / ", names.ToArray());
                }
                var c = new Cand();
                c.Src = "qq";
                c.Id = s.Str("songmid");
                c.Name = nm;
                c.Artist = ar;
                c.InstrName = LooksInstrumental(nm);
                c.Dur = s.Num("interval", 0);
                Score(title, artist, duration, c, album);
                if (c.Score >= 0.5 && !string.IsNullOrEmpty(c.Id)) outp.Add(c);
            }
            return outp;
        }

        static void AddKugou(List<Cand> outp, string body, string title, string artist, double duration, string album = "")
        {
            if (string.IsNullOrEmpty(body)) return;
            int b = body.IndexOf('{');
            if (b < 0) return;
            J parsed;
            try { parsed = J.Parse(body.Substring(b)); }
            catch { return; }
            if (parsed == null) return;
            var root = parsed;
            var info = (root["data"] != null) ? root["data"].Arr("info") : null;
            if (info == null || info.Count == 0) return;
            foreach (var s in info)
            {
                string nm = s.Str("songname");
                var c = new Cand();
                c.Src = "kugou";
                c.Id = s.Str("hash");
                c.Name = nm;
                c.Artist = s.Str("singername");
                c.InstrName = LooksInstrumental(nm);
                c.Dur = s.Num("duration", 0);
                Score(title, artist, duration, c, album);
                if (c.Score >= 0.5 && !string.IsNullOrEmpty(c.Id)) outp.Add(c);
            }
            Log("  kugou parse -> " + outp.Count.ToString(CultureInfo.InvariantCulture) +
                (outp.Count > 0 ? " first=" + outp[0].Name + " - " + outp[0].Artist + " d=" + F2(outp[0].Dur) : ""));
        }

        static void SortCands(List<Cand> list)
        {
            list.Sort(delegate (Cand x, Cand y) { return y.Score.CompareTo(x.Score); });
        }

        static List<Cand> Search(string src, string title, string artist, double duration, string album = "")
        {
            var list = new List<Cand>();
            try
            {
                // 阶梯降级：标题+艺人 -> 折叠版 -> 纯标题 -> 折叠纯标题。
                // 第一档命中够好（>= 0.85）就停；后面的档只在「搜不到 / 分数不够」时才发，
                // 免得每个源都多花两三次请求把 6 秒预算吃光。
                string[] queries = TextUtil.SearchQueries(title, artist);
                var sw = new System.Diagnostics.Stopwatch();
                for (int i = 0; i < queries.Length; i++)
                {
                    if (i > 0)
                    {
                        if (list.Count > 0 && list[0].Score >= 0.85) break;
                        // 已经花掉两秒多就别再试陌生关键词了：整源超时是 6 秒。
                        if (list.Count > 0 && sw.ElapsedMilliseconds > 2200) break;
                        if (sw.ElapsedMilliseconds > 4000) break;
                    }
                    sw.Start();
                    var more = SearchRaw(src, queries[i], title, artist, duration, album);
                    sw.Stop();
                    foreach (var c in more)
                    {
                        bool dup = false;
                        foreach (var x in list) if (x.Id == c.Id) { dup = true; break; }
                        if (!dup) list.Add(c);
                    }
                    SortCands(list);
                    if (i > 0) Log("  " + src + " query#" + (i + 1) + " top "
                        + (list.Count > 0 ? list[0].Score.ToString("0.00", CultureInfo.InvariantCulture) : "-"));
                }
                if (list.Count > 0) Log("  " + src + " top " + list[0].Score.ToString("0.00", CultureInfo.InvariantCulture) + " " + list[0].Name + " - " + list[0].Artist + " [" + list.Count + "]");
                else Log("  " + src + " no candidate");
            }
            catch (Exception ex) { Log("  " + src + " search fail " + ex.GetType().Name + " " + ex.Message + " | " + Frames(ex)); }
            return list;
        }

        static LyricDoc FetchLyric(Cand c, bool quick = false)
        {
            try
            {
                if (c.Src == "netease")
                {
                    // TTML is a candidate, not a shortcut: fetch it alongside the LRC and let
                    // DocScore decide, so a three-line stub in the database cannot displace a
                    // complete LRC just because it is "newer".
                    // Two requests (TTML + LRC) used to run back to back; on a cold first
                    // line that cost a second we did not have. Start TTML on its own thread
                    // and join it before the comparison.
                    LyricDoc tt = null;
                    System.Threading.Thread ttThread = null;
                    if (!quick)
                    {
                        ttThread = new System.Threading.Thread(delegate ()
                        {
                            try { tt = TtmlSource.Fetch(c.Id, "netease"); } catch { }
                        });
                        ttThread.IsBackground = true;
                        ttThread.Start();
                    }

                    string url = "https://music.163.com/api/song/lyric?id=" + c.Id + "&lv=1&tv=-1";
                    string body = Get(url, null);
                    if (ttThread != null) ttThread.Join(2500);
                    if (string.IsNullOrEmpty(body)) return tt;
                    var lj = J.Parse(body);
                    if (body.IndexOf("\"pureMusic\":true", StringComparison.Ordinal) >= 0)
                    {
                        var pm = new LyricDoc();
                        pm.Source = "netease";
                        pm.Instrumental = true;
                        return pm;
                    }
                    string lrc = lj["lrc"] != null ? lj["lrc"].Str("lyric") : null;
                    if (string.IsNullOrEmpty(lrc)) return tt;
                    return Better(tt, Parse(lrc, "netease", c.Name, c.Artist));
                }
                if (c.Src == "kugou")
                {
                    // Two hops: the search endpoint hands out id+accesskey, the download endpoint
                    // returns the LRC as base64 inside JSON.
                    string kw = Uri.EscapeDataString(c.Name + " - " + c.Artist);   // UTF-8, the GBK answer is on the way back
                    string ms = ((int)Math.Round(c.Dur * 1000)).ToString(CultureInfo.InvariantCulture);
                    string s1 = "https://krcs.kugou.com/search?ver=1&man=yes&client=pc&keyword=" + kw +
                                "&duration=" + ms + "&hash=" + Uri.EscapeDataString(c.Id);
                    string b1 = GetFlexible(s1, "https://www.kugou.com/", 6);
                    if (string.IsNullOrEmpty(b1)) return null;
                    var r1 = J.Parse(b1);
                    var cands = r1.Arr("candidates");
                    if (cands == null || cands.Count == 0) return null;
                    string kid = cands[0].Str("id");
                    string key = cands[0].Str("accesskey");
                    if (string.IsNullOrEmpty(kid) || string.IsNullOrEmpty(key)) return null;
                    string s2 = "https://lyrics.kugou.com/download?ver=1&client=pc&fmt=lrc&charset=utf8&id=" +
                                Uri.EscapeDataString(kid) + "&accesskey=" + Uri.EscapeDataString(key);
                    string b2 = GetFlexible(s2, "https://www.kugou.com/", 6);
                    if (string.IsNullOrEmpty(b2)) return null;
                    var r2 = J.Parse(b2);
                    string b64 = r2.Str("content");
                    if (string.IsNullOrEmpty(b64)) return null;
                    string lrc = Encoding.UTF8.GetString(Convert.FromBase64String(b64));
                    if (string.IsNullOrEmpty(lrc)) return null;
                    return Parse(lrc, "kugou", c.Name, c.Artist);
                }
                if (c.Src == "qq")
                {
                    // Same database, different folder: it is keyed by the QQ songmid we already
                    // hold, so the QQ copy of TTML costs one request and no lookup. It competes
                    // with the LRC below on DocScore, it does not replace it.
                    LyricDoc tt = null;
                    System.Threading.Thread ttThread = null;
                    if (!quick)
                    {
                        ttThread = new System.Threading.Thread(delegate ()
                        {
                            try { tt = TtmlSource.Fetch(c.Id, "qq"); } catch { }
                        });
                        ttThread.IsBackground = true;
                        ttThread.Start();
                    }

                    string url = "https://c.y.qq.com/lyric/fcgi-bin/fcg_query_lyric_new.fcg?songmid=" + Uri.EscapeDataString(c.Id) + "&format=json&nobase64=1";
                    string body = Get(url, "https://y.qq.com/");
                    if (ttThread != null) ttThread.Join(2500);
                    if (string.IsNullOrEmpty(body)) return tt;
                    int b = body.IndexOf('{');
                    if (b < 0) return null;
                    var lj = J.Parse(body.Substring(b));
                    string lrc = lj.Str("lyric");
                    if (string.IsNullOrEmpty(lrc)) return tt;
                    return Better(tt, Parse(lrc, "qq", c.Name, c.Artist));
                }
            }
            catch (Exception ex) { Log("  lyric fail " + c.Src + " " + ex.GetType().Name); }
            return null;
        }

        /// <summary>Timed lines plus the span they cover. A stub with three lines scores far
        /// below a complete file, which is the whole point of letting TTML compete.</summary>
        static double DocScore(LyricDoc d)
        {
            if (d == null || d.Lines.Count < 3) return -1.0;
            int n = d.Lines.Count;
            double span = d.Lines[n - 1].Time - d.Lines[0].Time;
            if (span < 0) span = 0;
            return Math.Min(n, 200) * 0.01 + Math.Min(span, 600.0) / 600.0 * 0.50;
        }

        /// <summary>Higher score wins; a tie keeps TTML because its timings come from the
        /// audio pass that produced them. Logs the losing side so the choice is visible.</summary>
        static LyricDoc Better(LyricDoc ttml, LyricDoc lrc)
        {
            if (ttml == null || ttml.Lines.Count < 3) return lrc;
            if (lrc == null || lrc.Lines.Count < 3) return ttml;
            double st = DocScore(ttml);
            double sl = DocScore(lrc);
            bool takeTtml = st >= sl;
            Log("  ttml vs lrc ttml=" + F2(st) + "(" + ttml.Lines.Count + ")"
                + " lrc=" + F2(sl) + "(" + lrc.Lines.Count + ") -> " + (takeTtml ? "ttml" : "lrc"));
            return takeTtml ? ttml : lrc;
        }

        static LyricDoc TryLrclib(string title, string artist, double duration)
        {
            try
            {
                string url = "https://lrclib.net/api/get?track_name=" + Uri.EscapeDataString(TextUtil.SearchTitle(title)) +
                             "&artist_name=" + Uri.EscapeDataString(artist);
                if (duration > 20) url += "&duration=" + ((int)Math.Round(duration)).ToString(CultureInfo.InvariantCulture);
                string body = Get(url, null, 6);
                if (string.IsNullOrEmpty(body)) return null;
                var root = J.Parse(body);
                string synced = root.Str("syncedLyrics");
                if (string.IsNullOrEmpty(synced)) synced = root.Str("plainLyrics");
                if (string.IsNullOrEmpty(synced)) return null;
                var doc = Parse(synced, "lrclib", title, artist);
                doc.Matched = root.Str("trackName") + " - " + root.Str("artistName");
                return doc;
            }
            catch (Exception ex)
            {
                // Do not swallow a broken lrclib response: the caller must know this song was
                // not really answered, so it is not cached as "no lyrics" for six hours.
                _netFail = true;
                Log("  lrclib failed " + ex.GetType().Name + " " + title + " - " + artist);
                return null;
            }
        }

        /// <summary>
        /// Weighted verdict, Lyricify style: title 1, artist 1, duration 1, but only over the
        /// parts both sides actually provide. Duration is a gate, not a tie-breaker: more than
        /// 3.5 s apart is a different recording, unless the title and artist are both exact.
        /// </summary>
        static double Score(string title, string artist, double duration, Cand c, string album = "")
        {
            // Compare every reasonable form of the two titles and keep the best one.
            double ts = TextUtil.Similar(TextUtil.StripBrackets(title), c.Name);
            double t;
            t = TextUtil.Similar(title, c.Name); if (t > ts) ts = t;
            t = TextUtil.Similar(TextUtil.StripBrackets(title), TextUtil.StripBrackets(c.Name)); if (t > ts) ts = t;
            t = TextUtil.Similar(TextUtil.StripDecorations(TextUtil.StripBrackets(title)),
                                 TextUtil.StripDecorations(TextUtil.StripBrackets(c.Name))); if (t > ts) ts = t;

            // (Live) / (DJ版) / (伴奏) are the usual way a wrong lyric slips in: the base title is
            // identical, so the letters agree, but the recording is a minute longer or shorter.
            string vt = VersionTags(title), vc = VersionTags(c.Name);
            bool verDiff = vt != vc;
            if (verDiff && ts > 0.90) ts *= 0.92;

            // Same bait, milder form: the candidate carries a bracket or a " - tail" that our
            // title does not ("(2025北京卫视跨年之夜现场)", "(0.8x版|Single Version|变速版)").
            // The catalogue sometimes has no plain copy at all, so this is a nudge, not a veto:
            // when the studio lyric is there it wins, when it is not we still get something.
            if (!verDiff && ts > 0.90)
            {
                string plainCand = TextUtil.StripDecorations(TextUtil.StripBrackets(c.Name)).Trim();
                string plainOurs = TextUtil.StripDecorations(TextUtil.StripBrackets(title)).Trim();
                // "稻香 (3D环绕版)" strips down to exactly our title -- that IS the extra case.
                // (The first version of this test had it backwards and let every variant through.)
                bool nameDiffers = !string.Equals(c.Name.Trim(), title.Trim(), StringComparison.OrdinalIgnoreCase);
                bool sameCore = string.Equals(plainCand, plainOurs, StringComparison.OrdinalIgnoreCase)
                                || TextUtil.Similar(plainCand, plainOurs) > 0.95;
                if (nameDiffers && sameCore) ts *= 0.90;
            }

            double asim = TextUtil.ArtistSimilar(artist, c.Artist);

            // Fifth dimension: the album. Same title + same artist but a different release is
            // how a "(Live)" or a deluxe re-recording sneaks past a title-only verdict; the
            // album is the cheapest way to tell them apart. Kept OPTIONAL and renormalised -
            // when either side has no album (most players), the score is exactly what it was.
            double alsim = -1;
            if (!string.IsNullOrEmpty(album) && !string.IsNullOrEmpty(c.Album))
            {
                alsim = TextUtil.Similar(album, c.Album);
                if (alsim < 0.30) alsim = 0;   // "Greatest Hits" vs "Live at X": no signal at all
            }

            bool bothKnown = duration > 20 && c.Dur > 20;
            double dsim = -1;
            double gap = 0;
            if (bothKnown)
            {
                gap = Math.Abs(duration - c.Dur);
                if (gap <= 0.3) dsim = 1.0;
                else if (gap < 0.7) dsim = 0.9;
                else if (gap < 1.5) dsim = 0.75;
                else if (gap < 3.5) dsim = 0.45;
                else dsim = 0.0;
            }

            c.TitleSim = ts;
            c.ArtistSim = asim;
            c.AlbumSim = alsim;
            c.DurSim = dsim;
            c.VersionDiff = verDiff;

            // Some catalogues call it what it is: 片段 / 试听 / "TV size" / "short ver". The
            // length is often missing there, so the name is the only tell.
            if (FragmentRx.IsMatch(c.Name) || FragmentRx.IsMatch(c.Artist))
            {
                Log("  skip fragment name " + c.Src + " " + c.Name + " - " + c.Artist);
                c.Score = 0;
                return 0;
            }

            // A 30-second preview or a ringtone is never the lyric we want: its title matches
            // perfectly and its length tells the truth, which is exactly the trap.
            if (c.Dur > 0 && c.Dur < 60)
            {
                Log("  skip preview " + c.Src + " " + c.Name + " - " + c.Artist + " dur=" + ((int)c.Dur));
                c.Score = 0;
                return 0;
            }

            // Weights follow Lyricify's CompareTrack (name 1, artist 1, album 0.4,
            // albumArtist 0.2, duration 1) but normalised over the dimensions that are
            // actually present, so a player that reports no album never lowers a score.
            double wsum = 2.0 + (bothKnown ? 1.0 : 0.0) + (alsim > 0 ? 0.4 : 0.0);
            double raw = ts + asim + (bothKnown ? dsim : 0.0) + (alsim > 0 ? alsim * 0.4 : 0.0);
            c.Score = raw / wsum;

            // A cover or a live cut is often a minute away from the studio take. Refuse it
            // outright rather than show lyrics that drift, unless both title and artist are
            // essentially identical (a re-upload of the same recording).
            if (bothKnown && dsim == 0.0 && !(ts >= 0.98 && asim >= 0.85)) c.Score = 0;
            // "晴天" vs "晴天 (Live)": letters agree, the recording does not. Length decides;
            // when no length is known, at least stay under the accept line.
            if (verDiff)
            {
                if (bothKnown && gap > 1.5) c.Score = 0;
                else if (!bothKnown && c.Score > 0.78) c.Score = 0.78;
            }
            c.Match = TextUtil.MatchTypeOf(c.Score);
            return c.Score;
        }

    }
}
