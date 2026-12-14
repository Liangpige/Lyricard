using System;
using System.Collections.Generic;

namespace Amc
{
    /// <summary>
    /// Smooths Apple Music's coarse SMTC timeline. Apple publishes whole seconds in irregular
    /// chunks (often 3-8 s apart); each publication is treated as a sample of the same true
    /// clock. Every sample is normalized to the first sample's time and the last eight are
    /// averaged, so a new integer step does not yank the lyric clock around
    /// (same idea as accompanist-lyrics-ui's AppleMusicClock).
    /// </summary>
    public sealed class AppleMusicClock
    {
        const int MaxSamples = 8;
        const double JumpThresholdSeconds = 1.5;

        readonly List<double> _samples = new List<double>();
        string _key = "";
        long _referenceMs;
        long _token;
        bool _has;
        bool _playing;
        double _lastPosition;

        public int SampleCount { get { return _samples.Count; } }

        public void Reset()
        {
            _samples.Clear();
            _key = "";
            _token = 0;
            _referenceMs = 0;
            _has = false;
            _playing = false;
            _lastPosition = 0.0;
        }

        /// <summary>
        /// Feed one poll's raw timeline value and return the smoothed reported position at nowMs.
        /// nowMs must be a monotonic millisecond clock. reset is true when the track, playing
        /// state or a real discontinuity (>= 1.5 s) started a fresh reference window.
        /// </summary>
        public double Observe(string key, bool playing, double reportedSec, long token, long nowMs, out bool reset)
        {
            reset = false;
            if (!_has || key != _key)
            {
                ResetCore(key, playing, reportedSec, token, nowMs);
                reset = true;
                return PositionAt(nowMs);
            }
            if (playing != _playing)
            {
                ResetCore(key, playing, reportedSec, token, nowMs);
                reset = true;
                return PositionAt(nowMs);
            }
            if (!playing)
            {
                // While paused the timeline is static; only a real move (a seek while paused)
                // starts a new window.
                if (Math.Abs(reportedSec - _lastPosition) >= 0.05)
                {
                    ResetCore(key, playing, reportedSec, token, nowMs);
                    reset = true;
                }
                return PositionAt(nowMs);
            }

            bool newSample = token != 0
                ? token != _token
                : Math.Abs(reportedSec - _lastPosition) >= 0.05;
            if (newSample)
            {
                double current = PositionAt(nowMs);
                if (Math.Abs(reportedSec - current) >= JumpThresholdSeconds)
                {
                    ResetCore(key, playing, reportedSec, token, nowMs);
                    reset = true;
                    return PositionAt(nowMs);
                }
                _token = token;
                _lastPosition = reportedSec;
                _samples.Add(reportedSec - (nowMs - _referenceMs) / 1000.0);
                while (_samples.Count > MaxSamples) _samples.RemoveAt(0);
            }
            else if (token != 0)
            {
                _lastPosition = reportedSec;
            }
            return PositionAt(nowMs);
        }

        void ResetCore(string key, bool playing, double reportedSec, long token, long nowMs)
        {
            _samples.Clear();
            _key = key ?? "";
            _playing = playing;
            _token = token;
            _lastPosition = reportedSec;
            _referenceMs = nowMs;
            _samples.Add(reportedSec);
            _has = true;
        }

        double PositionAt(long nowMs)
        {
            if (_samples.Count == 0) return 0.0;
            double sum = 0.0;
            for (int i = 0; i < _samples.Count; i++) sum += _samples[i];
            double pos = sum / _samples.Count + (_playing ? (nowMs - _referenceMs) / 1000.0 : 0.0);
            return pos < 0.0 ? 0.0 : pos;
        }
    }
}
