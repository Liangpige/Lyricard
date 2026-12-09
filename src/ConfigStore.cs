using System;
using System.IO;
using System.Text;

namespace Amc
{
    /// <summary>
    /// The raw text side of <c>config.ini</c>: reading (with the backup fallback), the
    /// <c>key=value</c> split, and the atomic write.
    ///
    /// Split out of <see cref="Config"/> so a test can drive it without a window or a real
    /// settings object: every bug in this area was a file-shape bug (BOM, cut-off write,
    /// comment line, a value with '=' in it), never a field-mapping bug.
    /// </summary>
    internal static class ConfigStore
    {
        /// <summary>Reads every line, or null when the file is missing/unreadable.</summary>
        public static string[] ReadLines(string path)
        {
            try { return File.Exists(path) ? File.ReadAllLines(path, Encoding.UTF8) : null; }
            catch { return null; }
        }

        /// <summary>
        /// A real config always carries <c>Scale=</c>; an empty or half-written file does not.
        /// That is the only health check available without a schema.
        /// </summary>
        public static bool IsUsable(string[] lines)
        {
            if (lines == null) return false;
            for (int i = 0; i < lines.Length; i++)
                if (lines[i].StartsWith("Scale=", StringComparison.Ordinal)) return true;
            return false;
        }

        /// <summary>
        /// Main file first, then the previous copy. <paramref name="usedBackup"/> is true when the
        /// answer came from <c>.bak</c>, which the caller uses to rewrite the main file.
        /// </summary>
        public static string[] ReadConfig(string path, out bool usedBackup)
        {
            usedBackup = false;
            string[] main = ReadLines(path);
            if (IsUsable(main)) return main;
            string[] bak = ReadLines(path + ".bak");
            if (IsUsable(bak))
            {
                usedBackup = true;
                return bak;
            }
            return main ?? new string[0];
        }

        /// <summary>
        /// Splits one config line into key and value. Blank lines, comments and lines without an
        /// '=' (or with it in the first column) are rejected. The value keeps everything after the
        /// first '=', because preset payloads carry '=' and '|' inside them.
        /// </summary>
        public static bool TryParse(string raw, out string key, out string value)
        {
            key = null;
            value = null;
            if (raw == null) return false;
            string line = raw.Trim();
            if (line.Length == 0 || line[0] == '#') return false;
            int eq = line.IndexOf('=');
            if (eq <= 0) return false;
            key = line.Substring(0, eq).Trim();
            value = line.Substring(eq + 1).Trim();
            return key.Length > 0;
        }

        /// <summary>
        /// Writes through a temp file and swaps it in, keeping the previous copy as <c>.bak</c>.
        /// A plain <c>File.WriteAllText</c> could leave a half-written file when the process died
        /// (or a scanner held the handle), and the next start then silently fell back to defaults.
        /// </summary>
        public static void WriteAtomic(string path, string text)
        {
            string tmp = path + ".tmp";
            string bak = path + ".bak";
            File.WriteAllText(tmp, text, Encoding.UTF8);
            if (File.Exists(path))
            {
                try { if (File.Exists(bak)) File.Delete(bak); } catch { }
                try { File.Replace(tmp, path, bak); return; } catch { }
                // Replace needs the same volume and can be refused by real-time scanners; a
                // delete+move still leaves a complete file, it is just not atomic.
                try { File.Delete(path); File.Move(tmp, path); return; } catch { }
            }
            else
            {
                File.Move(tmp, path);
            }
        }
    }
}
