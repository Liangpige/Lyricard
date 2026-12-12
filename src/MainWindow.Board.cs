// ---------------------------------------------------------------------------
// MainWindow.cs
//
/// The control panel (640x480, four pages: home / look / lyrics / about) plus the
/// hand-rolled WPF widgets and motion primitives the rest of the UI shares. No XAML,
/// no third-party toolkit -- every control here is built in code.
// ---------------------------------------------------------------------------
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Markup;
using System.Windows.Shapes;
using System.Threading;
using System.Windows.Threading;

namespace Amc
{
    public partial class MainWindow
    {

        int AlignIndex(ModuleKind kind)
        {
            CardConfig m = _card.Model;
            ModuleConfig mc = m == null ? null : m.Find(kind);
            if (mc == null) return 0;
            int i = Array.IndexOf(AlignValues, mc.Align);
            return i < 0 ? 0 : i;
        }

        /// <summary>Which preset matches the stored stops; -1 means "custom".</summary>
        int TintPresetIndex()
        {
            if (_cfg.ArtTintDark == "#3A0A0A" && _cfg.ArtTintLight == "#FFB4B4") return 0;
            if (_cfg.ArtTintDark == "#061826" && _cfg.ArtTintLight == "#A9D6FF") return 1;
            if (_cfg.ArtTintDark == "#1A0A2E" && _cfg.ArtTintLight == "#D9B8FF") return 2;
            return 0;
        }

        void SetModuleAlign(ModuleKind kind, int idx)
        {
            if (idx < 0 || idx >= AlignValues.Length) return;
            CardConfig m = _card.Model;
            ModuleConfig mc = m == null ? null : m.Find(kind);
            if (mc == null) return;
            mc.Align = AlignValues[idx];
            // The template is the truth, so write it straight away (no draft round-trip) and let the
            // card re-apply alignment on the next repaint.
            m.Save(CardConfig.DefaultPath);
            _card.InvalidateModel();
            _card.ApplyLook();
            // The board's draft was copied before this edit, so it still carries the old Align --
            // the next 应用 (or any stop switch that snapshots it) wrote that stale copy back and
            // the alignment appeared to change by itself. Refresh it from the live template first.
            SyncBoardDraft();
            // Repaint the page: a hand-patched pill kept its old text colour, so let the builder draw
            // the row again. RebuildAll keeps the scroll offset, so the user stays where they were.
            RebuildAll();
        }

        /// <summary>
        /// Drop the board's working copy and take a fresh one from the live template. Call this after
        /// any edit that writes layout.ini directly (alignment, same-line, caps, sizes): the draft is
        /// a snapshot taken when the board was built, so it cannot know about that edit, and letting
        /// it survive means the next 应用 silently reverts the template to the old snapshot.
        /// </summary>
        void SyncBoardDraft()
        {
            _boardDraft = null;
            if (_preview != null) _preview.BeginDraft(_card);
        }

        /// <summary>Character cap straight from the template (the steppers used to read a draft that
        /// could be null, so a saved cap showed as 0 and looked like the setting did nothing).</summary>
        bool SameLine()
        {
            CardConfig m = _card.Model;
            return m != null && m.TitleArtistInline;
        }

        int CapOf(ModuleKind kind)
        {
            CardConfig m = _card.Model;
            ModuleConfig mc = m == null ? null : m.Find(kind);
            return mc == null ? 0 : mc.MaxChars;
        }

        /// <summary>
        /// Push the bars' geometry into the template. Either dimension can be left alone (-1), and a
        /// missing module is created enabled at the configured size so "length" works from cold.
        /// </summary>
        void BarsModule(double w, double h)
        {
            CardConfig m = _card.Model;
            if (m == null) return;
            ModuleConfig mc = m.Find(ModuleKind.MusicBars);
            if (mc == null)
            {
                mc = new ModuleConfig(ModuleKind.MusicBars);
                mc.Enabled = true;
                mc.W = _cfg.BarsLength;
                mc.H = _cfg.BarsMaxHeight;
                // Line the row up with the progress bar instead of a magic 16: with equal widths the
                // two must share both ends (2026-12-09), and a fresh module only shows up here.
                ModuleConfig pr0 = m.Find(ModuleKind.Progress);
                mc.X = pr0 != null && pr0.X >= 0 ? pr0.X : 16;
                mc.Y = 100;
                mc.ZIndex = 6;
                m.Modules.Add(mc);
            }
            if (w > 0) mc.W = w;
            if (h > 0) mc.H = h;
            mc.Enabled = true;
            _card.InvalidateModel();
            _card.SaveModel();
            _card.ApplyLook();
            // the board draws the same template, so let it re-read the box we just resized
            if (_preview != null) _preview.RefreshFromCard();
        }

        /// <summary>
        /// The transport row's size is the Controls module's box: 30 units tall is the design size,
        /// so the module height *is* the button hit box. Width is derived from it so the box keeps
        /// hugging the three buttons -- 96 units at 30 plus the 6 units of slack the shipped
        /// template had, so 30 reproduces today's box exactly.
        /// </summary>
        double ControlsSizeOf()
        {
            CardConfig m = _card.Model;
            ModuleConfig mc = m == null ? null : m.Find(ModuleKind.Controls);
            return mc == null || mc.H <= 1 ? 30.0 : mc.H;
        }

        void ControlsModule(double h)
        {
            CardConfig m = _card.Model;
            if (m == null) return;
            ModuleConfig mc = m.Find(ModuleKind.Controls);
            if (mc == null)
            {
                mc = new ModuleConfig(ModuleKind.Controls);
                mc.X = 16;
                mc.Y = 100;
                mc.ZIndex = 5;
                m.Modules.Add(mc);
            }
            mc.Enabled = true;
            // grow around the box's centre, so a bigger button row stays under the text column
            // instead of sliding right into the cover
            double cx = mc.X + mc.W / 2.0;
            mc.H = h;
            mc.W = Math.Round(h * 3.2) + 6.0;
            mc.X = Math.Max(0.0, Math.Round(cx - mc.W / 2.0));
            _card.InvalidateModel();
            _card.SaveModel();
            _card.ApplyLook();
            // the board draws the same template: resize its copy in place so an unapplied drag
            // survives the stepper (RefreshFromCard would start the draft over from the card)
            if (_preview != null) _preview.ResizeModule(ModuleKind.Controls, mc.X, mc.Y, mc.W, mc.H);
        }

        void SetCap(ModuleKind kind, int chars)
        {
            if (chars < 0) chars = 0;
            CardConfig m = _card.Model;
            ModuleConfig mc = m == null ? null : m.Find(kind);
            if (mc == null) return;
            mc.MaxChars = chars;
            if (chars == 0) mc.W = -1;          // no cap: go back to the automatic width
            m.Save(CardConfig.DefaultPath);
            _card.InvalidateModel();
            // Template-size controls live on 画板: refresh the draft first so the page rebuild does
            // not carry the pre-change boxes over.
            if (_preview != null) _preview.RefreshFromCard();
            RebuildAll();
        }

    }
}
