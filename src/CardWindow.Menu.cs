// ---------------------------------------------------------------------------
// CardWindow.cs
//
/// The desktop card itself: one always-on-top, click-through-where-empty window that
/// paints the artwork, the single lyric line, the progress bar and the three transport
/// buttons. Also owns the right-click menu, the drag/scale gestures and the idle states.
// ---------------------------------------------------------------------------
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using WinForms = System.Windows.Forms;

namespace Amc
{
    public partial class CardWindow : Window
    {
        // ---------------- context menu ----------------

        ContextMenu BuildMenu()
        {
            // Deliberately short: the card menu is the quick path (open the main page, fix the
            // lyrics, nudge timing, lock, quit). Everything cosmetic lives in the main page.
            var m = new ContextMenu();
            m.Items.Add(Item(Strings.T("menu.main"), delegate { OpenMainPage(); }));
            m.Items.Add(new Separator());
            m.Items.Add(Item(Strings.T("menu.refetch"), delegate { Refetch(); }));
            m.Items.Add(Item(Strings.T("menu.switchSrc"), delegate
            {
                // one-shot: ask the service to ignore the source that produced the current doc
                LyricsService.SkipSource = (_doc != null) ? _doc.Source : "";
                Refetch();
            }));
            m.Items.Add(Item(Strings.T("menu.pickLyric"), delegate { OpenCandidates(); }));
            m.Items.Add(new Separator());
            // With per-song tuning on these two items act on the current song only, so their
            // labels have to say so; the text is re-synced in Opened because the menu is built
            // once per process and the switch can change from the settings page later.
            var miEarly = Item(Strings.T("menu.lyricEarly"), delegate { NudgeOffset(0.1); });
            var miRatherLate = Item(Strings.T("menu.lyricLate"), delegate { NudgeOffset(-0.1); });
            m.Items.Add(miEarly);
            m.Items.Add(miRatherLate);
            m.Items.Add(new Separator());
            // MenuTheme swaps in its own MenuItem template and that template has no submenu popup,
            // so a nested MenuItem can never open (2026-11-29: 交互穿透 was unreachable from the
            // card while the tray and the settings page worked). Keep this group flat: one greyed
            // header row plus three checkable rows, all direct children of the menu.
            var ctHead = new MenuItem { Header = Strings.T("menu.clickthrough"), IsEnabled = false };
            m.Items.Add(ctHead);
            var ctItems = new System.Collections.Generic.List<MenuItem>();
            Action<string, string> addCt = delegate(string mode, string label)
            {
                var mi = new MenuItem { Header = label, IsCheckable = true, IsChecked = _cfg.ClickThroughMode == mode, Tag = mode };
                string m2 = mode;
                mi.Click += delegate { SetClickThrough(m2); foreach (var x in ctItems) x.IsChecked = (x == mi); };
                ctItems.Add(mi);
                m.Items.Add(mi);
            };
            addCt("off", Strings.T("ct.off"));
            addCt("full", Strings.T("ct.full"));
            addCt("transport", Strings.T("ct.transport"));
            m.Items.Add(new Separator());
            m.Items.Add(Item(Strings.T("menu.close"), delegate { Quit(); }));
            m.Items.Add(new Separator());
            var cancelItem = Item(Strings.T("menu.cancel"), null);
            cancelItem.Click += delegate { m.IsOpen = false; };
            m.Items.Add(cancelItem);
            MenuTheme.Apply(m);
            m.Opened += delegate
            {
                // While the menu is open the 1.5s topmost re-check must stand down, otherwise
                // it lifts the card above the menu's own popup window.
                _menuOpen = true;
                miEarly.Header = Strings.T(_cfg.SongOffsetOn ? "menu.thisEarly" : "menu.lyricEarly");
                miRatherLate.Header = Strings.T(_cfg.SongOffsetOn ? "menu.thisLate" : "menu.lyricLate");
                // The menu is built once per process (BuildMenu runs at construction and on a
                // language change), so re-sync the tick marks from the live config - otherwise the
                // tick stays where the last click put it even after the tray or the settings page
                // changed the mode (2026-11-29).
                foreach (var x in ctItems) x.IsChecked = string.Equals((string)x.Tag, _cfg.ClickThroughMode, StringComparison.Ordinal);
                // Measure the menu live inside the predicate: at Opened time the popup has not
                // been laid out yet (ActualWidth is the 208px MinWidth), so a rect captured once
                // would mark every click as "outside" and the hook would swallow it - menu items
                // would never fire.
                // This window is WS_EX_NOACTIVATE, so the popup never gets mouse capture and
                // WPF will not close it on an outside click by itself - a low level hook does it.
                // The hook must measure the *popup root*, not the ContextMenu: m.ActualHeight
                // reports 627 while the rendered menu is ~700 tall, which made real item clicks
                // look like outside clicks (they were then swallowed).
                try
                {
                    Native.BeginOutsideClickWatch(
                        delegate(int x, int y)
                        {
                            try
                            {
                                PresentationSource src = PresentationSource.FromVisual(m);
                                FrameworkElement root = (src != null) ? (src.RootVisual as FrameworkElement) : null;
                                if (root == null) return true;
                                Point p = root.PointToScreen(new Point(0, 0));
                                double left = p.X, top = p.Y;
                                double right = p.X + root.ActualWidth, bottom = p.Y + root.ActualHeight;
                                // The custom template draws taller than the popup reports, so grow the
                                // rect by the real item bounds - otherwise lower items read as "outside".
                                foreach (object o in m.Items)
                                {
                                    var fe = o as FrameworkElement;
                                    if (fe == null || !fe.IsVisible || fe.ActualHeight <= 0) continue;
                                    Point b = fe.PointToScreen(new Point(fe.ActualWidth, fe.ActualHeight));
                                    if (b.X > right) right = b.X;
                                    if (b.Y > bottom) bottom = b.Y;
                                }
                                if (right - left < 20 || bottom - top < 20) return true;
                                return x >= left && x <= right && y >= top && y <= bottom;
                            }
                            catch { return true; }
                        },
                        delegate { m.IsOpen = false; });
                }
                catch { }
            };
            // A menu is its own topmost popup; once it closes the card can end up behind the
            // window the user clicked from, so put it back on top right away.
            m.Closed += delegate
            {
                Native.EndOutsideClickWatch();
                _menuOpen = false;
                Native.BringToTop(_hwnd);
            };
            return m;
        }

        static MenuItem Item(string text, Action act)
        {
            var mi = new MenuItem { Header = text };
            if (act != null) mi.Click += delegate { act(); };
            return mi;
        }

        /// <summary>
        /// Show the ranked candidates for the current track and let the user override the pick.
        /// Searching is a network round-trip, so the window opens immediately with a "searching"
        /// line and fills itself from a worker thread.
        /// </summary>
        public void OpenCandidates()
        {
            Snapshot np = _smtc.Current;
            LyricsService.Log("picker requested title=" + (np == null ? "null" : np.Title) + " artist=" + (np == null ? "" : np.Artist));
            if (np == null || string.IsNullOrEmpty(np.Title)) return;
            string t = np.Title;
            string a = np.Artist;
            double d = np.Dur.TotalSeconds;
            string sub = string.IsNullOrEmpty(a) ? t : t + " — " + a;

            CandidateWindow win;
            try
            {
                win = new CandidateWindow(Strings.T("menu.pickLyric"), sub);
            }
            catch (Exception ex)
            {
                LyricsService.Log("picker ctor fail " + ex.GetType().Name + ": " + ex.Message);
                return;
            }
            win.Pick = delegate(LyricChoice ch)
            {
                var doc = _lyr.Fetch(ch, t, a, d);
                if (doc == null || doc.Lines == null || doc.Lines.Count < 3) return;
                _doc = doc;
                _lineIdx = -1;
                _lineText = "";
                _lineShownIdx = -1;
                UpdateLyric();
                LyricsService.Log("lyric picker chose " + ch.Source + " " + doc.Matched);
            };
            try
            {
                win.Show();
                win.Activate();
                LyricsService.Log("picker shown");
            }
            catch (Exception ex)
            {
                LyricsService.Log("picker show fail " + ex.GetType().Name + ": " + ex.Message);
                return;
            }

            var worker = new System.Threading.Thread(delegate()
            {
                List<LyricChoice> list = null;
                try { list = _lyr.Candidates(t, a, d); }
                catch (Exception ex) { LyricsService.Log("cand fail " + ex.GetType().Name); }
                Dispatcher.BeginInvoke(new Action(delegate { win.SetCandidates(list); }));
            });
            worker.IsBackground = true;
            worker.Start();
        }

        public void UserToggle()
        {
            _suppressed = !_suppressed;
            if (_suppressed)
            {
                HideAnimated();
            }
            else
            {
                var np = _smtc.Current;
                if (np != null && np.Has) ShowAnimated();
            }
        }

        public void Quit()
        {
            RememberPosition();
            _cfg.FlushSave();   // a debounced save may still be waiting; write it before shutdown
            // Fade the card out first, then shut down: a window that vanishes instantly reads
            // as a crash, not as "quit".
            var seq = ++_visSeq;
            LyricsService.Log("quit: fade start");
            AnimateCard(0.0, 0.0, 0.988, 90, null);
            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
            t.Tick += delegate
            {
                t.Stop();
                if (seq != _visSeq) return;
                LyricsService.Log("quit: shutdown");
                Application.Current.Shutdown();
            };
            t.Start();
        }
    }
}
