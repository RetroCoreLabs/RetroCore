//
// SPDX-License-Identifier: MIT AND BSD-3-Clause
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Ported, and changed since, from MAME:
//   https://github.com/mamedev/mame/blob/master/src/mame/apple/maciici.cpp
//   license:BSD-3-Clause, copyright-holders:R. Belmont
// The licence text is in THIRD-PARTY-NOTICES.txt of this package.
//

using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Apple.SCSI;

namespace RetroCore.Machines.MacIIci
{
    /// <summary>
    /// Pseudo-DMA window over the on-board <see cref="MacScsiController"/>. Mac IIci maps the
    /// SCSI card's pseudo-DMA byte port at two byte-aligned address windows
    /// (<c>$50006000-$50007FFF</c> and <c>$50012000-$50013FFF</c>) per MAME
    /// <c>maciici.cpp:413,415</c>. Any byte access in either window drives a single pseudo-DMA byte
    /// through the card — the address itself is don't-care beyond range matching.
    /// </summary>
    /// <remarks>
    /// This mirrors the legacy <c>MacSCSI</c> behaviour where
    /// <c>read_wrapper(pseudo_dma:true, reg:6)</c> handled both windows. The access routes through
    /// <see cref="MacScsiController.PseudoDmaReadByte"/> / <see cref="MacScsiController.PseudoDmaWriteByte"/>
    /// rather than the raw chip <c>dma_r</c>/<c>dma_w</c>, because the IIci has no real DMA
    /// controller: each host access must stall (pumping the chip AND the SCSI bus) until the chip
    /// has a byte ready, exactly as MAME's <c>mac_scsi_helper_device</c> halts the CPU. The chip
    /// alone cannot advance a target, so the card (which owns both chip and bus) does the pumping.
    /// </remarks>
    // Board logic, not a chip with a part number: no maker, part number or year is stated.
    // The two ranges: Guide to the Macintosh Family Hardware, second edition, figure 3-8 (page 142), "SCSI (pseudo-DMA with
    // DRQ)" from $5000 6000 and "SCSI (pseudo-DMA, no DRQ)" from $5001 2000, each up to the next line of the map, $2000
    // bytes on.
    [Chip(0,
        Name = "SCSI pseudo-DMA window",
        Description = "The two address ranges of the Macintosh IIci, $50006000-$50007FFF and $50012000-$50013FFF, where every byte access moves one data byte to or from the SCSI chip.")]
    internal sealed class ScsiDrqWindow : IMemoryDevice
    {
        readonly MacScsiController _controller;
        readonly uint _start;
        readonly uint _end;
        readonly string _name;
        ushort _memoryType;

        // NCR 5380, read address 6: Input Data Register, which holds the byte of a DMA receive.
        const byte InputDataRegister = 6;

        public ScsiDrqWindow(MacScsiController controller, uint start, uint end, string name)
        {
            _controller = controller;
            _start = start;
            _end = end;
            _name = name;
        }

        public string Name => _name;
        public string ChipType => "ScsiDrqWindow";
        public bool IsEnabled { get; set; } = true;
        public void Reset() { /* no state of our own */ }

        public uint StartAddress => _start;
        public uint EndAddress => _end;
        public uint Size => _end - _start + 1;
        public bool IsMappedAddress(uint address) => address >= _start && address <= _end;
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        // Route through the controller card's SYNCHRONOUS pseudo-DMA helpers, not the raw chip
        // dma_r/dma_w. The IIci has no real DMA controller — it maps this window straight onto the
        // SCSI card — so each host access must stall until the chip has a byte ready (DRQ), exactly
        // as MAME's mac_scsi_helper_device halts the CPU. The card pumps BOTH the chip and the SCSI
        // bus while it waits, because the chip alone cannot advance a target. Calling the chip's
        // dma_r/dma_w directly (no bus clocking) raced the per-byte REQ/ACK latch and returned all
        // zeros (the IIci boot DDR read came back empty and the SCSI disk was rejected).
        public byte ReadByte(uint address) => _controller.PseudoDmaReadByte();

        /// <summary>
        /// Reads a byte for a debugger: the byte in the chip's Input Data register, with no wait, no
        /// clock given to the bus and the DMA request left up.
        /// </summary>
        /// <param name="address">
        /// The bus address.
        /// </param>
        /// <returns>
        /// The byte the chip holds.
        /// </returns>
        public byte PeekByte(uint address) => _controller.Ncr.ReadRegister(InputDataRegister, peek: true);

        public void WriteByte(uint address, byte value) => _controller.PseudoDmaWriteByte(value);
    }
}
