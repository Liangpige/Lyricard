// ---------------------------------------------------------------------------
// ReactorTargetsWindow.cs
//
/// Lets one reactor row drive several properties at once. Opened from
/// 【律动】 → a row → 触发规则 → 多目标…(the small button under the property pills).
// ---------------------------------------------------------------------------
// Why this exists: the common wish is "the kick should move the card *and* flash it",
// which used to mean two rows with the same band, feel and threshold — and then the
// two rows drift apart the moment one of them is tuned. Here the row keeps one source
// and one feel, and this list only decides how many properties it writes. Units are
// shared by design: an Amount of 6 means 6 px on a card offset and 6 deg on a rotation,
// so a row that mixes "px" and "deg" targets should use small amounts.
//
// The primary target (chosen by the pills behind this window) is listed, ticked and
// disabled: turning it off would leave the row without a home.

using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Amc
{
    public class ReactorTargetsWindow : Window
    {
        static readonly Color Bg = Color.FromRgb(19, 19, 22);
        static readonly Color Hair = Color.FromRgb(42, 42, 48);
        static readonly Color Ink = Color.FromRgb(232, 232, 234);
        static readonly Color Muted = Color.FromRgb(150, 150, 158);

        readonly Reactor _row;
        readonly Config _cfg;
        readonly Action _changed;
        readonly List<string> _ids = new List<string>();
        readonly List<CheckBox> _boxes = new List<CheckBox>();

        ReactorTargetsWindow(Config cfg, Reactor row, Action changed)
        {
            _cfg = cfg;
            _row = row;
            _changed = changed;

            Title = Strings.T("reactor.targets.title");
            Width = 430;
            Height = 520;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            Topmost = true;
            Background = new SolidColorBrush(Bg);
            WindowStartupLocation = WindowStartupLocation.CenterScreen;

            var root = new Border
            {
                BorderBrush = new SolidColorBrush(Hair),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(18, 14, 18, 12)
            };
            var panel = new StackPanel();

            var head = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 0, 0, 6) };
            var title = new TextBlock
            {
                Text = Strings.T("reactor.targets.title"),
                Foreground = new SolidColorBrush(Ink),
                FontSize = 15,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            };
            var close = new TextBlock
            {
                Text = "\u00d7",
                Foreground = new SolidColorBrush(Muted),
                FontSize = 18,
                Margin = new Thickness(10, -2, 0, 0),
                Cursor = Cursors.Hand,
                VerticalAlignment = VerticalAlignment.Center
            };
            // Close on the press: the header's DragMove swallows the mouse-up.
            close.PreviewMouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; Close(); };
            DockPanel.SetDock(close, Dock.Right);
            head.Children.Add(close);
            head.Children.Add(title);
            head.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e) { try { DragMove(); } catch { } };
            panel.Children.Add(head);

            var hint = new TextBlock
            {
                Text = Strings.T("reactor.targets.hint"),
                Foreground = new SolidColorBrush(Muted),
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 8)
            };
            panel.Children.Add(hint);

            var list = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Height = 356
            };
            var box = new StackPanel();
            list.Content = box;
            panel.Children.Add(list);

            HashSet<string> extra = Split(_row.Targets);
            string lastModule = null;
            for (int i = 0; i < ReactorCatalog.All.Length; i++)
            {
                ReactorTarget t = ReactorCatalog.All[i];
                if (!string.Equals(t.Module, lastModule, StringComparison.Ordinal))
                {
                    lastModule = t.Module;
                    var cap = new TextBlock
                    {
                        Text = ModuleLabel(t.Module),
                        Foreground = new SolidColorBrush(Muted),
                        FontSize = 11,
                        Margin = new Thickness(0, i == 0 ? 0 : 10, 0, 2)
                    };
                    box.Children.Add(cap);
                }
                bool primary = string.Equals(t.Id, _row.Target, StringComparison.OrdinalIgnoreCase);
                var cb = new CheckBox
                {
                    Content = Strings.T("reactor.prop." + t.Property) + "  " + t.Id,
                    IsChecked = primary || extra.Contains(t.Id),
                    IsEnabled = !primary,
                    Foreground = new SolidColorBrush(primary ? Muted : Ink),
                    Margin = new Thickness(4, 2, 0, 2)
                };
                _ids.Add(t.Id);
                _boxes.Add(cb);
                box.Children.Add(cb);
            }

            var foot = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 10, 0, 0)
            };
            foot.Children.Add(Small(Strings.T("common.cancel"), delegate { Close(); }));
            foot.Children.Add(Small(Strings.T("common.ok"), delegate { Commit(); }));
            panel.Children.Add(foot);

            root.Child = panel;
            Content = root;

            // Enter accepts, Esc cancels. The pills are plain Borders, so without this the
            // keyboard would have no way to finish the dialog (and a click that activates an
            // inactive window is easy to lose).
            KeyDown += delegate(object s2, KeyEventArgs e)
            {
                if (e.Key == Key.Enter) { e.Handled = true; Commit(); }
                else if (e.Key == Key.Escape) { e.Handled = true; Close(); }
            };
        }

        static FrameworkElement Small(string text, Action click)
        {
            var b = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(20, 255, 255, 255)),
                BorderBrush = new SolidColorBrush(Hair),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(16, 6, 16, 6),
                Margin = new Thickness(8, 0, 0, 0),
                Cursor = Cursors.Hand,
                Child = new TextBlock { Text = text, Foreground = new SolidColorBrush(Ink), FontSize = 12 }
            };
            b.MouseLeftButtonUp += delegate { click(); };
            return b;
        }

        static string ModuleLabel(string module)
        {
            return Strings.T("reactor.mod." + module);
        }

        static HashSet<string> Split(string list)
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrEmpty(list)) return set;
            string[] parts = list.Split(',');
            for (int i = 0; i < parts.Length; i++)
            {
                string p = parts[i].Trim();
                if (p.Length > 0) set.Add(p);
            }
            return set;
        }

        void Commit()
        {
            var keep = new List<string>();
            for (int i = 0; i < _boxes.Count; i++)
            {
                if (_boxes[i].IsChecked == true && !string.Equals(_ids[i], _row.Target, StringComparison.OrdinalIgnoreCase))
                    keep.Add(_ids[i]);
            }
            _row.Targets = string.Join(",", keep.ToArray());
            _cfg.SaveDebounced();
            if (_changed != null) _changed();
            Close();
        }

        public static void Open(Window owner, Config cfg, Reactor row, Action changed)
        {
            var w = new ReactorTargetsWindow(cfg, row, changed);
            if (owner != null) w.Owner = owner;
            w.ShowDialog();
        }
    }
}
