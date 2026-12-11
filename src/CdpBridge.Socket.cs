// ---------------------------------------------------------------------------
// CdpBridge.Socket.cs  ·  the single websocket to the player page: open, eval, close.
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
    }
}
