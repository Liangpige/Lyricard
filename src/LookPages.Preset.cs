// ---------------------------------------------------------------------------
// LookPages.cs
//
// The appearance tab is eleven stops, one page each:
//   画板 / 卡片 / 歌名 / 艺人 / 歌词 / 进度条 / 按钮 / 频谱 / 封面 / 律动 / 预设
// Every builder here fills the right-hand column for exactly one stop; LookPage()
// in MainWindow.cs only picks which one runs. A new stop is therefore a builder
// plus one entry in RailOrder -- never a slice of an already finished page, which
// is what broke the card grouping when it was tried.
// ---------------------------------------------------------------------------
using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using System.Collections.Generic;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Amc
{
    public partial class MainWindow
    {

        /// <summary>预设: snapshot the whole look -- and the template -- under a name.</summary>
        void PresetStop(StackPanel box)
        {
            // The preset block is a page of its own: it snapshots the whole look, so it belongs
            // to no single group on the other stops.
            box.Children.Add(Section(Strings.T("rail.preset")));

            var saveRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 10) };
            var nameBox = new TextBox
            {
                Width = 200,
                Height = 28,
                FontSize = 12,
                Padding = new Thickness(8, 3, 8, 3),
                Foreground = new SolidColorBrush(TextMain),
                Background = new SolidColorBrush(StudioPalette.SurfaceAlt),
                BorderBrush = new SolidColorBrush(StudioPalette.LineStrong),
                BorderThickness = new Thickness(1),
                CaretBrush = new SolidColorBrush(TextMain),
                SelectionBrush = new SolidColorBrush(StudioPalette.Accent),
                VerticalContentAlignment = VerticalAlignment.Center,
                ToolTip = Strings.T("preset.prompt")
            };
            saveRow.Children.Add(nameBox);
            var savePill = Pill(Strings.T("preset.save"), delegate
            {
                string nm = (nameBox.Text == null) ? "" : nameBox.Text.Trim();
                if (nm.Length == 0) nm = Strings.F("preset.defaultName", _cfg.Presets.Count + 1);
                if (nm.Length > 14) nm = nm.Substring(0, 14);
                if (_cfg.Presets.Count >= 10) _cfg.Presets.RemoveAt(0);
                Config.LookPreset np = _cfg.CaptureLook(nm);
                string tmpl = ReadTemplateText();
                if (tmpl != null) np.Data += ";Template=" + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(tmpl));
                _cfg.Presets.Add(np);
                _cfg.SaveDebounced();
                SetPage("look");
            }, false);
            savePill.Margin = new Thickness(8, 0, 0, 0);
            saveRow.Children.Add(savePill);
            box.Children.Add(saveRow);

            var resetPill = Pill(Strings.T("preset.reset"), delegate
            {
                _cfg.ResetLookDefaults();
                _cfg.SaveDebounced();
                _card.ApplyLook();
                _card.ApplyCurrentScale();
                _card.ApplyCurrentOpacity();
                _card.RefreshArt();
                RebuildAll();
            }, false);
            var resetRow = new StackPanel { Orientation = Orientation.Horizontal };
            resetRow.Children.Add(resetPill);
            box.Children.Add(resetRow);
            box.Children.Add(Hint(Strings.T("preset.resetHint")));

            box.Children.Add(Section(Strings.T("preset.table")));
            box.Children.Add(Hint(Strings.T("preset.tableHint")));
            box.Children.Add(PresetTableHeader());
            if (_cfg.Presets.Count == 0)
            {
                box.Children.Add(Hint(Strings.T("preset.empty")));
            }
            else
            {
                for (int i = 0; i < _cfg.Presets.Count; i++)
                    box.Children.Add(PresetTableRow(_cfg.Presets[i]));
            }
        }


        /// <summary>Column headings for the preset table: name, apply, delete.</summary>
        FrameworkElement PresetTableHeader()
        {
            var g = new Grid { Margin = new Thickness(10, 0, 10, 4) };
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(100) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(48) });
            var a = Body(Strings.T("preset.col.name"), 10.5); a.Opacity = 0.5; Grid.SetColumn(a, 0); g.Children.Add(a);
            var b = Body(Strings.T("preset.col.action"), 10.5); b.Opacity = 0.5; Grid.SetColumn(b, 1); g.Children.Add(b);
            return g;
        }


        /// <summary>One preset as a table row; the name is editable in place.</summary>
        FrameworkElement PresetTableRow(Config.LookPreset p)
        {
            var row = new Border
            {
                Background = new SolidColorBrush(StudioPalette.SurfaceAlt),
                BorderBrush = new SolidColorBrush(Color.FromArgb(130, StudioPalette.Line.R, StudioPalette.Line.G, StudioPalette.Line.B)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(11),
                Padding = new Thickness(11, 6, 8, 6),
                Margin = new Thickness(0, 0, 0, 6)
            };
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(100) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(48) });

            var name = new TextBox
            {
                Text = p.Name,
                MaxLength = 14,
                FontSize = 13,
                Foreground = new SolidColorBrush(TextMain),
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                CaretBrush = new SolidColorBrush(StudioPalette.Accent),
                SelectionBrush = new SolidColorBrush(StudioPalette.Accent),
                Padding = new Thickness(0),
                VerticalContentAlignment = VerticalAlignment.Center,
                ToolTip = Strings.T("preset.renameHint")
            };
            name.LostFocus += delegate
            {
                string nm = (name.Text ?? "").Trim();
                if (nm.Length == 0) nm = p.Name;
                if (nm.Length > 14) nm = nm.Substring(0, 14);
                if (nm == p.Name) return;
                p.Name = nm;
                _cfg.SaveDebounced();
            };
            name.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key != Key.Enter) return;
                _cfg.SaveDebounced();
                Keyboard.ClearFocus();
                e.Handled = true;
            };
            Grid.SetColumn(name, 0); g.Children.Add(name);

            var apply = Pill(Strings.T("preset.apply"), delegate { ApplyPreset(p); }, true);
            apply.HorizontalAlignment = HorizontalAlignment.Right;
            Grid.SetColumn(apply, 1); g.Children.Add(apply);

            var del = Pill("×", delegate
            {
                _cfg.Presets.Remove(p);
                _cfg.SaveDebounced();
                SetPage("look");
            }, false);
            del.HorizontalAlignment = HorizontalAlignment.Right;
            del.Width = 40;
            del.Margin = new Thickness(0);
            Grid.SetColumn(del, 2); g.Children.Add(del);

            row.Child = g;
            return row;
        }
    }
}
