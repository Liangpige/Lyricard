using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.WebSockets;
using System.Text;
using System.Threading;

namespace Amc
{
    /// <summary>
    /// Optional progress reader for CEF/Electron players. With the player started as
    /// <c>player.exe --remote-debugging-port=9222</c> we can ask its page where the playback
    /// head is, which is much more accurate than the timeline some clients publish over SMTC.
    ///
    /// The probe is layered, because no single element is universal: a real &lt;audio&gt;/&lt;video&gt;
    /// when the player has one, then the progress bar (a plain &lt;input type=range&gt; whose
    /// value/max are float seconds — this is what makes NetEase work at all), then the
    /// "01:47 / 03:00" text, then the play/pause button title for the state, and finally
    /// <c>navigator.mediaSession</c> for the names and the cover.
    ///
    /// Layered probe, port discovery and the cache design follow Lilt2's CDP reader
    /// (Lilt2 / 上若拾梦 "Finnley_evokia", <c>Lilt2-CDP读取器</c>); the code here is written for
    /// this project, C# 5 only. Off by default: an open debug port is reachable by every program
    /// on this machine, so this stays a deliberate opt-in and any failure falls back to SMTC
    /// without a word.
    /// </summary>
    static class CdpBridge
    {
        public static bool Enabled;
        public static int Port = 9222;

        const int PollMs = 400;
        const int FreshMs = 2500;

        // Four layers, cheapest and most accurate first. Returns a JSON string so a single
        // Runtime.evaluate answer carries everything (source tag included, for the log).
        const string Js = @"
(function(){
 var S=function(v){return v==null?'':String(v)};
 var T=function(e){return e?S(e.textContent).replace(/\s+/g,' ').trim():''};
 var out={ok:false,t:-1,d:0,p:0,title:'',artist:'',cover:'',src:'',err:''};
 try{
  var ms=document.querySelectorAll('audio,video');
  for(var i=0;i<ms.length;i++){var m=ms[i];var ct=isFinite(m.currentTime)?m.currentTime:0;var du=isFinite(m.duration)?m.duration:0;
   if(du>30&&!m.paused){out.t=ct;out.d=du;out.src='media';out.p=0;break;}}
  if(out.t<0){var rs=document.querySelectorAll('input[type=range]');
   for(var i=0;i<rs.length;i++){var r=rs[i];var mx=parseFloat(r.max);var v=parseFloat(r.value);
    if(!isFinite(mx)||!isFinite(v))continue;
    if(mx<30||mx>7200)continue;
    if(v<0||v>mx+1)continue;
    out.t=v;out.d=mx;out.src='range';break;}}
  if(out.t<0){var tw=document.querySelectorAll('[class*=""TimeWarpper""],[class*=""curtime""],footer');
   for(var i=0;i<tw.length;i++){var q=T(tw[i]).match(/(\d{1,3}):([0-5]?\d)\s*\/\s*(\d{1,3}):([0-5]?\d)/);
    if(q){out.t=(+q[1])*60+(+q[2]);out.d=(+q[3])*60+(+q[4]);out.src='text';break;}}}
  var btn=document.querySelector('[data-testid=""tid_playbar_play_btn""],[data-testid=""tid_xplaybutton_btn""]');
  var bt='';
  if(btn){bt=S(btn.getAttribute('title'));if(!bt){var ib=btn.querySelectorAll('[title]');if(ib.length)bt=S(ib[0].getAttribute('title'));}}
  if(!bt){var bs=document.querySelectorAll('footer button[title],button[title]');
   for(var i=0;i<bs.length;i++){var t=S(bs[i].getAttribute('title'));if(/^(播放|暂停|play|pause)/i.test(t)){bt=t;break;}}}
  if(/^(暂停|pause)/i.test(bt))out.p=0;else if(/^(播放|play)/i.test(bt))out.p=1;
  var mss=navigator.mediaSession&&navigator.mediaSession.metadata;
  if(mss){out.title=S(mss.title);out.artist=S(mss.artist);
   if(mss.artwork&&mss.artwork.length)out.cover=S(mss.artwork[0].src);
   if(out.p!==0&&out.p!==1&&navigator.mediaSession.playbackState==='paused')out.p=1;}
  if(!out.cover){var img=document.querySelector('img[src*=""music.126.net""]');
   if(img){var s=S(img.src);var k=s.indexOf('http');out.cover=k>0?s.substring(k):s;}}
  out.ok=(out.t>=0||out.title.length>0);
 }catch(e){out.err=String(e)}
 return JSON.stringify(out);
})()";

        static ClientWebSocket _sock;
        static string _target;
        static int _id;
        static string _lastError = "";
        static DateTime _lastLog;
        static string _lastSrc = "";
        static int _activePort;
        static string _strategy = "";
        static string _pendingUrl;
        static string _pageUrl = "";

        /// <summary>
        /// Which built-in player the debug port belongs to, guessed from the page URL. The reader
        /// is global but the session is not: NetEase's port must never move a Spotify/LX card.
        /// Empty means "unknown", and an unknown page is not trusted for any player.
        /// </summary>
        public static string PlayerKey
        {
            get
            {
                // _pageUrl is cleared by Reset(); a socket that was already open would then
                // never record it again, and the gate would silently stay shut. _pendingUrl is
                // the last target we looked at, so it is a safe second source.
                string src = _pageUrl;
                if (src == null || src.Length == 0) src = _pendingUrl;
                string u = src == null ? "" : src.ToLowerInvariant();
                if (u.Length == 0) return "";
                if (u.IndexOf("orpheus://", StringComparison.Ordinal) >= 0) return "netease";
                if (u.IndexOf("lx-music", StringComparison.Ordinal) >= 0) return "lxmusic";
                if (u.IndexOf("music.163.com", StringComparison.Ordinal) >= 0) return "netease";
                if (u.IndexOf("y.qq.com", StringComparison.Ordinal) >= 0) return "qqmusic";
                if (u.IndexOf("kugou", StringComparison.Ordinal) >= 0) return "kugou";
                return "";
            }
        }

        static Thread _thread;
        static volatile bool _run;

        // One snapshot, written by the poller and read by whoever asks: the network round trip
        // must never happen on the caller's thread.
        static readonly object _lock = new object();
        static bool _ok;
        static double _pos, _dur;
        static bool _paused;
        static DateTime _at = DateTime.MinValue;
        static long _seq;
        static double _prevT = -1;
        static DateTime _lastMove = DateTime.MinValue;
        static string _title = "";
        static string _artist = "";
        static string _cover = "";

        /// <summary>Monotonic counter bumped on every accepted sample.</summary>
        public static long SampleSeq
        {
            get { lock (_lock) return _seq; }
        }

        /// <summary>When the cached sample was taken (local time).</summary>
        public static DateTime SampleAt
        {
            get { lock (_lock) return _at; }
        }

        /// <summary>True when the last attempt connected and answered.</summary>
        public static bool Connected
        {
            get { return _sock != null && _sock.State == WebSocketState.Open; }
        }

        /// <summary>Human readable state for the settings page.</summary>
        public static string StatusText()
        {
            if (!Enabled) return "off";
            if (Connected)
            {
                return "ws:" + (_target == null ? "?" : _target) + " port=" +
                       _activePort.ToString(CultureInfo.InvariantCulture) + " src=" +
                       (_lastSrc.Length == 0 ? "?" : _lastSrc);
            }
            return _lastError.Length == 0 ? "idle" : "fail:" + _lastError;
        }

        /// <summary>Last names the page reported (may be empty; SMTC is the primary source).</summary>
        public static string PageTitle
        {
            get { lock (_lock) { return _title; } }
        }

        public static string PageArtist
        {
            get { lock (_lock) { return _artist; } }
        }

        public static string PageCover
        {
            get { lock (_lock) { return _cover; } }
        }

        /// <summary>Push the config into the reader: starts or stops the background poller.</summary>
        public static void Apply()
        {
            if (Enabled) Start();
            else Stop();
        }

        public static void Reset()
        {
            Stop();
            Close();
            lock (_lock)
            {
                _ok = false;
                _at = DateTime.MinValue;
                _prevT = -1;
                _lastMove = DateTime.MinValue;
                _title = "";
                _artist = "";
                _cover = "";
            }
            _lastError = "";
            _lastSrc = "";
            _activePort = 0;
            _strategy = "";
            _pageUrl = "";
            _pendingUrl = null;
        }

        static void Start()
        {
            if (_thread != null) return;
            _run = true;
            _thread = new Thread(Loop);
            _thread.IsBackground = true;
            _thread.Name = "cdp-poll";
            _thread.Start();
        }

        static void Stop()
        {
            _run = false;
            _thread = null;
            Close();
        }

        static void Loop()
        {
            while (_run)
            {
                try
                {
                    if (!Connected)
                    {
                        if (!EnsureOpen())
                        {
                            // No port, no page: back off hard, the player may simply not have
                            // been started with the flag.
                            Sleep(2000);
                            continue;
                        }
                        LyricsService.Log("cdp port=" + _activePort.ToString(CultureInfo.InvariantCulture) +
                                          " strategy=" + (_strategy.Length == 0 ? "?" : _strategy));
                    }
                    SampleOnce();
                }
                catch (Exception ex)
                {
                    _lastError = ex.GetType().Name;
                    Debug("loop:" + ex.GetType().Name + " " + ex.Message);
                    Close();
                    Sleep(1000);
                }
                Sleep(PollMs);
            }
        }

        static void Sleep(int ms)
        {
            for (int i = 0; i < ms / 50 && _run; i++) Thread.Sleep(50);
        }

        static void SampleOnce()
        {
            J v = Eval(Js);
            // The page returns a JSON string so one answer carries every field; unwrap it here.
            if (v != null && v.Kind == J.K.Str) v = J.Parse(v.S);
            if (v == null || v.Kind != J.K.Obj)
            {
                _fails++;
                if (_fails >= 5)
                {
                    // A closed tab or a reloaded page: drop the socket, the next loop rediscovers.
                    _fails = 0;
                    Close();
                    _activePort = 0;
                }
                return;
            }
            double t = v.Num("t", -1);
            double d = v.Num("d", 0);
            bool paused = v.Num("p", 0) > 0.5;
            string src = v.Str("src");
            string title = v.Str("title");
            string artist = v.Str("artist");
            string cover = v.Str("cover");
            if (src != null && src.Length > 0) _lastSrc = src;
            if (t < 0)
            {
                _fails++;
                return;
            }
            _fails = 0;

            DateTime now = DateTime.Now;
            lock (_lock)
            {
                // A page that claims to be playing but sits on the same value is not a clock:
                // NetEase's own <audio> is a shell pinned to 0, and believing the range when the
                // UI is paused would freeze the card. Only a value that moved counts as fresh.
                if (!paused)
                {
                    if (_prevT >= 0 && Math.Abs(t - _prevT) < 0.05)
                    {
                        if (_lastMove == DateTime.MinValue) _lastMove = now;
                        if ((now - _lastMove).TotalSeconds >= 2.5)
                        {
                            _ok = false;
                            if ((now - _lastLog).TotalSeconds > 5)
                            {
                                _lastLog = now;
                                LyricsService.Log("cdp frozen while playing t=" +
                                                  t.ToString("0.00", CultureInfo.InvariantCulture) + " src=" + src);
                            }
                            return;
                        }
                    }
                    else
                    {
                        _lastMove = now;
                    }
                }
                _prevT = t;
                _pos = t;
                _dur = d;
                _paused = paused;
                _at = now;
                _ok = true;
                _seq++;
                if (title != null && title.Length > 0) _title = title;
                if (artist != null && artist.Length > 0) _artist = artist;
                if (cover != null && cover.Length > 0) _cover = cover;

                if ((now - _lastLog).TotalSeconds > 5)
                {
                    _lastLog = now;
                    LyricsService.Log("cdp sample t=" + t.ToString("0.00", CultureInfo.InvariantCulture) +
                                      " d=" + d.ToString("0.00", CultureInfo.InvariantCulture) +
                                      " p=" + (paused ? "1" : "0") + " src=" + src +
                                      " title=" + (_title.Length == 0 ? "-" : _title));
                }
            }
        }

        /// <summary>
        /// Reads the cache only — never blocks, never throws. False means "not usable right now",
        /// and the caller keeps whatever SMTC gave it.
        /// </summary>
        public static bool TrySample(out double pos, out double dur, out bool paused)
        {
            pos = 0; dur = 0; paused = false;
            if (!Enabled) return false;
            if (_thread == null) Start();
            lock (_lock)
            {
                if (!_ok) return false;
                if ((DateTime.Now - _at).TotalSeconds * 1000.0 > FreshMs) return false;
                pos = _pos;
                dur = _dur;
                paused = _paused;
                return true;
            }
        }

        /// <summary>Runs one expression on the page and returns its value, for --cdpeval.</summary>
        public static string EvalOnce(string js, int port)
        {
            if (port > 0) { _activePort = port; Port = port; }
            Enabled = true;
            try
            {
                J v = Eval(js);
                if (v == null) return "null (" + (_lastError == null ? "?" : _lastError) + ")";
                if (v.Kind == J.K.Str) return v.S;
                if (v.Kind == J.K.Obj) return v.ToString();
                return v.ToString();
            }
            finally
            {
                Close();
                Enabled = false;
            }
        }

        /// <summary>Throttles the "gate refused" line to one per five seconds.</summary>
        public static DateTime GateLogAt = DateTime.MinValue;

        /// <summary>One line for the log when the gate refuses a reading: who, how fresh, what layer.</summary>
        public static string State()
        {
            lock (_lock)
            {
                // a sample that never arrived has no age worth printing (_at is default, so the
                // subtraction would read as millions of milliseconds and confuse the reader)
                return "ok=" + (_ok ? "1" : "0") +
                       " age=" + (_ok ? ((DateTime.Now - _at).TotalSeconds * 1000.0).ToString("0", CultureInfo.InvariantCulture) + "ms" : "-") +
                       " pos=" + _pos.ToString("0.00", CultureInfo.InvariantCulture) +
                       " paused=" + (_paused ? "1" : "0") +
                       " src=" + (_lastSrc == null || _lastSrc.Length == 0 ? "-" : _lastSrc) +
                       " key=" + PlayerKey +
                       " page=" + (_pageUrl == null || _pageUrl.Length == 0 ? "-" : _pageUrl);
            }
        }

        static int _fails;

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
                if (!task.Wait(1100))
                {
                    // Abandoning a pending receive corrupts the socket: the next Eval would
                    // start a second receive on it, and from then on every answer is lost.
                    // Drop the connection and let the loop reconnect cleanly.
                    Close();
                    return null;
                }
                return task.Result;
            }
        }

        static bool EnsureOpen()
        {
            if (_sock != null && _sock.State == WebSocketState.Open) return true;
            Close();
            if (_activePort <= 0)
            {
                int p = DiscoverPort();
                if (p <= 0) return false;
                _activePort = p;
            }
            string url = FindTarget(_activePort);
            if (url == null)
            {
                _activePort = 0;
                return false;
            }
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
                _pageUrl = _pendingUrl == null ? "" : _pendingUrl;
                _lastError = "";
                LyricsService.Log("cdp connected " + _target + " port=" +
                                  _activePort.ToString(CultureInfo.InvariantCulture));
                return ws.State == WebSocketState.Open;
            }
            catch (Exception ex)
            {
                _lastError = ex.GetType().Name;
                _activePort = 0;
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

        // ---- port discovery ---------------------------------------------------------------
        // A player started with --remote-debugging-port=n writes DevToolsActivePort next to its
        // user data: the first line is the port. That is exact and instant, so it goes before the
        // fixed guesses and long before any scan.

        // What each of the four layers sees, without deciding anything. --cdpprobe turns this
        // into data\cdpprobe.txt so a new player can be classified in one shot.
        const string ProbeJs = @"
(function(){
  var o = {};
  var m = document.querySelectorAll('audio,video');
  o.media = m.length;
  for (var i = 0; i < m.length; i++) {
    var e = m[i];
    if (e && e.duration > 0) { o.mt = e.currentTime; o.mdur = e.duration; o.mpaused = e.paused; break; }
  }
  var q = document.querySelectorAll('input[type=range]');
  o.rng = q.length;
  for (var j = 0; j < q.length; j++) {
    var s = q[j];
    var mx = parseFloat(s.max || '0');
    var v = parseFloat(s.value || '0');
    if (mx >= 30 && mx <= 7200 && v >= 0 && v <= mx) { o.rv = v; o.rm = mx; break; }
  }
  var all = document.getElementsByTagName('*'), t = [], n = 0;
  for (var k = 0; k < all.length && n < 4000; k++) {
    var el = all[k];
    if (el.children.length) continue;
    var s2 = (el.textContent || '').replace(/^\s+|\s+$/g, '');
    if (s2.length < 4 || s2.length > 12) continue;
    if (!/^[0-9]{1,3}:[0-9]{2}$/.test(s2)) continue;
    if (t.length < 4) t.push(s2);
    n++;
  }
  o.txt = n;
  o.tt = t.join(' ');
  var b = document.querySelector('[title=""暂停""],[title=""播放""]');
  if (b) o.btn = b.getAttribute('title') || '';
  var md = navigator.mediaSession && navigator.mediaSession.metadata;
  if (md) { o.pt = md.title || ''; o.pa = md.artist || ''; }
  o.url = location.href;
  o.title = document.title;
  return o;
})()";

        public static string Probe(int port)
        {
            var sb = new StringBuilder();
            sb.Append("cdp probe  port=").AppendLine(N(port));

            string version = HttpGet("http://127.0.0.1:" + N(port) + "/json/version");
            sb.AppendLine(version == null ? "version  : no answer (port closed?)" : "version  : " + OneLine(version, 200));

            string list = HttpGet("http://127.0.0.1:" + N(port) + "/json/list");
            if (list != null)
            {
                J arr = J.Parse(list);
                if (arr != null && arr.Kind == J.K.Arr && arr.Items != null)
                {
                    sb.Append("targets  : ").Append(N(arr.Items.Count)).AppendLine();
                    for (int i = 0; i < arr.Items.Count && i < 8; i++)
                    {
                        J tab = arr.Items[i];
                        sb.Append("  [").Append(N(i)).Append("] ")
                          .Append(OneLine(tab.Str("title"), 40)).Append("  |  ")
                          .AppendLine(OneLine(tab.Str("url"), 120));
                    }
                }
            }

            if (version == null)
            {
                sb.AppendLine("result   : nothing to read — start the player with --remote-debugging-port=" + N(port));
                return sb.ToString();
            }

            Enabled = true;
            _activePort = port;
            _lastError = "";
            J v = Eval(ProbeJs);
            if (v != null && v.Kind == J.K.Str) v = J.Parse(v.S);
            if (v == null || v.Kind != J.K.Obj)
            {
                sb.Append("eval     : failed (").Append(_lastError ?? "?").AppendLine(")");
                Close();
                _activePort = 0;
                return sb.ToString();
            }

            sb.Append("page     : ").Append(OneLine(v.Str("title"), 40))
              .Append("  ").AppendLine(OneLine(v.Str("url"), 120));

            int media = (int)v.Num("media", 0);
            sb.Append("layer1 media : ").Append(N(media)).AppendLine(media > 0 ? " element(s)" : "");
            if (media > 0)
                sb.Append("            t=").Append(F(v.Num("mt", 0))).Append(" d=").Append(F(v.Num("mdur", 0)))
                  .Append(" paused=").AppendLine(v.Num("mpaused", 0) != 0 ? "true" : "false")
                  ;
            if (media > 0 && v.Num("mdur", 0) <= 0)
                sb.AppendLine("            (duration 0 = empty shell; its playback is not in the DOM)");

            int rng = (int)v.Num("rng", 0);
            sb.Append("layer2 range : ").Append(N(rng)).AppendLine(" element(s)");
            if (v.Num("rm", 0) > 0)
                sb.Append("            v=").Append(F(v.Num("rv", 0))).Append(" max=").AppendLine(F(v.Num("rm", 0)));

            sb.Append("layer3 text  : ").Append(N((int)v.Num("txt", 0))).Append(" match(es)");
            string tt = v.Str("tt");
            sb.AppendLine(string.IsNullOrEmpty(tt) ? "" : "  " + tt);

            string btn = v.Str("btn");
            sb.Append("layer4 button: ").AppendLine(string.IsNullOrEmpty(btn) ? "(none)" : btn);

            string pt = v.Str("pt"), pa = v.Str("pa");
            if (!string.IsNullOrEmpty(pt) || !string.IsNullOrEmpty(pa))
                sb.Append("mediaSession : ").Append(pt ?? "").Append(" — ").AppendLine(pa ?? "");

            string verdict;
            if (v.Num("mdur", 0) > 0) verdict = "media (layer 1)";
            else if (v.Num("rm", 0) > 0) verdict = "range (layer 2)";
            else if (v.Num("txt", 0) > 0) verdict = "text (layer 3, unreliable)";
            else verdict = "nothing — this player needs a per-player selector or has no readable progress";
            sb.Append("verdict  : ").AppendLine(verdict);
            sb.AppendLine("hint     : layer1/2 are generic; layer3 can pick up playlist durations, treat as last resort.");

            Close();
            _activePort = 0;
            return sb.ToString();
        }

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
            int scanned = ScanPorts();
            if (scanned > 0)
            {
                _strategy = "scan";
                return scanned;
            }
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

        static int ScanPorts()
        {
            try
            {
                var props = IPGlobalProperties.GetIPGlobalProperties();
                var eps = props.GetActiveTcpListeners();
                for (int i = 0; i < eps.Length; i++)
                {
                    int p = eps[i].Port;
                    if (p < 9000 || p > 9999) continue;
                    if (ProbePort(p)) return p;
                }
            }
            catch { }
            return 0;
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
