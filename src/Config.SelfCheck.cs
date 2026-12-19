// Config.SelfCheck.cs - part of the partial Config class; see Config.cs for the data fields.
//
// Why this exists: the config layer keeps three lists by hand - the fields, the Save() writer and
// the ApplyKey() reader - and history says they drift. A look key that Save() writes but nobody
// parses looks perfectly fine in the file and silently snaps back to its default on the next save;
// that is exactly how the button colour once ended up following the lyric colour, and how a preset
// key could survive in the UI for one session and vanish on restart. The check is cheap (one dump,
// ~170 lines fed through the reader on a scratch instance), never throws, and writes one log line,
// so it can run on every start instead of only when somebody remembers tools/cfg-roundtrip.cs.
using System;
using System.Collections.Generic;

namespace Amc
{
    public partial class Config
    {
        /// <summary>
        /// Round-trips this build's own config through its own reader and reports keys nobody
        /// parses. Runs on a scratch <see cref="Config"/> so the caller's state is untouched.
        /// </summary>
        public void SelfCheck()
        {
            // ApplyKeyCore also mirrors a couple of flags onto static services. The scratch
            // Config has factory defaults, so sharing those side effects would silently reset
            // the live flags (e.g. ExtraWanted back to False) right after Load() set them.
            bool oldTtml = TtmlSource.Enabled;
            bool oldExtra = LyricsService.ExtraWanted;
            bool oldPlaceholder = LyricsService.PlaceholderWanted;
            bool oldSameText = LyricsService.SameTextWanted;
            try
            {
                var probe = new Config();
                var unknown = new List<string>();
                int lines = 0;

                foreach (string raw in probe.Dump().Split('\n'))
                {
                    string k, v;
                    if (!ConfigStore.TryParse(raw, out k, out v)) continue;
                    lines++;
                    // Preset rows and the motion presets are consumed by Load() before it ever
                    // reaches ApplyKey(); they are validated by their own round-trip instead.
                    if (HandledOutsideApplyKey(k)) continue;
                    if (!probe.ApplyKeyCore(k, v) && !unknown.Contains(k)) unknown.Add(k);
                }

                // A look key only exists in this list; if the reader has no case for it the value
                // is applied to the card but never survives a restart.
                int lookKeys = 0;
                foreach (string pair in probe.LookPairs())
                {
                    if (pair == null) continue;
                    int eq = pair.IndexOf('=');
                    if (eq <= 0) continue;
                    lookKeys++;
                    string k = pair.Substring(0, eq);
                    if (!probe.ApplyKeyCore(k, pair.Substring(eq + 1)) && !unknown.Contains(k)) unknown.Add(k);
                }

                if (unknown.Count > 0)
                {
                    LyricsService.Log("config selfcheck: " + unknown.Count +
                        " key(s) written but not read: " + string.Join(", ", unknown.ToArray()));
                }
                else
                {
                    LyricsService.Log("config selfcheck ok (" + lines + " lines, " + lookKeys + " look keys)");
                }
            }
            catch (Exception ex)
            {
                // A diagnostic must never be the reason the app fails to boot.
                LyricsService.Log("config selfcheck failed: " + ex.Message);
            }
            finally
            {
                TtmlSource.Enabled = oldTtml;
                LyricsService.ExtraWanted = oldExtra;
                LyricsService.PlaceholderWanted = oldPlaceholder;
                LyricsService.SameTextWanted = oldSameText;
            }
        }

        /// <summary>Keys <see cref="Load"/> consumes itself instead of routing through ApplyKey.</summary>
        static bool HandledOutsideApplyKey(string k)
        {
            if (string.IsNullOrEmpty(k)) return true;
            if (k.StartsWith("MotionPreset", StringComparison.Ordinal)) return true;
            // "Preset0", "Preset1", ... are look presets; "PresetSeedRev" is a normal key and
            // must go through the reader like everything else.
            if (k.StartsWith("Preset", StringComparison.Ordinal) && k.Length > 6 && char.IsDigit(k[6])) return true;
            return false;
        }
    }
}
