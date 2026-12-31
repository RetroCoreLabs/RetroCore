//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.MOS.CIA.MOS6526
{
    /// <summary>
    /// The five things that can interrupt, each with its bit in the interrupt control register
    /// (MOS 6526 data sheet, "Interrupt Control").
    /// </summary>
    internal enum CiaInterruptSource : byte
    {
        /// <summary>Timer A ran out.</summary>
        TimerA = 0x01,

        /// <summary>Timer B ran out.</summary>
        TimerB = 0x02,

        /// <summary>The clock of day (6526) or the event counter (8520) reached the alarm.</summary>
        Alarm = 0x04,

        /// <summary>The serial port has taken in or sent out a byte.</summary>
        Serial = 0x08,

        /// <summary>The FLAG pin went low.</summary>
        Flag = 0x10
    }

    /// <summary>
    /// The interrupt control register of the first 6526: five flags, a mask that is written at the same
    /// address, and the interrupt line.
    /// </summary>
    /// <remarks>
    /// <para><b>Sources</b></para>
    /// The register is in the MOS 6526 data sheet, "Interrupt Control". The clocks are not. They are
    /// what the dd0dtest, irqdelay and cia-int programs of the C64 test collection ask for, whose
    /// tables were recorded on real machines.
    /// <para><b>The clocks</b></para>
    /// A flag shows in the clock its source gives it. The line, and bit 7 with it, follow one clock
    /// later: the masked flags go through a flip-flop first. A read clears the flags and that
    /// flip-flop and lets go of the line at once, but bit 7 of the register is cleared two clocks later. A
    /// read in the very clock a flag comes keeps the line from being pulled, while bit 7 still goes on for
    /// one clock: the INC $DD0D of dd0dtest reads twice in a row, and gets the flag alone and then $80 alone.
    /// </remarks>
    internal sealed class CiaInterrupt
    {
        private const byte AllSources = 0x1F;
        private const byte AnyInterrupt = 0x80;   // bit 7 as read; when written: set the named mask bits

        // Clocks since the last read, as bits: 1 = a read since the last clock, 2 = in the clock before.
        private const int ReadJustNow = 1;
        private const int BitSevenOff = 4;

        // The same for writes of the mask.
        private const int WroteJustNow = 1;
        private const int WroteBefore = 2;

        /// <summary>The flags, bits 0 to 4.</summary>
        internal byte Flags;

        /// <summary>The sources that may pull the line, bits 0 to 4.</summary>
        internal byte Mask;

        /// <summary>True while the chip pulls the interrupt line.</summary>
        internal bool Line;

        private int _asked;        // the sources that came through the mask in this clock
        private int _armed;        // those in front of the line: it is pulled in the next clock
        private bool _sevenDue;    // the same for bit 7, which a read does not hold back
        private byte _bitSeven;    // bit 7 as it reads, 0x80 or 0
        private int _reads;        // the last read, one place higher with each clock
        private int _writes;       // the last write of the mask, the same way

        /// <summary>The register for a debugger: the flags, and the line in bit 7. Clears nothing.</summary>
        internal byte Peeked => (byte)(Flags | (Line ? AnyInterrupt : 0));

        /// <summary>True when a clock would change nothing.</summary>
        internal bool IsIdle => _asked == 0 && _armed == 0 && !_sevenDue && _reads == 0 && _writes == 0 && Waiting == 0;

        // The flags that the mask lets through while the line is not pulled yet.
        private int Waiting => Line ? 0 : Flags & Mask;

        /// <summary>
        /// Takes in an event of one source.
        /// </summary>
        /// <remarks>
        /// The first 6526 has a fault: when timer B runs out in the clock after a read, its flag is
        /// cleared by that read as well. The interrupt still comes, with bit 1 clear.
        /// </remarks>
        /// <param name="source">What happened.</param>
        internal void Request(CiaInterruptSource source)
        {
            if (source != CiaInterruptSource.TimerB || (_reads & ReadJustNow) == 0)
            {
                Flags |= (byte)source;
            }
            _asked |= Mask & (byte)source;
        }

        /// <summary>
        /// Ends a clock, after the sources have given their events of that clock.
        /// </summary>
        internal void Clock()
        {
            if (_reads != 0)
            {
                _reads <<= 1;
                if ((_reads & BitSevenOff) != 0)
                {
                    _bitSeven = 0;
                    _reads &= ~BitSevenOff;
                }
            }
            _writes = (_writes << 1) & WroteBefore;
            if (_sevenDue)
            {
                _bitSeven = AnyInterrupt;
            }
            if (_armed != 0)
            {
                Line = true;
            }
            _armed = _asked | Waiting;
            _sevenDue = _armed != 0;
            _asked = 0;
        }

        /// <summary>
        /// Reads the register, which clears it.
        /// </summary>
        /// <returns>The flags, and in bit 7 whether one of them interrupts.</returns>
        internal byte Read()
        {
            byte value = (byte)(Flags | _bitSeven);
            Flags = 0;
            Line = false;
            _asked = 0;
            _armed = 0;
            _reads |= ReadJustNow;
            return value;
        }

        /// <summary>
        /// Writes the mask: bit 7 says whether the sources named in bits 0 to 4 are let through or kept back.
        /// </summary>
        /// <remarks>
        /// The flags go through the mask once in each clock, before the CPU can write it. A source that waits
        /// and is let through now gets to the flip-flop in the next clock and to the line in the one after that
        /// (imr). Taking the mask away in the clock a flag comes is too late to hold the interrupt back
        /// (cia-icr-test2 for timer A, cia-int for timer B).
        /// <para>
        /// The second of two writes in a row is different: INC $DD0D,X, which writes the old byte and then the
        /// new one, does hold back an interrupt whose flag comes in the clock of the new byte (dd0dtest, test 11).
        /// That is measured. The reason given here is an assumption: the mask is still open from the first
        /// write, so the second byte is through before the flags are looked at.
        /// </para>
        /// </remarks>
        /// <param name="value">The byte written.</param>
        internal void WriteMask(byte value)
        {
            byte named = (byte)(value & AllSources);
            Mask = (byte)((value & AnyInterrupt) != 0 ? Mask | named : Mask & ~named);
            if ((_writes & WroteBefore) != 0)
            {
                _armed = (_armed & Mask) | Waiting;
                _sevenDue = _armed != 0;
            }
            _writes |= WroteJustNow;
        }
    }
}
