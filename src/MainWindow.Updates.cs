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

        void UpdateStatus(string text)
        {
            _updStateText = text;
            if (_updText != null) _updText.Text = text;
        }

        /// <summary>
        /// Shows or hides the title-bar update button. It is deliberately driven by the same
        /// <see cref="Updater.Pending"/> state as the About page, so a skipped version stays quiet.
        /// </summary>
        public void RefreshNavUpdate()
        {
            if (_navUpdate == null) return;
            if (_pending == null) _pending = Updater.Pending;
            UpdateInfo info = _pending;
            bool show = info != null && info.Version.ToString() != _cfg.SkippedVersion;
            _navUpdate.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            _navUpdate.ToolTip = show
                ? Strings.F("upd.navTip", info.Version.ToString())
                : null;
        }

        /// <summary>Called from the startup probe on the UI thread once a release is known.</summary>
        public void ShowUpdateAvailable(UpdateInfo info)
        {
            if (info == null || info.Version.ToString() == _cfg.SkippedVersion) return;
            _pending = info;
            _updStateText = Strings.F("upd.found", info.Version.ToString(),
                (info.Size / 1024).ToString(System.Globalization.CultureInfo.InvariantCulture));
            if (_updText != null) _updText.Text = _updStateText;
            RefreshNavUpdate();
        }

        /// <summary>One click: check, then download+install once a release is known.</summary>
        void UpdateButton()
        {
            if (_updBusy) return;
            if (_pending != null)
            {
                StartDownload();
                return;
            }
            _updBusy = true;
            UpdateStatus(Strings.T("upd.checking"));
            var th = new System.Threading.Thread(delegate()
            {
                UpdateInfo info = null;
                string err = null;
                try { info = Updater.Check(); }
                catch (Exception ex) { err = ex.Message; }
                Dispatcher.BeginInvoke(new Action(delegate()
                {
                    _updBusy = false;
                    if (err != null) { UpdateStatus(Strings.F("upd.fail", err)); return; }
                    if (info == null) { UpdateStatus(Strings.F("upd.latest", Strings.T("app.version"))); return; }
                    _pending = info;
                    UpdateStatus(Strings.F("upd.found", info.Version.ToString(),
                        (info.Size / 1024).ToString(System.Globalization.CultureInfo.InvariantCulture)));
                    RefreshNavUpdate();
                    SetPage("about");
                }));
            });
            th.IsBackground = true;
            th.Start();
        }

        void StartDownload()
        {
            UpdateInfo info = _pending;
            if (info == null) return;
            _updBusy = true;
            UpdateStatus(Strings.F("upd.downloading", "0"));
            var th = new System.Threading.Thread(delegate()
            {
                string path = null;
                string err = null;
                try
                {
                    path = Updater.DownloadExe(info, delegate(int done, int total)
                    {
                        int pct = (total > 0) ? (int)(done * 100L / total) : 0;
                        Dispatcher.BeginInvoke(new Action(delegate()
                        {
                            UpdateStatus(Strings.F("upd.downloading", pct.ToString(
                                System.Globalization.CultureInfo.InvariantCulture)));
                        }));
                    });
                }
                catch (Exception ex) { err = ex.Message; }
                Dispatcher.BeginInvoke(new Action(delegate()
                {
                    _updBusy = false;
                    if (err != null || path == null)
                    {
                        UpdateStatus(Strings.F("upd.fail", err ?? "download failed"));
                        return;
                    }
                    UpdateStatus(Strings.T("upd.ready"));
                    Updater.ApplyAndRestart(path);
                }));
            });
            th.IsBackground = true;
            th.Start();
        }

        /// <summary>
        /// The silent startup pass: one request, no UI unless the About page is open later. Skipped
        /// versions stay quiet until a newer one appears.
        /// </summary>
        public void SilentUpdateCheck()
        {
            if (!_cfg.AutoCheckUpdate) return;
            var th = new System.Threading.Thread(delegate()
            {
                UpdateInfo info = null;
                try { info = Updater.Check(); } catch (Exception ex) { LyricsService.Log("update check failed: " + ex.Message); }
                if (info == null) return;
                if (info.Version.ToString() == _cfg.SkippedVersion) return;
                Dispatcher.BeginInvoke(new Action(delegate()
                {
                    _pending = info;
                    _updStateText = Strings.F("upd.found", info.Version.ToString(),
                        (info.Size / 1024).ToString(System.Globalization.CultureInfo.InvariantCulture));
                    if (_updText != null) _updText.Text = _updStateText;
                    RefreshNavUpdate();
                    LyricsService.Log("update available " + info.Version + " (" + info.AssetName + ")");
                }));
            });
            th.IsBackground = true;
            th.Start();
        }

    }
}
