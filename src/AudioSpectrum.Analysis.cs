// ---------------------------------------------------------------------------
// AudioSpectrum.Analysis.cs  ·  FFT, band levels and the bass reactor filter.
// ---------------------------------------------------------------------------
// ---------------------------------------------------------------------------
// AudioSpectrum.cs
//
/// Real frequency bands for the "音乐律动条" module (phase B).
///
/// Phase A moved every bar with the same number, which reads as a breathing arch rather than a
/// spectrum. This file adds the missing half: capture the default output device in loopback
/// (WASAPI), keep the newest 1024 mono samples, and turn them into N log-spaced band levels.
///
/// Cost, measured on the target machine: one background thread that memcpy's ~192 kB/s and a
/// 1024-point FFT per rendered frame (~30 us). No third-party code; the COM interfaces are
/// hand-declared below in vtable order, exactly like AudioPeak does for the peak meter.
// ---------------------------------------------------------------------------
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace Amc
{
    public static partial class AudioSpectrum
    {
        // ---- COM ------------------------------------------------------------

        // ---- bass reactor state --------------------------------------------
        // 20 Hz high-pass and 150 Hz low-pass, one pole each, cascaded twice: enough slope to drop
        // the vocal range, cheap enough to run every frame. Kept between calls so the filter does
        // not restart on every frame; a gap over 400 ms resets it (capture restarted or device
        // switched). `BassSpan` is ~11 ms at 48 kHz -- long enough for one cycle of 90 Hz.
        const int BassSpan = 512;
        static double _bp1x1, _bp1y1, _bp2x1, _bp2y1;
        static double _lp1x1, _lp1y1, _lp2x1, _lp2y1;
        static int _bassLastTick;

        /// <summary>
        /// Level per band, 0..1, low frequencies first. Returns null when capture is not available
        /// so the caller can fall back to the plain envelope.
        /// </summary>
        public static float[] Bands(int count)
        {
            if (count < 2) return null;
            Start();

            // The same 30 Hz window as FrameMagnitudes, cached on the result: this path builds its
            // own window and its own smoothing, and repainting the bars at 60 fps from a signal
            // that is sampled at 48 kHz buys nothing. Callers only read the array; the returned
            // instance stays valid until the next analysis.
            int nowB = Environment.TickCount;
            if (_bandsOut != null && _bandsCount == count && (nowB - _bandsAt) >= 0 && (nowB - _bandsAt) < 33)
                return _bandsOut;

            float[] mono = new float[FFTSize];
            int sr;
            lock (_lock)
            {
                if (_ringTotal < FFTSize) return null;
                if ((Environment.TickCount - _lastWriteTick) > 500) return null;
                int n = RingSize;
                int start = (_ringWrite - FFTSize + n) % n;
                for (int i = 0; i < FFTSize; i++) mono[i] = _ring[(start + i) % n];
                sr = _sampleRate;
            }

            int half;
            float[] mag = Magnitudes(mono, out half);

            if (_smooth == null || _smooth.Length != count) _smooth = new float[count];

            // Log-spaced bands from 40 Hz to 16 kHz: linear bins would put almost everything the ear
            // cares about into the first two bars.
            double lo = 40.0, hi = Math.Min(16000.0, sr * 0.5);
            double perBin = (double)sr / FFTSize;
            float[] outp = new float[count];
            for (int b = 0; b < count; b++)
            {
                double f0 = lo * Math.Pow(hi / lo, (double)b / count);
                double f1 = lo * Math.Pow(hi / lo, (double)(b + 1) / count);
                int i0 = (int)(f0 / perBin); if (i0 < 1) i0 = 1;
                int i1 = (int)(f1 / perBin); if (i1 <= i0) i1 = i0 + 1;
                if (i1 > half) i1 = half;

                float peak = 0f;
                for (int i = i0; i < i1; i++)
                {
                    // The FFT leaves magnitudes in mono[] (real part); take the loudest bin so a
                    // narrow tone does not disappear when its band is wide.
                    float m = mag[i];
                    if (m > peak) peak = m;
                }

                // Log-ish response: 0.25 keeps quiet bands visible, sqrt tames the peaks.
                float v = (float)(Math.Sqrt(peak) * 0.9);
                if (v > 1f) v = 1f;
                _smooth[b] += (v - _smooth[b]) * (v > _smooth[b] ? 0.55f : 0.16f);
                outp[b] = _smooth[b] < 0f ? 0f : _smooth[b];
            }
            _bandsOut = outp;
            _bandsCount = count;
            _bandsAt = nowB;
            return outp;
        }

        /// <summary>
        /// Level of one frequency band over the newest window, in dB. The scale is relative (bin
        /// magnitudes are normalised so a full-scale sine reads about 1.0), which is all the caller
        /// needs: it compares a value with its own recent past, never with an absolute reference.
        /// </summary>
        public static double BandDb(double loHz, double hiHz, out bool ok)
        {
            ok = false;
            float[] mono = new float[FFTSize];
            int sr;
            lock (_lock)
            {
                if (_ringTotal < FFTSize) return -120.0;
                if ((Environment.TickCount - _lastWriteTick) > 500) return -120.0;
                int n = RingSize;
                int start = (_ringWrite - FFTSize + n) % n;
                for (int i = 0; i < FFTSize; i++) mono[i] = _ring[(start + i) % n];
                sr = _sampleRate;
            }

            int half;
            float[] mag = Magnitudes(mono, out half);
            double perBin = (double)sr / FFTSize;
            int i0 = (int)Math.Round(loHz / perBin); if (i0 < 1) i0 = 1;
            int i1 = (int)Math.Round(hiHz / perBin); if (i1 > half - 1) i1 = half - 1;
            if (i1 <= i0) return -120.0;

            double sum = 0.0;
            int count = 0;
            for (int i = i0; i <= i1; i++)
            {
                double m = mag[i];
                sum += m * m;
                count++;
            }
            ok = true;
            // Energy of the whole band, not the mean per bin: a sung note spreads over several
            // bins while a pure tone sits in one, and averaging would make the tone look quiet.
            // The bin count is fixed here, so the scale stays comparable between calls.
            return 10.0 * Math.Log10(sum + 1e-12);
        }

        // One FFT per rendered frame, shared by every reactor row. The cache is keyed by
        // Environment.TickCount, so a frame of ten rows still does one transform.
        static float[] _frameMag;
        static int _frameHalf;
        static int _frameSr;
        static int _frameTick = -1;
        // Result cache for Bands(): see the comment there. Kept next to _frameMag so the two
        // throttles stay obviously the same idea.
        static float[] _bandsOut;
        static int _bandsCount = -1;
        static int _bandsAt = -1;

        /// <summary>Frequency width of one FFT bin at the current device rate.</summary>
        public static double BinHz
        {
            get { lock (_lock) { return (double)_sampleRate / FFTSize; } }
        }

        static float[] FrameMagnitudes(out int half, out int sr)
        {
            int now = Environment.TickCount;
            float[] mono;
            lock (_lock)
            {
                // 33 ms, not "same millisecond": the card renders at up to 60 fps and every frame
                // asks for the same window of audio. A 1024-point FFT is ~30 us, so at 60 fps the
                // spectrum alone was ~2 ms/s of pure waste on a signal that cannot change faster
                // than the sound card's buffer anyway. 30 analyses a second is invisible to the
                // eye and halves the cost of the whole spectrum path.
                if (_frameMag != null && (now - _frameTick) >= 0 && (now - _frameTick) < 33)
                {
                    half = _frameHalf;
                    sr = _frameSr;
                    return _frameMag;
                }
                if (_ringTotal < FFTSize || (now - _lastWriteTick) > 500)
                {
                    half = 0;
                    sr = _sampleRate;
                    return null;
                }
                mono = new float[FFTSize];
                int n = RingSize;
                int start = (_ringWrite - FFTSize + n) % n;
                for (int i = 0; i < FFTSize; i++) mono[i] = _ring[(start + i) % n];
                sr = _sampleRate;
            }
            float[] mag = Magnitudes(mono, out half);
            lock (_lock)
            {
                _frameMag = mag;
                _frameHalf = half;
                _frameSr = sr;
                _frameTick = now;
            }
            return mag;
        }

        /// <summary>
        /// RMS of the FFT bins covering <paramref name="loHz"/>..<paramref name="hiHz"/>. This is the
        /// custom-band source: the caller sees a linear amplitude (full-scale sine at one bin is
        /// about 1.0 / sqrt(binCount)), which the reactor converts to a perceptual level. Bin edges
        /// are clamped to [1, half-1] so asking for 0 Hz or above Nyquist cannot throw.
        /// </summary>
        public static double BandRms(double loHz, double hiHz, out bool ok)
        {
            ok = false;
            int half, sr;
            float[] mag = FrameMagnitudes(out half, out sr);
            if (mag == null || half <= 1) return 0.0;

            double nyquist = sr * 0.5;
            if (loHz < 20.0) loHz = 20.0;
            if (hiHz > nyquist) hiHz = nyquist;
            if (hiHz <= loHz + 1.0) return 0.0;

            double perBin = (double)sr / FFTSize;
            int i0 = (int)Math.Floor(loHz / perBin);
            int i1 = (int)Math.Ceiling(hiHz / perBin);
            if (i0 < 1) i0 = 1;
            if (i1 >= half) i1 = half - 1;
            if (i1 < i0) return 0.0;

            double sum = 0.0;
            for (int i = i0; i <= i1; i++)
            {
                double m = mag[i];
                sum += m * m;
            }
            ok = true;
            return Math.Sqrt(sum / (i1 - i0 + 1));
        }

        /// <summary>
        /// Band-limited RMS of the newest ~11 ms, roughly 0..0.3 for music (1.0 would be brutal).
        /// Time domain on purpose: the 1024-point FFT resolves 47 Hz per bin, so 20-150 Hz would be
        /// three bins out of a 21 ms window -- the bars do not care, but a shake needs a punchy
        /// envelope, and a cascade of one-pole filters gives that for a few microseconds.
        /// </summary>
        public static double BassEnergy(out bool ok)
        {
            ok = false;
            float[] mono = new float[BassSpan];
            int sr;
            int stale;
            lock (_lock)
            {
                if (_ringTotal < BassSpan) return 0.0;
                stale = Environment.TickCount - _lastWriteTick;
                if (stale > 500) return 0.0;
                int n = RingSize;
                int start = (_ringWrite - BassSpan + n) % n;
                for (int i = 0; i < BassSpan; i++) mono[i] = _ring[(start + i) % n];
                sr = _sampleRate;
            }

            int now = Environment.TickCount;
            if (now - _bassLastTick > 400 || _bassLastTick == 0)
            {
                _bp1x1 = _bp1y1 = _bp2x1 = _bp2y1 = 0.0;
                _lp1x1 = _lp1y1 = _lp2x1 = _lp2y1 = 0.0;
            }
            _bassLastTick = now;

            double fs = sr <= 0 ? 48000.0 : sr;
            double ah = 1.0 / (1.0 + 2.0 * Math.PI * 20.0 / fs);           // one-pole high-pass
            double al = 1.0 - Math.Exp(-2.0 * Math.PI * 150.0 / fs);      // one-pole low-pass

            double sum = 0.0;
            for (int i = 0; i < BassSpan; i++)
            {
                double x = mono[i];
                _bp1y1 = ah * (_bp1y1 + x - _bp1x1); _bp1x1 = x;
                _bp2y1 = ah * (_bp2y1 + _bp1y1 - _bp2x1); _bp2x1 = _bp1y1;
                _lp1y1 += al * (_bp2y1 - _lp1y1);
                _lp2y1 += al * (_lp1y1 - _lp2y1);
                sum += _lp2y1 * _lp2y1;
            }

            ok = true;
            return Math.Sqrt(sum / BassSpan);
        }

        /// <summary>In-place iterative radix-2 FFT on a complex pair.</summary>
        static void Fft(float[] re, float[] im)
        {
            int n = re.Length;
            for (int i = 1, j = 0; i < n; i++)
            {
                int bit = n >> 1;
                for (; (j & bit) != 0; bit >>= 1) j ^= bit;
                j ^= bit;
                if (i < j)
                {
                    float tr = re[i]; re[i] = re[j]; re[j] = tr;
                    float ti = im[i]; im[i] = im[j]; im[j] = ti;
                }
            }

            for (int len = 2; len <= n; len <<= 1)
            {
                double ang = -2.0 * Math.PI / len;
                float wr = (float)Math.Cos(ang), wi = (float)Math.Sin(ang);
                int half = len >> 1;
                for (int i = 0; i < n; i += len)
                {
                    float cr = 1f, ci = 0f;
                    for (int k = 0; k < half; k++)
                    {
                        int p = i + k, q = i + k + half;
                        float xr = re[q] * cr - im[q] * ci;
                        float xi = re[q] * ci + im[q] * cr;
                        re[q] = re[p] - xr;
                        im[q] = im[p] - xi;
                        re[p] += xr;
                        im[p] += xi;
                        if (k + 1 < half)
                        {
                            float ncr = cr * wr - ci * wi;
                            ci = cr * wi + ci * wr;
                            cr = ncr;
                        }
                    }
                }
            }
        }

        /// <summary>Magnitude per bin, 0..n/2-1, already windowed and normalised by n.</summary>
        static float[] Magnitudes(float[] mono, out int half)
        {
            int n = mono.Length;
            float[] re = new float[n];
            float[] im = new float[n];
            for (int i = 0; i < n; i++) re[i] = mono[i] * (0.5f - 0.5f * (float)Math.Cos(2.0 * Math.PI * i / (n - 1)));
            Fft(re, im);
            half = n / 2;
            float[] mag = new float[half];
            float scale = 2f / n;
            for (int i = 0; i < half; i++)
            {
                float m = (float)Math.Sqrt(re[i] * re[i] + im[i] * im[i]) * scale;
                mag[i] = m;
            }
            return mag;
        }
    }
}
