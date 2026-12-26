//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.Intel.DMA;
using RetroCore.Buses.Isa;

namespace RetroCore.Chips.Creative.Tests
{
    /// <summary>
    /// An ISA slot for the card tests: it keeps what the card puts on it (ports, clocks, sound,
    /// the DMA device) and the levels of the IRQ and DRQ lines, so a test can drive the card's
    /// ports and clock and read its lines without a whole PC.
    /// </summary>
    internal sealed class TestSlot : IIsaSlot
    {
        // ── Fields ──

        private readonly List<IIODevice> _io = new List<IIODevice>();
        private readonly bool[] _irq = new bool[16];
        private readonly bool[] _drq = new bool[8];

        // ── Properties ──

        /// <inheritdoc/>
        public int Number => 1;

        /// <inheritdoc/>
        public IsaSlotWidth Width => IsaSlotWidth.Bits8;

        /// <summary>
        /// Gets the clocks the card registered, with their rates.
        /// </summary>
        public List<KeyValuePair<ISchedulableDevice, double>> Clocks { get; } = new List<KeyValuePair<ISchedulableDevice, double>>();

        /// <summary>
        /// Gets the sound sources the card put in the mixer.
        /// </summary>
        public List<ISoundChip> Sounds { get; } = new List<ISoundChip>();

        /// <summary>
        /// Gets the device on each DMA channel.
        /// </summary>
        public IDmaPeripheral?[] Dma { get; } = new IDmaPeripheral?[8];

        /// <summary>
        /// Gets how many times the DRQ line of a channel went high.
        /// </summary>
        public int[] DmaRequestEdges { get; } = new int[8];

        /// <summary>
        /// Gets or sets the machine's time the slot gives, in nanoseconds.
        /// </summary>
        public long Now { get; set; }

        // ── Public methods ──

        /// <inheritdoc/>
        public void MapIo(IIODevice device) => _io.Add(device);

        /// <inheritdoc/>
        public void MapMemory(IMemoryDevice device) => throw new InvalidOperationException("The card maps no memory.");

        /// <inheritdoc/>
        public void MapOptionRom(uint address, byte[] image, string name) => throw new InvalidOperationException("The card has no option ROM.");

        /// <inheritdoc/>
        public void SetIrq(int line, bool level) => _irq[line] = level;

        /// <inheritdoc/>
        public void AttachDma(int channel, IDmaPeripheral device) => Dma[channel] = device;

        /// <inheritdoc/>
        public void SetDmaRequest(int channel, bool level)
        {
            if (level && !_drq[channel])
            {
                DmaRequestEdges[channel]++;
            }
            _drq[channel] = level;
        }

        /// <inheritdoc/>
        public void Clock(ISchedulableDevice device, double hz, string name) => Clocks.Add(new KeyValuePair<ISchedulableDevice, double>(device, hz));

        /// <inheritdoc/>
        public void AddSound(ISoundChip chip) => Sounds.Add(chip);

        /// <summary>
        /// Gets the machine's time a test sets with <see cref="Now"/>.
        /// </summary>
        /// <returns>
        /// The time in nanoseconds.
        /// </returns>
        public long Nanoseconds() => Now;

        /// <summary>
        /// Gets the level of an IRQ line.
        /// </summary>
        /// <param name="line">
        /// The line.
        /// </param>
        /// <returns>
        /// True while the card drives it.
        /// </returns>
        public bool Irq(int line) => _irq[line];

        /// <summary>
        /// Gets the level of a DRQ line.
        /// </summary>
        /// <param name="channel">
        /// The channel.
        /// </param>
        /// <returns>
        /// True while the card drives it.
        /// </returns>
        public bool Drq(int channel) => _drq[channel];

        /// <summary>
        /// A PC read of a port, through whichever window the card mapped there.
        /// </summary>
        /// <param name="port">
        /// The port.
        /// </param>
        /// <returns>
        /// The byte.
        /// </returns>
        public byte In(uint port) => Device(port).ReadPort(port);

        /// <summary>
        /// A PC write of a port.
        /// </summary>
        /// <param name="port">
        /// The port.
        /// </param>
        /// <param name="value">
        /// The byte.
        /// </param>
        public void Out(uint port, byte value) => Device(port).WritePort(port, value);

        // ── Private methods ──

        private IIODevice Device(uint port)
        {
            for (int i = 0; i < _io.Count; i++)
            {
                if (_io[i].IsMappedPort(port)) return _io[i];
            }
            throw new InvalidOperationException("No port " + port.ToString("X3") + "h on the card.");
        }
    }
}
