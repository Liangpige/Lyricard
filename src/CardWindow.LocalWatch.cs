// ---------------------------------------------------------------------------
// CardWindow.LocalWatch.cs
//
/// Watch the user's local .lrc folder while a song is playing: when a hand-made
/// lyric is added, edited or replaced during playback, reload it without
/// touching the network or flashing "Searching lyrics".
// ---------------------------------------------------------------------------
using System;
using System.Globalization;
using System.Threading;
using System.Windows.Threading;

namespace Amc
{
    public partial class CardWindow
    {
        string _localSig = "";
        DateTime _localSigAt = DateTime.MinValue;
        bool _localSigReady;

        void CheckLocalWatch(DateTime nowT, Snapshot np, string artistOut, double durNow, bool settled, bool snapshotReady)
        {
            if (!settled || !snapshotReady) return;
            if ((nowT - _localSigAt).TotalMilliseconds < 1000.0) return;
            _localSigAt = nowT;
            string sig = LyricsService.LocalSignature();
            if (!_localSigReady) { _localSig = sig; _localSigReady = true; return; }
            if (string.Equals(sig, _localSig, StringComparison.Ordinal)) return;
            string key = np.Title + "|" + artistOut;
            // Keep the old fingerprint while a full lookup is in flight: after it settles,
            // the next pass reloads the local file (and picks up edits made mid-fetch).
            if (_docKey != key) return;
            _localSig = sig;
            ReloadLocal(np.Title ?? "", artistOut ?? "", durNow, _seenKey);
        }

        /// <summary>Used by the vocals page "Import local lyrics…" button. Copies the chosen
        /// file into data\lrc for the song that is playing now; the watcher reloads it within
        /// a second. Returns false with a short reason when no song is playing.</summary>
        public bool ImportLocalLyric(string sourcePath, out string message)
        {
            Snapshot np = _smtc.Current;
            if (np == null || !np.Has || string.IsNullOrEmpty(np.Title))
            {
                message = "no current song";
                return false;
            }
            string artistOut, albumOut;
            TextUtil.SplitArtistAlbum(np.Artist ?? "", out artistOut, out albumOut);
            return LyricsService.ImportLocalFile(sourcePath, np.Title, artistOut, out message);
        }

        void ReloadLocal(string t, string a, double dur, string trackKey)
        {
            string key = t + "|" + a;
            var th = new Thread(delegate()
            {
                LyricDoc doc = null;
                try { doc = _lyr.GetLocalOnly(t, a, dur); }
                catch { doc = null; }
                Dispatcher.BeginInvoke(new Action(delegate()
                {
                    var cur = _smtc.Current;
                    if (cur == null || !cur.Has) return;
                    string curArtist, curAlbum;
                    TextUtil.SplitArtistAlbum(cur.Artist, out curArtist, out curAlbum);
                    if (!string.Equals(cur.Title ?? "", t, StringComparison.Ordinal)
                        || !string.Equals(curArtist ?? "", a, StringComparison.Ordinal))
                        return;
                    if (_pendingKey == key && _docKey != key) return;
                    if (doc == null || (doc.Lines.Count < 3 && !doc.Instrumental))
                    {
                        LyricsService.Log("local watch: changed but no usable local lyric for " + t);
                        return;
                    }
                    LyricsService.Log("doc apply via=local-watch matched=" + doc.Matched
                        + " lines=" + doc.Lines.Count
                        + " score=" + doc.Score.ToString("0.###", CultureInfo.InvariantCulture));
                    _doc = doc;
                    _docKey = key;
                    _docArtistUsed = a;
                    _docDurUsed = dur;
                    _docTrackKey = trackKey;
                    _docTitle = t;
                    _docArtist = a;
                    _lineIdx = -1;
                    _lineText = "";
                    _lineShownIdx = -1;
                }));
            });
            th.IsBackground = true;
            th.Start();
        }
    }
}
