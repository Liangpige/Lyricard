// ---------------------------------------------------------------------------
// MainWindow.Home.cs
//
// The first page is a quiet working surface: two plain preference rows, optional
// debug-launch tooling, and the compact two-column player matrix. Nothing sits
// inside a decorative card and no heading is larger than the controls need.
// ---------------------------------------------------------------------------
using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Threading;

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
            if (_cfg.BoundPlayers == null) _cfg.BoundPlayers = new List<string>();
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

        /// <summary>One label/control line, shared by the simple home preferences.</summary>
        Border HomeLine(string label, UIElement control)
        {
            var row = new Grid { MinHeight = 32 };
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.Children.Add(StudioKit.Label(label, 12.1, StudioPalette.Ink, FontWeights.Medium));
            FrameworkElement element = control as FrameworkElement;
            if (element != null) element.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(control, 1);
            row.Children.Add(control);
            return new Border { Child = row, Padding = new Thickness(0, 2, 0, 2) };
        }

        Border HomeLanguageCard()
        {
            var p = new StackPanel();
            var seg = Segmented(new string[]
                {
                    Strings.T("lang.auto"), Strings.T("lang.zh"), Strings.T("lang.en")
                }, _cfg.Lang, delegate(int idx)
                {
                    _cfg.Lang = idx;
                    _cfg.Save();
                    Strings.Resolve(idx);
                    _card.Relang();
                    RebuildAll();
                });
            p.Children.Add(HomeLine(Strings.T("page.home.language"), seg));
            return new Border { Child = p };
        }

        Border HomeStartupCard()
        {
            var p = new StackPanel();
            var sw = Toggle(AutoStart.IsEnabled(), delegate(bool v)
            {
                _cfg.AutoStart = v;
                AutoStart.Set(v);
                _cfg.Save();
                RebuildAll();
            });
            p.Children.Add(HomeLine(Strings.T("page.home.autostart"), sw));
            var h = StudioKit.Hint(Strings.T("page.home.autostart.hint"));
            h.Margin = new Thickness(0, 2, 0, 0);
            p.Children.Add(h);
            return new Border { Child = p };
        }

        // ---- player matrix ---------------------------------------------------------------
        FrameworkElement PlayerCell(string name, string status, Color dotColor, bool usable, bool on, Action<bool> set, bool muted)
        {
            var g = new Grid { Height = 43, VerticalAlignment = VerticalAlignment.Center };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var dot = new Border
            {
                Width = 7, Height = 7, CornerRadius = new CornerRadius(4),
                Background = StudioKit.B(dotColor), VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 10, 0), Opacity = usable ? 1.0 : 0.55
            };
            Grid.SetColumn(dot, 0);
            g.Children.Add(dot);
            var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var n = StudioKit.Label(name, 11.7, (usable && !muted) ? StudioPalette.Ink : StudioPalette.Faint, FontWeights.SemiBold);
            var s = StudioKit.Label(status, 9.6, usable ? dotColor : StudioPalette.Faint, FontWeights.Normal);
            s.Margin = new Thickness(0, 1, 0, 0);
            s.Opacity = usable ? 0.95 : 0.78;
            words.Children.Add(n);
            words.Children.Add(s);
            Grid.SetColumn(words, 1);
            g.Children.Add(words);
            UIElement sw = Toggle(on, set, usable);
            if (muted && sw is UIElement) ((FrameworkElement)sw).Opacity = 0.75;
            Grid.SetColumn(sw, 2);
            g.Children.Add(sw);
            return g;
        }

        UIElement HomePlayersCard()
        {
            var stack = new StackPanel();
            var head = new Grid();
            head.ColumnDefinitions.Add(new ColumnDefinition());
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var titleRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            titleRow.Children.Add(StudioKit.Label(Strings.T("page.home.players"), 12.6, StudioPalette.Ink, FontWeights.SemiBold));
            Grid.SetColumn(titleRow, 0);
            head.Children.Add(titleRow);
            var tools = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var rescan = StudioKit.Button(Strings.T("page.home.players.rescan"), delegate
            {
                Players.Refresh();
                RebuildAll();
            }, "ghost", true);
            rescan.Margin = new Thickness(0, 0, 6, 0);
            tools.Children.Add(rescan);
            var add = StudioKit.Button(_showOthers ? Strings.T("page.home.players.hide")
                                                     : Strings.T("page.home.players.add"), delegate
            {
                _showOthers = !_showOthers;
                RebuildAll();
            }, "ghost", true);
            tools.Children.Add(add);
            Grid.SetColumn(tools, 1);
            head.Children.Add(tools);
            stack.Children.Add(head);

            List<string> unknown;
            var detected = Players.Detect(SmtcService.SessionAumids, out unknown);
            if (Players.LearnedDirty) { Players.LearnedDirty = false; _cfg.Save(); }
            _playersSig = Players.RunningSignature();
            var seen = new Dictionary<string, DetectedPlayer>();
            for (int i = 0; i < detected.Count; i++) seen[detected[i].Info.Key] = detected[i];

            var entries = new List<FrameworkElement>();
            for (int i = 0; i < Players.Known.Length; i++)
            {
                var info = Players.Known[i];
                DetectedPlayer d;
                seen.TryGetValue(info.Key, out d);
                bool usable = d != null && (d.Installed || d.Running);
                string status = !usable ? Strings.T("page.home.players.missing")
                               : d.Running ? Strings.T("page.home.players.running")
                                           : Strings.T("page.home.players.installed");
                Color dotColor = !usable ? StudioPalette.LineStrong
                               : d.Running ? StudioPalette.Success : StudioPalette.Faint;
                string key = info.Key;
                entries.Add(PlayerCell(info.Name, status, dotColor, usable, IsBoundKey(key),
                    delegate(bool v) { SetBound(key, v); }, false));
            }
            for (int i = 0; i < _cfg.BoundPlayers.Count; i++)
            {
                string b = _cfg.BoundPlayers[i];
                if (Players.ByKey(b) != null) continue;
                string bb = b;
                entries.Add(PlayerCell(DisplayBound(b), Strings.T("page.home.players.custom"), StudioPalette.Brass, true, true,
                    delegate(bool v) { SetBound(bb, v); }, false));
            }

            var grid = new Grid { Margin = new Thickness(0, 9, 0, 0) };
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            int rows = (entries.Count + 1) / 2;
            for (int r = 0; r < rows; r++) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            for (int i = 0; i < entries.Count; i++)
            {
                FrameworkElement e = entries[i];
                e.Margin = (i % 2 == 0) ? new Thickness(0, 0, 12, 0) : new Thickness(12, 0, 0, 0);
                Grid.SetRow(e, i / 2);
                Grid.SetColumn(e, i % 2);
                grid.Children.Add(e);
            }
            if (entries.Count > 0) stack.Children.Add(grid);
            else
            {
                var none = StudioKit.Hint(Strings.T("page.home.players.none"));
                none.Margin = new Thickness(0, 8, 0, 0);
                stack.Children.Add(none);
            }

            if (_showOthers)
            {
                var sep = new Border { Height = 1, Background = StudioKit.B(StudioPalette.Line), Margin = new Thickness(0, 11, 0, 11) };
                stack.Children.Add(sep);
                for (int i = 0; i < unknown.Count; i++)
                {
                    string aumid = unknown[i];
                    string key = Players.AumidPrefix + aumid;
                    stack.Children.Add(Row(Players.DisplayName(aumid),
                        Toggle(IsBoundKey(key), delegate(bool v) { SetBound(key, v); })));
                }
                var exeRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 2) };
                var boxExe = new TextBox
                {
                    Width = 220,
                    Height = 32,
                    FontSize = 11.6,
                    FontFamily = new FontFamily(StudioPalette.UiFont),
                    Padding = new Thickness(10, 5, 10, 5),
                    Foreground = new SolidColorBrush(StudioPalette.Ink),
                    Background = new SolidColorBrush(StudioPalette.SurfaceAlt),
                    BorderBrush = new SolidColorBrush(StudioPalette.Line),
                    BorderThickness = new Thickness(1),
                    CaretBrush = new SolidColorBrush(StudioPalette.Ink),
                    ToolTip = Strings.T("page.home.players.exe")
                };
                exeRow.Children.Add(boxExe);
                var addExe = StudioKit.Button("+", delegate
                {
                    string v = (boxExe.Text ?? "").Trim().ToLowerInvariant();
                    if (v.Length == 0) return;
                    if (v.IndexOf('.') < 0) v += ".exe";
                    SetBound(Players.ExePrefix + v, true);
                    boxExe.Text = "";
                }, "soft");
                addExe.Margin = new Thickness(6, 0, 0, 0);
                addExe.Padding = new Thickness(0);
                addExe.Width = 34;
                exeRow.Children.Add(addExe);
                stack.Children.Add(exeRow);
            }

            var hint = StudioKit.Hint(Strings.T("page.home.players.hint"));
            hint.Margin = new Thickness(0, 8, 0, 0);
            stack.Children.Add(hint);
            return stack;
        }

        UIElement HomePage()
        {
            var root = new StackPanel();
            root.Children.Add(HomeLanguageCard());
            root.Children.Add(new Border { Height = 1, Background = StudioKit.B(StudioPalette.Line), Margin = new Thickness(0, 9, 0, 9) });
            root.Children.Add(HomeStartupCard());

            string[] cefKeys = BoundCefKeys();
            if (cefKeys.Length > 0)
            {
                var cef = CefCard(cefKeys);
                FrameworkElement cefElement = cef as FrameworkElement;
                if (cefElement != null) cefElement.Margin = new Thickness(0, 16, 0, 0);
                root.Children.Add(cef);
            }
            var gap = new Border { Height = 1, Background = StudioKit.B(StudioPalette.Line), Margin = new Thickness(0, 20, 0, 16) };
            root.Children.Add(gap);
            root.Children.Add(HomePlayersCard());
            return root;
        }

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

        /// <summary>Debug-launch helper as a quiet inline section, no enclosing card.</summary>
        UIElement CefCard(string[] keys)
        {
            var box = new StackPanel();
            box.Children.Add(StudioKit.Heading(Strings.T("page.home.cef")));
            var hint = StudioKit.Hint(Strings.T("cef.hint"));
            hint.Margin = new Thickness(0, 0, 0, 8);
            box.Children.Add(hint);
            for (int i = 0; i < keys.Length; i++)
            {
                string key = keys[i];
                int port = PlayerLaunch.PortFor(key);
                bool on = _cfg.CdpProgress && _cfg.CdpPort == port;
                var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, i == keys.Length - 1 ? 0 : 7) };
                string keyCopy = key;
                var go = StudioKit.Button(Strings.F("cef.start", PlayerLaunch.NameFor(key)), delegate { StartCef(keyCopy); }, on ? "soft" : "dark");
                row.Children.Add(go);
                var dot = new Border
                {
                    Width = 6, Height = 6, CornerRadius = new CornerRadius(3),
                    Background = StudioKit.B(on ? StudioPalette.Teal : StudioPalette.Faint),
                    VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(11, 0, 6, 0)
                };
                row.Children.Add(dot);
                string state = on ? Strings.T("cef.state.on") : Strings.T("cef.state.off");
                row.Children.Add(StudioKit.Label(state, 10.8, on ? StudioPalette.Teal : StudioPalette.Muted, FontWeights.SemiBold));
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
