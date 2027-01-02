//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;
using RetroCore.Chips.Sun;

namespace RetroCore.Machines.Sun3.Devices
{
    /// <summary>
    /// The boot PROM as a program sees it through the MMU, in the on-board I/O space.
    /// </summary>
    /// <remarks>
    /// The Sun-3 has one PROM and two ways to it. In boot state the processor fetches from it
    /// without the MMU; later it is read as an I/O device at <c>0x100000</c>.
    /// Sun-3 Architecture Manual 2.0, section 5.8, on the second way: the virtual address is used
    /// directly to address the PROM, and the address bits 15 to 13 that come out of the MMU are
    /// ignored. A page is 8 KB, so bits 12 to 0 are the same before and after the MMU, and only
    /// bits 15 to 13 differ. They are taken here from the address the MMU translated last, which
    /// is the one of the access being made.
    /// The PROM cannot be written: a write ends normally and changes nothing.
    /// </remarks>
    [Chip(0,
        Name = "Sun-3 OBIO PROM Mirror",
        Description = "Sun-3 read-only PROM alias at OBIO 0x100000, indexed by the last translated virtual address",
        Manufacturer = "Sun Microsystems",
        PartNumber = "Sun-3 OBIO PROM alias")]
    public sealed class Sun3ObioPromMirror : ChipBase, IMemoryDevice
    {
        private readonly byte[] _prom;
        private readonly uint _size;
        private readonly Sun3MMU _mmu;

        /// <summary>
        /// The address of the PROM in the on-board I/O space (Architecture Manual 2.0, map of the
        /// I/O devices).
        /// </summary>
        public const uint MirrorBase = 0x0010_0000u;

        // The address bits below the page number, 8 KB a page (Architecture Manual 2.0, MMU).
        private const uint PageOffsetMask = 0x1FFF;

        // What an erased or missing part of a PROM reads.
        private const byte ErasedByte = 0xFF;

        /// <summary>
        /// Creates the second way to the PROM.
        /// </summary>
        /// <param name="promData">
        /// The bytes of the PROM. They are not copied.
        /// </param>
        /// <param name="promSize">
        /// The size of the PROM chip in bytes, a power of two.
        /// </param>
        /// <param name="mmu">
        /// The MMU, asked for the virtual address of the access.
        /// </param>
        /// <exception cref="ArgumentNullException">
        /// <paramref name="promData"/> or <paramref name="mmu"/> is null.
        /// </exception>
        public Sun3ObioPromMirror(byte[] promData, uint promSize, Sun3MMU mmu)
        {
            _prom = promData ?? throw new ArgumentNullException(nameof(promData));
            _mmu = mmu ?? throw new ArgumentNullException(nameof(mmu));
            _size = promSize;
            Name = "Sun-3 OBIO PROM Mirror";
        }

        /// <inheritdoc/>
        public uint StartAddress => MirrorBase;

        /// <inheritdoc/>
        public uint EndAddress => MirrorBase + _size - 1;

        /// <inheritdoc/>
        public uint Size => _size;

        /// <summary>
        /// The space number a bus with several address spaces files the PROM under.
        /// </summary>
        public ushort MemoryType { get; set; }

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address - MirrorBase < _size;

        /// <inheritdoc/>
        public byte ReadByte(uint address)
        {
            uint promAddress = (_mmu.LastTranslatedVA & ~PageOffsetMask) | (address & PageOffsetMask);
            promAddress &= _size - 1;
            return promAddress < (uint)_prom.Length ? _prom[promAddress] : ErasedByte;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// A read of this part changes nothing, so the debug read gives what the real read gives.
        /// </remarks>
        public override byte PeekByte(uint address) => ReadByte(address);

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            // The PROM has no write input.
        }

        /// <summary>
        /// Does nothing: a PROM has nothing a reset could change.
        /// </summary>
        public override void Reset()
        {
        }
    }
}
