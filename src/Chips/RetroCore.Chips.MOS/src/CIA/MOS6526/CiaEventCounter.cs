//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.MOS.CIA.MOS6526
{
    /// <summary>
    /// The 24-bit event counter of the 8520, in registers 8 (low), 9 and $A (high). It stands where
    /// the 6526 has its time-of-day clock.
    /// </summary>
    /// <remarks>
    /// <para><b>Source</b></para>
    /// Amiga Hardware Reference Manual, appendix F, "Time of Day Clock". What a write to the middle
    /// byte does, that a write to the low byte compares with the alarm at once, and that the high byte
    /// does not freeze while the alarm bit is set, are not in the Commodore manuals.
    /// </remarks>
    internal sealed class CiaEventCounter
    {
        private const uint CounterMask = 0xFFFFFF;

        private readonly CiaInterrupt _interrupts;
        private uint _counter;
        private uint _alarm;
        private uint _held;          // what reads give while frozen
        private bool _frozen;
        private bool _stopped = true;

        /// <summary>
        /// True for the older parts, whose upper 12 bits change a moment after the lower 12 have
        /// rolled over. The alarm is compared in that moment too. Not in the Commodore manuals.
        /// </summary>
        internal bool HasRollOverFault;

        /// <summary>
        /// Creates the counter, stopped at zero.
        /// </summary>
        /// <param name="interrupts">
        /// Where the alarm interrupt goes.
        /// </param>
        internal CiaEventCounter(CiaInterrupt interrupts) => _interrupts = interrupts;

        /// <summary>
        /// One rising edge on the TOD pin.
        /// </summary>
        internal void Pulse()
        {
            if (_stopped) return;

            uint next = (_counter + 1) & CounterMask;
            if (HasRollOverFault && (next & 0xFFF) == 0)
            {
                CompareAlarm(_counter & 0xFFF000);
            }
            _counter = next;
            CompareAlarm(_counter);
        }

        /// <summary>
        /// Reads one byte; the high byte freezes what is read until the low byte is read.
        /// </summary>
        /// <param name="byteNumber">
        /// 0 = low, 1 = middle, 2 = high.
        /// </param>
        /// <param name="alarmSelected">
        /// CRB bit 7.
        /// </param>
        /// <returns>
        /// The byte.
        /// </returns>
        internal byte Read(int byteNumber, bool alarmSelected)
        {
            if (byteNumber == 2 && !_frozen)
            {
                _held = _counter;
                _frozen = !alarmSelected;
            }
            byte value = Peek(byteNumber);
            if (byteNumber == 0) _frozen = false;
            return value;
        }

        /// <summary>
        /// What a read would give, without freezing or releasing anything.
        /// </summary>
        /// <param name="byteNumber">
        /// 0 = low, 1 = middle, 2 = high.
        /// </param>
        /// <returns>
        /// The byte.
        /// </returns>
        internal byte Peek(int byteNumber) => (byte)((_frozen ? _held : _counter) >> (8 * byteNumber));

        /// <summary>
        /// Writes one byte of the counter or of the alarm.
        /// </summary>
        /// <param name="byteNumber">
        /// 0 = low, 1 = middle, 2 = high.
        /// </param>
        /// <param name="value">
        /// The byte.
        /// </param>
        /// <param name="alarmSelected">
        /// CRB bit 7: write the alarm.
        /// </param>
        internal void Write(int byteNumber, byte value, bool alarmSelected)
        {
            int shift = 8 * byteNumber;
            uint others = CounterMask & ~(0xFFu << shift);
            if (alarmSelected)
            {
                _alarm = (_alarm & others) | ((uint)value << shift);
                return;
            }

            _counter = (_counter & others) | ((uint)value << shift);
            if (byteNumber == 2)
            {
                _stopped = true;
            }
            else if (byteNumber == 0)
            {
                _stopped = false;
                CompareAlarm(_counter);
            }
        }

        private void CompareAlarm(uint count)
        {
            if (count == _alarm) _interrupts.Request(CiaInterruptSource.Alarm);
        }
    }
}
