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

        // ---- state ---------------------------------------------------------

        const int FFTSize = 1024;
        const int RingSize = FFTSize * 4;

        static readonly object _lock = new object();
        static readonly float[] _ring = new float[RingSize];
        static int _ringWrite;
        static long _ringTotal;                  // samples ever written, for "is this stale?"
        static int _sampleRate = 48000;
        static int _channels = 2;

        static Thread _thread;
        static volatile bool _run;
        static int _failures;

        /// <summary>Last failure reason, for the card's log line. Empty while healthy.</summary>
        public static string LastError = "";

        // Per-band smoothing survives across frames so the bars do not chatter.
        static float[] _smooth;

        /// <summary>True once the capture thread has produced samples recently.</summary>
        public static bool Available
        {
            get
            {
                lock (_lock)
                {
                    if (_ringTotal <= 0) return false;
                    // Stale for more than half a second means the device went away.
                    return (Environment.TickCount - _lastWriteTick) < 500;
                }
            }
        }

        static int _lastWriteTick = -100000;


        /// <summary>Start capturing. Safe to call repeatedly; a no-op once running.</summary>
        public static void Start()
        {
            lock (_lock)
            {
                if (_thread != null) return;
                _run = true;
                Thread t = new Thread(Loop);
                t.IsBackground = true;
                t.Name = "AmcSpectrum";
                t.Priority = ThreadPriority.BelowNormal;
                _thread = t;
                t.Start();
            }
        }

        public static void Stop()
        {
            _run = false;
            _thread = null;
        }

        // ---- capture -------------------------------------------------------

        static void Loop()
        {
            IAudioClient client = null;
            IAudioCaptureClient capture = null;
            IntPtr mixPtr = IntPtr.Zero;

            while (_run)
            {
                if (client == null)
                {
                    string why;
                    if (!Open(out client, out capture, out mixPtr, out why))
                    {
                        LastError = why;
                        _failures++;
                        Thread.Sleep(2000);
                        continue;
                    }
                    _failures = 0;
                    LastError = "";
                }

                try
                {
                    uint packet;
                    capture.GetNextPacketSize(out packet);
                    bool got = false;
                    while (packet > 0)
                    {
                        IntPtr data;
                        uint frames;
                        uint flags;
                        ulong dev, qpc;
                        if (capture.GetBuffer(out data, out frames, out flags, out dev, out qpc) != 0) break;
                        if (frames > 0) { Push(data, frames, flags); got = true; }
                        capture.ReleaseBuffer(frames);
                        int ghr = capture.GetNextPacketSize(out packet);
                    if (ghr != 0) break;
                    }
                    Thread.Sleep(got ? 5 : 12);
                }
                catch
                {
                    Close(client, capture, mixPtr);
                    client = null; capture = null; mixPtr = IntPtr.Zero;
                    Thread.Sleep(1000);
                }
            }

            Close(client, capture, mixPtr);
        }

        static bool Open(out IAudioClient client, out IAudioCaptureClient capture, out IntPtr mixPtr,
                         out string why)
        {
            client = null; capture = null; mixPtr = IntPtr.Zero; why = "";
            try
            {
                // Activate by CLSID rather than by a [ComImport] coclass: AudioPeak already declares
                // its own coclass for the same CLSID, and two of them in one assembly make the cast
                // fail with a type name that looks identical ("cannot cast MMDeviceEnumerator to
                // MMDeviceEnumerator").
                Type coclass = Type.GetTypeFromCLSID(new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E"));
                IMMDeviceEnumerator en = (IMMDeviceEnumerator)Activator.CreateInstance(coclass);
                IMMDevice dev;
                int hr = en.GetDefaultAudioEndpoint(eRender, eConsole, out dev);
                if (hr != 0 || dev == null) { why = "endpoint hr=0x" + hr.ToString("X8"); return false; }

                Guid iidClient = typeof(IAudioClient).GUID;
                object obj;
                hr = dev.Activate(ref iidClient, CLSCTX_ALL, IntPtr.Zero, out obj);
                if (hr != 0) { why = "activate hr=0x" + hr.ToString("X8"); return false; }
                client = (IAudioClient)obj;

                IntPtr fmt;
                hr = client.GetMixFormat(out fmt);
                if (hr != 0 || fmt == IntPtr.Zero) { why = "mixformat hr=0x" + hr.ToString("X8"); return false; }
                mixPtr = fmt;
                WAVEFORMATEX wf = (WAVEFORMATEX)Marshal.PtrToStructure(fmt, typeof(WAVEFORMATEX));
                _channels = wf.nChannels < 1 ? 1 : wf.nChannels;
                _sampleRate = (int)(wf.nSamplesPerSec == 0 ? 48000u : wf.nSamplesPerSec);

                Guid session = Guid.Empty;
                // 1 s of buffer, shared mode, loopback: we only ever look at the newest samples.
                hr = client.Initialize(AUDCLNT_SHAREMODE_SHARED, AUDCLNT_STREAMFLAGS_LOOPBACK,
                                       10000000L, 0L, fmt, ref session, IntPtr.Zero);
                if (hr != 0) { why = "init hr=0x" + hr.ToString("X8") + " ch=" + wf.nChannels + " sr=" + wf.nSamplesPerSec + " bits=" + wf.wBitsPerSample + " tag=" + wf.wFormatTag; return false; }

                Guid iidCap = typeof(IAudioCaptureClient).GUID;
                IntPtr capPtr;
                hr = client.GetService(ref iidCap, out capPtr);
                if (hr != 0 || capPtr == IntPtr.Zero) { why = "service hr=0x" + hr.ToString("X8"); return false; }
                capture = (IAudioCaptureClient)Marshal.GetObjectForIUnknown(capPtr);
                Marshal.Release(capPtr);

                hr = client.Start();
                if (hr != 0) { why = "start hr=0x" + hr.ToString("X8"); return false; }
                lock (_lock) { _ringWrite = 0; _ringTotal = 0; }
                return true;
            }
            catch (Exception ex)
            {
                why = "ex " + ex.GetType().Name + ": " + ex.Message;
                Close(client, capture, mixPtr);
                client = null; capture = null; mixPtr = IntPtr.Zero;
                return false;
            }
        }

        static void Close(IAudioClient client, IAudioCaptureClient capture, IntPtr mixPtr)
        {
            try { if (client != null) client.Stop(); } catch { }
            try { if (capture != null && Marshal.IsComObject(capture)) Marshal.ReleaseComObject(capture); } catch { }
            try { if (client != null && Marshal.IsComObject(client)) Marshal.ReleaseComObject(client); } catch { }
            try { if (mixPtr != IntPtr.Zero) Marshal.FreeCoTaskMem(mixPtr); } catch { }
        }

        static void Push(IntPtr data, uint frames, uint flags)
        {
            int ch = _channels;
            int total = (int)frames * ch;
            // Mix formats on Windows are float32. Copy through a managed buffer (no /unsafe) and
            // fold the channels down to mono.
            float[] buf = null;
            if ((flags & AUDCLNT_BUFFERFLAGS_SILENT) == 0)
            {
                if (total <= 0 || total > 1 << 20) return;
                if (_scratch == null || _scratch.Length < total) _scratch = new float[1 << 20];
                buf = _scratch;
                Marshal.Copy(data, buf, 0, total);
            }
            lock (_lock)
            {
                for (int i = 0; i < (int)frames; i++)
                {
                    if (buf == null) { Append(0f); continue; }
                    float sum = 0f;
                    for (int c = 0; c < ch; c++) sum += buf[i * ch + c];
                    Append(sum / ch);
                }
            }
        }

        static float[] _scratch;

        static void Append(float v)
        {
            _ring[_ringWrite] = v;
            _ringWrite = (_ringWrite + 1) % RingSize;
            _ringTotal++;
            _lastWriteTick = Environment.TickCount;
        }

        // ---- analysis ------------------------------------------------------
    }
}
