using System;

namespace Amc
{
    /// <summary>
    /// The card's playback clock: it turns whatever a player reports into one smooth position.
    ///
    /// Why this is a separate class: the numbers here decide which lyric line is on screen and
    /// where the bar sits, and every rule grew out of a specific bug (see the comments below).
    /// Keeping the maths out of <see cref="CardWindow"/> means it can be tested without a window,
    /// and the card window stops growing.
    ///
    /// Contract: call <see cref="Advance"/> once per rendered frame with the frame's dt. The
    /// caller owns "is this a new song" and the settling window; this class only owns the
    /// position walk, the end-of-track latch and the trust rules.
    /// </summary>
    internal sealed class PlaybackSession
    {
        /// <summary>Current position in seconds. Negative means "no anchor yet".</summary>
        public double Position = -1;

        /// <summary>Position as of the previous frame; the caller uses it to spot preview jumps.</summary>
        public double LastPosition;

        /// <summary>Latched at the end of the track until the player moves on (or proves it moved).</summary>
        public bool EndHold;

        /// <summary>When <see cref="EndHold"/> started, used to tell "track ended" from "player reset".</summary>
        public DateTime EndHoldAt = DateTime.MinValue;

        /// <summary>Forgets everything about the previous track.</summary>
        public void Reset()
        {
            Position = 0;
            LastPosition = 0;
            EndHold = false;
            EndHoldAt = DateTime.MinValue;
        }

        /// <summary>Jumps to a new position (a seek the card just asked for).</summary>
        public void Seek(double seconds)
        {
            Position = seconds < 0 ? 0 : seconds;
            EndHold = false;
            EndHoldAt = DateTime.MinValue;
        }

        /// <summary>
        /// Walks the position forward by one frame.
        /// </summary>
        /// <param name="target">Position the player reports (already normalised against StartTime).</param>
        /// <param name="total">Track duration in seconds; 0/NaN means "unknown".</param>
        /// <param name="playing">The player says it is playing.</param>
        /// <param name="posFrozen">The player keeps reporting the same position (paused, or stuck).</param>
        /// <param name="posUntrusted">The player's timeline proved fake (e.g. NetEase's own clock).</param>
        /// <param name="dt">Seconds since the previous frame.</param>
        /// <param name="now">Wall clock, used for the end-hold staleness test.</param>
        public void Advance(double target, double total, bool playing,
                            bool posFrozen, bool posUntrusted, double dt, DateTime now)
        {
            if (EndHold)
            {
                // Most players reset the reported position to ~0 a moment before they publish the
                // next title, so "position jumped back" alone is not a reason to un-hold: that
                // would flash the first lyric line for half a second at every track change. Only
                // accept it once it has persisted long enough that it cannot be the boundary.
                bool moved = target < total - 5.0;
                bool stale = moved && (now - EndHoldAt).TotalSeconds > 2.5;
                if (total <= 1 || stale) EndHold = false;
                else Position = total;
            }

            // A player that keeps reporting the same position (NetEase: 0.35 forever, and 0.0
            // while paused) must never be allowed to yank the bar back -- that is what looked
            // like "paused, and the progress restarted".
            bool trustTarget = !posFrozen && !posUntrusted;

            if (EndHold)
            {
                // Latched at the end of the track: nothing to advance, nothing to correct.
            }
            else if (Position < 0 || (trustTarget && Math.Abs(target - Position) > 0.8))
            {
                // Snap only for a real discontinuity. This used to be 1.2 s, which left a
                // one-second lag to be "slewed" away -- and the slew could run at 3.5x real time,
                // which is what made the lyric sit still and then fly through half a verse.
                Position = target;
            }
            else
            {
                if (playing) Position += dt;
                double err = target - Position;

                // A player whose timestamps proved fake gets no correction at all - the sliver of
                // slew would otherwise drag the bar back to its fake zero over a minute.
                double corr = trustTarget ? err * 0.10 : 0.0;
                if (!trustTarget)
                {
                    // Untrusted player: follow its timeline instead of free-running away from it
                    // (NetEase's own clock can tick slower than wall time, which used to leave the
                    // bar half a minute ahead of the lyrics). Forward only - the position never
                    // decreases, so pausing can not look like a restart.
                    if (playing)
                    {
                        if (target > Position) Position = target;
                        // Never lead the player's own timeline by more than a hair, or the lyrics
                        // would run a second early on top of the player's own lead.
                        else if (Position - target > 0.35) Position = target + 0.35;
                    }
                }

                // Correction as a function of elapsed time, not of frames. A per-frame +/-0.04 at
                // 60 Hz added up to 2.4 s per second on top of dt -- so a lagging clock caught up
                // by racing the lyrics. Cap the catch-up at 30% faster than real time, and never
                // overshoot the target.
                double slew = dt * 0.30;
                if (corr > slew) corr = slew;
                if (corr < -slew) corr = -slew;
                if (Math.Abs(corr) > Math.Abs(err)) corr = err;
                Position += corr;
                if (Position < 0) Position = 0;
            }

            // Either branch can land us on the end of the track (snap to the reported duration, or
            // the clock walking past it). Freeze there once, from wherever it happened.
            if (!EndHold && playing && total > 1 && Position > total - 0.4)
            {
                Position = total;
                EndHold = true;
                EndHoldAt = now;
            }
        }
    }
}
