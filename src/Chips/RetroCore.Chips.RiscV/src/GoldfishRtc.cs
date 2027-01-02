//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   Android emulator, docs/GOLDFISH-VIRTUAL-HARDWARE.TXT, sections "Goldfish timer" and
//   "Goldfish real-time clock" (64-bit nanosecond time, TIME_LOW latches TIME_HIGH, ALARM_LOW
//   arms the alarm).
//   Linux include/clocksource/timer-goldfish.h (register offsets) and
//   drivers/rtc/rtc-goldfish.c (the order the driver uses them in).
//

using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.RiscV
{
    /// <summary>
    /// Supplies the time a <see cref="GoldfishRtc"/> counts from.
    /// </summary>
    /// <returns>
    /// Nanoseconds; only differences between calls matter to the device.
    /// </returns>
    public delegate ulong GoldfishClockSource();

    /// <summary>
    /// Raised when the RTC's interrupt line changes level.
    /// </summary>
    /// <param name="asserted">
    /// True while the line is high.
    /// </param>
    public delegate void GoldfishInterruptChanged(bool asserted);

    /// <summary>
    /// The Goldfish real-time clock ("google,goldfish-rtc") on QEMU's virt board: a 64-bit
    /// nanosecond wall clock with one alarm.
    /// </summary>
    /// <remarks>
    /// Registers, 32 bits each:
    ///  - 0x00 TIME_LOW: read latches the whole time and returns bits 31:0; a write sets the
    ///    time from TIME_HIGH (written first) and this value.
    ///  - 0x04 TIME_HIGH: read returns bits 63:32 of the time latched by TIME_LOW.
    ///  - 0x08 ALARM_LOW: a write sets bits 31:0 of the alarm and arms it.
    ///  - 0x0C ALARM_HIGH: a write sets bits 63:32 of the alarm (written first).
    ///  - 0x10 IRQ_ENABLED: 1 lets a firing alarm raise the line.
    ///  - 0x14 CLEAR_ALARM: a write disarms the alarm.
    ///  - 0x18 ALARM_STATUS: 1 while the alarm is armed.
    ///  - 0x1C CLEAR_INTERRUPT: a write lowers the line.
    /// <para>
    /// The register names and offsets are Linux's; the latch and arm rules are the Android
    /// document's. The document's older RTC section says the alarm never fires; Linux's driver
    /// arms it and waits for the interrupt, so this device fires it. When an armed alarm's time
    /// is reached it disarms and, if IRQ_ENABLED is 1, raises the line. An alarm set in the past
    /// fires at the next <see cref="Update"/>. These last two points are not stated in either
    /// source; they are what the driver's use of the registers needs.
    /// </para>
    /// <para>
    /// Every access is one byte, as the bus delivers them. A read of byte 0 of TIME_LOW latches;
    /// a write acts when byte 3 of its register arrives, so a 32-bit store is one write.
    /// </para>
    /// </remarks>
    // Inferred, not documented: the Linux driver's oldest copyright line is "2007 Google";
    // no release date of the Android emulator's goldfish board was found.
    [Chip(Name = "Goldfish RTC",
        Description = "Real-time clock of the QEMU virt board",
        Manufacturer = "Google",
        PartNumber = "goldfish-rtc",
        Year = 2007)]
    [ChipRegisterMap(typeof(GoldfishRtcRegister), RegisterWidthBytes = 4, ByteOrder = RegisterByteOrder.LittleEndian)]
    public sealed class GoldfishRtc : ChipBase, IMemoryDevice
    {
        private readonly uint _start;
        private readonly GoldfishClockSource _clock;
        private long _offset;
        private ulong _latched;
        private uint _timeHigh;
        private ulong _alarm;
        private bool _armed;
        private bool _irqEnabled;
        private bool _line;
        private uint _writeLatch;
        private ushort _memoryType;

        /// <summary>
        /// Size of the register window.
        /// </summary>
        public const uint WindowSize = 0x1000;

        /// <summary>
        /// TIME_LOW.
        /// </summary>
        public const uint TimeLow = 0x00;

        /// <summary>
        /// TIME_HIGH.
        /// </summary>
        public const uint TimeHigh = 0x04;

        /// <summary>
        /// ALARM_LOW.
        /// </summary>
        public const uint AlarmLow = 0x08;

        /// <summary>
        /// ALARM_HIGH.
        /// </summary>
        public const uint AlarmHigh = 0x0C;

        /// <summary>
        /// IRQ_ENABLED.
        /// </summary>
        public const uint IrqEnabled = 0x10;

        /// <summary>
        /// CLEAR_ALARM.
        /// </summary>
        public const uint ClearAlarm = 0x14;

        /// <summary>
        /// ALARM_STATUS.
        /// </summary>
        public const uint AlarmStatus = 0x18;

        /// <summary>
        /// CLEAR_INTERRUPT.
        /// </summary>
        public const uint ClearInterrupt = 0x1C;

        /// <summary>
        /// Raised when the interrupt line changes level.
        /// </summary>
        public event GoldfishInterruptChanged? OnInterruptChanged;

        /// <summary>
        /// Builds the device at <paramref name="start"/>.
        /// </summary>
        /// <param name="start">
        /// Base address of the 4 KiB window.
        /// </param>
        /// <param name="clock">
        /// The running clock, in nanoseconds.
        /// </param>
        /// <param name="startTime">
        /// The wall time, in nanoseconds since 1970-01-01 UTC, that the clock's first reading
        /// stands for.
        /// </param>
        public GoldfishRtc(uint start, GoldfishClockSource clock, ulong startTime)
        {
            Name = "Goldfish RTC";
            _start = start;
            _clock = clock;
            _offset = (long)startTime - (long)clock();
        }

        /// <inheritdoc/>
        public uint StartAddress => _start;

        /// <inheritdoc/>
        public uint EndAddress => _start + WindowSize - 1;

        /// <inheritdoc/>
        public uint Size => WindowSize;

        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        /// <summary>
        /// The time the guest reads now, in nanoseconds since 1970-01-01 UTC.
        /// </summary>
        public ulong Now => (ulong)((long)_clock() + _offset);

        /// <summary>
        /// True while the alarm is armed.
        /// </summary>
        public bool IsAlarmArmed => _armed;

        /// <summary>
        /// The alarm time, in nanoseconds since 1970-01-01 UTC.
        /// </summary>
        public ulong Alarm => _alarm;

        /// <summary>
        /// True while the interrupt line is high.
        /// </summary>
        public bool IsInterruptAsserted => _line;

        /// <summary>
        /// The clock reading at which the armed alarm fires: <see cref="Update"/> need not be
        /// called before it. <see cref="ulong.MaxValue"/> while no alarm is armed.
        /// </summary>
        public ulong NextDeadline
        {
            get
            {
                if (!_armed) return ulong.MaxValue;
                long at = (long)_alarm - _offset;
                return at < 0 ? 0 : (ulong)at;
            }
        }

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address - _start < WindowSize;

        /// <inheritdoc/>
        public byte ReadByte(uint address) => Read(address, false);

        /// <inheritdoc/>
        /// <remarks>
        /// TIME_LOW gives the time now and latches nothing, so TIME_HIGH keeps what the guest
        /// last latched.
        /// </remarks>
        public override byte PeekByte(uint address) => Read(address, true);

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            uint offset = address - _start;
            int shift = (int)((offset & 3) * 8);
            _writeLatch = (_writeLatch & ~(0xFFu << shift)) | ((uint)value << shift);
            if ((offset & 3) != 3) return;

            uint data = _writeLatch;
            switch (offset & ~3u)
            {
                case TimeLow:
                    ulong time = ((ulong)_timeHigh << 32) | data;
                    _offset = (long)time - (long)_clock();
                    break;
                case TimeHigh:
                    _timeHigh = data;
                    break;
                case AlarmLow:
                    _alarm = (_alarm & 0xFFFF_FFFF_0000_0000ul) | data;
                    _armed = true;
                    break;
                case AlarmHigh:
                    _alarm = (_alarm & 0xFFFF_FFFFul) | ((ulong)data << 32);
                    break;
                case IrqEnabled:
                    _irqEnabled = (data & 1) != 0;
                    break;
                case ClearAlarm:
                    _armed = false;
                    break;
                case ClearInterrupt:
                    SetLine(false);
                    break;
            }
        }

        /// <summary>
        /// Sets the time the guest reads now, as a guest write of TIME_HIGH then TIME_LOW does.
        /// </summary>
        /// <remarks>
        /// The clock runs on from <paramref name="time"/>. The alarm, the interrupt enable and the
        /// line are left as they are.
        /// </remarks>
        /// <param name="time">
        /// The new time, in nanoseconds since 1970-01-01 UTC.
        /// </param>
        public void SetTime(ulong time)
        {
            _offset = (long)time - (long)_clock();
        }

        /// <summary>
        /// Fires the alarm if it is armed and its time has come.
        /// </summary>
        public void Update()
        {
            if (!_armed || Now < _alarm) return;
            _armed = false;
            if (_irqEnabled) SetLine(true);
        }

        /// <inheritdoc/>
        /// <remarks>
        /// The clock keeps running from where it is; the alarm, the interrupt enable and the line
        /// are cleared.
        /// </remarks>
        public override void Reset()
        {
            _armed = false;
            _irqEnabled = false;
            _writeLatch = 0;
            _timeHigh = 0;
            SetLine(false);
        }

        // One byte of a register. With peek set, TIME_LOW is read from the time now and the
        // TIME_HIGH latch is left alone.
        private byte Read(uint address, bool peek)
        {
            uint offset = address - _start;
            uint register = offset & ~3u;
            int shift = (int)((offset & 3) * 8);
            switch (register)
            {
                case TimeLow:
                    if (peek) return (byte)(Now >> shift);
                    if ((offset & 3) == 0) _latched = Now;
                    return (byte)(_latched >> shift);
                case TimeHigh:
                    return (byte)(_latched >> (32 + shift));
                case AlarmLow:
                    return (byte)(_alarm >> shift);
                case AlarmHigh:
                    return (byte)(_alarm >> (32 + shift));
                case IrqEnabled:
                    return shift == 0 && _irqEnabled ? (byte)1 : (byte)0;
                case AlarmStatus:
                    return shift == 0 && _armed ? (byte)1 : (byte)0;
                default:
                    return 0;
            }
        }

        private void SetLine(bool asserted)
        {
            if (_line == asserted) return;
            _line = asserted;
            OnInterruptChanged?.Invoke(asserted);
        }
    }
}
