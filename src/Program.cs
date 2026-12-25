// ---------------------------------------------------------------------------
// Program.cs
//
/// Entry point: single-instance mutex, command-line switches, and the tray/card/main
/// window wiring for both the normal and the --background start.
// ---------------------------------------------------------------------------
using System;
using System.IO;
using System.Threading;
using System.Windows;

namespace Amc
{
    /// <summary>
    /// Entry point plus the command line modes: normal run, <c>--ensure</c>, <c>--smtcdump</c>,
    /// <c>--lyrtest</c>, <c>--proccount</c> and <c>--uninstall</c>.
    /// </summary>
    static partial class Program
    {
        // Both the instance guard and the --ensure probe must use this name; they had drifted
        // apart, so --ensure always thought nothing was running and spawned a doomed copy.
        internal const string SingleInstanceMutex = "Local\\Lyricard-m7Q2";
        // A second, development instance can be started with --instance <tag> (or
        // AMC_DEV_INSTANCE=<tag>). It gets
        // its own mutex/show-event pair so UI work never wakes or closes the installed copy;
        // the normal app (tag empty) keeps the exact names above.
        internal static readonly string InstanceMutex = InstanceName(SingleInstanceMutex);
        internal static readonly string ShowEventName = InstanceName("Local\\Lyricard-show");

        static string InstanceName(string name)
        {
            string tag = Environment.GetEnvironmentVariable("AMC_DEV_INSTANCE");
            if (string.IsNullOrEmpty(tag))
            {
                string[] args = Environment.GetCommandLineArgs();
                for (int i = 0; i + 1 < args.Length; i++)
                    if (args[i] == "--instance") { tag = args[i + 1]; break; }
            }
            if (string.IsNullOrEmpty(tag)) return name;
            for (int i = 0; i < tag.Length; i++)
            {
                char c = tag[i];
                bool ok = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '-' || c == '_';
                if (!ok || tag.Length > 24) return name;
            }
            return name + "-dev-" + tag;
        }

        [STAThread]
        static void Main(string[] args)
        {
            if (RunCommand(args)) return;

            // A DPI-driven restart (DpiWatch.SelfRestart) starts the child before the parent has
            // released Local\Lyricard-m7Q2. Without this grace period the child would mistake
            // itself for a second instance, signal the dying parent and exit — leaving nothing.
            if (HasArg(args, "--resume-after-dpi")) Thread.Sleep(1800);

            bool createdNew;
            using (var mutex = new Mutex(true, InstanceMutex, out createdNew))
            {
                if (!createdNew)
                {
                    // Already running: if this launch was a plain double-click (not the logon
                    // --background entry), ask the live instance to raise its main page instead of
                    // silently exiting. That is what makes the shortcut feel like it works.
                    if (!HasArg(args, "--background"))
                    {
                        try
                        {
                            using (var ev = System.Threading.EventWaitHandle.OpenExisting(ShowEventName))
                                ev.Set();
                        }
                        catch { }
                    }
                    return;
                }

                // Created by the first instance, waited on by a background thread below.
                System.Threading.EventWaitHandle showEvent = null;
                try
                {
                    showEvent = new System.Threading.EventWaitHandle(
                        false, System.Threading.EventResetMode.AutoReset, ShowEventName);
                }
                catch { }

                var app = new Application();
                app.ShutdownMode = ShutdownMode.OnExplicitShutdown;

                AppDomain.CurrentDomain.UnhandledException += delegate(object s2, UnhandledExceptionEventArgs e2)
                {
                    LyricsService.Log("UNHANDLED " + e2.ExceptionObject);
                };
                app.DispatcherUnhandledException += delegate(object s2, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e2)
                {
                    LyricsService.Log("UI-EX " + e2.Exception.GetType().Name + ": " + e2.Exception.Message);
                    e2.Handled = true;
                };

                LyricsService.Log("=== app start ===");

                var cfg = Config.Load();
                // The control panel's remembered colour room. Must be loaded before any
                // studio widget (including the tray's ShowEvent window) is constructed; it
                // only changes the editor chrome, never the desktop card's own look.
                StudioPalette.Apply(cfg.StudioTheme);
                if (cfg.Pruned)
                {
                    // Rewrite once so the retired key stops travelling with the config file.
                    try { cfg.Save(); } catch { }
                }
            // Audio assisted sync is still an experiment: with AudioProbe on we only *measure*
            // the 300-3400 Hz level and log it around each line change. Nothing reads it back yet.
            AudioVoice.ProbeEnabled = cfg.AudioProbe;
            AudioVoice.GateEnabled = cfg.AudioGate;
            int reactorsOn = 0;
            for (int i = 0; i < cfg.Reactors.Count; i++) if (cfg.Reactors[i].On) reactorsOn++;
            LyricsService.Log("reactors=" + cfg.Reactors.Count + " on=" + reactorsOn);
            if (AudioVoice.ProbeEnabled || AudioVoice.GateEnabled)
            {
                AudioVoice.Start();
                LyricsService.Log("audio probe on (300-3400 Hz, log only)"
                    + (AudioVoice.GateEnabled ? ", gate on" : ""));
            }

            // Player bindings: when the user bound at least one player, only those players may
            // drive the card (that is also what keeps browsers out of it).
            Players.ApplyBindings(cfg);
            Strings.Resolve(cfg.Lang);

                // Portable entry point: a shortcut with the app icon next to the exe.
                // Created on first start because a build-time .lnk would point at the build machine.
                Shortcut.EnsureFolderShortcut();

                // Only the integrity level and elevation are logged: they are what actually explains
                // "the card cannot see Apple Music". The account and machine name are deliberately
                // left out, because users paste this log into bug reports.
                try
                {
                    var wi = System.Security.Principal.WindowsIdentity.GetCurrent();
                    bool admin = new System.Security.Principal.WindowsPrincipal(wi)
                        .IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
                    LyricsService.Log("token intg=" + TokenInfo.IntegrityLevel() + " admin=" + admin);
                }
                catch { }

                try
                {
                    AutoStart.RemoveLegacy();
                    if (cfg.AutoStart != AutoStart.IsEnabled()) AutoStart.Set(cfg.AutoStart);
                    LyricsService.Log("autostart=" + cfg.AutoStart + " reg=" + AutoStart.IsEnabled() + " err=" + AutoStart.LastError);
                }
                catch { }

                var smtc = new SmtcService();
                smtc.ListenAll = cfg.ListenAll;
                smtc.Start();

                var win = new CardWindow(cfg, smtc);
                // Launching the exe means 'open the app': show the main page, and keep the
                // card on the desktop as before. Logon launches pass --background and stay quiet.
                if (!HasArg(args, "--background")) MainWindow.Open(cfg, win);
                // Logon launch: no main window, and the card waits for a player.
                win.HideWhenIdle = HasArg(args, "--background");
                win.HideFullscreen = cfg.HideFullscreen;

                // A second launch (shortcut double-click while we are already running) pings this
                // event; hop back to the UI thread and show the page.
                if (showEvent != null)
                {
                    var waiter = new System.Threading.Thread(delegate()
                    {
                        while (true)
                        {
                            try { if (!showEvent.WaitOne()) break; }
                            catch { break; }
                            try
                            {
                                app.Dispatcher.BeginInvoke((Action)delegate
                                {
                                    // If the display scale changed while we were hidden, this ping is
                                    // the user asking "show me" — a stale 100% page is not an answer:
                                    // hand over to a fresh process instead.
                                    if (DpiWatch.Drifted(win, new System.Windows.Interop.WindowInteropHelper(win).Handle))
                                    {
                                        DpiWatch.RestartNow("second_launch");
                                        return;
                                    }
                                    MainWindow.Open(cfg, win);
                                });
                            }
                            catch { }
                        }
                    });
                    waiter.IsBackground = true;
                    waiter.Name = "lyricard-show-watch";
                    waiter.Start();
                }
                // --settings must not depend on the card ever being shown: with no player the
                // card stays hidden and its OnLoaded never fires, which used to swallow the flag.
                if (HasArg(args, "--settings"))
                {
                    app.Dispatcher.BeginInvoke((Action)delegate
                    {
                        try
                        {
                            MainWindow.Open(cfg, win).ShowPage("look");
                            LyricsService.Log("settings -> appearance page (startup)");
                        }
                        catch (Exception ex) { LyricsService.Log("settings startup failed: " + ex.Message); }
                    });
                }
                // --page <home|look|lyrics|about>: open the panel on a given page. Same idea as
                // --settings, but for screenshots and for jumping straight at the page you mean.
                string pageArg = ArgValue(args, "--page");
                if (pageArg != null)
                {
                    // QA aid: open one motion channel without mutating config.ini. The
                    // normal click path sets the same in-memory flag before rebuilding.
                    string openArg = ArgValue(args, "--studio-open");
                    int openIdx;
                    if (pageArg == "motion" && openArg != null && int.TryParse(openArg, out openIdx)
                        && openIdx >= 0 && openIdx < cfg.Reactors.Count)
                    {
                        for (int i = 0; i < cfg.Reactors.Count; i++) cfg.Reactors[i].Open = (i == openIdx);
                    }
                    app.Dispatcher.BeginInvoke((Action)delegate
                    {
                        try
                        {
                            var main = MainWindow.Open(cfg, win);
                            string sub = ArgValue(args, "--sub") ?? "";
                            string colorArg = ArgValue(args, "--studio-color");
                            if (colorArg != null)
                                main.ShowColorStudy("频谱颜色 · 取色", colorArg, HasArg(args, "--studio-alpha"));
                            else if (sub.Length > 0) main.ShowStudioState(pageArg, sub);
                            else main.ShowPage(pageArg);
                            string themeArg = ArgValue(args, "--studio-theme");
                            if (themeArg != null) main.StudioThemePreset(themeArg);
                            string dialogArg = ArgValue(args, "--studio-dialog");
                            if (dialogArg == "songoff")
                            {
                                SongOffsetWindow.Show(cfg, delegate { });
                            }
                            else if (dialogArg == "targets" && cfg.Reactors.Count > 0)
                            {
                                ReactorTargetsWindow.Open(main, cfg, cfg.Reactors[0], delegate { });
                            }
                            else if (dialogArg == "fonts")
                            {
                                FontLibraryWindow.Open("", delegate(string fam) { });
                            }
                            else if (dialogArg == "candidate")
                            {
                                var candidates = new System.Collections.Generic.List<LyricChoice>();
                                candidates.Add(new LyricChoice { Title = "Ticking Away", Artist = "VALORANT Music, Grabbitz & bbno$", Dur = 205, Source = "qq", Score = 0.94 });
                                candidates.Add(new LyricChoice { Title = "Ticking Away", Artist = "Grabbitz", Dur = 198, Source = "netease", Score = 0.78 });
                                candidates.Add(new LyricChoice { Title = "Ticking Away (Cover)", Artist = "Unknown", Dur = 0, Source = "lrclib", Score = 0.52 });
                                var cw = new CandidateWindow("选择歌词", "Ticking Away  ·  3 candidates from local / online");
                                cw.SetCandidates(candidates);
                                cw.Show();
                            }
                            LyricsService.Log("page -> " + pageArg);
                        }
                        catch (Exception ex) { LyricsService.Log("page startup failed: " + ex.Message); }
                    });
                    // Screenshot/QA aid: settle the newly built visual tree, then scroll the
                    // studio content to a chosen offset. Only active when explicitly passed.
                    string scrollArg = ArgValue(args, "--studio-scroll");
                    double scrollTo;
                    if (scrollArg != null && double.TryParse(scrollArg, System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out scrollTo))
                    {
                        var settle = new System.Windows.Threading.DispatcherTimer();
                        settle.Interval = TimeSpan.FromMilliseconds(420);
                        settle.Tick += delegate
                        {
                            settle.Stop();
                            try { MainWindow.Open(cfg, win).ScrollStudio(scrollTo); } catch { }
                        };
                        settle.Start();
                    }
                }
                // --cover "title|artist|album": exercise the online cover fallback and log the result.
                string coverArg = ArgValue(args, "--cover");
                if (coverArg != null)
                {
                    var coverWorker = new System.Threading.Thread(delegate()
                    {
                        string[] parts = coverArg.Split('|');
                        string ct = parts[0];
                        string ca = parts.Length > 1 ? parts[1] : "";
                        string cal = parts.Length > 2 ? parts[2] : "";
                        byte[] cb = CoverArt.Fetch(ct, ca, cal);
                        LyricsService.Log("cover test t=" + ct + " a=" + ca + " al=" + cal + " -> " + (cb == null ? "none" : cb.Length + " bytes decode=" + (CoverArt.Decodes(cb) ? "ok" : "FAIL")));
                    });
                    coverWorker.IsBackground = true;
                    coverWorker.Start();
                }

                // --wheel <n>: run the wheel dispatch n notches without synthesising input.
                string wheelArg = ArgValue(args, "--wheel");
                int wheelNotches;
                if (wheelArg != null && int.TryParse(wheelArg, out wheelNotches))
                {
                    app.Dispatcher.BeginInvoke((Action)delegate
                    {
                        try { win.ApplyWheel(wheelNotches); }
                        catch (Exception ex) { LyricsService.Log("wheel startup failed: " + ex.Message); }
                    });
                }
                // --pick: jump straight to the manual lyric picker (debugging aid, and handy
                // when the card is not on screen because nothing is playing right now).
                if (HasArg(args, "--pick"))
                {
                    app.Dispatcher.BeginInvoke((Action)delegate
                    {
                        try { win.OpenCandidates(); LyricsService.Log("picker -> startup"); }
                        catch (Exception ex) { LyricsService.Log("picker startup failed: " + ex.Message); }
                    });
                }
                // Silent update probe: one request, no window, no poller. Skipped versions stay
                // quiet. Kept off the UI thread because it is a network round-trip. A failed first
                // try is retried once 30 s later: at logon the network stack may still be coming up.
                if (cfg.AutoCheckUpdate)
                {
                    var upd = new System.Threading.Thread(delegate()
                    {
                        try
                        {
                            UpdateInfo info = Updater.CheckStartup(30000, delegate(string msg) { LyricsService.Log(msg); });
                            if (info != null && info.Version.ToString() != cfg.SkippedVersion)
                            {
                                Updater.Pending = info;
                                LyricsService.Log("update available " + info.Version + " (" + info.AssetName + ")");
                            }
                        }
                        catch (Exception ex) { LyricsService.Log("update check failed: " + ex.Message); }
                    });
                    upd.IsBackground = true;
                    upd.Start();
                }
                var tray = new Tray(win);
                win.TrayRef = tray;

                // Dev switch: pop the tray menu at the cursor so its styling can be screenshotted
                // without hunting for the notification-area icon.
                if (HasArg(args, "--traymenu"))
                {
                    win.Dispatcher.BeginInvoke(new Action(delegate
                    {
                        try { tray.ShowMenu(); } catch (Exception ex) { LyricsService.Log("traymenu: " + ex.Message); }
                    }));
                }

                app.Exit += delegate
                {
                    tray.Dispose();
                    smtc.Stop();
                };

                // Scheduled lyric-cache cleanup. One attempt at startup (so a long-running machine
                // that was rebooted still gets it) and an hourly re-check for machines left on for
                // days. Both are no-ops unless the user turned the option on.
                try { LyricsService.AutoCleanIfDue(cfg); } catch (Exception ex) { LyricsService.Log("cache autoclean failed: " + ex.Message); }
                // Size cap: independent of the schedule, so a cache that balloons in a week is
                // trimmed on the next start even when the user never set an interval.
                try { LyricsService.EnforceCacheCap(cfg); } catch (Exception ex) { LyricsService.Log("cache cap failed: " + ex.Message); }
                var cleanTimer = new System.Windows.Threading.DispatcherTimer();
                cleanTimer.Interval = TimeSpan.FromHours(1);
                cleanTimer.Tick += delegate
                {
                    try { LyricsService.AutoCleanIfDue(cfg); } catch { }
                    try { LyricsService.EnforceCacheCap(cfg); } catch { }
                };
                cleanTimer.Start();

                app.Run();
                GC.KeepAlive(mutex);
            }
        }
    }
}
