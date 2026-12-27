//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.Sun
{
    /// <summary>
    /// Sun-4c Counter/Timer registers. Values are the byte offset from the chip
    /// base; each register is a 32-bit big-endian word (the byte-oriented chip
    /// browser shows the most-significant byte at the listed offset).
    /// </summary>
    /// <remarks>
    /// Every row is <see cref="RegisterAccess.ReadHasSideEffects"/>: a CPU read of byte 0
    /// of any word takes a copy of the word that the next three byte reads come from, and
    /// the last byte of a whole-word limit read clears L and the interrupt. The chip's
    /// <c>PeekByte</c> does neither.
    /// </remarks>
    public enum Sun4cCounterTimerRegister
    {
        /// <summary>Counter10 — counter 0, the level 10 timer.</summary>
        [System.ComponentModel.Description("Counter 0 (32-bit), level 10. Bit 31 = L (limit reached), bits 30:10 = count in microseconds. Reading does not clear L; writable for testing.")]
        [ChipRegisterBits(typeof(Sun4cCounterTimerTopByteBits), Access = RegisterAccess.ReadHasSideEffects)]
        Counter10 = 0x00,

        /// <summary>Limit10 — limit 0, for counter 0.</summary>
        [System.ComponentModel.Description("Limit 0 (32-bit). Bit 31 = L. A whole-word read clears both L bits and the level 10 interrupt; writing sets counter 0 back to 1 us. 0 = free run.")]
        [ChipRegisterBits(typeof(Sun4cCounterTimerTopByteBits), Access = RegisterAccess.ReadHasSideEffects)]
        Limit10 = 0x04,

        /// <summary>Counter14 — counter 1, the level 14 timer.</summary>
        [System.ComponentModel.Description("Counter 1 (32-bit), level 14. Bit 31 = L (limit reached), bits 30:10 = count in microseconds. Reading does not clear L; writable for testing.")]
        [ChipRegisterBits(typeof(Sun4cCounterTimerTopByteBits), Access = RegisterAccess.ReadHasSideEffects)]
        Counter14 = 0x08,

        /// <summary>Limit14 — limit 1, for counter 1.</summary>
        [System.ComponentModel.Description("Limit 1 (32-bit). Bit 31 = L. A whole-word read clears both L bits and the level 14 interrupt; writing sets counter 1 back to 1 us. 0 = free run.")]
        [ChipRegisterBits(typeof(Sun4cCounterTimerTopByteBits), Access = RegisterAccess.ReadHasSideEffects)]
        Limit14 = 0x0C,
    }

    /// <summary>
    /// Bits of the top byte (bits 31:24) of a Sun-4c counter or limit word, the byte the
    /// chip browser reads at each register's offset.
    /// </summary>
    /// <remarks>
    /// Only bit 31 L has a name in the code (<see cref="Sun4cCounterTimer.LimitReachedBit"/>).
    /// Bits 30:24 are the top of the 21-bit count, not flags, so they have no row.
    /// </remarks>
    [Flags]
    public enum Sun4cCounterTimerTopByteBits : byte
    {
        /// <summary>
        /// Bit 31 of the word (bit 7 of its top byte) -- L, the limit was reached.
        /// </summary>
        [System.ComponentModel.Description("L (word bit 31): the counter reached its limit; set in both the counter and the limit")]
        LimitReached = 1 << 7,
    }

    /// <summary>
    /// Sun-4c counter/timers: two counter / limit pairs at type 1 <c>0xF3000000</c>, counter 0
    /// on interrupt level 10 and counter 1 on level 14.
    /// </summary>
    /// <remarks>
    /// <para><b>Sources</b></para>
    /// The S4-MMU section of the S4 Chip Set (960-1043-03) PDF p236-237 (S4-MMU p10-11), and
    /// the SPARCstation-1 Programmer's Model 4.2.1.4 (PDF p20). This replaces an older version
    /// that reset the limits to 10001 us, wrapped the counter to 0, never set L in the limit,
    /// cleared nothing on a limit read and raised the interrupt as a one-shot event.
    /// <para><b>Registers</b></para>
    /// Four words, +0x0 counter 0, +0x4 limit 0, +0x8 counter 1, +0xC limit 1:
    ///  - bit 31 is L (limit reached), bits 30:10 a 21-bit value, bits 9:0 read 0.
    ///  - the counter goes up by one at bit 10 every microsecond.
    ///  - they sit behind an 8-bit interface ("Because of the 8-bit interface unpredictable
    ///    carrys could occur", PDF p237), so every byte is reached on its own and a halfword
    ///    or byte access is normal. The SS1+ PROM sets a limit with one halfword store.
    /// <para><b>Behaviour</b></para>
    /// From PDF p236-237:
    ///  - when the counter equals the limit, it is set back to 1 us on the next increment;
    ///    then L is set in both registers and the timer's interrupt line goes active.
    ///  - L and the interrupt clear when the limit is read, "read Word only": a whole-word
    ///    read. Reading the counter clears nothing.
    ///  - writing the limit sets the counter back to 1 us. With the 8-bit interface each byte
    ///    written is a limit write.
    ///  - the counters are "separately writeable for testing purposes".
    ///  - reset sets the counters to 1 us and the limits to 0. Limit 0 is free run: the
    ///    counter overflows back to zero about every 2 s and the interrupt occurs then
    ///    (Programmer's Model p12).
    ///  - "Counter increments are internally held off until the read completes, but no
    ///    increments will be missed." A word read reaches this chip as four byte reads inside
    ///    one instruction; the word is taken at its first byte and the other three come from
    ///    that copy, and time that passes meanwhile is counted afterwards.
    /// <para><b>Sleeping</b></para>
    /// The chip is on the CPU clock, so that a count and an interrupt come on the right clock,
    /// but it has work only when a counter reaches its limit or its top. It tells the scheduler
    /// how many clocks it can skip until then (<see cref="IWakeableDevice"/>). A register access
    /// wakes it first and counts the time slept through. A debugger peek does not wake it: it
    /// shows the count of the last call.
    /// <para><b>Not documented</b></para>
    /// Choices where no page says what the hardware does:
    ///  - a write never changes L; only the 21-bit value is written.
    ///  - a counter passing the top of its 21 bits while a non-zero limit is set (only
    ///    possible after a test write of the counter) throws.
    ///  - the "unpredictable carrys" of a byte-wise counter write are not modelled; each
    ///    byte is stored as written.
    /// </remarks>
    [Chip(0,
        Name = "Sun4cCounterTimer",
        Description = "Sun-4c counter/timers — two counter/limit pairs (levels 10 and 14) at 0xF3000000",
        Manufacturer = "Sun Microsystems",
        PartNumber = "Sun-4c Counter/Timer",
        Year = 1989)]
    [ChipRegisterMap(typeof(Sun4cCounterTimerRegister))]
    public sealed class Sun4cCounterTimer : ChipBase, IMemoryDevice, IWakeableDevice
    {
        /// <summary>
        /// Default Sun-4c base address.
        /// </summary>
        public const uint DefaultBase = 0xF300_0000;

        /// <summary>
        /// Bit 31 L: the limit was reached.
        /// </summary>
        public const uint LimitReachedBit = 0x8000_0000;

        /// <summary>
        /// Bits 30:10: the 21-bit value.
        /// </summary>
        public const uint CountMask = 0x7FFF_FC00;

        /// <summary>
        /// The 21-bit value starts at bit 10.
        /// </summary>
        public const int CountShift = 10;

        private const uint RegisterWindowSize = 0x10;
        private const uint CountMax = CountMask >> CountShift;   // 21 bits
        private const long NanosecondsPerMicrosecond = 1000;

        private readonly uint _startAddress;
        private ushort _memoryType;

        // Per timer: index 0 = counter 0 (level 10), 1 = counter 1 (level 14).
        private readonly uint[] _count = new uint[2];
        private readonly uint[] _limit = new uint[2];
        private readonly bool[] _limitReached = new bool[2];
        private readonly bool[] _interrupt = new bool[2];

        // Emulated time not yet turned into microseconds.
        private long _lastNs;
        private bool _haveLastNs;
        private long _pendingNs;

        // The scheduler's call that brings the counters up to the present before a register
        // access while the chip sleeps, and the rate it clocks the chip at. Null and 0 when the
        // chip is driven by hand.
        private DeviceWake? _wake;
        private double _clockHz;

        // A read in progress: the word taken at its byte 0, and how many of its bytes in a
        // row have been read since.
        private bool _readActive;
        private uint _readOffset;
        private uint _readWord;
        private int _readBytes;

        /// <summary>
        /// Raised when a timer's interrupt line changes level.
        /// </summary>
        /// <param name="asserted">
        /// <c>true</c> when the line is now active.
        /// </param>
        public delegate void InterruptLineChangedHandler(bool asserted);

        /// <summary>
        /// Fires when counter 0's interrupt line (level 10) changes.
        /// </summary>
        public event InterruptLineChangedHandler? OnLevel10Changed;

        /// <summary>
        /// Fires when counter 1's interrupt line (level 14) changes.
        /// </summary>
        public event InterruptLineChangedHandler? OnLevel14Changed;

        /// <summary>
        /// Create the counter/timers at a base address.
        /// </summary>
        /// <param name="startAddress">
        /// Physical address of counter 0; <c>0xF3000000</c> on every Sun-4c.
        /// </param>
        public Sun4cCounterTimer(uint startAddress = DefaultBase)
        {
            Name = "Sun4cCounterTimer";
            _startAddress = startAddress;
            Reset();
        }

        /// <summary>
        /// <c>true</c> while counter 0's interrupt line (level 10) is active.
        /// </summary>
        public bool Level10Asserted => _interrupt[0];

        /// <summary>
        /// <c>true</c> while counter 1's interrupt line (level 14) is active.
        /// </summary>
        public bool Level14Asserted => _interrupt[1];

        /// <inheritdoc/>
        public uint StartAddress => _startAddress;

        /// <inheritdoc/>
        public uint EndAddress => _startAddress + RegisterWindowSize - 1;

        /// <inheritdoc/>
        public uint Size => RegisterWindowSize;

        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        /// <summary>
        /// SB_RESET: counters to 1 us, limits to 0, L bits and interrupts clear (PDF p236).
        /// </summary>
        public override void Reset()
        {
            _wake?.Invoke();
            for (int t = 0; t < 2; t++)
            {
                _count[t] = 1;
                _limit[t] = 0;
                _limitReached[t] = false;
                SetInterrupt(t, false);
            }
            _pendingNs = 0;
            _readActive = false;
        }

        /// <summary>
        /// Advance both counters by the emulated time since the last tick, one count per
        /// microsecond. A tick also ends any read in progress: an instruction's bytes all
        /// arrive between two ticks.
        /// </summary>
        /// <param name="tick">
        /// The scheduler's tick; only its emulated time is used.
        /// </param>
        public override void Clock(in SchedulerTick tick)
        {
            long now = tick.EmulatedNanoseconds;
            if (_haveLastNs && now > _lastNs) _pendingNs += now - _lastNs;
            _lastNs = now;
            _haveLastNs = true;
            _readActive = false;

            long microseconds = _pendingNs / NanosecondsPerMicrosecond;
            _pendingNs -= microseconds * NanosecondsPerMicrosecond;
            while (microseconds > 0)
            {
                // Microseconds that only count are taken in one step; the one after them is work.
                uint quiet = QuietMicroseconds();
                if (quiet >= microseconds)
                {
                    _count[0] += (uint)microseconds;
                    _count[1] += (uint)microseconds;
                    return;
                }
                _count[0] += quiet;
                _count[1] += quiet;
                CountOneMicrosecond(0);
                CountOneMicrosecond(1);
                microseconds -= quiet + 1L;
            }
        }

        /// <inheritdoc/>
        public void AttachWake(DeviceWake wake, double clockHz)
        {
            _wake = wake;
            _clockHz = clockHz;
        }

        /// <summary>
        /// Answers how many clocks can pass before the next limit match or overflow.
        /// </summary>
        /// <returns>
        /// The clocks to skip.
        /// </returns>
        public long ClocksUntilWork()
        {
            if (!_haveLastNs || _clockHz <= 0) return 0;
            long due = _lastNs - _pendingNs + ((QuietMicroseconds() + 1L) * NanosecondsPerMicrosecond);
            return WakeClocks.Until(_lastNs, due, _clockHz);
        }

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address - _startAddress < RegisterWindowSize;

        /// <summary>
        /// A CPU read of one byte. Byte 0 of a word takes the word; bytes that follow it in
        /// order come from that copy. The fourth byte of a whole-word read of a limit clears
        /// L and the interrupt ("read Word only").
        /// </summary>
        /// <param name="address">
        /// Byte address.
        /// </param>
        /// <returns>
        /// The byte read.
        /// </returns>
        public byte ReadByte(uint address) => ReadImpl(address, peek: false);

        /// <summary>
        /// A debugger read: the current value, nothing cleared.
        /// </summary>
        /// <param name="address">
        /// Byte address.
        /// </param>
        /// <returns>
        /// The byte read.
        /// </returns>
        public byte PeekByte(uint address) => ReadImpl(address, peek: true);

        /// <summary>
        /// One read path for <see cref="ReadByte"/> and <see cref="PeekByte"/>. A peek reads
        /// the current value of the word and changes nothing: no copy of the word is taken,
        /// no read in progress is ended, and a limit's L and interrupt stay as they are.
        /// </summary>
        /// <param name="address">
        /// Byte address.
        /// </param>
        /// <param name="peek">
        /// <c>true</c> for a debugger read that must change nothing.
        /// </param>
        /// <returns>
        /// The byte read.
        /// </returns>
        private byte ReadImpl(uint address, bool peek)
        {
            uint offset = address - _startAddress;
            uint wordOffset = offset & 0x0C;
            int byteIndex = (int)(offset & 3);

            if (peek)
            {
                return (byte)(WordValue(wordOffset) >> ((3 - byteIndex) * 8));
            }

            // Counts the time slept through, and has the chip clocked after this instruction,
            // which ends a read that is broken off.
            _wake?.Invoke();

            if (byteIndex == 0)
            {
                _readActive = true;
                _readOffset = wordOffset;
                _readWord = WordValue(wordOffset);
                _readBytes = 1;
                return (byte)(_readWord >> 24);
            }

            if (_readActive && _readOffset == wordOffset && _readBytes == byteIndex)
            {
                byte value = (byte)(_readWord >> ((3 - byteIndex) * 8));
                _readBytes++;
                if (_readBytes == 4)
                {
                    _readActive = false;
                    if ((wordOffset & 0x04) != 0) AcknowledgeLimit((int)(wordOffset >> 3));
                }
                return value;
            }

            // A byte or halfword read that does not start at byte 0: the current value.
            _readActive = false;
            return (byte)(WordValue(wordOffset) >> ((3 - byteIndex) * 8));
        }

        /// <summary>
        /// A CPU write of one byte, through the 8-bit interface: the byte goes into the
        /// register's 21-bit value. A limit write also sets the counter back to 1 us.
        /// </summary>
        /// <param name="address">
        /// Byte address.
        /// </param>
        /// <param name="value">
        /// The byte written.
        /// </param>
        public void WriteByte(uint address, byte value)
        {
            _wake?.Invoke();
            uint offset = address - _startAddress;
            uint wordOffset = offset & 0x0C;
            int t = (int)(wordOffset >> 3);
            int shift = (3 - (int)(offset & 3)) * 8;

            bool isLimit = (wordOffset & 0x04) != 0;
            uint old = (isLimit ? _limit[t] : _count[t]) << CountShift;
            uint word = (old & ~(0xFFu << shift)) | ((uint)value << shift);
            uint field = (word & CountMask) >> CountShift;

            if (isLimit)
            {
                _limit[t] = field;
                _count[t] = 1;
                return;
            }
            _count[t] = field;
        }

        /// <summary>
        /// The word a register reads as now.
        /// </summary>
        /// <param name="wordOffset">
        /// 0x0, 0x4, 0x8 or 0xC.
        /// </param>
        /// <returns>
        /// L in bit 31, the 21-bit value in bits 30:10.
        /// </returns>
        private uint WordValue(uint wordOffset)
        {
            int t = (int)(wordOffset >> 3);
            uint field = (wordOffset & 0x04) != 0 ? _limit[t] : _count[t];
            uint value = field << CountShift;
            if (_limitReached[t]) value |= LimitReachedBit;
            return value;
        }

        /// <summary>
        /// A whole-word limit read: both L bits and the interrupt clear (PDF p236).
        /// </summary>
        /// <param name="t">
        /// Timer 0 or 1.
        /// </param>
        private void AcknowledgeLimit(int t)
        {
            _limitReached[t] = false;
            SetInterrupt(t, false);
        }

        /// <summary>
        /// How many of the next microseconds only add one to both counters.
        /// </summary>
        /// <returns>
        /// The count for the counter that is first at its limit or its top; 0 when the next
        /// microsecond has work.
        /// </returns>
        private uint QuietMicroseconds() => Math.Min(QuietMicroseconds(0), QuietMicroseconds(1));

        /// <summary>
        /// How many of the next microseconds only add one to a counter.
        /// </summary>
        /// <param name="t">
        /// Timer 0 or 1.
        /// </param>
        /// <returns>
        /// Microseconds until the counter equals its limit, or the top of its 21 bits when it
        /// runs free or is past its limit.
        /// </returns>
        private uint QuietMicroseconds(int t)
        {
            uint last = _limit[t] != 0 && _count[t] <= _limit[t] ? _limit[t] : CountMax;
            return last - _count[t];
        }

        /// <summary>
        /// One microsecond on one counter.
        /// </summary>
        /// <param name="t">
        /// Timer 0 or 1.
        /// </param>
        private void CountOneMicrosecond(int t)
        {
            uint limit = _limit[t];
            if (limit != 0 && _count[t] == limit)
            {
                // The values matched: back to 1 us on this increment (PDF p236).
                _count[t] = 1;
                LimitReached(t);
                return;
            }

            uint next = _count[t] + 1;
            if (next > CountMax)
            {
                if (limit != 0)
                {
                    throw new NotSupportedException(
                        $"Sun-4c counter/timer: counter {t} passed its 21-bit top with limit {limit} set (only possible after a test write of the counter); the documents do not say what happens.");
                }
                // Free run: "Interrupts will occur when the counter overflows back to zero"
                // (Programmer's Model p12).
                _count[t] = 0;
                LimitReached(t);
                return;
            }
            _count[t] = next;
        }

        /// <summary>
        /// Set L in both registers and raise the timer's interrupt line (PDF p236).
        /// </summary>
        /// <param name="t">
        /// Timer 0 or 1.
        /// </param>
        private void LimitReached(int t)
        {
            _limitReached[t] = true;
            SetInterrupt(t, true);
        }

        /// <summary>
        /// Drive one timer's interrupt line.
        /// </summary>
        /// <param name="t">
        /// Timer 0 (level 10) or 1 (level 14).
        /// </param>
        /// <param name="asserted">
        /// The new level.
        /// </param>
        private void SetInterrupt(int t, bool asserted)
        {
            if (_interrupt[t] == asserted) return;
            _interrupt[t] = asserted;
            if (t == 0) OnLevel10Changed?.Invoke(asserted);
            else OnLevel14Changed?.Invoke(asserted);
        }
    }
}
