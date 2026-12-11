﻿// ---------------------------------------------------------------------------
// Players.cs
//
/// Which players we can see, and which of them lie about the timeline. Detection is
/// two-pronged (SMTC app id first, then App Paths / Start-menu shortcuts), and the
/// 'laggy' set marks the clients whose reported position only moves every few seconds.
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
    /// <summary>One entry of the built-in "known players" list.</summary>
    public class PlayerInfo
    {
        public string Key;          // stable id used in config.ini ("apple-music")
        public string Name;         // display name ("Apple Music")
        public string[] AumidParts; // lowercase substrings of SourceAppUserModelId
        public string[] Exes;       // lowercase exe names, used for install detection
    }

    /// <summary>A known player plus what we could see of it right now.</summary>
    public class DetectedPlayer
    {
        public PlayerInfo Info;
        public bool Running;    // a media session with a matching AUMID exists right now
        public bool Installed;  // found in the start menu / App Paths
        public string Aumid;    // the AUMID we matched while running ("" otherwise)
    }

    /// <summary>
    /// Player binding: which media apps are allowed to drive the card.
    ///
    /// Windows exposes no "list of installed media apps", so detection is a best-effort
    /// mixture of two cheap probes: (a) the live media sessions, which tell us what is
    /// running right now, and (b) the start menu plus the App Paths registry key, which
    /// tell us what looks installed. Anything that is neither known nor bound is ignored,
    /// which is also what keeps browsers (which happily report a "Music" session for a
    /// video page) out of the card.
    /// </summary>
    public static partial class Players
    {
        /// <summary>Bound entry that matches a raw AUMID (player not in the known list).</summary>
        public const string AumidPrefix = "aumid:";
        /// <summary>Bound entry that matches an executable name.</summary>
        public const string ExePrefix = "exe:";

        static PlayerInfo Make(string key, string name, string[] aumids, string[] exes)
        {
            var p = new PlayerInfo();
            p.Key = key;
            p.Name = name;
            p.AumidParts = aumids;
            p.Exes = exes;
            return p;
        }

        // Browsers publish a session for whatever tab is playing audio/video and report it as
        // "Music", so they are never part of the built-in list and never matched implicitly.
        static readonly string[] BrowserParts = new string[] {
            "msedge", "chrome", "firefox", "brave", "opera", "vivaldi", "iexplore", "360se", "qqbrowser"
        };

        public static readonly PlayerInfo[] Known = new PlayerInfo[] {
            Make("apple-music", "Apple Music", new string[] { "applemusic" }, new string[] { "applemusic.exe" }),
            Make("spotify", "Spotify", new string[] { "spotify" }, new string[] { "spotify.exe" }),
            Make("netease", "网易云音乐", new string[] { "cloudmusic", "netease" }, new string[] { "cloudmusic.exe" }),
            Make("qqmusic", "QQ 音乐", new string[] { "qqmusic", "qq music" }, new string[] { "qqmusic.exe" }),
            Make("kugou", "酷狗音乐", new string[] { "kugou" }, new string[] { "kugou.exe", "kgmusic.exe" }),
            // Myune Music (github.com/xiaobaimc/myune_music), a cross-platform client. Owner
            // 2026-12-11: it is NOT the NetEase client and must not answer to the NetEase
            // checkbox; it gets its own key. NOTE: its SMTC timeline can sit at 0.00 while
            // playing, so it is deliberately left OUT of the laggy family -- the generic
            // "never re-anchor to a number that did not move" guard (Players.ShouldResync)
            // is what keeps it from resetting the card.
            Make("myune", "Myune Music", new string[] { "myune" }, new string[] { "myune_music.exe" }),
            // 酷我音乐 deliberately absent: its client never registers an SMTC session
            // (no SystemMediaTransportControls string anywhere in its install tree), so a
            // binding could never light the card up. Listing it only produced dead switches.
            // MD3Music is a third-party KuGou client (Flutter + Rust). Unlike the official
            // KuGou app it publishes a complete session -- AUMID com.md3music.md3music with
            // real seek/rate support and an end time -- so it binds like any other player.
            Make("md3music", "MD3Music", new string[] { "md3music", "com.md3music" }, new string[] { "md3music.exe" }),
            // Salt Player for Windows (SPW). The Microsoft Store build is an MSIX, so its session
            // AUMID carries the package family name (Sakawish.SaltPlayerforWindows_...); the Steam
            // build is a plain executable. It publishes a full SMTC session -- title, artist, album,
            // cover and progress -- since 1.3.x, so it binds like any other player.
            Make("saltplayer", "Salt Player", new string[] { "sakawish", "saltplayer" }, new string[] { "saltplayer.exe" }),
            // LX Music (洛雪音乐助手) is Electron: its renderer drives navigator.mediaSession
            // (setActionHandler + MediaMetadata), which Chromium maps onto the Windows SMTC,
            // so it publishes a real session. The portable build never calls
            // setAppUserModelId, so the id is either the app name or the exe path -- match both.
            Make("lxmusic", "LX Music", new string[] { "lx-music", "lxmusic" }, new string[] { "lx-music-desktop.exe" }),
            Make("musicbee", "MusicBee", new string[] { "musicbee" }, new string[] { "musicbee.exe" }),
            Make("wmp", "Windows 媒体播放器", new string[] { "zunemusic", "wmplayer", "media player" }, new string[] { "wmplayer.exe", "music.ui.exe" })
        };


        public static string DisplayName(string aumid)
        {
            if (string.IsNullOrEmpty(aumid)) return "?";
            var p = MatchAumid(aumid);
            if (p != null) return p.Name;
            // UWP ids look like "Family_publisher!Entry" - show the family without the publisher.
            int bang = aumid.IndexOf('!');
            int us = aumid.IndexOf('_');
            if (bang > 0 && us > 0 && us < bang) return aumid.Substring(0, us);
            // Win32 players usually register their exe path; show just the file name.
            try
            {
                string f = Path.GetFileName(aumid);
                if (!string.IsNullOrEmpty(f)) return f;
            }
            catch { }
            return aumid;
        }

        // ---- binding helpers -------------------------------------------------

        /// <summary>True when this AUMID is covered by the user's binding list.</summary>
        public static bool IsBound(List<string> bound, string aumid)
        {
            if (bound == null || bound.Count == 0) return false;
            string s = (aumid ?? "").ToLowerInvariant();
            for (int i = 0; i < bound.Count; i++)
            {
                string b = bound[i];
                if (string.IsNullOrEmpty(b)) continue;
                if (b.StartsWith(AumidPrefix, StringComparison.Ordinal))
                {
                    string want = b.Substring(AumidPrefix.Length).ToLowerInvariant();
                    if (want.Length > 0 && s == want) return true;
                }
                else if (b.StartsWith(ExePrefix, StringComparison.Ordinal))
                {
                    string want = b.Substring(ExePrefix.Length).ToLowerInvariant();
                    string got = "";
                    try { got = Path.GetFileName(s); } catch { }
                    if (want.Length > 0 && (got == want || s.IndexOf(want, StringComparison.Ordinal) >= 0)) return true;
                }
                else
                {
                    var p = ByKey(b);
                    if (p == null) continue;
                    for (int j = 0; j < p.AumidParts.Length; j++)
                        if (s.IndexOf(p.AumidParts[j], StringComparison.Ordinal) >= 0) return true;
                    for (int j = 0; j < p.Exes.Length; j++)
                        if (s.IndexOf(p.Exes[j], StringComparison.Ordinal) >= 0) return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Whether the "waiting for music" idle card may be shown. It is an Apple Music
        /// affordance, so it only appears when Apple Music is (implicitly) allowed.
        /// </summary>
        public static bool AppleMusicWanted(List<string> bound)
        {
            if (bound == null || bound.Count == 0) return true;
            return bound.Contains("apple-music");
        }

        /// <summary>Push the current binding list into the SMTC poller.</summary>
        public static void ApplyBindings(Config cfg)
        {
            if (cfg != null && cfg.BoundConfigured)
            {
                // Explicit binding list (possibly empty): match exactly what is listed.
                // An empty list therefore means "no player drives the card".
                SmtcService.BoundMatch = delegate(string aumid) { return IsBound(cfg.BoundPlayers, aumid); };
                SmtcService.AppleMusicWanted = AppleMusicWanted(cfg.BoundPlayers);
            }
            else
            {
                SmtcService.BoundMatch = null;
                SmtcService.AppleMusicWanted = true;
            }
        }

        /// <summary>Forget the install-scan cache so the next Detect() rescans the machine.</summary>
        public static void Refresh()
        {
            _exeCache = null;
            _exeCacheAt = DateTime.MinValue;
        }

        // ---- detection -------------------------------------------------------

        static Dictionary<string, bool> _exeCache;
        static DateTime _exeCacheAt = DateTime.MinValue;

        /// <summary>Exe names (lowercase) we could find in the start menu or App Paths.</summary>

        public static void LearnPath(string key, string path)
        {
            if (string.IsNullOrEmpty(key) || string.IsNullOrEmpty(path)) return;
            string old;
            if (_learned.TryGetValue(key, out old) && string.Equals(old, path, StringComparison.OrdinalIgnoreCase)) return;
            _learned[key] = path;
            LearnedDirty = true;
        }

        public static string LearnedPath(string key)
        {
            string path;
            return (!string.IsNullOrEmpty(key) && _learned.TryGetValue(key, out path)) ? path : null;
        }

        public static IEnumerable<KeyValuePair<string, string>> LearnedPairs()
        {
            return _learned;
        }

        /// <summary>Full path of the running exe for this player, or null when it is closed.</summary>
        static string RunningExe(PlayerInfo p)
        {
            for (int i = 0; i < p.Exes.Length; i++)
            {
                string name = p.Exes[i];
                if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name.Substring(0, name.Length - 4);
                try
                {
                    var ps = Process.GetProcessesByName(name);
                    for (int j = 0; j < ps.Length; j++)
                    {
                        try
                        {
                            string path = ps[j].MainModule.FileName;
                            if (!string.IsNullOrEmpty(path) && File.Exists(path)) return path;
                        }
                        catch { }
                        finally { ps[j].Dispose(); }
                    }
                }
                catch { }
            }
            return null;
        }

        static bool AnyProcessRunning(PlayerInfo p)
        {
            for (int i = 0; i < p.Exes.Length; i++)
            {
                string name = p.Exes[i];
                if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    name = name.Substring(0, name.Length - 4);
                try
                {
                    if (System.Diagnostics.Process.GetProcessesByName(name).Length > 0) return true;
                }
                catch { }
            }
            return false;
        }

        /// <summary>
        /// Known players that are installed and/or running, plus any extra session that the
        /// user could bind manually (returned separately so the UI can offer "add other").
        /// </summary>
        /// <summary>
        /// Which built-in players have a live process right now, as one comparable string.
        /// Cheap on purpose: it only asks the process table, never the start menu, so the home
        /// page can poll it every few seconds to notice a player that was started after the page
        /// was drawn (the list used to be a snapshot taken at render time).
        /// </summary>
        public static string RunningSignature()
        {
            var sb = new System.Text.StringBuilder();
            try
            {
                for (int i = 0; i < Known.Length; i++)
                {
                    sb.Append(Known[i].Key);
                    sb.Append(AnyProcessRunning(Known[i]) ? '1' : '0');
                }
            }
            catch { }
            return sb.ToString();
        }

        public static List<DetectedPlayer> Detect(string[] runningAumids, out List<string> unknownAumids)
        {
            unknownAumids = new List<string>();
            var installed = InstalledExes();
            var list = new List<DetectedPlayer>();

            var running = new List<string>();
            if (runningAumids != null)
                for (int i = 0; i < runningAumids.Length; i++)
                    if (!string.IsNullOrEmpty(runningAumids[i])) running.Add(runningAumids[i]);

            for (int i = 0; i < Known.Length; i++)
            {
                var p = Known[i];
                var d = new DetectedPlayer();
                d.Info = p;
                for (int j = 0; j < p.Exes.Length; j++)
                    if (installed.ContainsKey(p.Exes[j])) { d.Installed = true; break; }
                // Portable builds (the LX Music green zip is one) never touch the start menu or
                // App Paths, so a running process is the only trace they leave behind. Treat it
                // like "running": the row becomes usable as soon as the app is open.
                if (!d.Running)
                {
                    string runExe = RunningExe(p);
                    if (runExe != null)
                    {
                        LearnPath(p.Key, runExe);
                        d.Running = true;
                    }
                }
                // A remembered path that still exists is proof enough: portable players leave no
                // registry trace, and "未检测到" for something the user just used is worse than
                // trusting the file we saw last time.
                if (!d.Installed)
                {
                    string learned = LearnedPath(p.Key);
                    if (!string.IsNullOrEmpty(learned) && File.Exists(learned)) d.Installed = true;
                }
                for (int j = 0; j < running.Count; j++)
                {
                    if (MatchAumid(running[j]) == p)
                    {
                        d.Running = true;
                        d.Aumid = running[j];
                        running.RemoveAt(j);
                        j--;
                    }
                }
                // UWP apps are often "installed" without any start-menu exe we can see, so a
                // running session also counts as installed.
                if (d.Running) d.Installed = true;
                list.Add(d);
            }

            for (int i = 0; i < running.Count; i++)
                if (!IsBrowser(running[i])) unknownAumids.Add(running[i]);

            var seen = new System.Text.StringBuilder();
            for (int i = 0; i < list.Count; i++)
            {
                var d = list[i];
                if (!d.Installed && !d.Running) continue;
                seen.Append(d.Info.Key);
                seen.Append(d.Running ? "(running)" : "(installed)");
                seen.Append(' ');
            }
            LyricsService.Log("players detected: " + seen);

            return list;
        }
    }
}
