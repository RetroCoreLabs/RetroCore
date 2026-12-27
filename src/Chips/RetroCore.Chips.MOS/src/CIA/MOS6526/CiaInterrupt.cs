//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Chips.MOS.CIA.MOS6526
{
    /// <summary>The interrupt sources, as they stand in the interrupt control register.</summary>
    [Flags]
    internal enum CiaInterruptSource : byte
    {
        /// <summary>Timer A ran out.</summary>
        TimerA = 0x01,

        /// <summary>Timer B ran out.</summary>
        TimerB = 0x02,

        /// <summary>The clock of day met the alarm time.</summary>
        Alarm = 0x04,

        /// <summary>The serial register is empty or full.</summary>
        Serial = 0x08,

        /// <summary>A falling edge on the FLAG pin.</summary>
        Flag = 0x10
    }

    /// <summary>
    /// The interrupt control register of the 6526 and its output line.
    /// </summary>
    /// <remarks>
    /// The first 6526 answers one clock late: a source shows in bits 0-4 on the clock it happens,
    /// bit 7 and the interrupt line follow on the next. Reading the register lets the line go at
    /// once and clears bits 0-4, but bit 7 two clocks later. A timer B underflow right after such a
    /// read is lost from bit 1, though it still interrupts. The data sheet gives none of this;
    /// other implementations agree on it, and the cia-int, dd0dtest and irq programs of the C64
    /// test collection check it.
    /// </remarks>
    internal sealed class CiaInterrupt
    {
        private const byte Sources = 0x1F;
        private const byte Asserted = 0x80;

        // What is on its way, one bit for each clock it still has to wait. Shifted down every clock;
        // bit 0 is due on the clock being run.
        private int _raise;             // the interrupt line
        private int _raiseShown;        // bit 7 of the register
        private int _clearShown;        // bit 7 going off after a read
        private int _sinceRead = 3;     // clocks since the last read, up to 3

        private byte _new;              // sources seen since the last clock
        private bool _timerBHidden;

        /// <summary>The register, as the CPU would read it.</summary>
        internal byte Flags;

        /// <summary>The sources that may interrupt.</summary>
        internal byte Mask;

        /// <summary>True while the chip pulls its interrupt line.</summary>
        internal bool Line;

        /// <summary>
        /// The register for a debugger: the waiting sources, and in bit 7 whether the line is pulled.
        /// </summary>
        internal byte Peeked => (byte)((Flags & Sources) | (Line ? Asserted : 0));

        /// <summary>Notes that a source asks for an interrupt.</summary>
        /// <param name="source">The source.</param>
        internal void Request(CiaInterruptSource source)
        {
            Flags |= (byte)source;
            _new |= (byte)source;
            if (source == CiaInterruptSource.TimerB)
            {
                _timerBHidden = _sinceRead == 0;
            }
        }

        /// <summary>True when nothing is on its way, so a clock changes nothing.</summary>
        internal bool IsIdle => (_new | _raise | _raiseShown | _clearShown) == 0 && _sinceRead == 3;

        /// <summary>Runs one clock, after the timers have run theirs.</summary>
        internal void Clock()
        {
            if (IsIdle)
            {
                return;
            }

            if ((_clearShown & 1) != 0)
            {
                Flags &= Sources;
            }
            if ((_new & Mask) != 0)
            {
                _raise |= 2;
                _raiseShown |= 2;
            }
            if ((_raiseShown & 1) != 0)
            {
                Flags |= Asserted;
            }
            if ((_raise & 1) != 0)
            {
                Line = true;
            }

            _new = 0;
            _raise >>= 1;
            _raiseShown >>= 1;
            _clearShown >>= 1;
            _sinceRead = _sinceRead < 3 ? _sinceRead + 1 : 3;
        }

        /// <summary>The CPU reads the register: the line goes back at once.</summary>
        /// <returns>The value read.</returns>
        internal byte Read()
        {
            if (_timerBHidden)
            {
                _timerBHidden = false;
                Flags &= unchecked((byte)~(byte)CiaInterruptSource.TimerB);
            }
            byte value = Flags;
            Flags &= Asserted;
            _new = 0;
            _raise &= ~1;
            _clearShown |= 2;
            _sinceRead = 0;
            Line = false;
            return value;
        }

        /// <summary>
        /// The CPU writes the mask: bit 7 says whether the ones in the other bits set or clear. A
        /// source that is already waiting interrupts as soon as it is let through.
        /// </summary>
        /// <param name="value">Value written.</param>
        internal void WriteMask(byte value)
        {
            if ((value & 0x80) != 0)
            {
                Mask |= (byte)(value & Sources);
            }
            else
            {
                Mask &= (byte)~(value & Sources);
            }

            if ((Flags & Mask & Sources) != 0)
            {
                if (!Line)
                {
                    _raise |= 2;
                    _raiseShown |= 2;
                }
            }
            else if (_sinceRead == 2)
            {
                _raise &= ~1;
                _raiseShown &= ~1;
            }
        }
    }
}
