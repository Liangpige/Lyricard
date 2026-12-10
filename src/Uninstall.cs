// ---------------------------------------------------------------------------
// Uninstall.cs
//
/// The --uninstall path: stop the app, drop the Run entry, delete data\, then delete the
/// exe itself from a detached helper.
// ---------------------------------------------------------------------------
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Windows;

namespace Amc
{
    /// <summary>
    /// Portable "uninstaller": the app has no registry footprint beyond the Run key and no files
    /// outside its own folder, so uninstalling means - stop every copy, drop the Run value,
    /// delete the data folder (config + lyric cache) and finally delete the exe itself.
    ///
    /// The exe cannot delete itself while it is running, so the last step is handed to a detached
    /// cmd.exe that waits a second and then deletes the file (and the folder, if it is now empty).
    /// </summary>
    public static class Uninstall
    {
        /// <summary>
        /// Run the whole routine. With confirm=true the user sees a Yes/No box first.
        /// Unless <paramref name="purgeUser"/> is set, data\lrc and data\lrc-export are moved
        /// to a "Lyricard-Backup-…" folder before data\ is deleted.
        /// </summary>
        public static void Run(bool confirm, bool silent, bool purgeUser)
        {
            if (confirm && !silent)
            {
                MessageBoxResult r = MessageBox.Show(
                    Strings.T("uninst.confirm"),
                    Strings.T("uninst.title"),
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Warning);
                if (r != MessageBoxResult.Yes) return;
            }

            int killed = KillOtherCopies();
            bool regCleared = false;
            string kept = null;
            try
            {
                AutoStart.Set(false);
                regCleared = !AutoStart.IsEnabled();
            }
            catch { }

            string exe = System.Reflection.Assembly.GetExecutingAssembly().Location;
            string exeDir = null;
            try { exeDir = Path.GetDirectoryName(exe); } catch { }

            int removed = DeleteDataFolders(purgeUser, exeDir, out kept);

            LyricsService.Log("uninstall: killed=" + killed + " regCleared=" + regCleared
                + " removedDirs=" + removed + " keptUserData=" + (kept ?? "-") + " exe=" + exe);

            if (!silent)
            {
                string msg = Strings.F("uninst.done", killed, regCleared ? 1 : 0, removed);
                if (!string.IsNullOrEmpty(kept)) msg += "\n\n" + Strings.F("uninst.kept", kept);
                MessageBox.Show(
                    msg,
                    Strings.T("uninst.title"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }

            ScheduleSelfDelete(exe);

            // The --uninstall switch runs before any Application is created (Program.cs), so
            // Application.Current is null there and the old call threw right after the data
            // folder was already gone.
            Application app = Application.Current;
            if (app != null) app.Shutdown();
            else Environment.Exit(0);
        }

        /// <summary>Kill every other AppleMusicCard.exe so the files can be removed.</summary>
        static int KillOtherCopies()
        {
            int n = 0;
            try
            {
                int me = Process.GetCurrentProcess().Id;
                // Match by executable folder, not just by image name: a stranger's program that
                // happens to be called Lyricard.exe must survive an uninstall.
                string dir = null;
                try { dir = NormDir(Path.GetDirectoryName(Process.GetCurrentProcess().MainModule.FileName)); } catch { }
                string[] names = { "Lyricard", "AppleMusicCard" };
                foreach (string nm in names)
                {
                    Process[] procs = Process.GetProcessesByName(nm);
                    try
                    {
                        foreach (Process p in procs)
                        {
                            if (p.Id == me) continue;
                            string path = null;
                            try { path = p.MainModule.FileName; } catch { }
                            string pdir = null;
                            if (path != null) { try { pdir = NormDir(Path.GetDirectoryName(path)); } catch { } }
                            if (dir == null || pdir == null || !string.Equals(pdir, dir, StringComparison.OrdinalIgnoreCase))
                                continue;
                            try { p.Kill(); p.WaitForExit(3000); n++; }
                            catch { }
                        }
                    }
                    finally { for (int i = 0; i < procs.Length; i++) procs[i].Dispose(); }
                }
            }
            catch { }
            return n;
        }

        /// <summary>
        /// Full path, no trailing separator or dot-segment: MSYS-started processes report image
        /// paths like "E:\tmp-shots\uninF\.\Lyricard.exe", which defeats a plain compare.
        /// </summary>
        static string NormDir(string d)
        {
            if (string.IsNullOrEmpty(d)) return null;
            try { d = Path.GetFullPath(d); } catch { }
            return d.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }

        /// <summary>
        /// Delete data\ next to the exe. data\lrc and data\lrc-export are first moved to a
        /// timestamped backup folder (unless the caller asked for a full purge); when the move
        /// fails, data\ is left in place rather than deleting files we could not rescue.
        /// Legacy %APPDATA% folders from pre-portable versions are left alone: they are not this
        /// install's data, and deleting them would be a surprise.
        /// </summary>
        static int DeleteDataFolders(bool purgeUser, string exeDir, out string kept)
        {
            kept = null;
            if (string.IsNullOrEmpty(exeDir)) return 0;

            string data = Path.Combine(exeDir, "data");
            int removed = 0;
            try
            {
                if (!Directory.Exists(data)) return 0;

                if (!purgeUser)
                {
                    string root = UserData.Preserve(data, exeDir);
                    if (root != null) kept = root;
                    else if (UserData.HasUserFiles(data))
                    {
                        // Something could not be moved: keeping data\ is the only way to keep the user files.
                        LyricsService.Log("uninstall: user files could not be moved, keeping " + data);
                        return 0;
                    }
                }

                Directory.Delete(data, true);
                removed++;
            }
            catch (Exception ex) { LyricsService.Log("uninstall: delete failed " + ex.Message); }
            return removed;
        }

        /// <summary>
        /// Hand the delete to a detached shell: it waits ~1.5s (so this process can exit and the
        /// image lock is released), deletes the exe, then removes the folder when it is empty.
        /// </summary>
        static void ScheduleSelfDelete(string exePath)
        {
            try
            {
                string dir = Path.GetDirectoryName(exePath);
                string cmd = "/c ping -n 2 127.0.0.1 >nul & del /f /q \"" + exePath + "\"";
                if (!string.IsNullOrEmpty(dir))
                {
                    // The folder also holds the shortcut the app creates on first run; without
                    // this the directory survives an uninstall because rmdir only removes empties.
                    cmd += " & del /f /q \"" + Path.Combine(dir, "Lyricard.lnk") + "\" 2>nul";
                    cmd += " & del /f /q \"" + Path.Combine(dir, "Make shortcut.cmd") + "\" 2>nul";
                    cmd += " & rmdir \"" + dir + "\" 2>nul";
                }
                var psi = new ProcessStartInfo("cmd.exe", cmd);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                Process.Start(psi);
            }
            catch { }
        }
    }
}
