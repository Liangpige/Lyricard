// ---------------------------------------------------------------------------
// CardWindow.Lyric.cs
//
/// Lyric presentation: which line is current, the cross-fade between two lines,
/// the multi-row stack, word highlighting and the horizontal pan for long lines.
// ---------------------------------------------------------------------------
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using WinForms = System.Windows.Forms;

namespace Amc
{
    public partial class CardWindow : Window
    {
        /// <summary>Same song, different key. Players that re-publish metadata (Myune Music
        /// flips the SMTC key mid-song) must not make the lyric drop to "waiting".</summary>
        bool SameTrack()
        {
            return string.Equals((_docTitle ?? "").Trim(), (_seenTitle ?? "").Trim(), StringComparison.OrdinalIgnoreCase)
                && string.Equals((_docArtist ?? "").Trim(), (_seenArtist ?? "").Trim(), StringComparison.OrdinalIgnoreCase);
        }

        void UpdateLyric()
        {
            if (_doc == null || _doc.Lines.Count == 0) return;
            // The title changed but the new lyric is still on its way: the document in hand
            // describes the song we just left, and painting its line under the new title is
            // the "previous song's words show for a second" report. Keep the document (a
            // player that bounces back to the same track then needs no second lookup) and
            // show the waiting note until the new one lands.
            if (_docTrackKey.Length > 0 && _docTrackKey != _seenKey && !SameTrack())
            {
                if (_lineShownIdx != -1 || _lineText != TxtWait)
                {
                    _lineShownIdx = -1;
                    _lineIdx = -1;
                    _lineText = TxtWait;
                    ShowWaiting(TxtWait);
                    Animate(_lyric, 1.0, 150);
                }
                return;
            }
            // Lead offset: larger = subtitles arrive earlier. A song that starts singing at
            // 0:00 has its first stamp below the lead, so line 0's window falls entirely
            // before 0 s and playback opens on line 1. That is accepted behaviour -- the
            // "keep the first line" clamp was tried, then removed on 2026-12-09.
            // Per-song tuning only counts while the switch is on; turning it off gives the old
            // single-knob behaviour without deleting any saved value.
            double lead = _cfg.LyricOffset + (_cfg.SongOffsetOn ? _cfg.SongOffsetFor(_songKey) : 0.0);
            double t = _pos + lead;
            var lines = _doc.Lines;
            int idx = -1;
            for (int i = 0; i < lines.Count; i++)
            {
                if (lines[i].Time <= t) idx = i;
                else break;
            }
            // Hysteresis: a small clock correction must not bounce the display back to the
            // previous line, otherwise the lyric flickers between two lines.
            if (_lineIdx >= 0 && _lineIdx < lines.Count && idx < _lineIdx && t > lines[_lineIdx].Time - 0.35)
                idx = _lineIdx;
            // Audio gate: the LRC is often cut on the bar line, so the next line can be due a
            // beat before anyone sings. Waiting for the voice keeps the words and the mouth
            // together; the cap in GateHolds keeps it from ever freezing.
            if (GateHolds(idx)) idx = _lineIdx;
            _lineIdx = idx;
            string text;
            // Before the first line (intros can be a minute long) there is nothing to show yet;
            // a bare note looks like a rendering glitch, so use the same placeholder as
            // while lyrics are loading.
            if (idx < 0) text = TxtWait;
            else text = lines[idx].Text;

            if (idx != _lineShownIdx || text != _lineText)
            {
                LyricsService.Log("line idx=" + idx + " at=" + t.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + " " + text);
                if (AudioVoice.ProbeEnabled)
                {
                    // The measurement the audio-sync idea needs: how the 300-3400 Hz level behaved
                    // around this switch. "pre" covers the 1.2 s before it, "post" the 0.6 s after.
                    string lineAt = (idx >= 0 && idx < lines.Count)
                        ? lines[idx].Time.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture) : "-1";
                    LyricsService.Log("  audio pre at=" + t.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture)
                        + " pos=" + _pos.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture)
                        + " line=" + lineAt + " off=" + _cfg.LyricOffset.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)
                        + " | " + AudioVoice.Window(1.2, 0.06));
                    AudioVoice.SnapshotLater(0.7, 0.6);
                }

                // "card stuck, then a pile of lines scroll past": count the changes per second so
                // the next report arrives with evidence instead of a symptom.
                var nowC = DateTime.Now;
                if ((nowC - _lineChangeAt).TotalSeconds <= 1.0) _lineChangeStreak++;
                else _lineChangeStreak = 1;
                _lineChangeAt = nowC;
                if (_lineChangeStreak == 5)
                    LyricsService.Log("line burst 5 changes within 1s at=" + t.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture));
                _lineText = text;
                _panStartT = t;
                _lineShownIdx = idx;
                _gateLines++;
                _lineShownAt = DateTime.Now;
                _lineFaded = false;
                SetLyricContent(idx, text);
                HopLyric();
            }
            // Word-level karaoke advances without changing the line, so update on every tick.
            UpdateWordHighlight(t);
            PanLyric(t);
            // A line that outstays its welcome (long instrumental, missing next timestamp) dims, so
            // the eye stops treating stale text as current. The owner asked for four more seconds:
            // six felt like the card had gone quiet while he was still reading the line.
            if (!_lineFaded && (DateTime.Now - _lineShownAt).TotalSeconds > 10.0)
            {
                _lineFaded = true;
                Animate(_lyric, 0.55, 900);
            }
        }

        /// <summary>Multi-line mode draws the panned "active row" in its own overlay TextBlock
        /// (so it can scroll on its own). That overlay outlives a line change, so every path
        /// that writes a non-lyric notice must hide it first -- otherwise the previous song's
        /// line keeps hanging above the new text.</summary>
        void HideActiveLyric()
        {
            HideTranslationOverlay();
            if (_lyricActive == null) return;
            _lyricActive.Visibility = Visibility.Collapsed;
            _lyricActivePan.X = 0;
            _panActiveKey = null;
        }

        /// <summary>Show a notice (Waiting / Searching / no session / instrumental / no lyrics)
        /// with the multi-line overlay cleared, and drop any inline runs left from a multi-line
        /// render -- setting Text alone does not remove them.</summary>
        void ShowWaiting(string text)
        {
            HideActiveLyric();
            if (_lyric == null) return;
            _lyric.Inlines.Clear();
            _lyric.Text = text;
            _singleExtraHasTranslation = false;
            RefreshSingleExtraOffset();
        }

        void RefreshLyricText()
        {
            if (_lyric == null) return;
            if (!_cfg.LyricMulti) HideActiveLyric();
            bool singleExtra = !_cfg.LyricMulti && _cfg.LyricSingleExtra;
            if (_cfg.LyricMulti || singleExtra)
            {
                SetLyricContent(_lineIdx, string.IsNullOrEmpty(_lineText) ? TxtWait : _lineText);
                return;
            }
            _singleExtraHasTranslation = false;
            RefreshSingleExtraOffset();
            _lyric.Inlines.Clear();
            string visible = _lineText == null ? "" : _lineText;
            if (_cfg.LyricScroll) visible = visible.TrimEnd();
            else visible = CapChars(visible, ModuleKind.Lyrics);
            _lyric.Text = visible;
            _lyricRendered = _lyric.Text;
            PanLyric(_lastPos);
        }

        /// <summary>Fill the lyric block with one line per row. Each row is a Run so the active
        /// line can be larger and the others can be dimmed/coloured independently; the fixed
        /// LineHeight keeps the active row from nudging its neighbours.</summary>
        void SetLyricContent(int idx, string activeText)
        {
            if (_lyric == null) return;
            _wordModel = null;
            _wordRuns.Clear();
            _wordSung = -1;
            bool singleExtra = !_cfg.LyricMulti && _cfg.LyricSingleExtra;
            if (!_cfg.LyricMulti || _doc == null)
            {
                HideActiveLyric();
                _singleExtraHasTranslation = false;
                if (singleExtra)
                {
                    DrawSingleExtra(idx, activeText);
                    return;
                }
                // 长歌词滚动模式下不逐字上色（作者明确不要卡拉 OK 效果）；
                // TTML 的词级数据仍保留，关掉滚动时可用于逐字显示。
                List<LyricWord> words = _cfg.LyricMulti || _cfg.LyricScroll ? null : WordsFor(idx, activeText);
                RefreshSingleExtraOffset();
                _lyric.Inlines.Clear();
                if (words != null)
                {
                    _wordActiveBrush = _lyric.Foreground;
                    _wordInactiveBrush = InactiveBrush(_wordActiveBrush);
                    AddWordRuns(words, _lyric.FontSize);
                    _lyricRendered = _cfg.LyricScroll ? activeText : CapChars(activeText, ModuleKind.Lyrics);
                    return;
                }
                _lyric.Text = _cfg.LyricScroll ? activeText.TrimEnd() : CapChars(activeText, ModuleKind.Lyrics);
                _lyricRendered = _lyric.Text;
                return;
            }
            _singleExtraHasTranslation = false;
            RefreshSingleExtraOffset();
            int rows = LyricWindow.ClampRows(_cfg.LyricRows);
            int activeRow = LyricWindow.ClampActive(_cfg.LyricActiveRow, rows);
            string[] window;
            int transSlot = -1;
            string transText = null;
            if (idx < 0)
            {
                window = new string[rows];
                for (int i = 0; i < rows; i++) window[i] = "";
                window[activeRow - 1] = CapChars(activeText, ModuleKind.Lyrics);
            }
            else
            {
                LyricRow[] plan = LyricRowPlan.Build(_doc, idx, rows, activeRow,
                    _cfg.LyricExtra, _cfg.LyricExtraOrder, _cfg.LyricExtraLang,
                    _cfg.LyricExtraPlaceholderOriginal, _cfg.LyricExtraSameText);
                window = new string[rows];
                for (int i = 0; i < rows; i++)
                {
                    string t = (i == activeRow - 1) ? activeText : (plan[i] == null ? "" : plan[i].Text);
                    if (_cfg.LyricExtraScroll && i != activeRow - 1 && plan[i] != null
                        && plan[i].Kind == LyricRowKind.Translation && !string.IsNullOrEmpty(t))
                    {
                        transSlot = i;
                        transText = t.TrimEnd();
                        window[i] = transText;
                    }
                    else
                    {
                        window[i] = CapChars(t ?? "", ModuleKind.Lyrics);
                    }
                }
            }
            _lyricRendered = LyricWindow.Join(window);

            double baseSize = _lyric.FontSize;
            double scale = _cfg.LyricActiveScale < 1.0 ? 1.0 : (_cfg.LyricActiveScale > 2.0 ? 2.0 : _cfg.LyricActiveScale);
            double rowH = LyricWindow.RowHeight(baseSize, _cfg.LyricLineGap, scale);
            _lyric.LineHeight = rowH;
            _lyric.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            _lyric.Inlines.Clear();

            Brush active = _lyric.Foreground;
            bool activePan = _cfg.LyricScroll && idx >= 0;
            List<LyricWord> activeWords = (idx >= 0 && !_cfg.LyricScroll) ? WordsFor(idx, activeText) : null;
            _wordActiveBrush = active;
            _wordInactiveBrush = InactiveBrush(active);
            for (int i = 0; i < rows; i++)
            {
                if (i > 0) _lyric.Inlines.Add(new LineBreak());
                if (i == activeRow - 1 && activeWords != null)
                {
                    AddWordRuns(activeWords, baseSize * scale);
                    continue;
                }
                var run = new Run((i == activeRow - 1 && activePan) || i == transSlot ? "" : window[i]);
                if (i == activeRow - 1)
                {
                    run.FontSize = baseSize * scale;
                    run.Foreground = active;
                }
                else
                {
                    run.FontSize = baseSize;
                    run.Foreground = _wordInactiveBrush;
                }
                _lyric.Inlines.Add(run);
            }
            // Inlines were mutated directly (bypassing the wrapper's property setters).
            _lyric.InvalidateOutline();
            if (_lyricActive != null)
            {
                if (activePan)
                {
                    _lyricActive.Visibility = Visibility.Visible;
                    _lyricActive.Text = activeText == null ? "" : activeText.TrimEnd();
                    _lyricActive.FontSize = baseSize * scale;
                    _lyricActive.LineHeight = rowH;
                    _lyricActive.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
                    _lyricActive.Foreground = active;
                    _lyricActive.Height = rowH;
                    Canvas.SetLeft(_lyricActive, 0);
                    Canvas.SetTop(_lyricActive, (activeRow - 1) * rowH);
                    _panActiveKey = null;
                    PanLyric(_lastPos);
                }
                else
                {
                    _lyricActive.Visibility = Visibility.Collapsed;
                    _lyricActivePan.X = 0;
                }
            }
            ShowMultiTranslation(transSlot, transText, rowH, baseSize);
            PanLyric(_lastPos);
        }

        /// <summary>Words are only usable when the visible (possibly length-capped) text is the
        /// exact join of the spans; otherwise a capped line would highlight the wrong glyphs.</summary>
        List<LyricWord> WordsFor(int idx, string activeText)
        {
            if (_doc == null || idx < 0 || idx >= _doc.Lines.Count) return null;
            LyricLine line = _doc.Lines[idx];
            if (line.Words == null || line.Words.Count < 2) return null;
            if (!string.Equals(CapChars(line.Text, ModuleKind.Lyrics), CapChars(activeText, ModuleKind.Lyrics), StringComparison.Ordinal))
                return null;
            return line.Words;
        }

        Brush InactiveBrush(Brush active)
        {
            Color? custom = TryHex(_cfg.LyricInactiveColor);
            double dim = _cfg.LyricInactiveOpacity < 0.1 ? 0.1 : (_cfg.LyricInactiveOpacity > 1.0 ? 1.0 : _cfg.LyricInactiveOpacity);
            if (custom.HasValue)
            {
                var solid = new SolidColorBrush(custom.Value);
                solid.Opacity = dim;
                return solid;
            }
            Brush copy = active.Clone();
            copy.Opacity = dim;
            return copy;
        }

        void AddWordRuns(List<LyricWord> words, double size)
        {
            _wordModel = words;
            for (int i = 0; i < words.Count; i++)
            {
                var run = new Run(words[i].Text);
                run.FontSize = size;
                run.Foreground = _wordInactiveBrush;
                _wordRuns.Add(run);
                _lyric.Inlines.Add(run);
            }
            _lyric.InvalidateOutline();
        }

        /// <summary>Called every tick. Only the sung/unsung boundary is updated, so a line of
        /// Chinese characters does not rebuild brushes every 33 ms.</summary>
        void UpdateWordHighlight(double t)
        {
            if (_wordModel == null || _wordRuns.Count == 0) return;
            int sung = 0;
            while (sung < _wordModel.Count && _wordModel[sung].Start <= t + 0.01) sung++;
            if (sung == _wordSung) return;
            _wordSung = sung;
            for (int i = 0; i < _wordRuns.Count; i++)
                _wordRuns[i].Foreground = i < sung ? _wordActiveBrush : _wordInactiveBrush;
            // Run foreground changes bypass the wrapper's property setters.
            _lyric.InvalidateOutline();
        }


        /// <summary>The little "new line" gesture: fade up and slide 6px from below. Used both by a
        /// real line change and by a manual offset nudge, so the two feel like the same event.</summary>
        void HopLyric()
        {
            double from = 6.0;
            if (_cfg.LyricMulti)
            {
                from = Math.Max(8.0, LyricWindow.RowHeight(_lyric.FontSize, _cfg.LyricLineGap, _cfg.LyricActiveScale) * 0.65);
                _lyric.Opacity = 0.35;
            }
            Animate(_lyric, 1.0, 260);
            TranslateTransform tt = _lyricShift;
            if (tt == null) return;
            var slide = new DoubleAnimation(from, 0, TimeSpan.FromMilliseconds(300));
            slide.EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut };
            tt.BeginAnimation(TranslateTransform.YProperty, slide);
        }


        bool GateHolds(int idx)
        {
            if (!AudioVoice.GateEnabled || _gateOffSong) return false;
            if (_lineIdx < 0 || idx <= _lineIdx || idx - _lineIdx > 2) return false;
            DateTime now = DateTime.Now;
            if (_gateLine != idx)
            {
                _gateLine = idx;
                _gateSince = now;
                _gateLevel0 = AudioVoice.Now();
                _gateLogged = false;
            }
            double held = (now - _gateSince).TotalMilliseconds;
            // Release on either signal: back within 4 dB of the 1.2 s peak, or a clear +6 dB rise
            // from where the hold started. The second one matters in dense mixes, where the level
            // climbs but never gets near the peak (that is what produced a run of 450 ms caps).
            bool up = AudioVoice.Recovered() || AudioVoice.Now() >= _gateLevel0 + 6.0;
            if (!up && held < GateCapMs) return true;
            if (!_gateLogged && held >= 80.0)
            {
                _gateLogged = true;
                // `held` is wall time since the line came due, so a stalled UI thread (a 4.8 s
                // freeze was logged once) inflates it far past the cap. Report the wait we could
                // actually have produced, and do not let a stall masquerade as a cap in the brake.
                bool stalled = held > GateCapMs + 1000.0;
                bool capped = !stalled && held >= GateCapMs;
                double waited = Math.Min(held, GateCapMs);
                if (!stalled) _gateHeld++;
                if (capped) _gateCaps++;
                LyricsService.Log("lyr gate " + (stalled ? "stalled" : capped ? "cap" : "release")
                    + " line=" + idx.ToString() + " waited=" + ((int)waited).ToString() + "ms");
                // Brake on *caps*, not on holds: a song whose lyrics are early throughout is the
                // one the gate exists for, and there every hold releases on the voice. Caps mean we
                // waited the full window and nothing came -- instrumental break or wrong shape.
                if (_gateLines >= 12 && _gateCaps * 3 > _gateLines)
                {
                    _gateOffSong = true;
                    LyricsService.Log("lyr gate off for this song (capped " + _gateCaps.ToString()
                        + " of " + _gateLines.ToString() + " lines)");
                }
            }
            return false;
        }
    }
}
