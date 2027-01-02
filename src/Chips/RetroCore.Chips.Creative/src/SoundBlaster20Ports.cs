//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.Creative
{
    /// <summary>
    /// One window of 16 I/O ports on which the PC reaches the Sound Blaster 2.0. The card has two:
    /// one at its jumpered base (220h or 240h) and one at 380h.
    /// </summary>
    /// <remarks>
    /// <para><b>Why two windows.</b> The board selects itself for two address ranges
    /// (SnarkBarker board file: U17, a 74LS139, decodes 2j0h-2jFh from the I/O jumper and
    /// 380h-38Fh; U16 ANDs the two into CARD_SELECTED), and the same 74LS138 (U8, on A1-A3) then
    /// picks the function. So 388h and 389h are the FM chip, as the guide says, and every other
    /// function also answers at 380h-38Fh.</para>
    /// <para><b>What each offset does</b> is in <see cref="SoundBlaster20Port"/> and in
    /// <see cref="SoundBlaster20"/>. A peek gives what a read would give, without clearing a
    /// flag or the interrupt, so the chip browser can show the ports.</para>
    /// </remarks>
    [Chip(0,
        Name = "Sound Blaster 2.0 ports",
        Description = "Sound Blaster 2.0 I/O ports: DSP reset, read data, command and status, and the YM3812 FM chip (16 ports)",
        Manufacturer = "Creative Labs",
        PartNumber = "Sound Blaster 2.0",
        Year = 0)]
    [ChipRegisterMap(typeof(SoundBlaster20Port))]
    public sealed class SoundBlaster20Ports : ChipBase, IIODevice
    {
        // ── Fields ──

        private readonly SoundBlaster20 _card;
        private readonly uint _base;

        // ── Constants ──

        /// <summary>
        /// The number of ports in one window.
        /// </summary>
        public const int PortCount = 16;

        // ── Constructors ──

        /// <summary>
        /// Builds one port window of a card.
        /// </summary>
        /// <param name="card">
        /// The card.
        /// </param>
        /// <param name="basePort">
        /// The first port of the window.
        /// </param>
        /// <param name="name">
        /// The window's name on the I/O bus, unique on the machine.
        /// </param>
        public SoundBlaster20Ports(SoundBlaster20 card, uint basePort, string name)
        {
            _card = card;
            _base = basePort;
            Name = name;
        }

        // ── Properties ──

        /// <inheritdoc/>
        public uint StartPort => _base;

        /// <inheritdoc/>
        public uint EndPort => _base + PortCount - 1;

        // ── Public methods ──

        /// <inheritdoc/>
        public bool IsMappedPort(uint port) => port - _base < PortCount;

        /// <inheritdoc/>
        public byte ReadPort(uint port) => _card.ReadPort((int)(port - _base), peek: false);

        /// <inheritdoc/>
        public override byte PeekPort(uint port) => _card.ReadPort((int)(port - _base), peek: true);

        /// <inheritdoc/>
        public void WritePort(uint port, byte value) => _card.WritePort((int)(port - _base), value);

        /// <inheritdoc/>
        /// <remarks>
        /// The ports hold no state of their own; the card's latches and flags are reset by the card.
        /// </remarks>
        public override void Reset()
        {
        }
    }
}
