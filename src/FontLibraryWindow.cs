// ---------------------------------------------------------------------------
// FontLibraryWindow.cs
//
// The font picker: every installed family, each row drawn in its own face, plus a
// "default" row that means "leave the card's built-in font alone". The window knows
// nothing about which config key it edits -- it hands back the canonical family
// name (or "" for default).
// ---------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Markup;

namespace Amc
{
    public class FontLibraryWindow : Window
    {
        sealed class Item
        {
            public string Canonical = "";
            public string Display = "";
            public FontFamily Family;
        }

        static List<Item> _cache;

        readonly Action<string> _pick;
        readonly string _current;
        readonly TextBox _search = new TextBox();
        readonly StackPanel _list = new StackPanel();
        readonly TextBlock _empty = new TextBlock();

        FontLibraryWindow(string current, Action<string> pick)
        {
            _pick = pick;
            _current = current ?? "";
            Title = Strings.T("font.title");
            Width = 460;
            Height = 560;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            Topmost = true;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = new SolidColorBrush(Color.FromRgb(19, 19, 22));
            Content = Build();
            KeyDown += delegate(object s, KeyEventArgs e) { if (e.Key == Key.Escape) Close(); };
        }

        public static void Open(string current, Action<string> pick)
        {
            LyricsService.Log("font library open current=" + (string.IsNullOrEmpty(current) ? "(default)" : current));
            try
            {
                var w = new FontLibraryWindow(current, pick);
                Window owner = Application.Current.MainWindow;
                if (owner != null && owner.IsLoaded && owner.IsVisible) w.Owner = owner;
                w.ShowDialog();
                LyricsService.Log("font library closed");
            }
            catch (Exception ex) { LyricsService.Log("font library failed: " + ex); }
        }

        public static string DisplayName(string canonical)
        {
            if (string.IsNullOrEmpty(canonical)) return Strings.T("font.default");
            List<Item> all = All();
            for (int i = 0; i < all.Count; i++)
                if (string.Equals(all[i].Canonical, canonical, StringComparison.OrdinalIgnoreCase)) return all[i].Display;
            return canonical;
        }

        static List<Item> All()
        {
            if (_cache != null) return _cache;
            var list = new List<Item>();
            CultureInfo ui = CultureInfo.CurrentUICulture;
            foreach (FontFamily f in Fonts.SystemFontFamilies)
            {
                string canonical = f.Source ?? "";
                if (canonical.Length == 0) continue;
                string display = canonical;
                try
                {
                    LanguageSpecificStringDictionary names = f.FamilyNames;
                    XmlLanguage lang = XmlLanguage.GetLanguage(ui.IetfLanguageTag);
                    XmlLanguage en = XmlLanguage.GetLanguage("en-US");
                    if (names.ContainsKey(lang)) display = names[lang];
                    else if (names.ContainsKey(en)) display = names[en];
                }
                catch { }
                list.Add(new Item { Canonical = canonical, Display = display, Family = f });
            }
            list.Sort(delegate(Item a, Item b) { return string.Compare(a.Display, b.Display, StringComparison.CurrentCultureIgnoreCase); });
            _cache = list;
            return list;
        }

        UIElement Build()
        {
            var root = new Grid { Margin = new Thickness(18, 14, 18, 16) };
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var head = new DockPanel();
            head.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                if (e.ButtonState == MouseButtonState.Pressed) { try { DragMove(); } catch { } }
            };
            var title = new TextBlock
            {
                Text = Strings.T("font.title"),
                FontSize = 15,
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(Color.FromRgb(242, 243, 245)),
                VerticalAlignment = VerticalAlignment.Center
            };
            var close = new Border
            {
                Width = 26, Height = 26,
                CornerRadius = new CornerRadius(7),
                Background = new SolidColorBrush(Color.FromArgb(20, 255, 255, 255)),
                Child = new TextBlock
                {
                    Text = "\u00d7", FontSize = 15, Foreground = new SolidColorBrush(Color.FromRgb(210, 213, 218)),
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
                }
            };
            // The header's DragMove captures the mouse on press, so a close that waits for the
            // Up event never fires; take the press in the tunnel phase like ColorLibraryWindow.
            close.PreviewMouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                Close();
            };
            DockPanel.SetDock(close, Dock.Right);
            head.Children.Add(close);
            head.Children.Add(title);
            Grid.SetRow(head, 0);
            root.Children.Add(head);

            _search.Text = "";
            _search.Height = 32;
            _search.Margin = new Thickness(0, 12, 0, 12);
            _search.Padding = new Thickness(10, 0, 10, 0);
            _search.FontSize = 12.5;
            _search.Foreground = new SolidColorBrush(Color.FromRgb(232, 234, 238));
            _search.Background = new SolidColorBrush(Color.FromArgb(18, 255, 255, 255));
            _search.BorderBrush = new SolidColorBrush(Color.FromArgb(34, 255, 255, 255));
            _search.BorderThickness = new Thickness(1);
            _search.CaretBrush = Brushes.White;
            _search.ToolTip = Strings.T("font.search");
            _search.TextChanged += delegate { Fill(); };
            Grid.SetRow(_search, 1);
            root.Children.Add(_search);

            var scroll = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Content = _list
            };
            var host = new Grid();
            host.Children.Add(scroll);
            _empty.Text = Strings.T("font.empty");
            _empty.FontSize = 12;
            _empty.Foreground = new SolidColorBrush(Color.FromArgb(150, 255, 255, 255));
            _empty.Margin = new Thickness(2, 8, 0, 0);
            _empty.Visibility = Visibility.Collapsed;
            host.Children.Add(_empty);
            Grid.SetRow(host, 2);
            root.Children.Add(host);

            var hint = new TextBlock
            {
                Text = Strings.T("font.hint"),
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 10, 0, 0),
                Foreground = new SolidColorBrush(Color.FromArgb(135, 255, 255, 255))
            };
            Grid.SetRow(hint, 3);
            root.Children.Add(hint);

            Fill();
            return root;
        }

        void Fill()
        {
            if (_list == null) return;
            _list.Children.Clear();
            string q = (_search.Text ?? "").Trim();
            bool any = false;

            if (q.Length == 0)
            {
                _list.Children.Add(Row(null));
                any = true;
            }

            List<Item> all = All();
            for (int i = 0; i < all.Count; i++)
            {
                Item it = all[i];
                if (q.Length > 0
                    && it.Display.IndexOf(q, StringComparison.CurrentCultureIgnoreCase) < 0
                    && it.Canonical.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0) continue;
                _list.Children.Add(Row(it));
                any = true;
            }
            _empty.Visibility = any ? Visibility.Collapsed : Visibility.Visible;
        }

        Border Row(Item it)
        {
            bool def = it == null;
            bool selected = def ? _current.Length == 0 : string.Equals(_current, it.Canonical, StringComparison.OrdinalIgnoreCase);
            var border = new Border
            {
                Height = 42,
                Margin = new Thickness(0, 0, 0, 4),
                CornerRadius = new CornerRadius(7),
                Background = new SolidColorBrush(selected ? Color.FromArgb(32, 255, 255, 255) : Color.FromArgb(10, 255, 255, 255)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(selected ? (byte)90 : (byte)16, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(10, 0, 10, 0)
            };
            var line = new DockPanel { LastChildFill = true };
            var name = new TextBlock
            {
                Text = def ? Strings.T("font.default") : it.Display,
                FontSize = 15,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Foreground = new SolidColorBrush(Color.FromRgb(235, 237, 240))
            };
            name.FontFamily = def ? new FontFamily("Microsoft YaHei UI") : it.Family;
            var sample = new TextBlock
            {
                Text = "Lyricard 浮声 123",
                FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(12, 0, 0, 0),
                Foreground = new SolidColorBrush(Color.FromArgb(140, 255, 255, 255))
            };
            sample.FontFamily = def ? new FontFamily("Microsoft YaHei UI") : it.Family;
            DockPanel.SetDock(sample, Dock.Right);
            line.Children.Add(sample);
            line.Children.Add(name);
            border.Child = line;
            border.MouseLeftButtonUp += delegate
            {
                string pick = def ? "" : it.Canonical;
                try { _pick(pick); } catch { }
                Close();
            };
            return border;
        }
    }
}
