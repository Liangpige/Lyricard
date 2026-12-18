// ---------------------------------------------------------------------------
// Lyrics.Sources.Extra.cs
//
// Provider-specific translation/romanization payloads (NetEase tlyric/romalrc,
// QQ musicu trans/roma) and the QQ fetch path. Kept out of Lyrics.Sources.cs
// so the provider file stays under the source-size budget.
// ---------------------------------------------------------------------------
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Threading;

namespace Amc
{
    public partial class LyricsService
    {
        static void AttachNeteaseExtras(J lj, LyricDoc doc)
        {
            if (lj == null || doc == null) return;
            AttachNeteaseField(lj, doc, "tlyric", LyricExtraKind.Translation);
            AttachNeteaseField(lj, doc, "romalrc", LyricExtraKind.Romanization);
        }

        static void AttachNeteaseField(J lj, LyricDoc doc, string name, LyricExtraKind kind)
        {
            J v = lj[name];
            string raw = v == null ? null : v.Str("lyric");
            if (string.IsNullOrEmpty(raw)) return;
            LyricExtraSource.AttachLrc(doc, raw, kind, "");
        }

        static LyricDoc FetchQq(Cand c, bool quick)
        {
            LyricDoc tt = null;
            Thread ttThread = null;
            if (!quick)
            {
                ttThread = new Thread(delegate ()
                {
                    try { tt = TtmlSource.Fetch(c.Id, "qq"); } catch { }
                });
                ttThread.IsBackground = true;
                ttThread.Start();
            }
            LyricDoc mainDoc = null;
            try { mainDoc = FetchQqMusicu(c); }
            catch (Exception ex) { Log("  qq musicu fail " + ex.GetType().Name); }
            if (mainDoc == null)
            {
                try { mainDoc = FetchQqOld(c); }
                catch (Exception ex) { Log("  qq lyric fail " + ex.GetType().Name); }
            }
            if (ttThread != null) ttThread.Join(2500);
            if (mainDoc == null) return tt;
            return Better(tt, mainDoc);
        }

        static string JsonText(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Replace("\\", "\\\\").Replace("\"", "\\\"");
        }

        static LyricDoc FetchQqMusicu(Cand c)
        {
            string req = "{\"comm\":{\"ct\":24,\"cv\":4747474,\"platform\":\"yqq.json\",\"uin\":\"0\","
                + "\"g_tk\":5381,\"g_tk_new_20200303\":5381,\"format\":\"json\",\"inCharset\":\"utf-8\","
                + "\"outCharset\":\"utf-8\",\"notice\":0,\"need_new_code\":1},\"req_0\":{\"module\":"
                + "\"music.musichallSong.PlayLyricInfo\",\"method\":\"GetPlayLyricInfo\",\"param\":{"
                + "\"crypt\":0,\"lrc_t\":0,\"qrc\":0,\"qrc_t\":0,\"roma\":1,\"roma_t\":0,\"trans\":1,"
                + "\"trans_t\":0,\"type\":1,\"songMid\":\"" + JsonText(c.Id) + "\"}}}";
            string body = Get("https://u.y.qq.com/cgi-bin/musicu.fcg?format=json&data=" +
                Uri.EscapeDataString(req), "https://y.qq.com/");
            if (string.IsNullOrEmpty(body)) return null;
            int b = body.IndexOf('{');
            if (b < 0) return null;
            var lj = J.Parse(body.Substring(b));
            var data = (lj != null && lj["req_0"] != null) ? lj["req_0"]["data"] : null;
            if (data == null) return null;
            string lrc = LyricExtraSource.DecodeField(data.Str("lyric"));
            if (string.IsNullOrEmpty(lrc)) return null;
            LyricDoc doc = Parse(lrc, "qq", c.Name, c.Artist);
            string trans = LyricExtraSource.DecodeField(data.Str("trans"));
            string roma = LyricExtraSource.DecodeField(data.Str("roma"));
            if (!string.IsNullOrEmpty(trans))
                LyricExtraSource.AttachLrc(doc, trans, LyricExtraKind.Translation, "");
            if (!string.IsNullOrEmpty(roma))
                LyricExtraSource.AttachLrc(doc, roma, LyricExtraKind.Romanization, "");
            return doc;
        }

        static LyricDoc FetchQqOld(Cand c)
        {
            string url = "https://c.y.qq.com/lyric/fcgi-bin/fcg_query_lyric_new.fcg?songmid=" +
                Uri.EscapeDataString(c.Id) + "&format=json&nobase64=1";
            string body = Get(url, "https://y.qq.com/");
            if (string.IsNullOrEmpty(body)) return null;
            int b = body.IndexOf('{');
            if (b < 0) return null;
            var lj = J.Parse(body.Substring(b));
            string lrc = lj.Str("lyric");
            if (string.IsNullOrEmpty(lrc)) return null;
            LyricDoc doc = Parse(lrc, "qq", c.Name, c.Artist);
            string trans = LyricExtraSource.DecodeField(lj.Str("trans"));
            string roma = LyricExtraSource.DecodeField(lj.Str("roma"));
            if (!string.IsNullOrEmpty(trans))
                LyricExtraSource.AttachLrc(doc, trans, LyricExtraKind.Translation, "");
            if (!string.IsNullOrEmpty(roma))
                LyricExtraSource.AttachLrc(doc, roma, LyricExtraKind.Romanization, "");
            return doc;
        }
    }
}
