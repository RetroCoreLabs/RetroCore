//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Hosting
{
    /// <summary>
    /// Works out how far to run the machine so that a frame of the engine ends where a picture of the
    /// machine's screen ends.
    /// </summary>
    /// <remarks>
    /// The engine's frame is a sixtieth of a second, the picture of a PAL machine about a fiftieth.
    /// Frames of a fixed length therefore ended somewhere in the middle of a picture, and the window
    /// got the pictures at uneven times: 17 ms and 33 ms apart in turn instead of 20 (C64, measured
    /// 2026-12-27). The time a picture takes is not asked for but measured from the last two, so it is
    /// right for PAL and NTSC and for a chip whose program changes it.
    /// <para>
    /// All times are ticks of the machine's device scheduler. It only counts, so tests can give it any.
    /// </para>
    /// </remarks>
    public sealed class PictureFollower
    {
        /// <summary>
        /// A frame ends this part of a picture after the picture's end: one 256th, about a line. The
        /// chip's clock does not always divide the scheduler's, so a picture may end a tick later than
        /// the last one says, and a frame that ends a tick too early misses the picture.
        /// </summary>
        private const int MarginDivisor = 256;

        /// <summary>
        /// A picture's end up to this many frames away is run to in one go; one further away is reached
        /// in more than one frame, so input and pauses do not wait for it at a low speed setting.
        /// </summary>
        private const double LongestFrame = 1.5;

        /// <summary>The fewest ticks two picture ends may be apart to be believed.</summary>
        private long _shortest;

        /// <summary>The most ticks two picture ends may be apart to be believed.</summary>
        private long _longest;

        /// <summary>The tick at which the last picture ended.</summary>
        private long _last;

        /// <summary>How many ticks a picture takes, or 0 while that is not known.</summary>
        private long _period;

        /// <summary>
        /// Forgets the pictures seen, for another machine or another screen chip.
        /// </summary>
        /// <param name="shortest">The fewest ticks a picture can take.</param>
        /// <param name="longest">The most ticks a picture can take.</param>
        public void Restart(long shortest, long longest)
        {
            _shortest = shortest;
            _longest = longest;
            _last = 0;
            _period = 0;
        }

        /// <summary>
        /// Notes that the screen chip has finished a picture.
        /// </summary>
        /// <param name="tick">The scheduler's tick.</param>
        public void PictureDone(long tick)
        {
            long period = tick - _last;
            _period = period >= _shortest && period <= _longest ? period : 0;
            _last = tick;
        }

        /// <summary>
        /// Says how many ticks to run so the frame ends at the end of a picture.
        /// </summary>
        /// <param name="now">The scheduler's tick now.</param>
        /// <param name="frameTicks">The ticks of a frame of the usual length.</param>
        /// <returns>
        /// The ticks to run, or 0 when no picture can be expected (none seen yet, or the last one is
        /// too long ago): the caller then runs a frame of the usual length.
        /// </returns>
        public long TicksToRun(long now, long frameTicks)
        {
            if (_period == 0 || now < _last || now - _last > 2 * _period)
            {
                return 0;
            }

            long end = _last + _period + (_period / MarginDivisor);
            if (end <= now)
            {
                end += _period;
            }

            // At a high speed setting a frame holds several pictures.
            while (end + _period - now <= frameTicks)
            {
                end += _period;
            }

            long left = end - now;
            return left <= frameTicks * LongestFrame ? left : frameTicks;
        }
    }
}
