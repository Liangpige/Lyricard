using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Threading;

namespace Amc
{
    /// <summary>
    /// Optional progress reader for CEF/Electron players. With the player started as
    /// <c>player.exe --remote-debugging-port=9222</c> we can ask its page for the media element
    /// position, which is far more accurate than the timeline some clients publish over SMTC.
    /// Off by default: an open debug port is reachable by any program on this machine, so this is
    /// a deliberate opt-in, and any failure here falls back to the SMTC snapshot without a word.
    /// </summary>
    static class CdpBridge
    {
        public static bool Enabled;
        public static int Port = 9222;

        // Read the playing media element; if the page has none, scrape a mm:ss / hh:mm:ss clock
        // out of the time labels. The last branch returns a diagnostic object so a miss can be
        // explained in the log instead of failing silently.
        const string Js = @"
(function(){
 var ms=document.querySelectorAll('audio,video');
 var best=null,bi=-1;
 for(var i=0;i<ms.length;i++){var e=ms[i];var ct=isFinite(e.currentTime)?e.currentTime:0;var du=isFinite(e.duration)?e.duration:0;
  var sc=(e.paused?0:1000)+ct+(du>0?100:0);
  if(best===null||sc>bi){best=e;bi=sc;}}
 if(best!==null){var t=isFinite(best.currentTime)?best.currentTime:0;var d=isFinite(best.duration)?best.duration:0;
  return{t:t,d:d,p:best.paused,src:'media'};}
 var els=document.querySelectorAll('*');
 for(var i=0;i<els.length;i++){if(els[i].children.length)continue;var s=(els[i].textContent||'').trim();
  if(s.length>24)continue;var m=s.match(/(\d{1,3}):(\d{2})(?::(\d{2}))?/);
  if(m){var t=m[3]?(+m[1])*3600+(+m[2])*60+(+m[3]):(+m[1])*60+(+m[2]);return{t:t,d:0,p:false,src:'text'};}}
 return {t:-1,d:0,p:0,src:'none'};
})()";

        static ClientWebSocket _sock;
        static string _target;
        static int _id;
        static string _lastError = "";
        static DateTime _lastLog;
        static string _lastSrc = "";

        /// <summary>True when the last attempt connected and answered.</summary>
        public static bool Connected
        {
            get { return _sock != null && _sock.State == WebSocketState.Open; }
        }

        /// <summary>Human readable state for the settings page.</summary>
        public static string StatusText()
        {
            if (!Enabled) return "off";
            if (Connected) return "ws:" + (_target == null ? "?" : _target) + " src=" + (_lastSrc.Length == 0 ? "?" : _lastSrc);
            return _lastError.Length == 0 ? "idle" : "fail:" + _lastError;
        }

        static double _txtPrev = -1;
        static double _mediaPrev = -1;
        static DateTime _mediaAt;

        public static void Reset()
        {
            Close();
            _lastError = "";
            _lastSrc = "";
            _txtPrev = -1;
            _mediaPrev = -1;
            _mediaAt = DateTime.MinValue;
        }

        /// <summary>
        /// One sample attempt. Returns false when the port is closed, no tab answers, or the page
        /// has no usable clock; callers must keep their own value in that case.
        /// </summary>
        public static bool TrySample(out double pos, out double dur, out bool paused)
        {
            pos = 0; dur = 0; paused = false;
            if (!Enabled) return false;

            J v = Eval(Js);
            if (v == null || v.Kind != J.K.Obj) return false;
            double t = v.Num("t", -1);
            if (t < 0) return false;
            double d = v.Num("d", 0);
            paused = v.Num("p", 0) > 0.5;
            string src = v.Str("src");
            if (src != null) _lastSrc = src;

            if (src == "text")
            {
                // A number scraped off the page is only a clock if it moves. A paused player sits on
                // 00:00 forever, and trusting that pinned the card to zero and starved SMTC.
                double raw = t;
                bool moves = _txtPrev >= 0 && raw > _txtPrev + 0.15;
                _txtPrev = raw;
                if (!moves)
                {
                    _lastSrc = "text-wait";
                    if ((DateTime.Now - _lastLog).TotalSeconds > 5)
                    {
                        _lastLog = DateTime.Now;
                        LyricsService.Log("cdp text not moving t=" + raw.ToString("0.00", CultureInfo.InvariantCulture));
                    }
                    return false;
                }
            }
            // A player that claims to be playing but never moves is not a clock either: NetEase
            // serves an <audio> element whose currentTime is pinned to 0, and believing it drags the
            // card back to the start every second.
            if (!paused && _mediaPrev >= 0 && (DateTime.Now - _mediaAt).TotalSeconds >= 0.8
                && Math.Abs(t - _mediaPrev) < 0.05)
            {
                _lastSrc = src == null ? "frozen" : src + "-frozen";
                if ((DateTime.Now - _lastLog).TotalSeconds > 5)
                {
                    _lastLog = DateTime.Now;
                    LyricsService.Log("cdp frozen while playing t=" + t.ToString("0.00", CultureInfo.InvariantCulture) +
                                      " src=" + (src == null ? "?" : src));
                }
                return false;
            }
            _mediaPrev = t;
            _mediaAt = DateTime.Now;
            pos = t;
            dur = d;

            if ((DateTime.Now - _lastLog).TotalSeconds > 5)
            {
                _lastLog = DateTime.Now;
                LyricsService.Log("cdp sample t=" + t.ToString("0.00", CultureInfo.InvariantCulture) +
                                  " d=" + d.ToString("0.00", CultureInfo.InvariantCulture) +
                                  " p=" + (paused ? "1" : "0") +
                                  " src=" + (src == null ? "?" : src));
            }
            return true;
        }

        static J Eval(string expr)
        {
            if (!EnsureOpen()) return null;
            int id = ++_id;
            var cmd = new StringBuilder();
            cmd.Append("{\"id\":").Append(id.ToString(CultureInfo.InvariantCulture));
            cmd.Append(",\"method\":\"Runtime.evaluate\",\"params\":{\"expression\":");
            cmd.Append(Quote(expr));
            cmd.Append(",\"returnByValue\":true,\"awaitPromise\":false}}");

            try
            {
                byte[] bytes = Encoding.UTF8.GetBytes(cmd.ToString());
                Send(bytes);

                var buf = new byte[32768];
                DateTime deadline = DateTime.Now.AddMilliseconds(1400);
                while (DateTime.Now < deadline)
                {
                    var text = new StringBuilder();
                    WebSocketReceiveResult r;
                    do
                    {
                        r = Receive(buf);
                        if (r == null) return null;
                        text.Append(Encoding.UTF8.GetString(buf, 0, r.Count));
                        if (text.Length > 262144) return null;
                    }
                    while (!r.EndOfMessage);

                    Debug("recv:" + text.ToString());
                    J msg = J.Parse(text.ToString());
                    if (msg == null || msg.Num("id", -1) != id) continue;   // a browser event, skip
                    J result = msg["result"];
                    if (result == null) return null;
                    J ex = result["exceptionDetails"];
                    if (ex != null)
                    {
                        J inner = ex["exception"];
                        _lastError = "js:" + (inner != null ? inner.Str("description") : ex.Str("text"));
                        Debug(msg.ToString());
                        return null;
                    }
                    J res = result["result"];
                    if (res == null) return null;
                    J val = res["value"];
                    if (val == null) { _lastError = "no value"; Debug(msg.ToString()); }
                    return val;
                }
                _lastError = "timeout";
                Close();
            }
            catch (Exception ex)
            {
                _lastError = ex.GetType().Name;
                Debug("loop:" + ex.GetType().Name + " " + ex.Message);
                Close();
            }
            return null;
        }

        static void Send(byte[] bytes)
        {
            using (var cts = new CancellationTokenSource(1200))
            {
                var task = _sock.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, cts.Token);
                if (!task.Wait(1300)) throw new TimeoutException("cdp send");
            }
        }

        static WebSocketReceiveResult Receive(byte[] buf)
        {
            using (var cts = new CancellationTokenSource(1000))
            {
                var task = _sock.ReceiveAsync(new ArraySegment<byte>(buf), cts.Token);
                if (!task.Wait(1100)) return null;
                return task.Result;
            }
        }

        static bool EnsureOpen()
        {
            if (_sock != null && _sock.State == WebSocketState.Open) return true;
            Close();
            string url = FindTarget();
            if (url == null) return false;
            var ws = new ClientWebSocket();
            try
            {
                using (var cts = new CancellationTokenSource(1500))
                {
                    var task = ws.ConnectAsync(new Uri(url), cts.Token);
                    if (!task.Wait(1600)) throw new TimeoutException("cdp connect");
                }
                _sock = ws;
                _target = url.Substring(url.LastIndexOf('/') + 1);
                _lastError = "";
                LyricsService.Log("cdp connected " + _target);
                return ws.State == WebSocketState.Open;
            }
            catch (Exception ex)
            {
                _lastError = ex.GetType().Name;
                try { ws.Dispose(); } catch { }
                return false;
            }
        }

        static void Close()
        {
            if (_sock == null) return;
            try { _sock.Dispose(); } catch { }
            _sock = null;
        }

        // The list endpoint is plain HTTP: no websocket yet, so a closed port is a cheap failure.
        static string FindTarget()
        {
            try
            {
                var req = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:" + Port.ToString(CultureInfo.InvariantCulture) + "/json/list");
                req.Timeout = 1200;
                req.ReadWriteTimeout = 1200;
                req.UserAgent = "Lyricard";
                string body;
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var sr = new System.IO.StreamReader(resp.GetResponseStream(), Encoding.UTF8))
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

        static void Debug(string text)
        {
            if (Environment.GetEnvironmentVariable("AMC_CDP_DEBUG") != "1") return;
            if (text == null) return;
            if (text.Length > 600) text = text.Substring(0, 600);
            LyricsService.Log("cdp raw " + text.Replace("\r", " ").Replace("\n", " "));
        }

        static string Quote(string s)
        {
            var sb = new StringBuilder(s.Length + 8);
            sb.Append('"');
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '"' || c == '\\') sb.Append('\\').Append(c);
                else if (c == '\n') sb.Append("\\n");
                else if (c == '\r') sb.Append("\\r");
                else if (c == '\t') sb.Append("\\t");
                else sb.Append(c);
            }
            sb.Append('"');
            return sb.ToString();
        }
    }
}
