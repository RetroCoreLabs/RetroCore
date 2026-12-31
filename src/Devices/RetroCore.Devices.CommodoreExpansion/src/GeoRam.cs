//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Chips;
using RetroCore.Machines.Base;
using RetroCore.Machines.Base.Expansion;

namespace RetroCore.Devices.CommodoreExpansion
{
    /// <summary>
    /// A geoRAM: 512 KB of RAM (1 MB or 2 MB as upgrades) the processor sees 256 bytes at a
    /// time through a window at <c>$DE00-$DEFF</c>. Two registers pick the 256 bytes shown.
    /// </summary>
    /// <remarks>
    /// Source for the rules, unless a rule says otherwise: the C64-Wiki page "GeoRAM"
    /// (www.c64-wiki.com/wiki/GeoRAM), called WIKI below:
    ///  - "It uses the registers at $dffe and $dfff to determine what part of the geoRAM memory
    ///    should be mapped to $de00-$deff."
    ///  - "The register at $dfff selects which 16k block to map, and $dffe selects a 256-byte
    ///    page in that block. ... the value in $dffe ranges from 0-63."
    ///  - Blocks by size: 512 KB 0-31, 1024 KB 0-63, 2048 KB 0-127.
    ///  - "The two registers are write-only. Attempting to read them will only return random
    ///    values."
    ///
    /// Not on that page, so marked where used:
    ///  - OTHER: not measured.
    ///  - OUR CHOICE: no source found; the value was picked.
    ///
    /// The unit moves no memory by itself and has no interrupt, so it never uses the port's RAM
    /// calls or its IRQ line.
    /// </remarks>
    [Chip(0,
        Name = "geoRAM",
        Description = "RAM of 512 KB to 2 MB, seen 256 bytes at a time at $DE00",
        PartNumber = "geoRAM")]
    [ChipIndirectRegisterMap(typeof(GeoRamRegister))]
    public sealed class GeoRam : CommodoreExpansionRam, IIndirectRegisterFile
    {
        // ── Fields ──

        // Block numbers run 0.._blockMask; the sizes are powers of two, so a mask does it.
        private readonly int _blockMask;

        private int _page;
        private int _block;

        // ── Constants ──

        /// <summary>First address of the 256-byte window.</summary>
        public const uint WindowBase = 0xDE00;

        /// <summary>The register that picks the 256-byte page inside the 16 KB block (write only).</summary>
        public const uint PageRegister = 0xDFFE;

        /// <summary>The register that picks the 16 KB block (write only).</summary>
        public const uint BlockRegister = 0xDFFF;

        /// <summary>The size of the first geoRAM, in KB.</summary>
        public const int DefaultSizeKb = 512;

        /// <summary>Bytes in one block picked by <see cref="BlockRegister"/>.</summary>
        public const int BlockBytes = 16 * 1024;

        /// <summary>Bytes in one page picked by <see cref="PageRegister"/>.</summary>
        public const int PageBytes = 256;

        // WIKI: 64 pages of 256 bytes in a 16 KB block. OTHER: the two upper bits of the page
        // register and the block register bits above the size are ignored, so a number that is
        // too big lands on a page or block that exists.
        private const int PageMask = 0x3F;

        // ── Constructors ──

        /// <summary>Makes a geoRAM with its RAM cleared and both registers 0.</summary>
        /// <param name="sizeKb">The RAM fitted: 512, 1024 or 2048 KB.</param>
        /// <exception cref="ArgumentOutOfRangeException">Thrown for any other size.</exception>
        public GeoRam(int sizeKb = DefaultSizeKb)
            : base(CheckedSizeKb(sizeKb) * 1024)
        {
            _blockMask = (MemorySize / BlockBytes) - 1;
        }

        // ── Properties ──

        /// <inheritdoc/>
        public override string Name => "geoRAM " + (MemorySize / 1024) + " KB";

        /// <summary>The page number last written to <see cref="PageRegister"/>, as the unit uses it (0-63).</summary>
        public int Page => _page;

        /// <summary>The block number last written to <see cref="BlockRegister"/>, as the unit uses it.</summary>
        public int Block => _block;

        #region ICommodoreExpansionDevice

        /// <inheritdoc/>
        /// <remarks>
        /// <c>$DE00-$DEFF</c> reads the selected page. Everything in <c>$DF00-$DFFF</c> reads
        /// <c>$FF</c>, the two registers too. OUR CHOICE: WIKI says a read of the registers gives
        /// "random values"; <c>$FF</c> is what the empty port reads.
        /// </remarks>
        public override byte ReadIo(uint address)
        {
            if ((address & 0xFF00) == WindowBase)
            {
                return MemoryArray[WindowIndex(address)];
            }
            return CommodoreExpansionIo.OpenBus;
        }

        /// <inheritdoc/>
        /// <remarks>A read changes nothing in the unit.</remarks>
        public override byte PeekIo(uint address) => ReadIo(address);

        /// <inheritdoc/>
        /// <remarks>
        /// Only <c>$DFFE</c> and <c>$DFFF</c> are taken as the registers. Whether a real unit
        /// answers other addresses in <c>$DF00-$DFFD</c> as copies of them is unknown (OTHER
        /// says it copies them through part of the area); programs use the two addresses WIKI
        /// names.
        /// </remarks>
        public override void WriteIo(uint address, byte value)
        {
            if ((address & 0xFF00) == WindowBase)
            {
                MemoryArray[WindowIndex(address)] = value;
            }
            else if (address == PageRegister)
            {
                _page = value & PageMask;
            }
            else if (address == BlockRegister)
            {
                _block = value & _blockMask;
            }
        }

        /// <inheritdoc/>
        /// <remarks>The unit does not listen to <c>$FF00</c>.</remarks>
        public override void FF00Written(byte value)
        {
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Both registers go to 0; the RAM keeps its content. OUR CHOICE (OTHER does the same):
        /// whether the reset line reaches the registers of a real unit is unknown.
        /// </remarks>
        public override void Reset()
        {
            _page = 0;
            _block = 0;
        }

        #endregion

        // ── Public methods ──

        /// <summary>Says whether a geoRAM of this size can be made.</summary>
        /// <param name="sizeKb">The size in KB.</param>
        /// <returns><see langword="true"/> for 512, 1024 and 2048.</returns>
        public static bool IsValidSizeKb(int sizeKb)
        {
            return sizeKb == 512 || sizeKb == 1024 || sizeKb == 2048;
        }

        // ── Protected methods ──

        /// <inheritdoc/>
        protected override void DescribeRegisters(List<CartridgeDetail> details)
        {
            details.Add(new CartridgeDetail("Blocks", (_blockMask + 1) + " of 16 KB"));
            details.Add(new CartridgeDetail("Window", "$DE00-$DEFF"));
            details.Add(new CartridgeDetail("Registers", "$DFFE (page), $DFFF (block)"));
        }

        /// <inheritdoc/>
        /// <remarks>
        /// A program cannot read the two registers back; this gives the numbers the unit holds.
        /// </remarks>
        public byte PeekIndirectRegister(int channel, int registerIndex)
            => (GeoRamRegister)registerIndex == GeoRamRegister.Page ? (byte)_page : (byte)_block;

        // ── Private methods ──

        private static int CheckedSizeKb(int sizeKb)
        {
            if (!IsValidSizeKb(sizeKb))
            {
                throw new ArgumentOutOfRangeException(nameof(sizeKb), sizeKb, "A geoRAM holds 512, 1024 or 2048 KB.");
            }
            return sizeKb;
        }

        private int WindowIndex(uint address)
        {
            return (_block * BlockBytes) + (_page * PageBytes) + (int)(address & 0xFF);
        }
    }
}
