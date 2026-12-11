// ---------------------------------------------------------------------------
// Lyrics.cs
//
/// Lyric fetching, parsing and matching: local .lrc first, then QQ / NetEase / lrclib
/// in parallel. Also holds the scoring rules that decide whether a candidate is good
/// enough to show (a wrong lyric is worse than no lyric).
// ---------------------------------------------------------------------------
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace Amc
{
    public partial class LyricsService
    {

        static string HostOf(string url)
        {
            try { return new Uri(url).Host.ToLowerInvariant(); }
            catch { return ""; }
        }

        static bool HostBackedOff(string url)
        {
            string host = HostOf(url);
            if (host.Length == 0) return false;
            lock (_hostLock)
            {
                DateTime until;
                return _hostRetry.TryGetValue(host, out until) && until > DateTime.UtcNow;
            }
        }

        /// <summary>Retryable answer: back the host off and mark the lookup transient so the
        /// negative cache is not written. 404/410 does not come through here.</summary>
        static void MarkHostStrike(string url, string why)
        {
            string host = HostOf(url);
            if (host.Length == 0) return;
            _netFail = true;
            int strikes = 0;
            int seconds = 5;
            lock (_hostLock)
            {
                _hostStrikes.TryGetValue(host, out strikes);
                strikes = Math.Min(strikes + 1, 5);
                _hostStrikes[host] = strikes;
                seconds = 5 << (strikes - 1);          // 5, 10, 20, 40, 80
                if (seconds > 120) seconds = 120;
                seconds += _hostJitter.Next(0, 2);     // spread retries of parallel sources
                _hostRetry[host] = DateTime.UtcNow.AddSeconds(seconds);
            }
            Log("  host backoff " + host + " " + why + " " + seconds + "s");
        }

        static void ClearHostStrike(string url)
        {
            string host = HostOf(url);
            if (host.Length == 0) return;
            lock (_hostLock)
            {
                if (!_hostRetry.ContainsKey(host) && !_hostStrikes.ContainsKey(host)) return;
                _hostRetry.Remove(host);
                _hostStrikes.Remove(host);
            }
        }

        /// <summary>
        /// One HTTP request, retried once on a transport error. A single blip used to poison the
        /// whole lookup: the card then cached "no lyrics" for six hours although the sources had
        /// the song. Decoding is left to the callers, which disagree about the encoding.
        /// </summary>
        static byte[] GetBytes(string url, string referer, int timeoutSeconds)
        {
            // Steam++ and similar game accelerators install themselves as the system proxy and
            // only tunnel their own domains. music.163.com then hangs until the timeout while a
            // direct connection answers in ~200 ms, so NetEase used to be dead for every song
            // whenever an accelerator was running. Give NetEase one direct attempt after the
            // proxied attempt fails; other sources keep the normal one-retry behaviour.
            bool direct = IsNeteaseHost(url);
            int retries = 0;
            if (HostBackedOff(url))
            {
                // The host told us "come back later" a moment ago; asking again would only add
                // another 429 and another stack of transient noise to the log.
                _netFail = true;
                return null;
            }
            for (;;)
            {
                try
                {
                    Net.EnsureTls();
                    var req = (HttpWebRequest)WebRequest.Create(url);
                    req.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0 Safari/537.36";
                    req.Headers.Add("Accept-Language", "zh-CN,zh;q=0.9,en;q=0.8");
                    if (!string.IsNullOrEmpty(referer)) req.Referer = referer;
                    req.Timeout = timeoutSeconds * 1000;
                    req.ReadWriteTimeout = timeoutSeconds * 1000;
                    if (direct) req.Proxy = null;
                    using (var resp = (HttpWebResponse)req.GetResponse())
                    using (var ms = new System.IO.MemoryStream())
                    {
                        using (var st = resp.GetResponseStream()) st.CopyTo(ms);
                        ClearHostStrike(url);
                        return ms.ToArray();
                    }
                }
                catch (Exception ex)
                {
                    var we = ex as WebException;
                    bool protocol = we != null && we.Status == WebExceptionStatus.ProtocolError;
                    // A 404/410 is an answer ("this source does not have it"), not a broken
                    // network, so it may be cached. Everything else that is still an HTTP status
                    // - 403 (referer/risk control), 429 (rate limit), 5xx - means "try later":
                    // mark the lookup transient and back the host off, or the negative cache
                    // turns a rate limit into six hours of "no lyrics".
                    if (protocol)
                    {
                        int code = 0;
                        try { code = (int)((HttpWebResponse)we.Response).StatusCode; } catch { }
                        if (code == 404 || code == 410)
                        {
                            Log("  http " + code + " (no result) " + HostOf(url));
                            return null;
                        }
                        MarkHostStrike(url, "http " + (code > 0 ? code.ToString() : "status"));
                        Log("  http " + (code > 0 ? code.ToString() : "status") + " (retry later) " + url);
                        return null;
                    }
                    if (IsNeteaseHost(url) && direct)
                    {
                        direct = false;
                        Log("  http netease proxy retry after " + ex.GetType().Name + " " + url);
                        System.Threading.Thread.Sleep(100);
                        continue;
                    }
                    if (retries == 0)
                    {
                        retries = 1;
                        Log("  http retry after " + ex.GetType().Name + " " + url);
                        System.Threading.Thread.Sleep(250);
                        continue;
                    }
                    MarkHostStrike(url, ex.GetType().Name);
                    Log("  http fail " + ex.GetType().Name + " " + url);
                    return null;
                }
            }
        }

        static bool IsNeteaseHost(string url)
        {
            try { return new Uri(url).Host.EndsWith("music.163.com", StringComparison.OrdinalIgnoreCase); }
            catch { return false; }
        }

        /// <summary>Kugou answers in GB18030, other sources in UTF-8: keep the reading that fits.</summary>
        static string GetFlexible(string url, string referer, int timeoutSeconds)
        {
            byte[] bytes = GetBytes(url, referer, timeoutSeconds);
            if (bytes == null || bytes.Length == 0) return null;
            string gb;
            try { gb = Encoding.GetEncoding(936).GetString(bytes); }
            catch { gb = null; }
            string utf = Encoding.UTF8.GetString(bytes);
            if (gb == null) return utf;
            return CountBroken(gb) <= CountBroken(utf) ? gb : utf;
        }

        /// <summary>Percent-encode as GB18030: Kugou decodes its query as GBK, not UTF-8.</summary>
        static string EscapeGbk(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            byte[] bytes = Encoding.GetEncoding(936).GetBytes(text);
            var sb = new StringBuilder();
            foreach (byte b in bytes)
            {
                if ((b >= '0' && b <= '9') || (b >= 'A' && b <= 'Z') || (b >= 'a' && b <= 'z')
                    || b == '-' || b == '_' || b == '.' || b == '~')
                    sb.Append((char)b);
                else
                    sb.Append('%').Append(b.ToString("X2", CultureInfo.InvariantCulture));
            }
            return sb.ToString();
        }

        static int CountBroken(string s)
        {
            if (string.IsNullOrEmpty(s)) return 0;
            int n = 0;
            foreach (char c in s) if (c == '\uFFFD') n++;
            return n;
        }

        /// <summary>Plain text fetch for the TTML source (same TLS/UA/timeout rules as the providers).</summary>
        internal static string FetchText(string url, int timeoutSeconds)
        {
            return Get(url, null, timeoutSeconds);
        }

        static string Get(string url, string referer, int timeoutSeconds)
        {
            byte[] bytes = GetBytes(url, referer, timeoutSeconds);
            if (bytes == null) return null;
            using (var sr = new StreamReader(new System.IO.MemoryStream(bytes), Encoding.UTF8, true))
                return sr.ReadToEnd();
        }

    }
}
