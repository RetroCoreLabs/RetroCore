//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Apple.SCSI
{
    /// <summary>
    /// Address decoder for the compact Macintosh (Plus, SE) SCSI window at <c>$580000</c> to
    /// <c>$5FFFFF</c>: routes a host access either to one of the eight NCR5380 registers or to
    /// the pseudo-DMA data path on the <see cref="MacScsiController"/>.
    /// </summary>
    /// <remarks>
    /// <para><b>Hardware decode</b></para>
    /// The compact Mac has no DMA controller and no address decode inside the 5380, so the
    /// board glue does it:
    ///  - Address bits 4 to 6 select the register (sixteen bytes per register). The ROM's SCSI
    ///    Manager keeps two base pointers, <c>$580000</c> for reads and <c>$580001</c> for
    ///    writes, so a register read lands on an even byte and a register write on an odd byte.
    ///    Both reach the same register; bit 0 only picks the data lane on the 16-bit bus.
    ///  - Address bit 9 selects the pseudo-DMA data path. While the chip is in DMA mode the glue
    ///    holds the processor in wait states until the chip raises DRQ, then completes the
    ///    access with the chip's latched data byte. The controller card's synchronous pump is
    ///    the model of that wait. When the chip is not in DMA mode the access is an ordinary
    ///    register access, which for the usual <c>$580200</c> window is register 0, the current
    ///    SCSI data.
    /// </remarks>
    // Board logic, not a chip with a part number: no maker, part number or year is stated.
    // The window $580000-$5FFFFF, read at the even and written at the odd address: Guide to the Macintosh Family Hardware,
    // second edition, figure 3-2 (Macintosh Plus, page 124) and figure 3-3 (Macintosh SE, page 127).
    // Eight registers picked by address lines A6 to A4: the same book, page 121.
    // The pseudo-DMA path on address bit 9 is not in that book: it rests on the code.
    [Chip(0,
        Name = "SCSI address decoder",
        Description = "Board logic of the Macintosh Plus and SE at $580000-$5FFFFF: sends an access to one of the eight NCR 5380 registers or to the pseudo-DMA data path.")]
    public sealed class CompactMacScsiDecoder : IMemoryDevice
    {
        private const uint PseudoDmaSelect = 0x200;

        private readonly MacScsiController _controller;
        private readonly uint _start;
        private readonly uint _end;
        private readonly string _name;
        private ushort _memoryType;

        /// <summary>
        /// Create the decoder for one SCSI window.
        /// </summary>
        /// <param name="controller">
        /// The controller card holding the NCR5380 host adapter and the bus it drives.
        /// </param>
        /// <param name="start">
        /// First address of the window.
        /// </param>
        /// <param name="end">
        /// Last address of the window.
        /// </param>
        /// <param name="name">
        /// Display name for bus maps and the chip browser.
        /// </param>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="controller"/> is null.
        /// </exception>
        public CompactMacScsiDecoder(MacScsiController controller, uint start, uint end, string name)
        {
            _controller = controller ?? throw new ArgumentNullException(nameof(controller));
            _start = start;
            _end = end;
            _name = name;
        }

        /// <inheritdoc/>
        public string Name => _name;

        /// <inheritdoc/>
        public string ChipType => "CompactMacScsiDecoder";

        /// <inheritdoc/>
        public bool IsEnabled { get; set; } = true;

        /// <inheritdoc/>
        public uint StartAddress => _start;

        /// <inheritdoc/>
        public uint EndAddress => _end;

        /// <inheritdoc/>
        public uint Size => _end - _start + 1;

        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        /// <inheritdoc/>
        public void Reset()
        {
            // The decoder is pure glue and keeps no state of its own.
        }

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address >= _start && address <= _end;

        /// <inheritdoc/>
        public byte ReadByte(uint address)
        {
            if (IsPseudoDma(address))
            {
                return _controller.PseudoDmaReadByte();
            }
            return _controller.Ncr.ReadRegister(RegisterOf(address), peek: false);
        }

        /// <inheritdoc/>
        public byte PeekByte(uint address)
        {
            // A debugger peek must not consume a DMA byte or clear an interrupt.
            return _controller.Ncr.ReadRegister(RegisterOf(address), peek: true);
        }

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            if (IsPseudoDma(address))
            {
                _controller.PseudoDmaWriteByte(value);
                return;
            }
            _controller.Ncr.WriteRegister(RegisterOf(address), value);
        }

        private bool IsPseudoDma(uint address)
        {
            return ((address - _start) & PseudoDmaSelect) != 0 && _controller.Ncr.IsDmaModeActive;
        }

        private byte RegisterOf(uint address)
        {
            return (byte)(((address - _start) >> 4) & 0x7);
        }
    }
}
