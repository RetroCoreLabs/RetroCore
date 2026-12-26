//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions
{
    /// <summary>What kind of thing answers at a range of the memory map.</summary>
    public enum MemoryRegionKind
    {
        /// <summary>Plain read/write memory on the bus's fast path.</summary>
        Ram,

        /// <summary>Read-only memory on the bus's fast path; writes are dropped.</summary>
        Rom,

        /// <summary>
        /// A runtime-toggleable region that shadows whatever is under it while enabled (a boot ROM
        /// that disappears after start-up, a language card, a cartridge window).
        /// </summary>
        Overlay,

        /// <summary>A memory-mapped chip or decoder on the bus's device path.</summary>
        Device,
    }

    /// <summary>
    /// One entry of a bus's memory map as reported by <see cref="ISystemBus.GetMemoryRegions"/>:
    /// where it is, what it is, and whether it is live right now. Built for the host's Memory Map
    /// window and for diagnostics, so no tool has to reach into the bus's internals to learn what
    /// the machine's address space looks like.
    /// </summary>
    public readonly struct MemoryRegionInfo
    {
        /// <summary>
        /// Build one entry.
        /// </summary>
        /// <param name="name">Diagnostic name the region was installed with.</param>
        /// <param name="startAddress">First address, inclusive.</param>
        /// <param name="endAddress">Last address, inclusive.</param>
        /// <param name="kind">What answers here.</param>
        /// <param name="isReadOnly">True when writes are dropped.</param>
        /// <param name="isEnabled">True when the region takes part in bus access right now.</param>
        /// <param name="backingBytes">Bytes of storage behind the region, or 0 when not known (a device).</param>
        /// <param name="spaceName">Memory space the region lives in on an MMU machine, or null on a flat bus.</param>
        public MemoryRegionInfo(
            string name,
            uint startAddress,
            uint endAddress,
            MemoryRegionKind kind,
            bool isReadOnly,
            bool isEnabled,
            long backingBytes,
            string? spaceName)
        {
            Name = name ?? string.Empty;
            StartAddress = startAddress;
            EndAddress = endAddress;
            Kind = kind;
            IsReadOnly = isReadOnly;
            IsEnabled = isEnabled;
            BackingBytes = backingBytes;
            SpaceName = spaceName;
        }

        /// <summary>Diagnostic name the region was installed with ("RAM", "KERNAL", "BootRom", a chip name).</summary>
        public string Name { get; }

        /// <summary>First address, inclusive.</summary>
        public uint StartAddress { get; }

        /// <summary>Last address, inclusive.</summary>
        public uint EndAddress { get; }

        /// <summary>What answers in this range.</summary>
        public MemoryRegionKind Kind { get; }

        /// <summary>True when writes into the range are dropped.</summary>
        public bool IsReadOnly { get; }

        /// <summary>
        /// True when the region takes part in bus access right now. Always true for fast RAM and
        /// ROM; follows the enable flag for overlays and devices.
        /// </summary>
        public bool IsEnabled { get; }

        /// <summary>Bytes of storage behind the region, or 0 when not known (a device decodes its own).</summary>
        public long BackingBytes { get; }

        /// <summary>Memory space the region lives in on an MMU machine, or null on a flat bus.</summary>
        public string? SpaceName { get; }

        /// <summary>Addresses covered: end minus start plus one.</summary>
        public ulong Span
        {
            get { return (ulong)EndAddress - StartAddress + 1; }
        }

        /// <summary>
        /// True when the storage is smaller than the range, so the contents repeat across it (an
        /// 8 KB ROM in a 64 KB window). False when the size is not known.
        /// </summary>
        public bool IsMirrored
        {
            get { return BackingBytes > 0 && (ulong)BackingBytes < Span; }
        }
    }
}
