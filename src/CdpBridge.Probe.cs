// ---------------------------------------------------------------------------
// CdpBridge.Probe.cs  ·  the four-layer probe script and its one-shot report.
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
    }
}
