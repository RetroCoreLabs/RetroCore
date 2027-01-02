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

namespace RetroCore.Chips.Motorola.RTC.MC146818
{
    /// <summary>
    /// Raised when the RTC's interrupt output (IRQ8 on the IBM PC/AT) changes level.
    /// </summary>
    /// <param name="asserted">True while the RTC is requesting an interrupt.</param>
    public delegate void RtcInterruptHandler(bool asserted);

    /// <summary>
    /// Motorola MC146818 Real-Time Clock + CMOS RAM — the IBM PC/AT time-of-day clock
    /// and battery-backed configuration store at I/O ports 0x70 (index + NMI mask) and
    /// 0x71 (data). On the AT its interrupt output drives IRQ8.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The chip presents 128 indexed registers: 0x00-0x09 are the clock fields, 0x0A-0x0D
    /// are control/status (Register A-D), and 0x0E-0x7F are CMOS RAM the BIOS uses for
    /// configuration. Access is INDIRECT — write the index to port 0x70, then read/write
    /// the value at port 0x71. The two ports are the flat map (<see cref="MC146818Port"/>);
    /// the indexed registers are the indirect map (<see cref="MC146818Register"/>), which the
    /// chip browser reads through <see cref="PeekIndirectRegister"/> without touching the
    /// index the guest last wrote.
    /// </para>
    /// <para>
    /// POST-critical behaviour modelled: Register A's UIP bit always reads 0 (so the
    /// BIOS's update-in-progress poll terminates immediately), Register D's VRT bit
    /// always reads 1 (so the BIOS does not report "CMOS battery bad"), and reading
    /// Register C returns then clears the interrupt flags (a side effect — see
    /// <see cref="PeekPort"/>). The machine populates the memory-size, floppy and
    /// checksum CMOS bytes via <see cref="WriteRegisterDirect"/>.
    /// </para>
    /// <para>
    /// <b>Battery.</b> On a real board a coin cell keeps the chip running while the machine is
    /// off, so the clock and all 128 registers survive. Here the chip is an
    /// <see cref="IBatteryBackedMemory"/>: the machine registers it and the framework keeps the
    /// 128 bytes in a file in the machine's Nvram folder. Only a write from the guest or the
    /// machine marks the contents changed; the clock moving each second does not, so the file
    /// is not rewritten every second. A restore is a power-on with the battery still good:
    /// Register D's VRT bit is set, and the chip's RESET pin, which every power-on pulses,
    /// clears the PIE, AIE, UIE and SQWE enables in Register B and the flags in Register C,
    /// leaving the time, the calendar and the RAM as they were (MC146818 data sheet, RESET pin).
    /// </para>
    /// </remarks>
    [Chip(32768,
        Name = "MC146818 RTC",
        Description = "Real-Time Clock + 128-byte CMOS RAM — IBM PC/AT time-of-day clock and configuration store (ports 0x70/0x71, IRQ8)",
        Manufacturer = "Motorola",
        PartNumber = "MC146818",
        Year = 1984)]
    [ChipRegisterMap(typeof(MC146818Port))]
    [ChipIndirectRegisterMap(typeof(MC146818Register), RegionName = "Internal registers")]
    public class MC146818 : ChipBase, IIODevice, IBatteryBackedMemory, IIndirectRegisterFile
    {
        // ── Register indices (mirrors MC146818Register; named for hot use) ──
        private const int RegA = 0x0A;
        private const int RegB = 0x0B;
        private const int RegC = 0x0C;
        private const int RegD = 0x0D;

        // Register A bits.
        private const byte RegAUip = 0x80;     // update-in-progress (read-only)
        // Register B bits.
        private const byte RegBSet = 0x80;     // 1 = halt clock updates (set time)
        private const byte RegBPie = 0x40;     // periodic-interrupt enable
        private const byte RegBAie = 0x20;     // alarm-interrupt enable
        private const byte RegBUie = 0x10;     // update-ended-interrupt enable
        private const byte RegBSqwe = 0x08;    // square-wave output enable
        private const byte RegBDm = 0x04;      // 0 = BCD, 1 = binary data mode
        private const byte RegB24 = 0x02;      // 0 = 12-hour, 1 = 24-hour
        // Register C bits (interrupt-request flags; read-clears).
        private const byte RegCIrqf = 0x80;    // any enabled interrupt pending (synthesised)
        private const byte RegCPf = 0x40;      // periodic-interrupt flag
        private const byte RegCAf = 0x20;      // alarm-interrupt flag
        private const byte RegCUf = 0x10;      // update-ended-interrupt flag
        // Register D bits.
        private const byte RegDVrt = 0x80;     // valid RAM and time

        private const long NsPerSecond = 1_000_000_000L;
        // UIP (update-in-progress) is asserted by real silicon ~244us ahead of the once-per-second
        // update and stays set through the ~2ms update. We model it as a short window just before the
        // second rolls over. Some BIOSes (Award 286 POST) prove the clock is alive by waiting for UIP
        // to RISE then fall; if UIP were forced permanently 0 that wait times out and the BIOS reports a
        // false "REAL TIME CLOCK ERROR". Kept short so 'wait while UIP' loops in other BIOSes barely spin.
        private const long UipWindowNs = 1_000_000L;   // 1 ms before each 1-second update

        // Clock-field indices.
        private const int RegSeconds = 0x00, RegSecAlarm = 0x01, RegMinutes = 0x02, RegMinAlarm = 0x03;
        private const int RegHours = 0x04, RegHourAlarm = 0x05, RegWeekday = 0x06, RegDayMonth = 0x07;
        private const int RegMonth = 0x08, RegYear = 0x09;

        // ── Time base (driven by Clock from the scheduler) ──────────────────
        // The chip runs off its own 32.768 kHz crystal; we accumulate emulated
        // nanoseconds (from the SchedulerTick) and fire the periodic interrupt at
        // the Register-A rate-select frequency and the once-per-second clock
        // advance + update-ended interrupt.
        private long _lastTickNs;
        private long _periodicAccumNs;
        private long _updateAccumNs;
        private bool _firstTick;
        private bool _irqAsserted;

        private readonly uint _startPort;
        private readonly uint _endPort;

        // 128 indexed registers (clock + control + CMOS RAM).
        private readonly byte[] _ram = new byte[128];

        // Currently selected register index (low 7 bits of the last 0x70 write).
        private int _index;

        // NMI disable latch (bit 7 of the last 0x70 write). Exposed for the machine.
        private bool _nmiDisabled;

        // True when a register was written since the contents were last saved or restored.
        private bool _nvramDirty;

        /// <summary>Raised when the RTC interrupt output (AT IRQ8) changes level.</summary>
        public event RtcInterruptHandler? OnIRQ;

        /// <summary>
        /// Construct an MC146818 RTC/CMOS at the given base port (0x70 on the IBM PC/AT).
        /// </summary>
        /// <param name="startPort">Base I/O port — 0x70 (index) with 0x71 (data) following.</param>
        /// <param name="name">Diagnostic name for logging / UI.</param>
        public MC146818(uint startPort, string name)
        {
            _startPort = startPort;
            _endPort = startPort + 1;
            Name = name;
            Reset();
        }

        /// <summary>True when NMI is currently masked (bit 7 of the last index-port write).</summary>
        public bool NmiDisabled => _nmiDisabled;

        /// <summary>
        /// Gets or sets the name of the file the battery-backed contents are kept in (without
        /// the .bin), unique among the machines that share one machine folder.
        /// </summary>
        /// <remarks>
        /// The PC/AT models share the PCAT folder but lay out their CMOS differently (each BIOS
        /// has its own setup bytes and checksums), so each model sets its own name.
        /// </remarks>
        public string NvramId { get; set; } = "cmos";

        /// <summary>
        /// Gets the size of the battery-backed contents: all 128 registers.
        /// </summary>
        public int NvramSize => 128;

        /// <summary>
        /// Gets a value indicating whether a register was written since the contents were last
        /// saved or restored.
        /// </summary>
        public bool NvramDirty => _nvramDirty;

        /// <inheritdoc/>
        public uint StartPort => _startPort;

        /// <inheritdoc/>
        public uint EndPort => _endPort;

        /// <inheritdoc/>
        public bool IsMappedPort(uint port) => port >= _startPort && port <= _endPort;

        // ── IIODevice ───────────────────────────────────────────────────────

        /// <inheritdoc/>
        /// <remarks>Reading the data port while Register C is selected clears the interrupt flags (a side effect); use <see cref="PeekPort"/> for a debug-safe read.</remarks>
        public byte ReadPort(uint port) => ReadImpl(port, peek: false);

        /// <inheritdoc/>
        /// <remarks>Debug-safe read — identical value to <see cref="ReadPort"/> but never clears Register C's flags.</remarks>
        public override byte PeekPort(uint port) => ReadImpl(port, peek: true);

        /// <summary>
        /// Read an indexed register without side effects, for the debugger and the chip browser.
        /// </summary>
        /// <remarks>
        /// Gives the byte a data-port read would give with that index selected (UIP and VRT
        /// shaped as on the data port, IRQF worked out for Register C), but neither changes the
        /// selected index nor clears Register C.
        /// </remarks>
        /// <param name="channel">
        /// Always 0: the chip has one register file.
        /// </param>
        /// <param name="registerIndex">
        /// The register index 0x00-0x7F (a <see cref="MC146818Register"/> value, or any CMOS RAM byte).
        /// </param>
        /// <returns>
        /// The register byte, or 0 for a channel or index out of range.
        /// </returns>
        public byte PeekIndirectRegister(int channel, int registerIndex)
        {
            if (channel != 0 || registerIndex < 0 || registerIndex >= _ram.Length) return 0;
            return ReadIndexed(registerIndex, peek: true);
        }

        /// <inheritdoc/>
        public void WritePort(uint port, byte value)
        {
            if (port == _startPort)
            {
                // Index port: low 7 bits select the register, bit 7 masks NMI.
                _index = value & 0x7F;
                _nmiDisabled = (value & 0x80) != 0;
                return;
            }

            // Data port: write the selected register. Register C and D are read-only.
            if (_index == RegC || _index == RegD) return;
            if (_index < 0 || _index >= _ram.Length) return;
            _ram[_index] = value;
            _nvramDirty = true;
            // Changing the interrupt enables (Register B) can newly satisfy or clear IRQF for a
            // flag that is already pending — re-evaluate the IRQ line immediately.
            if (_index == RegB) UpdateIrqLine();
        }

        /// <inheritdoc/>
        public override void Reset()
        {
            // Power-on default clock — a fixed, deterministic date/time in BCD so tests
            // are reproducible. The BIOS reads these once; they need not advance for POST.
            //   2026-01-01 (Thursday) 00:00:00, 24-hour BCD.
            for (int i = 0; i < _ram.Length; i++) _ram[i] = 0;
            _ram[0x00] = 0x00;   // seconds
            _ram[0x02] = 0x00;   // minutes
            _ram[0x04] = 0x00;   // hours
            _ram[0x06] = 0x05;   // day of week (1=Sun … 5=Thu)
            _ram[0x07] = 0x01;   // day of month
            _ram[0x08] = 0x01;   // month
            _ram[0x09] = 0x26;   // year (BCD 26 = 2026)
            _ram[RegA] = 0x26;   // divider=010 (32.768 kHz), rate=0110 (1024 Hz); UIP forced 0 on read
            _ram[RegB] = 0x02;   // 24-hour, BCD, no interrupts enabled
            _ram[RegC] = 0x00;
            _ram[RegD] = RegDVrt; // VRT = 1 (valid RAM and time)

            _index = 0;
            _nmiDisabled = false;
            _lastTickNs = 0;
            _periodicAccumNs = 0;
            _updateAccumNs = 0;
            _firstTick = false;
            _irqAsserted = false;
            OnIRQ?.Invoke(false);
        }

        // ── Clocking — time advance + periodic / update / alarm interrupts ──

        /// <summary>
        /// Advance the RTC from the scheduler. The chip's own 32.768 kHz crystal is modelled
        /// by accumulating the emulated nanoseconds carried by <paramref name="tick"/>: the
        /// periodic interrupt fires at the Register-A rate, and once per second the clock
        /// fields advance and the update-ended interrupt fires (unless Register B SET halts it).
        /// </summary>
        /// <param name="tick">Scheduler timing context (carries the absolute emulated time).</param>
        public override void Clock(in SchedulerTick tick)
        {
            long now = tick.EmulatedNanoseconds;
            if (!_firstTick) { _firstTick = true; _lastTickNs = now; return; }
            long delta = now - _lastTickNs;
            _lastTickNs = now;
            if (delta <= 0) return;

            // Periodic interrupt — Register-A rate select (bits 3-0). 0 = disabled.
            // The rate formula (32768 / 2^(RS-1) Hz, RS 1/2 = 256/128 Hz) gives the values of
            // Table 5 of the MC146818 data sheet for the 32.768 kHz time base. PF is latched
            // independent of the PIE enable (the data sheet on Register B: with PIE at zero "the
            // periodic flag (PF) bit is still set at the periodic rate"), so software may poll PF
            // with the interrupt disabled. The enable is applied only when synthesising IRQF
            // (see UpdateIrqLine / the Register C read).
            long periodicNs = PeriodicPeriodNs();
            if (periodicNs > 0)
            {
                _periodicAccumNs += delta;
                if (_periodicAccumNs >= periodicNs)
                {
                    // Keep the remainder so the long-run rate stays exact.
                    _periodicAccumNs %= periodicNs;
                    _ram[RegC] |= RegCPf;
                }
            }

            // Once-per-second clock advance + update-ended interrupt — unless SET halts updates.
            if ((_ram[RegB] & RegBSet) == 0)
            {
                _updateAccumNs += delta;
                while (_updateAccumNs >= NsPerSecond)
                {
                    _updateAccumNs -= NsPerSecond;
                    AdvanceClock();
                    if (AlarmMatches()) _ram[RegC] |= RegCAf;
                    _ram[RegC] |= RegCUf;
                }
            }

            UpdateIrqLine();
        }

        // ── Public access for the machine (populate config + checksum) ──────

        /// <summary>
        /// Directly read a CMOS register by index, bypassing the index/data port protocol
        /// (for the machine to inspect configuration). UIP/VRT shaping is NOT applied.
        /// </summary>
        /// <param name="index">Register index 0x00-0x7F.</param>
        /// <returns>The stored byte, or 0 when the index is out of range.</returns>
        public byte ReadRegisterDirect(int index)
            => (index >= 0 && index < _ram.Length) ? _ram[index] : (byte)0;

        /// <summary>
        /// Directly write a CMOS register by index, bypassing the index/data port protocol
        /// (for the machine to seed configuration such as memory size and floppy types).
        /// </summary>
        /// <param name="index">Register index 0x00-0x7F.</param>
        /// <param name="value">The byte to store.</param>
        public void WriteRegisterDirect(int index, byte value)
        {
            if (index >= 0 && index < _ram.Length)
            {
                _ram[index] = value;
                _nvramDirty = true;
            }
        }

        /// <summary>
        /// Recompute the AT CMOS configuration checksum (a 16-bit sum of registers
        /// 0x10-0x2D) and store it big-endian into 0x2E (high) / 0x2F (low), so the BIOS
        /// does not report a CMOS checksum error on first boot.
        /// </summary>
        public void RecomputeChecksum()
        {
            int sum = 0;
            for (int i = 0x10; i <= 0x2D; i++) sum += _ram[i];
            _ram[0x2E] = (byte)((sum >> 8) & 0xFF);
            _ram[0x2F] = (byte)(sum & 0xFF);
            _nvramDirty = true;
        }

        /// <summary>
        /// Copies all 128 registers, for saving.
        /// </summary>
        /// <returns>
        /// A new 128-byte array.
        /// </returns>
        public byte[] GetNvramSnapshot()
        {
            byte[] image = new byte[_ram.Length];
            Buffer.BlockCopy(_ram, 0, image, 0, _ram.Length);
            return image;
        }

        /// <summary>
        /// Restores the registers from a saved image, as a power-on with a good battery.
        /// </summary>
        /// <remarks>
        /// At most 128 bytes are taken. Register D reads VRT (valid RAM and time); the power-on
        /// RESET clears the interrupt and square-wave enables in Register B and every flag in
        /// Register C, and the interrupt line goes inactive. Restoring is not a guest write, so
        /// the contents are not marked changed.
        /// </remarks>
        /// <param name="data">
        /// The saved image.
        /// </param>
        public void LoadNvramSnapshot(ReadOnlySpan<byte> data)
        {
            int count = data.Length < _ram.Length ? data.Length : _ram.Length;
            for (int i = 0; i < count; i++) _ram[i] = data[i];
            _ram[RegD] |= RegDVrt;
            _ram[RegB] = (byte)(_ram[RegB] & ~(RegBPie | RegBAie | RegBUie | RegBSqwe));
            _ram[RegC] = 0;
            _nvramDirty = false;
            UpdateIrqLine();
        }

        /// <summary>
        /// Clears what the clock changes by itself: the time and date registers (seconds,
        /// minutes, hours, day of week, day of month, month, year), the update-in-progress bit
        /// of Register A, and the status Registers C and D. The alarms, the rate and format bits
        /// and the CMOS RAM from 0x0E on are settings and stay.
        /// </summary>
        /// <remarks>Register map: Motorola MC146818A data sheet, "Address Map" (registers 0-13).</remarks>
        /// <param name="image">A saved image of the 128 registers.</param>
        public void ClearClockBits(Span<byte> image)
        {
            if (image.Length > RegYear)
            {
                image[RegSeconds] = 0;
                image[RegMinutes] = 0;
                image[RegHours] = 0;
                image[RegWeekday] = 0;
                image[RegDayMonth] = 0;
                image[RegMonth] = 0;
                image[RegYear] = 0;
            }
            if (image.Length > RegA) image[RegA] &= 0x7F;   // UIP
            if (image.Length > RegC) image[RegC] = 0;
            if (image.Length > RegD) image[RegD] = 0;
        }
        /// <summary>
        /// Marks the contents saved.
        /// </summary>
        public void ClearNvramDirty()
        {
            _nvramDirty = false;
        }

        // ── Private ─────────────────────────────────────────────────────────

        private byte ReadImpl(uint port, bool peek)
        {
            // The index port is write-only on real silicon; reads are undefined → 0xFF.
            if (port == _startPort) return 0xFF;

            return ReadIndexed(_index, peek);
        }

        // The data-port read of one indexed register. With peek set, the byte is the same but
        // Register C's flags are not cleared and IRQ8 is not released.
        private byte ReadIndexed(int index, bool peek)
        {
            switch (index)
            {
                case RegA:
                {
                    // UIP (bit 7) pulses high for UipWindowNs just before each once-per-second update,
                    // then clears — matching real MC146818 timing. The Award 286 POST waits for UIP to
                    // RISE and then fall to confirm the clock is running; a permanently-0 UIP makes that
                    // wait time out and the BIOS sets CMOS diag bit 2 (false REAL TIME CLOCK ERROR).
                    // UIP never sets while Register B SET (0x80) halts the update cycle.
                    bool clockRunning = (_ram[RegB] & RegBSet) == 0;
                    bool uip = clockRunning && _updateAccumNs >= (NsPerSecond - UipWindowNs);
                    byte a = (byte)(_ram[RegA] & ~RegAUip & 0xFF);
                    if (uip) a |= RegAUip;
                    return a;
                }

                case RegC:
                {
                    // Register C returns the pending flags (PF/AF/UF, set by the time base) plus
                    // the synthesised IRQF (bit 7 = any flag AND-ed with its Register-B enable),
                    // and a real (non-peek) read clears all flags + de-asserts IRQ8.
                    byte c = _ram[RegC];
                    byte b = _ram[RegB];
                    bool irqf = ((c & RegCPf) != 0 && (b & RegBPie) != 0)
                             || ((c & RegCAf) != 0 && (b & RegBAie) != 0)
                             || ((c & RegCUf) != 0 && (b & RegBUie) != 0);
                    byte ret = (byte)(c | (irqf ? RegCIrqf : 0));
                    if (!peek)
                    {
                        _ram[RegC] = 0;
                        if (_irqAsserted) { _irqAsserted = false; OnIRQ?.Invoke(false); }
                    }
                    return ret;
                }

                case RegD:
                    // VRT always reads 1 — battery/RAM are valid.
                    return (byte)(_ram[RegD] | RegDVrt);

                default:
                    return (index >= 0 && index < _ram.Length) ? _ram[index] : (byte)0xFF;
            }
        }

        /// <summary>
        /// Periodic-interrupt period in nanoseconds from the Register-A rate-select field
        /// (bits 3-0), for the standard 32.768 kHz time base (DV bits = 010). 0 = disabled.
        /// Per the MC146818 datasheet rate table: RS 0 = off; RS 1 = 256 Hz; RS 2 = 128 Hz;
        /// RS 3..15 = 32768 / 2^(RS-1) Hz (8192, 4096, … down to 2 Hz).
        /// </summary>
        private long PeriodicPeriodNs()
        {
            int rs = _ram[RegA] & 0x0F;
            int freq;
            switch (rs)
            {
                case 0: return 0;                    // no periodic interrupt
                case 1: freq = 256; break;
                case 2: freq = 128; break;
                default: freq = 32768 >> (rs - 1); break;   // RS 3..15
            }
            return NsPerSecond / freq;
        }

        /// <summary>True when the chip is in binary data mode (Register B DM = 1); else packed BCD.</summary>
        private bool BinaryMode => (_ram[RegB] & RegBDm) != 0;

        /// <summary>Read a clock register as a number, decoding packed BCD unless in binary mode.</summary>
        /// <param name="index">Clock register index.</param>
        /// <returns>The decoded numeric value.</returns>
        private int GetField(int index)
        {
            byte v = _ram[index];
            return BinaryMode ? v : ((v >> 4) * 10 + (v & 0x0F));
        }

        /// <summary>Write a number to a clock register, encoding packed BCD unless in binary mode.</summary>
        /// <param name="index">Clock register index.</param>
        /// <param name="value">The numeric value to store.</param>
        private void SetField(int index, int value)
        {
            _ram[index] = BinaryMode ? (byte)value : (byte)(((value / 10) << 4) | (value % 10));
        }

        /// <summary>Days in a month, with a 2000-2099 leap-year rule (year is the 2-digit CMOS year).</summary>
        /// <param name="month">Month 1-12.</param>
        /// <param name="year2">Two-digit year (00-99).</param>
        /// <returns>Number of days in the month.</returns>
        private static int DaysInMonth(int month, int year2)
        {
            switch (month)
            {
                case 2: return (year2 % 4) == 0 ? 29 : 28;   // 2000-2099: every /4 is a leap year
                case 4: case 6: case 9: case 11: return 30;
                default: return 31;
            }
        }

        /// <summary>
        /// Advance the time-of-day by one second, carrying through minutes / hours / day-of-week /
        /// day-of-month / month / year. Honours BCD-vs-binary (Register B DM) and the 12/24-hour
        /// mode (Register B bit 1), including the PM bit (0x80) of the hours register in 12-hour mode.
        /// </summary>
        private void AdvanceClock()
        {
            int sec = GetField(RegSeconds);
            int min = GetField(RegMinutes);
            bool is24 = (_ram[RegB] & RegB24) != 0;

            // Decode the hours register to a 0-23 value.
            int hour;
            if (is24)
            {
                hour = GetField(RegHours);
            }
            else
            {
                byte hr = _ram[RegHours];
                bool pm = (hr & 0x80) != 0;
                int h12 = BinaryMode ? (hr & 0x7F) : (((hr & 0x70) >> 4) * 10 + (hr & 0x0F));
                hour = (h12 % 12) + (pm ? 12 : 0);
            }

            int dow = GetField(RegWeekday);
            int dom = GetField(RegDayMonth);
            int mon = GetField(RegMonth);
            int year = GetField(RegYear);

            if (++sec >= 60)
            {
                sec = 0;
                if (++min >= 60)
                {
                    min = 0;
                    if (++hour >= 24)
                    {
                        hour = 0;
                        dow = (dow % 7) + 1;   // 1-7, wraps Sat(7)→Sun(1)
                        if (++dom > DaysInMonth(mon, year))
                        {
                            dom = 1;
                            if (++mon > 12) { mon = 1; year = (year + 1) % 100; }
                        }
                    }
                }
            }

            SetField(RegSeconds, sec);
            SetField(RegMinutes, min);
            if (is24)
            {
                SetField(RegHours, hour);
            }
            else
            {
                bool pm = hour >= 12;
                int h12 = hour % 12; if (h12 == 0) h12 = 12;
                byte enc = BinaryMode ? (byte)h12 : (byte)(((h12 / 10) << 4) | (h12 % 10));
                if (pm) enc |= 0x80;
                _ram[RegHours] = enc;
            }
            SetField(RegWeekday, dow);
            SetField(RegDayMonth, dom);
            SetField(RegMonth, mon);
            SetField(RegYear, year);
        }

        /// <summary>
        /// True when the current time matches the three alarm registers (0x01/0x03/0x05). An alarm
        /// byte whose top two bits are set (value >= 0xC0) is a "don't care" and matches any value,
        /// per the datasheet.
        /// </summary>
        private bool AlarmMatches()
        {
            return AlarmByteMatches(RegSeconds, RegSecAlarm)
                && AlarmByteMatches(RegMinutes, RegMinAlarm)
                && AlarmByteMatches(RegHours, RegHourAlarm);
        }

        /// <summary>True when a single time byte matches its alarm byte (or the alarm byte is don't-care).</summary>
        /// <param name="timeReg">Time register index.</param>
        /// <param name="alarmReg">Matching alarm register index.</param>
        /// <returns>True on match or don't-care.</returns>
        private bool AlarmByteMatches(int timeReg, int alarmReg)
        {
            byte a = _ram[alarmReg];
            if (a >= 0xC0) return true;   // top two bits set = don't-care
            return _ram[timeReg] == a;
        }

        /// <summary>
        /// Recompute whether any enabled interrupt is pending — IRQF = OR of each Register-C flag
        /// (PF/AF/UF) AND-ed with its Register-B enable (PIE/AIE/UIE) — and drive the IRQ line
        /// (AT IRQ8) only on a level change. IRQF is synthesised on read, never stored.
        /// </summary>
        private void UpdateIrqLine()
        {
            byte c = _ram[RegC];
            byte b = _ram[RegB];
            bool irqf = ((c & RegCPf) != 0 && (b & RegBPie) != 0)
                     || ((c & RegCAf) != 0 && (b & RegBAie) != 0)
                     || ((c & RegCUf) != 0 && (b & RegBUie) != 0);
            if (irqf != _irqAsserted)
            {
                _irqAsserted = irqf;
                OnIRQ?.Invoke(irqf);
            }
        }
    }
}
