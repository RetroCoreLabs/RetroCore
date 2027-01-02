//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Persistence;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.Mostek
{
    /// <summary>
    /// Mostek MK48T02 Timekeeper — 2 KB battery-backed NVRAM with an embedded
    /// BCD time-of-day clock at the top of the address range.
    /// </summary>
    /// <remarks>
    /// Used on Sun-4c (SS1, SS2) at physical address <c>0xF2000000</c>.
    ///
    /// Reference: M48T02/M48T12 data sheet (STMicroelectronics, Doc ID 2410), table 5: the clock registers.
    ///            SunOS 4.1.x sys/sun4c/clock.h, clock.c: how the Sun uses them.
    ///
    /// Memory layout (2048 bytes total):
    ///   0x000 - 0x7F7: General-purpose NVRAM (2040 bytes)
    ///                   PROM stores: boot device, IDPROM copy, Ethernet MAC,
    ///                   EEPROM settings, console config, etc.
    ///   0x7F8 - 0x7FF: TOD clock registers (8 bytes, BCD-encoded)
    ///
    /// Clock register layout at offset 0x7F8:
    ///   0x7F8: Control register
    ///          Bit 7: WRITE — must set before writing time regs
    ///          Bit 6: READ  — must set before reading time regs (freezes clock)
    ///          Bit 5: SIGN  — sign of the calibration: 1 = faster, 0 = slower (not emulated)
    ///          Bits 4:0: Calibration (not emulated)
    ///   0x7F9: Seconds (BCD 0x00-0x59)
    ///          Bit 7: Oscillator stop (0=running, 1=stopped)
    ///   0x7FA: Minutes (BCD 0x00-0x59)
    ///   0x7FB: Hours   (BCD 0x00-0x23)
    ///   0x7FC: Day of week (0x01-0x07, 1=Sunday)
    ///   0x7FD: Date    (BCD 0x01-0x31)
    ///   0x7FE: Month   (BCD 0x01-0x12)
    ///   0x7FF: Year    (BCD 0x00-0x99, offset from 1968, YRBASE=68)
    ///
    /// BCD encoding: tens digit in upper nibble, ones in lower.
    ///   Example: 25 = 0x25 (not 0x19)
    ///
    /// Year calculation: MK48T02 year 0x00 = 1968. SunOS YRBASE=68, YRREF=70 (Unix epoch).
    ///   host_year → BCD: ((host_year - 1968) % 100) encoded as BCD
    ///   Example: 2026 → (2026-1968)=58 → BCD 0x58
    ///
    /// The MK48T08 (8KB variant, used on sun4m) has the same clock register layout
    /// at offset 0x1FF8-0x1FFF, with 8184 bytes of NVRAM. This class can be extended
    /// for MK48T08 by increasing the NVRAM size and clock register offset.
    ///
    /// How the clock keeps time (ST M48T02/M48T12 datasheet, July 2000):
    ///  - "The eight clock bytes are not the actual clock counters themselves; they are memory
    ///    locations" which a control circuit "updates with current information once per
    ///    second" (p.3). The chip keeps its own counter chain and is clocked once per emulated
    ///    second by the scheduler; each call moves the counters on and, unless READ or WRITE
    ///    halts the updates, copies them to the clock bytes.
    ///  - Setting READ or WRITE halts the updates; the bytes then hold the count "current at
    ///    the moment the halt command was issued" (p.9). Updating resumes at the next second.
    ///  - "Resetting the WRITE bit to a '0' then transfers the values of all time registers
    ///    (7F9h-7FFh) to the actual TIMEKEEPER counters" (p.9).
    ///  - The STOP bit, the MSB of the seconds register, stops the oscillator while it is 1
    ///    (p.10); it reaches the counter chain with the rest of the seconds byte.
    ///  - The KS (kick start) bit, the MSB of the hours register, is not part of the hour
    ///    (1987 Thomson Memory Data Book, MK48T02/12/03/13, Figure 5 and "Stopping and Starting
    ///    the Oscillator", pp. 1-10 and 1-11): after clearing STOP the guest sets KS, waits two
    ///    seconds, clears it and sets the time. KS is kept beside the hour count, as FT is
    ///    beside the day, and read back in the hours byte; the book does not say whether it
    ///    reads back. The oscillator is not modelled as needing the kick to start: the book
    ///    says it does, the ST M48T02 datasheet says clearing STOP starts it (p.10).
    ///  - "Corrections for 28, 29 (leap year), 30, and 31 day months are made automatically"
    ///    (p.2). The datasheet does not say which years are leap years; this model takes a
    ///    two-digit year counter divisible by 4 (an assumption, not from the datasheet).
    ///  - Not modelled: calibration (the five low bits of the control register add or remove
    ///    oscillator counts, p.10; the emulated oscillator is exact and the bits are only
    ///    stored), and the FT frequency-test output on the seconds LSB (the bit is stored).
    ///
    /// At power-on the counters hold the host's local time, as a battery-backed clock that has
    /// kept time while the machine was off would; from then on only emulated time moves them,
    /// so the guest sees its clock run at the same rate as its CPU. A chip the scheduler never
    /// calls does not count, like any other chip that is not clocked.
    /// </remarks>
    // Chip browser metadata: only the 8 clock registers (control + sec/min/
    // hour/dow/date/month/year) are register-like; the rest is bulk NVRAM, so
    // the [ChipRegisterMap] window starts at BaseOffset = nvramSize - 8.
    // BaseOffset is 0x7F8 here (2KB MK48T02); the MK48T08 subclass overrides
    // with its own 0x1FF8 attribute.
    [Chip(0,
        Name = "MK48T02",
        Description = "Timekeeper — 2KB battery-backed NVRAM + BCD time-of-day clock",
        Manufacturer = "Mostek",
        PartNumber = "MK48T02",
        Year = 1987)]
    [ChipRegisterMap(typeof(Mostek48TxxClockRegister), BaseOffset = 0x7F8)]
    public class Mostek48T02 : ChipBase, IMemoryDevice, IBatteryBackedMemory
    {
        // ── Layout ──
        const int NVRAM_SIZE = 2048;        // MK48T02 = 2KB total
        const int CLOCK_BASE = 0x7F8;       // Clock registers start here
        const int CLOCK_REG_COUNT = 8;

        // ── Clock register offsets (relative to CLOCK_BASE) ──
        const int CLK_CTRL = 0;   // 0x7F8: Control
        const int CLK_SEC = 1;    // 0x7F9: Seconds (BCD) + oscillator stop bit
        const int CLK_MIN = 2;    // 0x7FA: Minutes (BCD)
        const int CLK_HOUR = 3;   // 0x7FB: Hours (BCD)
        const int CLK_DOW = 4;    // 0x7FC: Day of week (1-7)
        const int CLK_DATE = 5;   // 0x7FD: Date (BCD)
        const int CLK_MON = 6;    // 0x7FE: Month (BCD)
        const int CLK_YEAR = 7;   // 0x7FF: Year (BCD, offset from 1968)

        // ── Control register bits ──
        const byte CTRL_WRITE = 0x80;
        const byte CTRL_READ = 0x40;

        // ── Seconds register bits ──
        const byte SEC_OSC_STOP = 0x80;  // Bit 7: oscillator stop

        // ── Hours register bits ──
        const byte HOUR_KICK_START = 0x80;  // Bit 7: KS (Thomson 1987 data book, Figure 5)

        // ── Day register bits ──
        const byte DAY_FREQUENCY_TEST = 0x40;  // Bit 6: FT (Table 11)

        /// <summary>
        /// The rate the scheduler calls the chip at: once a second, the rate its counter chain
        /// moves at (datasheet p.3).
        /// </summary>
        public const double UpdateRateHz = 1.0;

        // ── State ──
        readonly byte[] _nvram;
        readonly int _nvramSize;
        readonly int _clockBase;
        readonly uint _startAddress;
        ushort _memoryType;

        // The counter chain, as BCD like the clock bytes: index CLK_SEC (without the STOP bit)
        // to CLK_YEAR (CLK_HOUR holds the hour without the KS bit, CLK_DOW the day count 1..7
        // without the FT bit).
        readonly byte[] _counters = new byte[CLOCK_REG_COUNT];
        // The STOP, KS and FT bits as they last reached the counter chain.
        bool _oscillatorStopped;
        byte _kickStart;
        byte _frequencyTest;

        // Battery-backed memory persistence (IBatteryBackedMemory): the file name stem, and
        // whether a guest store changed a RAM byte since the image was last saved.
        string _nvramId;
        bool _nvramDirty;

        /// <summary>
        /// Create a Mostek 48T02 (2KB) or 48T08 (8KB) timekeeper.
        /// </summary>
        /// <param name="nvramSize">
        /// Total NVRAM size in bytes — <c>2048</c> for MK48T02, <c>8192</c> for MK48T08.
        /// </param>
        /// <param name="startAddress">
        /// Physical base address used by <see cref="IMemoryDevice"/> bus attach
        /// (e.g., <c>0xF2000000</c> on Sun-4c). Defaults to <c>0</c> for tests
        /// or when only the offset-based <see cref="Read(uint)"/> /
        /// <see cref="Write(uint, byte)"/> surface is used.
        /// </param>
        public Mostek48T02(int nvramSize = NVRAM_SIZE, uint startAddress = 0)
        {
            Name = nvramSize == NVRAM_SIZE ? "MK48T02" : "MK48T08";
            _nvramSize = nvramSize;
            _clockBase = nvramSize - CLOCK_REG_COUNT; // Clock regs at end of NVRAM
            _nvram = new byte[nvramSize];
            _startAddress = startAddress;
            _nvramId = nvramSize == NVRAM_SIZE ? "mk48t02" : "mk48t08";
            SetCountersFromHostClock();
            CopyCountersToRegisters();
        }

        /// <summary>
        /// A system reset changes nothing: the NVRAM and the clock run from the battery.
        /// </summary>
        public override void Reset()
        {
        }

        /// <summary>
        /// One call a second (<see cref="UpdateRateHz"/>): the counter chain moves on by the
        /// seconds the call stands for, and the clock bytes are updated unless READ or WRITE
        /// halts the updates.
        /// </summary>
        /// <param name="tick">
        /// The scheduler tick; <see cref="SchedulerTick.Clocks"/> is the number of seconds.
        /// </param>
        public override void Clock(in SchedulerTick tick)
        {
            for (long i = 0; i < tick.Clocks; i++)
            {
                if (!_oscillatorStopped)
                {
                    AdvanceOneSecond();
                }
            }
            if ((_nvram[_clockBase + CLK_CTRL] & (CTRL_READ | CTRL_WRITE)) == 0)
            {
                CopyCountersToRegisters();
            }
        }

        /// <summary>
        /// Read a byte from NVRAM or clock register.
        /// </summary>
        /// <param name="offset">Offset within the device (0 to nvramSize-1).</param>
        public byte Read(uint offset) => ReadImpl(offset, peek: false);

        /// <summary>
        /// One read path for <see cref="Read(uint)"/> and <see cref="PeekByte"/>. Reading
        /// changes nothing: the clock bytes are memory cells the counter chain updates once a
        /// second (<see cref="Clock"/>), so a peek and a read return the same byte.
        /// </summary>
        /// <param name="offset">
        /// Offset within the device (0 to nvramSize-1).
        /// </param>
        /// <param name="peek">
        /// <c>true</c> for a debugger read that must change nothing.
        /// </param>
        /// <returns>
        /// The byte at that offset; 0xFF outside the device.
        /// </returns>
        private byte ReadImpl(uint offset, bool peek)
        {
            if (offset >= (uint)_nvramSize)
                return 0xFF;

            // The clock bytes too: they hold what the last update or the guest put there. WRITE
            // halts the updates like READ: "Setting the WRITE Bit to a '1,' like the READ Bit,
            // halts updates to the TIMEKEEPER registers" (p.9). The SS2 OpenBoot 2.9 TOD bit test
            // stores 0 to each time register with WRITE set and reads it back.
            return _nvram[offset];
        }

        /// <summary>
        /// Write a byte to NVRAM or to a clock register.
        /// </summary>
        /// <param name="offset">
        /// Offset within the device (<c>0</c> to <c>nvramSize - 1</c>).
        /// </param>
        /// <param name="value">
        /// The byte to store. Writes to clock registers are gated by the
        /// <c>WRITE</c> bit of the control register; writes outside the
        /// device range are silently ignored.
        /// </param>
        public void Write(uint offset, byte value)
        {
            if (offset >= (uint)_nvramSize)
                return;

            // Clock registers: require WRITE bit set in control register
            if (offset >= (uint)_clockBase)
            {
                int clkReg = (int)(offset - (uint)_clockBase);

                if (clkReg == CLK_CTRL)
                {
                    byte before = _nvram[offset];
                    _nvram[offset] = value;
                    // WRITE going from 1 to 0 "transfers the values of all time registers
                    // (7F9h-7FFh) to the actual TIMEKEEPER counters" (p.9).
                    if ((before & CTRL_WRITE) != 0 && (value & CTRL_WRITE) == 0)
                        CopyRegistersToCounters();

                    // READ and WRITE each halt the updates of the time registers (ST M48T02
                    // datasheet, "Reading the Clock" and "Setting the Clock"). Until the halt the
                    // chip updates them once a second, so when a halt starts they hold the time
                    // "that were current at the moment the halt command was issued"; they are
                    // loaded from the clock as the halt starts, and not again while it lasts. The
                    // SS2 OpenBoot 2.9 TOD test (PROM 0xFFE8C69C) sets READ, reads the seconds,
                    // clears READ, and does it again until the seconds change; it never reads with
                    // READ clear, so without this it saw the same seconds every time and reported
                    // the oscillator stopped.
                    const byte halt = CTRL_READ | CTRL_WRITE;
                    if ((before & halt) == 0 && (value & halt) != 0)
                        CopyCountersToRegisters();
                    return;
                }

                // Only allow writes when WRITE bit is set
                if ((_nvram[_clockBase + CLK_CTRL] & CTRL_WRITE) != 0)
                    _nvram[offset] = value;

                return;
            }

            // Regular NVRAM — always writable
            if (_nvram[offset] != value)
            {
                _nvram[offset] = value;
                _nvramDirty = true;
            }
        }

        /// <summary>
        /// Power-on: the counters hold the host's local time, as a battery-backed clock that kept
        /// time while the machine was off; the oscillator runs.
        /// </summary>
        private void SetCountersFromHostClock()
        {
            DateTime now = DateTime.Now;

            _counters[CLK_SEC] = ToBcd((byte)now.Second);
            _counters[CLK_MIN] = ToBcd((byte)now.Minute);
            _counters[CLK_HOUR] = ToBcd((byte)now.Hour);
            _counters[CLK_DOW] = (byte)(((int)now.DayOfWeek) + 1); // 1=Sunday
            _counters[CLK_DATE] = ToBcd((byte)now.Day);
            _counters[CLK_MON] = ToBcd((byte)now.Month);

            // Year offset from 1968, BCD-encoded (wraps at 100)
            int yearOffset = (now.Year - 1968) % 100;
            _counters[CLK_YEAR] = ToBcd((byte)yearOffset);
            _oscillatorStopped = false;
            _kickStart = 0;
            _frequencyTest = 0;
        }

        /// <summary>
        /// The update the control circuit makes once a second: the counters to the clock bytes,
        /// with the STOP, KS and FT bits as they reached the counter chain.
        /// </summary>
        private void CopyCountersToRegisters()
        {
            _nvram[_clockBase + CLK_SEC] = (byte)(_counters[CLK_SEC] | (_oscillatorStopped ? SEC_OSC_STOP : 0));
            _nvram[_clockBase + CLK_MIN] = _counters[CLK_MIN];
            _nvram[_clockBase + CLK_HOUR] = (byte)(_counters[CLK_HOUR] | _kickStart);
            _nvram[_clockBase + CLK_DOW] = (byte)(_counters[CLK_DOW] | _frequencyTest);
            _nvram[_clockBase + CLK_DATE] = _counters[CLK_DATE];
            _nvram[_clockBase + CLK_MON] = _counters[CLK_MON];
            _nvram[_clockBase + CLK_YEAR] = _counters[CLK_YEAR];
        }

        /// <summary>
        /// WRITE cleared: the clock bytes go to the counters (p.9), the STOP bit with the seconds
        /// the KS bit with the hours and the FT bit with the day.
        /// </summary>
        private void CopyRegistersToCounters()
        {
            byte seconds = _nvram[_clockBase + CLK_SEC];
            byte hours = _nvram[_clockBase + CLK_HOUR];
            byte day = _nvram[_clockBase + CLK_DOW];
            _counters[CLK_SEC] = (byte)(seconds & ~SEC_OSC_STOP);
            _oscillatorStopped = (seconds & SEC_OSC_STOP) != 0;
            _counters[CLK_MIN] = _nvram[_clockBase + CLK_MIN];
            _counters[CLK_HOUR] = (byte)(hours & ~HOUR_KICK_START);
            _kickStart = (byte)(hours & HOUR_KICK_START);
            _counters[CLK_DOW] = (byte)(day & ~DAY_FREQUENCY_TEST);
            _frequencyTest = (byte)(day & DAY_FREQUENCY_TEST);
            _counters[CLK_DATE] = _nvram[_clockBase + CLK_DATE];
            _counters[CLK_MON] = _nvram[_clockBase + CLK_MON];
            _counters[CLK_YEAR] = _nvram[_clockBase + CLK_YEAR];
        }

        /// <summary>
        /// One second of the counter chain: seconds to 59, minutes to 59, hours to 23, then the
        /// day (1 to 7) and the date to the length of the month, the month to 12 and the year to
        /// 99, each in BCD.
        /// </summary>
        /// <remarks>
        /// A counter holding a value the guest wrote outside its range counts on in BCD until it
        /// passes the last value of the range; the datasheet does not say what the chip does with
        /// such a value.
        /// </remarks>
        private void AdvanceOneSecond()
        {
            if (Roll(CLK_SEC, 0x59, 0x00) && Roll(CLK_MIN, 0x59, 0x00) && Roll(CLK_HOUR, 0x23, 0x00))
            {
                _counters[CLK_DOW] = _counters[CLK_DOW] >= 7 ? (byte)1 : (byte)(_counters[CLK_DOW] + 1);
                if (Roll(CLK_DATE, LastDateOfMonth(), 0x01) && Roll(CLK_MON, 0x12, 0x01))
                {
                    Roll(CLK_YEAR, 0x99, 0x00);
                }
            }
        }

        /// <summary>
        /// Moves one BCD counter on by one, back to <paramref name="first"/> after <paramref name="last"/>.
        /// </summary>
        /// <returns>
        /// True when it went back to <paramref name="first"/>, so the next counter moves.
        /// </returns>
        private bool Roll(int counter, byte last, byte first)
        {
            byte value = _counters[counter];
            if (value == last)
            {
                _counters[counter] = first;
                return true;
            }
            int ones = (value & 0x0F) + 1;
            int tens = value >> 4;
            if (ones > 9)
            {
                ones = 0;
                tens++;
            }
            _counters[counter] = (byte)(((tens & 0x0F) << 4) | ones);
            return false;
        }

        /// <summary>
        /// The last date of the counted month, in BCD: 28 or 29 (two-digit year divisible by 4,
        /// see the class remarks), 30 or 31.
        /// </summary>
        private byte LastDateOfMonth()
        {
            byte month = _counters[CLK_MON];
            if (month == 0x02)
            {
                byte year = _counters[CLK_YEAR];
                int binaryYear = (year >> 4) * 10 + (year & 0x0F);
                return binaryYear % 4 == 0 ? (byte)0x29 : (byte)0x28;
            }
            if (month == 0x04 || month == 0x06 || month == 0x09 || month == 0x11)
            {
                return 0x30;
            }
            return 0x31;
        }

        /// <summary>
        /// Convert a binary value in the range 0-99 to BCD.
        /// </summary>
        private static byte ToBcd(byte val)
        {
            return (byte)(((val / 10) << 4) | (val % 10));
        }

        /// <summary>
        /// Get direct access to NVRAM contents for IDPROM/EEPROM initialization.
        /// The caller can write IDPROM data, boot device config, etc.
        /// </summary>
        public byte[] NvramData => _nvram;

        /// <summary>
        /// Total size of the NVRAM in bytes, including the clock registers
        /// at the top of the address range.
        /// </summary>
        public int NvramSize => _nvramSize;

        // ── IBatteryBackedMemory ──────────────────────────────────────────────

        /// <summary>
        /// Gets or sets the file name stem the machine keeps this chip's contents under. A machine
        /// with more than one model sharing a folder gives each model its own name (default
        /// <c>mk48t02</c> or <c>mk48t08</c>).
        /// </summary>
        public string NvramId
        {
            get => _nvramId;
            set => _nvramId = value;
        }

        /// <summary>
        /// Gets a value indicating whether a store changed a RAM byte (below the clock registers)
        /// since the image was last saved.
        /// </summary>
        public bool NvramDirty => _nvramDirty;

        /// <summary>
        /// Copies the whole chip, the clock registers included.
        /// </summary>
        /// <returns>
        /// <see cref="NvramSize"/> bytes.
        /// </returns>
        public byte[] GetNvramSnapshot()
        {
            byte[] copy = new byte[_nvramSize];
            Array.Copy(_nvram, copy, _nvramSize);
            return copy;
        }

        /// <summary>
        /// Restores the RAM bytes from a saved image, as the battery kept them while the power was
        /// off. The clock registers are not restored: the counters hold the host's time, as a
        /// clock that kept running on the battery would.
        /// </summary>
        /// <param name="data">
        /// A saved image of <see cref="NvramSize"/> bytes.
        /// </param>
        /// <exception cref="ArgumentException">
        /// The image is not the size of this chip.
        /// </exception>
        public void LoadNvramSnapshot(ReadOnlySpan<byte> data)
        {
            if (data.Length != _nvramSize)
            {
                throw new ArgumentException($"{Name}: a saved image of {data.Length} bytes; this chip holds {_nvramSize}.", nameof(data));
            }
            data.Slice(0, _clockBase).CopyTo(_nvram);
        }

        /// <summary>
        /// Marks the image saved.
        /// </summary>
        public void ClearNvramDirty()
        {
            _nvramDirty = false;
        }

        // ── IMemoryDevice ─────────────────────────────────────────────────────

        /// <inheritdoc/>
        public uint StartAddress => _startAddress;

        /// <inheritdoc/>
        public uint EndAddress => _startAddress + (uint)_nvramSize - 1;

        /// <inheritdoc/>
        public uint Size => (uint)_nvramSize;

        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        /// <summary>
        /// True when <paramref name="address"/> falls within the chip's mapped
        /// NVRAM/clock window (<see cref="StartAddress"/>..<see cref="EndAddress"/>).
        /// </summary>
        public bool IsMappedAddress(uint address)
        {
            return address >= _startAddress && address < _startAddress + (uint)_nvramSize;
        }

        /// <summary>
        /// Bus-facing read; converts <paramref name="address"/> to an internal
        /// offset and forwards to <see cref="Read(uint)"/>.
        /// </summary>
        public byte ReadByte(uint address) => Read(address - _startAddress);

        /// <summary>
        /// Bus-facing write; converts <paramref name="address"/> to an internal
        /// offset and forwards to <see cref="Write(uint, byte)"/>.
        /// </summary>
        public void WriteByte(uint address, byte value) => Write(address - _startAddress, value);

        /// <summary>
        /// Debugger read of the byte at <paramref name="address"/>. A read of this chip changes
        /// nothing, so it returns what <see cref="ReadByte"/> returns.
        /// </summary>
        /// <param name="address">Bus address inside the chip's window.</param>
        public override byte PeekByte(uint address)
        {
            return ReadImpl(address - _startAddress, peek: true);
        }
    }
}
