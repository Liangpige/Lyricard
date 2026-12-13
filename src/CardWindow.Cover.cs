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

        /// <summary>
        /// Average colour of the current cover, used by the "take the cover's colour" theme action.
        /// Sampled on a coarse grid: 24x24 samples are plenty for an average and keep this cheap.
        /// </summary>
        public bool CoverSeed(out Color seed)
        {
            seed = Colors.White;
            BitmapSource src = _artRaw;
            if (src == null) return false;
            try
            {
                BitmapSource f = src.Format == PixelFormats.Bgra32
                    ? src
                    : new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0);
                int w = f.PixelWidth, h = f.PixelHeight;
                if (w <= 0 || h <= 0) return false;
                int stride = w * 4;
                var px = new byte[stride * h];
                f.CopyPixels(px, stride, 0);
                long r = 0, g = 0, b = 0; int n = 0;
                int stepX = Math.Max(1, w / 24), stepY = Math.Max(1, h / 24);
                for (int y = 0; y < h; y += stepY)
                    for (int x = 0; x < w; x += stepX)
                    {
                        int i = y * stride + x * 4;
                        b += px[i]; g += px[i + 1]; r += px[i + 2]; n++;
                    }
                if (n == 0) return false;
                seed = Color.FromRgb((byte)(r / n), (byte)(g / n), (byte)(b / n));
                return true;
            }
            catch { return false; }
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
                _artRaw = bi;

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
                // The frosted panel reads the raw (untuned) cover, so rebuild its background once
                // the new artwork is in. ApplyBackdrop is cheap: it only re-creates brushes.
                if ((_cfg.BgSource ?? "") == "frost") { _frostImg = null; ApplyBackdrop(); }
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
                if (PlayCoverIn()) LogSongAnim("cover");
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
                FollowCoverColour();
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
                try { doc = _lyr.Get(t, a, dur, true, np.Album ?? ""); }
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

        const double HiKnee = 0.62;

        /// <summary>Opacity of the transport row when the pointer is not over the card.
        /// Hovering animates it to 1.0. Was 0.62 before 2026-11-22 (+10 points).</summary>
        const double ControlsIdle = 0.72;

        /// <summary>Everything the cover needs to know about how it should look. One struct so the
        /// pixel loop stays a single pass: adding a slider must not add another traversal.</summary>
        struct ArtTune
        {
            public double Sat, FloorA, HiCut, Brightness, Contrast, Warmth, HueRad, Vignette;
            public bool Tint;
            public double TintDarkR, TintDarkG, TintDarkB, TintLightR, TintLightG, TintLightB, TintMix;
        }

        static bool ParseHex(string hex, out Color c)
        {
            c = Colors.Black;
            if (string.IsNullOrEmpty(hex)) return false;
            string h = hex.Trim().TrimStart('#');
            // The palette writes #AARRGGBB, hand-typed values are usually #RRGGBB. Rejecting the
            // 8-digit form silently dropped every colour picked from the swatches.
            if (h.Length == 8)
            {
                try
                {
                    c = Color.FromArgb(Convert.ToByte(h.Substring(0, 2), 16),
                                       Convert.ToByte(h.Substring(2, 2), 16),
                                       Convert.ToByte(h.Substring(4, 2), 16),
                                       Convert.ToByte(h.Substring(6, 2), 16));
                    return true;
                }
                catch { return false; }
            }
            if (h.Length != 6) return false;
            try
            {
                c = Color.FromRgb(Convert.ToByte(h.Substring(0, 2), 16),
                                  Convert.ToByte(h.Substring(2, 2), 16),
                                  Convert.ToByte(h.Substring(4, 2), 16));
                return true;
            }
            catch { return false; }
        }

        /// <summary>Push the current tint stops through the same pipeline as a new cover.</summary>
        public void SetArtTint(bool on)
        {
            _cfg.ArtTint = on;
            _cfg.SaveDebounced();
            RefreshArt();
        }

        static BitmapSource FadeArt(BitmapSource src, ArtTune t)
        {
            var bgra = new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0);
            int w = bgra.PixelWidth, h = bgra.PixelHeight, stride = w * 4;
            var buf = new byte[stride * h];
            bgra.CopyPixels(buf, stride, 0);
            double maxIn = 0, maxOut = 0, sumIn = 0, sumOut = 0;
            int npx = 0;
            for (int i = 0; i < buf.Length; i += 4)
            {
                double b = buf[i], g = buf[i + 1], r = buf[i + 2], a = buf[i + 3];
                double lum = 0.299 * r + 0.587 * g + 0.114 * b;
                if (lum > maxIn) maxIn = lum;

                // Grading first, so saturation and the highlight knee work on the graded pixel.
                // Brightness is a plain gain, contrast pivots on mid grey, warmth tilts red against
                // blue, and hue rotates in YIQ (no lookup table needed, and it keeps luminance).
                if (t.Brightness != 1.0)
                {
                    r *= t.Brightness; g *= t.Brightness; b *= t.Brightness;
                }
                if (t.Contrast != 1.0)
                {
                    r = (r - 128.0) * t.Contrast + 128.0;
                    g = (g - 128.0) * t.Contrast + 128.0;
                    b = (b - 128.0) * t.Contrast + 128.0;
                }
                if (t.Tint)
                {
                    double tl = (0.299 * r + 0.587 * g + 0.114 * b) / 255.0;
                    if (tl < 0.0) tl = 0.0; else if (tl > 1.0) tl = 1.0;
                    // A slight gamma keeps the deep end from collapsing: a raw linear ramp spends
                    // most of its range on the bright half and the shadow colour barely shows.
                    double g2 = Math.Pow(tl, 0.85);
                    double tr = t.TintDarkR + (t.TintLightR - t.TintDarkR) * g2;
                    double tg = t.TintDarkG + (t.TintLightG - t.TintDarkG) * g2;
                    double tb = t.TintDarkB + (t.TintLightB - t.TintDarkB) * g2;
                    double mix = t.TintMix < 0 ? 0 : (t.TintMix > 1 ? 1 : t.TintMix);
                    r = r + (tr - r) * mix;
                    g = g + (tg - g) * mix;
                    b = b + (tb - b) * mix;
                }
                if (t.Warmth != 0.0)
                {
                    r += t.Warmth * 26.0;
                    b -= t.Warmth * 26.0;
                }
                if (t.HueRad != 0.0)
                {
                    double cs = Math.Cos(t.HueRad), sn = Math.Sin(t.HueRad);
                    double y2 = 0.299 * r + 0.587 * g + 0.114 * b;
                    double i2 = 0.596 * r - 0.274 * g - 0.322 * b;
                    double q2 = 0.211 * r - 0.523 * g + 0.312 * b;
                    double i3 = i2 * cs - q2 * sn;
                    double q3 = i2 * sn + q2 * cs;
                    r = y2 + 0.956 * i3 + 0.621 * q3;
                    g = y2 - 0.272 * i3 - 0.647 * q3;
                    b = y2 - 1.106 * i3 + 1.703 * q3;
                }
                if (r < 0) r = 0; else if (r > 255) r = 255;
                if (g < 0) g = 0; else if (g > 255) g = 255;
                if (b < 0) b = 0; else if (b > 255) b = 255;
                lum = 0.299 * r + 0.587 * g + 0.114 * b;
                sumIn += lum;
                // With a duotone ramp the hue is decided by the two stops, so the saturation slider is
                // disabled in the UI and must not fight the ramp here either.
                double satUse = t.Tint ? 1.0 : t.Sat;
                r = lum + (r - lum) * satUse;
                g = lum + (g - lum) * satUse;
                b = lum + (b - lum) * satUse;
                // Soft highlight rolloff: leave everything below the knee alone and pull the
                // bright end down by up to hiCut (12% at pure white), so a bright cover stops
                // glowing without looking dimmed.
                if (t.HiCut > 0.0005)
                {
                    double lt = lum / 255.0;
                    double kt = (lt - HiKnee) / (1.0 - HiKnee);
                    if (kt > 0.0)
                    {
                        if (kt > 1.0) kt = 1.0;
                        double f = 1.0 - t.HiCut * kt;
                        r *= f; g *= f; b *= f;
                        lum *= f;
                    }
                }
                double lt2 = lum / 255.0;
                if (t.Vignette > 0.0)
                {
                    int pix = i >> 2;
                    double dx = ((pix % w) / (double)w) - 0.5;
                    double dy = ((pix / w) / (double)h) - 0.5;
                    double d = Math.Sqrt(dx * dx + dy * dy) * 1.4142;
                    double f2 = 1.0 - t.Vignette * d * d;
                    if (f2 < 0) f2 = 0;
                    r *= f2; g *= f2; b *= f2;
                    lt2 *= f2;
                }
                double alpha = 255.0 * (t.FloorA + (1.0 - t.FloorA) * Math.Pow(lt2, 0.85));
                if (alpha > 255.0) alpha = 255.0;
                if (alpha < 0.0) alpha = 0.0;
                alpha = alpha * (a / 255.0);
                if (lum > maxOut) maxOut = lum;
                sumOut += lum; npx++;
                buf[i] = (byte)(b < 0 ? 0 : (b > 255 ? 255 : b));
                buf[i + 1] = (byte)(g < 0 ? 0 : (g > 255 ? 255 : g));
                buf[i + 2] = (byte)(r < 0 ? 0 : (r > 255 ? 255 : r));
                buf[i + 3] = (byte)alpha;
            }
            LyricsService.Log("fadeart sat=" + t.Sat + " floor=" + t.FloorA + " hi=" + t.HiCut + " bri=" + t.Brightness + " con=" + t.Contrast + " warm=" + t.Warmth + " hue=" + (t.HueRad * 180.0 / Math.PI).ToString("0") + " vig=" + t.Vignette + " maxLum=" + maxIn.ToString("0.0") + " -> " + maxOut.ToString("0.0") + " meanIn=" + (sumIn / Math.Max(1, npx)).ToString("0.0") + " meanOut=" + (sumOut / Math.Max(1, npx)).ToString("0.0"));
            var res = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, buf, stride);
            res.Freeze();
            return res;
        }
    }
}
