// ---------------------------------------------------------------------------
// Program.Commands.cs
//
/// The one-shot command line modes (--lyrtest, --apply-update, --ensure, --updcheck,
/// --smtcdump, --proccount, --shortcut, --origin, --cdpprobe, --cdpeval, --uninstall) and
/// the small helpers they need. Split out of Program.cs; pure code motion, the dispatch
/// order is unchanged.
// ---------------------------------------------------------------------------
using System;
using System.IO;
using System.Threading;

namespace Amc
{
    static partial class Program
    {
        /// <summary>
        /// One-shot command modes. Each one finishes without ever touching the UI, so they run
        /// before the single-instance mutex. Returns true when the call was handled and the
        /// process must exit. The order here is load-bearing: --apply-update has to swap the
        /// file while the old instance still owns the mutex, and --uninstall kills live copies
        /// itself.
        /// </summary>
        static bool RunCommand(string[] args)
        {
            if (args != null && args.Length >= 3 && args[0] == "--lyrtest")
            {
                RunLyricTest(args);
                return true;
            }

            // The update helper: a second copy of this exe that waits for us to exit, swaps the
            // file and relaunches. It must run before the single-instance mutex, because the
            // instance it is waiting on still owns that mutex.
            if (args != null && args.Length >= 3 && args[0] == "--apply-update")
            {
                int waitPid = 0;
                int.TryParse(args[2], out waitPid);
                Environment.Exit(Updater.RunApply(args[1], waitPid));
                return true;
            }

            // Housekeeping: a previous update may have left the renamed exe behind.
            try
            {
                string selfPath = System.Reflection.Assembly.GetEntryAssembly().Location;
                if (!string.IsNullOrEmpty(selfPath) && File.Exists(selfPath + ".old")) File.Delete(selfPath + ".old");
            }
            catch { }

            if (args != null && args.Length >= 1 && args[0] == "--ensure")
            {
                RunEnsure();
                return true;
            }

            // --updcheck: run the update check from the console and print what happened. The
            // About page reports the same failures, but a headless run is the quickest way to tell
            // "GitHub is unreachable" apart from "the payload changed shape".
            if (args != null && args.Length >= 1 && args[0] == "--updcheck")
            {
                try
                {
                    UpdateInfo u = Updater.Check();
                    Console.WriteLine(u == null
                        ? "up to date (" + Strings.T("app.version") + ")"
                        : "update " + u.Tag + " asset=" + u.AssetName + " size=" + u.Size);
                }
                catch (Exception ex)
                {
                    Console.WriteLine("check failed: " + ex.GetType().Name + ": " + ex.Message);
                    if (ex.InnerException != null)
                        Console.WriteLine("  inner: " + ex.InnerException.GetType().Name + ": " + ex.InnerException.Message);
                }
                return true;
            }

            if (args != null && args.Length >= 1 && args[0] == "--smtcdump")
            {
                RunSmtcDump();
                return true;
            }

            if (args != null && args.Length >= 1 && args[0] == "--proccount")
            {
                RunProcCount();
                return true;
            }

            // Uninstall runs before the single-instance guard: it has to be able to run while a
            // normal copy is still alive, and it kills that copy itself.
            if (args != null && args.Length >= 1 && args[0] == "--shortcut")
            {
                // Create a shortcut where the user can find it, then exit.
                string where = args.Length >= 2 ? args[1] : "desktop";
                string made = (where == "startmenu") ? Shortcut.CreateStartMenu() : Shortcut.CreateDesktop();
                LyricsService.Log("shortcut: --shortcut " + where + " -> " + (made == null ? "failed" : made));
                return true;
            }

            if (args != null && args.Length >= 1 && args[0] == "--origin")
            {
                // Prints the build stamp into data\origin.txt, so anybody can check that a copy
                // claiming to be Lyricard really came from this source tree.
                try
                {
                    string line = BuildStamp.Describe();
                    LyricsService.Log("origin " + line);
                    File.WriteAllText(Path.Combine(Config.Dir, "origin.txt"), line + Environment.NewLine);
                }
                catch { }
                return true;
            }

            if (args != null && args.Length >= 1 && args[0] == "--cdpprobe")
            {
                // Which of the four layers answers on this port, and with what numbers. Used to
                // decide whether a new CEF player needs a per-player tweak or nothing at all.
                int probePort = 9222;
                if (args.Length >= 2) int.TryParse(args[1], out probePort);
                try { Console.OutputEncoding = System.Text.Encoding.UTF8; } catch { }
                string report;
                try { report = CdpBridge.Probe(probePort); }
                catch (Exception ex) { report = "probe failed: " + ex.GetType().Name + " " + ex.Message; }
                try
                {
                    string path = Path.Combine(Config.Dir, "cdpprobe.txt");
                    File.WriteAllText(path, report + Environment.NewLine);
                    LyricsService.Log("cdpprobe -> " + path);
                }
                catch { }
                try { Console.WriteLine(report); } catch { }
                return true;
            }

            if (args != null && args.Length >= 1 && args[0] == "--cdpeval")
            {
                // Debug helper that runs arbitrary JS inside the player page. Local-only, but a
                // shipped build should not carry an unrestricted "run this expression" entry.
                if (Environment.GetEnvironmentVariable("AMC_DEV") != "1")
                {
                    try { Console.WriteLine("--cdpeval is disabled in release builds (set AMC_DEV=1)."); } catch { }
                    return true;
                }
                // Debug helper: run one expression on the player page and print the answer.
                int evalPort = 9222;
                if (args.Length >= 2) int.TryParse(args[1], out evalPort);
                string js = args.Length >= 3 ? args[2] : "document.title";
                string r;
                try { r = CdpBridge.EvalOnce(js, evalPort); }
                catch (Exception ex) { r = "eval failed: " + ex.GetType().Name + " " + ex.Message; }
                try { Console.OutputEncoding = System.Text.Encoding.UTF8; } catch { }
                try { Console.WriteLine(r); } catch { }
                try { LyricsService.Log("cdpeval -> " + r); } catch { }
                return true;
            }

            if (args != null && args.Length >= 1 && args[0] == "--uninstall")
            {
                bool silent = HasArg(args, "--silent");
                // --silent keeps the user's own lyrics; only --purge-user-data deletes them.
                bool purge = HasArg(args, "--purge-user-data");
                try { Config c0 = Config.Load(); Strings.Resolve(c0.Lang); } catch { }
                Uninstall.Run(false, silent, purge);
                return true;
            }

            return false;
        }


        static void RunProcCount()
        {
            var sb = new System.Text.StringBuilder();
            try
            {
                var all = System.Diagnostics.Process.GetProcesses();
                sb.AppendLine("all=" + all.Length);
                var am = System.Diagnostics.Process.GetProcessesByName("AppleMusic");
                sb.AppendLine("am=" + am.Length);
                for (int i = 0; i < all.Length; i++)
                {
                    string nm = "";
                    try { nm = all[i].ProcessName; } catch { continue; }
                    if (nm.IndexOf("Apple", StringComparison.OrdinalIgnoreCase) >= 0)
                        sb.AppendLine("  hit " + nm + " " + all[i].Id);
                }
            }
            catch (Exception ex)
            {
                sb.AppendLine("err " + ex.GetType().Name + ": " + ex.Message);
            }
            string path = System.IO.Path.Combine(Config.Dir, "proccount.txt");
            try { System.IO.File.WriteAllText(path, sb.ToString(), System.Text.Encoding.UTF8); } catch { }
        }

        static void RunSmtcDump()
        {
            var sb = new System.Text.StringBuilder();
            try
            {
                var mgr = SmtcService.Wait(Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager.RequestAsync());
                var list = mgr.GetSessions();
                sb.AppendLine("sessions=" + list.Count);
                for (int i = 0; i < list.Count; i++)
                {
                    var s = list[i];
                    string aumid = s.SourceAppUserModelId;
                    string info = "";
                    try
                    {
                        var mp = SmtcService.Wait(s.TryGetMediaPropertiesAsync());
                        info = mp.Title + " | " + mp.Artist;
                    }
                    catch (Exception ex)
                    {
                        info = "media fail " + ex.GetType().Name + ": " + ex.Message;
                    }
                    string pb = "";
                    bool canSeek = false, canRate = false;
                    try
                    {
                        var pi = s.GetPlaybackInfo();
                        // PlaybackType is how Windows tells music from video; browsers report it too.
                        pb = pi.PlaybackStatus + " type=" + pi.PlaybackType;
                        var ctl = pi.Controls;
                        canSeek = ctl.IsPlaybackPositionEnabled;
                        canRate = ctl.IsPlaybackRateEnabled;
                    }
                    catch { }
                    string tl = "";
                    try
                    {
                        var t = s.GetTimelineProperties();
                        tl = " pos=" + t.Position.TotalSeconds.ToString("0.0") + " end=" + t.EndTime.TotalSeconds.ToString("0.0");
                    }
                    catch { }
                    sb.AppendLine("  [" + i + "] " + aumid + " :: " + pb + " :: seek=" + canSeek + " rate=" + canRate + tl + " :: " + info);
                }
            }
            catch (Exception ex)
            {
                sb.AppendLine("dump fail " + ex.GetType().Name + ": " + ex.Message);
            }
            string path = System.IO.Path.Combine(Config.Dir, "smtc.txt");
            try { System.IO.File.WriteAllText(path, sb.ToString(), System.Text.Encoding.UTF8); }
            catch { }
            LyricsService.Log("smtcdump -> " + path);
        }

        /// <summary>Value after <paramref name="name"/> ("--page about" -> "about"), or null.</summary>
        static string ArgValue(string[] args, string name)
        {
            if (args == null) return null;
            for (int i = 0; i + 1 < args.Length; i++) if (args[i] == name) return args[i + 1];
            return null;
        }

        static bool HasArg(string[] args, string name)
        {
            if (args == null) return false;
            for (int i = 0; i < args.Length; i++) if (args[i] == name) return true;
            return false;
        }

        static void RunEnsure()
        {
            LyricsService.Log("ensure: start");
            bool am = false;
            try
            {
                var ps = System.Diagnostics.Process.GetProcessesByName("AppleMusic");
                am = ps != null && ps.Length > 0;
                LyricsService.Log("ensure: found=" + (ps == null ? -1 : ps.Length));
            }
            catch (Exception ex)
            {
                LyricsService.Log("ensure scan fail " + ex.GetType().Name + ": " + ex.Message);
            }
            if (!am) return;
            bool createdNew;
            using (var mutex = new Mutex(true, SingleInstanceMutex, out createdNew))
            {
                if (!createdNew) return;
                try { mutex.ReleaseMutex(); } catch { }
            }

            try
            {
                string exe = System.Reflection.Assembly.GetExecutingAssembly().Location;
                var psi = new System.Diagnostics.ProcessStartInfo(exe);
                psi.UseShellExecute = false;
                psi.WorkingDirectory = System.IO.Path.GetDirectoryName(exe);
                System.Diagnostics.Process.Start(psi);
                LyricsService.Log("ensure: Apple Music is running, card launched");
            }
            catch (Exception ex)
            {
                LyricsService.Log("ensure fail " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        static void RunLyricTest(string[] args)
        {
            string title = args[1];
            string artist = args[2];
            double dur = 0;
            if (args.Length > 3) double.TryParse(args[3], System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out dur);
            var svc = new LyricsService();
            var doc = svc.Get(title, artist, dur, true);
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("query=" + title + " | " + artist + " | " + dur);
            if (doc == null)
            {
                sb.AppendLine("RESULT=NULL");
            }
            else
            {
                sb.AppendLine("RESULT src=" + doc.Source + " lines=" + doc.Lines.Count + " instr=" + doc.Instrumental + " matched=" + doc.Matched);
                if (doc.Lines.Count > 0)
                {
                    sb.AppendLine("first=" + doc.Lines[0].Time.ToString("0.00") + " " + doc.Lines[0].Text);
                    sb.AppendLine("last=" + doc.Lines[doc.Lines.Count - 1].Time.ToString("0.00") + " " + doc.Lines[doc.Lines.Count - 1].Text);
                    sb.AppendLine("--- all ---");
                    foreach (var l in doc.Lines) sb.AppendLine(l.Time.ToString("0.00") + "  " + l.Text);
                }
            }
            try
            {
                var outp = System.IO.Path.Combine(Config.Dir, "lyrtest.txt");
                System.IO.File.WriteAllText(outp, sb.ToString(), System.Text.Encoding.UTF8);
            }
            catch { }
            try
            {
                Console.WriteLine(sb.ToString());
            }
            catch { }
        }
    }
}
