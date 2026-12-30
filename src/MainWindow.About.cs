// ---------------------------------------------------------------------------
// MainWindow.About.cs
//
// Quiet credits page: identity, licence, updater and maintenance as plain text groups.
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
            var titleRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 1, 0, 13) };
            var wordmark = StudioKit.Label("Lyricard", 27, StudioPalette.Ink, FontWeights.Bold, StudioPalette.DisplayFont);
            wordmark.FontStyle = FontStyles.Italic;
            titleRow.Children.Add(wordmark);
            var version = StudioKit.Label(Strings.T("app.version"), 10.5, StudioPalette.Faint, FontWeights.Normal, "Segoe UI");
            version.VerticalAlignment = VerticalAlignment.Bottom;
            version.Margin = new Thickness(10, 0, 0, 5);
            titleRow.Children.Add(version);
            return titleRow;
        }

        Border AboutGroup(StackPanel content)
        {
            return new Border
            {
                Child = content,
                BorderBrush = StudioKit.B(StudioPalette.Line),
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(0, 0, 0, 15),
                Margin = new Thickness(0, 0, 0, 15)
            };
        }

        UIElement AboutMiniCard(string title, string text)
        {
            var p = new StackPanel();
            p.Children.Add(StudioKit.Label(title, 13.0, StudioPalette.Ink, FontWeights.SemiBold));
            var b = StudioKit.Label(text, 11.3, StudioPalette.Muted, FontWeights.Normal);
            b.TextWrapping = TextWrapping.Wrap;
            b.LineHeight = 18.5;
            b.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            b.Margin = new Thickness(0, 7, 0, 0);
            p.Children.Add(b);
            return AboutGroup(p);
        }

        UIElement AboutPage()
        {
            var box = new StackPanel();
            box.Children.Add(AboutHero());

            box.Children.Add(AboutMiniCard(Strings.T("page.about.license"), Strings.T("page.about.credits")));
            box.Children.Add(AboutMiniCard(Strings.T("sec.entry"), Strings.T("page.about.shortcuts")));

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
            var uh = StudioKit.Label(Strings.T("sec.update"), 13.0, StudioPalette.Ink, FontWeights.SemiBold);
            uh.VerticalAlignment = VerticalAlignment.Center;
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
                delegate { UpdateButton(); }, "soft");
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
            box.Children.Add(AboutGroup(up));

            // ---- feedback --------------------------------------------------------------------
            var fb = new StackPanel();
            fb.Children.Add(StudioKit.Label(Strings.T("sec.feedback"), 13.0, StudioPalette.Ink, FontWeights.SemiBold));
            var fbText = StudioKit.Label(Strings.T("page.about.feedback"), 11.4, StudioPalette.Muted, FontWeights.Normal);
            fbText.TextWrapping = TextWrapping.Wrap;
            fbText.LineHeight = 18.5;
            fbText.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            fbText.Margin = new Thickness(0, 7, 0, 11);
            fb.Children.Add(fbText);
            var fbRow = new StackPanel { Orientation = Orientation.Horizontal };
            var github = StudioKit.Button(Strings.T("about.github"), delegate { OpenProjectIssues(); }, "soft");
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
            box.Children.Add(AboutGroup(fb));

            // ---- uninstall: quiet danger paper at the very bottom -----------------------------
            var un = new StackPanel();
            un.Children.Add(StudioKit.Label(Strings.T("sec.uninstall"), 12.6, StudioPalette.Danger, FontWeights.SemiBold));
            var unText = StudioKit.Label(Strings.T("page.about.uninstall"), 11.1, StudioPalette.Muted, FontWeights.Normal);
            unText.TextWrapping = TextWrapping.Wrap;
            unText.LineHeight = 18;
            unText.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            unText.Margin = new Thickness(0, 7, 0, 10);
            un.Children.Add(unText);
            var unBtn = StudioKit.Button(Strings.T("about.uninstall"), delegate { Uninstall.Run(true, false, false); }, "danger", true);
            unBtn.HorizontalAlignment = HorizontalAlignment.Left;
            un.Children.Add(unBtn);
            var unCard = AboutGroup(un);
            unCard.BorderThickness = new Thickness(0);
            unCard.Padding = new Thickness(0);
            unCard.Margin = new Thickness(0);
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
