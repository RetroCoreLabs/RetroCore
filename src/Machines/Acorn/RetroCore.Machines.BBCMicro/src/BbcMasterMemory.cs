//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Machines.BBCMicro
{
    /// <summary>
    /// The Master 128 low-memory + sideways + Hazel window (<c>$0000-$DFFF</c>) with
    /// the Master's ACCCON-driven paging. Replaces the flat RAM + sideways-ROM pair,
    /// because the Master decode depends on the ACCCON shadow/Hazel bits and (for the
    /// shadow screen) the executing instruction's address.
    /// </summary>
    /// <remarks>
    /// Decode (clean-room, aligned to BeebEm <c>BeebMem.cpp</c> Master branch + MAME
    /// <c>bbcm</c>):
    ///  - <c>$0000-$2FFF</c> — main RAM (never shadowed).
    ///  - <c>$3000-$7FFF</c> — shadow RAM when <see cref="ShadowCpuX"/>, or when
    ///    <see cref="ShadowCpuE"/> and the current instruction is in the MOS
    ///    (<c>$C000-$DFFF</c>); otherwise main RAM.
    ///  - <c>$8000-$8FFF</c> — 4 KB private RAM ("ANDY") when <see cref="PrivateRamSelect"/>; else the active sideways bank.
    ///  - <c>$9000-$BFFF</c> — the active sideways bank.
    ///  - <c>$C000-$DFFF</c> — 8 KB filing-system RAM ("Hazel") when <see cref="FsRamSelect"/>; else the MOS ROM.
    ///
    /// The video fetch follows <see cref="ShadowDisplay"/> only (ACCCON bit 0),
    /// independent of the CPU. ACCCON bits: 0 = shadow display (D), 1 = shadow CPU-E,
    /// 2 = shadow CPU-X, 3 = filing-system RAM (Y). The host drives
    /// <see cref="CurrentInstructionAddress"/> before each instruction (the shadow
    /// "PrePC").
    /// </remarks>
    public sealed class BbcMasterMemory : ChipBase, IMemoryDevice
    {
        /// <summary>First address owned by this device.</summary>
        public const uint WindowStart = 0x0000;

        /// <summary>Last address owned by this device (inclusive) — the top of the Hazel window.</summary>
        public const uint WindowEnd = 0xDFFF;

        /// <summary>Size of the main RAM (32 KB, <c>$0000-$7FFF</c>).</summary>
        public const int MainRamSize = 0x8000;

        /// <summary>Size of the private "ANDY" RAM paged into <c>$8000-$8FFF</c> (4 KB).</summary>
        public const int PrivateRamSize = 0x1000;

        /// <summary>Size of the filing-system "Hazel" RAM at <c>$C000-$DFFF</c> (8 KB).</summary>
        public const int HazelRamSize = 0x2000;

        // ACCCON bit masks.
        private const int AccconShadowDisplay = 0x01;   // D — video shadow
        private const int AccconShadowCpuE = 0x02;      // E — CPU shadow for MOS VDU code
        private const int AccconShadowCpuX = 0x04;      // X — CPU shadow always
        private const int AccconFsRam = 0x08;           // Y — Hazel filing-system RAM

        private readonly byte[] _mainRam = new byte[MainRamSize];
        private readonly byte[] _shadowRam = new byte[MainRamSize];
        private readonly byte[] _privateRam = new byte[PrivateRamSize];
        private readonly byte[] _hazelRam = new byte[HazelRamSize];
        // The MOS ROM image for $C000-$DFFF, shown when Hazel is not paged in.
        private readonly byte[] _mosRomCToD;
        private readonly SidewaysRomBank _sideways;

        private ushort _memoryType;

        /// <summary>Construct the Master low-memory window.</summary>
        /// <param name="sideways">The shared sideways ROM/RAM bank for <c>$8000-$BFFF</c>.</param>
        /// <param name="mosRomCToD">The MOS ROM bytes for <c>$C000-$DFFF</c> (8 KB), shown when Hazel is off.</param>
        /// <param name="name">Diagnostic name for logging / UI.</param>
        public BbcMasterMemory(SidewaysRomBank sideways, byte[] mosRomCToD, string name = "MasterMemory")
        {
            Name = name;
            _sideways = sideways;
            _mosRomCToD = new byte[HazelRamSize];
            if (mosRomCToD != null)
            {
                int n = mosRomCToD.Length < HazelRamSize ? mosRomCToD.Length : HazelRamSize;
                for (int i = 0; i < n; i++) _mosRomCToD[i] = mosRomCToD[i];
            }
        }

        /// <summary>Video shadow-display enable (ACCCON bit 0) — the screen is fetched from the shadow bank when set.</summary>
        public bool ShadowDisplay { get; private set; }

        /// <summary>CPU shadow-E (ACCCON bit 1) — <c>$3000-$7FFF</c> accesses from MOS code hit shadow RAM.</summary>
        public bool ShadowCpuE { get; private set; }

        /// <summary>CPU shadow-X (ACCCON bit 2) — all <c>$3000-$7FFF</c> accesses hit shadow RAM.</summary>
        public bool ShadowCpuX { get; private set; }

        /// <summary>Filing-system RAM select (ACCCON bit 3) — Hazel RAM is paged into <c>$C000-$DFFF</c> when set.</summary>
        public bool FsRamSelect { get; private set; }

        /// <summary>Private-RAM ("ANDY") select (ROMSEL bit 7) — 4 KB RAM at <c>$8000-$8FFF</c> when set.</summary>
        public bool PrivateRamSelect { get; set; }

        /// <summary>The executing instruction's address (the shadow-screen "PrePC"); refreshed by the machine before each instruction.</summary>
        public ushort CurrentInstructionAddress { get; set; }

        /// <summary>The last ACCCON byte written (for debug / status).</summary>
        public byte Acccon { get; private set; }

        // ── ChipBase ─────────────────────────────────────────────────────────────

        /// <inheritdoc/>
        public override void Reset()
        {
            // Power-on: ACCCON cleared → no shadow, no Hazel, MOS ROM visible at
            // $C000-$DFFF; private RAM not selected. RAM contents left as-is.
            SetAcccon(0);
            PrivateRamSelect = false;
            CurrentInstructionAddress = 0;
        }

        // ── IMemoryDevice ────────────────────────────────────────────────────────

        /// <inheritdoc/>
        public uint StartAddress => WindowStart;

        /// <inheritdoc/>
        public uint EndAddress => WindowEnd;

        /// <inheritdoc/>
        public uint Size => WindowEnd - WindowStart + 1;

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address >= WindowStart && address <= WindowEnd;

        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        /// <inheritdoc/>
        public byte ReadByte(uint address)
        {
            if (address < 0x3000) return _mainRam[address];          // always main RAM

            if (address < 0x8000)                                    // $3000-$7FFF shadow logic
                return IsScreenAccessShadowed() ? _shadowRam[address] : _mainRam[address];

            if (address < 0x9000)                                    // $8000-$8FFF private RAM / sideways
                return PrivateRamSelect ? _privateRam[address - 0x8000] : _sideways.ReadByte(address);

            if (address < 0xC000) return _sideways.ReadByte(address); // $9000-$BFFF sideways

            // $C000-$DFFF — Hazel filing-system RAM, else MOS ROM.
            return FsRamSelect ? _hazelRam[address - 0xC000] : _mosRomCToD[address - 0xC000];
        }

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            if (address < 0x3000)
            {
                _mainRam[address] = value;
                return;
            }

            if (address < 0x8000)
            {
                if (IsScreenAccessShadowed()) _shadowRam[address] = value;
                else _mainRam[address] = value;
                return;
            }

            if (address < 0x9000)
            {
                if (PrivateRamSelect) _privateRam[address - 0x8000] = value;
                else _sideways.WriteByte(address, value);
                return;
            }

            if (address < 0xC000)
            {
                _sideways.WriteByte(address, value);                  // sideways RAM banks (4-7) are writable
                return;
            }

            // $C000-$DFFF — Hazel RAM accepts writes; MOS ROM drops them.
            if (FsRamSelect) _hazelRam[address - 0xC000] = value;
        }

        // ── Display / control ────────────────────────────────────────────────────

        /// <summary>
        /// Read a screen byte the way the video hardware sees it: from the shadow bank
        /// when shadow display is on, else from main RAM (independent of the CPU's PC).
        /// </summary>
        /// <param name="address">A 16-bit screen address (only the low 15 bits select the cell).</param>
        /// <returns>The displayed byte.</returns>
        public byte ReadDisplayByte(uint address)
        {
            uint cell = address & 0x7FFF;
            return ShadowDisplay ? _shadowRam[cell] : _mainRam[cell];
        }

        /// <summary>Apply an ACCCON write — decode the shadow / Hazel control bits.</summary>
        /// <param name="value">The byte written to ACCCON (<c>$FE34</c>).</param>
        public void SetAcccon(byte value)
        {
            Acccon = value;
            ShadowDisplay = (value & AccconShadowDisplay) != 0;
            ShadowCpuE = (value & AccconShadowCpuE) != 0;
            ShadowCpuX = (value & AccconShadowCpuX) != 0;
            FsRamSelect = (value & AccconFsRam) != 0;
        }

        // ── Helpers ──────────────────────────────────────────────────────────────

        /// <summary>True when a <c>$3000-$7FFF</c> access by the current instruction routes to the shadow bank.</summary>
        private bool IsScreenAccessShadowed()
        {
            if (ShadowCpuX) return true;                              // X: all CPU screen accesses shadowed
            if (!ShadowCpuE) return false;                           // neither X nor E: never shadowed
            // E only: shadow when the executing code is in the MOS ($C000-$DFFF).
            ushort pc = CurrentInstructionAddress;
            return pc >= 0xC000 && pc < 0xE000;
        }
    }
}
