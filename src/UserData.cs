// ---------------------------------------------------------------------------
// UserData.cs
//
/// The folders that hold the user's own work rather than the app's data, and the
/// "move them somewhere safe" step the uninstaller runs before data\ is deleted.
// ---------------------------------------------------------------------------
using System;
using System.Collections.Generic;
using System.IO;

namespace Amc
{
    /// <summary>
    /// data\lrc is where the user drops hand-made / hand-timed .lrc files (it is the
    /// highest-priority lyric source), and data\lrc-export is where the share export writes.
    /// Neither is app data: uninstalling must never destroy them. They are moved to a
    /// timestamped "Lyricard-Backup-…" folder next to the exe before data\ goes away.
    ///
    /// Kept as a separate file so the rule can be tested on a plain temp directory without
    /// starting the UI or touching the real install.
    /// </summary>
    public static class UserData
    {
        /// <summary>Folder names inside data\ that belong to the user, not to the app.</summary>
        public static readonly string[] Folders = new string[] { "lrc", "lrc-export" };

        /// <summary>
        /// Single files inside data\ that are the user's work too. layout.ini is the editable
        /// template the README advertises since v0.3 and every preset writes back into; dropping
        /// it on uninstall would throw away a layout the user dragged by hand. .prev is the copy
        /// the template writer keeps next to it.
        /// </summary>
        public static readonly string[] Files = new string[] { "layout.ini", "layout.ini.prev" };

        /// <summary>Test switch: a folder/file name that must fail to move (set by smoke.cs).</summary>
        internal static string TestRefuseMove = null;

        /// <summary>True when data\ still holds files the user would miss.</summary>
        public static bool HasUserFiles(string dataDir)
        {
            return Pending(dataDir).Count > 0;
        }

        /// <summary>
        /// Move every non-empty user folder out of <paramref name="dataDir"/> into a fresh
        /// backup folder. Returns the backup root, or null when there was nothing to keep
        /// (or nothing could be moved). A null result means the caller must NOT delete data\.
        /// </summary>
        public static string Preserve(string dataDir, string exeDir)
        {
            List<string> pending = Pending(dataDir);
            if (pending.Count == 0) return null;

            string root = NewBackupRoot(exeDir);
            if (root == null) return null;

            // All-or-nothing: the caller deletes data\ only when this returns a root, so a
            // half-finished rescue must not report success - the folder that refused to move
            // would then be deleted together with everything else.
            int moved = 0;
            int failed = 0;
            for (int i = 0; i < pending.Count; i++)
            {
                string src = Path.Combine(dataDir, pending[i]);
                string dst = Path.Combine(root, pending[i]);
                if (MoveEntry(src, dst, pending[i])) moved++;
                else failed++;
            }

            if (failed > 0)
            {
                LyricsService.Log("userdata: " + failed + " item(s) could not be moved, keeping data\\");
                return null;
            }
            if (moved > 0) return root;

            // Created the folder but rescued nothing: leave no empty husk behind.
            try { Directory.Delete(root, true); } catch { }
            return null;
        }

        // ------------------------------------------------------------------

        static List<string> Pending(string dataDir)
        {
            var list = new List<string>();
            if (string.IsNullOrEmpty(dataDir) || !Directory.Exists(dataDir)) return list;
            for (int i = 0; i < Folders.Length; i++)
            {
                string dir = Path.Combine(dataDir, Folders[i]);
                try
                {
                    if (!Directory.Exists(dir)) continue;
                    if (Directory.GetFiles(dir, "*", SearchOption.AllDirectories).Length == 0) continue;
                    list.Add(Folders[i]);
                }
                catch { }
            }
            for (int i = 0; i < Files.Length; i++)
            {
                try
                {
                    FileInfo f = new FileInfo(Path.Combine(dataDir, Files[i]));
                    if (f.Exists && f.Length > 0) list.Add(Files[i]);
                }
                catch { }
            }
            return list;
        }

        /// <summary>
        /// Prefer a sibling of the exe (same volume, so this is a rename); fall back to Documents
        /// and then temp when the install folder is read-only or on a read-only medium.
        /// </summary>
        static string NewBackupRoot(string exeDir)
        {
            string[] bases = new string[]
            {
                exeDir,
                SafeFolder(Environment.SpecialFolder.MyDocuments),
                Path.GetTempPath()
            };
            for (int i = 0; i < bases.Length; i++)
            {
                string b = bases[i];
                if (string.IsNullOrEmpty(b)) continue;
                try
                {
                    string stamp = "Lyricard-Backup-" + DateTime.Now.ToString("yyyyMMdd-HHmm");
                    string root = Path.Combine(b, stamp);
                    int n = 1;
                    while (Directory.Exists(root)) root = Path.Combine(b, stamp + "-" + n++);
                    Directory.CreateDirectory(root);
                    return root;
                }
                catch { }
            }
            return null;
        }

        static string SafeFolder(Environment.SpecialFolder f)
        {
            try { return Environment.GetFolderPath(f); } catch { return null; }
        }

        static bool MoveEntry(string src, string dst, string name)
        {
            if (string.Equals(name, TestRefuseMove, StringComparison.OrdinalIgnoreCase)) return false;
            if (Directory.Exists(src)) return MoveDir(src, dst);
            return MoveFile(src, dst);
        }

        /// <summary>Rename first, then copy + delete: the same file can sit on another volume.</summary>
        static bool MoveFile(string src, string dst)
        {
            try { File.Move(src, dst); return true; }
            catch { }
            try
            {
                File.Copy(src, dst, true);
                File.Delete(src);
                return true;
            }
            catch { return false; }
        }

        /// <summary>Rename first (cheap, same volume), then fall back to copy + delete.</summary>
        static bool MoveDir(string src, string dst)
        {
            try { Directory.Move(src, dst); return true; }
            catch { }

            try
            {
                CopyTree(src, dst);
                Directory.Delete(src, true);
                return true;
            }
            catch { return false; }
        }

        static void CopyTree(string src, string dst)
        {
            Directory.CreateDirectory(dst);
            string[] files = Directory.GetFiles(src);
            for (int i = 0; i < files.Length; i++)
                File.Copy(files[i], Path.Combine(dst, Path.GetFileName(files[i])), true);
            string[] dirs = Directory.GetDirectories(src);
            for (int i = 0; i < dirs.Length; i++)
                CopyTree(dirs[i], Path.Combine(dst, Path.GetFileName(dirs[i])));
        }
    }
}
