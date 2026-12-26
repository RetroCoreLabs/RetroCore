//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// The card: the IBM Personal System/2 Display Adapter, IBM's VGA on a card for the PC, XT and
// AT (1987). Its only surviving ROM image is dated 1986-10-27 (IBM-VGA.rom, the pcat486-cs4031
// model's first video BIOS choice). No IBM document for this card was at hand when it was built:
// its slot width, its lack of jumpers and the size of its ROM window are a Nuget/BUGS.md row
// ("PC/AT video card"). The addresses are the VGA's own: the I/O ports 3B0h-3DFh the chip
// decodes, the display memory window A0000h-BFFFFh, and the video BIOS at C0000h where the
// system BIOS looks for it first (ISA design, "Facts about the real bus").
//

using System;
using System.Collections.Generic;
using RetroCore.Chips.Ibm.Video.Vga;
using RetroCore.Buses.Isa;

namespace RetroCore.Devices.Isa
{
    /// <summary>
    /// The PC/AT's video card: the IBM VGA chip (<see cref="IbmVgaCard"/>) with its display
    /// memory and, on the models that have one, its video BIOS.
    /// </summary>
    /// <remarks>
    /// <para><b>What it is here.</b> Before 2026-11-18 the VGA was built into the PC/AT board of
    /// this emulator. The chip is still the machine's (its screen is the machine's display); the
    /// card puts the chip's ports (3B0h-3DFh), its display memory window (A0000h-BFFFFh), its
    /// clock and the video BIOS (from C0000h) on the bus through its slot. It is in the default
    /// card set (<c>PcAtDefaultCards</c> in the PC/AT package, slot 5), so a machine shows its screen as
    /// before.</para>
    /// <para><b>The video BIOS</b> is the machine's <c>vgabios</c> ROM slot, which each model
    /// names its own files for: the 386 and 486 look for the LGPL VGABIOS, the 486 with the
    /// CS4031 chipset for IBM's own first, and the 286 has none (its system BIOS drives the chip
    /// as a CGA card, see <c>PcAt286Machine</c> in the PC/AT package). The machine hands the image to the card
    /// (<see cref="BiosImage"/>); with no image the card has no ROM. Choosing the video BIOS on
    /// the card is ISA plan item 6 (the VGA BIOS and the Cirrus card).</para>
    /// <para><b>No jumpers.</b> No document for the card's switches or jumpers was found, so it
    /// has none (BUGS row).</para>
    /// <para><b>RESET DRV</b> does nothing here: the chip is reset with the machine, as when it
    /// was on the board.</para>
    /// <para>Only one such card can be fitted: the machine has one VGA chip for it. And it is a
    /// video card (<see cref="IsaCardAttribute.OnlyOneKind"/>), so it does not go in beside another
    /// one such as the Cirrus card (<see cref="CirrusGd5428Card"/>): both answer at 3B0h-3DFh.</para>
    /// </remarks>
    [IsaCard(Id = CardId, Name = "IBM PS/2 Display Adapter (VGA)", Maker = "IBM",
        Model = "Personal System/2 Display Adapter", Year = 1987, Width = IsaSlotWidth.Bits8,
        WasOnBoard = true, NamedFromListVersion = 3, OnlyOneKind = "video card",
        Description = "VGA video card: ports 3B0h-3DFh, display memory at A0000h-BFFFFh, the video BIOS (when the model has one) from C0000h. No interrupt, no DMA.")]
    public sealed class VgaDisplayAdapterCard : IIsaCard
    {
        // ── Fields ──

        private readonly IbmVgaCard _chip;
        private readonly double _clockHz;

        // The video BIOS image; empty when the model has none.
        private byte[] _biosImage = Array.Empty<byte>();

        // The slot while the card is fitted.
        private IIsaSlot? _slot;

        // ── Constants ──

        /// <summary>
        /// The card's id in card lists.
        /// </summary>
        public const string CardId = "vga";

        /// <summary>
        /// The first I/O port the VGA chip decodes.
        /// </summary>
        public const uint FirstPort = 0x3B0;

        /// <summary>
        /// The last I/O port the VGA chip decodes.
        /// </summary>
        public const uint LastPort = 0x3DF;

        /// <summary>
        /// The first address of the display memory window.
        /// </summary>
        public const uint MemoryStart = 0xA0000;

        /// <summary>
        /// The last address of the display memory window.
        /// </summary>
        public const uint MemoryEnd = 0xBFFFF;

        /// <summary>
        /// Where the video BIOS starts: the first address the system BIOS scans for option ROMs.
        /// </summary>
        public const uint BiosAddress = 0xC0000;

        /// <summary>
        /// The name the memory map shows for the video BIOS.
        /// </summary>
        public const string BiosName = "VGA BIOS";

        // ── Constructors ──

        /// <summary>
        /// Builds the card around the machine's VGA chip.
        /// </summary>
        /// <param name="chip">
        /// The VGA chip.
        /// </param>
        /// <param name="clockHz">
        /// The rate the chip's raster counter is clocked at.
        /// </param>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="chip"/> is null.
        /// </exception>
        public VgaDisplayAdapterCard(IbmVgaCard chip, double clockHz)
        {
            _chip = chip ?? throw new ArgumentNullException(nameof(chip));
            _clockHz = clockHz;
        }

        // ── Properties ──

        /// <summary>
        /// Gets whether the card is in a slot.
        /// </summary>
        public bool Fitted => _slot != null;

        /// <summary>
        /// Gets the VGA chip on the card.
        /// </summary>
        public IbmVgaCard Chip => _chip;

        /// <summary>
        /// Gets or sets the video BIOS image; empty for none. A change reaches the bus the next
        /// time the card goes into a slot.
        /// </summary>
        public byte[] BiosImage
        {
            get => _biosImage;
            set => _biosImage = value ?? Array.Empty<byte>();
        }

        // ── Public methods ──

        /// <inheritdoc/>
        /// <remarks>
        /// The ports 3B0h-3DFh, the display memory A0000h-BFFFFh, and the video BIOS from C0000h
        /// for its image's length when there is one.
        /// </remarks>
        public IsaResources GetResources(IsaJumperSettings settings)
        {
            IsaResources resources = new IsaResources()
                .AddPorts(FirstPort, LastPort)
                .AddMemory(MemoryStart, MemoryEnd);
            if (_biosImage.Length > 0)
            {
                resources.AddOptionRom(BiosAddress, (uint)_biosImage.Length);
            }
            return resources;
        }

        /// <inheritdoc/>
        public IReadOnlyList<IsaSerialPort> GetSerialPorts(IsaJumperSettings settings)
        {
            return Array.Empty<IsaSerialPort>();
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Puts the chip's ports and display memory on the bus, the chip on the machine's clock,
        /// and the video BIOS (when there is one) at C0000h.
        /// </remarks>
        public void Install(IIsaSlot slot, IsaJumperSettings settings, IsaCardRoms roms)
        {
            if (slot == null) throw new ArgumentNullException(nameof(slot));
            _slot = slot;
            slot.MapIo(_chip);
            slot.MapMemory(_chip);
            slot.Clock(_chip, _clockHz, "VGA video");
            if (_biosImage.Length > 0)
            {
                slot.MapOptionRom(BiosAddress, _biosImage, BiosName);
            }
        }

        /// <inheritdoc/>
        public void Uninstall()
        {
            _slot = null;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Nothing: the chip is reset with the machine, as before it was a card.
        /// </remarks>
        public void Reset()
        {
        }
    }
}
