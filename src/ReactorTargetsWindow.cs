// ---------------------------------------------------------------------------
// ReactorTargetsWindow.cs
//
// Lets one reactor row drive several properties at once. Opened from
// 【律动】 → a row → 触发规则 → 多目标… (the small button under the property pills).
//
// Why this exists: the common wish is "the kick should move the card *and* flash it",
// which used to mean two rows with the same band, feel and threshold — and then the
// two rows drift apart the moment one of them is tuned. Here the row keeps one source
// and one feel, and this list only decides how many properties it writes. Units are
// shared by design: an Amount of 6 means 6 px on a card offset and 6 deg on a rotation,
// so a row that mixes "px" and "deg" targets should use small amounts.
//
// The primary target (chosen by the pills behind this window) is listed, ticked and
// disabled: turning it off would leave the row without a home.
//
// The sheet is drawn with StudioKit rather than native CheckBoxes: a printed
// trigger-routing slip with small square ticks, so it belongs to the light studio.
// ---------------------------------------------------------------------------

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
        sealed class TargetItem
        {
            public string Id = "";
            public bool On;
            public bool Primary;
            public Border Tick;
            public TextBlock Check;
        }

        readonly Reactor _row;
        readonly Config _cfg;
        readonly Action _changed;
        readonly List<TargetItem> _items = new List<TargetItem>();

        ReactorTargetsWindow(Config cfg, Reactor row, Action changed)
        {
            _cfg = cfg;
            _row = row;
            _changed = changed;

            Title = Strings.T("reactor.targets.title");
            Width = 480;
            Height = 620;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            AllowsTransparency = true;
            ShowInTaskbar = false;
            Topmost = true;
            Background = Brushes.Transparent;
            UseLayoutRounding = true;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;

            var shell = new Grid { Margin = new Thickness(14) };
            var root = new Border
            {
                Background = StudioKit.B(StudioPalette.Surface),
                BorderBrush = StudioKit.B(StudioPalette.LineStrong),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(18),
                Padding = new Thickness(24, 19, 24, 20)
            };
            shell.Children.Add(root);
            var panel = new StackPanel();

            DockPanel head = StudioKit.DialogHeader(this, "TRIGGER ROUTING", Strings.T("reactor.targets.title"), delegate { Close(); });
            head.Margin = new Thickness(0, 0, 0, 11);
            panel.Children.Add(head);

            TextBlock hint = StudioKit.Hint(Strings.T("reactor.targets.hint"));
            hint.Margin = new Thickness(0, 0, 6, 12);
            panel.Children.Add(hint);
            panel.Children.Add(new Border { Height = 1, Background = StudioKit.B(StudioPalette.Line), Margin = new Thickness(0, 0, 0, 8) });

            FrameworkElement listHost;
            var list = UiKit.Scroll(UiTheme.Light(), new StackPanel(), StudioPalette.Surface, out listHost);
            listHost.Height = 384;
            var box = (StackPanel)list.Content;
            box.Margin = new Thickness(0, 0, 10, 0);
            panel.Children.Add(listHost);

            string lastModule = null;
            for (int i = 0; i < ReactorCatalog.All.Length; i++)
            {
                ReactorTarget t = ReactorCatalog.All[i];
                if (!string.Equals(t.Module, lastModule, StringComparison.Ordinal))
                {
                    lastModule = t.Module;
                    TextBlock cap = StudioKit.Overline(ModuleLabel(t.Module), StudioPalette.Brass);
                    cap.Margin = new Thickness(2, i == 0 ? 2 : 13, 0, 6);
                    box.Children.Add(cap);
                }

                bool primary = string.Equals(t.Id, _row.Target, StringComparison.OrdinalIgnoreCase);
                var item = new TargetItem { Id = t.Id, On = primary, Primary = primary };
                var bg = new SolidColorBrush(primary ? StudioPalette.TealSoft : StudioPalette.SurfaceAlt);
                var tickBg = new SolidColorBrush(StudioPalette.Teal);
                item.Check = new TextBlock
                {
                    Text = "\u2713", FontSize = 10.5, FontWeight = FontWeights.Bold,
                    Foreground = StudioKit.B(StudioPalette.OnAccent),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Visibility = primary ? Visibility.Visible : Visibility.Collapsed
                };
                item.Tick = new Border
                {
                    Width = 17, Height = 17, CornerRadius = new CornerRadius(5),
                    Background = tickBg, BorderBrush = StudioKit.B(StudioPalette.Teal),
                    BorderThickness = new Thickness(1.2), Child = item.Check,
                    VerticalAlignment = VerticalAlignment.Center
                };
                if (!primary)
                {
                    item.Tick.Background = StudioKit.B(StudioPalette.Surface);
                    item.Tick.BorderBrush = StudioKit.B(StudioPalette.LineStrong);
                }

                var optionRow = new Border
                {
                    CornerRadius = new CornerRadius(11),
                    Background = bg,
                    BorderBrush = StudioKit.B(primary ? StudioPalette.LineStrong : StudioPalette.Line),
                    BorderThickness = new Thickness(1),
                    Padding = new Thickness(11, 8, 12, 8),
                    Margin = new Thickness(0, 0, 2, 6),
                    Cursor = primary ? Cursors.Arrow : Cursors.Hand
                };
                var line = new Grid();
                line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                line.ColumnDefinitions.Add(new ColumnDefinition());
                line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                item.Tick.Margin = new Thickness(0, 0, 10, 0);
                line.Children.Add(item.Tick);
                TextBlock prop = StudioKit.Label(Strings.T("reactor.prop." + t.Property), 12.2,
                    primary ? StudioPalette.Muted : StudioPalette.Ink, primary ? FontWeights.Normal : FontWeights.Medium);
                prop.VerticalAlignment = VerticalAlignment.Center;
                prop.TextTrimming = TextTrimming.CharacterEllipsis;
                Grid.SetColumn(prop, 1);
                line.Children.Add(prop);
                TextBlock id = StudioKit.Label(t.Id, 10.2, StudioPalette.Faint, FontWeights.Normal, "Consolas, Segoe UI");
                id.VerticalAlignment = VerticalAlignment.Center;
                id.Margin = new Thickness(8, 0, 0, 0);
                Grid.SetColumn(id, 2);
                line.Children.Add(id);
                optionRow.Child = line;

                if (!primary)
                {
                    TargetItem captured = item;
                    optionRow.MouseEnter += delegate { UiMotion.Color(bg, StudioPalette.PaperDeep, 130); };
                    optionRow.MouseLeave += delegate { UiMotion.Color(bg, StudioPalette.SurfaceAlt, 170); };
                    optionRow.MouseLeftButtonUp += delegate
                    {
                        captured.On = !captured.On;
                        captured.Check.Visibility = captured.On ? Visibility.Visible : Visibility.Collapsed;
                        if (captured.On)
                        {
                            captured.Tick.Background = tickBg;
                            captured.Tick.BorderBrush = StudioKit.B(StudioPalette.Teal);
                        }
                        else
                        {
                            captured.Tick.Background = StudioKit.B(StudioPalette.Surface);
                            captured.Tick.BorderBrush = StudioKit.B(StudioPalette.LineStrong);
                        }
                    };
                }
                else
                {
                    optionRow.Opacity = 0.82;
                    optionRow.ToolTip = Strings.T("reactor.targets.primary");
                }
                _items.Add(item);
                box.Children.Add(optionRow);
            }

            var foot = new Grid { Margin = new Thickness(0, 13, 0, 0) };
            foot.ColumnDefinitions.Add(new ColumnDefinition());
            foot.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            TextBlock note = StudioKit.Hint("Esc \u00b7 " + Strings.T("common.cancel") + "    Enter \u00b7 " + Strings.T("common.ok"));
            note.VerticalAlignment = VerticalAlignment.Center;
            foot.Children.Add(note);
            var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            Border cancel = StudioKit.Button(Strings.T("common.cancel"), delegate { Close(); }, "soft");
            cancel.Margin = new Thickness(0, 0, 8, 0);
            actions.Children.Add(cancel);
            actions.Children.Add(StudioKit.Button(Strings.T("common.ok"), delegate { Commit(); }, "primary"));
            Grid.SetColumn(actions, 1);
            foot.Children.Add(actions);
            panel.Children.Add(foot);

            root.Child = panel;
            Content = shell;

            // Enter accepts, Esc cancels. The rows are plain Borders, so without this the
            // keyboard would have no way to finish the dialog.
            KeyDown += delegate(object s2, KeyEventArgs e)
            {
                if (e.Key == Key.Enter) { e.Handled = true; Commit(); }
                else if (e.Key == Key.Escape) { e.Handled = true; Close(); }
            };
        }

        static string ModuleLabel(string module)
        {
            return Strings.T("reactor.mod." + module);
        }

        void Commit()
        {
            var keep = new List<string>();
            for (int i = 0; i < _items.Count; i++)
            {
                TargetItem it = _items[i];
                if (it.On && !string.Equals(it.Id, _row.Target, StringComparison.OrdinalIgnoreCase))
                    keep.Add(it.Id);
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
