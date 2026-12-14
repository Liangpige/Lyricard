// ---------------------------------------------------------------------------
// Players.Match.cs  ·  which known player an aumid or exe belongs to, and how it lies about time.
// ---------------------------------------------------------------------------
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using Microsoft.Win32;

namespace Amc
{
        public static partial class Players
    {
        public static bool IsBrowser(string aumid)
        {
            if (string.IsNullOrEmpty(aumid)) return false;
            string s = aumid.ToLowerInvariant();
            for (int i = 0; i < BrowserParts.Length; i++)
                if (s.IndexOf(BrowserParts[i], StringComparison.Ordinal) >= 0) return true;
            return false;
        }

        public static PlayerInfo ByKey(string key)
        {
            if (string.IsNullOrEmpty(key)) return null;
            for (int i = 0; i < Known.Length; i++)
                if (Known[i].Key == key) return Known[i];
            return null;
        }

        /// <summary>Known player whose AUMID pattern matches, or null.</summary>
        /// <summary>
        /// Does this player answer "no cover" with a *drawn* tile instead of nothing? Kugou ships a
        /// grey "K" disc and a blurred CD; most others just report nothing at all.
        /// The pixel tests can not tell a bright, flat, low-detail sleeve from such a tile (v0.3.4
        /// misjudged four real covers that way on NetEase), so only run them where we know the
        /// player draws one.
        /// </summary>
        public static bool DrawsPlaceholderArt(string aumid)
        {
            PlayerInfo p = MatchAumid(aumid);
            return p != null && p.Key == "kugou";
        }

        public static PlayerInfo MatchAumid(string aumid)
        {
            if (string.IsNullOrEmpty(aumid)) return null;
            string s = aumid.ToLowerInvariant();
            for (int i = 0; i < Known.Length; i++)
            {
                var p = Known[i];
                for (int j = 0; j < p.AumidParts.Length; j++)
                    if (s.IndexOf(p.AumidParts[j], StringComparison.Ordinal) >= 0) return p;
            }
            return null;
        }

        /// <summary>Executable that a known player runs as (used for per-process audio metering).</summary>
        public static string ExeFor(string aumid)
        {
            var info = MatchAumid(aumid);
            if (info != null && info.Exes.Length > 0) return info.Exes[0];
            if (!string.IsNullOrEmpty(aumid) && aumid.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return aumid;
            return null;
        }

        public static bool IsNetEase(string aumid)
        {
            if (string.IsNullOrEmpty(aumid)) return false;
            string s = aumid.ToLowerInvariant();
            // Deliberately NOT "myune": the owner confirmed (2026-12-11) that this client is a
            // different player, and treating it as NetEase made the NetEase checkbox useless. Its
            // stuck-at-zero timeline is handled by the generic "never re-anchor to a number that
            // did not move" rule instead (Players.ShouldResync).
            return s.IndexOf("cloudmusic", StringComparison.Ordinal) >= 0
                || s.IndexOf("netease", StringComparison.Ordinal) >= 0;
        }

        /// <summary>Apple Music (the WinRT app). Its SMTC timeline is whole-second and a beat stale.</summary>
        public static bool IsAppleMusic(string aumid)
        {
            if (string.IsNullOrEmpty(aumid)) return false;
            return aumid.IndexOf("AppleMusic", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>
        /// True when this player needs the whole-second "phase" compensation: its timeline
        /// publishes whole seconds a beat late, so seeding exactly at the reported value
        /// would run the lyrics behind the audio. Only Apple Music does this; every other
        /// player reports the output position directly and must be left untouched.
        /// </summary>
        public static bool NeedsSecondCompensation(string aumid)
        {
            return IsAppleMusic(aumid);
        }

        /// <summary>
        /// How far this player's reported timeline trails the audio, in seconds. Kept next to
        /// <see cref="NeedsSecondCompensation"/> so the Apple-only tuning lives in one place and
        /// can never leak into the other players.
        /// </summary>
        public static double ReportLagSeconds(string aumid)
        {
            // Myune Music draws its own desktop lyrics from a clock that runs about one second
            // ahead of the progress it publishes (measured 2026-12-12: its on-screen playhead and
            // the SMTC reported value agree, yet the same .lrc lines up there and runs ~1 s late
            // here). Mirroring that offset is what makes the two agree; Apple was tuned the same
            // way (1.6 s by ear).
            if (IsAppleMusic(aumid)) return 1.6;
            if (IsMyune(aumid)) return 1.0;
            return 0.0;
        }

        /// <summary>
        /// Apple Music's first timeline update after a track starts can arrive one to eight
        /// seconds later, and may still only say "1" or "2". Pinning the clock to reported+lag
        /// at that instant throws away all the elapsed time and moves the clock by an arbitrary
        /// amount (same song repeated: early once, late the next). A fresh start (reported near
        /// zero) must keep running on its own clock; only an attach in the middle of a song
        /// (reported already large) needs the first update to jump to the real position.
        /// </summary>
        public static bool ShouldPinAppleFirstReport(bool phaseComp, bool zeroStart, double seedReported)
        {
            if (!phaseComp) return false;
            if (!zeroStart) return true;
            return seedReported >= 1.5;
        }

        /// <summary>
        /// Same-song replay (or a seek back to the beginning) keeps the metadata key, so it is
        /// not a new track. Apple's report then snaps from the old position to zero; that zero
        /// is a coarse restart reading, not the steady-state report lag, so adding reportLag
        /// there started every replay too early. It gets a fresh zero-start clock instead.
        /// </summary>
        public static bool IsAppleReplayRestart(bool phaseComp, bool playing, double reported,
                                                double prevReported, double repJump)
        {
            return phaseComp && playing && reported <= 1.0 && prevReported >= 5.0 && repJump > 2.5;
        }

        /// <summary>Myune Music publishes under <c>mpv_audio_kit.MyuneMusic</c>.</summary>
        static bool IsMyune(string aumid)
        {
            return (aumid ?? "").IndexOf("myune", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>
        /// Decides whether a laggy player's reported number is a real backward seek.
        ///
        /// Two things kept going wrong here, so they are spelled out (2026-12-11):
        /// * A KuGou track whose ini already drives the clock must never be judged by this
        ///   rule: its number is deliberately tens of seconds behind the audio, so a growing
        ///   gap looks exactly like a seek. A single failed read used to drop that flag and
        ///   the bar jumped back a few seconds mid-song ("refresh" on 起风了).
        /// * A seek always brings a *new* number. A value the player keeps repeating while our
        ///   own clock walks on is drift; re-anchoring to it is what dragged the position back.
        /// </summary>
        /// <summary>
        /// May the free-running clock be re-anchored to what the player reports? Only when the
        /// number actually moved: a player that holds 0.0 while the song plays (NetEase 4.x,
        /// LX Music) is "far behind" by definition, and re-anchoring to it restarted the bar and
        /// the lyric line every ~8 s (user report 2026-12-11, log `smtc resync seek jump=0.00
        /// delta=-8.15 reported=0.0`).
        /// </summary>
        /// <summary>
        /// How far the reported position may differ from our own clock while a track is in its
        /// "start from zero" window (just after a switch) before we ignore it.
        /// </summary>
        public const double ZeroStartTolerance = 2.5;

        public static bool ZeroStartAccepts(double ad)
        {
            return ad <= ZeroStartTolerance;
        }

        public static bool ShouldResync(bool laggy, double repJump, double ad, double moved)
        {
            return ShouldResync(laggy, repJump, ad, moved, false);
        }

        /// <summary>
        /// Same decision, plus the "we are minutes away and the number stopped moving" case.
        /// QQ Music publishes the *previous* track's position for one poll at a switch, so the
        /// bad value is what we seed from; the corrected number then arrives once, is consumed
        /// by whichever branch saw it, and never changes again -- no jump is left to react to,
        /// and the bar stays minutes ahead for the rest of the song (2026-12-12, "后来": seeded
        /// at 194.18 while the audio was at 4.57). <paramref name="farStuck"/> is only true when
        /// the report has genuinely changed since the seed and has been stable for a second, so
        /// a player that never updates a number (NetEase's 0.0) cannot trigger it.
        /// </summary>
        public static bool ShouldResync(bool laggy, double repJump, double ad, double moved, bool farStuck)
        {
            if (laggy) return false;
            if (repJump > 2.5) return true;
            if (ad > 8.0 && moved >= 0.35) return true;
            return farStuck && ad > 8.0;
        }

        public static bool IsBackwardSeek(bool laggy, bool playing,
                                          double reported, double lastReported, double delta)
        {
            if (!laggy || !playing) return false;
            if (reported <= 1.0) return false;
            if (delta >= -6.0) return false;
            return Math.Abs(reported - lastReported) >= 0.5;
        }

        public static bool IsKugou(string aumid)
        {
            if (string.IsNullOrEmpty(aumid)) return false;
            string s = aumid.ToLowerInvariant();
            return s.IndexOf("kugou", StringComparison.Ordinal) >= 0
                || s.IndexOf("kgmusic", StringComparison.Ordinal) >= 0;
        }

        // Players whose playback position cannot be trusted: they hand out a frozen number
        // (or zero) while playing, and jump back to zero when paused. NetEase is the classic
        // case; KuGou behaves the same way. Everything else reports a coarse but honest value.
        public static bool IsLaggyTimeline(string aumid)
        {
            if (string.IsNullOrEmpty(aumid)) return false;
            if (IsNetEase(aumid)) return true;
            string s = aumid.ToLowerInvariant();
            // MD3Music reports a position that only moves every 10-30 s (and jitters by a few
            // tenths while "stuck"), so it belongs to the same "don't trust the number, run
            // our own clock" family as NetEase and KuGou.
            return s.IndexOf("kugou", StringComparison.Ordinal) >= 0
                || s.IndexOf("kgmusic", StringComparison.Ordinal) >= 0
                || s.IndexOf("md3music", StringComparison.Ordinal) >= 0;
        }

        public static PlayerInfo MatchExe(string exe)
        {
            if (string.IsNullOrEmpty(exe)) return null;
            string s = exe.ToLowerInvariant();
            for (int i = 0; i < Known.Length; i++)
            {
                var p = Known[i];
                for (int j = 0; j < p.Exes.Length; j++)
                    if (s == p.Exes[j]) return p;
            }
            return null;
        }

        /// <summary>Friendly name for an AUMID that is not in the known list.</summary>
    }
}
