// ---------------------------------------------------------------------------
// DiagDump.cs
//
/// One-click diagnostics for bug reports: a header with the version and the settings
/// that actually matter, plus the tail of amc.log. The log is redacted on write since
/// 0.5.10, and the whole dump goes through the same redaction again so an older log that
/// still holds machine paths cannot leak through this path either.
///
/// config.ini is deliberately not included: it carries the learned player paths, which are
/// local machine data. Everything a maintainer needs from it is repeated in the header.
// ---------------------------------------------------------------------------
using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace Amc
{
    public static class DiagDump
    {
        /// <summary>Writes the dump next to the user's Desktop and returns its full path.</summary>
        public static string Export(Config cfg)
        {
            var sb = new StringBuilder();
            sb.AppendLine("Lyricard diagnostics");
            sb.AppendLine("generated: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
            sb.AppendLine("version: " + Version());
            sb.AppendLine("os: " + Environment.OSVersion.VersionString + " (" + (Environment.Is64BitOperatingSystem ? "x64" : "x86") + ")");
            sb.AppendLine("runtime: .NET " + Environment.Version);
            if (cfg != null)
            {
                sb.AppendLine("frameCap: " + cfg.FrameCap);
                sb.AppendLine("lyricOffset: " + cfg.LyricOffset.ToString("0.0", CultureInfo.InvariantCulture));
                sb.AppendLine("hidePaused: " + cfg.HidePaused);
                sb.AppendLine("hideFullscreen: " + cfg.HideFullscreen);
                sb.AppendLine("cacheMaxMb: " + cfg.CacheMaxMb);
                sb.AppendLine("clearBg: " + cfg.ClearBg);
                sb.AppendLine("bgMargin: " + cfg.BgMargin.ToString("0.0", CultureInfo.InvariantCulture));
                sb.AppendLine("lang: " + cfg.Lang);
            }
            sb.AppendLine();
            sb.AppendLine("---- amc.log (tail) ----");
            try
            {
                string log = Path.Combine(Config.Dir, "amc.log");
                if (File.Exists(log))
                {
                    string text = Tail(log, 6000);
                    sb.Append(text);
                }
                else sb.AppendLine("(no log file)");
            }
            catch (Exception ex) { sb.AppendLine("(log read failed: " + ex.Message + ")"); }

            string body = LyricsService.Redact(sb.ToString());
            string dir = null;
            try { dir = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory); } catch { }
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) dir = Config.Dir;
            string path = Path.Combine(dir, "Lyricard-diag-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".txt");
            File.WriteAllText(path, body, new UTF8Encoding(true));
            LyricsService.Log("diag dump -> " + path);
            return path;
        }

        /// <summary>Last <paramref name="lines"/> lines without loading a 5 MB file into one string.</summary>
        static string Tail(string path, int lines)
        {
            var queue = new System.Collections.Generic.Queue<string>();
            using (var sr = new StreamReader(path, Encoding.UTF8, true))
            {
                string line;
                while ((line = sr.ReadLine()) != null)
                {
                    queue.Enqueue(line);
                    if (queue.Count > lines) queue.Dequeue();
                }
            }
            var sb = new StringBuilder();
            foreach (string l in queue) sb.AppendLine(l);
            return sb.ToString();
        }

        static string Version()
        {
            try
            {
                Version v = typeof(DiagDump).Assembly.GetName().Version;
                return v == null ? "?" : v.ToString(3);
            }
            catch { return "?"; }
        }
    }
}
