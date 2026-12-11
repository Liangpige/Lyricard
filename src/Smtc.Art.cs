// ---------------------------------------------------------------------------
// Smtc.Art.cs
//
/// The artwork phase of the SMTC read: decide which picture belongs to the track that is
/// playing now, refuse the previous song's sleeve, and keep watching for a late release.
// ---------------------------------------------------------------------------
using System;
using System.Threading;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace Amc
{
    public partial class SmtcService
    {
        /// <summary>
        /// Refresh the cover for the current track. Players announce the title a beat before they
        /// swap the thumbnail, so the first read after a switch still hands back the PREVIOUS
        /// cover; latching that under the new key is what pinned the old album to the card.
        /// </summary>
        void ReadArt(Snapshot np, GlobalSystemMediaTransportControlsSessionMediaProperties props)
        {
            // Identity for the artwork is "which song on which player, from which release". The
            // artist is still left out on purpose: players publish title and artist in different
            // polls, and a second pending cycle would drop a perfectly good cover and re-read it.
            // The album is IN, because the same song appears on a single, on the album and on a
            // compilation: without it, a switch between those releases kept the previous sleeve.
            _fbAumid = np.Aumid ?? "";
            _fbTitle = np.Title ?? "";
            _fbArtist = np.Artist ?? "";
            _fbAlbum = np.Album ?? "";
            _fbDur = np.Dur;

            string trackId = (np.Aumid ?? "") + "|" + (np.Title ?? "") + "|" + (np.Album ?? "");
            bool newArtTrack = trackId != _artTrackKey;
            _artTrackKey = trackId;
            string key = trackId;
            if (newArtTrack)
            {
                // Players announce the title a beat before they swap their thumbnail, so the first
                // read after a switch still hands back the PREVIOUS cover. Latching that read under
                // the new key is what pinned the old album to the card for a whole song (v0.2.x and
                // v0.3.0), and no repaint in CardWindow could cure it: the bytes never changed.
                // So: keep the old hash, wait for a picture that differs, and only then accept.
                if (_artHash.Length > 0) _artPrevHash = _artHash;
                _artBytes = null;
                _artHash = "";
                _artPending = true;
                _artDeadline = DateTime.Now.AddMilliseconds(2000);
                _artWatchUntil = DateTime.MinValue;
                _artNextTry = DateTime.MinValue;
                _artTries = 0;
                _artLoggedStale = false;
                LyricsService.Log("art wait key=" + key
                    + " prev=" + (_artPrevHash.Length > 0 ? _artPrevHash : "none"));
            }

            bool haveThumb = props != null && props.Thumbnail != null;

            if (_artPending && haveThumb && DateTime.Now >= _artNextTry)
            {
                byte[] bytes = null;
                bool failed = false;
                try
                {
                    using (var stream = Wait(props.Thumbnail.OpenReadAsync())) bytes = ReadAll(stream);
                }
                catch (Exception ex)
                {
                    // A thumbnail we cannot open is not a reason to give up on the track.
                    failed = true;
                    _artTries++;
                    _artNextTry = DateTime.Now.AddMilliseconds(Math.Min(1000, 200 * _artTries));
                    if (_artTries == 1) LyricsService.Log("art read failed (" + ex.GetType().Name + "), retrying");
                }

                if (!failed && bytes != null && bytes.Length > 0)
                {
                    string h = ArtHash(bytes);
                    bool changed = !string.Equals(h, _artPrevHash, StringComparison.Ordinal);
                    if (changed || DateTime.Now >= _artDeadline)
                    {
                        _artBytes = bytes;
                        _artHash = h;
                        _artPending = false;
                        // Keep a slow watch running even after a confirmed change. A player can swap
                        // the thumbnail without touching title, artist or album -- the same song on
                        // another release does exactly that, and NetEase publishes no AlbumTitle at
                        // all, so no metadata test can see the switch. Watching the bytes can.
                        _artWatchUntil = DateTime.Now.AddMinutes(15);
                        _artWatchSec = bytes.Length > 65536 ? 30.0 : 20.0;
                        _artNextTry = DateTime.Now.AddSeconds(_artWatchSec);
                        LyricsService.Log("art ok " + bytes.Length + " bytes changed=" + (changed ? "True" : "False"));
                    }
                    else
                    {
                        if (!_artLoggedStale)
                        {
                            _artLoggedStale = true;
                            LyricsService.Log("art stale " + bytes.Length
                                + " bytes (player is still publishing the previous cover)");
                        }
                        _artNextTry = DateTime.Now.AddMilliseconds(150);
                    }
                }
                else if (!failed)
                {
                    _artNextTry = DateTime.Now.AddMilliseconds(300);
                }
            }

            if (_artPending && DateTime.Now >= _artDeadline)
            {
                _artPending = false;
                if (!haveThumb)
                {
                    // The player has not published ANY thumbnail for this track yet (Kugou does this
                    // for a few seconds, and for some local/radio items never). Blanking the circle
                    // here is what reads as "封面丢了"; keep what is on screen and keep listening.
                    _artWatchUntil = DateTime.Now.AddSeconds(120);
                    _artNextTry = DateTime.Now.AddSeconds(2);
                    LyricsService.Log("art none (no thumbnail published yet) keep=" + (_artHash.Length > 0 ? "1" : "0"));
                }
                else
                {
                    // It published something we could not use: show nothing rather than the previous
                    // song's cover, and keep listening in case the artwork lands late.
                    _artBytes = null;
                    _artHash = "";
                    _artWatchUntil = DateTime.Now.AddSeconds(120);
                    _artNextTry = DateTime.Now.AddSeconds(2);
                    LyricsService.Log("art none (thumbnail unreadable)");
                }
            }

            if (!_artPending && _artWatchUntil != DateTime.MinValue && DateTime.Now < _artWatchUntil
                && haveThumb && DateTime.Now >= _artNextTry)
            {
                try
                {
                    byte[] bytes;
                    using (var stream = Wait(props.Thumbnail.OpenReadAsync())) bytes = ReadAll(stream);
                    if (bytes != null && bytes.Length > 0)
                    {
                        string h = ArtHash(bytes);
                        if (!string.Equals(h, _artHash, StringComparison.Ordinal))
                        {
                            _artBytes = bytes;
                            _artHash = h;
                            // Stay armed: the next release of the same song arrives the same way.
                            _artWatchUntil = DateTime.Now.AddMinutes(15);
                            _artWatchSec = bytes.Length > 65536 ? 30.0 : 20.0;
                            _artNextTry = DateTime.Now.AddSeconds(_artWatchSec);
                            LyricsService.Log("art late " + bytes.Length + " bytes");
                        }
                        else
                        {
                            _artNextTry = DateTime.Now.AddSeconds(_artWatchSec);
                        }
                    }
                    else
                    {
                        _artNextTry = DateTime.Now.AddSeconds(_artWatchSec);
                    }
                }
                catch
                {
                    _artNextTry = DateTime.Now.AddSeconds(_artWatchSec);
                }
            }
        }

        /// <summary>FNV-1a over the thumbnail bytes: enough to tell "the same picture" from "a new
        /// picture" without a crypto provider, and cheap on a 200 ms poll. Empty means "nothing
        /// worth hashing".</summary>
        static string ArtHash(byte[] data)
        {
            if (data == null || data.Length == 0) return "";
            ulong h = 14695981039346656037UL;
            for (int i = 0; i < data.Length; i++)
            {
                h ^= data[i];
                h *= 1099511628211UL;
            }
            return h.ToString("x16");
        }

        static byte[] ReadAll(IRandomAccessStreamWithContentType stream)
        {
            uint size = (uint)stream.Size;
            if (size == 0 || size > 8 * 1024 * 1024) return null;
            var reader = new DataReader(stream.GetInputStreamAt(0));
            uint loaded = Wait(reader.LoadAsync(size));
            var bytes = new byte[loaded];
            reader.ReadBytes(bytes);
            reader.Dispose();
            return bytes;
        }
    }
}
