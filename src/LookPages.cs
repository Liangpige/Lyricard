// ---------------------------------------------------------------------------
// LookPages.cs
//
// The studio index strip. Appearance is ten stops and Settings is two; each stop
// is still its own page. This file only owns the quiet text tabs above the page.
// ---------------------------------------------------------------------------
using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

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

        /// <summary>One quiet text tab. Hover and selection only change its wash and ink.</summary>
        sealed class RailRow
        {
            public Border Item;
            public TextBlock Text;
            public SolidColorBrush Bg;
            public SolidColorBrush Fg;
        }

        // Derived on every read: a static readonly snapshot would keep the first palette's
        // transparent colour after the control room switches themes and rebuilds this rail.
        static Color RailClear
        {
            get { return Color.FromArgb(0, StudioPalette.Paper.R, StudioPalette.Paper.G, StudioPalette.Paper.B); }
        }

        /// <summary>
        /// Builds a single, adaptive row of plain text tabs. Ten stops fit on one line on
        /// Appearance without numbers, chips or a fixed grid; a missing translation can still
        /// wrap naturally instead of being clipped.
        /// </summary>
        void BuildRail()
        {
            _railItems.Clear();
            _railSelected = -1;
            // Only the first index of a visit fades in. Switching stops keeps the strip still
            // and only moves the ink, avoiding a twitch on every click.
            bool fresh = _railFresh;
            _railFresh = false;

            var rail = new WrapPanel { Orientation = Orientation.Horizontal };
            string[] stops = RailStops;
            for (int index = 0; index < stops.Length; index++)
            {
                string key = stops[index];
                var row = new RailRow();
                row.Bg = new SolidColorBrush(RailClear);
                row.Fg = new SolidColorBrush(StudioPalette.Muted);

                var text = StudioKit.Label(Strings.T(key), 11.4, StudioPalette.Muted, FontWeights.SemiBold);
                text.Foreground = row.Fg;
                text.VerticalAlignment = VerticalAlignment.Center;
                row.Text = text;

                var item = new Border
                {
                    Height = 28,
                    Padding = new Thickness(11, 0, 11, 0),
                    Margin = new Thickness(0, 0, 2, 4),
                    CornerRadius = new CornerRadius(8),
                    Background = row.Bg,
                    Child = text,
                    Cursor = Cursors.Hand,
                    Focusable = false
                };
                row.Item = item;

                int at = index;
                item.MouseEnter += delegate
                {
                    if (at == _railSelected) return;
                    UiMotion.Color(row.Bg, StudioPalette.SurfaceAlt, _kit.MotionFast);
                    UiMotion.Color(row.Fg, StudioPalette.Ink, _kit.MotionFast);
                };
                item.MouseLeave += delegate
                {
                    if (at == _railSelected) return;
                    UiMotion.Color(row.Bg, RailClear, _kit.MotionBase);
                    UiMotion.Color(row.Fg, StudioPalette.Muted, _kit.MotionBase);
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
                    UiMotion.Enter(item, _kit.MotionBase + 60, 0, at * 16);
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

        /// <summary>Selects a tab with a quiet wash and ink change; no colourful pill or nudge.</summary>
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
                Color bg = on ? StudioPalette.SurfaceAlt : RailClear;
                Color fg = on ? StudioPalette.Ink : StudioPalette.Muted;
                if (instant)
                {
                    row.Bg.BeginAnimation(SolidColorBrush.ColorProperty, null);
                    row.Fg.BeginAnimation(SolidColorBrush.ColorProperty, null);
                    row.Bg.Color = bg;
                    row.Fg.Color = fg;
                }
                else
                {
                    UiMotion.Color(row.Bg, bg, _kit.MotionBase);
                    UiMotion.Color(row.Fg, fg, _kit.MotionBase);
                }
            }
        }
    }
}
