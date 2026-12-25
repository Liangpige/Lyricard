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
            Width = 500;
            Height = 620;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            Topmost = true;
            AllowsTransparency = true;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = Brushes.Transparent;
            UseLayoutRounding = true;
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
            var shell = new Grid { Margin = new Thickness(14) };
            var frame = new Border
            {
                Background = StudioKit.B(StudioPalette.Surface),
                BorderBrush = StudioKit.B(StudioPalette.LineStrong),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(18),
                Padding = new Thickness(24, 19, 24, 22)
            };
            shell.Children.Add(frame);
            var root = new Grid();
            frame.Child = root;
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            DockPanel head = StudioKit.DialogHeader(this, "TYPE LIBRARY", Strings.T("font.title"), delegate { Close(); });
            head.Margin = new Thickness(0, 0, 0, 14);
            Grid.SetRow(head, 0);
            root.Children.Add(head);

            _search.Text = "";
            _search.Height = 36;
            _search.Padding = new Thickness(0, 0, 0, 0);
            _search.FontSize = 12.5;
            _search.Foreground = StudioKit.B(StudioPalette.Ink);
            _search.Background = Brushes.Transparent;
            _search.BorderBrush = Brushes.Transparent;
            _search.BorderThickness = new Thickness(0);
            _search.CaretBrush = StudioKit.B(StudioPalette.Teal);
            _search.ToolTip = Strings.T("font.search");
            var placeholder = StudioKit.Label(Strings.T("font.search"), 12.5, StudioPalette.Faint, FontWeights.Normal);
            placeholder.Margin = new Thickness(12, 0, 0, 0);
            placeholder.IsHitTestVisible = false;
            var searchWrap = new Border
            {
                Height = 38, CornerRadius = new CornerRadius(11),
                Background = StudioKit.B(StudioPalette.SurfaceAlt),
                BorderBrush = StudioKit.B(StudioPalette.Line),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(11, 0, 11, 0),
                Margin = new Thickness(0, 0, 0, 14)
            };
            var searchLayer = new Grid();
            searchLayer.Children.Add(_search);
            searchLayer.Children.Add(placeholder);
            searchWrap.Child = searchLayer;
            _search.GotFocus += delegate { searchWrap.BorderBrush = StudioKit.B(StudioPalette.Teal); };
            _search.LostFocus += delegate { searchWrap.BorderBrush = StudioKit.B(StudioPalette.Line); };
            _search.TextChanged += delegate
            {
                placeholder.Visibility = string.IsNullOrEmpty(_search.Text) ? Visibility.Visible : Visibility.Collapsed;
                Fill();
            };
            Grid.SetRow(searchWrap, 1);
            root.Children.Add(searchWrap);

            FrameworkElement scrollHost;
            _list.Margin = new Thickness(0, 0, 10, 0);
            UiKit.Scroll(UiTheme.Light(), _list, StudioPalette.Surface, out scrollHost);
            var host = new Grid();
            host.Children.Add(scrollHost);
            _empty.Text = Strings.T("font.empty");
            _empty.FontSize = 12;
            _empty.Foreground = StudioKit.B(StudioPalette.Faint);
            _empty.Margin = new Thickness(2, 12, 0, 0);
            _empty.Visibility = Visibility.Collapsed;
            host.Children.Add(_empty);
            Grid.SetRow(host, 2);
            root.Children.Add(host);

            var hint = new TextBlock
            {
                Text = Strings.T("font.hint"),
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 17,
                LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
                Margin = new Thickness(0, 12, 0, 0),
                Foreground = StudioKit.B(StudioPalette.Faint)
            };
            Grid.SetRow(hint, 3);
            root.Children.Add(hint);

            Fill();
            return shell;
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
                Height = 44,
                Margin = new Thickness(0, 0, 2, 6),
                CornerRadius = new CornerRadius(11),
                Background = StudioKit.B(selected ? StudioPalette.TealSoft : StudioPalette.SurfaceAlt),
                BorderBrush = StudioKit.B(selected ? StudioPalette.Teal : StudioPalette.Line),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(12, 0, 12, 0),
                Cursor = Cursors.Hand
            };
            if (!selected)
            {
                var bg = new SolidColorBrush(StudioPalette.SurfaceAlt);
                border.Background = bg;
                border.MouseEnter += delegate { UiMotion.Color(bg, StudioPalette.PaperDeep, 140); border.BorderBrush = StudioKit.B(StudioPalette.LineStrong); };
                border.MouseLeave += delegate { UiMotion.Color(bg, StudioPalette.SurfaceAlt, 180); border.BorderBrush = StudioKit.B(StudioPalette.Line); };
            }
            var line = new DockPanel { LastChildFill = true };
            var name = new TextBlock
            {
                Text = def ? Strings.T("font.default") : it.Display,
                FontSize = 15,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Foreground = StudioKit.B(StudioPalette.Ink)
            };
            name.FontFamily = def ? new FontFamily("Microsoft YaHei UI") : it.Family;
            var sample = new TextBlock
            {
                Text = "Lyricard 浮声 123",
                FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(12, 0, 0, 0),
                Foreground = StudioKit.B(selected ? StudioPalette.Teal : StudioPalette.Faint)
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
