//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.Intersil
{
    /// <summary>
    /// ICM7170 register indices. Values are the register index, which equals the
    /// byte offset from the chip base when the chip is byte-addressed
    /// (<c>addrShift = 0</c>, as on the Sun-3 OBIO — the current deployment). On
    /// a host that wires the chip with a non-zero address shift the byte offset
    /// is index left-shift shift; the Cli chip browser's flat-offset model
    /// assumes <c>addrShift = 0</c>.
    /// </summary>
    public enum Icm7170Register
    {
        /// <summary>Hundredths of seconds counter. Reading increments it (oscillator-running probe).</summary>
        [System.ComponentModel.Description("Counter, hundredths of a second (0-99); the read latches the time in all counters")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        CentiSeconds = 0x00,

        /// <summary>Hours counter (0-23 binary).</summary>
        [System.ComponentModel.Description("Counter, hours: 0-23, or 1-12 with bit 7 = PM in 12-hour mode")]
        [ChipRegisterBits(typeof(Icm7170HoursBits), Access = RegisterAccess.ReadWrite)]
        Hours = 0x01,

        /// <summary>Minutes counter (0-59).</summary>
        [System.ComponentModel.Description("Counter, minutes (0-59)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Minutes = 0x02,

        /// <summary>Seconds counter (0-59).</summary>
        [System.ComponentModel.Description("Counter, seconds (0-59)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Seconds = 0x03,

        /// <summary>Month counter (1-12).</summary>
        [System.ComponentModel.Description("Counter, month (1-12)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Month = 0x04,

        /// <summary>Day-of-month counter (1-31).</summary>
        [System.ComponentModel.Description("Counter, day of the month (1-31)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        DayOfMonth = 0x05,

        /// <summary>Year counter (offset from 1968).</summary>
        [System.ComponentModel.Description("Counter, year (0-99); on the Sun-3 counted from 1968")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Year = 0x06,

        /// <summary>Day-of-week counter (0=Sunday).</summary>
        [System.ComponentModel.Description("Counter, day of the week (0-6, 0 = Sunday)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        DayOfWeek = 0x07,

        /// <summary>Interrupt status (read clears + acks) / interrupt mask (write).</summary>
        [System.ComponentModel.Description("Interrupt status (read, the read clears it) / Interrupt mask (write)")]
        [ChipRegisterBits(typeof(Icm7170InterruptBits), Access = RegisterAccess.ReadHasSideEffects)]
        Interrupt = 0x10,

        /// <summary>Command register (write-only; reads return 0xFF).</summary>
        [System.ComponentModel.Description("Command: crystal, 12 or 24 hours, run, interrupt enable, test")]
        [ChipRegisterBits(typeof(Icm7170CommandBits), Access = RegisterAccess.WriteOnly)]
        Command = 0x11,

        /// <summary>
        /// Alarm, hundredths of a second.
        /// </summary>
        [System.ComponentModel.Description("Alarm, hundredths of a second")]
        [ChipRegisterBits(typeof(Icm7170AlarmBits), Access = RegisterAccess.ReadWrite)]
        AlarmCentiSeconds = 0x08,

        /// <summary>
        /// Alarm, hours.
        /// </summary>
        [System.ComponentModel.Description("Alarm, hours")]
        [ChipRegisterBits(typeof(Icm7170AlarmHoursBits), Access = RegisterAccess.ReadWrite)]
        AlarmHours = 0x09,

        /// <summary>
        /// Alarm, minutes.
        /// </summary>
        [System.ComponentModel.Description("Alarm, minutes")]
        [ChipRegisterBits(typeof(Icm7170AlarmBits), Access = RegisterAccess.ReadWrite)]
        AlarmMinutes = 0x0A,

        /// <summary>
        /// Alarm, seconds.
        /// </summary>
        [System.ComponentModel.Description("Alarm, seconds")]
        [ChipRegisterBits(typeof(Icm7170AlarmBits), Access = RegisterAccess.ReadWrite)]
        AlarmSeconds = 0x0B,

        /// <summary>
        /// Alarm, month.
        /// </summary>
        [System.ComponentModel.Description("Alarm, month")]
        [ChipRegisterBits(typeof(Icm7170AlarmBits), Access = RegisterAccess.ReadWrite)]
        AlarmMonth = 0x0C,

        /// <summary>
        /// Alarm, day of the month.
        /// </summary>
        [System.ComponentModel.Description("Alarm, day of the month")]
        [ChipRegisterBits(typeof(Icm7170AlarmBits), Access = RegisterAccess.ReadWrite)]
        AlarmDayOfMonth = 0x0D,

        /// <summary>
        /// Alarm, year.
        /// </summary>
        [System.ComponentModel.Description("Alarm, year")]
        [ChipRegisterBits(typeof(Icm7170AlarmBits), Access = RegisterAccess.ReadWrite)]
        AlarmYear = 0x0E,

        /// <summary>
        /// Alarm, day of the week.
        /// </summary>
        [System.ComponentModel.Description("Alarm, day of the week")]
        [ChipRegisterBits(typeof(Icm7170AlarmBits), Access = RegisterAccess.ReadWrite)]
        AlarmDayOfWeek = 0x0F,
    }

    /// <summary>ICM7170 interrupt status/mask register bits.</summary>
    [Flags]
    public enum Icm7170InterruptBits : byte
    {
        /// <summary>Bit 0: alarm time-match interrupt.</summary>
        [System.ComponentModel.Description("The time equals the alarm registers")]
        Alarm = 0x01,
        /// <summary>Bit 1: 1/100-second periodic (100 Hz).</summary>
        [System.ComponentModel.Description("Every 1/100 second")]
        HundredthSecond = 0x02,
        /// <summary>Bit 2: 1/10-second periodic (10 Hz).</summary>
        [System.ComponentModel.Description("Every 1/10 second")]
        TenthSecond = 0x04,
        /// <summary>Bit 3: per-second periodic.</summary>
        [System.ComponentModel.Description("Every second")]
        Second = 0x08,
        /// <summary>Bit 4: per-minute periodic.</summary>
        [System.ComponentModel.Description("Every minute")]
        Minute = 0x10,
        /// <summary>Bit 5: per-hour periodic.</summary>
        [System.ComponentModel.Description("Every hour")]
        Hour = 0x20,
        /// <summary>Bit 6: per-day periodic.</summary>
        [System.ComponentModel.Description("Every day")]
        Day = 0x40,
        /// <summary>Bit 7: interrupt pending (read-only).</summary>
        [System.ComponentModel.Description("The chip has raised its interrupt; status only, not a mask bit")]
        Pending = 0x80,
    }

    /// <summary>
    /// Intersil ICM7170 Real-Time Clock — 18 registers exposing time-of-day,
    /// alarm compare, periodic interrupts and a command/status surface.
    /// </summary>
    /// <remarks>
    /// 18 registers at byte offsets <c>0x00</c>-<c>0x11</c> (typically address-shifted
    /// by 1 on Sun hardware, so bus addresses <c>0x00</c>, <c>0x02</c>, <c>0x04</c>,
    /// ... <c>0x22</c> map to register indices 0-17).
    ///
    /// Register map:
    ///   0x00  CSEC     Hundredths of seconds (0-99)
    ///   0x01  HOUR     Hours (0-23, binary)
    ///   0x02  MIN      Minutes (0-59)
    ///   0x03  SEC      Seconds (0-59)
    ///   0x04  MON      Month (1-12)
    ///   0x05  DAY      Day of month (1-31)
    ///   0x06  YEAR     Year (offset from 1968)
    ///   0x07  DOW      Day of week (0=Sunday)
    ///   0x08-0x0F       Alarm compare registers (same layout)
    ///   0x10  INT      Interrupt status/mask (read clears, write sets mask)
    ///   0x11  CMD      Command register (write-only, read returns 0xFF)
    ///
    /// Command register bits:
    ///   Bit 4: INTENA  — global interrupt enable
    ///   Bit 3: RUN     — clock running (reads populate from host time)
    ///   Bit 2: FMT24   — 24-hour format
    ///   Bits 1:0: FREQ — crystal frequency select
    ///
    /// Interrupt register bits:
    ///   Bit 7: PENDING — interrupt pending (read-only)
    ///   Bit 1: HSEC    — 1/100 second periodic (100 Hz)
    ///   Bit 2: TSEC    — 1/10 second periodic (10 Hz)
    ///   Bit 3-6: SEC/MIN/HOUR/DAY periodic (not commonly used)
    ///   Bit 0: ALARM   — time match
    ///
    /// Reading the INT register returns the accumulated status and CLEARS it (acknowledge).
    ///
    /// Reference: Intersil ICM7170 datasheet, TME tme-0.8/ic/isil7170.c
    /// </remarks>
    [Chip(0,
        Name = "ICM7170",
        Description = "Real-Time Clock — 18 registers, periodic + alarm interrupts",
        Manufacturer = "Intersil",
        PartNumber = "ICM7170",
        Year = 1984)]
    [ChipRegisterMap(typeof(Icm7170Register))]
    public class Intersil7170 : ChipBase, IMemoryDevice
    {
        // ── Register indices ──
        const int REG_CSEC = 0x00;
        const int REG_HOUR = 0x01;
        const int REG_MIN = 0x02;
        const int REG_SEC = 0x03;
        const int REG_MON = 0x04;
        const int REG_DAY = 0x05;
        const int REG_YEAR = 0x06;
        const int REG_DOW = 0x07;
        const int REG_INT = 0x10;
        const int REG_CMD = 0x11;
        const int REG_COUNT = 0x12;

        // ── Command register bits ──
        const byte CMD_INTENA = 0x10;
        const byte CMD_RUN = 0x08;
        const byte CMD_FMT24 = 0x04;
        const byte CMD_FREQ_MASK = 0x03;

        // ── Interrupt register bits ──
        const byte INT_PENDING = 0x80;
        const byte INT_DAY = 0x40;
        const byte INT_HOUR = 0x20;
        const byte INT_MIN = 0x10;
        const byte INT_SEC = 0x08;
        const byte INT_TSEC = 0x04;
        const byte INT_HSEC = 0x02;
        const byte INT_ALARM = 0x01;

        // ── State ──
        readonly byte[] _regs = new byte[REG_COUNT];
        byte _intMask;      // interrupt mask (written via INT register)
        byte _cmdReg;       // command register (write-only)

        // ── Periodic interrupt timing ──
        int _tickCounter;   // counts Clock() calls
        readonly int _hsecPeriod;    // Clock() calls per 1/100 second

        // ── Interrupt output (edge-detected, matching TME _tme_isil7170_callout) ──
        bool _intAsserted;  // tracks last signalled state to avoid redundant callbacks

        /// <summary>
        /// Raised when the open-drain interrupt output transitions;
        /// <paramref name="asserted"/> is true on assert, false on release.
        /// </summary>
        /// <param name="asserted">
        /// True when the interrupt line is being driven low (asserted),
        /// false when it is released.
        /// </param>
        public delegate void InterruptDelegate(bool asserted);

        /// <summary>
        /// Edge-detected interrupt output — fires only when the asserted state changes.
        /// </summary>
        public event InterruptDelegate? OnInterrupt;

        // ── Address shift (Sun-3 uses shift=0 since OBIO addresses are byte-level) ──
        readonly int _addrShift;
        readonly uint _startAddress;
        readonly uint _size;
        ushort _memoryType;

        /// <summary>
        /// Create an Intersil ICM7170 RTC.
        /// </summary>
        /// <param name="startAddress">
        /// Base OBIO address (e.g., <c>0x060000</c>).
        /// </param>
        /// <param name="size">
        /// Total address range size in bytes claimed by the chip on the bus
        /// (covers all 18 registers plus any address-shift padding).
        /// </param>
        /// <param name="clocksPerHsec">
        /// Number of <see cref="Tick"/> calls per <c>1/100</c> second
        /// (machine clock rate / 100).
        /// </param>
        /// <param name="addrShift">
        /// Address bit shift to get register index (<c>0</c> for Sun-3).
        /// </param>
        public Intersil7170(uint startAddress, uint size, int clocksPerHsec, int addrShift = 0)
        {
            Name = "ICM7170";
            _startAddress = startAddress;
            _size = size;
            _hsecPeriod = clocksPerHsec;
            _addrShift = addrShift;
            Reset();
        }

        /// <summary>
        /// Reset the RTC, clearing register state and reseeding time-of-day from the host clock.
        /// </summary>
        public override void Reset()
        {
            Array.Clear(_regs, 0, REG_COUNT);
            _intMask = 0;
            _cmdReg = CMD_FMT24 | CMD_RUN | 0x03; // 24h, running, 4.194 MHz
            _tickCounter = 0;
            _intAsserted = false;
            PopulateTimeRegisters();
        }

        /// <summary>
        /// Populate time-of-day registers from the host system clock.
        /// Called on read when CMD.RUN is set, and periodically.
        /// </summary>
        void PopulateTimeRegisters()
        {
            DateTime now = DateTime.Now;
            _regs[REG_CSEC] = (byte)(now.Millisecond / 10);
            _regs[REG_HOUR] = (byte)now.Hour;
            _regs[REG_MIN] = (byte)now.Minute;
            _regs[REG_SEC] = (byte)now.Second;
            _regs[REG_MON] = (byte)now.Month;
            _regs[REG_DAY] = (byte)now.Day;
            _regs[REG_YEAR] = (byte)(now.Year - 1968);
            _regs[REG_DOW] = (byte)now.DayOfWeek; // 0=Sunday
        }

        /// <summary>
        /// Read a register. The bus <paramref name="address"/> is shifted by the
        /// configured address-shift to obtain the register index.
        /// </summary>
        /// <param name="address">
        /// Absolute bus address falling within the chip's mapped range.
        /// </param>
        /// <returns>
        /// The register value, or <c>0xFF</c> when the resolved index is out of range.
        /// </returns>
        public byte Read(uint address) => Read(address, peek: false);

        /// <summary>
        /// Debug-safe read used by the Cli chip browser. Returns the same value
        /// <see cref="Read(uint)"/> would, but suppresses the side effects: the
        /// Interrupt register is not cleared/acknowledged and the CentiSeconds
        /// counter is not incremented.
        /// </summary>
        /// <param name="address">Absolute bus address within the chip's range.</param>
        /// <returns>Register value, side-effect free.</returns>
        public byte PeekByte(uint address) => Read(address, peek: true);

        /// <summary>
        /// Core register read. When <paramref name="peek"/> is true the
        /// Interrupt-register clear (and IRQ de-assert) and the CentiSeconds
        /// auto-increment are suppressed so a debugger can inspect the chip.
        /// </summary>
        /// <param name="address">Absolute bus address within the chip's range.</param>
        /// <param name="peek">True for a side-effect-free debug read.</param>
        /// <returns>Register value, or 0xFF when out of range.</returns>
        private byte Read(uint address, bool peek)
        {
            int reg = (int)((address - _startAddress) >> _addrShift);
            if (reg < 0 || reg >= REG_COUNT)
                return 0xFF;

            switch (reg)
            {
                case REG_INT:
                    // Read returns accumulated status, then CLEARS the register (acknowledge).
                    // Must update _intAsserted to match, so EvaluateInterrupt edge-detection
                    // sees the next tick as a 0→1 transition (matching TME _tme_isil7170_callout).
                    byte status = _regs[REG_INT];
                    if (!peek)
                    {
                        _regs[REG_INT] = 0;
                        if (_intAsserted)
                        {
                            _intAsserted = false;
                            OnInterrupt?.Invoke(false);
                        }
                    }
                    return status;

                case REG_CMD:
                    // Command register is write-only — reads return 0xFF
                    return 0xFF;

                default:
                    // Reading CSEC (reg 0) increments it — simulates the fast crystal
                    // oscillator. The POST oscillator test reads all registers twice
                    // and checksums them. If the checksum is the same, oscillator is
                    // "not running". Incrementing CSEC ensures different checksums.
                    // Other registers are advanced by Tick() and set at Reset().
                    // A peek must NOT advance the counter.
                    if (!peek && reg == REG_CSEC)
                    {
                        _regs[REG_CSEC]++;
                        if (_regs[REG_CSEC] >= 100)
                            _regs[REG_CSEC] = 0;
                    }
                    return _regs[reg];
            }
        }

        /// <summary>
        /// Write a register at the given bus <paramref name="address"/>.
        /// </summary>
        /// <param name="address">
        /// Absolute bus address falling within the chip's mapped range.
        /// </param>
        /// <param name="value">
        /// The byte to store.
        /// </param>
        public void Write(uint address, byte value)
        {
            int reg = (int)((address - _startAddress) >> _addrShift);
            if (reg < 0 || reg >= REG_COUNT)
                return;

            switch (reg)
            {
                case REG_INT:
                    // Write sets the interrupt MASK (bit 7 is ignored)
                    _intMask = (byte)(value & 0x7F);
                    EvaluateInterrupt();
                    break;

                case REG_CMD:
                    _cmdReg = value;
                    // Time registers are advanced by Tick() — don't overwrite on CMD writes.
                    // Initial time is set at Reset() via PopulateTimeRegisters().
                    EvaluateInterrupt();
                    break;

                default:
                    // Time-of-day or alarm compare registers — store directly
                    if (reg < REG_COUNT)
                        _regs[reg] = value;
                    break;
            }
        }

        /// <summary>
        /// Clock tick. Call this from the machine's Clock() method.
        /// Generates periodic interrupts based on the configured rate and mask.
        /// </summary>
        public override void Tick()
        {
            _tickCounter++;

            if (_tickCounter >= _hsecPeriod)
            {
                _tickCounter = 0;

                // Advance the centisecond counter (CSEC) — the oscillator always runs.
                // The PROM's oscillator test reads CSEC twice and checks for change.
                // Using DateTime.Now has poor resolution on Windows (~15ms), so we
                // advance CSEC based on tick count to ensure the PROM sees it changing.
                if ((_cmdReg & CMD_RUN) != 0)
                {
                    _regs[REG_CSEC]++;
                    if (_regs[REG_CSEC] >= 100)
                    {
                        _regs[REG_CSEC] = 0;
                        _regs[REG_SEC]++;
                        if (_regs[REG_SEC] >= 60)
                        {
                            _regs[REG_SEC] = 0;
                            _regs[REG_MIN]++;
                            if (_regs[REG_MIN] >= 60)
                            {
                                _regs[REG_MIN] = 0;
                                _regs[REG_HOUR]++;
                            }
                        }
                    }
                }

                // 1/100 second tick (HSEC) interrupt
                if ((_intMask & INT_HSEC) != 0)
                {
                    _regs[REG_INT] |= (INT_HSEC | INT_PENDING);
                    EvaluateInterrupt();
                }
            }
        }

        /// <summary>
        /// Advance SEC register by 1 (for Mostek 48T02 compatibility).
        /// Called on each SEC read from the Sun-3x Mostek bus mapping to simulate
        /// the crystal oscillator advancing faster than our Tick() rate.
        /// </summary>
        public void AdvanceSecond()
        {
            _regs[REG_SEC]++;
            if (_regs[REG_SEC] >= 60)
                _regs[REG_SEC] = 0;
        }

        /// <summary>
        /// Evaluate and fire/clear the interrupt output.
        /// Only fires the callback when the asserted state CHANGES (edge-detected),
        /// matching TME's _tme_isil7170_callout behavior.
        /// </summary>
        void EvaluateInterrupt()
        {
            bool asserted = (_cmdReg & CMD_INTENA) != 0
                         && (_regs[REG_INT] & _intMask) != 0;
            if (asserted != _intAsserted)
            {
                _intAsserted = asserted;
                OnInterrupt?.Invoke(asserted);
            }
        }

        /// <summary>
        /// True when the chip currently has an interrupt pending
        /// (the <c>PENDING</c> bit of the INT register is set).
        /// </summary>
        public bool InterruptPending => (_regs[REG_INT] & INT_PENDING) != 0;

        // ── IMemoryDevice ─────────────────────────────────────────────────────

        /// <inheritdoc/>
        public uint StartAddress => _startAddress;

        /// <inheritdoc/>
        public uint EndAddress => _startAddress + _size - 1;

        /// <inheritdoc/>
        public uint Size => _size;

        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        /// <summary>
        /// True when <paramref name="address"/> falls within the chip's mapped
        /// register window (<see cref="StartAddress"/>..<see cref="EndAddress"/> inclusive).
        /// </summary>
        public bool IsMappedAddress(uint address)
        {
            return address >= _startAddress && address <= _startAddress + _size - 1;
        }

        /// <summary>
        /// Bus-facing read; forwards to the existing <see cref="Read(uint)"/>
        /// register surface (which itself decodes the address-shift).
        /// </summary>
        public byte ReadByte(uint address) => Read(address);

        /// <summary>
        /// Bus-facing write; forwards to the existing <see cref="Write(uint, byte)"/>
        /// register surface.
        /// </summary>
        public void WriteByte(uint address, byte value) => Write(address, value);
    }
}
