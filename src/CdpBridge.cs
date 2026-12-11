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
    static partial class CdpBridge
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
