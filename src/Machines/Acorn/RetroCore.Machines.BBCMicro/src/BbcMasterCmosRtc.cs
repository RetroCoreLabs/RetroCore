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
using RetroCore.Chips.Motorola.RTC.MC146818;

namespace RetroCore.Machines.BBCMicro
{
    /// <summary>
    /// The Acorn Master 128's HD146818 real-time clock + 50 bytes of battery-backed
    /// CMOS configuration RAM. The MOS reads this at boot for its <c>*CONFIGURE</c>
    /// defaults (screen mode, language / filing-system ROM, keyboard rates, ...), so
    /// without it the Master never reaches its sign-on.
    /// </summary>
    /// <remarks>
    /// 64 addressable registers:
    ///  - <c>$00-$09</c> — clock (seconds / minutes / hours / day / date / month / year, BCD or binary per reg B bit 2).
    ///  - <c>$0A-$0D</c> — control registers A-D.
    ///  - <c>$0E-$3F</c> — 50 bytes of user CMOS RAM (the *CONFIGURE settings).
    ///
    /// The registers, the clock that runs in them and their flags are the <see cref="MC146818"/>, which the HD146818 is
    /// Hitachi's version of. The battery of a real Master keeps the clock right while the machine is off; here the clock
    /// is set to the time of the host when the machine is made, and runs with the machine from there.
    ///
    /// On the Master the chip is NOT memory-mapped: it is bit-banged through the
    /// system VIA — PB6 = chip-enable, PB7 = address-strobe (latch the address from
    /// the slow data bus), and two of the IC32 addressable-latch outputs drive the
    /// read/write direction and the data strobe. The machine drives
    /// <see cref="SetChipEnable"/>, <see cref="WriteAddress"/>, <see cref="WriteData"/>
    /// and <see cref="ReadData"/> from those VIA lines.
    ///
        /// The settings start with the values a Master has "when the computer is supplied by Acorn" (Acorn
        /// Application Note 203, "Master Series Configuration Guidelines"). *CONFIGURE changes them, and they
        /// count from the next CTRL-BREAK or start of the machine. The language is BASIC in ROM 12 and the filing
        /// system ADFS in ROM 13. The machine puts the start-up settings the user can choose over them
        /// (<see cref="BbcMasterStartSettings"/>).
    /// </remarks>
    [Chip(32_768,
        Name = "Clock and CMOS RAM",
        Description = "Clock of the BBC Master with 50 bytes of memory that keep the settings",
        Manufacturer = "Hitachi",
        PartNumber = "HD146818")]
    [ChipIndirectRegisterMap(typeof(MC146818Register))]
    public sealed class BbcMasterCmosRtc : ChipBase, IBatteryBackedMemory, IIndirectRegisterFile
    {
        /// <summary>Number of addressable registers (clock + control + user RAM).</summary>
        public const int RegisterCount = 64;

        // Ports of the chip that holds the registers: the number of a register goes to the first, its byte to the second.
        private const uint IndexPort = 0;
        private const uint DataPort = 1;

        // Register-B bit 2 selects binary (1) vs BCD (0) for the clock registers.
        private const int RegB = 0x0B;
        private const int RegBBinary = 0x04;

        // The settings as Acorn delivers the machine: values from Application Note 203, places in the bytes from
        // the Advanced Reference Manual for the BBC Master, pages 33 to 36, and from what *CONFIGURE of the
        // operating system stores. The first one is register $0E.
        private static readonly byte[] DefaultUserRam =
        {
            0x01,           //  0: Econet station. Acorn gives none, the network manager sets it (Application
                            //     Note 037); 1 is the lowest number allowed
            0xFE, 0x00,     //  1: file server, station 254 on network 0
            0xEB, 0x00,     //  3: printer server, station 235 on network 0
            0xCD,           //  5: language ROM 12 (BASIC) in bits 4-7, filing system ROM 13 (ADFS) in bits 0-3
            0xFF, 0xFE,     //  6: ROMs 0-7 and 8-15, a 1 for each one in use. The Note lists nothing in socket 8;
                            //     the network ROM that stands there comes into use with *INSERT 8
            0x00,           //  8: start-up settings of EDIT
            0x00,           //  9: for telecommunications software
            0x17,           // 10: MODE 7; TV 0,1: picture not shifted, interlace off
            0xE0,           // 11: FDRIVE 0, CAPS, NODIR, FLOPPY
            30,             // 12: DELAY, 0.30 s before a key repeats
            8,              // 13: REPEAT, 0.08 s between repeats
            0x00,           // 14: IGNORE 0, the character not sent to the printer
            0x0C,           // 15: NOTUBE, BAUD 4 (1200), PRINT 0 (no printer)
            0x80,           // 16: QUIET, INTUBE, SCROLL, NOBOOT, DATA 4 (8 bits, no parity, 2 stop bits)
            0x00,           // 17: NOSPACE and the other network settings
            // 18 to 49 are 0, as after a reset of this memory (R held down while the power comes on).
        };

        // First user-RAM byte ($0E). The defaults above start here.
        private const int UserRamStart = 0x0E;

        // Number of persistent user-RAM bytes ($0E-$3F) — the *CONFIGURE settings. The
        // clock + control registers ($00-$0D) are not persisted (they are volatile state).
        private const int UserRamSize = RegisterCount - UserRamStart;   // 50

        private readonly MC146818 _chip = new MC146818(IndexPort, "HD146818");
        private bool _chipEnable;
        private byte _address;
        private bool _dirty;            // a guest write to the user-RAM region since the last save

        /// <summary>Construct the Master CMOS/RTC with the Acorn factory defaults loaded and the clock at the time of the host.</summary>
        /// <param name="name">Diagnostic name for logging / UI.</param>
        public BbcMasterCmosRtc(string name = "Master CMOS/RTC")
        {
            Name = name;
            LoadDefaults();
            SetTime(DateTime.Now);
        }

        /// <summary>True while the chip-enable line (system VIA PB6) is asserted.</summary>
        public bool ChipEnabled => _chipEnable;

        /// <summary>The currently latched register address (0..63).</summary>
        public byte Address => _address;

        // ── ChipBase ─────────────────────────────────────────────────────────────

        /// <inheritdoc/>
        public override void Reset()
        {
            // A reset clears only the access lines, NOT the battery-backed CMOS contents
            // (the coin cell keeps them across power cycles AND resets). Factory defaults
            // are loaded once at construction; restored NVRAM then overrides them, and a
            // reset must not wipe either — so this deliberately does not reload defaults.
            _chipEnable = false;
            _address = 0;
        }

        /// <summary>
        /// Runs the clock: one second of the machine is one second here.
        /// </summary>
        /// <param name="tick">
        /// The time of the machine.
        /// </param>
        public override void Clock(in SchedulerTick tick) => _chip.Clock(in tick);

        /// <summary>
        /// Sets the time and the date, in the form register B asks for.
        /// </summary>
        /// <param name="time">
        /// The new time. The chip keeps the last two digits of the year.
        /// </param>
        public void SetTime(DateTime time)
        {
            SetClockRegister(MC146818Register.Seconds, time.Second);
            SetClockRegister(MC146818Register.Minutes, time.Minute);
            SetClockRegister(MC146818Register.Hours, time.Hour);
            SetClockRegister(MC146818Register.DayOfWeek, (int)time.DayOfWeek + 1);  // 1 is Sunday
            SetClockRegister(MC146818Register.DayOfMonth, time.Day);
            SetClockRegister(MC146818Register.Month, time.Month);
            SetClockRegister(MC146818Register.Year, time.Year % 100);
        }

        private void SetClockRegister(MC146818Register register, int value)
        {
            _chip.WriteRegisterDirect((int)register, (byte)(ClockIsBinary ? value : ((value / 10) << 4) | (value % 10)));
        }

        // ── VIA-driven access ────────────────────────────────────────────────────

        /// <summary>Drive the chip-enable line (system VIA PB6). The address latch + data transfers only act while enabled.</summary>
        /// <param name="enabled">True when PB6 is high.</param>
        public void SetChipEnable(bool enabled) => _chipEnable = enabled;

        /// <summary>Latch the register address from the slow data bus (on the PB7 address-strobe while chip-enabled).</summary>
        /// <param name="address">The address byte (masked to 0..63).</param>
        public void WriteAddress(byte address) => _address = (byte)(address & 0x3F);

        /// <summary>Diagnostic: number of <see cref="ReadData"/> calls since reset.</summary>
        public int ReadCount { get; private set; }

        /// <summary>Diagnostic: the address of the most recent <see cref="ReadData"/>.</summary>
        public byte LastReadAddress { get; private set; }

        /// <summary>Read the byte at the latched address (driven onto the slow data bus during a read cycle).</summary>
        /// <returns>The register / CMOS-RAM byte at the current address.</returns>
        public byte ReadData()
        {
            ReadCount++;
            LastReadAddress = _address;
            _chip.WritePort(IndexPort, _address);
            return _chip.ReadPort(DataPort);
        }

        /// <summary>Write a byte to the latched address (on the data-strobe falling edge during a write cycle).</summary>
        /// <param name="value">The byte to store.</param>
        public void WriteData(byte value)
        {
            // Control registers C and D are read-only; everything else (clock, reg A/B,
            // user RAM) accepts writes. This keeps *CONFIGURE persistence working.
            if (_address == 0x0C || _address == 0x0D) return;
            _chip.WritePort(IndexPort, _address);
            _chip.WritePort(DataPort, value);
            // A write to the battery-backed user-RAM region marks the CMOS dirty so the
            // framework persists it (the *CONFIGURE settings); clock writes are volatile.
            if (_address >= UserRamStart) _dirty = true;
        }

        /// <summary>
        /// Changes bits of one byte of the battery memory from outside the machine, with the latched address left
        /// alone.
        /// </summary>
        /// <param name="number">The byte, 0 to 49; byte 0 is register $0E.</param>
        /// <param name="mask">The bits to change.</param>
        /// <param name="bits">Their new values.</param>
        internal void SetSettingBits(int number, byte mask, byte bits)
        {
            byte old = _chip.ReadRegisterDirect(UserRamStart + number);
            byte value = (byte)((old & ~mask) | (bits & mask));
            if (value == old) return;
            _chip.WriteRegisterDirect(UserRamStart + number, value);
            _dirty = true;
        }

        // ── IBatteryBackedMemory (transparent *CONFIGURE persistence) ────────────
        // Only the 50 user-RAM bytes ($0E-$3F) persist — they hold the *CONFIGURE
        // settings (default mode / language / filing system / keyboard rates / ...).
        // The clock + control registers are volatile state and are not saved.

        /// <inheritdoc/>
        public string NvramId => "cmos";

        /// <inheritdoc/>
        public int NvramSize => UserRamSize;

        /// <inheritdoc/>
        public bool NvramDirty => _dirty;

        /// <inheritdoc/>
        public byte[] GetNvramSnapshot()
        {
            byte[] snapshot = new byte[UserRamSize];
            for (int i = 0; i < UserRamSize; i++) snapshot[i] = _chip.ReadRegisterDirect(UserRamStart + i);
            return snapshot;
        }

        /// <inheritdoc/>
        public void LoadNvramSnapshot(ReadOnlySpan<byte> data)
        {
            // Restoring the coin-cell image is not a guest write — do NOT set dirty.
            int n = data.Length < UserRamSize ? data.Length : UserRamSize;
            for (int i = 0; i < n; i++) _chip.WriteRegisterDirect(UserRamStart + i, data[i]);
        }

        /// <inheritdoc/>
        public void ClearNvramDirty() => _dirty = false;

        // ── Helpers ──────────────────────────────────────────────────────────────

        /// <summary>True when the clock registers are in binary (vs BCD) format, per register B bit 2.</summary>
        public bool ClockIsBinary => (_chip.ReadRegisterDirect(RegB) & RegBBinary) != 0;

        /// <summary>Debug-only read of a register / CMOS-RAM byte without disturbing the latched address.</summary>
        /// <param name="address">Register address (masked to 0..63).</param>
        /// <returns>The byte at that address.</returns>
        public byte PeekRegister(int address) => _chip.PeekIndirectRegister(0, address & 0x3F);

        /// <inheritdoc/>
        public byte PeekIndirectRegister(int channel, int registerIndex)
        {
            return channel == 0 && registerIndex >= 0 && registerIndex < RegisterCount ? _chip.PeekIndirectRegister(0, registerIndex) : (byte)0;
        }

        /// <summary>Reload the Acorn factory CMOS defaults into the user-RAM region.</summary>
        private void LoadDefaults()
        {
            for (int i = 0; i < DefaultUserRam.Length; i++) _chip.WriteRegisterDirect(UserRamStart + i, DefaultUserRam[i]);
        }
    }
}
