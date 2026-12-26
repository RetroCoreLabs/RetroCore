//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.Intel.Keyboard.I8042;

namespace RetroCore.Chips.Intel.Tests
{
    /// <summary>
    /// Runs the keyboard-to-controller line of an <see cref="I8042Controller"/> in tests.
    /// </summary>
    /// <remarks>
    /// The keyboard sends each byte as an 11-bit frame on its own clock (IBM PC AT Technical
    /// Reference 1502494, pages 1-31 and 4-14), so a byte reaches the output buffer 11 line
    /// clocks after the line is free, not at once. In a machine the scheduler clocks the
    /// controller at <see cref="I8042Controller.KeyboardClockHz"/>; a test does it here.
    /// </remarks>
    internal static class I8042Line
    {
        /// <summary>The line clocks one byte takes: start bit, 8 data bits, parity, stop bit.</summary>
        public const int ClocksPerByte = 11;

        private const uint Status = 0x64;
        private const byte StatusObf = 0x01;

        /// <summary>
        /// Clock the line once per call, <paramref name="clocks"/> times.
        /// </summary>
        /// <param name="kbc">The controller.</param>
        /// <param name="clocks">How many line clocks to run.</param>
        public static void Run(I8042Controller kbc, int clocks)
        {
            for (int i = 0; i < clocks; i++)
            {
                kbc.Clock(new SchedulerTick(0, 0));
            }
        }

        /// <summary>
        /// Clock the line until the output buffer is full or one whole byte time has passed,
        /// so a byte the keyboard has started (or is about to start) can arrive.
        /// </summary>
        /// <param name="kbc">The controller.</param>
        /// <returns>True when the output buffer is full afterwards.</returns>
        public static bool WaitForByte(I8042Controller kbc)
        {
            for (int i = 0; i < ClocksPerByte; i++)
            {
                if ((kbc.PeekPort(Status) & StatusObf) != 0)
                {
                    return true;
                }
                kbc.Clock(new SchedulerTick(0, 0));
            }
            return (kbc.PeekPort(Status) & StatusObf) != 0;
        }
    }
}
