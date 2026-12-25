// ---------------------------------------------------------------------------
// LookPages.cs
//
// The studio index strip. Appearance is ten stops and Settings is two; each stop
// is still its own page, built by the LookPages.* and SettingsPage partials.
// This file only owns the editorial tab strip that sits above the paper sheet.
// ---------------------------------------------------------------------------
using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Amc
{
    public partial class MainWindow
    {
        /// <summary>The appearance tab's stops, in the order the user listed them.</summary>
        static readonly string[] RailOrder =
        {
            "rail.board", "rail.card", "rail.title", "rail.artist", "rail.lyrics",
            "sec.bar", "rail.buttons", "sec.spectrum", "rail.art", "rail.preset"
        };

        /// <summary>The settings tab's stops: how the app behaves, then the optional extras.</summary>
        static readonly string[] SettingsRailOrder =
        {
            "sec.general", "sec.compat"
        };

        /// <summary>Stops of the tab on screen, and the stop it currently shows.</summary>
        string[] RailStops { get { return _page == "look" ? RailOrder : SettingsRailOrder; } }
        string RailStop { get { return _page == "look" ? _lookPage : _settingsPage; } }

        static readonly int[] WeightSteps = { 300, 400, 500, 600, 700 };

        /// <summary>One stop in the index: a numbered paper chip with its own animated ink.</summary>
        sealed class RailRow
        {
            public Border Item;
            public TextBlock Text;
            public TextBlock Number;
            public SolidColorBrush Bg;
            public SolidColorBrush Fg;
            public SolidColorBrush Num;
            public TranslateTransform Nudge;
        }

        // Derived on every read: a static readonly snapshot would keep the first palette's
        // transparent colour after the control room switches themes and rebuilds this rail.
        static Color RailClear
        {
            get { return Color.FromArgb(0, StudioPalette.Paper.R, StudioPalette.Paper.G, StudioPalette.Paper.B); }
        }

        static string RailIndexLabel(int index)
        {
            return (index + 1).ToString("00", System.Globalization.CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// Builds the studio's horizontal index. Five chips per row make a calm, book-like
        /// two-line contents strip on Appearance; Settings has only two chips. It replaces the
        /// old 106-DIP dark side list. The strip now sits on the ink-green gallery wall.
        /// </summary>
        void BuildRail()
        {
            _railItems.Clear();
            _railSelected = -1;
            // Only the first index of a visit is laid down. Switching stops keeps the strip
            // still and only moves the ink, avoiding a twitch on every click.
            bool fresh = _railFresh;
            _railFresh = false;

            var rail = new WrapPanel { Orientation = Orientation.Horizontal, Width = 500 };
            string[] stops = RailStops;
            for (int index = 0; index < stops.Length; index++)
            {
                string key = stops[index];
                var row = new RailRow();
                row.Bg = new SolidColorBrush(RailClear);
                row.Fg = new SolidColorBrush(StudioPalette.Muted);
                row.Num = new SolidColorBrush(StudioPalette.Faint);
                row.Nudge = new TranslateTransform(0, 0);

                var item = new Border
                {
                    Width = 94,
                    Height = 30,
                    Margin = new Thickness(0, 0, 6, 6),
                    CornerRadius = new CornerRadius(9),
                    BorderThickness = new Thickness(1),
                    BorderBrush = new SolidColorBrush(Color.FromArgb(0, StudioPalette.Line.R, StudioPalette.Line.G, StudioPalette.Line.B)),
                    Background = row.Bg,
                    Cursor = Cursors.Hand,
                    Focusable = false
                };

                // A tiny serif index gives the strip the same editorial cadence as the
                // page overlines, without competing with the selected stop's name.
                var text = StudioKit.Label(Strings.T(key), 11.4, StudioPalette.Muted, FontWeights.SemiBold);
                text.Foreground = row.Fg;
                text.VerticalAlignment = VerticalAlignment.Center;
                text.Margin = new Thickness(0, 0, 0, 0);
                text.RenderTransform = row.Nudge;

                var number = StudioKit.Label(RailIndexLabel(index), 8.5, StudioPalette.Faint, FontWeights.Bold, "Georgia");
                number.FontStyle = FontStyles.Italic;
                number.VerticalAlignment = VerticalAlignment.Center;
                number.Margin = new Thickness(0, 0, 7, 0);
                number.RenderTransform = row.Nudge;
                number.Foreground = row.Num;
                number.Opacity = 0.75;

                var line = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(11, 0, 7, 0)
                };
                line.Children.Add(number);
                line.Children.Add(text);
                item.Child = line;
                row.Item = item;
                row.Text = text;
                row.Number = number;

                int at = index;
                item.MouseEnter += delegate
                {
                    if (at == _railSelected) return;
                    UiMotion.Color(row.Bg, StudioPalette.SurfaceAlt, _kit.MotionFast);
                    UiMotion.Color(row.Fg, StudioPalette.Ink, _kit.MotionFast);
                    UiMotion.Color(row.Num, StudioPalette.Muted, _kit.MotionFast);
                    UiMotion.Opacity(number, 1.0, _kit.MotionFast);
                };
                item.MouseLeave += delegate
                {
                    if (at == _railSelected) return;
                    UiMotion.Color(row.Bg, RailClear, _kit.MotionBase);
                    UiMotion.Color(row.Fg, StudioPalette.Muted, _kit.MotionBase);
                    UiMotion.Color(row.Num, StudioPalette.Faint, _kit.MotionBase);
                    UiMotion.Opacity(number, 0.75, _kit.MotionBase);
                };
                item.PreviewMouseLeftButtonDown += delegate { if (at != _railSelected) UiMotion.Opacity(item, 0.76, 70); };
                item.PreviewMouseLeftButtonUp += delegate { UiMotion.Opacity(item, 1.0, 150); };
                item.MouseLeftButtonUp += delegate
                {
                    if (RailStop == key) return;
                    if (_page == "look") _lookPage = key;
                    else _settingsPage = key;
                    _railSelected = -1;
                    _scrollTopOnce = true;
                    _pageSwitch = true;
                    RebuildAll();
                };

                _railItems.Add(row);
                rail.Children.Add(item);

                if (fresh)
                {
                    item.Opacity = 0;
                    row.Nudge.X = -6;
                    UiMotion.Enter(item, _kit.MotionBase + 80, 0, at * 20);
                    UiMotion.Slide(row.Nudge, 0, 0, _kit.MotionBase + 80, UiMotion.Out, at * 20);
                }
            }
            _railHost.Content = rail;
            UpdateRailSelection(fresh);
        }

        /// <summary>Highlights the stop whose page is on screen.</summary>
        void UpdateRailSelection()
        {
            UpdateRailSelection(false);
        }

        /// <summary>Paints the selected chip. <paramref name="instant"/> is used while the index
        /// is first laid down, so the stagger owns the entrance without a second fade fighting it.</summary>
        void UpdateRailSelection(bool instant)
        {
            if (_railHost == null || _railItems.Count == 0) return;
            if (_lookPage == "color") return;
            string[] stops = RailStops;
            string active = RailStop;
            int best = 0;
            for (int i = 0; i < stops.Length && i < _railItems.Count; i++)
                if (stops[i] == active) { best = i; break; }
            if (best == _railSelected) return;
            _railSelected = best;
            for (int i = 0; i < _railItems.Count; i++)
            {
                bool on = i == best;
                RailRow row = _railItems[i];
                Color bg = on ? StudioPalette.TealFill : RailClear;
                Color fg = on ? StudioPalette.OnAccent : StudioPalette.Muted;
                Color num = on ? StudioPalette.Gold : StudioPalette.Faint;
                if (instant)
                {
                    row.Bg.BeginAnimation(SolidColorBrush.ColorProperty, null);
                    row.Fg.BeginAnimation(SolidColorBrush.ColorProperty, null);
                    row.Num.BeginAnimation(SolidColorBrush.ColorProperty, null);
                    row.Bg.Color = bg;
                    row.Fg.Color = fg;
                    row.Num.Color = num;
                    row.Number.Opacity = on ? 1.0 : 0.75;
                    row.Nudge.X = on ? 1.5 : 0.0;
                }
                else
                {
                    // Ink washes across the selected chip and its name settles a hair to the
                    // right: the highlight follows the click instead of teleporting.
                    UiMotion.Color(row.Bg, bg, _kit.MotionBase);
                    UiMotion.Color(row.Fg, fg, _kit.MotionBase);
                    UiMotion.Opacity(row.Number, on ? 1.0 : 0.75, _kit.MotionBase);
                    UiMotion.Color(row.Num, num, _kit.MotionBase);
                    UiMotion.Slide(row.Nudge, on ? 1.5 : 0.0, 0, _kit.MotionBase);
                }
            }
        }
    }
}
