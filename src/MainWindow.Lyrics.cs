// ---------------------------------------------------------------------------
// MainWindow.Lyrics.cs
//
// Preset application helpers plus the lyric engine page. The page is arranged as
// a studio desk: sources on top, a large offset workbench, then library care.
// Every handler is the same behaviour the old stacked-form version exposed.
// ---------------------------------------------------------------------------
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Amc
{
    public partial class MainWindow
    {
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
            if (template != null)
            {
                try { System.IO.File.WriteAllText(CardConfig.DefaultPath, template, System.Text.Encoding.UTF8); }
                catch { }
                _card.ReloadModel();
            }
            _card.ApplyLook();
            _card.ApplyCurrentScale();
            _card.ApplyCurrentOpacity();
            _card.ApplyBackdropNow();
            if (template != null) _preview.RefreshFromCard();
            LyricsService.Log("preset apply name=" + p.Name + " template=" + (template != null) + " clearBg=" + _cfg.ClearBg);
            SetPage("look");
        }

        string SongOffsetLabel()
        {
            double v = 0;
            try { v = _card.CurrentSongOffset; } catch { }
            if (Math.Abs(v) < 0.05) return "0.0";
            return (v > 0 ? "+" : "") + v.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);
        }

        // ---- small building blocks for this page -------------------------------------------
        Border LyricsNote(string text)
        {
            var t = StudioKit.Hint(text);
            t.Margin = new Thickness(0);
            return new Border
            {
                Background = StudioKit.B(StudioPalette.SurfaceAlt),
                BorderBrush = StudioKit.B(StudioPalette.Line),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(11, 8, 11, 8),
                Child = t,
                Margin = new Thickness(0, 0, 0, 8)
            };
        }

        Border LyricsButton(string text, Action act, string kind, bool small)
        {
            var b = StudioKit.Button(text, act, kind, small);
            b.Margin = new Thickness(0, 0, 7, 0);
            return b;
        }

        TextBlock LyricsHeading(string text, Color? mark)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            row.Children.Add(StudioKit.Mark(mark ?? StudioPalette.Brass));
            row.Children.Add(StudioKit.Label(text, 13.2, StudioPalette.Ink, FontWeights.SemiBold));
            return row.Children[1] as TextBlock;
        }

        UIElement LyricsSourcesCard()
        {
            var p = new StackPanel();
            var head = new Grid();
            head.ColumnDefinitions.Add(new ColumnDefinition());
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var title = new StackPanel { Orientation = Orientation.Horizontal };
            title.Children.Add(StudioKit.Mark(StudioPalette.Brass));
            title.Children.Add(StudioKit.Label(Strings.T("page.lyr.title"), 13.2, StudioPalette.Ink, FontWeights.SemiBold));
            Grid.SetColumn(title, 0);
            head.Children.Add(title);
            var badge = StudioKit.Overline("SOURCE ROUTE", StudioPalette.Faint);
            badge.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(badge, 1);
            head.Children.Add(badge);
            p.Children.Add(head);

            var order = StudioKit.Label(Strings.T("page.lyr.order"), 11.9, StudioPalette.Ink, FontWeights.Normal);
            order.TextWrapping = TextWrapping.Wrap;
            order.LineHeight = 19;
            order.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            order.Margin = new Thickness(0, 11, 0, 10);
            p.Children.Add(order);
            p.Children.Add(LyricsNote(Strings.T("page.lyr.local")));
            return StudioKit.Card(p, 17, 15);
        }

        UIElement LyricsTimingCard()
        {
            var p = new StackPanel();
            var head = new Grid();
            head.ColumnDefinitions.Add(new ColumnDefinition());
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var titleRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            titleRow.Children.Add(StudioKit.Mark(StudioPalette.Brass));
            titleRow.Children.Add(StudioKit.Label(Strings.T("page.lyr.timing"), 13.2, StudioPalette.Ink, FontWeights.SemiBold));
            Grid.SetColumn(titleRow, 0);
            head.Children.Add(titleRow);

            var offsetText = StudioKit.Label(Strings.F("lyr.offset", _cfg.LyricOffset.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)), 10.8, StudioPalette.Ink, FontWeights.SemiBold);
            var pill = new Border
            {
                Background = StudioKit.B(StudioPalette.SurfaceAlt),
                BorderBrush = StudioKit.B(StudioPalette.Line),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(10, 5, 10, 5),
                Child = offsetText,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(pill, 1);
            head.Children.Add(pill);
            p.Children.Add(head);

            Action<double> nudge = delegate(double d)
            {
                try { _card.NudgeGlobalOffset(d); } catch { }
                offsetText.Text = Strings.F("lyr.offset", _cfg.LyricOffset.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture));
            };
            var timingRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 13, 0, 0) };
            // Four equal nudges: none is the "right" direction, so none wears primary ink.
            timingRow.Children.Add(LyricsButton(Strings.T("lyr.early05"), delegate { nudge(0.5); }, "soft", false));
            timingRow.Children.Add(LyricsButton(Strings.T("lyr.early01"), delegate { nudge(0.1); }, "soft", false));
            timingRow.Children.Add(LyricsButton(Strings.T("lyr.late01"), delegate { nudge(-0.1); }, "soft", false));
            timingRow.Children.Add(LyricsButton(Strings.T("lyr.late05"), delegate { nudge(-0.5); }, "soft", false));
            p.Children.Add(timingRow);
            return StudioKit.Card(p, 17, 15);
        }

        UIElement LyricsSongOffsetCard()
        {
            var p = new StackPanel();
            var songNudgeRef = new FrameworkElement[1];
            var head = new Grid();
            head.ColumnDefinitions.Add(new ColumnDefinition());
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var titleRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            titleRow.Children.Add(StudioKit.Mark(StudioPalette.Brass));
            titleRow.Children.Add(StudioKit.Label(Strings.T("page.look.songoff"), 13.2, StudioPalette.Ink, FontWeights.SemiBold));
            Grid.SetColumn(titleRow, 0);
            head.Children.Add(titleRow);
            var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var swLabel = StudioKit.Label(Strings.T("lbl.songOffOn"), 10.6, StudioPalette.Muted, FontWeights.Normal);
            swLabel.VerticalAlignment = VerticalAlignment.Center;
            swLabel.Margin = new Thickness(0, 0, 8, 0);
            right.Children.Add(swLabel);
            UIElement sw = Toggle(_cfg.SongOffsetOn, delegate(bool v)
            {
                _cfg.SongOffsetOn = v;
                _cfg.SaveDebounced();
                LyricsService.Log("song offset switch -> " + (v ? "on" : "off"));
                DimRows(new FrameworkElement[] { songNudgeRef[0] }, !v);
            });
            right.Children.Add(sw);
            Grid.SetColumn(right, 1);
            head.Children.Add(right);
            p.Children.Add(head);

            var hint = StudioKit.Hint(Strings.T("page.look.songoff.hint"));
            hint.Margin = new Thickness(0, 9, 0, 10);
            p.Children.Add(hint);

            var songNudge = new StackPanel { Margin = new Thickness(0, 0, 0, 0) };
            var songNowText = StudioKit.Label(Strings.F("lbl.songOffNow", SongOffsetLabel()), 11.1, StudioPalette.Muted, FontWeights.Normal);
            songNowText.VerticalAlignment = VerticalAlignment.Center;
            songNowText.HorizontalAlignment = HorizontalAlignment.Right;
            _songNowLabel = songNowText;
            Action<double> songNudgeAction = delegate(double d)
            {
                try { _card.NudgeOffset(d); } catch { }
                RefreshSongNow();
            };
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var buttons = new StackPanel { Orientation = Orientation.Horizontal };
            buttons.Children.Add(LyricsButton(Strings.T("lyr.early05"), delegate { songNudgeAction(0.5); }, "soft", true));
            buttons.Children.Add(LyricsButton(Strings.T("lyr.early01"), delegate { songNudgeAction(0.1); }, "soft", true));
            buttons.Children.Add(LyricsButton(Strings.T("lyr.late01"), delegate { songNudgeAction(-0.1); }, "soft", true));
            buttons.Children.Add(LyricsButton(Strings.T("lyr.late05"), delegate { songNudgeAction(-0.5); }, "soft", true));
            Grid.SetColumn(buttons, 0);
            grid.Children.Add(buttons);
            Grid.SetColumn(songNowText, 2);
            grid.Children.Add(songNowText);
            songNudge.Children.Add(grid);
            p.Children.Add(songNudge);
            songNudgeRef[0] = songNudge;
            DimRows(new FrameworkElement[] { songNudge }, !_cfg.SongOffsetOn);

            var list = LyricsButton(Strings.T("btn.songOffList"), delegate
            {
                SongOffsetWindow.Show(_cfg, delegate
                {
                    _cfg.SaveDebounced();
                    try { _card.ApplyLook(); _card.RefreshLyricGeometry(); } catch { }
                    RefreshSongNow();
                });
            }, "soft", true);
            list.HorizontalAlignment = HorizontalAlignment.Left;
            list.Margin = new Thickness(0, 10, 0, 0);
            p.Children.Add(list);
            return StudioKit.Card(p, 17, 15);
        }

        UIElement LyricsLibraryCard(int count, long bytes)
        {
            var p = new StackPanel();
            var head = new StackPanel { Orientation = Orientation.Horizontal };
            head.Children.Add(StudioKit.Mark(StudioPalette.Brass));
            head.Children.Add(StudioKit.Label(Strings.T("page.lyr.cache"), 13.2, StudioPalette.Ink, FontWeights.SemiBold));
            p.Children.Add(head);

            var statRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 10) };
            statRow.Children.Add(StudioKit.Label(count.ToString(System.Globalization.CultureInfo.InvariantCulture), 29, StudioPalette.Ink, FontWeights.SemiBold, "Georgia"));
            var stats = StudioKit.Label(Strings.T("page.lyr.cacheval") + "   " + (bytes / 1024.0).ToString("0") + " KB", 11.4, StudioPalette.Muted, FontWeights.Normal);
            stats.VerticalAlignment = VerticalAlignment.Bottom;
            stats.Margin = new Thickness(8, 0, 0, 5);
            statRow.Children.Add(stats);
            p.Children.Add(statRow);

            var capRow = Row(Strings.T("page.lyr.cap"), Stepper(_cfg.CacheMaxMb, 10, 200, 10, "0", delegate(double v)
            {
                _cfg.CacheMaxMb = (int)Math.Round(v);
                _cfg.Save();
                try { LyricsService.EnforceCacheCap(_cfg); } catch { }
            }));
            p.Children.Add(capRow);
            var capHint = StudioKit.Hint(Strings.T("page.lyr.cap.hint"));
            capHint.Margin = new Thickness(0, 0, 0, 11);
            p.Children.Add(capHint);

            var actions = new WrapPanel { Margin = new Thickness(0, 0, 0, 3) };
            Border export = LyricsButton(Strings.T("page.lyr.export"), delegate
            {
                int w, e, s;
                LyricsService.ExportToLocal(out w, out e, out s);
                SetPage("lyrics");
            }, "primary", false);
            export.Margin = new Thickness(0, 0, 7, 7);
            actions.Children.Add(export);
            Border open = LyricsButton(Strings.T("page.lyr.opendir"), delegate
            {
                try { Process.Start("explorer.exe", "\"" + Config.Dir + "\""); } catch { }
            }, "soft", false);
            open.Margin = new Thickness(0, 0, 7, 7);
            actions.Children.Add(open);
            Border pick = LyricsButton(Strings.T("page.lyr.pick"), delegate
            {
                try { _card.OpenCandidates(); } catch { }
            }, "soft", false);
            pick.Margin = new Thickness(0, 0, 7, 7);
            actions.Children.Add(pick);
            Border import = LyricsButton(Strings.T("page.lyr.import"), delegate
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
            }, "dark", false);
            import.Margin = new Thickness(0, 0, 7, 7);
            actions.Children.Add(import);
            p.Children.Add(actions);
            var exportHint = StudioKit.Hint(Strings.T("page.lyr.export.hint"));
            exportHint.Margin = new Thickness(0, 0, 0, 0);
            p.Children.Add(exportHint);
            return StudioKit.Card(p, 17, 15);
        }

        UIElement LyricsCareCard()
        {
            var p = new StackPanel();
            var head = new StackPanel { Orientation = Orientation.Horizontal };
            head.Children.Add(StudioKit.Mark(StudioPalette.Brass));
            head.Children.Add(StudioKit.Label(Strings.T("page.lyr.autoclean"), 13.2, StudioPalette.Ink, FontWeights.SemiBold));
            p.Children.Add(head);
            var inner = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
            inner.Children.Add(Row(Strings.T("page.lyr.autoclean.on"), Toggle(_cfg.AutoCleanCache, delegate(bool on)
            {
                _cfg.AutoCleanCache = on;
                _cfg.Save();
                if (on) { try { LyricsService.AutoCleanIfDue(_cfg); } catch { } }
                SetPage("lyrics");
            })));
            inner.Children.Add(Row(Strings.T("page.lyr.autoclean.days"), Stepper(_cfg.CacheCleanDays, 1, 90, 1, "0", delegate(double v)
            {
                _cfg.CacheCleanDays = (int)Math.Round(v);
                _cfg.Save();
            })));
            string lastText = string.IsNullOrEmpty(_cfg.LastCacheClean)
                ? Strings.T("page.lyr.autoclean.never")
                : _cfg.LastCacheClean;
            var last = StudioKit.Label(Strings.F("page.lyr.autoclean.last", lastText), 11.0, StudioPalette.Muted, FontWeights.Normal);
            last.Margin = new Thickness(0, 1, 0, 4);
            inner.Children.Add(last);
            var h = StudioKit.Hint(Strings.T("page.lyr.autoclean.hint"));
            h.Margin = new Thickness(0, 0, 0, 11);
            inner.Children.Add(h);
            var clear = StudioKit.Button(Strings.T("page.lyr.clearcache"), delegate
            {
                var r = MessageBox.Show(this, Strings.T("page.lyr.confirm"), "Lyricard",
                    MessageBoxButton.OKCancel, MessageBoxImage.Question);
                if (r != MessageBoxResult.OK) return;
                LyricsService.ClearCache();
                TtmlSource.DropCache();
                _cfg.LastCacheClean = DateTime.Now.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
                _cfg.Save();
                SetPage("lyrics");
            }, "danger", true);
            clear.HorizontalAlignment = HorizontalAlignment.Left;
            inner.Children.Add(clear);
            p.Children.Add(inner);
            return StudioKit.Card(p, 17, 15);
        }

        UIElement LyricsFrameCard()
        {
            var p = new StackPanel();
            var head = new StackPanel { Orientation = Orientation.Horizontal };
            head.Children.Add(StudioKit.Mark(StudioPalette.Brass));
            head.Children.Add(StudioKit.Label(Strings.T("page.lyr.fps"), 13.2, StudioPalette.Ink, FontWeights.SemiBold));
            p.Children.Add(head);
            var hint = StudioKit.Hint(Strings.T("page.lyr.fps.hint"));
            hint.Margin = new Thickness(0, 8, 0, 9);
            p.Children.Add(hint);
            UIElement seg = Segmented(new string[] { "30 FPS", "60 FPS" }, _cfg.FrameCap >= 60 ? 1 : 0, delegate(int idx)
            {
                _cfg.FrameCap = idx == 1 ? 60 : 30;
                _cfg.Save();
                LyricsService.Log("frame cap " + _cfg.FrameCap);
                SetPage("lyrics");
            });
            if (seg is FrameworkElement) ((FrameworkElement)seg).HorizontalAlignment = HorizontalAlignment.Left;
            p.Children.Add(seg);
            return StudioKit.Card(p, 17, 15);
        }

        UIElement LyricsPage()
        {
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

            var box = new StackPanel();
            box.Children.Add(LyricsSourcesCard());
            box.Children.Add(LyricsTimingCard());
            box.Children.Add(LyricsSongOffsetCard());
            box.Children.Add(LyricsLibraryCard(count, bytes));
            box.Children.Add(LyricsCareCard());
            box.Children.Add(LyricsFrameCard());
            return box;
        }
    }
}
