// LyricResolver: the race between lyric sources.
//
// Background: for every new song several sources are asked at the same time (QQ, NetEase,
// lrclib, KuGou - the order depends on the script the title is written in). The first copy
// that passes the acceptance gate wins immediately, but a short grace window stays open so a
// clearly better copy that arrives a moment later can still take over. "Better" is not raw
// score: a sheet that crams three or more lines into three seconds is a bad copy (verse pasted
// in, translation merged on the same stamps) and a Traditional Chinese sheet loses to a
// Simplified one at equal quality.
//
// This class owns only that timing/selection logic plus SrcResult. The per-source protocol
// (search, candidate scoring, fetch, sanitize) stays in LyricsService and is passed in as a
// delegate, which keeps this file testable without a network.
using System;
using System.Collections.Generic;
using System.Threading;

namespace Amc
{
    /// <summary>One source's outcome for one song: the document, its score, or an instrumental notice.</summary>
    internal sealed class SrcResult
    {
        public string Src = "";
        public LyricDoc Doc;
        public double Score;
        public LyricDoc Instr;

        public bool Passed { get { return Doc != null; } }

        /// <summary>True when this sheet is written in Traditional Chinese. A reader of Simplified
        /// text gains nothing from 們/這/說, and the copy usually exists in both scripts, so a
        /// Traditional one has to lose the race to an equally good Simplified one.</summary>
        public bool Trad { get { return ZhScript.LooksTraditional(Doc == null ? null : Doc.Lines); } }

        /// <summary>
        /// Score used to choose between sources. A document that stuffs three or more lines into
        /// three seconds is usually a bad copy (a different verse pasted in, or a translation
        /// merged on the same timestamps): it starts every line on time but the next one arrives
        /// immediately, which reads as "the lyrics run ahead of the voice". The penalty is mild
        /// on purpose - fast songs and rap exist - but it lets a calmer copy of the same song win
        /// the race. Traditional copies take an extra fixed hit.
        /// </summary>
        public double Effective
        {
            get
            {
                int over = LyricsService.MaxCluster(Doc) - 2;
                double penalty = over <= 0 ? 0.0 : Math.Min(0.60, 0.20 * over);
                if (Trad) penalty += 0.14;
                return Score - penalty;
            }
        }
    }

    /// <summary>Asks one source for one song. Supplied by LyricsService so this file stays offline-testable.</summary>
    internal delegate SrcResult SrcFetch(string source);

    internal static class LyricResolver
    {
        /// <summary>Hard ceiling for the whole race. Sources that have not answered by then lose.</summary>
        public const int SourceTimeoutMs = 6000;

        /// <summary>How long a winner is kept provisional so a clearly better late copy can take over.</summary>
        public const int GraceMs = 700;

        /// <summary>Extra wait when the winner has no translation/romanization: QQ/NetEase's
        /// extra payload often arrives a few hundred ms to ~1.5 s after KuGou/lrclib wins.</summary>
        public const int ExtraGraceMs = 1500;

        public static SrcResult BestOf(List<SrcResult> results)
        {
            SrcResult best = null;
            for (int i = 0; i < results.Count; i++)
            {
                var r = results[i];
                if (!r.Passed) continue;
                if (best == null || r.Effective > best.Effective) best = r;
            }

            return best;
        }

        static bool AnyAlive(List<Thread> threads)
        {
            for (int i = 0; i < threads.Count; i++) if (threads[i].IsAlive) return true;
            return false;
        }

        /// <summary>
        /// Runs every source except <paramref name="skipSrc"/> in parallel and returns the winner
        /// (or null when nobody passed). <paramref name="started"/> reports how many threads ran:
        /// zero means the caller asked to skip every source and has to start over from scratch.
        /// </summary>
        public static SrcResult Race(IList<string> sources, string skipSrc, SrcFetch fetch,
                                     Action<string> log, out int started, out List<SrcResult> results)
        {
            results = new List<SrcResult>();
            var gate = new object();
            var threads = new List<Thread>();
            List<SrcResult> sink = results;
            foreach (string src in sources)
            {
                if (src == skipSrc)
                {
                    if (log != null) log("  skip source " + src + " (user asked for another one)");
                    continue;
                }
                string s2 = src;
                var t = new Thread(delegate()
                {
                    SrcResult r = fetch(s2);
                    lock (gate) { sink.Add(r); }
                });
                t.IsBackground = true;
                t.Start();
                threads.Add(t);
            }
            started = threads.Count;
            if (started == 0) return null;

            DateTime begin = DateTime.Now;
            SrcResult best = null;
            while (best == null)
            {
                lock (gate) { best = BestOf(results); }
                if (best != null) break;
                if ((DateTime.Now - begin).TotalMilliseconds > SourceTimeoutMs) break;
                if (!AnyAlive(threads)) break;
                Thread.Sleep(35);
            }

            if (best != null)
            {
                // Grace window: a late copy wins only if it is clearly better, not merely better.
                DateTime until = DateTime.Now.AddMilliseconds(GraceMs);
                DateTime extraUntil = until.AddMilliseconds(ExtraGraceMs);
                while (DateTime.Now < extraUntil)
                {
                    SrcResult better;
                    lock (gate) { better = BestOf(results); }
                    if (better != null && better.Effective > best.Effective + 0.02) best = better;
                    if (DateTime.Now >= until)
                    {
                        bool hasExtras = best.Doc != null && best.Doc.Lines != null &&
                                         LyricExtraUtil.CountExtras(best.Doc.Lines) > 0;
                        if (hasExtras || !AnyAlive(threads)) break;
                    }
                    Thread.Sleep(30);
                }
            }


            // Sources that missed the deadline may still append after we return, so hand the
            // caller a private snapshot; the live list stays owned by the worker threads.
            lock (gate) { results = new List<SrcResult>(results); }
            return best;
        }
    }
}
