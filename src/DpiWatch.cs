using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace Amc
{
    // DPI drift watchdog.
    //
    // Why this exists (2026-12-12): Windows lets you change the display scale while a program is
    // running. Per-monitor-aware windowing is supposed to deliver WM_DPICHANGED to every top-level
    // window, and WPF is supposed to follow it. In practice the card - a layered window that spends
    // most of its life hidden - was seen rendering at 100% after the user switched 100% -> 125%:
    // the app kept a stale TransformToDevice of 1.00 while the desktop was at 1.25, so the whole UI
    // looked 20% too small. Launching again did not help, because the second launch only pings the
    // already-running instance (single-instance mutex) - the stale window stayed.
    //
    // The watchdog compares the window's real DPI (GetDpiForWindow) with the one WPF is rendering
    // with; if they disagree it restarts the process once. A restart is the only reliable way to get
    // a fresh HwndTarget after Windows already told (or failed to tell) the window about the change.
    // It is armed once per process and the child process sets AMC_DPI_RESTARTED, so a stubborn
    // mismatch cannot turn into a restart loop - it just logs and stays put.
    public static class DpiWatch
    {
        [DllImport("user32.dll")]
        static extern uint GetDpiForWindow(IntPtr hwnd);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr GetModuleHandle(string name);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        static extern uint GetModuleFileName(IntPtr mod, System.Text.StringBuilder buf, int size);

        static bool _armed = true;
        static long _lastTryTicks;

        public const int WM_DPICHANGED = 0x02E0;
        public const int WM_DISPLAYCHANGE = 0x007E;

        /// <summary>Real scale reported by the OS for this window (1.0 = 96 DPI).</summary>
        public static double RealScale(IntPtr hwnd)
        {
            // Debug switch: pretend the monitor runs at another scale, so the watchdog itself can
            // be exercised without touching the display settings (AMC_DPI_FAKE=1.0 / 1.25 …).
            string fake = Environment.GetEnvironmentVariable("AMC_DPI_FAKE");
            if (!string.IsNullOrEmpty(fake))
            {
                double f;
                if (double.TryParse(fake, System.Globalization.NumberStyles.Float,
                                    System.Globalization.CultureInfo.InvariantCulture, out f) && f > 0.5)
                    return f;
            }
            try
            {
                if (hwnd != IntPtr.Zero)
                {
                    uint dpi = GetDpiForWindow(hwnd);
                    if (dpi > 0) return dpi / 96.0;
                }
            }
            catch { }
            return 1.0;
        }

        /// <summary>Scale WPF is currently rendering this visual with (1.0 = 96 DPI).</summary>
        public static double WpfScale(Visual v)
        {
            try
            {
                PresentationSource src = v == null ? null : PresentationSource.FromVisual(v);
                if (src != null && src.CompositionTarget != null) return src.CompositionTarget.TransformToDevice.M11;
            }
            catch { }
            return 1.0;
        }

        public static bool Drifted(Visual v, IntPtr hwnd)
        {
            double real = RealScale(hwnd);
            double wpf = WpfScale(v);
            return Math.Abs(real - wpf) > 0.02;
        }

        /// <summary>
        /// Called from the WM_DPICHANGED / WM_DISPLAYCHANGE hooks and from the display-settings watcher.
        /// WPF normally has already re-scaled by the time we run; this only acts when it did not.
        /// </summary>
        public static void Check(Visual v, IntPtr hwnd, string why)
        {
            if (v == null) return;
            double real = RealScale(hwnd);
            double wpf = WpfScale(v);
            if (Math.Abs(real - wpf) <= 0.02)
            {
                LyricsService.Log("dpi ok " + why + " real=" + Fmt(real) + " wpf=" + Fmt(wpf));
                return;
            }

            LyricsService.Log("dpi drift " + why + " real=" + Fmt(real) + " wpf=" + Fmt(wpf)
                              + " armed=" + _armed);
            if (!_armed) return;
            if (Environment.GetEnvironmentVariable("AMC_DPI_RESTARTED") == "1") return;

            long now = DateTime.UtcNow.Ticks;
            if (now - _lastTryTicks < TimeSpan.TicksPerMillisecond * 1500) return;
            _lastTryTicks = now;
            _armed = false;

            // Hop off the message pump: the window may be in the middle of handling WM_DPICHANGED.
            Application.Current.Dispatcher.BeginInvoke(new Action(delegate { SelfRestart(why); }), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        }

        /// <summary>Restart on demand (the second-launch path uses this so that double-clicking
        /// the shortcut after a scale change actually recovers instead of just raising a stale page).</summary>
        public static void RestartNow(string why)
        {
            if (Environment.GetEnvironmentVariable("AMC_DPI_RESTARTED") == "1") return;
            LyricsService.Log("dpi restart request " + why);
            SelfRestart(why);
        }

        static void SelfRestart(string why)
        {
            try
            {
                string exe = SelfPath();
                if (string.IsNullOrEmpty(exe)) { LyricsService.Log("dpi restart skipped: no exe path"); return; }
                LyricsService.Log("dpi restart exe=" + exe + " why=" + why);
                var psi = new ProcessStartInfo(exe, ResumeArgs());
                psi.EnvironmentVariables["AMC_DPI_RESTARTED"] = "1";
                psi.UseShellExecute = false;
                Process.Start(psi);
            }
            catch (Exception ex)
            {
                LyricsService.Log("dpi restart failed: " + ex.GetType().Name);
                _armed = true;
                return;
            }
                Environment.Exit(0);
        }

        /// <summary>
        /// The child gets the same switches the parent was started with (so a --background start
        /// resumes headless) plus --resume-after-dpi, which makes it wait for our mutex to die
        /// before it claims the single-instance slot.
        /// </summary>
        static string ResumeArgs()
        {
            try
            {
                string[] own = Environment.GetCommandLineArgs();
                var sb = new System.Text.StringBuilder();
                for (int i = 1; i < own.Length; i++)
                {
                    if (string.IsNullOrEmpty(own[i])) continue;
                    if (string.Equals(own[i], "--resume-after-dpi", StringComparison.OrdinalIgnoreCase)) continue;
                    sb.Append('"').Append(own[i].Replace("\"", "\\\"")).Append('"').Append(' ');
                }
                sb.Append("--resume-after-dpi");
                return sb.ToString();
            }
            catch { return "--resume-after-dpi"; }
        }

        static string SelfPath()
        {
            try
            {
                var p = Process.GetCurrentProcess().MainModule;
                if (p != null && !string.IsNullOrEmpty(p.FileName)) return p.FileName;
            }
            catch { }
            try
            {
                var sb = new System.Text.StringBuilder(1024);
                if (GetModuleFileName(IntPtr.Zero, sb, sb.Capacity) > 0) return sb.ToString();
            }
            catch { }
            return null;
        }

        static string Fmt(double v) { return v.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture); }

        /// <summary>Hook a window's HWND; call Detach when the window goes away.</summary>
        public static HwndSourceHook Attach(Window w)
        {
            HwndSourceHook hook = delegate(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
            {
                if (msg == WM_DPICHANGED || msg == WM_DISPLAYCHANGE)
                {
                    // Let WPF finish its own handling first, then look at the result.
                    Application.Current.Dispatcher.BeginInvoke(new Action(delegate
                    {
                        Check(w, new WindowInteropHelper(w).Handle, msg == WM_DPICHANGED ? "wm_dpichanged" : "wm_displaychange");
                    }), System.Windows.Threading.DispatcherPriority.Background);
                }
                return IntPtr.Zero;
            };
            try
            {
                var src = (HwndSource)PresentationSource.FromVisual(w);
                if (src != null) src.AddHook(hook);
            }
            catch { }
            return hook;
        }
    }
}
