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
        public string AssetApiUrl = "";
        public string Sha256 = "";
        public long Size;
        public string Notes = "";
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

        /// <summary>
        /// Release endpoint. Tests point this at a file:// fixture: the updater is the only place
        /// that talks to GitHub, so this is the seam that makes "old build upgrades to the new
        /// release" testable without a network (2026-12-11).
        /// </summary>
        public static string ApiUrl = "https://api.github.com/repos/" + Repo + "/releases/latest";

        /// <summary>Scratch folder for the downloaded zip; tests redirect it, the app keeps the default.</summary>
        public static string WorkDir;

        static bool IsLocal(string url)
        {
            return url != null && url.StartsWith("file:", StringComparison.OrdinalIgnoreCase);
        }

        static string LocalPath(string url)
        {
            return new Uri(url).LocalPath;
        }

        /// <summary>Release found by the silent startup probe, picked up by the About page.</summary>
        public static UpdateInfo Pending;

        // 15 s was too tight: the logon probes and a slow GitHub CDN both hit it (2026-12-16).
        const int CheckTimeoutMs = 30000;
        const int DownloadTimeoutMs = 60000;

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

        static HttpWebRequest Request(string url)
        {
            return Request(url, "application/vnd.github+json", CheckTimeoutMs);
        }

        static HttpWebRequest Request(string url, string accept, int timeoutMs)
        {
            Net.EnsureTls();
            var r = (HttpWebRequest)WebRequest.Create(url);
            r.UserAgent = "Lyricard-Updater (+https://github.com/" + Repo + ")";
            r.Accept = accept;
            r.Timeout = timeoutMs;
            r.ReadWriteTimeout = timeoutMs;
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
            string url = string.IsNullOrEmpty(ApiUrl)
                ? "https://api.github.com/repos/" + Repo + "/releases/latest"
                : ApiUrl;
            string body;
            if (IsLocal(url))
            {
                body = File.ReadAllText(LocalPath(url), Encoding.UTF8);
            }
            else
            {
                using (var resp = (HttpWebResponse)Request(url).GetResponse())
                using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    body = sr.ReadToEnd();
            }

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
                    if (!name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) continue;
                    // Keep the first zip and ignore any extra asset. GitHub sorts assets by name,
                    // so the .zip is not guaranteed to be the first entry (2026-12-11).
                    if (info.Url.Length > 0) continue;
                    info.AssetName = name;
                    info.Url = a.Str("browser_download_url") ?? "";
                    // The release API's per-asset endpoint; downloading it with
                    // Accept: application/octet-stream avoids github.com entirely.
                    info.AssetApiUrl = a.Str("url") ?? "";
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
        /// Startup-only probe: one check, and one more after <paramref name="retryDelayMs"/> when the
        /// first attempt throws. A logon launch can run before the network stack is ready: the
        /// 2026-12-15 and 2026-12-16 boots both failed the check exactly 15 s after start and never
        /// tried again. Returns null when up to date or both attempts failed.
        /// </summary>
        public static UpdateInfo CheckStartup(int retryDelayMs, Action<string> log)
        {
            for (int attempt = 1; attempt <= 2; attempt++)
            {
                try
                {
                    return Check();
                }
                catch (Exception ex)
                {
                    if (log != null)
                    {
                        if (attempt == 1)
                            log("update check failed: " + ex.Message + " (retrying in " + (retryDelayMs / 1000) + "s)");
                        else
                            log("update check failed after retry: " + ex.Message);
                    }
                    if (attempt == 1) System.Threading.Thread.Sleep(retryDelayMs);
                }
            }
            return null;
        }

        /// <summary>
        /// Pick the endpoint for the zip. The GitHub release API exposes every asset as
        /// <c>assets[].url</c>; requesting it with Accept: application/octet-stream answers 302 to the
        /// CDN, so the download never touches github.com (which is DNS-poisoned on some networks,
        /// 2026-12-16). browser_download_url is only kept as a fallback for payloads without that
        /// field and for the local file:// fixtures the tests use.
        /// </summary>
        static string PickDownloadUrl(UpdateInfo info, out string accept)
        {
            if (!string.IsNullOrEmpty(info.AssetApiUrl))
            {
                accept = "application/octet-stream";
                return info.AssetApiUrl;
            }
            accept = "*/*";
            return info.Url;
        }

        /// <summary>
        /// Download the release zip and pull the exe out of it, verifying the published digest.
        /// Returns the path of the extracted exe, or throws.</summary>
        public static string DownloadExe(UpdateInfo info, Action<int, int> progress)
        {
            string dir = string.IsNullOrEmpty(WorkDir)
                ? Path.Combine(Path.GetTempPath(), "Lyricard-updater")
                : WorkDir;
            try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { }
            Directory.CreateDirectory(dir);
            string zip = Path.Combine(dir, info.AssetName);

            string accept;
            string url = PickDownloadUrl(info, out accept);
            if (IsLocal(url))
            {
                // file:// fixture for the upgrade regression test; same length/digest checks follow.
                File.Copy(LocalPath(url), zip, true);
                long got = new FileInfo(zip).Length;
                if (progress != null) progress((int)got, (int)got);
            }
            else
            {
                DownloadZip(url, accept, info, zip, progress);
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

            // Digest-only updates (2026-12-11, owner's call): the SHA-256 above comes from the
            // GitHub API and was just checked against the downloaded file, so a corrupted or
            // swapped zip is still refused. The offline RSA signature was removed; the trust
            // anchor is now the GitHub account + TLS, i.e. whoever can edit the release.
            try { LyricsService.Log("update: digest verified (signature check removed)"); } catch { }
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

        /// <summary>One download attempt; a fresh request lets a retry follow a new 302/signed URL.</summary>
        static void DownloadOnce(string url, string accept, UpdateInfo info, string zip, Action<int, int> progress)
        {
            using (var resp = (HttpWebResponse)Request(url, accept, DownloadTimeoutMs).GetResponse())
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
                    throw new Exception("download truncated (" + done + "/" + total + " bytes)");
            }
        }

        /// <summary>Download the zip with one retry; a partial file is removed between attempts.</summary>
        static void DownloadZip(string url, string accept, UpdateInfo info, string zip, Action<int, int> progress)
        {
            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    DownloadOnce(url, accept, info, zip, progress);
                    return;
                }
                catch (Exception ex)
                {
                    try { if (File.Exists(zip)) File.Delete(zip); } catch { }
                    if (attempt >= 1)
                    {
                        try { LyricsService.Log("update: download failed: " + ex.Message); } catch { }
                        throw;
                    }
                    try { LyricsService.Log("update: download failed: " + ex.Message + " (retrying once)"); } catch { }
                    System.Threading.Thread.Sleep(1000);
                    if (progress != null) progress(0, (int)info.Size);
                }
            }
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
