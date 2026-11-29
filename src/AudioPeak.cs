// ---------------------------------------------------------------------------
// AudioPeak.cs
//
/// Loopback audio level, used only to answer 'is this player actually making sound?'
/// for the cases where the session claims to be playing but is not (or the reverse).
// ---------------------------------------------------------------------------
using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace Amc
{
    /// <summary>
    /// Reads the peak level of the default playback device, so the card can tell
    /// "something is actually coming out of the speakers" from what the player
    /// reports. Some Windows clients (NetEase Cloud Music is the known one) keep
    /// announcing Paused while their audio is clearly playing, which used to
    /// freeze the lyric clock at 0 and look like "no lyrics found".
    /// </summary>
    public static class AudioPeak
    {
        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        class MMDeviceEnumerator { }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDeviceEnumerator
        {
            int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);
            int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDevice
        {
            int Activate(ref Guid iid, int clsCtx, IntPtr activationParams,
                         [MarshalAs(UnmanagedType.IUnknown)] out object instance);
        }

        [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioMeterInformation
        {
            int GetPeakValue(out float peak);
        }

        [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioSessionManager2
        {
            int GetAudioSessionControl(ref Guid audioSessionGuid, int streamFlags, out IntPtr sessionControl);
            int GetSimpleAudioVolume(ref Guid audioSessionGuid, int streamFlags, out IntPtr audioVolume);
            int GetSessionEnumerator(out IAudioSessionEnumerator sessionEnum);
        }

        [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioSessionEnumerator
        {
            int GetCount(out int count);
            int GetSession(int index, out IAudioSessionControl session);
        }

        [ComImport, Guid("F4B1A599-7266-4319-A8CA-E70ACB11E8CD"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioSessionControl
        {
            int GetState(out int state);
            int GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string name);
            int SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string name, ref Guid eventContext);
            int GetIconPath([MarshalAs(UnmanagedType.LPWStr)] out string path);
            int SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string path, ref Guid eventContext);
            int GetGroupingParam(out Guid groupingParam);
            int SetGroupingParam(ref Guid groupingParam, ref Guid eventContext);
            int RegisterAudioSessionNotification(IntPtr client);
            int UnregisterAudioSessionNotification(IntPtr client);
        }

        [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioSessionControl2
        {
            // vtable: the nine inherited members must be repeated verbatim
            int GetState(out int state);
            int GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string name);
            int SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string name, ref Guid eventContext);
            int GetIconPath([MarshalAs(UnmanagedType.LPWStr)] out string path);
            int SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string path, ref Guid eventContext);
            int GetGroupingParam(out Guid groupingParam);
            int SetGroupingParam(ref Guid groupingParam, ref Guid eventContext);
            int RegisterAudioSessionNotification(IntPtr client);
            int UnregisterAudioSessionNotification(IntPtr client);
            int GetSessionIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string id);
            int GetSessionInstanceIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string id);
            int GetProcessId(out int pid);
            int IsSystemSoundsSession();
            int SetDuckingPreference(bool optOut);
        }

        const int eRender = 0;
        const int eMultimedia = 1;
        const int CLSCTX_ALL = 23;

        static IAudioMeterInformation _meter;
        // Two threads poll us (the UI tick and the smtc-poll thread) and one of them nulls the
        // meter after a failure -- without a lock the other can grab a half-dead reference and
        // NRE into `catch { return false; }`, i.e. silently report "silent".
        static readonly object _meterLock = new object();

        static bool Ensure()
        {
            if (_meter != null) return true;
            try
            {
                var en = (IMMDeviceEnumerator)(new MMDeviceEnumerator());
                IMMDevice dev;
                if (en.GetDefaultAudioEndpoint(eRender, eMultimedia, out dev) != 0) return false;
                Guid iid = typeof(IAudioMeterInformation).GUID;
                object o;
                if (dev.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out o) != 0) return false;
                _meter = (IAudioMeterInformation)o;
                return _meter != null;
            }
            catch { _meter = null; return false; }
        }

        static int[] _pidsCached = new int[0];
        static string _pidName;
        static DateTime _pidAt;

        static int[] PidsOf(string exe)
        {
            if (string.IsNullOrEmpty(exe)) return new int[0];
            string name = Path.GetFileNameWithoutExtension(exe);
            if (string.IsNullOrEmpty(name)) return new int[0];
            DateTime now = DateTime.Now;
            if (_pidName == name && (now - _pidAt).TotalMilliseconds < 900) return _pidsCached;
            int[] pids = new int[0];
            try
            {
                // Every process that carries the name, not just the first one: NetEase runs the
                // UI, a renderer and a downloader as separate processes with the same image name,
                // and the audio session belongs to whichever one opened the device. Matching only
                // ps[0] made 'is this player audible?' answer false on exactly the machine that
                // needed it, so the paused-lie override never fired.
                Process[] ps = Process.GetProcessesByName(name);
                pids = new int[ps.Length];
                for (int i = 0; i < ps.Length; i++) pids[i] = ps[i].Id;
            }
            catch { pids = new int[0]; }
            _pidName = name;
            _pidsCached = pids;
            _pidAt = now;
            return pids;
        }

        /// <summary>
        /// Peak level of one player's own audio session (per process), so another app playing
        /// sound cannot make a paused player look like it is playing. Falls back to false when
        /// the session cannot be found.
        /// </summary>
        public static bool IsProcessAudible(string exe, double threshold)
        {
            int[] pids = PidsOf(exe);
            if (pids.Length == 0) return false;
            try
            {
                var en = (IMMDeviceEnumerator)(new MMDeviceEnumerator());
                IMMDevice dev;
                if (en.GetDefaultAudioEndpoint(eRender, eMultimedia, out dev) != 0 || dev == null) return false;
                Guid iid = typeof(IAudioSessionManager2).GUID;
                object o;
                if (dev.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out o) != 0 || o == null) return false;
                var mgr = (IAudioSessionManager2)o;
                IAudioSessionEnumerator list;
                if (mgr.GetSessionEnumerator(out list) != 0 || list == null) return false;
                int count;
                if (list.GetCount(out count) != 0) return false;
                for (int i = 0; i < count; i++)
                {
                    IAudioSessionControl ctl;
                    if (list.GetSession(i, out ctl) != 0 || ctl == null) continue;
                    int spid = 0;
                    try
                    {
                        var c2 = ctl as IAudioSessionControl2;
                        if (c2 != null) c2.GetProcessId(out spid);
                    }
                    catch { spid = 0; }
                    bool mine = false;
                    for (int k = 0; k < pids.Length; k++) if (pids[k] == spid) { mine = true; break; }
                    if (!mine) continue;
                    var meter = ctl as IAudioMeterInformation;
                    if (meter == null) continue;
                    float peak;
                    if (meter.GetPeakValue(out peak) != 0) continue;
                    if (peak >= threshold) return true;
                }
                return false;
            }
            catch { return false; }
        }

        /// <summary>
        /// Name of a known player that is audibly playing while publishing no SMTC session, or
        /// null. This is the "you forgot to switch SMTC on" case, and the only situation where
        /// the idle hint card is allowed to appear: machine-wide audio is NOT enough, because
        /// a video in the browser would otherwise pop the card up out of nowhere.
        /// </summary>
        public static string AudiblePlayerWithoutSession(System.Collections.Generic.HashSet<string> sessionAumids)
        {
            var known = Players.Known;
            for (int i = 0; i < known.Length; i++)
            {
                var pi = known[i];
                if (pi.Exes == null || pi.Exes.Length == 0) continue;
                bool hasSession = false;
                if (sessionAumids != null)
                {
                    foreach (string id in sessionAumids)
                    {
                        if (Players.MatchAumid(id) == pi) { hasSession = true; break; }
                    }
                }
                if (hasSession) continue;
                if (IsProcessAudible(pi.Exes[0], 0.012)) return pi.Name;
            }
            return null;
        }

        /// <summary>Current peak on the default output device, 0..1. 0 when it cannot be read.</summary>
        public static double Peak()
        {
            lock (_meterLock)
            {
                if (!Ensure()) return 0.0;
                try
                {
                    var meter = _meter;
                    float peak;
                    if (meter == null || meter.GetPeakValue(out peak) != 0) { _meter = null; return 0.0; }
                    if (peak < 0f) return 0.0;
                    return peak > 1f ? 1.0 : peak;
                }
                catch { _meter = null; return 0.0; }
            }
        }

        /// <summary>True when the default output device is producing sound above
        /// <paramref name="threshold"/> (0..1 peak). Returns false on any failure.</summary>
        public static bool IsAudible(double threshold)
        {
            lock (_meterLock)
            {
                if (!Ensure()) return false;
                try
                {
                    var meter = _meter;
                    float peak;
                    if (meter == null || meter.GetPeakValue(out peak) != 0) { _meter = null; return false; }
                    if (peak <= 0.00001f) return false;
                    return peak >= threshold;
                }
                catch { _meter = null; return false; }
            }
        }
    }
}
