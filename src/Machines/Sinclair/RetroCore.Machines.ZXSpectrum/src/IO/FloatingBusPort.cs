//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;
using RetroCore.Chips.Sinclair;

namespace RetroCore.Machines.ZXSpectrum.IO
{
    /// <summary>
    /// What the processor reads from a port that no device answers: the byte the ULA has on the data bus at that
    /// moment, the "floating bus".
    /// </summary>
    /// <remarks>
    /// <para>
    /// "When the Z80 reads from an unattached port it will read the data present on the ULA bus, which will be a
    /// display byte being transferred to the video circuits or 0xFF when idle, such as periods spent building the
    /// border." The Z80 takes the byte in the last T-state of the port cycle. Source: Sinclair Wiki, "Floating bus",
    /// https://sinclair.wiki.zxnet.co.uk/wiki/Floating_bus.
    /// </para>
    /// <para>
    /// The machine attaches it after every other port device, so it only gets the reads that are left over. A write
    /// to such a port does nothing.
    /// </para>
    /// </remarks>
    // Board behaviour, not a chip with a part number: no maker, part number or year is stated.
    [Chip(0,
        Name = "Floating bus",
        Description = "What a ZX Spectrum port that no device answers reads: the byte the ULA has on the data bus at that moment.")]
    public sealed class FloatingBusPort : ChipBase, IIODevice
    {
        private readonly Ula _ula;

        /// <summary>
        /// Makes the port.
        /// </summary>
        /// <param name="ula">
        /// The ULA whose data bus is read.
        /// </param>
        /// <param name="name">
        /// Name of the device on the bus.
        /// </param>
        public FloatingBusPort(Ula ula, string name = "Floating bus")
        {
            _ula = ula;
            Name = name;
        }

        /// <inheritdoc/>
        public uint StartPort => 0x0000;

        /// <inheritdoc/>
        public uint EndPort => 0xFFFF;

        /// <inheritdoc/>
        public override void Reset()
        {
        }

        /// <inheritdoc/>
        public bool IsMappedPort(uint port) => true;

        /// <inheritdoc/>
        public byte ReadPort(uint port) => _ula.FloatingBus;

        /// <inheritdoc/>
        public override byte PeekPort(uint port) => _ula.FloatingBus;

        /// <inheritdoc/>
        public void WritePort(uint port, byte value)
        {
        }
    }
}
