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
    /// The Model B+ low-memory + sideways window (<c>$0000-$BFFF</c>) with the B+
    /// shadow-screen and private-RAM paging. Replaces the flat RAM + sideways-ROM
    /// pair the Model B uses, because the B+ decode is no longer a pure function of
    /// the address — it also depends on WHERE the current instruction is executing.
    /// </summary>
    /// <remarks>
    /// The B+ has 64 KB of RAM: the usual 32 KB main RAM at <c>$0000-$7FFF</c>, plus
    /// 20 KB of "shadow" / private RAM that is paged in by two control bits:
    ///  - <see cref="ShadowDisplay"/> (ACCCON-style bit, written to <c>$FE34-$FE37</c>) routes the screen region.
    ///  - <see cref="MemSel"/> (ROMSEL bit 7, written to <c>$FE30-$FE33</c>) pages 12 KB of private RAM into <c>$8000-$AFFF</c>.
    ///
    /// <para><b>Shadow screen — why the program counter matters.</b> When shadow
    /// display is on, the OS's VDU drivers (which live in the MOS at
    /// <c>$C000-$DFFF</c>) write the screen into the SEPARATE shadow RAM, while a
    /// user program executing elsewhere still sees its own main RAM at the same
    /// <c>$3000-$7FFF</c> addresses. The hardware distinguishes the two by decoding
    /// the address of the instruction doing the access: a screen access counts as
    /// "shadow" only while the executing code sits in the MOS (<c>$C000-$DFFF</c>),
    /// or — when private RAM is also paged — in the filing-system ROM window
    /// (<c>$A000-$B000</c>). <see cref="CurrentInstructionAddress"/> carries that PC;
    /// the owning machine refreshes it before each instruction.</para>
    ///
    /// Decode (clean-room, from BeebEm <c>BeebMem.cpp</c> <c>BeebReadMem</c> /
    /// <c>BeebWriteMem</c>, the <c>MachineType == Model::BPlus</c> branches):
    ///  - <c>$0000-$2FFF</c> — always main RAM.
    ///  - <c>$3000-$7FFF</c> — shadow RAM when shadow display is on AND the current instruction is in <c>$C000-$DFFF</c> (or <c>$A000-$B000</c> with private RAM selected); otherwise main RAM.
    ///  - <c>$8000-$AFFF</c> — private RAM when <see cref="MemSel"/> is set; otherwise the active sideways ROM bank.
    ///  - <c>$B000-$BFFF</c> — always the active sideways ROM bank.
    /// </remarks>
    public sealed class BbcBPlusMemory : ChipBase, IMemoryDevice
    {
        /// <summary>First address owned by this device.</summary>
        public const uint WindowStart = 0x0000;

        /// <summary>Last address owned by this device (inclusive) — the sideways ROM window top.</summary>
        public const uint WindowEnd = 0xBFFF;

        /// <summary>Size of the main RAM (32 KB, <c>$0000-$7FFF</c>).</summary>
        public const int MainRamSize = 0x8000;

        /// <summary>Size of the private RAM paged into <c>$8000-$AFFF</c> (12 KB).</summary>
        public const int PrivateRamSize = 0x3000;

        // Main 32 KB RAM ($0000-$7FFF). Indexed directly by address.
        private readonly byte[] _mainRam = new byte[MainRamSize];

        // Shadow screen RAM. Allocated full 32 KB and indexed by the same address as
        // main RAM, so only $3000-$7FFF (20 KB) is ever touched — matching BeebEm's
        // ShadowRAM[Address] indexing and keeping the index arithmetic branch-free.
        private readonly byte[] _shadowRam = new byte[MainRamSize];

        // 12 KB private RAM paged into $8000-$AFFF when MemSel is set (filing-system
        // workspace on the B+). Indexed by (address - 0x8000).
        private readonly byte[] _privateRam = new byte[PrivateRamSize];

        // The active sideways ROM/RAM banks ($8000-$BFFF). Owned by the machine and
        // shared with SHEILA (which selects the active bank on a ROMSEL write); this
        // device delegates ROM reads to it for the non-private part of the window.
        private readonly SidewaysRomBank _sideways;

        private ushort _memoryType;

        /// <summary>Construct the B+ low-memory window over the given sideways-ROM bank.</summary>
        /// <param name="sideways">The shared sideways ROM/RAM bank for <c>$8000-$BFFF</c>.</param>
        /// <param name="name">Diagnostic name for logging / UI.</param>
        public BbcBPlusMemory(SidewaysRomBank sideways, string name = "BPlusMemory")
        {
            Name = name;
            _sideways = sideways;
        }

        /// <summary>
        /// Shadow-screen display enable (ACCCON-style bit 7 at <c>$FE34-$FE37</c>).
        /// When set, the screen region is fetched from the shadow bank and VDU-driver
        /// writes land there instead of main RAM.
        /// </summary>
        public bool ShadowDisplay { get; set; }

        /// <summary>
        /// Private-RAM select (ROMSEL bit 7 at <c>$FE30-$FE33</c>). When set, 12 KB of
        /// private RAM is paged into <c>$8000-$AFFF</c> in place of the sideways ROM.
        /// </summary>
        public bool MemSel { get; set; }

        /// <summary>
        /// Address of the instruction currently executing — the B+ paging decode's
        /// "PrePC". The owning machine refreshes this before each instruction so the
        /// shadow-screen window can tell a VDU-driver access (MOS code) from a user
        /// access. Defaults to 0 (a user-code region) until the machine drives it.
        /// </summary>
        public ushort CurrentInstructionAddress { get; set; }

        // ── ChipBase ─────────────────────────────────────────────────────────────

        /// <inheritdoc/>
        public override void Reset()
        {
            // Power-on: shadow display off, private RAM not selected. RAM contents are
            // left as-is (a cold reset zeroes them via the machine, like the Model B).
            ShadowDisplay = false;
            MemSel = false;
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
            // $0000-$2FFF: always main RAM (the bottom 12 KB is never shadowed).
            if (address < 0x3000) return _mainRam[address];

            // $3000-$7FFF: shadow or main, depending on shadow display + where the
            // current instruction is executing (see the class remarks).
            if (address < 0x8000)
            {
                if (ShadowDisplay && IsScreenAccessShadowed())
                    return _shadowRam[address];
                return _mainRam[address];
            }

            // $8000-$AFFF: private RAM when MemSel, else the active sideways ROM.
            if (address < 0xB000 && MemSel)
                return _privateRam[address - 0x8000];

            // $8000-$BFFF: the active sideways ROM/RAM bank.
            return _sideways.ReadByte(address);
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
                if (ShadowDisplay && IsScreenAccessShadowed())
                    _shadowRam[address] = value;
                else
                    _mainRam[address] = value;
                return;
            }

            if (address < 0xB000 && MemSel)
            {
                _privateRam[address - 0x8000] = value;
                return;
            }

            // $8000-$BFFF sideways window: writes go to the bank (a no-op for ROM
            // banks; the writable sideways-RAM path lands with the B+ 128K work).
            _sideways.WriteByte(address, value);
        }

        // ── Display / debug access ───────────────────────────────────────────────

        /// <summary>
        /// Read a screen byte the way the video hardware sees it: from the shadow
        /// bank while shadow display is on, otherwise from main RAM. Used by the
        /// CRTC / SAA5050 fetch path, which (unlike the CPU) is independent of the
        /// program counter — it always follows <see cref="ShadowDisplay"/>.
        /// </summary>
        /// <param name="address">A 16-bit screen address (only the low 15 bits select the RAM cell).</param>
        /// <returns>The displayed byte at that address.</returns>
        public byte ReadDisplayByte(uint address)
        {
            uint cell = address & 0x7FFF;
            return ShadowDisplay ? _shadowRam[cell] : _mainRam[cell];
        }

        // ── Helpers ──────────────────────────────────────────────────────────────

        /// <summary>
        /// True when a <c>$3000-$7FFF</c> access by the CURRENT instruction should be
        /// routed to the shadow bank: the executing code is in the MOS
        /// (<c>$C000-$DFFF</c>), or — when private RAM is also paged — in the
        /// filing-system ROM window (<c>$A000-$B000</c>). Mirrors the two
        /// <c>PrePC</c> tests in BeebEm <c>BeebReadMem</c> / <c>BeebWriteMem</c>.
        /// </summary>
        private bool IsScreenAccessShadowed()
        {
            ushort pc = CurrentInstructionAddress;
            if (pc >= 0xC000 && pc < 0xE000) return true;
            if (MemSel && pc >= 0xA000 && pc < 0xB000) return true;
            return false;
        }
    }
}
