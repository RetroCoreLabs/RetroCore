//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.MOS.CIA.MOS6526
{
    /// <summary>
    /// The interrupt register: five flags, a mask bit for each, bit 7 and the interrupt pin.
    /// </summary>
    /// <remarks>
    /// MOS 6526 data sheet, section Interrupt control. What the versions share is here; the clocks in which flags,
    /// bit 7 and pin move are in <see cref="CiaFirstInterrupt"/> and <see cref="CiaLaterInterrupt"/>.
    /// </remarks>
    internal abstract class CiaInterrupt
    {
        /// <summary>
        /// Bit 7 of the register.
        /// </summary>
        protected const int RequestBit = (int)IcrFlags.IR;

        /// <summary>
        /// A clock before all others.
        /// </summary>
        protected const long Never = -10;

        /// <summary>
        /// Raised when the chip starts or stops pulling the pin low.
        /// </summary>
        public event InterruptLineChanged? OnLineChanged;

        /// <summary>
        /// The pin is pulled low.
        /// </summary>
        public bool IsLineLow { get; private set; }

        /// <summary>
        /// Something is on its way: the next clock is needed.
        /// </summary>
        public bool IsBusy { get; protected set; }

        /// <summary>
        /// The sources that may interrupt.
        /// </summary>
        public byte Mask { get; private set; }

        /// <summary>
        /// The register as a read gives it.
        /// </summary>
        public byte Value => (byte)Flags;

        /// <summary>
        /// The flags, with bit 7.
        /// </summary>
        protected int Flags { get; set; }

        /// <summary>
        /// The clock of the last read.
        /// </summary>
        protected long ReadClock { get; private set; } = Never;

        /// <summary>
        /// The clock of the last write.
        /// </summary>
        protected long WriteClock { get; private set; } = Never;

        /// <summary>
        /// One clock. It may be left out while <see cref="IsBusy"/> is false and no source comes.
        /// </summary>
        /// <param name="sources">
        /// The sources that come in this clock, a bit for each flag.
        /// </param>
        /// <param name="now">
        /// Number of the clock.
        /// </param>
        public abstract void Clock(int sources, long now);

        /// <summary>
        /// The processor reads the register: the flags are cleared and the pin is let go.
        /// </summary>
        /// <param name="now">
        /// Number of the clock.
        /// </param>
        /// <returns>
        /// The value.
        /// </returns>
        public byte Read(long now)
        {
            byte value = Value;
            ReadClock = now;
            IsBusy = ClearFlags();
            SetLine(false);
            return value;
        }

        /// <summary>
        /// The processor writes the register: bit 7 says whether the other bits written as 1 are set or cleared in
        /// the mask.
        /// </summary>
        /// <param name="value">
        /// The byte.
        /// </param>
        /// <param name="now">
        /// Number of the clock.
        /// </param>
        public void Write(byte value, long now)
        {
            int bits = value & (int)IcrFlags.MASK_ALL;
            Mask = (byte)((value & RequestBit) != 0 ? Mask | bits : Mask & ~bits);
            MaskChanged(now);
            WriteClock = now;
            IsBusy = true;
        }

        /// <summary>
        /// Clears flags and mask and lets the pin go.
        /// </summary>
        public virtual void Reset()
        {
            Flags = 0;
            Mask = 0;
            ReadClock = Never;
            WriteClock = Never;
            IsBusy = false;
            SetLine(false);
        }

        /// <summary>
        /// Takes the flags away after a read.
        /// </summary>
        /// <returns>
        /// True when something is still on its way.
        /// </returns>
        protected abstract bool ClearFlags();

        /// <summary>
        /// The mask has been written.
        /// </summary>
        /// <param name="now">
        /// Number of the clock.
        /// </param>
        protected virtual void MaskChanged(long now)
        {
        }

        /// <summary>
        /// Pulls the pin low or lets it go.
        /// </summary>
        /// <param name="low">
        /// True = pulled low.
        /// </param>
        protected void SetLine(bool low)
        {
            if (low != IsLineLow)
            {
                IsLineLow = low;
                OnLineChanged?.Invoke(low);
            }
        }
    }

    /// <summary>
    /// The interrupt logic of the first 6526. A source shows its flag at once; bit 7 and the pin follow one clock
    /// later.
    /// </summary>
    /// <remarks>
    /// The programs irqdelay, cia-timer, dd0dtest, imr and cia-icr-test2 of the C64 test programs, recorded on real
    /// machines.
    /// <code>
    ///   source  ->  flag, and with its mask bit _request  ->  bit 7 and pin
    /// </code>
    /// </remarks>
    internal sealed class CiaFirstInterrupt : CiaInterrupt
    {
        private const int TimerBFlag = (int)IcrFlags.TB;

        private bool _request;      // reaches bit 7 and the pin in the next clock
        private long _pinCameAt = Never;    // the clock in which the pin was last pulled low

        /// <inheritdoc/>
        public override void Clock(int sources, long now)
        {
            bool readBefore = ReadClock == now - 1;

            // A request that was on its way when the register was read finds the pin blocked. Bit 7 shows it all the
            // same, for this one clock.
            bool line = IsLineLow || (_request && !readBefore);
            int bit7 = line || _request ? RequestBit : 0;

            // The chip's fault: a read takes away the flag of timer B that comes one clock after it. The interrupt
            // still comes. Timer A and FLAG do not have the fault; about the alarm and the serial port nothing is known.
            int shown = readBefore ? sources & ~TimerBFlag : sources;
            int flags = (Flags & ~RequestBit) | shown;

            if (line && !IsLineLow)
            {
                _pinCameAt = now;
            }
            Flags = flags | bit7;
            _request = (sources & Mask) != 0 || (!line && (flags & Mask) != 0);
            IsBusy = _request || (bit7 != 0 && !line);
            SetLine(line);
        }

        /// <inheritdoc/>
        public override void Reset()
        {
            _request = false;
            _pinCameAt = Never;
            base.Reset();
        }

        /// <inheritdoc/>
        protected override bool ClearFlags()
        {
            // A read in the very clock in which bit 7 and the pin come takes flags and bit 7 away, but bit 7 is there
            // once more in the clock after it, while the pin stays high. Test 0D of dd0dtest has INC $DD0D,X read in
            // these two clocks: the second read has bit 7 set, the program writes that value back, and so the mask
            // keeps its bit. For a read later than that no measurement of the clock after it is known.
            _request |= _pinCameAt == ReadClock;
            Flags = 0;
            return _request;
        }

        /// <summary>
        /// A write is felt from the next clock on: a request already on its way still comes. The second of two writes
        /// in a row is felt in its own clock (test 11 of dd0dtest).
        /// </summary>
        /// <param name="now">
        /// Number of the clock.
        /// </param>
        protected override void MaskChanged(long now)
        {
            if (WriteClock == now - 1)
            {
                _request = !IsLineLow && (Flags & Mask) != 0;
            }
        }
    }

    /// <summary>
    /// The interrupt logic of the 6526A, the 8521 and the 8520. Flag, bit 7 and pin come in the same clock.
    /// </summary>
    /// <remarks>
    /// Transistor-level study of the 8521R1 (6502.org forum, topic 7418), sections 10a and 10b, and the programs
    /// irqdelay, cia-timer and dd0dtest of the C64 test programs. The 8520 has one more stage in front, which holds
    /// each source back for a clock (the study of the 8520R4, topic 7368, section 10).
    /// </remarks>
    internal sealed class CiaLaterInterrupt : CiaInterrupt
    {
        private readonly bool _holdsSourcesBack;

        private int _heldBack;      // sources that wait their clock (8520)
        private int _justRead;      // bits read in the clock before
        private int _leaving;       // bits read a clock earlier: they show for the last time

        /// <summary>
        /// Makes the interrupt logic.
        /// </summary>
        /// <param name="holdsSourcesBack">
        /// Each source waits one clock (8520).
        /// </param>
        public CiaLaterInterrupt(bool holdsSourcesBack)
        {
            _holdsSourcesBack = holdsSourcesBack;
        }

        /// <inheritdoc/>
        public override void Clock(int sources, long now)
        {
            if (_holdsSourcesBack)
            {
                (sources, _heldBack) = (_heldBack, sources);
            }

            // Bits that were read stay readable for one more clock. A source that comes in that clock is not lost.
            int flags = (Flags & ~_leaving) | sources;
            _leaving = _justRead & ~sources;
            _justRead = 0;

            if ((flags & ~_leaving & Mask) != 0)
            {
                flags |= RequestBit;
                _leaving &= ~RequestBit;
            }
            Flags = flags;

            // In the clock after a read, bit 7 can be set again but the pin stays high.
            bool request = (flags & ~_leaving & RequestBit) != 0;
            bool line = request && ReadClock != now - 1;
            IsBusy = _heldBack != 0 || _leaving != 0 || line != request;
            SetLine(line);
        }

        /// <inheritdoc/>
        public override void Reset()
        {
            _heldBack = 0;
            _justRead = 0;
            _leaving = 0;
            base.Reset();
        }

        /// <inheritdoc/>
        protected override bool ClearFlags()
        {
            _justRead = Flags;
            return (_justRead | _heldBack) != 0;
        }
    }
}
