// ---------------------------------------------------------------------------
// CardWindow.Model.cs
//
/// The card model: loading it, saving it, the undo copy and the metrics derived from it.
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

        // width taken by everything except the text column: padding + border + gap + cover
        public double CardBase()
        {
            return CardPadX * 2 + CardBorder * 2 + ColGap + _cfg.ArtSize;
        }

        // natural (100%) width of the text column
        public double NaturalCol()
        {
            return CardW - CardBase();
        }

        public double CardWidthNow()
        {
            return (_card != null && _card.Width > 1) ? _card.Width : CardW;
        }

        /// <summary>The live model: the board edits this, the card renders it.</summary>
        public CardConfig Model
        {
            get
            {
                if (_model == null) _model = CardModel();
                return _model;
            }
        }

        /// <summary>Direct edit hook for the board: change Model, then ask for a re-render.</summary>
        /// <summary>Drop the cached template and load it again. Toggling a template flag mutates the
        /// file; anything still holding the old instance would otherwise keep rendering the old flag.</summary>
        public void ReloadModel()
        {
            _model = null;
            LyricsService.Log("model reload inline=" + (Model != null && Model.TitleArtistInline ? "1" : "0"));
            Render();
        }

        public void InvalidateModel()
        {
            LyricsService.Log("model invalidate -> re-render");
            Render();
        }

        public CardConfig CardModel()
        {
            // Sizes come from the metrics, never pinned into the model: a pinned 96 px cover or
            // 3 px bar would stay at desktop size when the board renders the same model smaller.
            // The template comes from layout.ini; a missing file falls back to the factory look.
            return CardConfig.LoadOr(CardConfig.DefaultPath);
        }

        /// <summary>
        /// Persist the live template (called after the board applies a draft). The previous file is
        /// kept as layout.prev.ini so Cancel can put the card back the way it was.
        /// </summary>
        public bool SaveModel()
        {
            CardConfig m = Model;
            if (m == null) return false;
            try
            {
                string path = CardConfig.DefaultPath;
                if (System.IO.File.Exists(path)) System.IO.File.Copy(path, path + ".prev", true);
            }
            catch (Exception) { }
            return m.Save(CardConfig.DefaultPath);
        }

        /// <summary>Stash a template as the "before" state so Cancel can return to it.</summary>
        public void StorePreviousModel(CardConfig model)
        {
            if (model == null) return;
            model.Save(CardConfig.DefaultPath + ".prev");
            _hasUndo = true;
        }

        /// <summary>Undo the last applied template. False when there is nothing to go back to.</summary>
        public bool RestorePreviousModel()
        {
            string prev = CardConfig.DefaultPath + ".prev";
            // No Apply in this session = nothing to undo. Without this guard a Cancel would
            // restore whatever layout.ini.prev happens to be lying around (it survives restarts).
            if (!_hasUndo) return false;
            try
            {
                if (!System.IO.File.Exists(prev)) return false;
                CardConfig old = CardConfig.Parse(System.IO.File.ReadAllText(prev, System.Text.Encoding.UTF8));
                CardConfig live = Model;
                live.Modules.Clear();
                for (int i = 0; i < old.Modules.Count; i++) live.Modules.Add(old.Modules[i].Clone());
                live.Save(CardConfig.DefaultPath);
                InvalidateModel();
                _hasUndo = false;
                try { System.IO.File.Delete(prev); } catch (Exception) { }
                LyricsService.Log("board cancel -> restored template from layout.ini.prev");
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>Metrics for the current look: fonts follow the scale sliders; the column width is fixed.</summary>
        public CardMetrics Metrics()
        {
            CardMetrics m = new CardMetrics();
            m.ArtSize = _cfg.ArtSize;
            m.Margin = _cfg.BgMargin > 0 ? _cfg.BgMargin : 0;
            m.BarThickness = _cfg.BarThickness;
            m.TitleFont = _baseTitleSize * _cfg.TitleScale;
            m.ArtistFont = _baseArtistSize * _cfg.ArtistScale;
            m.LyricFont = _baseLyricSize * _cfg.LyricScale;
            m.LyricRows = LyricSingle.RowCount(_cfg.LyricMulti, _cfg.LyricRows, _cfg.LyricSingleExtra);
            m.LyricRowH = LyricSingle.RowHeightFor(_cfg.LyricMulti, _cfg.LyricSingleExtra,
                m.LyricFont,
                _cfg.LyricMulti ? _cfg.LyricLineGap : _cfg.LyricSingleGap,
                _cfg.LyricMulti ? _cfg.LyricActiveScale : _cfg.LyricSingleScale);
            // The text column must NOT follow BarScale. It used to, so shortening the progress bar
            // also pulled the auto-placed cover (and the card's width) leftwards, which looked like
            // the cover moving on its own. Bar length is the Progress module's width and nothing else.
            double col = Math.Max(120, NaturalCol());
            m.CardW = col + CardBase();
            return m;
        }

    }
}
