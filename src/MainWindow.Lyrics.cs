// ---------------------------------------------------------------------------
// MainWindow.cs
//
/// The control panel (640x480, four pages: home / look / lyrics / about) plus the
/// hand-rolled WPF widgets and motion primitives the rest of the UI shares. No XAML,
/// no third-party toolkit -- every control here is built in code.
// ---------------------------------------------------------------------------
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Markup;
using System.Windows.Shapes;
using System.Threading;
using System.Windows.Threading;

namespace Amc
{
    public partial class MainWindow
    {

        // A preset used to be "how the card looks": colours, sizes, cover treatment. Since the
        // template became the only description of where things sit, it also has to carry the
        // template, otherwise applying a preset leaves the layout behind and the chip looks broken.
        static string ReadTemplateText()
        {
            try
            {
                if (!System.IO.File.Exists(CardConfig.DefaultPath)) return null;
                return System.IO.File.ReadAllText(CardConfig.DefaultPath, System.Text.Encoding.UTF8);
            }
            catch { return null; }
        }

        void ApplyPreset(Config.LookPreset p)
        {
            if (p == null) return;
            string template = null;
            foreach (string pair in (p.Data ?? "").Split(';'))
            {
                if (!pair.StartsWith("Template=")) continue;
                try { template = System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(pair.Substring(9))); }
                catch { template = null; }
            }
            _cfg.ApplyLookPreset(p);
            _cfg.Save();
            // The template has to land before the look is re-applied: alignment, cover shape and
            // module caps all read the model, so applying the look against the previous template
            // made the first click look half-applied and the second click finish the job.
            if (template != null)
            {
                try { System.IO.File.WriteAllText(CardConfig.DefaultPath, template, System.Text.Encoding.UTF8); }
                catch { }
                _card.ReloadModel();
            }
            _card.ApplyLook();
            _card.ApplyCurrentScale();
            _card.ApplyCurrentOpacity();
            // A preset also carries the panel keys (ClearBg / BgSource / BgOpacity / BgBorder /
            // BgRadius ...). ApplyLook does not paint the panel, so without this line a preset that
            // turns the plate on left the card transparent until some *other* control happened to
            // call ApplyBackdrop -- which is what made the background "appear by itself" after a
            // later, unrelated tweak (2026-12-12).
            _card.ApplyBackdropNow();
            if (template != null) _preview.RefreshFromCard();
            LyricsService.Log("preset apply name=" + p.Name + " template=" + (template != null) + " clearBg=" + _cfg.ClearBg);
            SetPage("look");
        }

        Border PresetChip(Config.LookPreset p)
        {
            var kc = UiKit.Chip(_kit, p.Name, delegate
            {
                _cfg.Presets.Remove(p);
                _cfg.Save();
                SetPage("look");
            });
            // Chip's delete callback fires on the cross only, so the chip body is free to apply.
            kc.MouseLeftButtonUp += delegate { ApplyPreset(p); };
            kc.Margin = new Thickness(0, 0, 6, 6);
            return kc;
        }

        /// <summary>Current song's offset as a signed one-decimal string, or "-" when nothing is
        /// playing / nothing was tuned for this song.</summary>
        string SongOffsetLabel()
        {
            double v = 0;
            try { v = _card.CurrentSongOffset; } catch { }
            if (Math.Abs(v) < 0.05) return "0.0";
            return (v > 0 ? "+" : "") + v.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);
        }

        UIElement LyricsPage()
        {
            var box = new StackPanel();
            box.Children.Add(Section(Strings.T("page.lyr.title")));

            box.Children.Add(Body(Strings.T("page.lyr.order"), 12));
            // Where a hand-made file goes, and that it must carry timestamps - the two things
            // every "I dropped a lyric in and nothing happened" report comes down to.
            box.Children.Add(Hint(Strings.T("page.lyr.local")));

            // Manual sync nudges. The card menu only offers 0.1 s steps and is easy to miss, so
            // the same operation is exposed here with a coarser 0.5 s pair for badly timed files.
            box.Children.Add(Section(Strings.T("page.lyr.timing")));
            var offsetText = Body(Strings.F("lyr.offset", _cfg.LyricOffset.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)), 12);
            // This card is deliberately "overall only": it must keep working the way it always
            // did even when per-song offsets are on, otherwise a user tuning one song silently
            // shifts the whole library (or wonders why the global buttons stopped working).
            Action<double> nudge = delegate(double d)
            {
                try { _card.NudgeGlobalOffset(d); } catch { }
                offsetText.Text = Strings.F("lyr.offset", _cfg.LyricOffset.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture));
            };
            var timingRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
            // The line is picked by `t = position + offset`, so a *larger* offset shows the text
            // sooner. These two rows had the signs the wrong way round: pressing 提前 pushed the
            // lyric later, which is exactly "the buttons do nothing" from the user's side.
            timingRow.Children.Add(Pill(Strings.T("lyr.early05"), delegate { nudge(0.5); }, false));
            timingRow.Children.Add(Pill(Strings.T("lyr.early01"), delegate { nudge(0.1); }, false));
            timingRow.Children.Add(Pill(Strings.T("lyr.late01"), delegate { nudge(-0.1); }, false));
            timingRow.Children.Add(Pill(Strings.T("lyr.late05"), delegate { nudge(-0.5); }, false));
            box.Children.Add(timingRow);
            box.Children.Add(offsetText);

            // ---- per-song offsets ----------------------------------------------------------
            // A single global nudge cannot fix a library where the rips disagree (a kugou file
            // and a qq file of the same song do not carry the same timestamps). This card is
            // the switch for "the nudge buttons tune the current song", plus the window that
            // lists and edits everything already tuned.
            box.Children.Add(Section(Strings.T("page.look.songoff")));
            // Forward slot: the toggle is built before the nudge row it has to grey out.
            var songNudgeRef = new FrameworkElement[1];
            box.Children.Add(Row(Strings.T("lbl.songOffOn"), Toggle(_cfg.SongOffsetOn, delegate(bool v)
            {
                _cfg.SongOffsetOn = v;
                _cfg.SaveDebounced();
                LyricsService.Log("song offset switch -> " + (v ? "on" : "off"));
                // The nudge row only means something while the switch is on; grey it instead of
                // silently writing the global value from a card labelled "per song".
                DimRows(new FrameworkElement[] { songNudgeRef[0] }, !v);
            })));
            box.Children.Add(Hint(Strings.T("page.look.songoff.hint")));

            // Per-song nudges. Same four steps as the card menu and the overall card, but they
            // write the current song's value; when the switch is off they fall back to the
            // overall value (NudgeOffset keeps that behaviour) and the row is dimmed so nobody
            // expects it to remember anything.
            var songNudge = new StackPanel { Margin = new Thickness(0, 4, 0, 0) };
            var songNowText = Body(Strings.F("lbl.songOffNow", SongOffsetLabel()), 12);
            // The once-a-second refresh keeps this line honest: deleting an entry in
            // 查看已有... or letting the player move on changes the value with no click here.
            _songNowLabel = songNowText;
            Action<double> songNudgeAction = delegate(double d)
            {
                try { _card.NudgeOffset(d); } catch { }
                RefreshSongNow();
            };
            var songNudgeRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
            songNudgeRow.Children.Add(Pill(Strings.T("lyr.early05"), delegate { songNudgeAction(0.5); }, false));
            songNudgeRow.Children.Add(Pill(Strings.T("lyr.early01"), delegate { songNudgeAction(0.1); }, false));
            songNudgeRow.Children.Add(Pill(Strings.T("lyr.late01"), delegate { songNudgeAction(-0.1); }, false));
            songNudgeRow.Children.Add(Pill(Strings.T("lyr.late05"), delegate { songNudgeAction(-0.5); }, false));
            songNudge.Children.Add(songNudgeRow);
            songNudge.Children.Add(songNowText);
            box.Children.Add(songNudge);
            songNudgeRef[0] = songNudge;
            DimRows(new FrameworkElement[] { songNudge }, !_cfg.SongOffsetOn);

            var songListBar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(4, 2, 0, 2) };
            songListBar.Children.Add(Pill(Strings.T("btn.songOffList"), delegate
            {
                SongOffsetWindow.Show(_cfg, delegate
                {
                    _cfg.SaveDebounced();
                    try { _card.ApplyLook(); _card.RefreshLyricGeometry(); } catch { }
                    // Deleting the current song's entry changes this line with no click here.
                    RefreshSongNow();
                });
            }, false));
            box.Children.Add(songListBar);

            // cache stats: count the .lrc files and add up their bytes
            int count = 0;
            long bytes = 0;
            try
            {
                string dir = LyricsService.CacheDir;
                if (Directory.Exists(dir))
                {
                    foreach (string f in Directory.GetFiles(dir, "*.lrc"))
                    {
                        count++;
                        try { bytes += new FileInfo(f).Length; } catch { }
                    }
                }
            }
            catch { }

            box.Children.Add(Section(Strings.T("page.lyr.cache")));
            var stats = Body(count + " " + Strings.T("page.lyr.cacheval") + " " + (bytes / 1024.0).ToString("0") + " KB", 12);
            box.Children.Add(stats);
            // Size cap for the network cache. Deliberately a row of its own: the scheduled cleanup
            // above is about age, this one is about disk space, and they answer different questions.
            box.Children.Add(Row(Strings.T("page.lyr.cap"),
                Stepper(_cfg.CacheMaxMb, 10, 200, 10, "0", delegate(double v)
                {
                    _cfg.CacheMaxMb = (int)Math.Round(v);
                    _cfg.Save();
                    // Lowering the cap should take effect now, not on the next start.
                    try { LyricsService.EnforceCacheCap(_cfg); } catch { }
                })));
            box.Children.Add(Hint(Strings.T("page.lyr.cap.hint")));

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
            buttons.Children.Add(Pill(Strings.T("page.lyr.export"), delegate
            {
                int w, e, s;
                LyricsService.ExportToLocal(out w, out e, out s);
                SetPage("lyrics");        // refresh the counters
            }, true));
            buttons.Children.Add(Pill(Strings.T("page.lyr.opendir"), delegate
            {
                try { Process.Start("explorer.exe", "\"" + Config.Dir + "\""); } catch { }
            }, false));
            // Same picker as the card's context menu, surfaced here because the menu is a
            // right-click away and easy to miss when the lyrics are simply wrong.
            buttons.Children.Add(Pill(Strings.T("page.lyr.pick"), delegate
            {
                try { _card.OpenCandidates(); } catch { }
            }, false));
            buttons.Children.Add(Pill(Strings.T("page.lyr.import"), delegate
            {
                var dlg = new Microsoft.Win32.OpenFileDialog();
                dlg.Filter = Strings.T("page.lyr.import.filter");
                dlg.Title = Strings.T("page.lyr.import");
                if (dlg.ShowDialog(this) != true) return;
                string msg;
                if (_card.ImportLocalLyric(dlg.FileName, out msg))
                {
                    LyricsService.Log("local import ui <- " + msg);
                    MessageBox.Show(this, Strings.F("page.lyr.import.ok", msg), "Lyricard",
                        MessageBoxButton.OK, MessageBoxImage.Information);
                    SetPage("lyrics");
                }
                else if (msg == "no current song")
                    MessageBox.Show(this, Strings.T("page.lyr.import.none"), "Lyricard",
                        MessageBoxButton.OK, MessageBoxImage.Information);
                else
                    MessageBox.Show(this, Strings.F("page.lyr.import.fail", msg), "Lyricard",
                        MessageBoxButton.OK, MessageBoxImage.Warning);
            }, false));
            box.Children.Add(buttons);
            box.Children.Add(Hint(Strings.T("page.lyr.export.hint")));

            box.Children.Add(Section(Strings.T("page.lyr.autoclean")));
            box.Children.Add(Row(Strings.T("page.lyr.autoclean.on"), Toggle(_cfg.AutoCleanCache, delegate(bool on)
            {
                _cfg.AutoCleanCache = on;
                _cfg.Save();
                // Run immediately when the user flips it on, so the interval starts from today.
                if (on) { try { LyricsService.AutoCleanIfDue(_cfg); } catch { } }
                SetPage("lyrics");
            })));
            box.Children.Add(Row(Strings.T("page.lyr.autoclean.days"), Stepper(_cfg.CacheCleanDays, 1, 90, 1, "0", delegate(double v)
            {
                _cfg.CacheCleanDays = (int)Math.Round(v);
                _cfg.Save();
            })));
            string lastText = string.IsNullOrEmpty(_cfg.LastCacheClean)
                ? Strings.T("page.lyr.autoclean.never")
                : _cfg.LastCacheClean;
            box.Children.Add(Body(Strings.F("page.lyr.autoclean.last", lastText), 12));
            box.Children.Add(Body(Strings.T("page.lyr.autoclean.hint"), 11));

            var clear = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 14, 0, 0) };
            clear.Children.Add(Pill(Strings.T("page.lyr.clearcache"), delegate
            {
                var r = MessageBox.Show(this, Strings.T("page.lyr.confirm"), "Lyricard",
                    MessageBoxButton.OKCancel, MessageBoxImage.Question);
                if (r != MessageBoxResult.OK) return;
                LyricsService.ClearCache();
                TtmlSource.DropCache();
                _cfg.LastCacheClean = DateTime.Now.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
                _cfg.Save();
                SetPage("lyrics");
            }, false));
            box.Children.Add(clear);

            // Frame budget. The card owns one tick that moves the lyric line, the karaoke run, the
            // progress bar and the level bars, so this is the single knob for "how smooth vs how
            // expensive". The card reads the value every frame, hence no rebuild of the card here.
            box.Children.Add(Section(Strings.T("page.lyr.fps")));
            box.Children.Add(Segmented(new string[] { "30", "60" }, _cfg.FrameCap >= 60 ? 1 : 0, delegate(int idx)
            {
                _cfg.FrameCap = idx == 1 ? 60 : 30;
                _cfg.Save();
                LyricsService.Log("frame cap " + _cfg.FrameCap);
                SetPage("lyrics");
            }));
            box.Children.Add(Hint(Strings.T("page.lyr.fps.hint")));

            return box;
        }

    }
}
