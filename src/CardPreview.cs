// ---------------------------------------------------------------------------
// CardPreview.cs
//
/// The layout board shown at the top of the Look page. It is a *sketch pad*, not a
/// copy of the card: every module is drawn as a plain placeholder box, and edits go
/// into a private draft copy of the model. The real card only changes when the user
/// presses Apply — that is what keeps dragging silky and the card perfectly still.
// ---------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Amc
{
    public class CardPreview : Grid
    {
        /// <summary>Widest the sketch is allowed to grow before it is scaled down again.</summary>
        public double FitWidth = 430;

        /// <summary>Grid the dragged boxes snap to, in model units.</summary>
        public double Snap = 4.0;

        /// <summary>Raised when the user presses Apply (draft committed) or Cancel (draft binned).</summary>
        public event Action ApplyRequested;
        public event Action CancelRequested;

        readonly Canvas _canvas = new Canvas();
        readonly Dictionary<ModuleKind, FrameworkElement> _boxes = new Dictionary<ModuleKind, FrameworkElement>();
        readonly Line _guideV = new Line { Stroke = new SolidColorBrush(Fade(StudioPalette.Gold, 190)), StrokeThickness = 1, Visibility = Visibility.Collapsed };
        readonly Line _guideH = new Line { Stroke = new SolidColorBrush(Fade(StudioPalette.Gold, 190)), StrokeThickness = 1, Visibility = Visibility.Collapsed };
        CardWindow _card;
        CardConfig _draft;
        CardConfig _applied;   // what the card looked like before the last Apply (Cancel undoes it)
        LayoutResult _lay;
        double _s = 1.0;
        double _padX, _padY;

        ModuleKind? _drag;
        /// <summary>Background margin baked into the current board layout. Dragging an
        /// auto-placed module seeds from its rect, so the rect has to lose this first or
        /// every drag would write the margin into the template and it would drift.</summary>
        double _margin;
        bool _started;
        Point _grab;
        double _seedX, _seedY, _startX, _startY;
        // The sketch is drawn on the same ink-green stock as the studio: celadon drafting
        // ink and a breath of wash replace the old white-on-black wireframe.
        readonly Brush _boxStroke = new SolidColorBrush(Fade(StudioPalette.Teal, 198));
        readonly Brush _boxFill = new SolidColorBrush(Fade(StudioPalette.Teal, 36));
        readonly Brush _labelBrush = new SolidColorBrush(StudioPalette.Ink);
        readonly Brush _draftInk = new SolidColorBrush(Fade(StudioPalette.Mix(StudioPalette.Teal, StudioPalette.Muted, 0.45), 96));
        static Color Fade(Color c, byte a) { return Color.FromArgb(a, c.R, c.G, c.B); }
        /// <summary>A faint dotted grid, like an editor's layout sheet, printed under the boxes.</summary>
        Brush DraftPaper()
        {
            var sheet = new DrawingBrush();
            sheet.TileMode = TileMode.Tile;
            sheet.Viewport = new Rect(0, 0, 15, 15);
            sheet.ViewportUnits = BrushMappingMode.Absolute;
            sheet.Viewbox = new Rect(0, 0, 15, 15);
            sheet.ViewboxUnits = BrushMappingMode.Absolute;
            sheet.Stretch = Stretch.None;
            var dots = new GeometryGroup();
            dots.Children.Add(new EllipseGeometry(new Point(2, 2), 0.8, 0.8));
            sheet.Drawing = new GeometryDrawing(_draftInk, null, dots);
            sheet.Freeze();
            return sheet;
        }

        public CardPreview()
        {
            Children.Add(_canvas);
            HorizontalAlignment = HorizontalAlignment.Center;
            VerticalAlignment = VerticalAlignment.Top;
            _canvas.Background = DraftPaper();
            _canvas.MouseLeftButtonDown += OnDown;
            _canvas.MouseMove += OnMove;
            _canvas.MouseLeftButtonUp += OnUp;
            _canvas.MouseRightButtonDown += OnRightDown;
        }

        public bool HasDraft
        {
            get { return _draft != null; }
        }

        // -- draft lifecycle ---------------------------------------------------

        /// <summary>Start (or restart) a draft from the card's live model.</summary>
        public void BeginDraft(CardWindow card)
        {
            BeginDraft(card, null);
        }

        /// <summary>
        /// Start a draft from a snapshot taken earlier (see <see cref="DraftSnapshot"/>), falling back
        /// to the card's live model when there is nothing to carry. Switching stops rebuilds the whole
        /// look page; without this the unsaved drag you just made would be thrown away on every click.
        /// </summary>
        public void BeginDraft(CardWindow card, CardConfig carry)
        {
            _card = card;
            _draft = carry != null ? carry.Clone() : (card == null ? null : card.Model.Clone());
            Rebuild();
        }

        /// <summary>A copy of the working draft, so it survives a rebuild of its host page.</summary>
        public CardConfig DraftSnapshot()
        {
            return _draft == null ? null : _draft.Clone();
        }

        /// <summary>
        /// Resize one module inside the draft and repaint. The size steppers write the live template
        /// (so the card changes at once), and this keeps the board showing exactly that -- without
        /// starting from the live model, which would throw away a drag that has not been applied yet.
        /// </summary>
        public void ResizeModule(ModuleKind kind, double x, double y, double w, double h)
        {
            if (_draft == null) return;
            ModuleConfig mc = _draft.Find(kind);
            if (mc == null) return;
            mc.X = x;
            mc.Y = y;
            mc.W = w;
            mc.H = h;
            Rebuild();
        }

        /// <summary>Discard the draft and go back to what the card is actually using.</summary>
        /// <summary>
        /// Cancel means "undo": if an Apply already happened, the card goes back to the template it
        /// had before that Apply (and that is written to disk again). With no Apply yet it simply
        /// drops the working draft.
        /// </summary>
        public void Revert()
        {
            if (_card == null) return;
            if (_card.RestorePreviousModel())
            {
                _applied = null;
                _draft = _card.Model.Clone();
                Rebuild();
                return;
            }
            if (_applied != null)
            {
                CardConfig live = _card.Model;
                live.Modules.Clear();
                for (int i = 0; i < _applied.Modules.Count; i++) live.Modules.Add(_applied.Modules[i].Clone());
                _applied = null;
                _card.InvalidateModel();
                _card.SaveModel();
                LyricsService.Log("board cancel -> restored template");
            }
            _draft = _card.Model.Clone();
            Rebuild();
        }

        /// <summary>Push the draft onto the card and make it permanently active.</summary>
        public void Commit()
        {
            LyricsService.Log("board apply drafts=" + (_draft == null ? -1 : _draft.Modules.Count));
            if (_card == null || _draft == null) return;
            CardConfig live = _card.Model;
            _applied = live.Clone();                          // memory fallback
            _card.StorePreviousModel(live.Clone());           // survives the rebuild after Apply
            live.Modules.Clear();
            for (int i = 0; i < _draft.Modules.Count; i++) live.Modules.Add(_draft.Modules[i].Clone());
            _card.InvalidateModel();
            _draft = _card.Model.Clone();
            Rebuild();
        }

        public void RaiseApply()
        {
            Commit();
            if (ApplyRequested != null) ApplyRequested();
        }

        public void RaiseCancel()
        {
            Revert();
            if (CancelRequested != null) CancelRequested();
        }

        // -- drawing -----------------------------------------------------------

        void Rebuild()
        {
            _canvas.Children.Clear();
            _boxes.Clear();
            if (_draft == null || _card == null) return;

            CardMetrics baseMetrics = _card.Metrics();
            double s = _card.ScaleValue;
            // The card lays out at 1:1 and multiplies once, via its LayoutTransform. Computing the
            // board from *scaled* metrics and then multiplying by _s again scaled everything twice,
            // which is why the board's boxes were smaller than the card's for the same template.
            CardConfig effective = _draft.Clone();
            effective.ResolveMaxCharsWidths();
            LayoutResult lay = LayoutEngine.Compute(effective, baseMetrics, true);

            // Draw the board at the card's own scale, 1:1. Shrinking the board to fit its panel
            // made every comparison a guess ("looks bigger / looks longer"); at 1:1 a box is the
            // same number of pixels as the card, and the panel scrolls when a template is wide.

            _s = Math.Max(0.05, s);
            _margin = baseMetrics.Margin > 0 ? baseMetrics.Margin : 0;
            _lay = lay;
            // The card's own Border padding is where content really starts; the board must use the
            // same origin or every box sits (16,12) model units away from where the card draws it.
            CardMetrics sm = LayoutEngine.Scaled(baseMetrics, s);
            // The card is padding-free now: its content origin IS the window origin, so the board
            // must not add any inset either. Keep the fields (drag maths reads them) at zero.
            _padX = 0.0;
            _padY = 0.0;

            _canvas.Width = lay.CardW * _s;
            _canvas.Height = lay.CardH * _s;
            _canvas.Clip = new RectangleGeometry(new Rect(0, 0, _canvas.Width, _canvas.Height), 11, 11);
            Width = _canvas.Width;
            Height = _canvas.Height;

            Border frame = new Border
            {
                Width = _canvas.Width,
                Height = _canvas.Height,
                CornerRadius = new CornerRadius(11),
                Background = Brushes.Transparent,
                BorderBrush = new SolidColorBrush(Fade(StudioPalette.Brass, 150)),
                BorderThickness = new Thickness(1),
                IsHitTestVisible = false
            };
            _canvas.Children.Add(frame);

            for (int i = 0; i < _draft.Modules.Count; i++)
            {
                ModuleConfig mc = _draft.Modules[i];
                if (!mc.Enabled) continue;
                ModuleRect r;
                if (!lay.TryFind(mc.Kind, out r)) continue;

                FrameworkElement box;
                // The disc turns into a square sleeve the moment the shape setting says so; the
                // board has to show that, otherwise the preview lies about the card above it.
                if (mc.Kind == ModuleKind.Cover) box = CoverBox(r, _card == null || _card.IsRoundArt);
                else if (mc.Kind == ModuleKind.Title) box = Placeholder(Strings.T("mod.title"), r);
                else if (mc.Kind == ModuleKind.Artist) box = Placeholder(Strings.T("mod.artist"), r);
                else if (mc.Kind == ModuleKind.Album) box = Placeholder(Strings.T("mod.album"), r);
                else if (mc.Kind == ModuleKind.Lyrics) box = Placeholder(Strings.T("mod.lyrics"), r);
                else if (mc.Kind == ModuleKind.Progress) box = Placeholder(Strings.T("mod.progress"), r);
                else if (mc.Kind == ModuleKind.Controls) box = Placeholder(Strings.T("mod.controls"), r);
                else if (mc.Kind == ModuleKind.MusicBars) box = Placeholder(Strings.T("mod.bars"), r);
                else box = Placeholder(Strings.T("mod.button"), r);

                box.Tag = mc.Kind;
                Canvas.SetLeft(box, (r.X + _padX) * _s);
                Canvas.SetTop(box, (r.Y + _padY) * _s);
                _canvas.Children.Add(box);
                _boxes[mc.Kind] = box;
            }

            _canvas.Children.Add(_guideV);
            _canvas.Children.Add(_guideH);
        }

        /// <summary>Cover sketch: a disc (circle mode) or the square sleeve, sized to the module.</summary>
        FrameworkElement CoverBox(ModuleRect r, bool round)
        {
            double w = Math.Max(2.0, r.W * _s);
            double h = Math.Max(2.0, r.H * _s);
            var wrap = new Grid { Width = w, Height = h, Background = Brushes.Transparent };
            if (round)
            {
                double d = Math.Min(w, h);
                wrap.Children.Add(new Ellipse
                {
                    Width = d,
                    Height = d,
                    Stroke = _boxStroke,
                    StrokeThickness = 1,
                    Fill = _boxFill
                });
            }
            else
            {
                wrap.Children.Add(new Border
                {
                    Width = w,
                    Height = h,
                    CornerRadius = new CornerRadius(3),
                    BorderBrush = _boxStroke,
                    BorderThickness = new Thickness(1),
                    Background = _boxFill
                });
            }
            return wrap;
        }

        FrameworkElement Placeholder(string label, ModuleRect r)
        {
            double w = Math.Max(2.0, r.W * _s);
            double h = Math.Max(2.0, r.H * _s);

            var border = new Border
            {
                Width = w,
                Height = h,
                CornerRadius = new CornerRadius(3),
                BorderBrush = _boxStroke,
                BorderThickness = new Thickness(1),
                Background = _boxFill
            };
            border.Child = new TextBlock
            {
                Text = label,
                FontSize = Math.Max(7.0, Math.Min(h * 0.45, Math.Max(9.0, 11.0 * _s))),
                Foreground = _labelBrush,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false
            };
            return border;
        }

        // -- right-click on a module -------------------------------------------

        void OnRightDown(object sender, MouseButtonEventArgs e)
        {
            if (_draft == null) return;
            ModuleKind? kind = KindOf(e.OriginalSource);
            if (kind == null) return;
            ContextMenu m = BuildModuleMenu(kind.Value);
            m.PlacementTarget = this;
            m.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
            MenuTheme.Apply(m);
            m.IsOpen = true;
            e.Handled = true;
        }

        /// <summary>The "add module" list on its own, for the button under the board.</summary>
        public void ShowAddMenu()
        {
            if (_draft == null) return;
            ContextMenu m = new ContextMenu();
            for (int k = 0; k < Enum.GetValues(typeof(ModuleKind)).Length; k++)
            {
                ModuleKind kk = (ModuleKind)k;
                ModuleConfig exist = _draft.Find(kk);
                if (exist != null && exist.Enabled) continue;
                MenuItem item = new MenuItem { Header = Label(kk) };
                ModuleKind captured = kk;
                item.Click += delegate { SetEnabled(captured, true); };
                m.Items.Add(item);
            }
            if (m.Items.Count == 0) m.Items.Add(new MenuItem { Header = Strings.T("menu.allPlaced"), IsEnabled = false });
            m.PlacementTarget = this;
            m.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
            MenuTheme.Apply(m);
            m.IsOpen = true;
        }

        /// <summary>Per-module menu: show/hide, delete, and add another module back.</summary>
        ContextMenu BuildModuleMenu(ModuleKind kind)
        {
            ContextMenu m = new ContextMenu();
            ModuleConfig mc = _draft.Find(kind);

            MenuItem head = new MenuItem { Header = Label(kind), IsEnabled = false };
            m.Items.Add(head);
            m.Items.Add(new Separator());

            bool on = mc != null && mc.Enabled;
            MenuItem toggle = new MenuItem { Header = on ? Strings.T("menu.hideModule") : Strings.T("menu.showModule") };
            toggle.Click += delegate { SetEnabled(kind, !on); };
            m.Items.Add(toggle);

            MenuItem del = new MenuItem { Header = Strings.T("menu.deleteModule"), IsEnabled = on };
            del.Click += delegate { SetEnabled(kind, false); };
            m.Items.Add(del);

            m.Items.Add(new Separator());
            MenuItem add = new MenuItem { Header = Strings.T("menu.addModule") };
            for (int k = 0; k < Enum.GetValues(typeof(ModuleKind)).Length; k++)
            {
                ModuleKind kk = (ModuleKind)k;
                ModuleConfig exist = _draft.Find(kk);
                if (exist != null && exist.Enabled) continue;   // already on the card
                MenuItem item = new MenuItem { Header = Label(kk) };
                ModuleKind captured = kk;
                item.Click += delegate { SetEnabled(captured, true); };
                add.Items.Add(item);
            }
            add.IsEnabled = add.Items.Count > 0;
            m.Items.Add(add);
            return m;
        }

        /// <summary>
        /// Re-seed the draft from the card's current template. Used by the board's 刷新 button:
        /// edits made elsewhere (bar length, cover size, the length caps in the look page) live on
        /// the card, and without this the board keeps showing the copy it started with.
        /// </summary>
        public void RefreshFromCard()
        {
            if (_card == null) return;
            CardConfig live = _card.Model;
            _draft = live == null ? null : live.Clone();
            _applied = _draft == null ? null : _draft.Clone();
            Rebuild();
        }

        /// <summary>Redraw from the draft with the card's current metrics (fonts, cover size).</summary>
        public void RefreshMetrics()
        {
            if (_draft != null) Rebuild();
        }

        /// <summary>Character cap of a module in the draft (0 = no cap).</summary>
        public int MaxCharsOf(ModuleKind kind)
        {
            ModuleConfig mc = _draft == null ? null : _draft.Find(kind);
            return mc == null ? 0 : mc.MaxChars;
        }

        /// <summary>
        /// Set the character cap of a text module. With W left on auto the cap drives the box
        /// width, so the frame in the board and the card end up the same size; 0 restores auto.
        /// </summary>
        public void SetMaxChars(ModuleKind kind, int chars)
        {
            if (_draft == null) return;
            ModuleConfig mc = _draft.Find(kind);
            if (mc == null) return;
            mc.MaxChars = Math.Max(0, Math.Min(80, chars));
            if (mc.MaxChars == 0) mc.W = -1;
            Rebuild();
            if (_card != null) _card.InvalidateModel();
        }

        void SetEnabled(ModuleKind kind, bool on)
        {
            if (_draft == null) return;
            ModuleConfig mc = _draft.Find(kind);
            if (mc == null)
            {
                mc = new ModuleConfig(kind);
                _draft.Modules.Add(mc);
            }
            mc.Enabled = on;
            Rebuild();
            if (_card != null) _card.InvalidateModel();
        }

        static string Label(ModuleKind k)
        {
            switch (k)
            {
                case ModuleKind.Cover: return Strings.T("mod.cover");
                case ModuleKind.Title: return Strings.T("mod.title");
                case ModuleKind.Artist: return Strings.T("mod.artist");
                case ModuleKind.Album: return Strings.T("mod.album");
                case ModuleKind.Lyrics: return Strings.T("mod.lyrics");
                case ModuleKind.Progress: return Strings.T("mod.progress");
                case ModuleKind.Controls: return Strings.T("mod.controls");
                case ModuleKind.MusicBars: return Strings.T("mod.bars");
            }
            return k.ToString();
        }

        // -- dragging ----------------------------------------------------------

        void OnDown(object sender, MouseButtonEventArgs e)
        {
            if (_draft == null || _lay == null) return;
            ModuleKind? kind = KindOf(e.OriginalSource);
            if (kind == null) return;
            ModuleRect r;
            if (!_lay.TryFind(kind.Value, out r)) return;
            ModuleConfig mc = _draft.Find(kind.Value);
            if (mc == null) return;

            // seed lazily: a click that never moves must leave the draft untouched
            _seedX = double.IsNaN(mc.X) ? Math.Max(0.0, r.X - _margin) : mc.X;
            _seedY = double.IsNaN(mc.Y) ? Math.Max(0.0, r.Y - _margin) : mc.Y;
            _startX = _seedX;
            _startY = _seedY;
            _started = false;
            _drag = kind;
            _grab = e.GetPosition(_canvas);
            _canvas.CaptureMouse();
            e.Handled = true;
        }

        void OnMove(object sender, MouseEventArgs e)
        {
            if (_drag == null || _draft == null) return;
            Point p = e.GetPosition(_canvas);

            if (!_drag.HasValue || e.LeftButton != MouseButtonState.Pressed) return;

            if (!_started)
            {
                if (Math.Abs(p.X - _grab.X) < 3.0 && Math.Abs(p.Y - _grab.Y) < 3.0) return;
                ModuleConfig seed = _draft.Find(_drag.Value);
                if (seed != null)
                {
                    seed.X = _seedX;
                    seed.Y = _seedY;
                }
                _started = true;
            }

            double mx = _startX + (p.X - _grab.X) / _s;
            double my = _startY + (p.Y - _grab.Y) / _s;

            ShowGuides(mx, my);
            if (Snap > 0.5)
            {
                mx = Math.Round(mx / Snap) * Snap;
                my = Math.Round(my / Snap) * Snap;
            }

            // No clamping to the current content box: modules may be dragged outside it and the
            // card is expected to grow with them. Only a sanity bound so a stuck pointer cannot
            // write absurd numbers into the template.
            if (mx < -2000) mx = -2000; else if (mx > 6000) mx = 6000;
            if (my < -2000) my = -2000; else if (my > 6000) my = 6000;

            ModuleConfig mc = _draft.Find(_drag.Value);
            if (mc == null) return;
            if (Math.Abs(mc.X - mx) < 0.01 && Math.Abs(mc.Y - my) < 0.01) return;
            mc.X = mx;
            mc.Y = my;
            Rebuild();
        }

        void OnUp(object sender, MouseButtonEventArgs e)
        {
            _drag = null;
            _started = false;
            _guideV.Visibility = Visibility.Collapsed;
            _guideH.Visibility = Visibility.Collapsed;
            _canvas.ReleaseMouseCapture();
            Rebuild();
        }

        void ShowGuides(double mx, double my)
        {
            _guideV.Visibility = Visibility.Collapsed;
            _guideH.Visibility = Visibility.Collapsed;
            if (_draft == null || _lay == null) return;

            const double tol = 2.0;
            for (int i = 0; i < _draft.Modules.Count; i++)
            {
                ModuleConfig other = _draft.Modules[i];
                if (!other.Enabled || _drag == other.Kind) continue;
                ModuleRect or;
                if (!_lay.TryFind(other.Kind, out or)) continue;

                if (Math.Abs(or.X - mx) < tol || Math.Abs(or.X + or.W * 0.5 - mx) < tol)
                {
                    double gx = (or.X + _padX) * _s;
                    _guideV.X1 = gx;
                    _guideV.X2 = gx;
                    _guideV.Y1 = 0;
                    _guideV.Y2 = _canvas.Height;
                    _guideV.Visibility = Visibility.Visible;
                }
                if (Math.Abs(or.Y - my) < tol || Math.Abs(or.Y + or.H * 0.5 - my) < tol)
                {
                    double gy = (or.Y + _padY) * _s;
                    _guideH.Y1 = gy;
                    _guideH.Y2 = gy;
                    _guideH.X1 = 0;
                    _guideH.X2 = _canvas.Width;
                    _guideH.Visibility = Visibility.Visible;
                }
            }
        }

        static ModuleKind? KindOf(object source)
        {
            var el = source as FrameworkElement;
            while (el != null)
            {
                if (el.Tag is ModuleKind) return (ModuleKind)el.Tag;
                el = el.Parent as FrameworkElement;
            }
            return null;
        }
    }
}
