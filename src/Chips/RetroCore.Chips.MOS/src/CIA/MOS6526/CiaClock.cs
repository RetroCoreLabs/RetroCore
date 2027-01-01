//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Scheduling;

namespace RetroCore.Chips.MOS.CIA.MOS6526
{
    /// <summary>
    /// Registers 8 to B: something that counts pulses, with an alarm. The 6526 counts time there
    /// (<see cref="CiaTimeOfDay"/>), the 8520 plain pulses (<see cref="CiaEventCounter"/>).
    /// </summary>
    /// <remarks>
    /// Both have the same rules for the program: the highest register stops the count when it is written and freezes
    /// what is read when it is read; register 8 starts it and lets it go on. MOS 6526 data sheet, section Time of day;
    /// 8520 specification, section 1.5.10.
    /// </remarks>
    internal abstract class CiaClock
    {
        /// <summary>
        /// The clock number that never comes.
        /// </summary>
        protected const long Never = long.MaxValue;

        private const int LowestRegister = 0;

        private readonly int _highestRegister;
        private readonly uint _firstCount;

        private uint _frozenCount;
        private bool _isFrozen;
        private uint _alarm;
        private bool _wasEqual;

        /// <summary>
        /// Makes the counter.
        /// </summary>
        /// <param name="highestRegister">
        /// The register that stops and freezes, counted from register 8.
        /// </param>
        /// <param name="firstCount">
        /// The count after a reset.
        /// </param>
        protected CiaClock(int highestRegister, uint firstCount)
        {
            _highestRegister = highestRegister;
            _firstCount = firstCount;
            Count = firstCount;
            _wasEqual = firstCount == _alarm;
        }

        /// <summary>
        /// The next clock in which there is something to do here.
        /// </summary>
        public long Due { get; protected set; } = Never;

        /// <summary>
        /// The count, a byte for each register, register 8 in the lowest one.
        /// </summary>
        protected uint Count { get; set; }

        /// <summary>
        /// The count goes on with the pulses.
        /// </summary>
        protected bool IsRunning { get; private set; }

        /// <summary>
        /// Stops the count, sets its first value and clears the alarm.
        /// </summary>
        /// <param name="now">
        /// Number of the clock.
        /// </param>
        public void Reset(long now)
        {
            Count = _firstCount;
            _alarm = 0;
            _isFrozen = false;
            _wasEqual = Count == _alarm;
            IsRunning = false;
            Stopped();
            LookAgain(now);
        }

        /// <summary>
        /// Does the work of a clock. Called when <see cref="Due"/> has come.
        /// </summary>
        /// <param name="now">
        /// Number of the clock.
        /// </param>
        /// <returns>
        /// True when count and alarm have become equal.
        /// </returns>
        public abstract bool Clock(long now);

        /// <summary>
        /// Clocks in which nothing happens here.
        /// </summary>
        /// <param name="now">
        /// Number of the present clock.
        /// </param>
        /// <returns>
        /// How many; <see cref="IWakeableDevice.NoWorkUntilWoken"/> for no end.
        /// </returns>
        public long ClocksUntilWork(long now) => Due == Never ? IWakeableDevice.NoWorkUntilWoken : Due - now - 1;

        /// <summary>
        /// Reads a register without an effect.
        /// </summary>
        /// <param name="register">
        /// Register, counted from register 8.
        /// </param>
        /// <returns>
        /// The value.
        /// </returns>
        public virtual byte Peek(int register) => (byte)((_isFrozen ? _frozenCount : Count) >> (register * 8));

        /// <summary>
        /// Reads a register. The alarm cannot be read.
        /// </summary>
        /// <param name="register">
        /// Register, counted from register 8.
        /// </param>
        /// <param name="alarmSelected">
        /// Bit 7 of control register B. While it is 1, reading neither freezes nor lets go (study of the 8521R1 and
        /// of the 8520R4, sections 14b).
        /// </param>
        /// <returns>
        /// The value.
        /// </returns>
        public byte Read(int register, bool alarmSelected)
        {
            byte value = Peek(register);
            if (alarmSelected)
            {
                return value;
            }
            if (register == _highestRegister && !_isFrozen)
            {
                _isFrozen = true;
                _frozenCount = Count;
            }
            else if (register == LowestRegister)
            {
                _isFrozen = false;
            }
            return value;
        }

        /// <summary>
        /// Writes a register of the count or of the alarm.
        /// </summary>
        /// <param name="register">
        /// Register, counted from register 8.
        /// </param>
        /// <param name="value">
        /// The byte.
        /// </param>
        /// <param name="alarmSelected">
        /// Bit 7 of control register B: 1 = the alarm.
        /// </param>
        /// <param name="now">
        /// Number of the clock.
        /// </param>
        public void Write(int register, byte value, bool alarmSelected, long now)
        {
            value &= WritableBits(register);
            if (alarmSelected)
            {
                _alarm = WithByte(_alarm, register, value);
            }
            else
            {
                WriteCount(register, value, now);
            }
            LookAgain(now);
        }

        /// <summary>
        /// Compares count and alarm.
        /// </summary>
        /// <returns>
        /// True when they are equal and were not the last time.
        /// </returns>
        protected bool CompareWithAlarm()
        {
            bool isEqual = Count == _alarm;
            bool becameEqual = isEqual && !_wasEqual;
            _wasEqual = isEqual;
            return becameEqual;
        }

        /// <summary>
        /// The bits of a register that exist.
        /// </summary>
        /// <param name="register">
        /// Register, counted from register 8.
        /// </param>
        /// <returns>
        /// The bits.
        /// </returns>
        protected abstract byte WritableBits(int register);

        /// <summary>
        /// Count or alarm have been written: the comparison is due again.
        /// </summary>
        /// <param name="now">
        /// Number of the clock.
        /// </param>
        protected abstract void LookAgain(long now);

        /// <summary>
        /// The count has been started.
        /// </summary>
        /// <param name="now">
        /// Number of the clock.
        /// </param>
        protected virtual void Started(long now)
        {
        }

        /// <summary>
        /// The count has been stopped.
        /// </summary>
        protected virtual void Stopped()
        {
        }

        /// <summary>
        /// Something about the count that is written is not as the program wrote it.
        /// </summary>
        /// <param name="register">
        /// Register, counted from register 8.
        /// </param>
        /// <param name="value">
        /// The byte.
        /// </param>
        /// <returns>
        /// The byte that is stored.
        /// </returns>
        protected virtual byte AsStored(int register, byte value) => value;

        private static uint WithByte(uint all, int register, byte value)
        {
            int shift = register * 8;
            return (all & ~(0xFFu << shift)) | ((uint)value << shift);
        }

        private void WriteCount(int register, byte value, long now)
        {
            Count = WithByte(Count, register, AsStored(register, value));
            if (register == _highestRegister)
            {
                IsRunning = false;
                Stopped();
            }
            else if (register == LowestRegister && !IsRunning)
            {
                IsRunning = true;
                Started(now);
            }
        }
    }
}
