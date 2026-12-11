// ---------------------------------------------------------------------------
// Updater.cs
//
/// Self-update: one anonymous call to the GitHub releases API, a sha256-checked
/// download, then a helper pass (--apply-update) that renames the running exe out of the
/// way and drops the new one in. No third-party updater, no background poller.
// ---------------------------------------------------------------------------
using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Windows;

namespace Amc
{
    /// <summary>One release as GitHub describes it, reduced to what the updater needs.</summary>
    public class UpdateInfo
    {
        public Version Version;
        public string Tag = "";
        public string AssetName = "";
        public string Url = "";
        public string Sha256 = "";
        public long Size;
        public string Notes = "";
        /// <summary>sig.txt asset URL, when the release publishes a signature (S2).</summary>
        public string SigUrl = "";
    }

    /// <summary>
    /// Self-updater for the portable build: ask GitHub for the latest release, compare it with the
    /// running version, download the zip's exe, verify the digest and hand the swap to a second
    /// instance of this same exe.
    ///
    /// Deliberately dependency-free (the project compiles with the in-box csc, no NuGet), and
    /// deliberately quiet: it never polls. GitHub's anonymous API allows 60 requests per hour per
    /// IP, so one check at startup plus one per button press is the whole budget.
    /// </summary>
    public static class Updater
    {
        public const string Repo = "Liangpige/Lyricard";

        /// <summary>Release found by the silent startup probe, picked up by the About page.</summary>
        public static UpdateInfo Pending;

        /// <summary>The version this build reports, taken from the same string the UI shows.</summary>
        public static Version CurrentVersion
        {
            get { return ParseVersion(Strings.T("app.version")); }
        }

        public static Version ParseVersion(string s)
        {
            if (string.IsNullOrEmpty(s)) return new Version(0, 0, 0);
            var sb = new StringBuilder();
            foreach (char c in s)
            {
                if (char.IsDigit(c) || c == '.') sb.Append(c);
                else if (sb.Length > 0 && sb[sb.Length - 1] != '.') sb.Append('.');
            }
            int cut = sb.ToString().IndexOf("..", StringComparison.Ordinal);
            string t = (cut >= 0) ? sb.ToString().Substring(0, cut) : sb.ToString();
            t = t.Trim('.');
            if (t.Length == 0) return new Version(0, 0, 0);
            int dots = 0;
            foreach (char c in t) if (c == '.') dots++;
            while (dots < 2) { t += ".0"; dots++; }
            try { return new Version(t); }
            catch { return new Version(0, 0, 0); }
        }

        /// <summary>
        /// The version string inside the signed payload: always "v" + major.minor.build, so the
        /// signature does not depend on how the tag happens to be spelled. tools/sign-release.ps1
        /// builds exactly the same string.
        /// </summary>
        public static string SignedVersion(UpdateInfo info)
        {
            return "v" + info.Version.Major + "." + info.Version.Minor + "." + info.Version.Build;
        }

        /// <summary>GETs a small text asset (sig.txt). Caps the read so a wrong URL cannot dump a file.</summary>
        static string FetchText(string url)
        {
            using (var resp = (HttpWebResponse)Request(url).GetResponse())
            using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.ASCII))
            {
                char[] buf = new char[8192];
                int n = sr.ReadBlock(buf, 0, buf.Length);
                return new string(buf, 0, n);
            }
        }

        static HttpWebRequest Request(string url)
        {
            Net.EnsureTls();
            var r = (HttpWebRequest)WebRequest.Create(url);
            r.UserAgent = "Lyricard-Updater (+https://github.com/" + Repo + ")";
            r.Accept = "application/vnd.github+json";
            r.Timeout = 15000;
            r.ReadWriteTimeout = 15000;
            r.AllowAutoRedirect = true;
            // The updater must follow whatever proxy the user configured (a dead proxy is exactly
            // the situation we hit here), so do not bypass it.
            try { r.Proxy = WebRequest.DefaultWebProxy; } catch { }
            return r;
        }

        /// <summary>
        /// Blocking; call from a worker thread. Returns null when running the newest build, and
        /// throws on network/parse failures so the caller can show the real reason.
        /// </summary>
        public static UpdateInfo Check()
        {
            string url = "https://api.github.com/repos/" + Repo + "/releases/latest";
            string body;
            using (var resp = (HttpWebResponse)Request(url).GetResponse())
            using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                body = sr.ReadToEnd();

            J root = J.Parse(body);
            if (root == null) throw new Exception("empty release payload");

            string tag = root.Str("tag_name");
            // /releases/latest already excludes drafts and pre-releases; bail out defensively if a
            // draft ever leaks through.
            string draft = root.Str("draft");
            if (!string.IsNullOrEmpty(draft) && draft == "true") return null;

            var info = new UpdateInfo { Tag = tag ?? "" };
            info.Version = ParseVersion(tag);
            if (info.Version <= CurrentVersion) return null;

            var assets = root.Arr("assets");
            if (assets != null)
            {
                foreach (J a in assets)
                {
                    string name = a.Str("name") ?? "";
                    // The signature rides along as its own asset; pick it up in the same pass.
                    if (string.Equals(name, "sig.txt", StringComparison.OrdinalIgnoreCase))
                    {
                        info.SigUrl = a.Str("browser_download_url") ?? "";
                        continue;
                    }
                    if (!name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) continue;
                    // Do NOT break here: GitHub lists assets in upload order, and sig.txt is
                    // uploaded after the zip, so an early break would miss the signature and
                    // reject an otherwise signed release (2026-12-11, v0.5.11).
                    if (info.Url.Length > 0) continue;   // keep the first zip, ignore any extra
                    info.AssetName = name;
                    info.Url = a.Str("browser_download_url") ?? "";
                    info.Size = (long)a.Num("size", 0);
                    string digest = a.Str("digest") ?? "";
                    if (digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
                        info.Sha256 = digest.Substring(7).ToLowerInvariant();
                }
            }
            if (string.IsNullOrEmpty(info.Url)) throw new Exception("release has no zip asset");

            string notes = root.Str("body") ?? "";
            foreach (string line in notes.Split('\n'))
            {
                string t = line.Trim();
                if (t.Length == 0) continue;
                if (t.StartsWith("#", StringComparison.Ordinal)) continue;
                info.Notes = t;
                break;
            }
            return info;
        }

        /// <summary>
        /// Download the release zip and pull the exe out of it, verifying the published digest.
        /// Returns the path of the extracted exe, or throws.</summary>
        public static string DownloadExe(UpdateInfo info, Action<int, int> progress)
        {
            string dir = Path.Combine(Path.GetTempPath(), "Lyricard-updater");
            try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { }
            Directory.CreateDirectory(dir);
            string zip = Path.Combine(dir, info.AssetName);

            using (var resp = (HttpWebResponse)Request(info.Url).GetResponse())
            using (var input = resp.GetResponseStream())
            using (var file = File.Create(zip))
            {
                var buf = new byte[64 * 1024];
                long total = resp.ContentLength > 0 ? resp.ContentLength : info.Size;
                long done = 0;
                int n;
                while ((n = input.Read(buf, 0, buf.Length)) > 0)
                {
                    file.Write(buf, 0, n);
                    done += n;
                    if (progress != null) progress((int)done, (int)total);
                }
                // A half-closed connection used to leave a short zip behind and the failure only
                // surfaced later as "zip has no Lyricard.exe"; check the length while we can.
                if (total > 0 && done != total)
                {
                    try { File.Delete(zip); } catch { }
                    throw new Exception("download truncated (" + done + "/" + total + " bytes)");
                }
            }

            // The digest is what makes "download and run this exe" safe. GitHub publishes one for
            // every asset, so a release without it is not something we install automatically.
            if (string.IsNullOrEmpty(info.Sha256))
            {
                try { File.Delete(zip); } catch { }
                throw new Exception("release has no sha256 digest - download it from GitHub by hand");
            }

            {
                string got;
                using (var sha = SHA256.Create())
                using (var fs = File.OpenRead(zip))
                    got = BitConverter.ToString(sha.ComputeHash(fs)).Replace("-", "").ToLowerInvariant();
                if (got != info.Sha256)
                {
                    try { File.Delete(zip); } catch { }
                    throw new Exception("checksum mismatch");
                }
            }

            // The digest proves "this is the file GitHub serves"; it cannot prove the publisher
            // signed it (whoever can replace the release can replace both). The signature over
            // "version\nsha256" closes that gap. A build with a pinned key refuses unsigned
            // releases outright; a developer build (no key) keeps the old digest-only path.
            if (UpdateSig.HasKey)
            {
                if (string.IsNullOrEmpty(info.SigUrl))
                {
                    try { File.Delete(zip); } catch { }
                    throw new Exception("release is not signed (no sig.txt) - update from GitHub by hand");
                }
                string sig = null;
                try { sig = FetchText(info.SigUrl); }
                catch (Exception ex) { sig = null; Debug.WriteLine("update sig fetch: " + ex.Message); }
                if (!UpdateSig.Verify(SignedVersion(info), info.Sha256, sig))
                {
                    try { File.Delete(zip); } catch { }
                    throw new Exception("update signature is not valid");
                }
            }
            else
            {
                try { LyricsService.Log("update sig: no publisher key in this build, digest only"); } catch { }
            }
            // The zip holds one exe plus docs; only the exe is replaced, so data\ and the rest of
            // the folder stay untouched.
            string exe = Path.Combine(dir, "Lyricard.exe");
            using (var zipFile = System.IO.Compression.ZipFile.OpenRead(zip))
            {
                ZipArchiveEntry entry = null;
                foreach (ZipArchiveEntry e in zipFile.Entries)
                {
                    if (e.Name.Equals("Lyricard.exe", StringComparison.OrdinalIgnoreCase)) { entry = e; break; }
                }
                if (entry == null) throw new Exception("zip has no Lyricard.exe");
                using (Stream src = entry.Open())
                using (Stream dst = File.Create(exe))
                    src.CopyTo(dst);
            }
            try { File.Delete(zip); } catch { }
            return exe;
        }

        /// <summary>
        /// Start a second copy of this exe in --apply-update mode and quit. That instance waits for
        /// our process to exit, then renames/moves files (Windows cannot overwrite a running exe,
        /// but it can rename it) and relaunches the app.
        /// </summary>
        public static void ApplyAndRestart(string newExe)
        {
            string self = System.Reflection.Assembly.GetEntryAssembly().Location;
            int pid = Process.GetCurrentProcess().Id;
            string args = "--apply-update \"" + newExe + "\" " + pid.ToString(CultureInfo.InvariantCulture);
            var psi = new ProcessStartInfo(self, args);
            psi.UseShellExecute = false;
            psi.WorkingDirectory = Path.GetDirectoryName(self);
            Process.Start(psi);
            Application.Current.Shutdown();
        }

        /// <summary>
        /// Runs in the short-lived helper instance (see ApplyAndRestart). Never returns.
        /// </summary>
        public static int RunApply(string newExe, int pid)
        {
            string self = System.Reflection.Assembly.GetEntryAssembly().Location;
            string dir = Path.GetDirectoryName(self);
            for (int i = 0; i < 100; i++)
            {
                bool alive;
                try { alive = !Process.GetProcessById(pid).HasExited; }
                catch { alive = false; }
                if (!alive) break;
                System.Threading.Thread.Sleep(100);
            }
            System.Threading.Thread.Sleep(300);

            string old = self + ".old";
            string error;
            if (!SwapExe(self, newExe, out error))
            {
                try { File.WriteAllText(Path.Combine(dir, "update-failed.txt"), error ?? "unknown"); } catch { }
                return 1;
            }

            try
            {
                var psi = new ProcessStartInfo(self, "--background");
                psi.WorkingDirectory = dir;
                Process.Start(psi);
            }
            catch { }
            // The renamed file can stay locked for a moment after the new process starts, so give
            // it a few tries instead of leaving a 300 KB .old next to the exe on every update.
            for (int i = 0; i < 20; i++)
            {
                if (TryDelete(old)) break;
                System.Threading.Thread.Sleep(250);
            }
            TryDelete(newExe);
            return 0;
        }

        /// <summary>
        /// Put <paramref name="newExe"/> in place of <paramref name="self"/> and keep the previous
        /// build as self+".old". Returns false (with a reason) instead of leaving the folder
        /// without an exe.
        ///
        /// The old code did "Move(self, .old); Move(new, self)" in a retry loop, so when the second
        /// move failed the app was simply gone after 20 tries. Now the new build is staged next to
        /// the target first (File.Replace only works within one volume, and the download sits in
        /// %TEMP%), then swapped in with a single call; the move-move path is kept as a fallback
        /// and rolls back if it fails. Split out of RunApply so the failure paths are testable
        /// without relaunching anything.
        /// </summary>
        public static bool SwapExe(string self, string newExe, out string error)
        {
            error = null;
            string old = self + ".old";
            string stage = self + ".new";
            try
            {
                if (!File.Exists(self)) { error = "current exe is missing"; return false; }
                if (!File.Exists(newExe)) { error = "downloaded exe is missing"; return false; }

                TryDelete(stage);
                File.Copy(newExe, stage, true);
                long want = new FileInfo(stage).Length;
                if (want < 100000)
                {
                    TryDelete(stage);
                    error = "downloaded exe looks truncated (" + want + " bytes)";
                    return false;
                }

                bool swapped = false;
                try
                {
                    // One call: self -> old, stage -> self. The exe is never missing in between.
                    TryDelete(old);
                    File.Replace(stage, self, old, true);
                    swapped = true;
                }
                catch (Exception)
                {
                    // Filesystems without Replace, or a stale handle: rename aside, move in, and
                    // roll the rename back if the move fails.
                    if (!TryDelete(old) || !TryMove(self, old))
                    {
                        TryDelete(stage);
                        error = "cannot rename the current exe";
                        return false;
                    }
                    if (!TryMove(stage, self))
                    {
                        TryMove(old, self);
                        TryDelete(stage);
                        error = "cannot move the new exe into place";
                        return false;
                    }
                    swapped = true;
                }

                if (!swapped || !File.Exists(self) || new FileInfo(self).Length != want)
                {
                    TryDelete(self);
                    TryMove(old, self);
                    TryDelete(stage);
                    error = "the new exe did not land intact";
                    return false;
                }
                return true;
            }
            catch (Exception ex)
            {
                TryDelete(stage);
                error = ex.Message;
                return false;
            }
        }

        static bool TryDelete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); return !File.Exists(path); }
            catch { return false; }
        }

        static bool TryMove(string from, string to)
        {
            try
            {
                if (File.Exists(to)) File.Delete(to);
                File.Move(from, to);
                return true;
            }
            catch { return false; }
        }
    }
}
