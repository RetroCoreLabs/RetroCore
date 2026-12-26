//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;
using RetroCore.Chips.WesternDigital.Floppy.FD179X;

namespace RetroCore.Devices.IEC.Lle
{
    /// <summary>
    /// Memory-mapped decode window that seats the drive's WD1770 FDC (a port-style
    /// <see cref="WD17XXFDC"/> / <see cref="IIODevice"/>) onto the 1571's 6502 memory
    /// bus at $2000-$2FFF.
    /// </summary>
    /// <remarks>
    /// <para>On the real 1571 the WD1770 is address-decoded into the whole $2000-$2FFF
    /// page but only its two low address lines (A0/A1) reach the chip, so the four
    /// registers (STATUS/COMMAND, TRACK, SECTOR, DATA) mirror every 4 bytes across the
    /// entire window. This is the clean-room-verified behaviour of the reference 1571
    /// drive memory map, where the FDC read/store handler owns pages $20-$2F and masks
    /// the register select to 2 bits — cited behaviourally, never copied.</para>
    ///
    /// <para><see cref="WD17XXFDC"/> is an <see cref="IIODevice"/> (port-addressed with a
    /// 4-register range), but the 1571 drive CPU is a 6502 with memory-mapped I/O, and
    /// <c>MachineBuilder.Chip</c> only installs a chip on the memory mapper when it is an
    /// <see cref="IMemoryDevice"/>. This tiny adapter bridges the two: it presents an
    /// <see cref="IMemoryDevice"/> face over the window and forwards each access to the
    /// wrapped FDC's <see cref="WD17XXFDC.ReadPort"/> / <see cref="WD17XXFDC.WritePort"/>
    /// (and side-effect-free <see cref="WD17XXFDC.PeekPort"/> for debug peeks), masking the
    /// address to the FDC's four registers.</para>
    ///
    /// <para>The wrapped FDC still owns all real behaviour (command execution, the BUSY
    /// pulse that the 1571 ROM polls at $2000, timing). This class does NOT schedule the
    /// FDC — the drive registers the FDC directly on its <c>DeviceScheduler</c> so the
    /// Accurate-timing BUSY completion advances with emulated time.</para>
    /// </remarks>
    internal sealed class Wd1770MemoryWindow : ChipBase, IMemoryDevice
    {
        /// <summary>First address of the WD1770 decode window on the drive bus.</summary>
        private const uint WindowBase = 0x2000;

        /// <summary>Last address of the WD1770 decode window (mirrors every 4 bytes).</summary>
        private const uint WindowEnd = 0x2FFF;

        /// <summary>Low-address mask selecting one of the four WD1770 registers (A0/A1).</summary>
        private const uint RegisterMask = 0x0003;

        /// <summary>The wrapped floppy controller doing the real work.</summary>
        private readonly WD17XXFDC _fdc;

        /// <summary>
        /// Wrap a WD1770 FDC and expose it as a memory-mapped window at $2000-$2FFF.
        /// </summary>
        /// <param name="fdc">The floppy controller (constructed with its four registers based at $2000).</param>
        /// <param name="name">Instance name for diagnostics.</param>
        public Wd1770MemoryWindow(WD17XXFDC fdc, string name)
        {
            _fdc = fdc;
            Name = name;
        }

        /// <inheritdoc/>
        public uint StartAddress => WindowBase;

        /// <inheritdoc/>
        public uint EndAddress => WindowEnd;

        /// <inheritdoc/>
        public uint Size => WindowEnd - WindowBase + 1;

        /// <inheritdoc/>
        public ushort MemoryType { get; set; }

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address >= WindowBase && address <= WindowEnd;

        /// <summary>Reset forwards to the wrapped controller.</summary>
        public override void Reset() => _fdc.Reset();

        /// <inheritdoc/>
        public byte ReadByte(uint address) => _fdc.ReadPort(WindowBase | (address & RegisterMask));

        /// <inheritdoc/>
        public byte PeekByte(uint address) => _fdc.PeekPort(WindowBase | (address & RegisterMask));

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value) => _fdc.WritePort(WindowBase | (address & RegisterMask), value);
    }
}
