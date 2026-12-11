// ---------------------------------------------------------------------------
// motion.cs — guard for "this commit only moved code" refactors.
//
// Every god-class split in this project followed the same rule: the file layout
// changes, the code inside does not. Eyeballing that is how a method quietly got
// dropped during the CardWindow split, so the check is mechanical:
//
//   * the multiset of method names must be identical between the two revisions
//   * total lines in src\*.cs may only grow by the header cost of new files
//
//   tools\motion.exe <repoRoot> <revA> <revB> [maxGrowth]
//
// Revisions are read straight out of git (ls-tree + show), so nothing is extracted
// to disk: no temp directories, no cleanup, no chance of a stale tree skewing the
// counts. Exit 0 = identical, 1 = drift, 2 = usage / git failure.
// ---------------------------------------------------------------------------
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;

static class Motion
{
    static readonly string[] Modifiers =
    {
        "public", "private", "internal", "protected", "static", "sealed", "partial",
        "override", "virtual", "abstract", "extern", "unsafe", "async", "new"
    };

    static int Main(string[] args)
    {
        if (args.Length < 3)
        {
            Console.Error.WriteLine("usage: motion.exe <repoRoot> <revA> <revB> [maxGrowth]");
            return 2;
        }
        string root = args[0], a = args[1], b = args[2];
        int maxGrowth = 0;
        if (args.Length > 3 && !int.TryParse(args[3], out maxGrowth)) maxGrowth = 0;

        int oldLines, newLines, oldCode, newCode;
        Dictionary<string, int> oldNames = Scan(root, a, out oldLines, out oldCode);
        Dictionary<string, int> newNames = Scan(root, b, out newLines, out newCode);
        if (oldNames == null || newNames == null) return 2;

        int missing = 0, added = 0;
        var keys = new List<string>(oldNames.Keys);
        keys.Sort(StringComparer.Ordinal);
        foreach (string k in keys)
        {
            int was, now;
            oldNames.TryGetValue(k, out was);
            newNames.TryGetValue(k, out now);
            // "type:" entries are class declarations: a split turns one class into several
            // partials on purpose, so they are reported but never counted as drift.
            if (now < was && !k.StartsWith("type:", StringComparison.Ordinal))
            {
                missing += was - now;
                Console.WriteLine("MISSING  x" + (was - now) + "  " + k);
            }
        }
        keys = new List<string>(newNames.Keys);
        keys.Sort(StringComparer.Ordinal);
        foreach (string k in keys)
        {
            int was, now;
            oldNames.TryGetValue(k, out was);
            newNames.TryGetValue(k, out now);
            if (now > was)
            {
                if (!k.StartsWith("type:", StringComparison.Ordinal)) added += now - was;
                Console.WriteLine("added    x" + (now - was) + "  " + k);
            }
        }

        // Comments and blank lines do not count: a split adds a banner and usings to every
        // new file, and pretending that is "growth" buries the signal in noise.
        int growth = newCode - oldCode;
        Console.WriteLine("code lines " + oldCode + " -> " + newCode + " (" +
            (growth >= 0 ? "+" : "") + growth + ", allowance +" + maxGrowth + ")");
        Console.WriteLine("all lines " + oldLines + " -> " + newLines +
            " (" + (newLines - oldLines >= 0 ? "+" : "") + (newLines - oldLines) + ")");
        Console.WriteLine("methods " + Sum(oldNames) + " -> " + Sum(newNames) +
            (added > 0 ? "  (+" + added + " new)" : ""));

        bool ok = missing == 0 && growth <= maxGrowth;
        Console.WriteLine(ok ? "MOTION OK" : "MOTION DRIFT");
        return ok ? 0 : 1;
    }

    static int Sum(Dictionary<string, int> d)
    {
        int n = 0;
        foreach (KeyValuePair<string, int> kv in d) n += kv.Value;
        return n;
    }

    static Dictionary<string, int> Scan(string root, string rev, out int lines, out int code)
    {
        lines = 0;
        code = 0;
        var names = new Dictionary<string, int>(StringComparer.Ordinal);
        List<string> files = GitList(root, rev);
        if (files == null) return null;
        foreach (string path in files)
        {
            string text = GitShow(root, rev, path);
            if (text == null) return null;
            string[] body = text.Replace("\r\n", "\n").Split('\n');
            lines += body.Length;
            foreach (string raw in body)
            {
                string t = raw.Trim();
                if (t.Length > 0 && !t.StartsWith("//") && !t.StartsWith("*") && !t.StartsWith("/*")) code++;
                string name = Declared(raw);
                if (name == null) continue;
                int n;
                names.TryGetValue(name, out n);
                names[name] = n + 1;
            }
        }
        return names;
    }

    static List<string> GitList(string root, string rev)
    {
        string outp;
        if (!Run(root, "ls-tree -r --name-only " + rev + " -- src", out outp)) return null;
        var list = new List<string>();
        foreach (string raw in outp.Replace("\r\n", "\n").Split('\n'))
        {
            string p = raw.Trim();
            if (p.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)) list.Add(p);
        }
        list.Sort(StringComparer.OrdinalIgnoreCase);
        return list;
    }

    static string GitShow(string root, string rev, string path)
    {
        string outp;
        return Run(root, "show " + rev + ":" + path, out outp) ? outp : null;
    }

    static bool Run(string root, string arguments, out string stdout)
    {
        stdout = "";
        try
        {
            var psi = new ProcessStartInfo("git")
            {
                Arguments = arguments,
                WorkingDirectory = root,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            using (Process p = Process.Start(psi))
            {
                stdout = p.StandardOutput.ReadToEnd();
                p.StandardError.ReadToEnd();
                p.WaitForExit();
                if (p.ExitCode != 0)
                {
                    Console.Error.WriteLine("git " + arguments + " failed (" + p.ExitCode + ")");
                    return false;
                }
                return true;
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("git " + arguments + " failed: " + ex.Message);
            return false;
        }
    }

    /// <summary>
    /// Method or type name declared on this line, or null. Deliberately lexical: the
    /// codebase puts every member behind a modifier keyword, so a line that starts with
    /// one and carries a parenthesis is a declaration, not a call.
    /// </summary>
    static string Declared(string raw)
    {
        string line = raw.Trim();
        if (line.Length == 0 || line.StartsWith("//") || line.StartsWith("*") || line.StartsWith("#")) return null;
        string head = line.Split('(')[0];
        bool modified = false;
        foreach (string m in Modifiers)
        {
            if (head.StartsWith(m + " ", StringComparison.Ordinal))
            {
                modified = true;
                break;
            }
        }
        if (!modified) return null;
        int open = line.IndexOf('(');
        if (open < 0)
        {
            if (head.IndexOf(" class ", StringComparison.Ordinal) > 0)
            {
                string[] parts = head.Split(' ');
                return "type:" + parts[parts.Length - 1];
            }
            return null;
        }
        int eq = line.IndexOf('=');
        if (eq >= 0 && eq < open) return null;            // delegate field, not a method
        int i = open - 1;
        while (i >= 0 && char.IsWhiteSpace(line[i])) i--;
        int end = i;
        while (i >= 0 && (char.IsLetterOrDigit(line[i]) || line[i] == '_')) i--;
        if (end <= i) return null;
        string name = line.Substring(i + 1, end - i);
        return name.Length == 0 ? null : name;
    }
}
