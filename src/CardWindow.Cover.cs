// ---------------------------------------------------------------------------
// CardWindow.Cover.cs
//
/// Cover art pipeline: picking artwork out of the session, the fallback when the
// player hands us nothing, the saturation/contrast bake, and the vinyl spin.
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
        // Slow vinyl-style spin. One turn takes 36 s so it reads as drift, not motion.
        // Paused with the music and reset when the card goes back to the idle state.
        void SpinResume()
        {
            if (!_cfg.ArtSpin) return;
            if (!_spinOn)
            {
                _spinOn = true;
                LyricsService.Log("art spin start");
            }
        }

        void SpinPause()
        {
            _spinOn = false;
        }

        void SpinStop()
        {
            _spinOn = false;
            _spinAngle = 0.0;
            if (_artRotate != null)
            {
                try { _artRotate.ApplyAnimationClock(RotateTransform.AngleProperty, null); } catch { }
                _artRotate.Angle = 0;
            }
        }

        // ---- artwork fallback -------------------------------------------------
        // A player can publish a track and never hand out a thumbnail (Kugou does this for some
        // records). After a short grace period we ask an online source once per track and paint
        // whatever comes back; a real thumbnail from the player always takes precedence.
        string _artFallbackKey;
        string _artProbeKey;
        DateTime _artProbeAt;
        bool _artFetching;
        DateTime _artFallbackAt = DateTime.MinValue;

        void TryCoverFallback(Snapshot np, string artist, DateTime now)
        {
            if (string.IsNullOrEmpty(np.Title)) return;
            string key = np.Key ?? "";
            if (key != _artProbeKey)
            {
                _artProbeKey = key;
                _artProbeAt = now;
                return;
            }
            if (_artFetching) return;
            // Kugou hands out its "no cover" disc for a while and then publishes the real sleeve
            // minutes later, so a finished attempt must not block the key for good -- retry slowly.
            if (_artFallbackKey == key && (now - _artFallbackAt).TotalSeconds < 20.0) return;
            // Wait longer than Smtc's 2 s artwork settle window. While the poll is still deciding,
            // Art is null on purpose, and firing the online lookup then put a look-alike sleeve on
            // the card a beat before the player's own (correct) one arrived.
            if ((now - _artProbeAt).TotalSeconds < 2.6) return;

            _artFetching = true;
            string title = np.Title;
            var th = new System.Threading.Thread(delegate()
            {
                string album = np.Album ?? "";
                byte[] bytes = CoverArt.Fetch(title, artist, album);
                Dispatcher.BeginInvoke(new Action(delegate()
                {
                    _artFetching = false;
                    _artFallbackAt = DateTime.Now;
                    if (bytes == null)
                    {
                        _artFallbackKey = key;
                        return;
                    }
                    Snapshot cur = _smtc.Current;
                    if (cur == null || (cur.Key ?? "") != key) return;
                    _artFallbackKey = key;
                    _lastArt = null;
                    LyricsService.Log("art fallback " + bytes.Length + " bytes");
                    // A payload that will not decode must not survive in CoverArt's cache: it would
                    // be handed back for this track forever, and the card would never recover.
                    if (!ApplyArt(bytes))
                    {
                        CoverArt.Evict(bytes);
                        LyricsService.Log("art fallback dropped (undecodable)");
                    }
                }));
            });
            th.IsBackground = true;
            th.Name = "cover-fallback";
            th.Start();
        }

        bool ApplyArt(byte[] bytes)
        {
            try
            {
                // Some players/servers ship JPEGs whose APP1 segment makes WIC refuse the file; the
                // same bytes decode once it is gone (see CoverArt.StripBrokenExif).
                bytes = CoverArt.StripBrokenExif(bytes);
                var bi = new BitmapImage();
                bi.BeginInit();
                // NOTE: BitmapCreateOptions.IgnoreImageCache + OnLoad + StreamSource throws
                // ArgumentNullException("key") in ImagingCache.RemoveFromCache on .NET Fx.
                bi.CacheOption = BitmapCacheOption.OnLoad;
                bi.DecodePixelWidth = 192;
                // OnLoad copies the pixels, so the stream can go as soon as EndInit returns:
                // leaving it open keeps the whole encoded payload alive until the GC gets to it.
                var src = new MemoryStream(bytes);
                try
                {
                    bi.StreamSource = src;
                    bi.EndInit();
                }
                finally { src.Dispose(); }
                bi.Freeze();

                BitmapSource shown = bi;
                if (_cfg.ArtTint || _cfg.ArtSat < 0.999 || _cfg.ArtBlackAlpha < 0.999 || _cfg.ArtHiCut > 0.0005
                    || _cfg.ArtBrightness != 1.0 || _cfg.ArtContrast != 1.0 || _cfg.ArtWarmth != 0.0
                    || _cfg.ArtHue != 0.0 || _cfg.ArtVignette > 0.0005)
                {
                    ArtTune tune = new ArtTune();
                    tune.Sat = _cfg.ArtSat; tune.FloorA = _cfg.ArtBlackAlpha; tune.HiCut = _cfg.ArtHiCut;
                    tune.Brightness = _cfg.ArtBrightness; tune.Contrast = _cfg.ArtContrast;
                    tune.Warmth = _cfg.ArtWarmth; tune.Vignette = _cfg.ArtVignette;
                    tune.HueRad = _cfg.ArtHue * Math.PI / 180.0;
                    tune.Tint = _cfg.ArtTint;
                    tune.TintMix = _cfg.ArtTintMix;
                    Color cd, cl;
                    if (ParseHex(_cfg.ArtTintDark, out cd)) { tune.TintDarkR = cd.R; tune.TintDarkG = cd.G; tune.TintDarkB = cd.B; }
                    if (ParseHex(_cfg.ArtTintLight, out cl)) { tune.TintLightR = cl.R; tune.TintLightG = cl.G; tune.TintLightB = cl.B; }
                    shown = FadeArt(bi, tune);
                }
                if (_cfg.ArtBlur > 0.01) shown = BlurImage(shown, _cfg.ArtBlur);
                double luma = AverageLuma(shown);
                if (luma >= 0.56) _artBright = true;
                else if (luma <= 0.46) _artBright = false;

                LyricsService.Log("art apply " + bytes.Length + " bytes");
                var brush = new ImageBrush(shown) { Stretch = Stretch.UniformToFill };
                // Cross-fade: the base ellipse keeps the *old* cover and the new artwork lands on the
                // overlay, fading in. Whatever delay the image brush needs before it paints, the
                // frame still shows the old disc instead of an empty one. The commit (copy the
                // overlay brush down, drop the overlay) happens in Tick once it is fully opaque.
                // Atomic swap. A cross-fade sounded safer, but blending two album covers reads as a
                // ghost/again-flash on screen; the old cover simply stays until this assignment and
                // disappears in the same UI turn, which is what "no flash" means for a 96 px disc.
                bool firstCover = _artEllipse.Fill == null;
                if (_artTop != null)
                {
                    _artTop.BeginAnimation(UIElement.OpacityProperty, null);
                    _artTop.Opacity = 0.0;
                    _artTop.Fill = null;
                }
                _artEllipse.Fill = brush;
                if (_artSquare != null) _artSquare.Fill = brush;
                _artBrush = brush;
                if (firstCover) FadeIn(_artEllipse, 280);
                _artEllipse.Opacity = 1.0;
                _artPending = false;
                _artHost.Opacity = 1.0;
                LyricsService.Log("art shown");

                var c = AverageColor(bi);
                _artBg = Color.FromArgb(238,
                    (byte)Math.Min(255, 12 + c.R * 0.16),
                    (byte)Math.Min(255, 12 + c.G * 0.16),
                    (byte)Math.Min(255, 14 + c.B * 0.18));
                _hasArtBg = true;
                ApplyBackdrop();
                if (_cfg.BarsAdaptMode == "cover") Render();
                if (_coverSpectrum != null) _coverSpectrum.SetColor(ResolveRadialColour());
                return true;
            }
            catch (Exception ex)
            {
                // A half-decoded bitmap can throw anywhere in here. Returning false lets the caller
                // forget the bytes so the next tick tries again -- otherwise _lastArt already matched
                // and the disc stayed empty until the app was restarted.
                LyricsService.Log("applyart fail " + ex.GetType().Name + " " + ex.Message + "\n" + ex.StackTrace);
                return false;
            }
        }

        static Color AverageColor(BitmapSource src)
        {
            try
            {
                var conv = new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0);
                conv.Freeze();
                int w = Math.Min(64, conv.PixelWidth), h = Math.Min(64, conv.PixelHeight);
                int stride = w * 4;
                var px = new byte[stride * h];
                conv.CopyPixels(new Int32Rect(0, 0, w, h), px, stride, 0);
                long r = 0, g = 0, b = 0, n = 0;
                for (int i = 0; i < px.Length; i += 4)
                {
                    byte b0 = px[i], g0 = px[i + 1], r0 = px[i + 2];
                    if (r0 + g0 + b0 < 24) continue;
                    b += b0; g += g0; r += r0; n++;
                }
                if (n == 0) return Color.FromRgb(30, 30, 34);
                return Color.FromRgb((byte)(r / n), (byte)(g / n), (byte)(b / n));
            }
            catch { return Color.FromRgb(30, 30, 34); }
        }

        /// <summary>Perceived brightness (0..1) of the bitmap the disc actually shows.</summary>
        static double AverageLuma(BitmapSource src)
        {
            try
            {
                var conv = new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0);
                conv.Freeze();
                int w = Math.Min(64, conv.PixelWidth), h = Math.Min(64, conv.PixelHeight);
                int stride = w * 4;
                var px = new byte[stride * h];
                conv.CopyPixels(new Int32Rect(0, 0, w, h), px, stride, 0);
                double sum = 0.0;
                int n = 0;
                for (int i = 0; i < px.Length; i += 4)
                {
                    double b0 = px[i], g0 = px[i + 1], r0 = px[i + 2];
                    sum += 0.2126 * r0 + 0.7152 * g0 + 0.0722 * b0;
                    n++;
                }
                return n == 0 ? 0.0 : sum / (n * 255.0);
            }
            catch { return 0.0; }
        }

        /// <summary>Rebuild the context menu after an interface-language change.</summary>
        public void Relang()
        {
            Title = Strings.T("app.title");
            _card.ContextMenu = BuildMenu();
            // the replaced menu and its item handlers are otherwise kept alive forever
            if (TrayRef != null) TrayRef.Relang();
        }

        /// <summary>True when a media session is currently being shown.</summary>
        public bool HasSession
        {
            get { return _smtc != null && _smtc.Current.Has; }
        }

        /// <summary>Switch interface language from the context menu (0 = follow system).</summary>
        public void SetLang(int lang)
        {
            LyricsService.Log("set lang " + lang);
            _cfg.Lang = lang;
            _cfg.Save();
            Strings.Resolve(lang);
            Relang();
        }

        public void ExportLyrics()
        {
            int written, existed, skipped;
            string dir;
            try { dir = LyricsService.ExportToLocal(out written, out existed, out skipped); }
            catch { return; }
            LyricsService.Log("export lrc -> " + dir + " written=" + written + " existed=" + existed + " skipped=" + skipped);
            if (TrayRef != null)
                TrayRef.Balloon(Strings.T("export.title"), Strings.F("export.body", written, existed, skipped));
        }

        public void Refetch()
        {
            var np = _smtc.Current;
            if (np == null || !np.Has) return;
            string artistOut, albumOut;
            TextUtil.SplitArtistAlbum(np.Artist, out artistOut, out albumOut);
            string t = np.Title, a = artistOut;
            double dur = np.Dur.TotalSeconds;
            ShowWaiting("♪ Searching lyrics…");
            _lineText = "♪ Searching lyrics…";
            var th = new System.Threading.Thread(delegate ()
            {
                LyricDoc doc = null;
                try { doc = _lyr.Get(t, a, dur, true); }
                catch { doc = null; }
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    string oldMatched = _doc == null ? "<null>" : _doc.Matched;
                    int oldLines = _doc == null ? 0 : _doc.Lines.Count;
                    bool changed = _doc == null || doc == null || !string.Equals(_doc.Matched, doc.Matched, StringComparison.Ordinal)
                        || _doc.Lines.Count != doc.Lines.Count;
                    LyricsService.Log("doc apply via=manual matched=" + (doc == null ? "<null>" : doc.Matched)
                        + " lines=" + (doc == null ? 0 : doc.Lines.Count)
                        + " score=" + (doc == null ? 0 : doc.Score).ToString("0.###", CultureInfo.InvariantCulture)
                        + " changed=" + (changed ? "1" : "0") + " old=" + oldMatched + "/" + oldLines);
                    _doc = doc;
                    _docKey = t + "|" + a;
                    _pendingKey = "";
                    _lineIdx = -1;
                    if (doc == null || doc.Lines.Count == 0)
                    {
                        if (doc != null && doc.Instrumental)
                        {
                            _lineText = TxtInstr;
                            ShowWaiting(TxtInstr);
                        }
                        else
                        {
                            _lineText = TxtNone;
                            ShowWaiting(TxtNone);
                        }
                    }
                    else
                    {
                        _lineText = "";
                        _lineShownIdx = -1;
                    }
                }));
            });
            th.IsBackground = true;
            th.Start();
        }
    }
}
