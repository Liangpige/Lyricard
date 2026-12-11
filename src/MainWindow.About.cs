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

        UIElement AboutPage()
        {
            var box = new StackPanel();
            var name = Label("Lyricard " + Strings.T("app.version"), 18, TextMain, FontWeights.SemiBold);
            name.Margin = new Thickness(0, 4, 0, 6);
            box.Children.Add(name);

            box.Children.Add(Body(Strings.T("page.about.blurb"), 12));
            box.Children.Add(Section(Strings.T("page.about.license")));
            box.Children.Add(Body(Strings.T("page.about.credits"), 11.5));
            box.Children.Add(Section(Strings.T("sec.entry")));
            box.Children.Add(Body(Strings.T("page.about.shortcuts"), 11.5));

            box.Children.Add(Section(Strings.T("sec.update")));
            if (_pending == null) _pending = Updater.Pending;
            RefreshNavUpdate();
            if (_pending != null && string.IsNullOrEmpty(_updStateText))
            {
                _updStateText = Strings.F("upd.found", _pending.Version.ToString(),
                    (_pending.Size / 1024).ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
            _updPill = Pill(_pending == null ? Strings.T("upd.check") : Strings.T("upd.download"),
                delegate { UpdateButton(); }, true);
            row.Children.Add(_updPill);
            if (_pending != null)
            {
                row.Children.Add(Pill(Strings.T("upd.skip"), delegate
                {
                    _cfg.SkippedVersion = _pending.Version.ToString();
                    _cfg.Save();
                    _pending = null;
                    _updStateText = Strings.F("upd.skipped", _cfg.SkippedVersion);
                    RefreshNavUpdate();
                    SetPage("about");
                }, false));
            }
            box.Children.Add(row);

            _updText = Body(_updStateText, 11.5);
            _updText.Margin = new Thickness(0, 8, 0, 2);
            box.Children.Add(_updText);

            box.Children.Add(Row(Strings.T("upd.auto"), Toggle(_cfg.AutoCheckUpdate, delegate(bool on)
            {
                _cfg.AutoCheckUpdate = on;
                _cfg.Save();
            })));

            // Uninstall lives down here, below everything else, because it is the one action in
            // this panel that cannot be undone by toggling it back.
            box.Children.Add(Section(Strings.T("sec.uninstall")));
            box.Children.Add(Body(Strings.T("page.about.uninstall"), 11.5));
            var unRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 4) };
            // confirm=true (silent=false): the About page must ask before it deletes anything.
            unRow.Children.Add(Pill(Strings.T("about.uninstall"), delegate { Uninstall.Run(true, false, false); }, false));
            box.Children.Add(unRow);

            // Last card on the page: the one thing a user should see before filing a complaint.
            box.Children.Add(Section(Strings.T("sec.feedback")));
            box.Children.Add(Body(Strings.T("page.about.feedback"), 11.5));
            var fbRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 4) };
            fbRow.Children.Add(Pill(Strings.T("about.github"), delegate { OpenProjectIssues(); }, true));
            // Second half of the same story: paste a redacted log into the issue instead of asking
            // the reporter to find data\amc.log themselves.
            fbRow.Children.Add(Pill(Strings.T("about.diag"), delegate
            {
                try
                {
                    string p = DiagDump.Export(_cfg);
                    MessageBox.Show(this, Strings.F("about.diag.done", p), "Lyricard",
                        MessageBoxButton.OK, MessageBoxImage.Information);
                }
                catch (Exception ex) { LyricsService.Log("diag dump failed: " + ex.Message); }
            }, false));
            box.Children.Add(fbRow);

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
