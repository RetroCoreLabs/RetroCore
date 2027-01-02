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
    /// The B+ has 64 KB of RAM: the usual 32 KB main RAM at <c>$0000-$7FFF</c>, 20 KB of shadow RAM
    /// and 12 KB of paged ("private") RAM. Two control bits switch the last two in:
    ///  - <see cref="ShadowDisplay"/> (bit 7 of <c>$FE34</c>) routes the screen region.
    ///  - <see cref="MemSel"/> (ROMSEL bit 7, <c>$FE30</c>) pages 12 KB of private RAM into <c>$8000-$AFFF</c>.
    ///
        /// The memory map, from the Acorn "BBC Microcomputer Service Manual", October 1985, section 5.4:
        ///  - <c>$0000-$2FFF</c>: main RAM, always (5.4.3).
        ///  - <c>$3000-$7FFF</c>: main RAM, or the 20 KB of shadow RAM (5.4.3).
        ///  - <c>$8000-$AFFF</c>: the chosen sideways ROM, or the 12 KB of paged RAM while <see cref="MemSel"/> is set (5.4.2).
        ///  - <c>$B000-$BFFF</c>: the chosen sideways ROM, always (5.4.2).
        ///
        /// Who gets the shadow RAM (5.4.3). While <see cref="ShadowDisplay"/> is clear, nobody: the program
        /// and the picture both use main RAM. While it is set, the picture comes from the shadow RAM, and
        /// for the program the address of the opcode decides, for every read and write of that instruction:
        ///  - opcode at <c>$C000-$DFFF</c>, the screen part of the operating system: shadow RAM.
        ///  - opcode at <c>$A000-$AFFF</c> while the paged RAM is switched in: shadow RAM.
        ///  - opcode anywhere else, also at <c>$A000-$AFFF</c> of a sideways ROM or sideways RAM: main RAM.
        ///
        /// The four sideways RAM pages of the 128 KB machine (Acorn Application Note 030, 10 July 1992) are
        /// chosen like a ROM and belong to the <see cref="SidewaysRomBank"/>. The paged RAM covers the lower
        /// 12 KB of such a page as it covers a ROM; that follows from section 5.4.2, the note does not speak of it.
    /// </remarks>
    // A part of the memory map, not one chip: no maker, part number or year is stated.
    // 64 KB in eight DRAM chips of 64K by 1 bit (IC55, 56, 60, 61, 64, 65, 66 and 67): 32 KB always seen, 12 KB that can be
    // paged in and 20 KB for the shadow screen: Acorn BBC Microcomputer Service Manual, October 1985, section 5.1.
    // Bit 7 of $FE34 (VDUSEL) and bit 7 of $FE30, both kept in the PAL IC36: the same manual, sections 5.4.3 and 5.4.2.
    [Chip(0,
        Name = "Memory $0000-$BFFF (Model B+)",
        Description = "Main RAM, the 20 KB of shadow RAM, the 12 KB of paged RAM and the sideways ROM window of the Model B+, switched by bit 7 of $FE34 and bit 7 of $FE30.")]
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
        // main RAM, so the index needs no arithmetic. The program reaches only $3000-$7FFF
        // of it, the 20 KB the machine has (Service Manual, section 5.4.3).
        private readonly byte[] _shadowRam = new byte[MainRamSize];

        // 12 KB private RAM paged into $8000-$AFFF when MemSel is set (Service Manual,
        // section 5.4.2). Indexed by (address - 0x8000).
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
        /// Shadow mode (bit 7 of <c>$FE34</c>). When set, the picture comes from the shadow RAM, and
        /// the screen code of the operating system and code in the paged RAM at <c>$A000-$AFFF</c>
        /// read and write it instead of main RAM (Service Manual, section 5.4.3).
        /// </summary>
        public bool ShadowDisplay { get; set; }

        /// <summary>
        /// Private-RAM select (ROMSEL bit 7, <c>$FE30</c>). When set, 12 KB of
        /// private RAM is paged into <c>$8000-$AFFF</c> in place of the sideways ROM.
        /// </summary>
        public bool MemSel { get; set; }

        /// <summary>
        /// Address of the instruction currently executing — the B+ paging decode's
        /// "PrePC". The owning machine refreshes this before each instruction so the
        /// shadow-screen window can tell which code makes the access: what counts is the address
        /// of the opcode (Service Manual, section 5.4.3). Defaults to 0, a region that gets main
        /// RAM, until the machine drives it.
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
            // $0000-$2FFF is never moved (Service Manual, section 5.4.3).
            if (address < ShadowStart) return _mainRam[address];

            // $3000-$7FFF: main RAM or shadow RAM (5.4.3).
            if (address < PagedStart)
                return UsesShadowRam() ? _shadowRam[address] : _mainRam[address];

            // $8000-$AFFF: the paged RAM when it is switched in (5.4.2).
            if (address < PagedRamEnd && MemSel) return _privateRam[address - PagedStart];

            // $B000-$BFFF always, and $8000-$AFFF without the paged RAM: the chosen sideways page (5.4.2).
            return _sideways.ReadByte(address);
        }

        /// <inheritdoc/>
        /// <remarks>
        /// A read of this part changes nothing, so the debug read gives what the real read gives.
        /// </remarks>
        public override byte PeekByte(uint address) => ReadByte(address);

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            // The same choice as for a read: the paged RAM is read and written (Service Manual, section 5.4.2), and
            // all reads and writes of an instruction follow its opcode address (5.4.3).
            if (address < ShadowStart)
            {
                _mainRam[address] = value;
            }
            else if (address < PagedStart)
            {
                if (UsesShadowRam()) _shadowRam[address] = value;
                else _mainRam[address] = value;
            }
            else if (address < PagedRamEnd && MemSel)
            {
                _privateRam[address - PagedStart] = value;
            }
            else
            {
                // A write to a ROM does nothing; a sideways RAM page of the 128 KB machine keeps it.
                _sideways.WriteByte(address, value);
            }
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

        // First address that can be shadow RAM (Service Manual, section 5.4.3).
        private const uint ShadowStart = 0x3000;

        // First address of the sideways window and of the paged RAM (5.4.2).
        private const uint PagedStart = 0x8000;

        // First address after the paged RAM: $B000 (5.4.2).
        private const uint PagedRamEnd = PagedStart + PrivateRamSize;

        /// <summary>
        /// Tells whether the running instruction reaches the shadow RAM at <c>$3000-$7FFF</c>
        /// (Acorn BBC Microcomputer Service Manual, October 1985, section 5.4.3).
        /// </summary>
        /// <returns><c>true</c> for the shadow RAM, <c>false</c> for main RAM.</returns>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        private bool UsesShadowRam()
        {
            // Shadow mode off: the shadow RAM is out of reach for every program.
            if (!ShadowDisplay) return false;

            uint opcodeAddress = CurrentInstructionAddress;

            // $C000-$DFFF, the screen part of the operating system: the top three address bits are 110.
            if ((opcodeAddress & 0xE000) == 0xC000) return true;

            // $A000-$AFFF counts only when the code runs from the paged RAM, not from a ROM.
            return MemSel && (opcodeAddress & 0xF000) == 0xA000;
        }
    }
}
