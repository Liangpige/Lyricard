using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;

namespace Amc
{
    /// <summary>
    /// Looks for BetterNCM (the injector that most NetEase SMTC fixes ship as) next to each running
    /// cloudmusic.exe, and reports whether a plugin that repairs the timeline is among them.
    /// Read-only: we never load, install or patch anything here.
    /// </summary>
    static class NcmPlugins
    {
        public class Report
        {
            public bool Found;
            public int Count;
            public bool InfLink;
            public string Dir = "";
        }

        static Report _last;
        static DateTime _stamp;

        public static Report Scan()
        {
            if (_last != null && (DateTime.Now - _stamp).TotalSeconds < 10) return _last;

            var r = new Report();
            string[] roots = NetEaseRoots();
            for (int i = 0; i < roots.Length; i++)
            {
                string plugins = Path.Combine(roots[i], "plugins");
                if (!Directory.Exists(plugins)) continue;
                string[] files;
                try { files = Directory.GetFiles(plugins, "*.plugin"); }
                catch { continue; }
                r.Found = true;
                r.Dir = plugins;
                r.Count += files.Length;
                for (int k = 0; k < files.Length; k++)
                {
                    string name = Path.GetFileNameWithoutExtension(files[k]);
                    if (name != null && name.IndexOf("inflink", StringComparison.OrdinalIgnoreCase) >= 0) r.InfLink = true;
                }
            }
            _last = r;
            _stamp = DateTime.Now;
            return r;
        }

        public static string Describe()
        {
            Report r = Scan();
            if (!r.Found) return Strings.T("plugin.none");
            string extra = r.InfLink ? Strings.T("plugin.inflink") : Strings.T("plugin.plain");
            return Strings.F("plugin.found",
                r.Count.ToString(CultureInfo.InvariantCulture), extra);
        }

        // BetterNCM lives inside the client's own folder, so we derive the roots from the running
        // process instead of hardcoding a path. MainModule can fail for another user's process;
        // the try/catch keeps that from turning into a crash.
        static string[] NetEaseRoots()
        {
            var list = new List<string>();
            try
            {
                Process[] ps = Process.GetProcessesByName("cloudmusic");
                for (int i = 0; i < ps.Length; i++)
                {
                    try
                    {
                        string exe = ps[i].MainModule.FileName;
                        string dir = Path.GetDirectoryName(exe);
                        if (string.IsNullOrEmpty(dir)) continue;
                        Add(list, Path.Combine(dir, "betterncm"));
                        Add(list, Path.Combine(dir, "BetterNCM"));
                        Add(list, dir);
                    }
                    catch { }
                }
            }
            catch { }
            return list.ToArray();
        }

        static void Add(List<string> list, string dir)
        {
            if (string.IsNullOrEmpty(dir)) return;
            for (int i = 0; i < list.Count; i++)
                if (string.Equals(list[i], dir, StringComparison.OrdinalIgnoreCase)) return;
            list.Add(dir);
        }
    }
}
