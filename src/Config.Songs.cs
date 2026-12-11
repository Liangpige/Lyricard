// Config.Songs.cs - part of the partial Config class; see Config.cs for the data fields.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;

namespace Amc
{
    public partial class Config
    {
        /// <summary>Records (or clears) a per-song offset and the name used by the list window.</summary>
        public void SetSongOffset(string songKey, string displayName, double value)
        {
            if (string.IsNullOrEmpty(songKey)) return;
            if (Math.Abs(value) <= 0.001) { SongOffsets.Remove(songKey); SongNames.Remove(songKey); return; }
            SongOffsets[songKey] = value;
            if (!string.IsNullOrEmpty(displayName)) SongNames[songKey] = displayName;
        }

        public void ForgetSongOffset(string songKey)
        {
            if (string.IsNullOrEmpty(songKey)) return;
            SongOffsets.Remove(songKey);
            SongNames.Remove(songKey);
        }

        public void ForgetAllSongOffsets()
        {
            SongOffsets.Clear();
            SongNames.Clear();
        }

        public string SongNameFor(string songKey)
        {
            string n;
            if (!string.IsNullOrEmpty(songKey) && SongNames.TryGetValue(songKey, out n) && !string.IsNullOrEmpty(n)) return n;
            return songKey ?? "";
        }

        /// <summary>Offset that applies to one song (0 when the song was never tuned).</summary>
        public double SongOffsetFor(string songKey)
        {
            double v;
            if (!string.IsNullOrEmpty(songKey) && SongOffsets.TryGetValue(songKey, out v)) return v;
            return 0.0;
        }

        /// <summary>Stable short key for a song; FNV-1a over UTF-8 so it never depends on culture.</summary>
        public static string SongKey(string aumid, string title, string artist)
        {
            string raw = (aumid ?? "") + "|" + (title ?? "") + "|" + (artist ?? "");
            uint h = 2166136261u;
            byte[] bytes = System.Text.Encoding.UTF8.GetBytes(raw);
            for (int i = 0; i < bytes.Length; i++) { h ^= bytes[i]; h *= 16777619u; }
            return h.ToString("x8");
        }
    }
}
