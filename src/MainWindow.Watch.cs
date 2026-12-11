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

        static ImageSource AppIcon()
        {
            using (var ico = System.Drawing.Icon.ExtractAssociatedIcon(
                System.Reflection.Assembly.GetEntryAssembly().Location))
            {
                if (ico == null) return null;
                var src = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(
                    ico.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                src.Freeze();
                return src;
            }
        }

        /// <summary>Show the single main window (creating it once); safe to call repeatedly.</summary>
        /// <summary>
        /// Watches the process table while the home page is on screen. The list is rebuilt only
        /// when a player starts or stops, so nothing flickers while the user is toggling things.
        /// </summary>
        void StartPlayersWatch()
        {
            if (_playersTick != null) { _playersTick.Start(); return; }
            _playersTick = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
            _playersTick.Tick += delegate
            {
                if (_playersSig == null) return;
                if (!IsVisible || _page != "home") return;
                string sig;
                try { sig = Players.RunningSignature(); } catch { return; }
                if (sig == _playersSig) return;
                _playersSig = sig;
                LyricsService.Log("players changed -> repaint list");
                RebuildAll();
            };
            _playersTick.Start();
        }

        /// <summary>
        /// Refreshes the "this song: x s" line once a second. The value changes when the player
        /// moves to the next song, or when an entry is deleted in 查看已有..., neither of which
        /// goes through this page's own buttons.
        /// </summary>
        void StartSongOffsetWatch()
        {
            if (_songOffTick != null) { _songOffTick.Start(); return; }
            _songOffTick = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _songOffTick.Tick += delegate { RefreshSongNow(); };
            _songOffTick.Start();
        }

        void RefreshSongNow()
        {
            TextBlock label = _songNowLabel;
            if (label == null || !IsVisible || _page != "lyrics") return;
            string s = Strings.F("lbl.songOffNow", SongOffsetLabel());
            if (label.Text != s)
            {
                LyricsService.Log("songnow " + label.Text + " -> " + s);
                label.Text = s;
            }
        }

    }
}
