//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Buses.ATA;
using RetroCore.Buses.Isa;

namespace RetroCore.Devices.Isa
{
    /// <summary>
    /// A second IDE channel on a card of its own: the task file at 170h-177h, the control
    /// register at 376h, IRQ 15. The PC/AT's IDE CD-ROM drive (the cdrom setting) is on it.
    /// </summary>
    /// <remarks>
    /// <para><b>Where it comes from.</b> Before 2026-11-17 the PC/AT board of this emulator had
    /// this second channel built in, at these addresses and this interrupt, as many 486 boards
    /// did; the IBM AT itself had no second channel. It is now a card in the default card set
    /// (<c>PcAtDefaultCards</c> in the PC/AT package) so a machine has the same ports as before. The channel and
    /// its drive are still the machine's; the card puts the ports, the interrupt line and the
    /// channel's clock on the bus through its slot.</para>
    /// <para><b>Not a named product.</b> The card is no particular maker's card and has no
    /// manual, so it has no jumpers: it is wired to the addresses the board had. The addresses
    /// 170h-177h and 376h are the secondary ones of IBM's own AT Fixed Disk and Diskette Drive
    /// Adapter (IBM PC AT Technical Reference, March 1984, that adapter's chapter, Interfaces),
    /// but that adapter keeps IRQ 14 at either address; IRQ 15 here is what the board had, and
    /// no document for it has been read (Nuget/BUGS.md, row "PC/AT disk adapter cards").</para>
    /// <para><b>RESET DRV</b> does not reset the channel's drive, as before.</para>
    /// <para>Only one can be fitted: the machine has one second channel for it.</para>
    /// </remarks>
    [IsaCard(Id = CardId, Name = "IDE adapter, second channel", Maker = "Generic",
        Model = "16-bit IDE adapter at 170h", Year = 0, Width = IsaSlotWidth.Bits16,
        WasOnBoard = true,
        Description = "16-bit IDE channel at 170h-177h and 376h on IRQ 15, where the IDE CD-ROM drive goes. No jumpers.")]
    public sealed class SecondIdeChannelCard : IIsaCard
    {
        // ── Fields ──

        private readonly AtaBus _channel;
        private readonly AtaInterruptHandler _interrupt;

        // The slot while the card is fitted.
        private IIsaSlot? _slot;

        // ── Constants ──

        /// <summary>
        /// The card's id in card lists.
        /// </summary>
        public const string CardId = "ide2";

        /// <summary>
        /// The first port of the task file.
        /// </summary>
        public const uint BasePort = 0x170;

        /// <summary>
        /// The control register (Device Control on a write, Alternate Status on a read).
        /// </summary>
        public const uint ControlPort = 0x376;

        /// <summary>
        /// The interrupt line.
        /// </summary>
        public const int IrqLine = 15;

        // ── Constructors ──

        /// <summary>
        /// Builds the card around the machine's second IDE channel.
        /// </summary>
        /// <param name="channel">
        /// The channel its drive is on.
        /// </param>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="channel"/> is null.
        /// </exception>
        public SecondIdeChannelCard(AtaBus channel)
        {
            _channel = channel ?? throw new ArgumentNullException(nameof(channel));
            _interrupt = OnInterrupt;
        }

        // ── Properties ──

        /// <summary>
        /// Gets whether the card is in a slot.
        /// </summary>
        public bool Fitted => _slot != null;

        // ── Public methods ──

        /// <inheritdoc/>
        /// <remarks>
        /// 170h-177h, 376h and IRQ 15; no jumpers.
        /// </remarks>
        public IsaResources GetResources(IsaJumperSettings settings)
        {
            return new IsaResources()
                .AddPorts(BasePort, BasePort + 7)
                .AddPorts(ControlPort, ControlPort)
                .AddIrq(IrqLine);
        }

        /// <inheritdoc/>
        public IReadOnlyList<IsaSerialPort> GetSerialPorts(IsaJumperSettings settings)
        {
            return Array.Empty<IsaSerialPort>();
        }

        /// <inheritdoc/>
        /// <remarks>
        /// The names on the bus are the ones the board gave these ports before.
        /// </remarks>
        public void Install(IIsaSlot slot, IsaJumperSettings settings, IsaCardRoms roms)
        {
            if (slot == null) throw new ArgumentNullException(nameof(slot));
            _slot = slot;
            slot.MapIo(new AtIdeAdapter(_channel, BasePort, "AT IDE (secondary)"));
            slot.MapIo(new AtIdeControlPort(_channel, ControlPort, "AT IDE secondary device control (0x376)"));
            slot.Clock(_channel, AtaBus.ClockHz, "IDE channel 2");
            _channel.OnInterruptChange += _interrupt;
        }

        /// <inheritdoc/>
        public void Uninstall()
        {
            _channel.OnInterruptChange -= _interrupt;
            _slot = null;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Nothing, as before the channel was a card.
        /// </remarks>
        public void Reset()
        {
        }

        // ── Private methods ──

        // ATA INTRQ of the channel: IRQ 15.
        private void OnInterrupt(bool asserted) => _slot?.SetIrq(IrqLine, asserted);
    }
}
