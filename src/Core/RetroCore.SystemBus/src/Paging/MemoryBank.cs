//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Chips;

namespace RetroCore.SystemBus.Paging
{
    /// <summary>
    /// What a <see cref="MemoryBank"/> resolves to when it is the active bank
    /// of a <see cref="PageRegion"/>.
    /// </summary>
    /// <remarks>
    /// The Dragon64 SAM model only ever needed <see cref="Rom"/> banks (a bank
    /// either covers the address with a ROM body or it does not cover it at all,
    /// so a non-covering bank already falls through to base RAM). The C128 MMU
    /// adds the case where the SAME address range must explicitly toggle between
    /// a ROM body and the RAM underneath (BASIC-LO at $4000-$7FFF is either the
    /// 16 KB BASIC ROM or the 16 KB of RAM behind it, selected live by MMU
    /// configuration-register bit 1). A <see cref="Transparent"/> bank covers
    /// the address — so the region answers <see cref="PageRegion.CoversAddress"/>
    /// — but yields on access, letting the priority-1 base RAM serve the byte.
    /// </remarks>
    public enum BankKind
    {
        /// <summary>The bank's <see cref="MemoryBank.Device"/> serves the byte (the historical ROM-overlay behaviour).</summary>
        Rom = 0,

        /// <summary>The bank covers the address but yields on access, so the priority-1 base RAM answers (RAM-or-ROM toggling).</summary>
        Transparent = 1
    }

    /// <summary>
    /// Per-bank address mapping — ties a CPU address range to a ROM-data
    /// offset. Example: Dragon64 vector mirror maps CPU $FFF0-$FFFF to ROM
    /// offset $3FF0 even when the main ROM body is at $8000-$BFFF mapped to
    /// offset $0000. A bank can own multiple mappings.
    /// </summary>
    public class BankAddressMapping
    {
        /// <summary>First CPU address covered by the mapping (inclusive).</summary>
        public uint CpuStartAddress { get; }

        /// <summary>Last CPU address covered by the mapping (inclusive).</summary>
        public uint CpuEndAddress { get; }

        /// <summary>Offset into the ROM data array that <see cref="CpuStartAddress"/> maps to.</summary>
        public uint RomOffset { get; }

        /// <summary>Construct a mapping.</summary>
        public BankAddressMapping(uint cpuStart, uint cpuEnd, uint romOffset = 0)
        {
            CpuStartAddress = cpuStart;
            CpuEndAddress = cpuEnd;
            RomOffset = romOffset;
        }

        /// <summary>True when <paramref name="address"/> falls inside the mapping.</summary>
        public bool ContainsAddress(uint address) => address >= CpuStartAddress && address <= CpuEndAddress;

        /// <summary>Compute the ROM byte offset for a CPU address within this mapping.</summary>
        public uint GetRomOffset(uint cpuAddress) => RomOffset + (cpuAddress - CpuStartAddress);
    }

    /// <summary>
    /// A single bank inside a <see cref="PageRegion"/>. Holds the ROM/RAM
    /// device and the address mappings that describe where the bank is
    /// visible on the CPU bus. Supports Dragon64-style vector mirroring
    /// where one bank appears at multiple non-contiguous CPU ranges that
    /// each land on different ROM offsets.
    /// </summary>
    public class MemoryBank
    {
        /// <summary>Unique identifier — matched against <see cref="IBankController.GetActiveBankForRegion"/>.</summary>
        public int BankID { get; }

        /// <summary>Human-readable name ("32K_Mode", "64K_Mode", etc.).</summary>
        public string Name { get; }

        /// <summary>Backing memory device — typically a <see cref="BankableROM"/>.</summary>
        public IMemoryDevice? Device { get; }

        /// <summary>CPU↔ROM mappings owned by this bank.</summary>
        public List<BankAddressMapping> Mappings { get; }

        /// <summary>Priority relative to other banks at the same address — higher wins.</summary>
        public int Priority { get; }

        /// <summary>
        /// Whether this bank serves its <see cref="Device"/> (<see cref="BankKind.Rom"/>)
        /// or covers the address but yields to base RAM (<see cref="BankKind.Transparent"/>).
        /// </summary>
        public BankKind Kind { get; }

        /// <summary>Construct a ROM bank (the historical default).</summary>
        public MemoryBank(int bankID, string name, IMemoryDevice? device, int priority = 2)
            : this(bankID, name, device, BankKind.Rom, priority)
        {
        }

        /// <summary>Construct a bank of an explicit <paramref name="kind"/>.</summary>
        /// <param name="bankID">Bank identifier matched against the controller.</param>
        /// <param name="name">Human-readable name.</param>
        /// <param name="device">Backing device (ignored for <see cref="BankKind.Transparent"/>).</param>
        /// <param name="kind">Whether the bank serves its device or yields to base RAM.</param>
        /// <param name="priority">Priority relative to other banks at the same address.</param>
        public MemoryBank(int bankID, string name, IMemoryDevice? device, BankKind kind, int priority = 2)
        {
            BankID = bankID;
            Name = name;
            Device = device;
            Kind = kind;
            Priority = priority;
            Mappings = new List<BankAddressMapping>();
        }

        /// <summary>Add an address mapping to this bank.</summary>
        public void AddMapping(uint cpuStart, uint cpuEnd, uint romOffset = 0) => Mappings.Add(new BankAddressMapping(cpuStart, cpuEnd, romOffset));

        /// <summary>True when any mapping covers <paramref name="address"/>.</summary>
        public bool CoversAddress(uint address)
        {
            for (int i = 0; i < Mappings.Count; i++)
            {
                if (Mappings[i].ContainsAddress(address)) return true;
            }
            return false;
        }

        /// <summary>Find the mapping that covers <paramref name="address"/>, or null.</summary>
        public BankAddressMapping? FindMapping(uint address)
        {
            for (int i = 0; i < Mappings.Count; i++)
            {
                if (Mappings[i].ContainsAddress(address)) return Mappings[i];
            }
            return null;
        }
    }
}
