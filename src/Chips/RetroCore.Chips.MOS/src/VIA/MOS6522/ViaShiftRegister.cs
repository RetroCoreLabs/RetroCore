//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.MOS.VIA.MOS6522
{
    /// <summary>
    /// The shift register: eight bits, a count of the shifts, and the clock the chip can put on CB1.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Every shift is made by an edge on the CB1 pin, also when the chip makes that edge itself: the
    /// falling edge shifts out, the rising edge shifts in. An edge in one clock shifts at the start of
    /// the next. In modes 1, 2, 4, 5 and 6 the chip drives CB1; in modes 0, 3 and 7 it comes from
    /// outside.
    /// </para>
    /// <para>
    /// Out, bit 7 goes to CB2 and also comes back in at bit 0, so after eight shifts the register
    /// holds the same byte again. In, CB2 enters at bit 0.
    /// </para>
    /// </remarks>
    internal sealed class ViaShiftRegister
    {
        private const int BitsInByte = 8;

        private const int Off = 0;
        private const int InBySystemClock = 2;
        private const int OutForEver = 4;

        // One bit for each mode.
        private const int ModesWithOutsideClock = (1 << 0) | (1 << 3) | (1 << 7);
        private const int ModesClockedByTimer2 = (1 << 1) | (1 << 4) | (1 << 5);

        private readonly Mos6522Model _model;
        private byte _data = 0xFF;
        private int _mode;
        private int _count;             // shifts done of this byte
        private bool _isRunning;        // an access has asked for eight shifts, and they are not done
        private bool _clock = true;     // the clock the chip puts on CB1; it rests high
        private bool _pinSeen = true;   // CB1 as it was looked at in the last clock
        private bool _bitAtRise = true; // CB2 at the last rising edge of CB1
        private bool _lastOut = true;   // the last bit shifted out
        private bool _uncountedShift;   // the shift of the next clock comes together with the start
        private bool _flagIsDue;        // eight shifts with an outside clock: the flag comes now

        /// <summary>
        /// Makes the shift register of one chip.
        /// </summary>
        /// <param name="model">
        /// The make of the chip.
        /// </param>
        public ViaShiftRegister(Mos6522Model model)
        {
            _model = model;
        }

        /// <summary>
        /// The eight bits, shifted as far as they are now.
        /// </summary>
        public byte Data => _data;

        /// <summary>
        /// The mode, bits 2-4 of register 11.
        /// </summary>
        public int Mode => _mode;

        /// <summary>
        /// True in the modes that put bits on CB2 (4-7).
        /// </summary>
        public bool ShiftsOut => _mode >= OutForEver;

        /// <summary>
        /// True in the modes in which the chip makes the clock on CB1.
        /// </summary>
        public bool DrivesClock => ((ModesWithOutsideClock >> _mode) & 1) == 0;

        /// <summary>
        /// True in the modes in which timer 2 makes the clock.
        /// </summary>
        public bool IsClockedByTimer2 => ((ModesClockedByTimer2 >> _mode) & 1) != 0;

        /// <summary>
        /// The clock the chip gives on CB1. It rests high.
        /// </summary>
        public bool ClockLevel => _clock;

        /// <summary>
        /// The bit for CB2 in the out modes: the last one shifted out, also between two bytes.
        /// </summary>
        /// <remarks>
        /// No document says what stands there before the first shift; high is used.
        /// </remarks>
        public bool LastOut => _lastOut;

        /// <summary>
        /// True from the access that starts eight shifts until they are done.
        /// </summary>
        public bool IsRunning => _isRunning;

        /// <summary>
        /// True while bits of a byte are still to come in from CB2.
        /// </summary>
        public bool IsTakingBits => _isRunning && !ShiftsOut && _count < BitsInByte;

        /// <summary>
        /// Tells whether the next clock has something to do here, apart from waiting for timer 2.
        /// </summary>
        /// <param name="clockPin">
        /// The level on CB1.
        /// </param>
        /// <returns>
        /// True when it has.
        /// </returns>
        public bool NeedsNextClock(bool clockPin)
        {
            return _flagIsDue
                || clockPin != _pinSeen
                || (_isRunning && DrivesClock && (!IsClockedByTimer2 || (_count == BitsInByte && _clock)));
        }

        /// <summary>
        /// The reset pin: mode 0. The byte stays as it is.
        /// </summary>
        /// <param name="clockPin">
        /// The level given to CB1 from outside.
        /// </param>
        public void Reset(bool clockPin)
        {
            SetMode(Off, clockPin);
        }

        /// <summary>
        /// Sets the mode. Mode 0 throws the transfer away; between other modes the count goes on.
        /// </summary>
        /// <param name="mode">
        /// The mode, 0-7.
        /// </param>
        /// <param name="clockPin">
        /// The level given to CB1 from outside.
        /// </param>
        public void SetMode(int mode, bool clockPin)
        {
            if (mode == _mode)
            {
                return;
            }

            bool droveClock = DrivesClock;
            _mode = mode;
            if (mode == Off)
            {
                _isRunning = false;
                _count = 0;
                _flagIsDue = false;
            }

            if (droveClock != DrivesClock)
            {
                // Taking the pin or letting go of it is no shift. No document describes it.
                _clock = true;
                _pinSeen = DrivesClock || clockPin;
            }
        }

        /// <summary>
        /// The processor reads or writes register 10: that starts eight shifts, unless some are
        /// still to be done.
        /// </summary>
        /// <param name="clockPin">
        /// The level on CB1.
        /// </param>
        public void Start(bool clockPin)
        {
            if (_isRunning || _mode == Off)
            {
                return;
            }

            _isRunning = true;
            _count = 0;
            if (DrivesClock)
            {
                _pinSeen = clockPin;
            }
            else
            {
                // An outside edge in the same clock still shifts, and eight more must follow
                // (Synertek AN5, figure 14, for mode 7; used for mode 3 too).
                _uncountedShift = clockPin != _pinSeen && clockPin != ShiftsOut;
            }
        }

        /// <summary>
        /// The processor writes the byte. It takes effect also in the middle of a transfer.
        /// </summary>
        /// <param name="value">
        /// The byte.
        /// </param>
        public void Write(byte value)
        {
            _data = value;
        }

        /// <summary>
        /// CB1 rises: this is when CB2 is looked at.
        /// </summary>
        /// <param name="dataPin">
        /// The level on CB2.
        /// </param>
        public void TakeBit(bool dataPin)
        {
            _bitAtRise = dataPin;
        }

        /// <summary>
        /// The low half of a clock: an edge seen on CB1 shifts one place.
        /// </summary>
        /// <remarks>
        /// With an outside clock the flag comes one clock after the eighth shift. No document gives
        /// that clock; the data sheets only draw the flag after the eighth edge.
        /// </remarks>
        /// <param name="clockPin">
        /// The level on CB1.
        /// </param>
        /// <returns>
        /// True when the eight shifts are done and the flag is to be set.
        /// </returns>
        public bool LowHalf(bool clockPin)
        {
            bool isDone = _flagIsDue;
            if (isDone)
            {
                Finish();
            }

            if (clockPin != _pinSeen)
            {
                _pinSeen = clockPin;
                if (clockPin != ShiftsOut)
                {
                    Shift();
                }
            }

            return isDone;
        }

        /// <summary>
        /// The high half of a clock: the chip's own clock on CB1 changes its level.
        /// </summary>
        /// <remarks>
        /// The flag comes when eight shifts are done and the clock is high. Shifting out, that is the
        /// eighth rising edge. Shifting in, the eighth shift is made just after that edge, so with
        /// the system clock CB1 has already gone low a ninth time, and the flag waits until it is
        /// high again.
        /// </remarks>
        /// <param name="timer2Clocks">
        /// True when timer 2 changes the clock now.
        /// </param>
        /// <returns>
        /// True when the eight shifts are done and the flag is to be set.
        /// </returns>
        public bool HighHalf(bool timer2Clocks)
        {
            if (!_isRunning || !DrivesClock)
            {
                return false;
            }

            if (IsClockedByTimer2 ? timer2Clocks : !StopsBeforeNinthPulse)
            {
                _clock = !_clock;
            }

            if (_count != BitsInByte || !_clock || _mode == OutForEver)
            {
                return false;
            }

            Finish();
            return true;
        }

        private bool StopsBeforeNinthPulse =>
            _count == BitsInByte && _mode == InBySystemClock && !ViaDifferences.GivesNinthPulse(_model);

        private void Finish()
        {
            _flagIsDue = false;
            _isRunning = false;
            _count = 0;
        }

        // One place. With an outside clock the register goes on shifting when the eight bits are done
        // and the flag still waits (Rockwell, SR Mode 3 and 7); it is only not counted.
        private void Shift()
        {
            if (DrivesClock)
            {
                if (!_isRunning || _count == BitsInByte)
                {
                    return;
                }
            }
            else if (_mode == Off && !ViaDifferences.ShiftsInModeZero(_model))
            {
                return;
            }

            bool top = (_data & 0x80) != 0;
            bool bit = ShiftsOut ? top : _bitAtRise;
            _data = (byte)((_data << 1) | (bit ? 1 : 0));
            if (ShiftsOut)
            {
                _lastOut = top;
            }

            CountShift();
        }

        private void CountShift()
        {
            if (_uncountedShift)
            {
                _uncountedShift = false;
                return;
            }

            if (!_isRunning || _count == BitsInByte)
            {
                return;
            }

            _count++;
            if (_count == BitsInByte)
            {
                if (_mode == OutForEver)
                {
                    _count = 0;
                }

                _flagIsDue = !DrivesClock;
            }
        }
    }
}
