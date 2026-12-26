//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// The card: a 16-bit ISA video card with the Cirrus Logic CL-GD5428 and 1 or 2 MB of display memory,
// the 1993 reference design that many makers sold under their own names. Source: Cirrus Logic,
// CL-GD542X Technical Reference Manual, January 1994 (the ISA bus works only in a 16-bit slot,
// chapter 3; the video BIOS is a 32 KB option ROM at C0000h, appendix B). The BIOS images are
// Cirrus Logic's own: version 1.41 (SVGA141.ROM) is the default, and 1.21 and Boca Research's
// 1.30B are chosen with --rom:gd5428.bios=PATH.
//

using System;
using System.Collections.Generic;
using RetroCore.Buses.Isa;
using RetroCore.Chips.Cirrus;

namespace RetroCore.Devices.Isa
{
    /// <summary>
    /// A Cirrus Logic CL-GD5428 video card: the super-VGA chip (<see cref="CirrusGd5428"/>) with
    /// 1 MB or 2 MB of display memory and Cirrus Logic's video BIOS, on a 16-bit ISA card.
    /// </summary>
    /// <remarks>
    /// <para><b>What it puts on the bus.</b> The chip's VGA ports 3B0h-3DFh (the extension
    /// registers are behind the same ports), its display memory window A0000h-BFFFFh, its clock
    /// and the 32 KB video BIOS at C0000h-C7FFFh.</para>
    /// <para><b>The video BIOS</b> is the card's ROM slot <c>bios</c>. The machine looks for
    /// SVGA141.ROM (Cirrus Logic's version 1.41) and then 5428.bin (version 1.21) in its ROM folder
    /// and the shared card ROM folder, with the folders under them. Any other image is chosen
    /// with <c>--rom:gd5428.bios=PATH</c> (Boca Research's 1.30B is two 16 KB chips, even and
    /// odd bytes; they must be joined into one 32 KB file first). The card checks the image is
    /// an option ROM: the 55h AAh mark, a length of 32 KB, and bytes that add up to 0.</para>
    /// <para><b>No jumpers.</b> The reference design has none the guest or the user can see; the
    /// configuration pins the chip reads at reset are a Nuget/BUGS.md row ("Cirrus CL-GD5428,
    /// the configuration pins").</para>
    /// <para><b>Display memory</b> (card setting <c>memory</c>): 1 MB, one bank of DRAMs, as
    /// most cards were sold; or 2 MB, with the second bank fitted on the chip's RAS1* line
    /// (TRM appendix B3: the VL-bus reference design's "optional 1-Mbyte upgrade"; appendix B7,
    /// tables B7-11 to B7-13). Nothing tells the software which: the video BIOS finds out by
    /// writing into the second megabyte and reading it back (see
    /// <see cref="CirrusGd5428.SetInstalledMemory"/>).</para>
    /// <para><b>RESET DRV</b> resets the chip: its RESET pin is the bus line (TRM chapter 3).</para>
    /// <para>Only one video card can be fitted: every video card here answers at 3B0h-3DFh
    /// (<see cref="IsaCardAttribute.OnlyOneKind"/>). The machine builds one Cirrus chip, so only
    /// one of these cards exists.</para>
    /// </remarks>
    [IsaCard(Id = CardId, Name = "Cirrus Logic CL-GD5428", Maker = "Cirrus Logic",
        Model = "CL-GD5428 ISA reference card", Year = 1993, Width = IsaSlotWidth.Bits16,
        OnlyOneKind = "video card",
        Description = "Super-VGA card: the CL-GD5428 with 1 MB or 2 MB of display memory and Cirrus Logic's video BIOS (1.41 by default). Ports 3B0h-3DFh, display memory at A0000h-BFFFFh, video BIOS at C0000h-C7FFFh. 16-bit slot only. No interrupt, no DMA.")]
    [IsaJumper(MemoryJumper, "Display memory", Choices = "1M|2M", Default = "1M",
        Labels = "1M=1 MB, one bank of DRAMs (factory setting)|2M=2 MB, the second bank of DRAMs fitted (BIOS 1.41 still reports 1 MB: pick BIOS 1.21 to use the second megabyte)")]
    [IsaCardRom(BiosRomSlot, Files = new[] { BiosFile141, BiosFile121 }, Sizes = new[] { BiosSize },
        Required = true,
        Description = "Cirrus Logic's CL-GD5428 video BIOS (32 KB): version 1.41 (SVGA141.ROM) or 1.21 (5428.bin)",
        ShortName = "Video BIOS")]
    public sealed class CirrusGd5428Card : IIsaCard
    {
        // ── Fields ──

        private readonly CirrusGd5428 _chip;
        private readonly double _clockHz;

        // The slot while the card is fitted, and the BIOS image it went in with.
        private IIsaSlot? _slot;
        private byte[] _biosImage = Array.Empty<byte>();

        // ── Constants ──

        /// <summary>
        /// The card's id in card lists.
        /// </summary>
        public const string CardId = "gd5428";

        /// <summary>
        /// The card setting for the display memory: <c>1M</c> or <c>2M</c>.
        /// </summary>
        public const string MemoryJumper = "memory";

        /// <summary>
        /// The card's ROM slot for the video BIOS.
        /// </summary>
        public const string BiosRomSlot = "bios";

        /// <summary>
        /// Cirrus Logic's video BIOS version 1.41, the default.
        /// </summary>
        public const string BiosFile141 = "SVGA141.ROM";

        /// <summary>
        /// Cirrus Logic's video BIOS version 1.21.
        /// </summary>
        public const string BiosFile121 = "5428.bin";

        /// <summary>
        /// The size of the video BIOS: 32 KB.
        /// </summary>
        public const int BiosSize = 0x8000;

        /// <summary>
        /// Where the video BIOS starts: the first address the system BIOS scans for option ROMs.
        /// </summary>
        public const uint BiosAddress = 0xC0000;

        /// <summary>
        /// The name the memory map shows for the video BIOS.
        /// </summary>
        public const string BiosName = "Cirrus CL-GD5428 video BIOS";

        // ── Constructors ──

        /// <summary>
        /// Builds the card around a CL-GD5428 chip.
        /// </summary>
        /// <param name="chip">
        /// The chip.
        /// </param>
        /// <param name="clockHz">
        /// The rate the chip's raster counter is clocked at.
        /// </param>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="chip"/> is null.
        /// </exception>
        public CirrusGd5428Card(CirrusGd5428 chip, double clockHz)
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
        /// Gets the chip on the card.
        /// </summary>
        public CirrusGd5428 Chip => _chip;

        /// <summary>
        /// Gets the video BIOS image the card went into its slot with; empty while it is in none.
        /// </summary>
        public byte[] BiosImage => _biosImage;

        // ── Public methods ──

        /// <summary>
        /// Checks that an image is a 32 KB option ROM: the 55h AAh mark, a length byte of 64
        /// blocks of 512 bytes, and bytes that add up to 0 (modulo 256), which the system BIOS
        /// checks before it calls the ROM.
        /// </summary>
        /// <param name="image">
        /// The image.
        /// </param>
        /// <returns>
        /// Null when it is one; else what is wrong, in plain words.
        /// </returns>
        public static string? CheckBiosImage(byte[] image)
        {
            if (image == null || image.Length != BiosSize)
            {
                return "the video BIOS must be " + BiosSize + " bytes, not " + (image == null ? 0 : image.Length) + ".";
            }
            if (image[0] != 0x55 || image[1] != 0xAA)
            {
                return "the video BIOS does not start with the option ROM mark 55h AAh (it starts "
                    + image[0].ToString("X2") + "h " + image[1].ToString("X2") + "h); a ROM in two halves must be joined first.";
            }
            if (image[2] * 512 != BiosSize)
            {
                return "the video BIOS says it is " + (image[2] * 512) + " bytes long, not " + BiosSize + ".";
            }
            int sum = 0;
            for (int i = 0; i < image.Length; i++)
            {
                sum += image[i];
            }
            if ((sum & 0xFF) != 0)
            {
                return "the video BIOS's bytes add up to " + (sum & 0xFF).ToString("X2") + "h, not 00h, so the system BIOS would not run it.";
            }
            return null;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// The ports 3B0h-3DFh, the display memory A0000h-BFFFFh and the 32 KB video BIOS at
        /// C0000h.
        /// </remarks>
        public IsaResources GetResources(IsaJumperSettings settings)
        {
            return new IsaResources()
                .AddPorts(VgaDisplayAdapterCard.FirstPort, VgaDisplayAdapterCard.LastPort)
                .AddMemory(VgaDisplayAdapterCard.MemoryStart, VgaDisplayAdapterCard.MemoryEnd)
                .AddOptionRom(BiosAddress, BiosSize);
        }

        /// <inheritdoc/>
        public IReadOnlyList<IsaSerialPort> GetSerialPorts(IsaJumperSettings settings)
        {
            return Array.Empty<IsaSerialPort>();
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Puts the chip's ports and display memory on the bus, the chip on the machine's clock,
        /// and the video BIOS at C0000h.
        /// </remarks>
        /// <exception cref="InvalidOperationException">
        /// Thrown when the ROM slot holds no image, or one that is not a 32 KB option ROM.
        /// </exception>
        public void Install(IIsaSlot slot, IsaJumperSettings settings, IsaCardRoms roms)
        {
            if (slot == null) throw new ArgumentNullException(nameof(slot));
            if (roms == null) throw new ArgumentNullException(nameof(roms));
            if (!roms.TryGet(BiosRomSlot, out byte[]? image) || image == null)
            {
                throw new InvalidOperationException("The Cirrus CL-GD5428 card has no video BIOS: neither " + BiosFile141 + " nor "
                    + BiosFile121 + " was found (ROM " + IsaCardRoms.SlotName(CardId, BiosRomSlot) + ").");
            }
            string? problem = CheckBiosImage(image);
            if (problem != null)
            {
                throw new InvalidOperationException("The Cirrus CL-GD5428 card cannot use its ROM: " + problem);
            }
            _chip.SetInstalledMemory(MemoryBytes(settings));
            _biosImage = (byte[])image.Clone();
            _slot = slot;
            slot.MapIo(_chip);
            slot.MapMemory(_chip);
            slot.Clock(_chip, _clockHz, "Cirrus CL-GD5428 video");
            slot.MapOptionRom(BiosAddress, _biosImage, BiosName);
        }

        /// <summary>
        /// Gets the display memory a setting of the card fits, in bytes.
        /// </summary>
        /// <param name="settings">
        /// The card's settings.
        /// </param>
        /// <returns>
        /// 1 MB or 2 MB.
        /// </returns>
        public static int MemoryBytes(IsaJumperSettings settings)
        {
            if (settings == null) throw new ArgumentNullException(nameof(settings));
            return string.Equals(settings.Get(MemoryJumper), "2M", StringComparison.OrdinalIgnoreCase)
                ? CirrusGd5428.MaxMemoryBytes
                : CirrusGd5428.MemoryBytes;
        }

        /// <inheritdoc/>
        public void Uninstall()
        {
            _slot = null;
            _biosImage = Array.Empty<byte>();
        }

        /// <inheritdoc/>
        /// <remarks>
        /// RESET DRV is the chip's RESET pin: every register to its reset value, the extensions
        /// locked.
        /// </remarks>
        public void Reset()
        {
            _chip.Reset();
        }
    }
}
