//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Chips.MOS.VIA.MOS6522
{
    /// <summary>
    /// Auxiliary Control Register format and operation, register $0B (11 decimal).
    /// </summary>
    [Flags]
    public enum ACRFlags
    {
        /// <summary>
        /// Port A input latching enable (ACR bit 0).
        /// </summary>
        LatchPortA = 1 << 0,

        /// <summary>
        /// Port B input latching enable (ACR bit 1).
        /// </summary>
        LatchPortB = 1 << 1,

        // Shift Register Control (SRC), bits 4:2

        /// <summary>
        /// Shift register: disabled.
        /// </summary>
        ShiftDisabled = 0b000 << 2,

        /// <summary>
        /// Shift register: shift in under control of T2.
        /// </summary>
        ShiftInTimer2 = 0b001 << 2,

        /// <summary>
        /// Shift register: shift in under control of PHI2.
        /// </summary>
        ShiftInSystemClock = 0b010 << 2,

        /// <summary>
        /// Shift register: shift in under control of the external clock.
        /// </summary>
        ShiftInExternalClock = 0b011 << 2,

        /// <summary>
        /// Shift register: shift out free running at the T2 rate.
        /// </summary>
        ShiftOutFreeRunning = 0b100 << 2,

        /// <summary>
        /// Shift register: shift out under control of T2.
        /// </summary>
        ShiftOutTimer2 = 0b101 << 2,

        /// <summary>
        /// Shift register: shift out under control of PHI2.
        /// </summary>
        ShiftOutSystemClock = 0b110 << 2,

        /// <summary>
        /// Shift register: shift out under control of the external clock.
        /// </summary>
        ShiftOutExternalClock = 0b111 << 2,

        /// <summary>
        /// T2 timer control (ACR bit 5): 0 = timed interrupt, 1 = count down with the pulses on PB6.
        /// </summary>
        Timer2CountsPulses = 1 << 5,

        // T1 Timer Control (T1C), bits 7:6

        /// <summary>
        /// Timed interrupt each time T1 is loaded; PB7 disabled.
        /// </summary>
        Timer1OneShot = 0b00 << 6,

        /// <summary>
        /// Continuous interrupts; PB7 disabled.
        /// </summary>
        Timer1FreeRunning = 0b01 << 6,

        /// <summary>
        /// Timed interrupt each time T1 is loaded; one-shot output on PB7.
        /// </summary>
        Timer1OneShotOnPb7 = 0b10 << 6,

        /// <summary>
        /// Continuous interrupts; square wave output on PB7.
        /// </summary>
        Timer1SquareWaveOnPb7 = 0b11 << 6,

        /// <summary>
        /// Mask covering the shift register control field (bits 4:2).
        /// </summary>
        ShiftModeMask = 0b111 << 2,
    }
}
