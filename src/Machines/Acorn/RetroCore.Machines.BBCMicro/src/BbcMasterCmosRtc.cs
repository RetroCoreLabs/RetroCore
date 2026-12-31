//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Persistence;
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
    /// On the Master the chip is NOT memory-mapped: it is bit-banged through the
    /// system VIA — PB6 = chip-enable, PB7 = address-strobe (latch the address from
    /// the slow data bus), and two of the IC32 addressable-latch outputs drive the
    /// read/write direction and the data strobe. The machine drives
    /// <see cref="SetChipEnable"/>, <see cref="WriteAddress"/>, <see cref="WriteData"/>
    /// and <see cref="ReadData"/> from those VIA lines.
    ///
    /// The default CMOS contents are the Acorn factory settings (beebwiki CMOS
    /// allocation / Acorn AN203): byte 19 = <c>$C9</c> (language ROM 12 = BASIC IV,
    /// filing-system ROM 9 = DFS), byte 24 = <c>$07</c> (default MODE 7). Spec read
    /// (not ported) from the HD146818 datasheet + BeebEm <c>Rtc.cpp</c> for alignment.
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

        // Register-B bit 2 selects binary (1) vs BCD (0) for the clock registers.
        private const int RegB = 0x0B;
        private const int RegBBinary = 0x04;

        // The Acorn factory CMOS defaults, indexed from byte 14 ($0E) upward — the user
        // RAM region. Anything past this list defaults to 0. (beebwiki CMOS allocation.)
        private static readonly byte[] DefaultUserRam =
        {
            0x01, // 14 $0E  Econet station number = 1
            0xFE, // 15 $0F  File server number = 254
            0x00, // 16 $10  File server network = 0
            0xEA, // 17 $11  Printer server number = 235
            0x00, // 18 $12  Printer server network = 0
            0xC9, // 19 $13  Default language ROM = 12 (BASIC IV), filing system ROM = 9 (DFS)
            0xFF, // 20 $14  ROMs 0-7 inserted
            0xFE, // 21 $15  ROMs 8-F inserted (8 unplugged)
            0x32, // 22 $16  EDIT mode
            0x00, // 23 $17
            0x07, // 24 $18  Default screen MODE 7, TV 0,0
            0xC0, // 25 $19  Floppy speed, Floppy/NoDir/Caps
            0x1E, // 26 $1A  Keyboard auto-repeat delay = 30cs
            0x08, // 27 $1B  Keyboard auto-repeat rate = 8cs
            0x00, // 28 $1C  Printer ignore character
            0x31, // 29 $1D  Parallel printer, RS232 1200 baud, Tube enabled
            0xA2  // 30 $1E  Serial 8N1, no boot on reset, scroll enabled, external Tube, loud
        };

        // First user-RAM byte ($0E). The defaults above start here.
        private const int UserRamStart = 0x0E;

        // Number of persistent user-RAM bytes ($0E-$3F) — the *CONFIGURE settings. The
        // clock + control registers ($00-$0D) are not persisted (they are volatile state).
        private const int UserRamSize = RegisterCount - UserRamStart;   // 50

        private readonly byte[] _registers = new byte[RegisterCount];
        private bool _chipEnable;
        private byte _address;
        private bool _dirty;            // a guest write to the user-RAM region since the last save

        /// <summary>Construct the Master CMOS/RTC with the Acorn factory defaults loaded.</summary>
        /// <param name="name">Diagnostic name for logging / UI.</param>
        public BbcMasterCmosRtc(string name = "Master CMOS/RTC")
        {
            Name = name;
            LoadDefaults();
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
            return _registers[_address];
        }

        /// <summary>Write a byte to the latched address (on the data-strobe falling edge during a write cycle).</summary>
        /// <param name="value">The byte to store.</param>
        public void WriteData(byte value)
        {
            // Control registers C and D are read-only; everything else (clock, reg A/B,
            // user RAM) accepts writes. This keeps *CONFIGURE persistence working.
            if (_address == 0x0C || _address == 0x0D) return;
            _registers[_address] = value;
            // A write to the battery-backed user-RAM region marks the CMOS dirty so the
            // framework persists it (the *CONFIGURE settings); clock writes are volatile.
            if (_address >= UserRamStart) _dirty = true;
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
            Array.Copy(_registers, UserRamStart, snapshot, 0, UserRamSize);
            return snapshot;
        }

        /// <inheritdoc/>
        public void LoadNvramSnapshot(ReadOnlySpan<byte> data)
        {
            // Restoring the coin-cell image is not a guest write — do NOT set dirty.
            int n = data.Length < UserRamSize ? data.Length : UserRamSize;
            for (int i = 0; i < n; i++) _registers[UserRamStart + i] = data[i];
        }

        /// <inheritdoc/>
        public void ClearNvramDirty() => _dirty = false;

        // ── Helpers ──────────────────────────────────────────────────────────────

        /// <summary>True when the clock registers are in binary (vs BCD) format, per register B bit 2.</summary>
        public bool ClockIsBinary => (_registers[RegB] & RegBBinary) != 0;

        /// <summary>Debug-only read of a register / CMOS-RAM byte without disturbing the latched address.</summary>
        /// <param name="address">Register address (masked to 0..63).</param>
        /// <returns>The byte at that address.</returns>
        public byte PeekRegister(int address) => _registers[address & 0x3F];

        /// <inheritdoc/>
        public byte PeekIndirectRegister(int channel, int registerIndex)
        {
            return channel == 0 && registerIndex >= 0 && registerIndex < RegisterCount ? _registers[registerIndex] : (byte)0;
        }

        /// <summary>Reload the Acorn factory CMOS defaults into the user-RAM region (clock + control registers stay zeroed).</summary>
        private void LoadDefaults()
        {
            for (int i = 0; i < _registers.Length; i++) _registers[i] = 0;
            for (int i = 0; i < DefaultUserRam.Length; i++) _registers[UserRamStart + i] = DefaultUserRam[i];
        }
    }
}
