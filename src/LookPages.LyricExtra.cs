// ---------------------------------------------------------------------------
// LookPages.LyricExtra.cs
//
// The extra-row block in its own "show translations" card: master switch and
// three ordered kinds (translation / next line / romanization), each with
// enable and move up/down controls. It is deliberately outside multiRows so
// turning off multi-line lyrics does not hide this card.
// ---------------------------------------------------------------------------
using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;

namespace Amc
{
    public partial class MainWindow
    {
        void LyricExtraBlock(StackPanel box)
        {
            var singleRows = new List<FrameworkElement>();
            FrameworkElement singleToggle = null;
            singleToggle = Row(Strings.T("lbl.lyricSingleExtra"), Toggle(_cfg.LyricSingleExtra, delegate(bool v)
            {
                _cfg.LyricSingleExtra = v;
                LyricsService.ExtraWanted = _cfg.LyricExtra || _cfg.LyricSingleExtra;
                _card.ApplyLook();
                _card.NotifyLayoutChanged();
                _cfg.SaveDebounced();
                ToggleExtraRows(singleToggle, singleRows, v);
            }));
            singleToggle.Tag = null;
            box.Children.Add(singleToggle);
            box.Children.Add(Hint(Strings.T("lyricSingleExtra.hint")));
            FrameworkElement singleOpacity = Row(Strings.T("lbl.lyricSingleOpacity"), Stepper(_cfg.LyricSingleOpacity, 0.1, 1.0, 0.05, "0.00", delegate(double v)
            {
                _cfg.LyricSingleOpacity = v;
                _card.ApplyLook();
                _cfg.SaveDebounced();
            }));
            FrameworkElement singleScale = Row(Strings.T("lbl.lyricSingleScale"), Stepper(_cfg.LyricSingleScale, 0.5, 1.5, 0.05, "0.00", delegate(double v)
            {
                _cfg.LyricSingleScale = v;
                _card.ApplyLook();
                _card.NotifyLayoutChanged();
                _cfg.SaveDebounced();
                RebuildAll();
            }));
            FrameworkElement singleGap = Row(Strings.T("lbl.lyricSingleGap"), Stepper(_cfg.LyricSingleGap, 0, 24, 1, "0", delegate(double v)
            {
                _cfg.LyricSingleGap = v;
                _card.ApplyLook();
                _card.NotifyLayoutChanged();
                _cfg.SaveDebounced();
                RebuildAll();
            }));
            box.Children.Add(singleOpacity); singleRows.Add(singleOpacity);
            box.Children.Add(singleScale); singleRows.Add(singleScale);
            box.Children.Add(singleGap); singleRows.Add(singleGap);

            var extraRows = new List<FrameworkElement>();
            FrameworkElement extraToggle = null;
            extraToggle = Row(Strings.T("lbl.lyricExtra"), Toggle(_cfg.LyricExtra, delegate(bool v)
            {
                _cfg.LyricExtra = v;
                LyricsService.ExtraWanted = _cfg.LyricExtra || _cfg.LyricSingleExtra;
                _card.ApplyLook();
                _cfg.SaveDebounced();
                ToggleExtraRows(extraToggle, extraRows, v);
            }));
            extraToggle.Tag = null;
            box.Children.Add(extraToggle);

            var orderPanel = new StackPanel();
            string[] all = { LyricExtraUtil.TokenTranslation, LyricExtraUtil.TokenNext, LyricExtraUtil.TokenRomanization };
            string[] keys = { "extra.translation", "extra.next", "extra.romanization" };
            for (int k = 0; k < all.Length; k++)
            {
                string token = all[k];
                var line = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
                var name = Label(Strings.T(keys[k]), 11.5, TextDim, FontWeights.Normal);
                name.VerticalAlignment = VerticalAlignment.Center;
                name.Width = 132;
                line.Children.Add(name);
                List<string> current = new List<string>(LyricExtraUtil.ParseOrder(_cfg.LyricExtraOrder));
                bool on = current.Contains(token);
                UIElement sw = Toggle(on, delegate(bool v)
                {
                    List<string> list = new List<string>(LyricExtraUtil.ParseOrder(_cfg.LyricExtraOrder));
                    if (v)
                    {
                        if (!list.Contains(token)) list.Add(token);
                    }
                    else
                    {
                        if (list.Count <= 1) { RebuildAll(); return; }
                        list.Remove(token);
                    }
                    ApplyExtraOrder(list);
                });
                FrameworkElement swFe = sw as FrameworkElement;
                if (swFe != null) swFe.Margin = new Thickness(0, 0, 8, 0);
                line.Children.Add(sw);
                Border up = Pill(Strings.T("extra.up"), delegate { MoveExtraToken(token, -1); }, false);
                Border down = Pill(Strings.T("extra.down"), delegate { MoveExtraToken(token, 1); }, false);
                up.VerticalAlignment = VerticalAlignment.Center;
                down.VerticalAlignment = VerticalAlignment.Center;
                up.Opacity = on ? 1.0 : 0.35;
                down.Opacity = on ? 1.0 : 0.35;
                line.Children.Add(up);
                line.Children.Add(down);
                orderPanel.Children.Add(line);
            }
            FrameworkElement orderRow = Row(Strings.T("lbl.lyricExtraOrder"), orderPanel);
            // Full-width row: paired in TwoColumn it is too wide for half a card and
            // the move buttons get clipped at the right edge.
            orderRow.Tag = null;
            FrameworkElement hint = Hint(Strings.T("lyricExtra.hint"));
            box.Children.Add(orderRow); extraRows.Add(orderRow);
            box.Children.Add(hint); extraRows.Add(hint);

            FrameworkElement scrollRow = Row(Strings.T("lbl.lyricExtraScroll"), Toggle(_cfg.LyricExtraScroll, delegate(bool v)
            {
                _cfg.LyricExtraScroll = v;
                _cfg.SaveDebounced();
                _card.ApplyLook();
                _card.RefreshLyricGeometry();
            }));
            scrollRow.Tag = null;
            box.Children.Add(scrollRow);
            box.Children.Add(Hint(Strings.T("lyricExtraScroll.hint")));
            FrameworkElement placeholderRow = Row(Strings.T("lbl.lyricExtraPlaceholderOriginal"),
                Toggle(_cfg.LyricExtraPlaceholderOriginal, delegate(bool v)
                {
                    _cfg.LyricExtraPlaceholderOriginal = v;
                    LyricsService.PlaceholderWanted = v;
                    _cfg.SaveDebounced();
                    _card.ApplyLook();
                    _card.RefreshLyricGeometry();
                }));
            placeholderRow.Tag = null;
            box.Children.Add(placeholderRow);
            box.Children.Add(Hint(Strings.T("lyricExtraPlaceholderOriginal.hint")));
            FrameworkElement sameTextRow = Row(Strings.T("lbl.lyricExtraSameText"),
                Toggle(_cfg.LyricExtraSameText, delegate(bool v)
                {
                    _cfg.LyricExtraSameText = v;
                    LyricsService.SameTextWanted = v;
                    _cfg.SaveDebounced();
                    _card.ApplyLook();
                    _card.RefreshLyricGeometry();
                }));
            sameTextRow.Tag = null;
            box.Children.Add(sameTextRow);
            box.Children.Add(Hint(Strings.T("lyricExtraSameText.hint")));

            for (int i = 0; i < singleRows.Count; i++)
                singleRows[i].Visibility = _cfg.LyricSingleExtra ? Visibility.Visible : Visibility.Collapsed;
            for (int i = 0; i < extraRows.Count; i++)
                extraRows[i].Visibility = _cfg.LyricExtra ? Visibility.Visible : Visibility.Collapsed;
            Dispatcher.BeginInvoke(new Action(delegate
            {
                SetExtraRowUnits(singleToggle, singleRows, _cfg.LyricSingleExtra);
                SetExtraRowUnits(extraToggle, extraRows, _cfg.LyricExtra);
            }));
        }

        void SetExtraRowUnits(FrameworkElement toggle, List<FrameworkElement> rows, bool show)
        {
            for (int i = 0; i < rows.Count; i++)
            {
                if (rows[i] == null) continue;
                rows[i].Visibility = show ? Visibility.Visible : Visibility.Collapsed;
                FrameworkElement unit = UnitOf(rows[i], toggle);
                if (unit != null) unit.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        void ToggleExtraRows(FrameworkElement toggle, List<FrameworkElement> rows, bool show)
        {
            Border card = CardOf(toggle);
            var units = new List<FrameworkElement>();
            for (int i = 0; i < rows.Count; i++) units.Add(UnitOf(rows[i], toggle));
            if (show)
            {
                double from = card != null ? card.ActualHeight : -1;
                for (int i = 0; i < units.Count; i++) if (units[i] != null) units[i].Visibility = Visibility.Visible;
                for (int i = 0; i < rows.Count; i++) if (rows[i] != null) rows[i].Visibility = Visibility.Visible;
                if (card != null) card.UpdateLayout();
                AnimateCardGrow(card, from, 240);
            }
            else
            {
                AnimateCardShrink(card, units, 220, delegate
                {
                    for (int i = 0; i < units.Count; i++) if (units[i] != null) units[i].Visibility = Visibility.Collapsed;
                    for (int i = 0; i < rows.Count; i++) if (rows[i] != null) rows[i].Visibility = Visibility.Collapsed;
                    if (card != null)
                    {
                        card.BeginAnimation(FrameworkElement.HeightProperty, null);
                        card.Height = double.NaN;
                        card.ClipToBounds = false;
                    }
                });
            }
        }

        void ApplyExtraOrder(List<string> list)
        {
            _cfg.LyricExtraOrder = LyricExtraUtil.NormalizeOrder(string.Join(",", list.ToArray()));
            _card.ApplyLook();
            _cfg.SaveDebounced();
            RebuildAll();
        }

        void MoveExtraToken(string token, int delta)
        {
            List<string> list = new List<string>(LyricExtraUtil.ParseOrder(_cfg.LyricExtraOrder));
            int at = list.IndexOf(token);
            if (at < 0) return;
            int other = at + delta;
            if (other < 0 || other >= list.Count) return;
            string tmp = list[at];
            list[at] = list[other];
            list[other] = tmp;
            ApplyExtraOrder(list);
        }
    }
}
