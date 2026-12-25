// ---------------------------------------------------------------------------
// CandidateWindow.cs
//
// The manual lyric picker: every candidate the searchers returned, with the match
// score that the matcher used, so a poor match can be overridden in one click.
//
// Kept as a floating trigger sheet in the studio's paper-and-ink language. It is
// opened from the card (which is topmost), so this window is Topmost too. The
// score is shown twice: as a quiet number and as a three-step hue band, which is
// enough to read at a glance without turning the list into a traffic light.
// ---------------------------------------------------------------------------
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Amc
{
    /// <summary>The manual lyric picker. Pick is called before the sheet closes.</summary>
    public class CandidateWindow : Window
    {
        readonly StackPanel _list = new StackPanel();
        readonly TextBlock _status = new TextBlock();
        public Action<LyricChoice> Pick;

        public CandidateWindow(string title, string subtitle)
        {
            Title = title;
            Width = 520;
            Height = 398;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            Topmost = true;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;

            var shell = new Grid { Margin = new Thickness(14) };
            var root = new Border
            {
                Background = StudioKit.B(StudioPalette.Surface),
                BorderBrush = StudioKit.B(StudioPalette.LineStrong),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(18),
                Padding = new Thickness(24, 19, 24, 18)
            };
            shell.Children.Add(root);
            Content = shell;

            var panel = new StackPanel();
            root.Child = panel;

            DockPanel head = StudioKit.DialogHeader(this, "LYRIC CANDIDATES", title, delegate { Close(); });
            head.Margin = new Thickness(0, 0, 0, 4);
            panel.Children.Add(head);

            TextBlock sub = StudioKit.Label(subtitle ?? "", 11.2, StudioPalette.Muted, FontWeights.Normal);
            sub.Margin = new Thickness(1, 0, 8, 0);
            sub.TextTrimming = TextTrimming.CharacterEllipsis;
            panel.Children.Add(sub);
            _status.Text = Strings.T("cand.loading");
            _status.FontSize = 10.5;
            _status.Foreground = StudioKit.B(StudioPalette.Brass);
            _status.Margin = new Thickness(1, 6, 0, 0);
            _status.TextTrimming = TextTrimming.CharacterEllipsis;
            panel.Children.Add(_status);
            panel.Children.Add(new Border { Height = 1, Background = StudioKit.B(StudioPalette.Line), Margin = new Thickness(0, 11, 0, 10) });

            FrameworkElement listHost;
            _list.Margin = new Thickness(0, 0, 10, 0);
            UiKit.Scroll(UiTheme.Light(), _list, StudioPalette.Surface, out listHost);
            listHost.Height = 210;
            panel.Children.Add(listHost);

            KeyDown += delegate(object s, KeyEventArgs e) { if (e.Key == Key.Escape) Close(); };
        }

        public void SetCandidates(List<LyricChoice> list)
        {
            _list.Children.Clear();
            if (list == null || list.Count == 0)
            {
                _status.Text = Strings.T("cand.empty");
                return;
            }
            _status.Text = Strings.F("cand.count", list.Count);
            foreach (LyricChoice c in list) _list.Children.Add(Row(c));
        }

        UIElement Row(LyricChoice c)
        {
            var bg = new SolidColorBrush(StudioPalette.SurfaceAlt);
            var row = new Border
            {
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(11, 8, 12, 8),
                Margin = new Thickness(0, 0, 2, 6),
                Background = bg,
                BorderBrush = StudioKit.B(StudioPalette.Line),
                BorderThickness = new Thickness(1),
                Cursor = Cursors.Hand
            };
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            int pct = (int)Math.Round(c.Score * 100);
            Color band = c.Score >= 0.88 ? StudioPalette.Teal : StudioPalette.Brass;
            Color bandBg = c.Score >= 0.88 ? StudioPalette.TealSoft : StudioPalette.GoldSoft;
            if (c.Score < 0.70) { band = StudioPalette.Danger; bandBg = StudioPalette.DangerSoft; }
            var badge = new Border
            {
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(8, 3, 8, 3),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 11, 0),
                Background = StudioKit.B(bandBg),
                Child = StudioKit.Label(pct.ToString(CultureInfo.InvariantCulture) + "%", 10.6, band, FontWeights.SemiBold)
            };
            g.Children.Add(badge);

            var text = new StackPanel();
            TextBlock t = StudioKit.Label(c.Title ?? "", 12.2, StudioPalette.Ink, FontWeights.Medium);
            t.TextTrimming = TextTrimming.CharacterEllipsis;
            text.Children.Add(t);
            string sub = (string.IsNullOrEmpty(c.Artist) ? Strings.T("cand.unknownArtist") : c.Artist)
                + "  ·  " + Fmt(c.Dur) + "  ·  " + (c.Source ?? "").ToUpperInvariant();
            TextBlock st = StudioKit.Label(sub, 10.4, StudioPalette.Muted, FontWeights.Normal);
            st.Margin = new Thickness(0, 2, 0, 0);
            st.TextTrimming = TextTrimming.CharacterEllipsis;
            text.Children.Add(st);
            Grid.SetColumn(text, 1);
            g.Children.Add(text);
            row.Child = g;

            row.MouseEnter += delegate { UiMotion.Color(bg, StudioPalette.SurfaceHover, 120); };
            row.MouseLeave += delegate { UiMotion.Color(bg, StudioPalette.SurfaceAlt, 160); };
            row.MouseLeftButtonUp += delegate
            {
                if (Pick != null) Pick(c);
                Close();
            };
            return row;
        }

        static string Fmt(double seconds)
        {
            if (seconds <= 1) return "--:--";
            int s = (int)Math.Round(seconds);
            return (s / 60).ToString(CultureInfo.InvariantCulture) + ":" + (s % 60).ToString("00", CultureInfo.InvariantCulture);
        }
    }
}
