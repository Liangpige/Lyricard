using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32;

namespace Amc
{
    /// <summary>
    /// Starts a CEF player with its DevTools port open, then proves the port really answers
    /// before anyone flips a switch. It never kills a process: an instance that is already
    /// running is asked to close (WM_CLOSE), so the user sees the window go away and can say no.
    /// </summary>
    public static class PlayerLaunch
    {
        /// <summary>Players whose UI is a Chromium page, so a DevTools port can expose progress.</summary>
        public static bool IsCef(string key)
        {
            // Only NetEase answers a debugging port on this machine: Spotify still sits on its
            // login page, and Kugou / QQ Music never open the port we ask for.
            return key == "netease";
        }

        public static int PortFor(string key)
        {
            return 9222;
        }

        public static string NameFor(string key)
        {
            PlayerInfo p = Players.ByKey(key);
            return p == null ? key : p.Name;
        }

        static string[] ExeNames(string key)
        {
            PlayerInfo p = Players.ByKey(key);
            if (p == null || p.Exes == null) return new string[0];
            var list = new List<string>();
            for (int i = 0; i < p.Exes.Length; i++)
            {
                string n = p.Exes[i];
                if (n.Length > 4 && n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    n = n.Substring(0, n.Length - 4);
                list.Add(n);
            }
            return list.ToArray();
        }

        static List<Process> Processes(string key)
        {
            var found = new List<Process>();
            string[] names = ExeNames(key);
            for (int i = 0; i < names.Length; i++)
            {
                try
                {
                    Process[] ps = Process.GetProcessesByName(names[i]);
                    for (int j = 0; j < ps.Length; j++) found.Add(ps[j]);
                }
                catch { }
            }
            return found;
        }

        public static bool IsRunning(string key)
        {
            return Processes(key).Count > 0;
        }

        /// <summary>Where the player lives: a running instance first, then App Paths, then the usual folders.</summary>
        public static string ExePath(string key)
        {
            var procs = Processes(key);
            for (int i = 0; i < procs.Count; i++)
            {
                try
                {
                    string f = procs[i].MainModule.FileName;
                    if (!string.IsNullOrEmpty(f) && File.Exists(f)) return f;
                }
                catch { }
            }

            string[] names = ExeNames(key);
            for (int i = 0; i < names.Length; i++)
            {
                string hit = AppPath(names[i] + ".exe");
                if (hit != null) return hit;
            }

            // Remembered from the last time it ran: portable builds leave nothing else behind.
            string learned = Players.LearnedPath(key);
            if (!string.IsNullOrEmpty(learned) && File.Exists(learned)) return learned;

            string[] guesses = new string[]
            {
                @"%PROGRAMFILES(X86)%\Netease\CloudMusic\cloudmusic.exe",
                @"%PROGRAMFILES%\Netease\CloudMusic\cloudmusic.exe",
                @"%LOCALAPPDATA%\Netease\CloudMusic\cloudmusic.exe"
            };
            for (int i = 0; i < guesses.Length; i++)
            {
                string p = Environment.ExpandEnvironmentVariables(guesses[i]);
                if (File.Exists(p)) return p;
            }
            return null;
        }

        static string AppPath(string exeName)
        {
            string[,] roots = new string[,]
            {
                { "HKEY_CURRENT_USER", @"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\" + exeName },
                { "HKEY_LOCAL_MACHINE", @"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\" + exeName },
                { "HKEY_LOCAL_MACHINE", @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\App Paths\" + exeName }
            };
            for (int i = 0; i < roots.GetLength(0); i++)
            {
                try
                {
                    RegistryKey root = roots[i, 0] == "HKEY_CURRENT_USER" ? Registry.CurrentUser : Registry.LocalMachine;
                    using (RegistryKey k = root.OpenSubKey(roots[i, 1]))
                    {
                        if (k == null) continue;
                        object v = k.GetValue(null);
                        string path = v as string;
                        if (!string.IsNullOrEmpty(path))
                        {
                            path = path.Trim().Trim('"');
                            if (File.Exists(path)) return path;
                        }
                    }
                }
                catch { }
            }
            return null;
        }

        /// <summary>GET /json/version with a short timeout: the cheapest proof that the port is ours.</summary>
        public static bool PortAlive(int port)
        {
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:" + port + "/json/version");
                req.Timeout = 900;
                req.ReadWriteTimeout = 900;
                req.Proxy = null;
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (StreamReader r = new StreamReader(resp.GetResponseStream()))
                {
                    string body = r.ReadToEnd();
                    return body != null && body.IndexOf("Browser", StringComparison.Ordinal) >= 0;
                }
            }
            catch { return false; }
        }

        public static bool WaitReady(int port, int timeoutMs)
        {
            DateTime end = DateTime.Now.AddMilliseconds(timeoutMs);
            while (DateTime.Now < end)
            {
                if (PortAlive(port)) return true;
                Thread.Sleep(250);
            }
            return false;
        }

        public static bool Launch(string key, out string detail)
        {
            string exe = ExePath(key);
            if (exe == null)
            {
                detail = "exe not found";
                return false;
            }
            int port = PortFor(key);
            try
            {
                var psi = new ProcessStartInfo(exe, "--remote-debugging-port=" + port);
                psi.UseShellExecute = false;
                psi.WorkingDirectory = Path.GetDirectoryName(exe);
                Process.Start(psi);
                detail = Path.GetFileName(exe) + " --remote-debugging-port=" + port;
                return true;
            }
            catch (Exception ex)
            {
                detail = ex.GetType().Name + ": " + ex.Message;
                return false;
            }
        }

        /// <summary>The player's own window is not wanted after a debug launch: fold it away.</summary>
        [DllImport("user32.dll")]
        static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        static extern int GetWindowTextLength(IntPtr hWnd);

        [DllImport("user32.dll")]
        static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);

        delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("user32.dll")]
        static extern bool EnumWindows(EnumWindowsProc cb, IntPtr lParam);

        const int SW_MINIMIZE = 6;

        /// <summary>Minimise every visible top-level window the player owns (taskbar stays).</summary>
        public static int Minimize(string key)
        {
            var procs = Processes(key);
            if (procs.Count == 0) return 0;
            var ids = new Dictionary<uint, bool>();
            for (int i = 0; i < procs.Count; i++)
            {
                try { ids[(uint)procs[i].Id] = true; }
                catch { }
            }
            int folded = 0;
            try
            {
                EnumWindows(delegate(IntPtr h, IntPtr l)
                {
                    uint pid;
                    GetWindowThreadProcessId(h, out pid);
                    if (!ids.ContainsKey(pid)) return true;
                    if (!IsWindowVisible(h)) return true;
                    if (GetWindowTextLength(h) == 0) return true;
                    if (ShowWindow(h, SW_MINIMIZE)) folded++;
                    return true;
                }, IntPtr.Zero);
            }
            catch { }
            return folded;
        }

        /// <summary>Ask the running player to close. No Kill: if it refuses, we say so and stop.</summary>
        public static bool Close(string key, int waitMs, out string detail)
        {
            var procs = Processes(key);
            if (procs.Count == 0)
            {
                detail = "not running";
                return true;
            }
            bool asked = false;
            for (int i = 0; i < procs.Count; i++)
            {
                try { if (procs[i].CloseMainWindow()) asked = true; }
                catch { }
            }
            if (!asked)
            {
                detail = "no main window";
                return false;
            }
            DateTime end = DateTime.Now.AddMilliseconds(waitMs);
            while (DateTime.Now < end)
            {
                if (!IsRunning(key))
                {
                    detail = "closed";
                    return true;
                }
                Thread.Sleep(200);
            }
            detail = "still running after " + waitMs + " ms";
            return false;
        }

        /// <summary>
        /// Turn the reader on for this port and insist on two real readings before saying yes.
        /// A page that answers the port but never publishes a position must not leave a switch on.
        /// </summary>
        public static bool Verify(int port, out string detail)
        {
            CdpBridge.Port = port;
            CdpBridge.Enabled = true;
            CdpBridge.Reset();
            CdpBridge.Apply();

            double bestPos = 0;
            double dur = 0;
            int good = 0;
            for (int i = 0; i < 10; i++)
            {
                Thread.Sleep(500);
                double p, d;
                bool paused;
                if (!CdpBridge.TrySample(out p, out d, out paused)) continue;
                if (d > 0.5) dur = d;
                if (p > bestPos) bestPos = p;
                if (d > 0.5 && (p > 0.5 || !paused)) good++;
                if (good >= 2 && bestPos > 0.5) break;
            }
            detail = "pos=" + bestPos.ToString("0.0") + " dur=" + dur.ToString("0.0");
            if (good >= 2 && bestPos > 0.5) return true;

            CdpBridge.Enabled = false;
            CdpBridge.Apply();
            return false;
        }
    }
}
