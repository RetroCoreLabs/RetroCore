//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;
using RetroCore.Chips.Nec.Floppy.UPD765;

namespace RetroCore.Machines.ZXSpectrum.IO
{
    /// <summary>
    /// The two ports of the disk controller of the ZX Spectrum +3: <c>$2FFD</c>, the main status register of the
    /// uPD765A, and <c>$3FFD</c>, its data register.
    /// </summary>
    /// <remarks>
    /// <para><b>Source</b></para>
    /// "ZX Spectrum +3" manual (Amstrad), chapter 8, part 23: "Port address 2FFDh (12285) can be used to read the disk
    /// controller (uPD765A) chip's main status register"; "Port address 3FFDh (16381) is the disk controller's data
    /// register. This can be both read from and written to". The chip has one address line, A0: 0 picks the main
    /// status register, 1 the data register (uPD765 data sheet, NEC, December 1978).
    /// <para><b>Not in the documents</b></para>
    /// Which address lines pick the two ports. Taken as the rule the FAQ gives for <c>$1FFD</c> (bit 1 clear, the top
    /// bits as in the address): bit 1 clear, bits 15 and 14 clear, bit 13 set; bit 12 is the A0 of the chip.
    /// <para><b>Writes to <c>$2FFD</c></b></para>
    /// The main status register cannot be written (the data sheet calls it "Illegal"); the write goes nowhere.
    /// </remarks>
    // The port decoding is in the gate array; the chip behind the ports is the uPD765A. No year of its own.
    [Chip(0,
        Name = "Spectrum +3 disk ports",
        Description = "Ports $2FFD and $3FFD of the ZX Spectrum +3: the main status register and the data register of its uPD765A disk controller",
        Manufacturer = "Amstrad")]
    public sealed class SpectrumPlus3DiskPort : ChipBase, IIODevice
    {
        // Bit 12 of the port address is the A0 of the controller.
        private const uint DataRegisterBit = 0x1000;

        private readonly UPD765FDC _controller;

        /// <summary>
        /// Makes the two ports.
        /// </summary>
        /// <param name="controller">
        /// The disk controller behind the ports.
        /// </param>
        /// <param name="name">
        /// Name of the device on the bus.
        /// </param>
        public SpectrumPlus3DiskPort(UPD765FDC controller, string name = "ZXPlus3-Disk")
        {
            _controller = controller;
            Name = name;
        }

        /// <inheritdoc/>
        public uint StartPort => 0x0000;

        /// <inheritdoc/>
        public uint EndPort => 0xFFFF;

        /// <inheritdoc/>
        /// <remarks>
        /// The ports keep nothing themselves; the machine resets the controller behind them.
        /// </remarks>
        public override void Reset()
        {
        }

        /// <summary>
        /// Says whether a port address is one of the two ports: bit 1 clear, bits 15 and 14 clear, bit 13 set.
        /// </summary>
        /// <param name="port">
        /// The port address.
        /// </param>
        /// <returns>
        /// True for <c>$2FFD</c>, <c>$3FFD</c> and the other addresses of that pattern.
        /// </returns>
        public bool IsMappedPort(uint port) => (port & 0xE002) == 0x2000;

        /// <summary>
        /// Reads the main status register (<c>$2FFD</c>) or the data register (<c>$3FFD</c>). Reading the data register
        /// takes a byte from the controller.
        /// </summary>
        /// <param name="port">
        /// The port address.
        /// </param>
        /// <returns>
        /// The byte of the register.
        /// </returns>
        public byte ReadPort(uint port) => _controller.ReadPort(RegisterOf(port));

        /// <inheritdoc/>
        public override byte PeekPort(uint port) => _controller.PeekPort(RegisterOf(port));

        /// <inheritdoc/>
        public void WritePort(uint port, byte value)
        {
            if ((port & DataRegisterBit) != 0) _controller.WritePort(RegisterOf(port), value);
        }

        // The controller's own port number for a port address of the machine.
        private uint RegisterOf(uint port)
        {
            Upd765Register register = (port & DataRegisterBit) != 0 ? Upd765Register.Data : Upd765Register.MainStatus;
            return _controller.StartPort + (uint)register;
        }
    }
}
