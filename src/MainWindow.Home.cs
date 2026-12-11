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

        bool IsBoundKey(string key)
        {
            return _cfg.BoundPlayers != null && _cfg.BoundPlayers.Contains(key);
        }

        void SetBound(string key, bool on)
        {
            if (_cfg.BoundPlayers == null) _cfg.BoundPlayers = new System.Collections.Generic.List<string>();
            _cfg.BoundConfigured = true;
            bool has = _cfg.BoundPlayers.Contains(key);
            if (on && !has) _cfg.BoundPlayers.Add(key);
            if (!on && has) _cfg.BoundPlayers.Remove(key);
            _cfg.Save();
            Players.ApplyBindings(_cfg);
            LyricsService.Log("bind " + (on ? "+" : "-") + key + " -> " + _cfg.BoundPlayers.Count);
            RebuildAll();
        }

        static string DisplayBound(string b)
        {
            if (b.StartsWith(Players.AumidPrefix, StringComparison.Ordinal))
                return Players.DisplayName(b.Substring(Players.AumidPrefix.Length));
            if (b.StartsWith(Players.ExePrefix, StringComparison.Ordinal))
                return b.Substring(Players.ExePrefix.Length);
            return b;
        }

        /// <summary>Index of the stored wheel mode; unknown values fall back to scaling.</summary>
        int WheelIndex()
        {
            int i = Array.IndexOf(WheelModes, _cfg.WheelAction);
            return i < 0 ? 0 : i;
        }

        UIElement HomePage()
        {
            var box = new StackPanel();

            // language: the same three states the tray/menu expose
            box.Children.Add(Section(Strings.T("page.home.language")));
            box.Children.Add(Segmented(new string[]
                {
                    Strings.T("lang.auto"), Strings.T("lang.zh"), Strings.T("lang.en")
                }, _cfg.Lang, delegate(int idx)
                {
                    _cfg.Lang = idx;
                    _cfg.Save();
                    Strings.Resolve(idx);
                    _card.Relang();
                    RebuildAll();
                }));

            // startup
            box.Children.Add(Section(Strings.T("page.home.startup")));
            box.Children.Add(Row(Strings.T("page.home.autostart"),
                Toggle(AutoStart.IsEnabled(), delegate(bool v)
                {
                    _cfg.AutoStart = v;
                    AutoStart.Set(v);
                    _cfg.Save();
                    RebuildAll();
                })));
            box.Children.Add(Hint(Strings.T("page.home.autostart.hint")));

            // a CEF player can hand us the page's own progress bar; offer to start it that way
            string[] cefKeys = BoundCefKeys();
            if (cefKeys.Length > 0) box.Children.Add(CefCard(cefKeys));

            // players: only what the user ticked here may drive the card
            box.Children.Add(Section(Strings.T("page.home.players")));

            System.Collections.Generic.List<string> unknown;
            var detected = Players.Detect(SmtcService.SessionAumids, out unknown);
            if (Players.LearnedDirty) { Players.LearnedDirty = false; _cfg.Save(); }
            _playersSig = Players.RunningSignature();
            // The list shows every built-in player, installed or not, so it no longer changes
            // shape behind the user's back (a not-installed entry is dimmed and inert). Only
            // detection decides whether the switch works.
            var seen = new System.Collections.Generic.Dictionary<string, DetectedPlayer>();
            for (int i = 0; i < detected.Count; i++)
                seen[detected[i].Info.Key] = detected[i];
            int shown = 0;
            for (int i = 0; i < Players.Known.Length; i++)
            {
                var info = Players.Known[i];
                DetectedPlayer d;
                seen.TryGetValue(info.Key, out d);
                bool usable = d != null && (d.Installed || d.Running);
                shown++;
                string status = !usable ? Strings.T("page.home.players.missing")
                               : d.Running ? Strings.T("page.home.players.running")
                                           : Strings.T("page.home.players.installed");
                string key = info.Key;
                box.Children.Add(Row(info.Name + "  ·  " + status,
                    Toggle(IsBoundKey(key), delegate(bool v) { SetBound(key, v); }, usable),
                    !usable));
            }
            // custom bindings the user added earlier (aumid: / exe:)
            for (int i = 0; i < _cfg.BoundPlayers.Count; i++)
            {
                string b = _cfg.BoundPlayers[i];
                if (Players.ByKey(b) != null) continue;
                shown++;
                box.Children.Add(Row(DisplayBound(b) + "  ·  " + Strings.T("page.home.players.custom"),
                    Toggle(true, delegate(bool v) { SetBound(b, v); })));
            }
            if (shown == 0) box.Children.Add(Hint(Strings.T("page.home.players.none")));

            var pbtns = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 8) };
            pbtns.Children.Add(Pill(Strings.T("page.home.players.rescan"), delegate
            {
                Players.Refresh();
                RebuildAll();
            }, false));
            var addPill = Pill(_showOthers ? Strings.T("page.home.players.hide")
                                           : Strings.T("page.home.players.add"), delegate
            {
                _showOthers = !_showOthers;
                RebuildAll();
            }, false);
            addPill.Margin = new Thickness(6, 0, 0, 0);
            pbtns.Children.Add(addPill);
            box.Children.Add(pbtns);

            if (_showOthers)
            {
                for (int i = 0; i < unknown.Count; i++)
                {
                    string aumid = unknown[i];
                    string key = Players.AumidPrefix + aumid;
                    box.Children.Add(Row(Players.DisplayName(aumid),
                        Toggle(IsBoundKey(key), delegate(bool v) { SetBound(key, v); })));
                }
                var exeRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 10) };
                var boxExe = new TextBox
                {
                    Width = 190,
                    Height = 26,
                    FontSize = 12,
                    Padding = new Thickness(6, 3, 6, 3),
                    Foreground = new SolidColorBrush(TextMain),
                    Background = new SolidColorBrush(Color.FromArgb(255, 28, 28, 32)),
                    BorderBrush = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)),
                    BorderThickness = new Thickness(1),
                    CaretBrush = new SolidColorBrush(TextMain),
                    ToolTip = Strings.T("page.home.players.exe")
                };
                exeRow.Children.Add(boxExe);
                var addExe = Pill("+", delegate
                {
                    string v = (boxExe.Text ?? "").Trim().ToLowerInvariant();
                    if (v.Length == 0) return;
                    if (v.IndexOf('.') < 0) v += ".exe";
                    SetBound(Players.ExePrefix + v, true);
                    boxExe.Text = "";
                }, false);
                addExe.Margin = new Thickness(6, 0, 0, 0);
                exeRow.Children.Add(addExe);
                box.Children.Add(exeRow);
            }

            box.Children.Add(Hint(Strings.T("page.home.players.hint")));

            return box;
        }

        /// <summary>Small grey paragraph used for explanations under a control.</summary>
        /// <summary>Every ticked player whose UI is a Chromium page (only those can expose CDP).</summary>
        string[] BoundCefKeys()
        {
            var list = new List<string>();
            for (int i = 0; i < Players.Known.Length; i++)
            {
                string k = Players.Known[i].Key;
                if (PlayerLaunch.IsCef(k) && IsBoundKey(k)) list.Add(k);
            }
            return list.ToArray();
        }

        /// <summary>One card on the home page: one button per Chromium player, each with its own port.</summary>
        UIElement CefCard(string[] keys)
        {
            var box = new StackPanel();
            box.Children.Add(Section(Strings.T("page.home.cef")));
            box.Children.Add(Hint(Strings.T("cef.hint")));
            for (int i = 0; i < keys.Length; i++)
            {
                string key = keys[i];
                int port = PlayerLaunch.PortFor(key);
                bool on = _cfg.CdpProgress && _cfg.CdpPort == port;
                var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 6) };
                string keyCopy = key;
                row.Children.Add(Pill(Strings.F("cef.start", PlayerLaunch.NameFor(key)), delegate { StartCef(keyCopy); }, !on));
                string state = on ? Strings.T("cef.state.on") : Strings.T("cef.state.off");
                var lbl = Label(state, 12, on ? TextMain : TextDim, FontWeights.Normal);
                lbl.Margin = new Thickness(10, 0, 0, 0);
                row.Children.Add(lbl);
                box.Children.Add(row);
            }
            return box;
        }

        void StartCef(string key)
        {
            int port = PlayerLaunch.PortFor(key);
            string name = PlayerLaunch.NameFor(key);

            if (PlayerLaunch.PortAlive(port))
            {
                EnableCef(key, port, true);
                return;
            }

            if (PlayerLaunch.IsRunning(key))
            {
                var answer = MessageBox.Show(this,
                    Strings.F("cef.needClose", name),
                    Strings.T("cef.title"), MessageBoxButton.YesNo, MessageBoxImage.Question);
                if (answer != MessageBoxResult.Yes) return;
                string why;
                if (!PlayerLaunch.Close(key, 6000, out why))
                {
                    MessageBox.Show(this, Strings.F("cef.closeFail", name), Strings.T("cef.title"),
                        MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                Thread.Sleep(700);
            }

            string detail;
            if (!PlayerLaunch.Launch(key, out detail))
            {
                MessageBox.Show(this, Strings.F("cef.launchFail", detail), Strings.T("cef.title"),
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (!PlayerLaunch.WaitReady(port, 10000))
            {
                MessageBox.Show(this, Strings.F("cef.portFail", port.ToString()), Strings.T("cef.title"),
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            EnableCef(key, port, false);
        }

        /// <summary>Turn the reader on only after it produced real readings; otherwise put the switch back.</summary>
        void EnableCef(string key, int port, bool alreadyOpen)
        {
            string name = PlayerLaunch.NameFor(key);
            var worker = new Thread(delegate()
            {
                string detail;
                bool ok = PlayerLaunch.Verify(port, out detail);
                LyricServiceLog("cef start " + key + " port=" + port + " already=" + (alreadyOpen ? "1" : "0") + " verify=" + (ok ? "1" : "0") + " " + detail);
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    if (ok)
                    {
                        _cfg.CdpProgress = true;
                        _cfg.CdpPort = port;
                        _cfg.Save();
                        CdpBridge.Enabled = true;
                        CdpBridge.Apply();
                        if (!alreadyOpen)
                        {
                            int folded = PlayerLaunch.Minimize(key);
                            LyricServiceLog("cef minimize " + key + " windows=" + folded);
                        }
                        RebuildAll();
                    }
                    else
                    {
                        CdpBridge.Enabled = false;
                        CdpBridge.Apply();
                        if (_cfg.CdpProgress)
                        {
                            _cfg.CdpProgress = false;
                            _cfg.Save();
                        }
                        RebuildAll();
                        MessageBox.Show(this, Strings.F("cef.verifyFail", name), Strings.T("cef.title"),
                            MessageBoxButton.OK, MessageBoxImage.Warning);
                    }
                }));
            });
            worker.IsBackground = true;
            worker.Start();
        }

        static void LyricServiceLog(string text)
        {
            LyricsService.Log(text);
        }

        /// <summary>Home page order: off, everything, buttons only.</summary>
        int ClickThroughIndex()
        {
            string m = _cfg.ClickThroughMode;
            for (int i = 0; i < ClickThroughModes.Length; i++) if (ClickThroughModes[i] == m) return i;
            return 0;
        }

    }
}
