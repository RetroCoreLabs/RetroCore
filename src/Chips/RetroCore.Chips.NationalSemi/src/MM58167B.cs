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
using RetroCore.Common;

namespace RetroCore.Chips.NationalSemi
{
    // Ref https://www.futurlec.com/Others/MM58167AN.shtml

    /*

                _________    _________
               |         \__/         |
       --> CS -|1                   24|- VDD
       --> RD -|2                   23|- POWER DOWN <--
       --> WR -|3                   22|- D7   <-->
       --> RDY-|4                   21|- D6   <-->
       --> A0 -|5    MM58167B       20|- D5   <-->
       --> A1 -|6                   19|- D4   <-->
       --> A2 -|7      RTC          18|- D3   <-->
       --> A3 -|8                   17|- D2   <-->
       --> A4 -|9                   16|- D1   <-->
   --> OSC IN -|10                  15|- D0   <-->
  <-- OSC OUT -|11                  14|- STANDBY INTERRUPT
        -- GND-|12                  13|- INTERRUPT OUTPUT -->
               |______________________|



        The device includes an addressable real time counter, 56 bits of RAM, and two interrupt outputs.
        A POWER DOWN input allows the chip to be disabled from the rest of the system for standby low power operation.
        The time base is a 32.768 kHz crystal oscillator.

        Features
            * Microprocessor compatible (8-bit data bus)
            * Milliseconds through month counters
            * 56 bits of RAM with comparator to compare the real time counter to the RAM data
            * 2 INTERRUPT OUTPUTS with 8 possible interrupt signals
            * POWER DOWN input that disables all inputs and outputs except for one of the interrupts
            * Status bit to indicate rollover during a read
            * 32.768 kHz crystal oscillator
            * Four-year calendar (no leap year)
            * 24-hour clock

        Real Time Counter
        =================

        The real time counter is divided into 4-bit digits with 2 digits
        being accessed during any read or write cycle. Each digit
        represents a BCD number and is defined in Table I. Any
        unused bits are held at a logical zero during a read and
        ignored during a write. An unused bit is any bit not necessary
        to provide a full BCD number. For example tens of
        hours cannot legally exceed the number 2, thus only 2 bits
        are necessary to define the tens of hours. The other 2 bits in
        the tens of hours digit are unused. The unused bits are designated
        in Table I as dashes.
        The addressable portion of the counter is from milliseconds
        to months. The counter itself is a ripple counter. The ripple
        delay is less than 60 ms above 4.5V and 300 ms at

        RAM
        ===
        56 bits of RAM are contained on-chip. These can be used
        for any necessary power down storage or as an alarm latch
        for comparison to the real time counter. The data in the
        RAM can be compared to the real time counter on a digit
        basis. The only digits that are not compared are the unit ten
        thousandths of seconds and tens of days of the week
        (these are unused in the real time counter). If the two most
        significant bits of any RAM digit are ones, then this RAM
        location will always compare. The rule of thumb for an
        ``alarm'' interrupt is: All nibbles of higher order than specified
        are set to C hex (always compare). All nibbles lower
        than specified are set to ``zero''. As an example, if an alarm
        is to occur everyday at 10:15 a.m., configure the bits in RAM
        as shown in Table II.
        The RAM is formatted the same as the real time counter, 4
        bits per digit, 14 digits, however there are no unused bits.

        The unused bits in the real time counter will compare only to
        zeros in the RAM.

        Interrupts and Comparator (not implemented..yet)
        =========================

        There are two interrupt outputs. The first is the INTERRUPT
        OUTPUT (a true high signal). This output can be programmed
        to provide 8 different output signals. They are:
        10 Hz, once per second, once per minute, once per hour,
        once a day, once a week, once a month, and when a RAM/
        real time counter comparison occurs. To enable the output
        a one is written into the interrupt control register at the bit
        location corresponding to the desired output frequency (Figure
        1 ). Once one or more bits have been set in the interrupt
        control register, the corresponding counter's rollover to its
        reset state will clock the interrupt output to go high. To reset the interrupt and to
        identify which frequency caused the interrupt, the interrupt
        status register is read. Reading this register places the contents
        of the status register on the data bus. The interrupting
        frequency will be identified by a one in the respective bit
        position. Removing the read will reset the interrupt.
        The second interrupt is the STANDBY INTERRUPT (open
        drain output, active low). This interrupt occurs when enabled
        and when a RAM/real time counter comparison occurs. The
        STANDBY INTERRUPT is enabled by writing a one on the
        D0 line at address 16H or disabled by writing a zero on the
        D0 line. This interrupt is not triggered by the edge of the
        compare signal, but rather by the level. Thus if the compare
        is enabled when the STANDBY INTERRUPT is enabled, the
        interrupt will turn on immediately.

     */

    /// <summary>
    /// National Semiconductor MM58167B microprocessor real-time clock.
    /// </summary>
    /// <remarks>
    /// 8-bit microprocessor-compatible RTC with milliseconds-through-month
    /// BCD counters, 56 bits of on-chip alarm RAM, and two interrupt outputs.
    /// Used on the Sun-2 mainboard at OBIO offset <c>0x7F2800</c>.
    ///
    /// The device occupies a 64-byte window: 32 registers on 16-bit lanes, register R at
    /// byte offset 2R. One chip clock is one cycle of the 32.768 kHz crystal
    /// (<see cref="CrystalHz"/>). The eight BCD counters start at a given time
    /// (<see cref="MM58167BClockSource"/>), or at the time the guest writes into them, and move
    /// only with these clocks. The alarm RAM, interrupt
    /// status / control, GO command, standby-interrupt and test-mode registers
    /// are stored verbatim but not yet acted upon.
    ///
    /// Reference: National Semiconductor MM58167B / MM58167AN datasheet.
    /// See the verbatim datasheet excerpt block at the top of this file.
    /// </remarks>
    // Chip browser metadata (retrocore-chip-cli-decoration): Read() decodes the
    // register as (address >> 1) & 0x1F, i.e. register R lives at byte offset
    // 2*R (16-bit lanes, low byte only) — expressed as Stride = 2. Reachable for
    // the read-mapped registers 0x00..0x16; TestMode (0x1F) is write-only so its
    // strided offset (which would alias another register) is never read.
    // The debug-only PeekByte returns the same values as the real Read without its log line. Host machine: Sun-2 (Sun2Machine, OBIO
    // 0x7F2800). Known quirk (no IRQ-clear on Interrupt-Status read) is
    // documented below.
    [Chip(CrystalHz,
        Name = "MM58167B",
        Description = "Microprocessor real-time clock — milliseconds-through-month BCD counters, 56-bit alarm RAM, dual interrupt outputs",
        Manufacturer = "National Semiconductor",
        PartNumber = "MM58167B",
        Year = 1982)]
    [ChipRegisterMap(typeof(Mm58167Register), Stride = 2)]
    public class MM58167B : ChipBase, IMemoryDevice, IWakeableDevice, IBatteryBackedMemory
    {
        /// <summary>
        /// The chip's crystal, and the rate a machine clocks it at: "The time base is a 32.768 kHz
        /// crystal oscillator" (data sheet, see the top of this file).
        /// </summary>
        public const int CrystalHz = 32_768;

        // ── Layout ────────────────────────────────────────────────────────
        // 32 registers on 16-bit lanes (register R at byte offset 2R, Stride = 2), so the chip
        // spans 64 bytes. This was 32, which left every register from index 0x10 up (interrupt
        // status and control, counter reset, status bit, GO) outside the window.
        const uint Window = 0x40;
        const uint AddressMask = 0x1F;     // 5 bits

        // ── State ─────────────────────────────────────────────────────────
        readonly byte[] _rtcCounter;       // BCD-encoded counter snapshot (8 entries)
        readonly byte[] _regs;             // Raw register file (32 entries)
        readonly uint _startAddress;
        readonly uint _length;
        ushort _memoryType;

        // The 56 bits of RAM (registers 8 to 15): the file they are kept in, and whether the
        // guest has written them since they were last saved.
        readonly string _nvramId;
        bool _ramDirty;

        /// <summary>
        /// Create an MM58167B real-time clock.
        /// </summary>
        /// <param name="startAddress">
        /// Physical base address used by <see cref="IMemoryDevice"/> bus
        /// attach (e.g., <c>0x7F2800</c> on Sun-2). Defaults to <c>0</c> when
        /// only the offset-based <see cref="Read(uint)"/> /
        /// <see cref="Write(uint, byte)"/> surface is used.
        /// </param>
        /// <param name="length">
        /// Mapped window length in bytes. Defaults to <c>0x40</c> (64 bytes —
        /// 32 registers at a stride of 2). Larger values are accepted to
        /// preserve the legacy mirroring behaviour the chip has on the Sun-2
        /// OBIO; the lower 5 bits always select the register.
        /// </param>
        /// <param name="name">
        /// Human-readable instance label exposed via <see cref="ChipBase.Name"/>.
        /// </param>
        /// <param name="clock">
        /// The time the counters start at and the chip's clock rate; null means the host's time at
        /// this moment and <see cref="CrystalHz"/>. See <see cref="SetClockSource"/>.
        /// </param>
        /// <param name="nvramId">
        /// The name of the file a machine keeps the chip's RAM in (without <c>.bin</c>).
        /// </param>
        public MM58167B(uint startAddress = 0, uint length = Window, string name = "RTC MM58167B",
            MM58167BClockSource? clock = null, string nvramId = "mm58167b")
        {
            _nvramId = nvramId;
            Name = name;
            _startAddress = startAddress;
            _length = length;
            _rtcCounter = new byte[8];
            _regs = new byte[0x20];

            Array.Fill<byte>(_rtcCounter, 0);
            Array.Fill<byte>(_regs, 0);

            _clockSource = clock ?? MM58167BClockSource.Machine(DateTime.Now, CrystalHz);
            SetRTCClock(_clockSource.Start);
        }

        /// <summary>
        /// The time the counters started at and the chip's clock rate.
        /// </summary>
        public MM58167BClockSource ClockSource => _clockSource;

        /// <summary>
        /// Gives the chip a new start time and clock rate, and loads the counters with that time.
        /// </summary>
        /// <param name="clock">
        /// The start time and the rate.
        /// </param>
        /// <remarks>
        /// The chip counts from the start time at this call: the clocks counted before it do not
        /// count.
        /// </remarks>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="clock"/> is null.
        /// </exception>
        public void SetClockSource(MM58167BClockSource clock)
        {
            ArgumentNullException.ThrowIfNull(clock);
            _clockSource = clock;
            SetRTCClock(clock.Start);
        }

        /// <summary>
        /// The time the counters should show now.
        /// </summary>
        /// <returns>
        /// The time the counters were last set to (the start, or what the guest wrote) plus the
        /// clocks counted since.
        /// </returns>
        private DateTime CurrentTime()
        {
            // Whole seconds and the remainder separately, so a long run cannot overflow the
            // multiplication into 100 ns ticks.
            long perSecond = _clockSource.ClocksPerSecond;
            long seconds = _machineClocks / perSecond;
            long rest = _machineClocks % perSecond;
            long ticks = seconds * TimeSpan.TicksPerSecond + rest * TimeSpan.TicksPerSecond / perSecond;
            return _setTime.AddTicks(ticks);
        }

        /// <summary>
        /// Sets the clock: the counters show this time and count on from it.
        /// </summary>
        /// <param name="dateTime">
        /// The time. The counters have no year; it is kept for the length of February.
        /// </param>
        public void SetRTCClock(DateTime dateTime)
        {
            _wake?.Invoke();
            _setTime = dateTime;
            _countersHoldATime = true;
            _machineClocks = 0;
            _counterReadAt = NoCounterRead;
            LoadCounters(dateTime);
        }

        // Whole milliseconds since the counters were set: a new one is a pulse of the 1 kHz clock.
        private long Milliseconds()
        {
            return (CurrentTime() - _setTime).Ticks / TimeSpan.TicksPerMillisecond;
        }

        /// <summary>
        /// Puts a time in the counter registers.
        /// </summary>
        /// <param name="dateTime">
        /// The time.
        /// </param>
        private void LoadCounters(DateTime dateTime) => ToCounters(dateTime, _rtcCounter);

        // The time as the eight counter registers hold it.
        private void ToCounters(DateTime dateTime, Span<byte> counters)
        {
            // Return the current date and time as BCD encoded values
            counters[0] = (byte)((dateTime.Millisecond % 10) << 4); // Extract the last digit (0-9), then shift it to the upper nibble (D4-D7)

            // Tenths and Hundredths of a second: Upper nibble for tenths, lower nibble for hundredths (BCD)
            counters[1] = (byte)((dateTime.Millisecond / 100 << 4) | ((dateTime.Millisecond % 100) / 10)); // BCD for tenths and hundredths


            // Seconds, minutes, hours: Use directly
            counters[2] = ToBcd((byte)dateTime.Second);    // Seconds (0-59)
            counters[3] = ToBcd((byte)dateTime.Minute);    // Minutes (0-59)
            counters[4] = ToBcd((byte)dateTime.Hour);      // Hours (0-23)

            // Day of the week: Convert to 1-based (1=Sunday, 7=Saturday)
            counters[5] = ToBcd((byte)(((int)dateTime.DayOfWeek + 1) % 7)); // MM58167B assumes Sunday=1, C# assumes Sunday=0

            // Day of the month: Direct mapping
            counters[6] = ToBcd((byte)dateTime.Day);       // Day of the month (1-31)

            // Month: Direct mapping
            counters[7] = ToBcd((byte)dateTime.Month);     // Month (1-12)

            /*
            // DEBUG!!
            rtcCounter[3] = 0x00; // min
            rtcCounter[4] = 0x12; // hours
            rtcCounter[5] = 0x01; // day of week
            rtcCounter[6] = 0x21; // day of mon
            rtcCounter[7] = 0x06; // mon
            */
        }

        /// <summary>
        /// The machine's reset line. The chip has no reset input and runs from its own battery,
        /// so the counters keep counting.
        /// </summary>
        /// <remarks>
        /// This used to clear the counters. Together with the missing tick (see
        /// <see cref="Tick"/>) that left the Sun-2 clock reading month 0, day 0 for good after
        /// the machine's first reset, and SunOS 2.0 and 4.0.3 both reported "no TOD clock".
        /// </remarks>
        public override void Reset()
        {
        }

        /// <summary>Clocks since <see cref="_setTime"/>.</summary>
        private long _machineClocks;

        // The millisecond of the first counter read since the status bit was last read.
        private const long NoCounterRead = -1;
        private long _counterReadAt = NoCounterRead;

        /// <summary>The time the counters were last set to.</summary>
        private DateTime _setTime;

        /// <summary>
        /// False while the guest's writes have left a date that does not exist, for example the
        /// moment between writing February and writing the day over an old 31st. The counters keep
        /// what was written and stand still until a write completes a date.
        /// </summary>
        private bool _countersHoldATime = true;

        /// <summary>Brings the chip up to the present clock; it sleeps between register accesses.</summary>
        private DeviceWake? _wake;

        /// <summary>The start time and the clock rate.</summary>
        private MM58167BClockSource _clockSource;

        /// <summary>
        /// One cycle of the chip's crystal: it only counts. A read works out the time.
        /// </summary>
        /// <remarks>
        /// SunOS 2.0 and 4.0.3 accept the chip as "tod0" only if the millisecond counter moves
        /// between two reads about 3000 instructions apart. At 10 MHz those take about 3 ms, so
        /// it does move when the machine gives the chip its real 32.768 kHz.
        /// </remarks>
        public override void Tick()
        {
            _machineClocks++;
        }

        /// <summary>
        /// Counts the clocks the scheduler's call stands for.
        /// </summary>
        /// <param name="tick">
        /// The scheduler tick; its clock count is how many crystal cycles have passed.
        /// </param>
        public override void Clock(in SchedulerTick tick)
        {
            _machineClocks += tick.Clocks;
        }

        /// <inheritdoc/>
        public void AttachWake(DeviceWake wake, double clockHz)
        {
            _wake = wake;
        }

        /// <summary>
        /// The chip never has work of its own: no interrupt is modelled, so its clocks are only
        /// counted, and a register access wakes it first.
        /// </summary>
        /// <returns>
        /// Always <see cref="IWakeableDevice.NoWorkUntilWoken"/>.
        /// </returns>
        public long ClocksUntilWork() => IWakeableDevice.NoWorkUntilWoken;

        /// <summary>
        /// Read a register from the chip-local 5-bit address space.
        /// </summary>
        /// <param name="address">
        /// Bus address — only the lower 5 bits are decoded. Reads at odd
        /// addresses return <c>0xFF</c> (the device only drives data on the
        /// even byte of each 16-bit register slot). Reads at even addresses
        /// return either a fresh BCD counter sample (counter registers) or a
        /// placeholder for the not-yet-implemented RAM, interrupt-status,
        /// command and standby-interrupt slots.
        /// </param>
        /// <returns>The byte placed on the data bus by the chip.</returns>
        public byte Read(uint address) => Read(address, peek: false);

        /// <summary>
        /// Core read. When <paramref name="peek"/> is true the read is not logged, so a debugger can
        /// inspect the chip without stalling; the register decode and returned
        /// values are otherwise identical. Never set by the execution path.
        /// </summary>
        /// <param name="address">Chip-local offset (lower bits decoded).</param>
        /// <param name="peek">True for a side-effect-free debug read.</param>
        /// <returns>The byte the chip places on the data bus.</returns>
        private byte Read(uint address, bool peek)
        {
            byte value = 0xFF; // nothing drives the bus

            if ((address & 0x01) == 1)
            {
                return value;
            }

            // Register R is at byte offset 2R. This used to mask the offset with 0x2F before
            // the shift, which dropped address bit 4, so the alarm RAM registers (offsets
            // 0x10-0x1E) read back the counters.
            address = (address >> 1) & AddressMask;

            // A debug peek never wakes the chip or loads the counters. It works out the time below, from the
            // clocks counted up to the last access.
            if (!peek) BringCountersUpToDate();

            RTCAddress r = (RTCAddress)address;
            switch (r)
            {
                case RTCAddress.CounterMilliseconds:
                case RTCAddress.CounterHundredthsAndTenthsOfSeconds:
                case RTCAddress.CounterSeconds:
                case RTCAddress.CounterMinutes:
                case RTCAddress.CounterHours:
                case RTCAddress.CounterDayOfWeek:
                case RTCAddress.CounterDayOfMonth:
                case RTCAddress.CounterMonth:
                    if (peek && _countersHoldATime)
                    {
                        Span<byte> now = stackalloc byte[8];
                        ToCounters(CurrentTime(), now);
                        value = now[(int)address];
                        break;
                    }
                    value = _rtcCounter[address];
                    if (!peek && _counterReadAt == NoCounterRead) _counterReadAt = Milliseconds();
                    break;
                case RTCAddress.RAMMilliseconds:
                case RTCAddress.RAMHundredthsAndTenthsOfSeconds:
                case RTCAddress.RAMSeconds:
                case RTCAddress.RAMMinutes:
                case RTCAddress.RAMHours:
                case RTCAddress.RAMDayOfWeek:
                case RTCAddress.RAMDayOfMonth:
                case RTCAddress.RAMMonths:
                    // The alarm RAM keeps what was written ("no unused bits" in the RAM).
                    value = _regs[address];
                    break;
                case RTCAddress.InterruptStatusRegister:
                    break;
                case RTCAddress.InterruptControlRegister:
                    break;
                case RTCAddress.CountersReset:
                    break;
                case RTCAddress.RAMReset:
                    break;
                case RTCAddress.StatusBit:
                    // "The status bit is set if this 1 kHz clock occurs during or after any counter
                    // read", and the read of this register resets it (National Real Time Clock
                    // Handbook, 1989, MM58167B).
                    value = (byte)(_counterReadAt != NoCounterRead && _counterReadAt != Milliseconds() ? 1 : 0);
                    if (!peek) _counterReadAt = NoCounterRead;
                    break;
                case RTCAddress.GOCommand:
                    break;
                case RTCAddress.StandbyInterrupt:
                    break;
                case RTCAddress.TestMode:
                    break;
                default:
                    break;
            }

            if (!peek && Logger.IsLogEnabled(Logger.LogLevel.Device))
                Logger.Log($"MM58167B: Read from {r} value 0x{value:X2}", Logger.LogLevel.Device);

            return value;
        }

        /// <summary>
        /// Loads the counters with the time it is now: the time set plus the clocks counted.
        /// </summary>
        private void BringCountersUpToDate()
        {
            _wake?.Invoke();
            if (_countersHoldATime) LoadCounters(CurrentTime());
        }

        /// <summary>
        /// Takes a counter the guest wrote as the time to count on from.
        /// </summary>
        /// <remarks>
        /// The chip has no year; the year of the start time stays.
        /// The day of the week is not kept: it follows from the date.
        /// </remarks>
        private void CountOnFromTheCounters()
        {
            int month = FromBcd(_rtcCounter[7]);
            int day = FromBcd(_rtcCounter[6]);
            int hour = FromBcd(_rtcCounter[4]);
            int minute = FromBcd(_rtcCounter[3]);
            int second = FromBcd(_rtcCounter[2]);
            int millisecond = FromBcd(_rtcCounter[1]) * 10 + (_rtcCounter[0] >> 4);
            int year = _setTime.Year;

            _countersHoldATime = month >= 1 && month <= 12 && day >= 1 && day <= DateTime.DaysInMonth(year, month)
                && hour < 24 && minute < 60 && second < 60 && millisecond < 1000;
            if (!_countersHoldATime) return;
            _setTime = new DateTime(year, month, day, hour, minute, second, millisecond);
            _machineClocks = 0;
        }

        private static int FromBcd(byte value)
        {
            return (value >> 4) * 10 + (value & 0x0F);
        }

        /// <summary>
        /// The bits each counter register implements; unused bits read as zero and are ignored
        /// on a write (datasheet, "Real Time Counter").
        /// </summary>
        private static readonly byte[] CounterBits =
        {
            0xF0, // milliseconds (the low digit, ten-thousandths, is not part of the counter)
            0xFF, // tenths and hundredths of a second
            0x7F, // seconds 00-59
            0x7F, // minutes 00-59
            0x3F, // hours 00-23
            0x07, // day of the week 1-7
            0x3F, // day of the month 01-31
            0x1F, // month 01-12
        };

        /// <summary>
        /// Write a register in the chip-local 5-bit address space.
        /// </summary>
        /// <param name="address">
        /// Chip-local byte offset: register R is at offset 2R, decoded the same way as
        /// <see cref="Read(uint)"/>; a write to an odd offset reaches no register. A counter
        /// register takes the value (unused bits dropped); every register keeps the byte in
        /// the register file. The documented side effects of the command registers (counter
        /// reset, RAM reset, GO, interrupt arming) are not acted on.
        /// </param>
        /// <param name="value">The byte to store.</param>
        public void Write(uint address, byte value)
        {
            if ((address & 0x01) == 1) return;

            // Same decode as Read. This used to use the offset itself (address & 0x1F) as the
            // register, so a write to register R landed in slot 2R and never set a counter.
            address = (address >> 1) & AddressMask;
            RTCAddress r = (RTCAddress)address;
            if (Logger.IsLogEnabled(Logger.LogLevel.Device))
                Logger.Log($"MM58167B: Write to {r} value 0x{value:X2}", Logger.LogLevel.Device);

            _regs[address] = value;
            if (r >= RTCAddress.RAMMilliseconds && r <= RTCAddress.RAMMonths) _ramDirty = true;

            switch (r)
            {
                case RTCAddress.CounterMilliseconds:
                case RTCAddress.CounterHundredthsAndTenthsOfSeconds:
                case RTCAddress.CounterSeconds:
                case RTCAddress.CounterMinutes:
                case RTCAddress.CounterHours:
                case RTCAddress.CounterDayOfWeek:
                case RTCAddress.CounterDayOfMonth:
                case RTCAddress.CounterMonth:
                    BringCountersUpToDate();
                    _rtcCounter[address] = (byte)(value & CounterBits[address]);
                    CountOnFromTheCounters();
                    break;
                case RTCAddress.RAMMilliseconds:
                    break;
                case RTCAddress.RAMHundredthsAndTenthsOfSeconds:
                    break;
                case RTCAddress.RAMSeconds:
                    break;
                case RTCAddress.RAMMinutes:
                    break;
                case RTCAddress.RAMHours:
                    break;
                case RTCAddress.RAMDayOfWeek:
                    break;
                case RTCAddress.RAMDayOfMonth:
                    break;
                case RTCAddress.RAMMonths:
                    break;
                case RTCAddress.InterruptStatusRegister:
                    break;
                case RTCAddress.InterruptControlRegister:
                    break;
                case RTCAddress.CountersReset:
                    break;
                case RTCAddress.RAMReset:
                    break;
                case RTCAddress.StatusBit:
                    break;
                case RTCAddress.GOCommand:
                    break;
                case RTCAddress.StandbyInterrupt:
                    break;
                case RTCAddress.TestMode:
                    break;
                default:
                    break;
            }
        }

        /// <summary>
        /// Convert a binary value (0..99) into its packed BCD representation.
        /// </summary>
        internal byte ToBcd(byte val)
        {
            // Tens part: val / 10 gives the tens digit
            byte tens = (byte)(val / 10);

            // Ones part: val % 10 gives the ones digit
            byte ones = (byte)(val % 10);

            // Combine the tens and ones in BCD format: shift tens left by 4 and add ones
            return (byte)((tens << 4) | ones);
        }

        // ── IMemoryDevice ─────────────────────────────────────────────────

        /// <inheritdoc/>
        public uint StartAddress => _startAddress;

        /// <inheritdoc/>
        public uint EndAddress => _startAddress + _length - 1;

        /// <inheritdoc/>
        public uint Size => _length;

        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        /// <summary>
        /// True when <paramref name="address"/> lies within the chip's mapped
        /// window (<see cref="StartAddress"/>..<see cref="EndAddress"/>).
        /// </summary>
        public bool IsMappedAddress(uint address)
        {
            return address >= _startAddress && address <= EndAddress;
        }

        /// <summary>
        /// Bus-facing read; converts <paramref name="address"/> to the
        /// chip-local offset and forwards to <see cref="Read(uint)"/>.
        /// </summary>
        public byte ReadByte(uint address) => Read(address - _startAddress);

        /// <summary>
        /// Debug-safe read for the Cli chip browser. Same value as
        /// <see cref="ReadByte"/>, without the log line. Never called on the execution path.
        /// </summary>
        /// <param name="address">Full bus address.</param>
        /// <returns>Register value, side-effect free.</returns>
        public override byte PeekByte(uint address) => Read(address - _startAddress, peek: true);

        /// <summary>
        /// Bus-facing write; converts <paramref name="address"/> to the
        /// chip-local offset and forwards to <see cref="Write(uint, byte)"/>.
        /// </summary>
        public void WriteByte(uint address, byte value) => Write(address - _startAddress, value);

        // ── IBatteryBackedMemory ──────────────────────────────────────────
        // Only the RAM: "56 bits of RAM are contained on-chip. These can be used for any necessary
        // power down storage" (data sheet, see the top of this file). The counters are not in it:
        // they start at the time the machine gives, not at the time it was switched off.

        /// <inheritdoc/>
        public string NvramId => _nvramId;

        /// <inheritdoc/>
        public int NvramSize => RTCAddress.RAMMonths - RTCAddress.RAMMilliseconds + 1;

        /// <inheritdoc/>
        public bool NvramDirty => _ramDirty;

        /// <inheritdoc/>
        public byte[] GetNvramSnapshot() => _regs.AsSpan((int)RTCAddress.RAMMilliseconds, NvramSize).ToArray();

        /// <inheritdoc/>
        /// <remarks>
        /// A file shorter than the RAM leaves the rest as it is.
        /// </remarks>
        public void LoadNvramSnapshot(ReadOnlySpan<byte> data)
        {
            int count = Math.Min(data.Length, NvramSize);
            data.Slice(0, count).CopyTo(_regs.AsSpan((int)RTCAddress.RAMMilliseconds, count));
        }

        /// <inheritdoc/>
        public void ClearNvramDirty()
        {
            _ramDirty = false;
        }

        // ── Nested types ──────────────────────────────────────────────────

        /// <summary>
        /// MM58167B register indices. Each register occupies a 16-bit slot (low
        /// byte only), so the byte offset is 2*index — expressed as Stride = 2 in
        /// the chip browser. Read and write both take the register from the offset shifted right by one;
        /// TestMode (0x1F) is write-only.
        /// </summary>
        public enum RTCAddress
        {
            /// <summary>Counter — milliseconds digit (units only; tens are unused).</summary>
            [System.ComponentModel.Description("Counter: milliseconds digit.")]
            [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
            CounterMilliseconds = 0x00,
            /// <summary>Counter — hundredths and tenths of a second.</summary>
            [System.ComponentModel.Description("Counter: hundredths + tenths of a second (BCD).")]
            [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
            CounterHundredthsAndTenthsOfSeconds = 0x01,
            /// <summary>Counter — seconds (BCD 0..59).</summary>
            [System.ComponentModel.Description("Counter: seconds (BCD 0-59).")]
            [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
            CounterSeconds = 0x02,
            /// <summary>Counter — minutes (BCD 0..59).</summary>
            [System.ComponentModel.Description("Counter: minutes (BCD 0-59).")]
            [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
            CounterMinutes = 0x03,
            /// <summary>Counter — hours (BCD 0..23 in 24-hour mode).</summary>
            [System.ComponentModel.Description("Counter: hours (BCD 0-23, 24-hour).")]
            [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
            CounterHours = 0x04,
            /// <summary>Counter — day of the week (1..7).</summary>
            [System.ComponentModel.Description("Counter: day of week (1-7).")]
            [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
            CounterDayOfWeek = 0x05,
            /// <summary>Counter — day of the month (BCD 1..31).</summary>
            [System.ComponentModel.Description("Counter: day of month (BCD 1-31).")]
            [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
            CounterDayOfMonth = 0x06,
            /// <summary>Counter — month (BCD 1..12).</summary>
            [System.ComponentModel.Description("Counter: month (BCD 1-12).")]
            [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
            CounterMonth = 0x07,
            /// <summary>Alarm RAM — milliseconds digit.</summary>
            [System.ComponentModel.Description("Alarm RAM: milliseconds digit.")]
            [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
            RAMMilliseconds = 0x08,
            /// <summary>Alarm RAM — hundredths and tenths of a second.</summary>
            [System.ComponentModel.Description("Alarm RAM: hundredths + tenths of a second.")]
            [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
            RAMHundredthsAndTenthsOfSeconds = 0x09,
            /// <summary>Alarm RAM — seconds.</summary>
            [System.ComponentModel.Description("Alarm RAM: seconds.")]
            [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
            RAMSeconds = 0x0A,
            /// <summary>Alarm RAM — minutes.</summary>
            [System.ComponentModel.Description("Alarm RAM: minutes.")]
            [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
            RAMMinutes = 0x0B,
            /// <summary>Alarm RAM — hours.</summary>
            [System.ComponentModel.Description("Alarm RAM: hours.")]
            [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
            RAMHours = 0x0C,
            /// <summary>Alarm RAM — day of the week.</summary>
            [System.ComponentModel.Description("Alarm RAM: day of week.")]
            [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
            RAMDayOfWeek = 0x0D,
            /// <summary>Alarm RAM — day of the month.</summary>
            [System.ComponentModel.Description("Alarm RAM: day of month.")]
            [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
            RAMDayOfMonth = 0x0E,
            /// <summary>Alarm RAM — month.</summary>
            [System.ComponentModel.Description("Alarm RAM: month.")]
            [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
            RAMMonths = 0x0F,
            /// <summary>Interrupt status register.</summary>
            [System.ComponentModel.Description("Interrupt status (per the datasheet a read clears the latch; this port does not).")]
            [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
            InterruptStatusRegister = 0x10,
            /// <summary>Interrupt control register — selects which sources drive INTERRUPT OUTPUT.</summary>
            [System.ComponentModel.Description("Interrupt control — selects which sources drive INTERRUPT OUTPUT (write only).")]
            [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
            InterruptControlRegister = 0x11,
            /// <summary>Counters reset command.</summary>
            [System.ComponentModel.Description("Counters reset command (write only).")]
            [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
            CountersReset = 0x12,
            /// <summary>RAM reset command.</summary>
            [System.ComponentModel.Description("Alarm-RAM reset command (write only).")]
            [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
            RAMReset = 0x13,
            /// <summary>Status bit — rollover-during-read indicator.</summary>
            [System.ComponentModel.Description("Status bit — rollover-during-read indicator.")]
            [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
            StatusBit = 0x14,
            /// <summary>GO command — re-aligns the millisecond counter.</summary>
            [System.ComponentModel.Description("GO command — re-aligns the millisecond counter (write only).")]
            [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
            GOCommand = 0x15,
            /// <summary>Standby interrupt enable (open-drain, active low).</summary>
            [System.ComponentModel.Description("Standby interrupt enable (open-drain, active low).")]
            [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
            StandbyInterrupt = 0x16,
            /// <summary>Factory test mode register.</summary>
            [System.ComponentModel.Description("Factory test mode (write only; not read-mapped — its strided offset aliases another register).")]
            [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
            TestMode = 0x1F
        }
    }
}

// =============================================================================
// Known limitations / legacy preservation notes
// =============================================================================
//
// The following items were observed during the port from Emulated.HW. Items 1, 2 and
// part of 5 were fixed on 2026-10-23 (see each); the rest are still open.
//
// 1. FIXED: reads masked the offset with 0x2F and writes used the offset itself as
//    the register. Both now decode register = (offset >> 1) & 0x1F, so the alarm RAM
//    reads back what was written and a counter write sets the counter.
//
// 2. FIXED: a read slept 1 ms on the host and loaded the host's clock. The counters now start
//    at a given time (the host's, unless the machine gives one) and move only with the chip's
//    own clocks. The SunOS tod0 probe sees them move at the crystal's 32.768 kHz.
//
// 3. SetRTCClock day-of-week formula is ((int)dateTime.DayOfWeek + 1) % 7,
//    which produces 0..6 instead of the datasheet's documented 1..7. Tests
//    lock the legacy 0..6 range.
//
// 4. No leap-year handling. Datasheet limitation ("Four-year calendar, no
//    leap year"), not a porting bug.
//
// 5. Interrupt outputs, alarm comparator, GO command, counters/RAM reset and
//    standby interrupt are stored verbatim into the register file but their
//    side-effects are not implemented (legacy explicitly comments
//    "not implemented..yet"). The counters now advance in Tick(), but if Sun-2
//    SunOS arms any of those interrupt sources the chip will never fire.
//
// 6. No legacy unit tests existed for MM58167B in Emulated.Tests\ — all 19
//    tests in this package are fresh.
