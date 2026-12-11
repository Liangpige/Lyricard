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

        public static string Redact(string s)
        {
            if (string.IsNullOrEmpty(s)) return s;
            try
            {
                string dir = Config.Dir;
                if (!string.IsNullOrEmpty(dir)) s = s.Replace(dir, "%APPDIR%");
                // longest first: %APPDATA% lives under %USERPROFILE%
                ReplaceFolder(ref s, Environment.SpecialFolder.ApplicationData, "%APPDATA%");
                ReplaceFolder(ref s, Environment.SpecialFolder.LocalApplicationData, "%LOCALAPPDATA%");
                ReplaceFolder(ref s, Environment.SpecialFolder.CommonApplicationData, "%PROGRAMDATA%");
                ReplaceFolder(ref s, Environment.SpecialFolder.Desktop, "%DESKTOP%");
                ReplaceFolder(ref s, Environment.SpecialFolder.MyMusic, "%MUSIC%");
                ReplaceFolder(ref s, Environment.SpecialFolder.UserProfile, "%USERPROFILE%");
                s = UserPathRx.Replace(s, "%USERPROFILE%");
                s = EmailRx.Replace(s, "[email]");
                // anything still looking like "X:\a\b\c" keeps only its leaf name
                s = DrivePathRx.Replace(s, delegate(Match m)
                {
                    string p = m.Value;
                    int cut = p.LastIndexOf('\\');
                    return cut > 0 && cut + 1 < p.Length ? "...\\" + p.Substring(cut + 1) : "...";
                });
                return s;
            }
            catch { return s; }
        }

        static void ReplaceFolder(ref string s, Environment.SpecialFolder which, string token)
        {
            string p = Environment.GetFolderPath(which);
            // skip drive roots and empty results: replacing "E:\" would wreck the line
            if (!string.IsNullOrEmpty(p) && p.Length > 3) s = s.Replace(p, token);
        }

        public static void Log(string s)
        {
            try
            {
                string f = Path.Combine(Config.Dir, "amc.log");
                string line = DateTime.Now.ToString("HH:mm:ss.fff") + "  " + Redact(s) + "\r\n";
                lock (LogLock)
                {
                    try
                    {
                        var fi = new FileInfo(f);
                        if (fi.Exists && fi.Length > LogMaxBytes)
                        {
                            string old = Path.Combine(Config.Dir, LogRotated);
                            try { if (File.Exists(old)) File.Delete(old); } catch { }
                            try { File.Move(f, old); } catch { }
                        }
                    }
                    catch { }
                    File.AppendAllText(f, line, Encoding.UTF8);
                }
            }
            catch { }
        }

        // "Operatic Vocals : Freddie Mercury" style credit lines
        static bool IsCredit(string body)
        {
            int i = body.IndexOf(':');
            int j = body.IndexOf('：');
            int idx = i < 0 ? j : (j < 0 ? i : Math.Min(i, j));
            if (idx <= 0 || idx > 40) return false;
            string head = body.Substring(0, idx).Trim();
            if (head.Length == 0) return false;
            return CreditWordRx.IsMatch(head);
        }

    }
}
