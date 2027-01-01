//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.MOS.CIA.MOS6526
{
    /// <summary>
    /// The counter of the 8520: 24 bits, one up at each rising edge of the TOD pin.
    /// </summary>
    /// <remarks>
    /// 8520 specification (drawing 318029), section 1.5.10; Amiga Hardware Reference Manual, appendix F; study of the
    /// 8520R4 (6502.org forum, topic 7368), section 14. Between bits 11 and 12 the carry waits one clock:
    /// <code>
    ///   TOD pin  ->  bits 0 to 11  ->  _carry  ->  bits 12 to 23
    /// </code>
    /// </remarks>
    internal sealed class CiaEventCounter : CiaClock
    {
        private const int HighRegister = 2;
        private const int UnusedRegister = 3;
        private const uint LowBits = 0x000FFF;
        private const uint CarryStep = 0x001000;
        private const uint AllBits = 0xFFFFFF;

        private bool _pin = true;       // a pin with nothing on it is pulled up inside the chip
        private bool _carry;

        /// <summary>
        /// Makes the counter.
        /// </summary>
        public CiaEventCounter()
            : base(HighRegister, 0)
        {
        }

        /// <summary>
        /// The alarm is also compared in the clock in which only the lower half has changed.
        /// </summary>
        /// <remarks>
        /// No document describes the wrong alarm that comes of it, nor which chips give it. Known are only the two
        /// halves of the counter and the clock between them (study, section 14h).
        /// </remarks>
        public bool ComparesHalfChangedCount { get; set; }

        /// <summary>
        /// Sets the level of the TOD pin.
        /// </summary>
        /// <param name="level">
        /// True = high.
        /// </param>
        /// <param name="now">
        /// Number of the clock.
        /// </param>
        public void SetPin(bool level, long now)
        {
            bool rises = level && !_pin;
            _pin = level;
            if (!rises || !IsRunning)
            {
                return;
            }
            AddCarry();
            uint low = (Count + 1) & LowBits;
            Count = (Count & ~LowBits) | low;
            _carry = low == 0;
            LookAgain(now);
        }

        /// <inheritdoc/>
        public override bool Clock(long now)
        {
            Due = Never;
            if (!_carry)
            {
                return CompareWithAlarm();
            }
            bool alarm = ComparesHalfChangedCount && CompareWithAlarm();
            AddCarry();
            LookAgain(now);
            return alarm;
        }

        /// <summary>
        /// Register B is not connected. No document says what a read of it gives; $FF is what an undriven bus with
        /// pull-up resistors gives.
        /// </summary>
        /// <param name="register">
        /// Register, counted from register 8.
        /// </param>
        /// <returns>
        /// The value.
        /// </returns>
        public override byte Peek(int register) => register == UnusedRegister ? (byte)0xFF : base.Peek(register);

        /// <inheritdoc/>
        protected override byte WritableBits(int register) => register == UnusedRegister ? (byte)0x00 : (byte)0xFF;

        /// <inheritdoc/>
        protected override void LookAgain(long now) => Due = now + 1;

        /// <inheritdoc/>
        protected override void Stopped() => _carry = false;

        private void AddCarry()
        {
            if (_carry)
            {
                _carry = false;
                Count = (Count + CarryStep) & AllBits;
            }
        }
    }
}
