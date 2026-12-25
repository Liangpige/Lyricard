// ---------------------------------------------------------------------------
// MainWindow.About.cs
//
// Colophon page: a deep-green sleeve header, credits as paper cards, the updater,
// and the irreversible maintenance actions kept low-contrast at the bottom.
// ---------------------------------------------------------------------------
using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Amc
{
    public partial class MainWindow
    {
        UIElement AboutHero()
        {
            var hero = new Border
            {
                CornerRadius = new CornerRadius(18),
                Background = StudioKit.DeepWash(),
                ClipToBounds = true,
                Margin = new Thickness(0, 0, 0, 12)
            };
            var g = new Grid { Margin = new Thickness(22, 18, 17, 18) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var copy = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var kick = new StackPanel { Orientation = Orientation.Horizontal };
            kick.Children.Add(StudioKit.Overline("COLOPHON", StudioPalette.Gold));
            var line = new Border { Height = 1, Width = 26, Background = StudioKit.B(Color.FromArgb(140, StudioPalette.Brass.R, StudioPalette.Brass.G, StudioPalette.Brass.B)), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(9, 0, 0, 0) };
            kick.Children.Add(line);
            copy.Children.Add(kick);
            var titleRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 7, 0, 4) };
            var wordmark = StudioKit.Label("Lyricard", 32, StudioPalette.DeepText, FontWeights.Bold, StudioPalette.DisplayFont);
            wordmark.FontStyle = FontStyles.Italic;
            titleRow.Children.Add(wordmark);
            var version = StudioKit.Label(Strings.T("app.version"), 10.5, StudioPalette.Gold, FontWeights.SemiBold, "Segoe UI");
            version.VerticalAlignment = VerticalAlignment.Bottom;
            version.Margin = new Thickness(10, 0, 0, 7);
            titleRow.Children.Add(version);
            copy.Children.Add(titleRow);
            var blurb = StudioKit.Label(Strings.T("page.about.blurb"), 11.2, StudioPalette.DeepMuted, FontWeights.Normal);
            blurb.TextWrapping = TextWrapping.Wrap;
            blurb.LineHeight = 18;
            blurb.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            copy.Children.Add(blurb);
            Grid.SetColumn(copy, 0);
            g.Children.Add(copy);

            var disc = StudioKit.Vinyl(82, true);
            disc.VerticalAlignment = VerticalAlignment.Center;
            disc.Margin = new Thickness(0, 0, 0, 0);
            Grid.SetColumn(disc, 1);
            g.Children.Add(disc);
            hero.Child = g;
            return hero;
        }

        UIElement AboutMiniCard(string kicker, string title, string text, Color mark)
        {
            var p = new StackPanel();
            var over = StudioKit.Overline(kicker, StudioPalette.Faint);
            over.Margin = new Thickness(0, 0, 0, 4);
            p.Children.Add(over);
            var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 7) };
            head.Children.Add(StudioKit.Mark(mark));
            head.Children.Add(StudioKit.Label(title, 12.5, StudioPalette.Ink, FontWeights.SemiBold));
            p.Children.Add(head);
            var b = StudioKit.Label(text, 11.3, StudioPalette.Muted, FontWeights.Normal);
            b.TextWrapping = TextWrapping.Wrap;
            b.LineHeight = 18.5;
            b.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            p.Children.Add(b);
            return StudioKit.Card(p, 16, 14);
        }

        UIElement AboutPage()
        {
            var box = new StackPanel();
            box.Children.Add(AboutHero());

            box.Children.Add(AboutMiniCard("CREDITS", Strings.T("page.about.license"), Strings.T("page.about.credits"), StudioPalette.Brass));
            box.Children.Add(AboutMiniCard("SHORTCUTS", Strings.T("sec.entry"), Strings.T("page.about.shortcuts"), StudioPalette.Brass));

            // ---- updater ---------------------------------------------------------------------
            if (_pending == null) _pending = Updater.Pending;
            RefreshNavUpdate();
            if (_pending != null && string.IsNullOrEmpty(_updStateText))
            {
                _updStateText = Strings.F("upd.found", _pending.Version.ToString(),
                    (_pending.Size / 1024).ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
            var up = new StackPanel();
            var upHead = new Grid { Margin = new Thickness(0, 0, 0, 10) };
            upHead.ColumnDefinitions.Add(new ColumnDefinition());
            upHead.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var uh = new StackPanel { Orientation = Orientation.Horizontal };
            uh.Children.Add(StudioKit.Mark(StudioPalette.Brass));
            uh.Children.Add(StudioKit.Label(Strings.T("sec.update"), 13.2, StudioPalette.Ink, FontWeights.SemiBold));
            Grid.SetColumn(uh, 0);
            upHead.Children.Add(uh);
            var autoLbl = StudioKit.Label(Strings.T("upd.auto"), 10.6, StudioPalette.Muted, FontWeights.Normal);
            autoLbl.VerticalAlignment = VerticalAlignment.Center;
            autoLbl.Margin = new Thickness(0, 0, 8, 0);
            var autoWrap = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            autoWrap.Children.Add(autoLbl);
            autoWrap.Children.Add(Toggle(_cfg.AutoCheckUpdate, delegate(bool on)
            {
                _cfg.AutoCheckUpdate = on;
                _cfg.Save();
            }));
            Grid.SetColumn(autoWrap, 1);
            upHead.Children.Add(autoWrap);
            up.Children.Add(upHead);

            var row = new StackPanel { Orientation = Orientation.Horizontal };
            _updPill = StudioKit.Button(_pending == null ? Strings.T("upd.check") : Strings.T("upd.download"),
                delegate { UpdateButton(); }, "primary");
            _updPill.Margin = new Thickness(0, 0, 8, 0);
            row.Children.Add(_updPill);
            if (_pending != null)
            {
                var skip = StudioKit.Button(Strings.T("upd.skip"), delegate
                {
                    _cfg.SkippedVersion = _pending.Version.ToString();
                    _cfg.Save();
                    _pending = null;
                    _updStateText = Strings.F("upd.skipped", _cfg.SkippedVersion);
                    RefreshNavUpdate();
                    SetPage("about");
                }, "soft");
                row.Children.Add(skip);
            }
            up.Children.Add(row);

            _updText = StudioKit.Label(_updStateText, 11.1, StudioPalette.Muted, FontWeights.Normal);
            _updText.TextWrapping = TextWrapping.Wrap;
            _updText.LineHeight = 17.5;
            _updText.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            _updText.Margin = new Thickness(0, 10, 0, 0);
            up.Children.Add(_updText);
            box.Children.Add(StudioKit.Card(up, 17, 15));

            // ---- feedback --------------------------------------------------------------------
            var fb = new StackPanel();
            var fh = new StackPanel { Orientation = Orientation.Horizontal };
            fh.Children.Add(StudioKit.Mark(StudioPalette.Brass));
            fh.Children.Add(StudioKit.Label(Strings.T("sec.feedback"), 13.2, StudioPalette.Ink, FontWeights.SemiBold));
            fb.Children.Add(fh);
            var fbText = StudioKit.Label(Strings.T("page.about.feedback"), 11.4, StudioPalette.Muted, FontWeights.Normal);
            fbText.TextWrapping = TextWrapping.Wrap;
            fbText.LineHeight = 18.5;
            fbText.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            fbText.Margin = new Thickness(0, 8, 0, 11);
            fb.Children.Add(fbText);
            var fbRow = new StackPanel { Orientation = Orientation.Horizontal };
            var github = StudioKit.Button(Strings.T("about.github"), delegate { OpenProjectIssues(); }, "dark");
            github.Margin = new Thickness(0, 0, 8, 0);
            fbRow.Children.Add(github);
            fbRow.Children.Add(StudioKit.Button(Strings.T("about.diag"), delegate
            {
                try
                {
                    string p = DiagDump.Export(_cfg);
                    MessageBox.Show(this, Strings.F("about.diag.done", p), "Lyricard",
                        MessageBoxButton.OK, MessageBoxImage.Information);
                }
                catch (Exception ex) { LyricsService.Log("diag dump failed: " + ex.Message); }
            }, "soft"));
            fb.Children.Add(fbRow);
            box.Children.Add(StudioKit.Card(fb, 17, 15));

            // ---- uninstall: quiet danger paper at the very bottom -----------------------------
            var un = new StackPanel();
            var unHead = new StackPanel { Orientation = Orientation.Horizontal };
            unHead.Children.Add(StudioKit.Mark(StudioPalette.Danger));
            unHead.Children.Add(StudioKit.Label(Strings.T("sec.uninstall"), 12.6, StudioPalette.Danger, FontWeights.SemiBold));
            un.Children.Add(unHead);
            var unText = StudioKit.Label(Strings.T("page.about.uninstall"), 11.1, StudioPalette.Muted, FontWeights.Normal);
            unText.TextWrapping = TextWrapping.Wrap;
            unText.LineHeight = 18;
            unText.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            unText.Margin = new Thickness(0, 8, 0, 10);
            un.Children.Add(unText);
            var unBtn = StudioKit.Button(Strings.T("about.uninstall"), delegate { Uninstall.Run(true, false, false); }, "danger", true);
            unBtn.HorizontalAlignment = HorizontalAlignment.Left;
            un.Children.Add(unBtn);
            var unCard = StudioKit.Card(un, 16, 14);
            unCard.Background = StudioKit.B(StudioPalette.DangerSoft);
            unCard.BorderBrush = StudioKit.B(StudioPalette.DangerLine);
            box.Children.Add(unCard);
            return box;
        }

        static void OpenProjectIssues()
        {
            try
            {
                var psi = new ProcessStartInfo("https://github.com/Liangpige/Lyricard/issues");
                psi.UseShellExecute = true;
                Process.Start(psi);
            }
            catch (Exception ex)
            {
                LyricsService.Log("open issues failed: " + ex.Message);
            }
        }
    }
}
