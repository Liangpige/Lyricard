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

        /// <summary>Test switches, set by tools/smoke.cs through reflection: a real refused
        /// Replace cannot be provoked on demand, and the fallback branch is the part that has
        /// never run on this machine.</summary>
        internal static bool TestRefuseReplace = false;
        internal static bool TestRefuseMove = false;
        internal static bool TestFailLastMove = false;

        /// <summary>
        /// Writes through a temp file and swaps it in, keeping the previous copy as <c>.bak</c>.
        /// A plain <c>File.WriteAllText</c> could leave a half-written file when the process died
        /// (or a scanner held the handle), and the next start then silently fell back to defaults.
        ///
        /// Order matters: the old text is copied out <b>before</b> the main file is touched.
        /// <c>File.Replace</c> can be refused (another volume, a real-time scanner, controlled
        /// folder access) and the delete+move fallback can fail as well - in that order a missing
        /// .bak used to mean the previous config was gone for good.
        /// </summary>
        public static void WriteAtomic(string path, string text)
        {
            string tmp = path + ".tmp";
            string bak = path + ".bak";
            File.WriteAllText(tmp, text, Encoding.UTF8);

            if (!File.Exists(path))
            {
                File.Move(tmp, path);
                return;
            }

            // 1. Keep the generation that is about to disappear.
            try { File.Copy(path, bak, true); }
            catch (Exception ex)
            {
                try { File.Delete(tmp); } catch { }
                throw new IOException("config backup failed: " + path, ex);
            }

            // 2. The atomic swap, when the volume and the scanners allow it.
            if (!TestRefuseReplace)
            {
                try { File.Replace(tmp, path, bak); return; } catch { }
            }

            // 3. Plain overwrite: not atomic, but the file that lands is complete.
            if (!TestRefuseMove)
            {
                try { File.Move(tmp, path); return; } catch { }
            }

            // 4. Delete + move. If the move fails too, .bak still saves the next start and the
            //    caller gets the exception instead of a silent empty config.
            File.Delete(path);
            if (TestFailLastMove) throw new IOException("simulated move failure: " + path);
            File.Move(tmp, path);
        }
    }
}
