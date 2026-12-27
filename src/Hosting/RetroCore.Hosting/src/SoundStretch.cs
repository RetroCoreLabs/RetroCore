//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Hosting
{
    /// <summary>
    /// Works out how much slower the sound must play when this computer cannot keep the machine at its
    /// speed.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A machine that reaches 85 % of its speed makes 85 % of the samples the sound device takes. The
    /// device then finds an empty buffer many times a second, which is heard as a buzz over the sound.
    /// Played at 85 % of its speed the sound is whole, and only lower.
    /// </para>
    /// <para>
    /// The speed reached is measured over several frames, so the pitch does not shake with the length of
    /// single ones. The filling of the buffer corrects it a little, so what is left of the buffer stays
    /// there.
    /// </para>
    /// <para>
    /// The sound is played slower only from the moment the buffer is under half its target until it is
    /// full again. A computer that is fast enough fills it at once. Without that rule the short extra
    /// waits the engine makes for a full buffer would count as slowness.
    /// </para>
    /// </remarks>
    public sealed class SoundStretch
    {
        /// <summary>The slowest the sound is played, as a part of its speed: an octave down.</summary>
        public const double Slowest = 0.5;

        /// <summary>The time the measurement looks back over, in milliseconds.</summary>
        private const double MemoryMs = 100.0;

        /// <summary>How strongly the buffer corrects the speed: 5 % when it is empty.</summary>
        private const double BufferWeight = 0.05;

        /// <summary>How much slower the sound plays at most to save a buffer that is nearly empty.</summary>
        private const double RescueWeight = 0.2;

        // Time of the machine and of the wall, and the filling of the buffer, all fading with MemoryMs.
        private double _machineMs;
        private double _wallMs;
        private double _buffered;

        // Whether the buffer ran low and is not full yet.
        private bool _low;

        /// <summary>
        /// Forgets the measurement; the next frame starts from the normal speed.
        /// </summary>
        public void Restart()
        {
            _machineMs = MemoryMs;
            _wallMs = MemoryMs;
            _low = false;
        }

        /// <summary>
        /// Takes one frame in and returns the speed to play the sound at.
        /// </summary>
        /// <param name="machineMs">
        /// How long the frame should have taken, in milliseconds.
        /// </param>
        /// <param name="wallMs">
        /// How long it took, waits included.
        /// </param>
        /// <param name="buffered">
        /// Samples in the sound buffer after the frame.
        /// </param>
        /// <param name="target">
        /// The samples it should hold.
        /// </param>
        /// <returns>
        /// 1.0 for the normal speed, down to <see cref="Slowest"/>.
        /// </returns>
        public double Next(double machineMs, double wallMs, int buffered, int target)
        {
            if (_wallMs <= 0.0)
            {
                Restart();
            }

            // Longer than this is a stop of the computer, or slower than the sound is ever played.
            double wall = Math.Clamp(wallMs, 0.0, machineMs / Slowest);
            double kept = Math.Exp(-wall / MemoryMs);
            _machineMs = (_machineMs * kept) + machineMs;
            _wallMs = (_wallMs * kept) + wall;

            // Half the target is where the engine starts to run without waiting (see EmulationEngine).
            double half = target / 2.0;
            if (!_low && buffered < half)
            {
                _low = true;
                _buffered = buffered;
            }

            if (buffered >= target)
            {
                _low = false;
            }

            if (!_low)
            {
                return 1.0;
            }

            _buffered = (_buffered * kept) + (buffered * (1.0 - kept));
            double speed = _machineMs / _wallMs * (1.0 + (BufferWeight * (_buffered - half) / half));

            // Under a quarter of the target the next pull of the device may empty it.
            double quarter = target / 4.0;
            if (speed < 1.0 && buffered < quarter)
            {
                speed *= 1.0 - (RescueWeight * (quarter - buffered) / quarter);
            }

            return Math.Clamp(speed, Slowest, 1.0);
        }
    }
}
