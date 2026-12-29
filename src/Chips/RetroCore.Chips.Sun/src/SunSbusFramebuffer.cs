//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;

namespace RetroCore.Chips.Sun
{
    /// <summary>
    /// One framebuffer in an SBus slot: its registers, its video memory and its own FCode PROM.
    /// </summary>
    /// <remarks>
    /// <para><b>What belongs to the card</b></para>
    /// The boot PROM finds an SBus card by reading the FCode PROM at card offset 0, and the FCode
    /// says where on the card the rest is. So the three parts go on and off a machine's bus
    /// together, and the card says at which offsets.
    /// <para><b>What belongs to the machine</b></para>
    /// The machine chooses the slot, puts <see cref="Registers"/>, <see cref="VideoMemory"/> and
    /// <see cref="Prom"/> on its bus, and ticks the card once per vertical sync.
    /// <para><b>A framebuffer without a PROM</b></para>
    /// <see cref="Prom"/> stays null when the image is not at hand, and always on a board whose
    /// boot PROM carries the driver itself (the IPX, the LX). Card offset 0 is then empty.
    /// <para><b>Not modelled</b></para>
    /// The time an access to the card's PROM takes. The access time of the PROM on these cards is
    /// not known here, so no wait is charged for it.
    /// </remarks>
    public sealed class SunSbusFramebuffer : ISchedulableDevice
    {
        /// <summary>
        /// The size of the TurboGX+ FCode PROM (Sun 501-2253): "/prom 8000" in its own FCode.
        /// </summary>
        public const int TurboGxPlusPromSize = 0x8000;

        /// <summary>
        /// Where the cgsix register window starts in the slot: the RAMDAC, "dac-map" in the
        /// TurboGX+ FCode. The FHC and THC ("fhc-thc-map", 0x300000) and the FBC and TEC
        /// ("fbc-map", 0x700000) are inside the same window.
        /// </summary>
        public const uint CgSixRegisterOffset = 0x0020_0000;

        /// <summary>
        /// Where the cgsix frame buffer starts in the slot: "fb-map" in the TurboGX+ FCode.
        /// </summary>
        public const uint CgSixVideoMemoryOffset = 0x0080_0000;

        /// <summary>
        /// The size of the cgthree FCode PROM (Sun 501-1415), from its image; the FCode in it is 0x6B3 bytes.
        /// </summary>
        public const int CgThreePromSize = 0x0800;

        /// <summary>
        /// Where the registers of the cgthree and the bwtwo start in the slot (S4-Video data sheet,
        /// page 5; "s4video-map" in the cgthree's FCode; the bwtwo driver in the IPC's boot PROM).
        /// </summary>
        public const uint S4VideoRegisterOffset = 0x0040_0000;

        /// <summary>
        /// Where the video memory of the cgthree and the bwtwo starts in the slot (the same sources).
        /// </summary>
        public const uint S4VideoMemoryOffset = 0x0080_0000;

        // 1 MB, enough for one 1152x900 picture of 8 bits. Sun's manual of the GX cards (800-5114-10,
        // section 6.1) lists cards with 1, 2 and 4 MB. ASSUMPTION: which of them the TurboGX+ 501-2253
        // is, was not found. Its FCode's 1280x1024 and 1600x1280 modes need more and are not tried.
        private const uint DefaultVideoMemoryBytes = 0x0010_0000;

        private readonly uint _slotBase;
        private readonly int _promSize;
        private readonly ISchedulableDevice _verticalSync;

        /// <summary>
        /// Builds a card from its chip and its video memory, both already at their addresses.
        /// </summary>
        /// <param name="slotBase">
        /// The first physical address of the SBus slot.
        /// </param>
        /// <param name="chip">
        /// The framebuffer chip. It is also the card's register window.
        /// </param>
        /// <param name="videoMemory">
        /// The card's video memory.
        /// </param>
        /// <param name="promSize">
        /// The size of the card's FCode PROM in bytes, or 0 when no PROM is known for the card.
        /// </param>
        /// <exception cref="ArgumentException">
        /// <paramref name="chip"/> has no register window, or cannot be ticked and so would never
        /// signal a frame.
        /// </exception>
        public SunSbusFramebuffer(uint slotBase, IDisplayChip chip, IMemoryDevice videoMemory, int promSize)
        {
            if (chip is not IMemoryDevice registers)
            {
                throw new ArgumentException($"{chip.GetType().Name} has no register window to put on the bus.", nameof(chip));
            }
            if (chip is not ISchedulableDevice verticalSync)
            {
                throw new ArgumentException($"{chip.GetType().Name} cannot be scheduled, so it would never signal a frame.", nameof(chip));
            }
            _slotBase = slotBase;
            _promSize = promSize;
            _verticalSync = verticalSync;
            Chip = chip;
            Registers = registers;
            VideoMemory = videoMemory;
        }

        /// <summary>
        /// The framebuffer chip.
        /// </summary>
        public IDisplayChip Chip { get; }

        /// <summary>
        /// The card's register window.
        /// </summary>
        public IMemoryDevice Registers { get; }

        /// <summary>
        /// The card's video memory.
        /// </summary>
        public IMemoryDevice VideoMemory { get; }

        /// <summary>
        /// The card's FCode PROM at card offset 0, or null while none is fitted.
        /// </summary>
        public BytewideEprom? Prom { get; private set; }

        /// <summary>
        /// True when the card takes an FCode PROM and has none yet.
        /// </summary>
        public bool NeedsProm => _promSize != 0 && Prom == null;

        /// <summary>
        /// Builds a cgsix (GX) at the layout the TurboGX+ FCode gives.
        /// </summary>
        /// <param name="slotBase">
        /// The first physical address of the SBus slot.
        /// </param>
        /// <param name="name">
        /// The chip's name.
        /// </param>
        /// <param name="promSize">
        /// <see cref="TurboGxPlusPromSize"/> for the TurboGX+ card, 0 for a GX on the board, which
        /// has no PROM of its own.
        /// </param>
        /// <param name="vramBytes">
        /// The video memory fitted, 1 MB when not given.
        /// </param>
        /// <returns>
        /// The card, without its PROM image.
        /// </returns>
        public static SunSbusFramebuffer CreateCgSix(uint slotBase, string name, int promSize, uint vramBytes = DefaultVideoMemoryBytes)
        {
            // cpuType 0: the FHC configuration register reports a SPARC host. The default
            // (1, MC68020) is the Sun-3 P4 card.
            SunCgSix gx = new SunCgSix(cpuType: 0, name: name, vramBytes: vramBytes);
            gx.SetRegisterBaseAddress(slotBase + CgSixRegisterOffset);
            gx.SetVramBaseAddress(slotBase + CgSixVideoMemoryOffset);
            return new SunSbusFramebuffer(slotBase, gx, gx.Vram, promSize);
        }

        /// <summary>
        /// Builds a cgthree at the layout of Sun's S4-Video data sheet.
        /// </summary>
        /// <param name="slotBase">
        /// The first physical address of the SBus slot.
        /// </param>
        /// <param name="name">
        /// The chip's name.
        /// </param>
        /// <param name="promSize">
        /// The size of the card's FCode PROM: <see cref="CgThreePromSize"/> for the real card.
        /// </param>
        /// <returns>
        /// The card, without its PROM image.
        /// </returns>
        public static SunSbusFramebuffer CreateCgThree(uint slotBase, string name, int promSize)
        {
            SunCgThree cgThree = new SunCgThree(name);
            cgThree.SetRegisterBaseAddress(slotBase + S4VideoRegisterOffset);
            cgThree.SetVramBaseAddress(slotBase + S4VideoMemoryOffset);
            return new SunSbusFramebuffer(slotBase, cgThree, cgThree.Vram, promSize);
        }

        /// <summary>
        /// Builds a monochrome bwtwo at the layout of the driver in the IPC's boot PROM.
        /// </summary>
        /// <param name="slotBase">
        /// The first physical address of the SBus slot.
        /// </param>
        /// <param name="name">
        /// The chip's name.
        /// </param>
        /// <returns>
        /// The card. It takes no PROM: on the IPC the driver is in the boot PROM, and no image of a
        /// bwtwo card's PROM was found.
        /// </returns>
        public static SunSbusFramebuffer CreateBwTwo(uint slotBase, string name)
        {
            SunBwTwo bwTwo = new SunBwTwo(SunBwTwo.BwTwoType.SBus, name: name);
            bwTwo.SetRegisterBaseAddress(slotBase + S4VideoRegisterOffset);
            bwTwo.SetVramBaseAddress(slotBase + S4VideoMemoryOffset);
            return new SunSbusFramebuffer(slotBase, bwTwo, bwTwo.Vram, promSize: 0);
        }

        /// <summary>
        /// Fits the card's FCode PROM.
        /// </summary>
        /// <remarks>
        /// An image of the wrong size is refused rather than padded: it is another card's PROM or
        /// a broken file.
        /// </remarks>
        /// <param name="image">
        /// The PROM contents.
        /// </param>
        /// <param name="source">
        /// Where the image came from, for the error message.
        /// </param>
        /// <exception cref="InvalidOperationException">
        /// The card takes no PROM, or has one already.
        /// </exception>
        /// <exception cref="InvalidDataException">
        /// The image is not the size of the card's PROM.
        /// </exception>
        public void FitProm(byte[] image, string source)
        {
            if (!NeedsProm)
            {
                throw new InvalidOperationException(
                    $"{Chip.Name} " + (Prom != null ? "has its FCode PROM already." : "takes no FCode PROM."));
            }
            if (image.Length != _promSize)
            {
                throw new InvalidDataException(
                    $"The FCode PROM {source} is {image.Length} bytes; the PROM of {Chip.Name} is {_promSize} bytes.");
            }
            Prom = new BytewideEprom(_slotBase, image, "SBus card PROM");
        }

        /// <summary>
        /// One vertical sync.
        /// </summary>
        /// <param name="tick">
        /// The scheduler tick.
        /// </param>
        public void Clock(in SchedulerTick tick) => _verticalSync.Clock(tick);

        /// <summary>
        /// The SBus reset.
        /// </summary>
        public void Reset()
        {
            Chip.Reset();
            Prom?.Reset();
        }
    }
}
