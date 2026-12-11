// ---------------------------------------------------------------------------
// Players.Install.cs  ·  install detection from the registry, App Paths and start-menu shortcuts.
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
        static Dictionary<string, bool> InstalledExes()
        {
            if (_exeCache != null && (DateTime.Now - _exeCacheAt).TotalSeconds < 60) return _exeCache;
            var set = new Dictionary<string, bool>();

            // App Paths: one key per registered exe, cheap and tells us the app is real.
            try
            {
                using (var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths"))
                {
                    AddKeys(set, k);
                }
            }
            catch { }
            try
            {
                using (var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\App Paths"))
                {
                    AddKeys(set, k);
                }
            }
            catch { }
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths"))
                {
                    AddKeys(set, k);
                }
            }
            catch { }

            // Start menu shortcuts: covers installers that never touch App Paths.
            int apCount = set.Count;
            ScanShortcuts(set, Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu));
            ScanShortcuts(set, Environment.GetFolderPath(Environment.SpecialFolder.StartMenu));
            int smCount = set.Count;

            // Uninstall entries: plenty of players (QQ音乐 / 酷狗 / 酷我 …) register themselves
            // here and nowhere else -- no App Paths key, and the shortcut may live in a folder
            // whose name we never guess. DisplayIcon usually points straight at the exe.
            ScanUninstall(set, Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall");
            ScanUninstall(set, Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall");
            ScanUninstall(set, Registry.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall");
            LyricsService.Log("players scan: apppaths=" + apCount + " shortcuts=+" + (smCount - apCount) + " uninstall=+" + (set.Count - smCount));

            _exeCache = set;
            _exeCacheAt = DateTime.Now;
            return set;
        }

        /// <summary>
        /// Last-resort install probe. The Start-menu scan is the cheapest fallback but it misses
        /// plenty: a per-user install with no shortcut, a player registered only for "open with".
        /// The uninstall registry always lists them; <c>DisplayIcon</c> points at the real exe,
        /// except when it points at the uninstaller -- then we scan that folder instead.
        /// </summary>
        static void ScanUninstall(Dictionary<string, bool> set, RegistryKey root, string path)
        {
            try
            {
                using (var u = root.OpenSubKey(path))
                {
                    if (u == null) return;
                    string[] names = u.GetSubKeyNames();
                    for (int i = 0; i < names.Length; i++)
                    {
                        try
                        {
                            using (var e = u.OpenSubKey(names[i]))
                            {
                                if (e == null) continue;
                                string icon = e.GetValue("DisplayIcon") as string;
                                AddExeFromPath(set, icon);
                                // DisplayIcon often points at uninstall.exe, which tells us
                                // the install folder but not the player exe -- so scan that folder too.
                                string dir = null;
                                try
                                {
                                    string ip = CleanExePath(icon);
                                    if (!string.IsNullOrEmpty(ip)) dir = Path.GetDirectoryName(ip);
                                }
                                catch { }
                                string loc = e.GetValue("InstallLocation") as string;
                                if (!string.IsNullOrEmpty(loc) && Directory.Exists(loc)) dir = loc;
                                if (string.IsNullOrEmpty(dir)) continue;
                                try
                                {
                                    string[] exes = Directory.GetFiles(dir, "*.exe", SearchOption.TopDirectoryOnly);
                                    for (int k = 0; k < exes.Length && k < 40; k++) AddExeFromPath(set, exes[k]);
                                }
                                catch { }
                            }
                        }
                        catch { }
                    }
                }
            }
            catch { }
        }

        /// <summary>Turns an uninstall DisplayIcon value ("C:\app\x.exe,0") into a bare path.</summary>
        static string CleanExePath(string p)
        {
            if (string.IsNullOrEmpty(p)) return null;
            p = p.Trim().Trim('"');
            int comma = p.IndexOf(',');
            if (comma > 0) p = p.Substring(0, comma).Trim().Trim('"');
            if (!p.ToLowerInvariant().EndsWith(".exe", StringComparison.Ordinal)) return null;
            return p;
        }

        static void AddExeFromPath(Dictionary<string, bool> set, string p)
        {
            p = CleanExePath(p);
            if (p == null) return;
            try
            {
                string exe = Path.GetFileName(p).ToLowerInvariant();
                if (exe.Length > 4) set[exe] = true;
            }
            catch { }
        }

        static void AddKeys(Dictionary<string, bool> set, RegistryKey k)
        {
            if (k == null) return;
            string[] names = k.GetSubKeyNames();
            for (int i = 0; i < names.Length; i++)
            {
                string n = names[i];
                if (n.Length > 4 && n.ToLowerInvariant().EndsWith(".exe", StringComparison.Ordinal))
                    set[n.ToLowerInvariant()] = true;
            }
        }

        static void ScanShortcuts(Dictionary<string, bool> set, string root)
        {
            if (string.IsNullOrEmpty(root))
            {
                LyricsService.Log("players scan: no start-menu path for this user");
                return;
            }
            if (!Directory.Exists(root))
            {
                LyricsService.Log("players scan: missing " + root);
                return;
            }
            // Enumerating recursively in one call throws UnauthorizedAccessException as soon as a
            // single subfolder is locked down (the Start Menu contains a few), which is what kept
            // this scan at zero for months. Walk it by hand and skip what we cannot read.
            var files = new List<string>();
            WalkLnks(root, files, 0);
            if (files.Count == 0)
            {
                LyricsService.Log("players scan: no lnk under " + root);
                return;
            }
            int hit = 0;
            for (int i = 0; i < files.Count; i++)
            {
                string exe = ShortcutTarget(files[i]);
                if (string.IsNullOrEmpty(exe)) continue;
                hit++;
                set[exe] = true;
            }
            // Loud on purpose: for months this reported shortcuts=+0 and quietly dropped
            // installed players out of the list.
            LyricsService.Log("players scan: lnk " + files.Count + " -> " + hit + " with an exe in " + root);
        }

        /// <summary>Collects every .lnk below <paramref name="dir"/>, tolerating locked folders.</summary>
        static void WalkLnks(string dir, List<string> into, int depth)
        {
            if (depth > 8) return;
            try
            {
                string[] here = Directory.GetFiles(dir, "*.lnk");
                for (int i = 0; i < here.Length; i++) into.Add(here[i]);
            }
            catch { }
            string[] subs;
            try { subs = Directory.GetDirectories(dir); }
            catch { return; }
            for (int i = 0; i < subs.Length; i++)
            {
                // Junctions and symlinks can point back up the tree (and are rarely interesting).
                try
                {
                    var fi = new DirectoryInfo(subs[i]);
                    if ((fi.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                }
                catch { continue; }
                WalkLnks(subs[i], into, depth + 1);
            }
        }

        // ---- shell link parsing ------------------------------------------------------------
        // WScript.Shell was late-bound through reflection and returned nothing in this process,
        // so every start-menu scan came back empty. The .lnk format is a small, stable binary
        // structure (MS-SHLLINK), and all we need out of it is the target executable's name, so
        // read the file directly: LinkInfo first (the normal case), then the string table, then
        // a byte-level sweep for any "*.exe" the link happens to carry in some other field.
        static string ShortcutTarget(string path)
        {
            byte[] b;
            try { b = File.ReadAllBytes(path); }
            catch { return null; }
            if (b.Length < 0x4C) return null;
            if (BitConverter.ToInt32(b, 0) != 0x4C) return null;   // HeaderSize
            int flags = BitConverter.ToInt32(b, 0x14);
            bool wide = (flags & 0x80) != 0;                       // IsUnicode
            int p = 0x4C;
            if ((flags & 0x01) != 0)                               // HasLinkTargetIDList
            {
                if (p + 2 > b.Length) return null;
                int idl = BitConverter.ToUInt16(b, p);
                p += 2 + idl;
            }
            string best = null;
            if ((flags & 0x02) != 0 && p + 0x1C <= b.Length)       // HasLinkInfo
            {
                int size = BitConverter.ToInt32(b, p);
                if (size >= 0x1C && p + size <= b.Length)
                {
                    int baseA = SafeU32(b, p + 0x10), suffixA = SafeU32(b, p + 0x18);
                    int baseW = size >= 0x24 ? SafeU32(b, p + 0x1C) : 0;
                    int suffixW = size >= 0x24 ? SafeU32(b, p + 0x20) : 0;
                    string bs = baseW > 0 ? WideZ(b, p + baseW) : (baseA > 0 ? AnsiZ(b, p + baseA) : null);
                    string sf = suffixW > 0 ? WideZ(b, p + suffixW) : (suffixA > 0 ? AnsiZ(b, p + suffixA) : null);
                    if (!string.IsNullOrEmpty(bs) && EndsExe(bs)) best = bs;
                    else if (!string.IsNullOrEmpty(bs) && !string.IsNullOrEmpty(sf)) best = bs + sf;
                }
                p += Math.Max(size, 0);
            }
            // StringData: NAME, RELATIVE_PATH, WORKING_DIR, COMMAND_LINE_ARGUMENTS, ICON_LOCATION.
            for (int k = 0; k < 5 && p + 2 <= b.Length; k++)
            {
                if ((flags & (1 << (2 + k))) == 0) continue;
                int chars = BitConverter.ToUInt16(b, p);
                p += 2;
                int bytes = wide ? chars * 2 : chars;
                if (p + bytes > b.Length) break;
                string v = wide ? Encoding.Unicode.GetString(b, p, bytes)
                                : Encoding.Default.GetString(b, p, bytes);
                p += bytes;
                if (EndsExe(v)) { best = v; break; }
            }
            string exe = ExeName(best);
            if (exe != null) return exe;
            // Last resort: the link may only carry a relative target. Sweep the raw bytes for an
            // "*.exe" in ANSI or UTF-16 and keep the first plausible name.
            return SweepExe(b);
        }

        static bool EndsExe(string s)
        {
            return !string.IsNullOrEmpty(s) && s.Length > 4 &&
                   s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
        }

        static string ExeName(string path)
        {
            if (!EndsExe(path)) return null;
            int cut = path.LastIndexOfAny(new char[] { '\\', '/' });
            string name = cut >= 0 ? path.Substring(cut + 1) : path;
            if (name.Length < 5) return null;
            return name.ToLowerInvariant();
        }

        static int SafeU32(byte[] b, int off)
        {
            if (off < 0 || off + 4 > b.Length) return 0;
            return (int)BitConverter.ToUInt32(b, off);
        }

        static string AnsiZ(byte[] b, int off)
        {
            if (off <= 0 || off >= b.Length) return null;
            int i = off;
            while (i < b.Length && b[i] != 0) i++;
            if (i <= off) return null;
            return Encoding.Default.GetString(b, off, i - off);
        }

        static string WideZ(byte[] b, int off)
        {
            if (off <= 0 || off + 1 >= b.Length) return null;
            int i = off;
            while (i + 1 < b.Length && (b[i] != 0 || b[i + 1] != 0)) i += 2;
            if (i <= off) return null;
            return Encoding.Unicode.GetString(b, off, i - off);
        }

        /// <summary>Finds the first "something.exe" in the file, ANSI or UTF-16 encoded.</summary>
        static string SweepExe(byte[] b)
        {
            for (int i = 0; i + 4 <= b.Length; i++)
            {
                bool ansi = (b[i] == (byte)'.' && i + 4 <= b.Length &&
                             (b[i + 1] | 0x20) == (byte)'e' && (b[i + 2] | 0x20) == (byte)'x' && (b[i + 3] | 0x20) == (byte)'e');
                bool utf16 = i + 8 <= b.Length && b[i] == (byte)'.' && b[i + 1] == 0 &&
                             (b[i + 2] | 0x20) == (byte)'e' && b[i + 3] == 0 &&
                             (b[i + 4] | 0x20) == (byte)'x' && b[i + 5] == 0;
                if (!ansi && !utf16) continue;
                int back = i;
                if (utf16)
                {
                    while (back - 2 >= 0 && b[back - 1] == 0 &&
                           b[back - 2] >= 0x20 && b[back - 2] < 0x7F) back -= 2;
                    if (i - back < 2) continue;
                    string w = Encoding.Unicode.GetString(b, back, i + 8 - back);
                    string n = ExeName(w);
                    if (n != null) return n;
                }
                else
                {
                    while (back - 1 >= 0 && b[back - 1] >= 0x20 && b[back - 1] < 0x7F) back--;
                    if (i - back < 2) continue;
                    string a = Encoding.Default.GetString(b, back, i + 4 - back);
                    string n = ExeName(a);
                    if (n != null) return n;
                }
            }
            return null;
        }

        /// <summary>True when a process with one of this player's exe names is alive right now.</summary>
        // Portable builds (the LX Music green zip, a self-extracted player …) never touch the
        // start menu, App Paths or the uninstall list, so the only trace they leave is a running
        // process. Remember where that process lived; next launch, the file alone proves the
        // player is installed, and the debug-port button can start it while it is closed.
        static readonly Dictionary<string, string> _learned =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>True when a newly learned path has not been written to config.ini yet.</summary>
        public static bool LearnedDirty;

    }
}
