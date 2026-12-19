// ---------------------------------------------------------------------------
// LyricRowPlan.cs
//
// Pure layout plan for the multi-line lyric view. Turns (doc, active index,
// rows, activeRow, extra config) into the rows to draw. Above the active row
// are still previous original lines; below it either the old next-line window
// or the configurable translation / next / romanization slots.
// ---------------------------------------------------------------------------
using System;
using System.Collections.Generic;

namespace Amc
{
    public enum LyricRowKind
    {
        Original,
        Translation,
        Next,
        Romanization
    }

    public class LyricRow
    {
        public string Text = "";
        public LyricRowKind Kind;
        /// <summary>Doc line index this row came from; -1 for an empty padded slot.</summary>
        public int LineIndex = -1;
        public bool IsActive;

        public bool IsExtra
        {
            get { return Kind == LyricRowKind.Translation || Kind == LyricRowKind.Romanization; }
        }
    }

    public static class LyricRowPlan
    {
        public static LyricRow[] Build(LyricDoc doc, int active, int rows, int activeRow,
            bool extra, string order, string language, bool placeholderOriginal,
            bool showSameTranslation)
        {
            rows = LyricWindow.ClampRows(rows);
            activeRow = LyricWindow.ClampActive(activeRow, rows);
            LyricRow[] result = new LyricRow[rows];
            for (int i = 0; i < rows; i++) result[i] = new LyricRow();
            IList<LyricLine> lines = doc != null ? doc.Lines : null;
            int count = lines != null ? lines.Count : 0;
            bool hasActive = active >= 0 && active < count;

            for (int slot = 0; slot < activeRow; slot++)
            {
                int index = active - (activeRow - 1) + slot;
                LyricRow row = result[slot];
                row.IsActive = slot == activeRow - 1;
                row.Kind = LyricRowKind.Original;
                if (index >= 0 && index < count && lines[index] != null)
                {
                    row.LineIndex = index;
                    row.Text = lines[index].Text ?? "";
                }
            }

            if (!extra)
            {
                for (int slot = activeRow; slot < rows; slot++)
                {
                    int index = active - (activeRow - 1) + slot;
                    LyricRow row = result[slot];
                    row.Kind = LyricRowKind.Original;
                    if (index >= 0 && index < count && lines[index] != null)
                    {
                        row.LineIndex = index;
                        row.Text = lines[index].Text ?? "";
                    }
                }
                return result;
            }

            string[] tokens = LyricExtraUtil.ParseOrder(order);
            bool usedTranslation = false;
            bool usedRomanization = false;
            int nextIndex = active + 1;
            for (int slot = activeRow; slot < rows; slot++)
            {
                LyricRow row = result[slot];
                int k = slot - activeRow;
                string first = k < tokens.Length ? tokens[k] : LyricExtraUtil.TokenNext;
                for (int pass = 0; pass <= tokens.Length; pass++)
                {
                    string token;
                    if (pass == 0) token = first;
                    else
                    {
                        int ti = pass - 1;
                        if (ti < tokens.Length) token = tokens[ti];
                        else token = LyricExtraUtil.TokenNext;
                    }
                    if (pass > 0 && token == first) continue;
                    if (token == LyricExtraUtil.TokenTranslation)
                    {
                        if (usedTranslation || !hasActive) continue;
                        string text = LyricExtraUtil.PickDisplay(lines[active], LyricExtraKind.Translation,
                            language, placeholderOriginal, showSameTranslation);
                        if (string.IsNullOrEmpty(text)) continue;
                        row.Kind = LyricRowKind.Translation;
                        row.Text = text;
                        row.LineIndex = active;
                        usedTranslation = true;
                        break;
                    }
                    if (token == LyricExtraUtil.TokenRomanization)
                    {
                        if (usedRomanization || !hasActive) continue;
                        string text = LyricExtraUtil.PickText(lines[active], LyricExtraKind.Romanization, language);
                        if (string.IsNullOrEmpty(text)) continue;
                        row.Kind = LyricRowKind.Romanization;
                        row.Text = text;
                        row.LineIndex = active;
                        usedRomanization = true;
                        break;
                    }
                    if (token == LyricExtraUtil.TokenNext)
                    {
                        if (nextIndex >= count) continue;
                        if (lines[nextIndex] != null)
                        {
                            row.Kind = LyricRowKind.Next;
                            row.Text = lines[nextIndex].Text ?? "";
                            row.LineIndex = nextIndex;
                        }
                        nextIndex++;
                        break;
                    }
                }
            }
            return result;
        }
    }
}
