// ---------------------------------------------------------------------------
// MotionPage.Card.cs  ·  reactor cards, chips and the folded row shell.
// ---------------------------------------------------------------------------
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Amc
{
    public partial class MainWindow
    {
        UIElement AddReactorRow()
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            var add = StudioKit.Button(Strings.T("motion.add"), delegate
            {
                if (_cfg.Reactors.Count >= 12) return;
                Reactor r = Reactor.Create("cover/offset");
                r.Open = true;
                r.SecTrigger = true;
                _cfg.Reactors.Add(r);
                _cfg.SaveDebounced();
                LyricsService.Log("reactor add target=" + r.Target);
                RebuildAll();
            }, "dark");
            row.Children.Add(add);
            TextBlock note = Hint(Strings.T(_cfg.Reactors.Count >= 12 ? "motion.max" : "motion.addHint"));
            note.Margin = new Thickness(12, 0, 0, 0);
            note.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(note);
            return new Border
            {
                CornerRadius = new CornerRadius(12),
                Background = StudioKit.B(StudioPalette.SurfaceAlt),
                BorderBrush = StudioKit.B(StudioPalette.Line),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(12, 9, 12, 9),
                Margin = new Thickness(0, 0, 0, 12),
                Child = row
            };
        }

        // ---- presets ------------------------------------------------------

        UIElement MotionPresetCard()
        {
            var box = new StackPanel();
            box.Children.Add(MotionCaption("motion.preset"));
            TextBlock hint = Hint(Strings.T("motion.presetHint"));
            hint.Margin = new Thickness(0, 0, 0, 8);
            box.Children.Add(hint);

            var saveRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
            var nameBox = new TextBox
            {
                Width = 180,
                Height = 30,
                FontSize = 12,
                Padding = new Thickness(0),
                Foreground = StudioKit.B(StudioPalette.Ink),
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                CaretBrush = StudioKit.B(StudioPalette.Teal),
                SelectionBrush = StudioKit.B(StudioPalette.TealSoft),
                VerticalContentAlignment = VerticalAlignment.Center,
                ToolTip = Strings.T("motion.presetName")
            };
            var namePlaceholder = StudioKit.Label(Strings.T("motion.presetName"), 11.5, StudioPalette.Faint, FontWeights.Normal);
            namePlaceholder.Margin = new Thickness(1, 0, 0, 0);
            namePlaceholder.VerticalAlignment = VerticalAlignment.Center;
            namePlaceholder.IsHitTestVisible = false;
            var nameLayer = new Grid();
            nameLayer.Children.Add(nameBox);
            nameLayer.Children.Add(namePlaceholder);
            var nameFrame = new Border
            {
                Width = 202, Height = 34, CornerRadius = new CornerRadius(10),
                Background = StudioKit.B(StudioPalette.SurfaceAlt),
                BorderBrush = StudioKit.B(StudioPalette.Line),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(11, 0, 11, 0),
                Child = nameLayer
            };
            nameBox.GotFocus += delegate { nameFrame.BorderBrush = StudioKit.B(StudioPalette.Teal); };
            nameBox.LostFocus += delegate { nameFrame.BorderBrush = StudioKit.B(StudioPalette.Line); };
            nameBox.TextChanged += delegate
            {
                namePlaceholder.Visibility = string.IsNullOrEmpty(nameBox.Text) ? Visibility.Visible : Visibility.Collapsed;
            };
            saveRow.Children.Add(nameFrame);
            var save = StudioKit.Button(Strings.T("motion.save"), delegate
            {
                string nm = nameBox.Text == null ? "" : nameBox.Text.Trim();
                if (nm.Length == 0) nm = Strings.F("motion.defaultName", _cfg.MotionPresets.Count + 1);
                if (nm.Length > 14) nm = nm.Substring(0, 14);
                if (_cfg.MotionPresets.Count >= 10) _cfg.MotionPresets.RemoveAt(0);
                _cfg.MotionPresets.Add(_cfg.CaptureMotion(nm));
                _cfg.SaveDebounced();
                RebuildAll();
            }, "primary", true);
            save.Margin = new Thickness(8, 0, 0, 0);
            saveRow.Children.Add(save);
            box.Children.Add(saveRow);

            var chips = new WrapPanel();
            if (_cfg.MotionPresets.Count == 0) chips.Children.Add(Hint(Strings.T("motion.presetEmpty")));
            else
                for (int i = 0; i < _cfg.MotionPresets.Count; i++) chips.Children.Add(MotionChip(_cfg.MotionPresets[i]));
            box.Children.Add(chips);
            return MotionBox(box);
        }

        UIElement MotionChip(Config.MotionPreset preset)
        {
            // Same chip as the appearance presets: the name and the cross are one rounded
            // surface, and the cross is the only part that deletes.
            var kc = UiKit.Chip(_kit, preset.Name, delegate
            {
                _cfg.MotionPresets.Remove(preset);
                _cfg.SaveDebounced();
                RebuildAll();
            });
            kc.MouseLeftButtonUp += delegate
            {
                _cfg.ApplyMotionPreset(preset);
                _cfg.SaveDebounced();
                RebuildAll();
            };
            kc.Margin = new Thickness(0, 0, 6, 6);
            return kc;
        }

        // ---- one reactor ---------------------------------------------------

        FrameworkElement ReactorCard(int idx)
        {
            Reactor r = _cfg.Reactors[idx];
            ReactorTarget t = ReactorCatalog.Get(r.Target);

            var body = new StackPanel();
            var head = new DockPanel();

            var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(right, Dock.Right);
            head.Children.Add(right);

            UIElement on = Toggle(r.On, delegate(bool v)
            {
                r.On = v;
                _cfg.SaveDebounced();
                RebuildAll();
            });
            right.Children.Add(on);

            var del = Pill("\u00d7", delegate
            {
                _cfg.Reactors.RemoveAt(idx);
                _cfg.SaveDebounced();
                LyricsService.Log("reactor delete");
                RebuildAll();
            }, false);
            del.Margin = new Thickness(8, 0, 0, 0);
            right.Children.Add(del);

            TextBlock chevron = StudioKit.Label(r.Open ? "\u2212" : "+", 15,
                r.Open ? StudioPalette.Teal : StudioPalette.Muted, FontWeights.SemiBold);
            chevron.Margin = new Thickness(10, 0, 2, 0);
            chevron.VerticalAlignment = VerticalAlignment.Center;
            right.Children.Add(chevron);

            var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var badge = new Border
            {
                Width = 28, Height = 28, CornerRadius = new CornerRadius(14),
                Background = StudioKit.B(r.On ? StudioPalette.TealSoft : StudioPalette.PaperDeep),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 10, 0)
            };
            TextBlock badgeText = StudioKit.Label((idx + 1).ToString("00", CultureInfo.InvariantCulture),
                10.5, r.On ? StudioPalette.Teal : StudioPalette.Muted, FontWeights.SemiBold, StudioPalette.DisplayFont);
            badgeText.FontStyle = FontStyles.Italic;
            badgeText.HorizontalAlignment = HorizontalAlignment.Center;
            badgeText.VerticalAlignment = VerticalAlignment.Center;
            badge.Child = badgeText;
            left.Children.Add(badge);
            var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            TextBlock title = StudioKit.Label(ReactorTitle(r), 12.6,
                r.On ? StudioPalette.Ink : StudioPalette.Muted, FontWeights.SemiBold);
            TextBlock summary = StudioKit.Label(ReactorSummary(r, t), 10.8,
                r.On ? StudioPalette.Muted : StudioPalette.Faint, FontWeights.Normal);
            summary.Margin = new Thickness(0, 2, 0, 0);
            titles.Children.Add(title);
            titles.Children.Add(summary);
            left.Children.Add(titles);
            left.Cursor = Cursors.Hand;
            left.MouseLeftButtonUp += delegate
            {
                r.Open = !r.Open;
                if (r.Open && !r.SecTrigger && !r.SecFeel && !r.SecRange) r.SecTrigger = true;
                RebuildAll();
            };
            head.Children.Add(left);
            body.Children.Add(head);

            if (r.Open)
            {
                body.Children.Add(Fold(Strings.T("motion.sec.trigger"), r.SecTrigger, delegate
                {
                    r.SecTrigger = !r.SecTrigger; RebuildAll();
                }, TriggerBody(r, t, title, summary)));

                body.Children.Add(Fold(Strings.T("motion.sec.feel"), r.SecFeel, delegate
                {
                    r.SecFeel = !r.SecFeel; RebuildAll();
                }, FeelBody(r, summary)));

                body.Children.Add(Fold(Strings.T("motion.sec.range"), r.SecRange, delegate
                {
                    r.SecRange = !r.SecRange; RebuildAll();
                }, RangeBody(r, t, summary)));
            }

            return MotionBox(body);
        }

        /// <summary>One collapsible group. The header is the whole click target, not just the arrow.</summary>
        UIElement Fold(string title, bool open, Action toggle, UIElement body)
        {
            var wrap = new StackPanel();
            var head = new Border();
            head.CornerRadius = new CornerRadius(10);
            VarBg(head);
            head.Padding = new Thickness(10, 7, 10, 7);
            head.Margin = new Thickness(0, 8, 0, 0);
            head.Cursor = Cursors.Hand;
            head.MouseEnter += delegate { UiMotion.Color((SolidColorBrush)head.Background, StudioPalette.PaperDeep, _kit.MotionFast); };
            head.MouseLeave += delegate { UiMotion.Color((SolidColorBrush)head.Background, StudioPalette.SurfaceAlt, _kit.MotionBase); };
            var hp = new DockPanel();
            TextBlock arrow = StudioKit.Label(open ? "\u2212" : "+", 13,
                open ? StudioPalette.Teal : StudioPalette.Muted, FontWeights.SemiBold);
            DockPanel.SetDock(arrow, Dock.Right);
            hp.Children.Add(arrow);
            hp.Children.Add(StudioKit.Label(title, 11.2, StudioPalette.Ink, FontWeights.Medium));
            head.Child = hp;
            head.MouseLeftButtonUp += delegate { toggle(); };
            wrap.Children.Add(head);
            if (open)
            {
                FrameworkElement bf = body as FrameworkElement;
                if (bf != null) bf.Margin = new Thickness(2, 8, 2, 2);
                wrap.Children.Add(body);
            }
            return wrap;
        }

        static void VarBg(Border head)
        {
            // A fresh brush per fold so one row's hover never tints its siblings.
            head.Background = StudioKit.B(StudioPalette.SurfaceAlt);
            head.BorderBrush = StudioKit.B(StudioPalette.Line);
            head.BorderThickness = new Thickness(1);
        }
    }
}
