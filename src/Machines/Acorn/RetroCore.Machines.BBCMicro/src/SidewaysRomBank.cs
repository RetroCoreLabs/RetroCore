//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Machines.BBCMicro
{
    /// <summary>
    /// The BBC Micro's paged ("sideways") ROM window at <c>$8000-$BFFF</c>.
    /// </summary>
    /// <remarks>
    /// The machine has 16 logical 16 KB ROM slots that all share the single
    /// <c>$8000-$BFFF</c> address window. Exactly one slot is visible at a time; the
    /// active slot is the low 4 bits last written to the ROMSEL register at
    /// <c>$FE30</c> (the SHEILA dispatcher forwards that write to
    /// <see cref="SetActiveBank"/>). BASIC, DFS, ADFS and any user/language ROMs all
    /// live in these slots and the OS pages them in as needed.
    ///
    /// This is a single contiguous-window <see cref="IMemoryDevice"/> with one
    /// <c>_activeBank</c> selector — NOT a multi-region Path C chip. Empty sockets
    /// read back as <c>0xFF</c> (open bus). Writes to a ROM slot are dropped: on the B+ the
    /// ROMs are off in write cycles (Acorn BBC Microcomputer Service Manual, October 1985, IC40).
    ///
    /// <para><b>Sideways RAM.</b> A slot can instead be backed by writable RAM (call
    /// <see cref="MarkBankAsRam"/>). Selecting a RAM slot via ROMSEL makes
    /// <c>$8000-$BFFF</c> writable — this is how the Model B+ 128K (RAM in banks 0, 1,
    /// 12, 13 — Acorn Application Note 030) and the Master sideways RAM work, and what
    /// <c>*SRLOAD</c> / <c>*SRWRITE</c> target. RAM contents persist across a soft
    /// reset (the OS only re-scans them; it never clears them).</para>
    /// </remarks>
    // A part of the memory map, not one chip: no maker, part number or year is stated.
    // 16 slots: "Up to 16 paged ROMS are therefore catered for, 4 of which are on the main circuit board" (The Advanced User
    // Guide for the BBC Micro, chapter 21, page 395). On the B+ the data lines D0 to D3 of a write to &FE30 are held in the
    // latch IC45, and the board has five sockets (IC35, 44, 57, 62 and 68) for ROMs of 8, 16 or 32 KB: Acorn BBC
    // Microcomputer Service Manual, October 1985, sections 5.1 and 5.4.1.
    [Chip(0,
        Name = "Sideways ROM sockets $8000-$BFFF",
        Description = "The 16 paged ROM and RAM slots of 16 KB that share the addresses $8000-$BFFF; the low four bits of ROMSEL ($FE30) pick the one that is seen.")]
    public sealed class SidewaysRomBank : ChipBase, IMemoryDevice
    {
        /// <summary>Number of logical sideways ROM sockets.</summary>
        public const int SlotCount = 16;

        /// <summary>Base address of the paged ROM window.</summary>
        public const uint WindowStart = 0x8000;

        /// <summary>Top address (inclusive) of the paged ROM window.</summary>
        public const uint WindowEnd = 0xBFFF;

        /// <summary>Size of one ROM image / the window (16 KB).</summary>
        public const int BankSize = 0x4000;

        // 16 banks of up to 16 KB. A null entry is an empty socket (reads 0xFF).
        private readonly byte[]?[] _banks = new byte[SlotCount][];
        // Per-slot writable flag — true when the slot is sideways RAM (writes land in
        // the bank) rather than ROM (writes dropped). Set by MarkBankAsRam.
        private readonly bool[] _writable = new bool[SlotCount];
        private int _activeBank;
        private ushort _memoryType;

        /// <summary>Construct the sideways-ROM window with all 16 sockets empty.</summary>
        /// <param name="name">Diagnostic name for logging / UI.</param>
        public SidewaysRomBank(string name = "SidewaysROM")
        {
            Name = name;
        }

        /// <summary>The slot currently paged into the <c>$8000-$BFFF</c> window (0..15).</summary>
        public int ActiveBank => _activeBank;

        /// <summary>True when the given slot holds a ROM image or RAM (false = empty socket).</summary>
        /// <param name="slot">Socket number 0..15.</param>
        public bool IsSlotOccupied(int slot) => slot >= 0 && slot < SlotCount && _banks[slot] != null;

        /// <summary>True when the given slot is writable sideways RAM (vs a read-only ROM or empty socket).</summary>
        /// <param name="slot">Socket number 0..15.</param>
        public bool IsSlotRam(int slot) => slot >= 0 && slot < SlotCount && _writable[slot];

        /// <summary>
        /// Turn a socket into 16 KB of writable sideways RAM (zero-filled). Selecting
        /// it via ROMSEL makes <c>$8000-$BFFF</c> read/write that bank — the Model B+
        /// 128K / Master sideways-RAM banks and the <c>*SRLOAD</c> target.
        /// </summary>
        /// <param name="slot">Socket number 0..15.</param>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="slot"/> is not 0..15.</exception>
        public void MarkBankAsRam(int slot)
        {
            if (slot < 0 || slot >= SlotCount)
                throw new ArgumentOutOfRangeException(nameof(slot), slot, "Sideways RAM slot must be 0..15.");
            _banks[slot] = new byte[BankSize];
            _writable[slot] = true;
        }

        /// <summary>
        /// Load a 16 KB ROM image into one of the 16 sockets. Passing
        /// <c>null</c> empties the socket.
        /// </summary>
        /// <param name="slot">Socket number 0..15.</param>
        /// <param name="image">Exactly 16 KB of ROM data, or <c>null</c> to clear the socket.</param>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="slot"/> is not 0..15.</exception>
        /// <exception cref="ArgumentException">Thrown when <paramref name="image"/> is non-null and not exactly 16 KB.</exception>
        public void LoadBank(int slot, byte[]? image)
        {
            if (slot < 0 || slot >= SlotCount)
                throw new ArgumentOutOfRangeException(nameof(slot), slot, "Sideways ROM slot must be 0..15.");
            if (image != null && image.Length != BankSize)
                throw new ArgumentException($"Sideways ROM image must be exactly {BankSize} bytes (got {image.Length}).", nameof(image));
            _banks[slot] = image;
            _writable[slot] = false;   // a loaded image is read-only ROM (clears any prior RAM flag)
        }

        /// <summary>
        /// Select the active sideways slot — driven by writes to ROMSEL (<c>$FE30</c>).
        /// Only the low 4 bits select the bank.
        /// </summary>
        /// <param name="slot">The ROMSEL value; masked to the low 4 bits.</param>
        public void SetActiveBank(int slot)
        {
            _activeBank = slot & 0x0F;
        }

        // ── ChipBase ─────────────────────────────────────────────────────────────

        /// <inheritdoc/>
        public override void Reset()
        {
            // The OS selects the language ROM after init; power-on selects slot 0.
            _activeBank = 0;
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
            byte[]? bank = _banks[_activeBank];
            if (bank == null) return 0xFF;             // empty socket = open bus
            return bank[(address - WindowStart) & 0x3FFF];
        }

        /// <inheritdoc/>
        /// <remarks>
        /// A read of this part changes nothing, so the debug read gives what the real read gives.
        /// </remarks>
        public override byte PeekByte(uint address) => ReadByte(address);

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            // A write reaches the active bank only when it is sideways RAM; writes to a
            // ROM slot (or an empty socket) are silently discarded, as on real hardware.
            byte[]? bank = _banks[_activeBank];
            if (bank != null && _writable[_activeBank])
                bank[(address - WindowStart) & 0x3FFF] = value;
        }
    }
}
