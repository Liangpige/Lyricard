// ---------------------------------------------------------------------------
// Lyrics.Lrclib.cs
//
// lrclib.net: /api/get is an exact-match lookup; when it misses (or yields a
// plain-text-only entry), fall back to /api/search and let the normal Score +
// accept gate choose the revision.
// ---------------------------------------------------------------------------
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Amc
{
    public partial class LyricsService
    {
        static LyricDoc TryLrclib(string title, string artist, double duration, string album = "")
        {
            LyricDoc exact = null;
            try
            {
                string url = "https://lrclib.net/api/get?track_name=" + Uri.EscapeDataString(TextUtil.SearchTitle(title)) +
                             "&artist_name=" + Uri.EscapeDataString(artist);
                if (duration > 20) url += "&duration=" + ((int)Math.Round(duration)).ToString(CultureInfo.InvariantCulture);
                string body = Get(url, null, 6);
                if (!string.IsNullOrEmpty(body))
                {
                    var root = J.Parse(body);
                    string synced = root.Str("syncedLyrics");
                    if (string.IsNullOrEmpty(synced)) synced = root.Str("plainLyrics");
                    if (!string.IsNullOrEmpty(synced))
                    {
                        exact = Parse(synced, "lrclib", title, artist);
                        exact.Matched = root.Str("trackName") + " - " + root.Str("artistName");
                    }
                    else if (root.Str("instrumental") == "true")
                    {
                        exact = new LyricDoc();
                        exact.Source = "lrclib";
                        exact.Instrumental = true;
                        exact.Matched = root.Str("trackName") + " - " + root.Str("artistName");
                    }
                    if (exact != null && (exact.Instrumental || exact.Lines.Count >= 3)) return exact;
                }
            }
            catch (Exception ex)
            {
                // Do not swallow a broken lrclib response: the caller must know this song was
                // not really answered, so it is not cached as "no lyrics" for six hours.
                _netFail = true;
                Log("  lrclib failed " + ex.GetType().Name + " " + title + " - " + artist);
                return null;
            }

            // /api/get is an exact-match endpoint (it 404s when the catalogue's spelling,
            // release, or duration differs by a little). koan-core has the same behaviour and
            // falls back to /api/search; the search response carries the same metadata the
            // other sources give us, so it can go through the normal Score + accept gate.
            Log("  lrclib search fallback " + title + " - " + artist);
            var found = TryLrclibSearch(title, artist, duration, album);
            if (found != null) return found;
            return exact;
        }

        static LyricDoc TryLrclibSearch(string title, string artist, double duration, string album)
        {
            try
            {
                // Do not send album_name: lrclib filters on it, and player/catalogue album titles
                // often differ ("Deluxe Edition", "Single", local compilation naming). The album
                // still contributes through Score().
                string url = "https://lrclib.net/api/search?track_name=" + Uri.EscapeDataString(TextUtil.SearchTitle(title)) +
                             "&artist_name=" + Uri.EscapeDataString(artist);
                string body = Get(url, null, 4);
                if (string.IsNullOrEmpty(body)) return null;
                return PickLrclibSearch(body, title, artist, duration, album);
            }
            catch (Exception ex)
            {
                _netFail = true;
                Log("  lrclib search failed " + ex.GetType().Name + " " + title + " - " + artist);
                return null;
            }
        }

        /// <summary>
        /// Pick the best usable hit from an lrclib /api/search JSON array. Pure selection logic
        /// (no network) so smoke.cs can exercise it with a canned response. Candidates without
        /// syncedLyrics are only usable when they announce themselves as instrumental; a
        /// plain-text-only entry is skipped because the rest of the pipeline needs timestamps.
        /// </summary>
        internal static LyricDoc PickLrclibSearch(string body, string title, string artist, double duration, string album)
        {
            J root = J.Parse(body);
            var items = (root != null && root.Kind == J.K.Arr) ? root.Items : null;
            if (items == null) return null;
            LyricDoc best = null;
            double bestScore = -1;
            foreach (var it in items)
            {
                string track = it.Str("trackName");
                if (string.IsNullOrEmpty(track)) track = it.Str("name");
                if (string.IsNullOrEmpty(track)) continue;
                string ar = it.Str("artistName") ?? "";
                var c = new Cand();
                c.Src = "lrclib";
                c.Id = it.Str("id") ?? "";
                c.Name = track;
                c.Artist = ar;
                c.Album = it.Str("albumName") ?? "";
                c.Dur = it.Num("duration", 0);
                c.InstrName = it.Str("instrumental") == "true" || LooksInstrumental(track);
                Score(title, artist, duration, c, album);
                bool albumBonus = TextUtil.AlbumBonus(c.TitleSim, c.AlbumSim, c.DurSim);
                if (!((c.Score >= 0.80 && c.TitleSim >= 0.72) || albumBonus)) continue;
                string synced = it.Str("syncedLyrics");
                if (string.IsNullOrEmpty(synced) || synced.Trim().Length == 0)
                {
                    if (c.InstrName)
                    {
                        var ins = new LyricDoc();
                        ins.Source = "lrclib";
                        ins.Instrumental = true;
                        ins.Matched = track + " - " + ar;
                        ins.Score = c.Score;
                        if (ins.Score > bestScore) { best = ins; bestScore = c.Score; }
                    }
                    continue;
                }
                var doc = Parse(synced, "lrclib", title, artist);
                if (doc == null) continue;
                doc.Matched = track + " - " + ar;
                doc.Score = c.Score;
                if (doc.Lines.Count >= 3 && c.Score > bestScore) { best = doc; bestScore = c.Score; }
            }
            if (best != null) Log("  lrclib search pick " + best.Matched + " score=" + F2(bestScore));
            return best;
        }
    }
}
