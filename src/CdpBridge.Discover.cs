// ---------------------------------------------------------------------------
// CdpBridge.Discover.cs  ·  http helpers plus the port and target bookkeeping.
// ---------------------------------------------------------------------------
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Threading;

namespace Amc
{
        static partial class CdpBridge
    {

        static string HttpGet(string url)
        {
            try
            {
                var req = (HttpWebRequest)WebRequest.Create(url);
                req.Timeout = 1200;
                req.ReadWriteTimeout = 1200;
                req.UserAgent = "Lyricard";
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    return sr.ReadToEnd();
            }
            catch { return null; }
        }

        static string OneLine(string s, int max)
        {
            if (s == null) return "";
            s = s.Replace("\r", " ").Replace("\n", " ").Replace("\t", " ");
            if (s.Length > max) s = s.Substring(0, max) + "…";
            return s;
        }

        static string N(int v) { return v.ToString(CultureInfo.InvariantCulture); }
        static string F(double v) { return v.ToString("0.###", CultureInfo.InvariantCulture); }

        static int DiscoverPort()
        {
            _strategy = "";
            if (Port > 0 && ProbePort(Port))
            {
                _strategy = "preferred";
                return Port;
            }
            int fromFile = PortFromDevToolsFile();
            if (fromFile > 0 && ProbePort(fromFile))
            {
                _strategy = "activeport";
                return fromFile;
            }
            if (ProbePort(9222))
            {
                _strategy = "9222";
                return 9222;
            }
            if (ProbePort(9223))
            {
                _strategy = "9223";
                return 9223;
            }
            // No blind port sweep: the configured port, DevToolsActivePort and 9222/9223 cover
            // every player we support, and probing all of 9000-9999 trips security software.
            return 0;
        }

        static int PortFromDevToolsFile()
        {
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            var roots = new List<string>();
            if (local != null)
            {
                roots.Add(Path.Combine(local, "NetEase"));
                roots.Add(Path.Combine(local, "CloudMusic"));
                roots.Add(Path.Combine(local, "lx-music-desktop"));
            }
            if (roaming != null)
            {
                roots.Add(Path.Combine(roaming, "NetEase"));
                roots.Add(Path.Combine(roaming, "lx-music-desktop"));
            }
            for (int i = 0; i < roots.Count; i++)
            {
                string f = FindFile(roots[i], "DevToolsActivePort", 4);
                if (f == null) continue;
                try
                {
                    string first = File.ReadAllLines(f)[0].Trim();
                    int p;
                    if (int.TryParse(first, out p) && p > 0 && p < 65536) return p;
                }
                catch { }
            }
            return 0;
        }

        static string FindFile(string root, string name, int depth)
        {
            if (depth < 0) return null;
            try
            {
                if (!Directory.Exists(root)) return null;
                string direct = Path.Combine(root, name);
                if (File.Exists(direct)) return direct;
                foreach (string d in Directory.GetDirectories(root))
                {
                    string hit = FindFile(d, name, depth - 1);
                    if (hit != null) return hit;
                }
            }
            catch { }
            return null;
        }

        static bool ProbePort(int port)
        {
            try
            {
                var req = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:" +
                    port.ToString(CultureInfo.InvariantCulture) + "/json/list");
                req.Timeout = 400;
                req.ReadWriteTimeout = 400;
                req.UserAgent = "Lyricard";
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                {
                    string body = sr.ReadToEnd();
                    J list = J.Parse(body);
                    if (list == null || list.Kind != J.K.Arr || list.Items == null) return false;
                    for (int i = 0; i < list.Items.Count; i++)
                    {
                        string t = list.Items[i].Str("type");
                        if (t == null || t == "page") return true;
                    }
                }
            }
            catch { }
            return false;
        }

        static string FindTarget(int port)
        {
            try
            {
                var req = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:" +
                    port.ToString(CultureInfo.InvariantCulture) + "/json/list");
                req.Timeout = 1200;
                req.ReadWriteTimeout = 1200;
                req.UserAgent = "Lyricard";
                string body;
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    body = sr.ReadToEnd();

                J list = J.Parse(body);
                if (list == null || list.Kind != J.K.Arr || list.Items == null) return null;
                // A player can expose several windows (LX Music shows a separate lyric page).
                // The one that carries the player is the app window, so index.html wins; only
                // then fall back to whatever page is first.
                string first = null;
                for (int pass = 0; pass < 2; pass++)
                {
                    for (int i = 0; i < list.Items.Count; i++)
                    {
                        J tab = list.Items[i];
                        string type = tab.Str("type");
                        if (type != null && type != "page") continue;
                        string wsUrl = tab.Str("webSocketDebuggerUrl");
                        if (string.IsNullOrEmpty(wsUrl)) continue;
                        string url = tab.Str("url");
                        bool app = url != null && url.IndexOf("index.html", StringComparison.OrdinalIgnoreCase) >= 0;
                        if (app || pass == 1) _pendingUrl = url;
                        if (pass == 0 && app) return wsUrl;
                        if (pass == 1 && first == null) first = wsUrl;
                    }
                }
                if (first != null) return first;
                _lastError = "no page";
            }
            catch (Exception ex)
            {
                _lastError = ex.GetType().Name;
            }
            return null;
        }

    }
}
