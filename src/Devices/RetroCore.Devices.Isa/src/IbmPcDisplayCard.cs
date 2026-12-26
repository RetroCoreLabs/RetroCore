//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// What the two IBM display cards of the PC and XT have in common: a 6845-based display chip
// (IbmPcVideoCard in Chips.Ibm), its I/O ports, and the display buffer on the card. IBM
// Personal Computer XT Technical Reference, April 1983 (1502237): "Monochrome Adapter"
// (4K bytes of static memory, starting at hex B0000; ports 3B0h-3BFh) and
// "Color/Graphics Monitor Adapter" (16K bytes, starting at hex B8000; ports 3D0h-3DFh).
//

using System;
using System.Collections.Generic;
using RetroCore.Chips.Ibm.Video;
using RetroCore.Buses.Isa;

namespace RetroCore.Devices.Isa
{
    /// <summary>
    /// An IBM display card of the PC and XT: the machine's MDA or CGA display chip, its ports and
    /// the display buffer on the card.
    /// </summary>
    /// <remarks>
    /// <para>The chip is the machine's (its screen is the machine's display), as with the VGA card
    /// (<see cref="VgaDisplayAdapterCard"/>). The card puts the chip's ports and the display
    /// buffer on the bus through its slot, and the chip on the machine's clock. The chip reads
    /// the characters from the buffer on the card, never from the system bus.</para>
    /// <para>The buffer answers only for its documented size (4 KB MDA, 16 KB CGA). Whether the
    /// real adapters also answer through the rest of their 32 KB region of the memory map
    /// (B0000h-B7FFFh, B8000h-BFFFFh) is not verified (Nuget/BUGS.md, "PC/XT display cards").</para>
    /// </remarks>
    public abstract class IbmPcDisplayCard : IIsaCard
    {
        // ── Fields ──

        private readonly IbmPcVideoCard _chip;
        private readonly IsaCardMemory _buffer;
        private readonly double _clockHz;
        private readonly string _clockName;

        // The slot while the card is fitted.
        private IIsaSlot? _slot;

        // ── Constructors ──

        /// <summary>
        /// Builds the card around a display chip.
        /// </summary>
        /// <param name="chip">The display chip (MDA or CGA).</param>
        /// <param name="bufferSize">The size of the display buffer on the card, in bytes.</param>
        /// <param name="clockHz">The rate the chip's 6845 is clocked at.</param>
        /// <param name="clockName">The chip's name on the machine's clock.</param>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="chip"/> or <paramref name="clockName"/> is null.</exception>
        protected IbmPcDisplayCard(IbmPcVideoCard chip, int bufferSize, double clockHz, string clockName)
        {
            _chip = chip ?? throw new ArgumentNullException(nameof(chip));
            _clockName = clockName ?? throw new ArgumentNullException(nameof(clockName));
            _clockHz = clockHz;
            _buffer = new IsaCardMemory(chip.VideoRamBase, bufferSize, chip.Name + " display buffer");
            _chip.OnReadMemory += FetchForChip;
        }

        // ── Properties ──

        /// <summary>Gets whether the card is in a slot.</summary>
        public bool Fitted => _slot != null;

        /// <summary>Gets the display chip on the card.</summary>
        public IbmPcVideoCard Chip => _chip;

        /// <summary>Gets the display buffer on the card.</summary>
        public IsaCardMemory Buffer => _buffer;

        // ── Public methods ──

        /// <inheritdoc/>
        /// <remarks>The chip's sixteen ports and the display buffer.</remarks>
        public IsaResources GetResources(IsaJumperSettings settings)
        {
            return new IsaResources()
                .AddPorts(_chip.StartPort, _chip.EndPort)
                .AddMemory(_buffer.Start, _buffer.End);
        }

        /// <inheritdoc/>
        public IReadOnlyList<IsaSerialPort> GetSerialPorts(IsaJumperSettings settings)
        {
            return Array.Empty<IsaSerialPort>();
        }

        /// <inheritdoc/>
        /// <remarks>Puts the chip's ports and the buffer on the bus, and the chip on the clock.</remarks>
        public void Install(IIsaSlot slot, IsaJumperSettings settings, IsaCardRoms roms)
        {
            if (slot == null) throw new ArgumentNullException(nameof(slot));
            _slot = slot;
            slot.MapIo(_chip);
            slot.MapMemory(_buffer);
            slot.Clock(_chip, _clockHz, _clockName);
        }

        /// <inheritdoc/>
        public void Uninstall()
        {
            _slot = null;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Nothing: the chip is reset with the machine, and the buffer keeps its bytes.
        /// </remarks>
        public void Reset()
        {
        }

        // ── Private methods ──

        // The chip fetches a character or attribute byte from the buffer on its own card.
        private void FetchForChip(uint address, out byte data)
        {
            data = _buffer.Fetch(address);
        }
    }

    /// <summary>
    /// The IBM Monochrome Display and Printer Adapter (MDA): 80x25 text on the IBM Monochrome
    /// Display, ports 3B0h-3BFh, a 4 KB display buffer at B0000h.
    /// </summary>
    /// <remarks>
    /// The printer port the real card also carries (at 3BCh, the "IBM Printer Adapter" section
    /// of the Technical Reference) is not built (Nuget/BUGS.md, "PC/XT display cards"); a
    /// parallel printer card (<see cref="ParallelPrinterAdapterCard"/>) gives a printer port.
    /// </remarks>
    [IsaCard(Id = CardId, Name = "IBM Monochrome Display and Printer Adapter (MDA)", Maker = "IBM",
        Model = "Monochrome Display and Printer Adapter", Year = 1981, Width = IsaSlotWidth.Bits8,
        WasOnBoard = true, NamedFromListVersion = 4,
        Description = "Monochrome text card: ports 3B0h-3BFh, a 4 KB display buffer at B0000h. No interrupt, no DMA. Goes in beside a CGA card (two screens), not beside a VGA card.")]
    public sealed class MdaDisplayAdapterCard : IbmPcDisplayCard
    {
        /// <summary>The card's id in card lists.</summary>
        public const string CardId = "mda";

        /// <summary>The size of the display buffer: 4 KB (Technical Reference, Monochrome Adapter).</summary>
        public const int BufferSize = 4 * 1024;

        /// <summary>
        /// Builds the card around the machine's MDA display chip.
        /// </summary>
        /// <param name="chip">The MDA display chip.</param>
        /// <param name="clockHz">The rate the chip's 6845 is clocked at.</param>
        /// <exception cref="ArgumentException">Thrown when the chip is set up as a CGA.</exception>
        public MdaDisplayAdapterCard(IbmPcVideoCard chip, double clockHz)
            : base(chip, BufferSize, clockHz, "MDA video")
        {
            if (!chip.IsMda) throw new ArgumentException("The MDA card needs a display chip set up as an MDA.", nameof(chip));
        }
    }

    /// <summary>
    /// The IBM Color/Graphics Monitor Adapter (CGA): colour text and graphics, ports 3D0h-3DFh,
    /// a 16 KB display buffer at B8000h.
    /// </summary>
    [IsaCard(Id = CardId, Name = "IBM Color/Graphics Monitor Adapter (CGA)", Maker = "IBM",
        Model = "Color/Graphics Monitor Adapter", Year = 1981, Width = IsaSlotWidth.Bits8,
        WasOnBoard = true, NamedFromListVersion = 4,
        Description = "Colour text and graphics card: ports 3D0h-3DFh, a 16 KB display buffer at B8000h. No interrupt, no DMA. Goes in beside an MDA card (two screens), not beside a VGA card.")]
    public sealed class CgaDisplayAdapterCard : IbmPcDisplayCard
    {
        /// <summary>The card's id in card lists.</summary>
        public const string CardId = "cga";

        /// <summary>The size of the display buffer: 16 KB (Technical Reference, Color/Graphics Monitor Adapter).</summary>
        public const int BufferSize = 16 * 1024;

        /// <summary>
        /// Builds the card around the machine's CGA display chip.
        /// </summary>
        /// <param name="chip">The CGA display chip.</param>
        /// <param name="clockHz">The rate the chip's 6845 is clocked at.</param>
        /// <exception cref="ArgumentException">Thrown when the chip is set up as an MDA.</exception>
        public CgaDisplayAdapterCard(IbmPcVideoCard chip, double clockHz)
            : base(chip, BufferSize, clockHz, "CGA video")
        {
            if (chip.IsMda) throw new ArgumentException("The CGA card needs a display chip set up as a CGA.", nameof(chip));
        }
    }
}
