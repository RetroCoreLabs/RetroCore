//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Chips.Ibm.Video;
using NUnit.Framework;

namespace RetroCore.Machines.PCXT.Tests
{
    /// <summary>
    /// Exercises the CGA bitmap graphics modes (320×200 4-colour and 640×200
    /// mono) end-to-end through the machine: switch the CGA card to a graphics
    /// mode via its mode-control port, write a pixel pattern into CGA video RAM
    /// (0xB8000) through the bus, and verify the card renders it to the
    /// framebuffer. Needs no BIOS ROM — the card and VRAM are driven directly,
    /// so it runs deterministically on any host.
    /// </summary>
    [TestFixture]
    public class CgaGraphicsTests
    {
        private const uint CgaModeControlPort = 0x3D8;
        private const uint CgaVramBase = 0xB8000;

        private static IbmPcVideoCard CgaCardOn(out PcXtMachine machine)
        {
            machine = new PcXtMachine();
            machine.ConfigureFromArgs(new[] { "--video=cga" });
            Assert.That(machine.Video.IsMda, Is.False, "--video=cga should make the CGA card the active display");
            return machine.Video;
        }

        [Test]
        public void Cga_640x200_graphics_renders_set_bits_white()
        {
            IbmPcVideoCard card = CgaCardOn(out PcXtMachine machine);

            // Mode control: graphics (0x02) + 640x200 high-res (0x10).
            card.WritePort(CgaModeControlPort, 0x12);
            Assert.That(card.IsGraphicsMode, Is.True);
            Assert.That(card.Capabilities.Width, Is.EqualTo(640));
            Assert.That(card.Capabilities.Height, Is.EqualTo(200));

            // Set the first display byte (scanline 0, pixels 0-7) all on.
            machine.Bus.WriteMemory(CgaVramBase, 0xFF);

            uint[]? fb = card.GetDisplayBuffer();
            Assert.That(fb, Is.Not.Null);
            Assert.That(fb!.Length, Is.EqualTo(640 * 200));
            for (int x = 0; x < 8; x++)
                Assert.That(fb[x], Is.EqualTo(0xFFFFFFFFu), $"640x200 set bit {x} should be white");
        }

        [Test]
        public void Cga_320x200_graphics_renders_palette_colour()
        {
            IbmPcVideoCard card = CgaCardOn(out PcXtMachine machine);

            // Mode control: graphics (0x02), low-res (no 0x10) → 320x200 4-colour.
            card.WritePort(CgaModeControlPort, 0x02);
            Assert.That(card.IsGraphicsMode, Is.True);
            Assert.That(card.Capabilities.Width, Is.EqualTo(320));
            Assert.That(card.Capabilities.Height, Is.EqualTo(200));

            // 0xFF = four 2-bit pixels all = colour index 3 (the brightest palette entry).
            machine.Bus.WriteMemory(CgaVramBase, 0xFF);

            uint[]? fb = card.GetDisplayBuffer();
            Assert.That(fb, Is.Not.Null);
            Assert.That(fb!.Length, Is.EqualTo(320 * 200));
            // The four pixels rendered from 0xFF must be a non-black palette colour.
            for (int x = 0; x < 4; x++)
                Assert.That(fb[x], Is.Not.EqualTo(0xFF000000u), $"320x200 pixel {x} should be a foreground palette colour");
        }

        [Test]
        public void Cga_blank_graphics_screen_is_black()
        {
            IbmPcVideoCard card = CgaCardOn(out PcXtMachine _);
            card.WritePort(CgaModeControlPort, 0x12); // 640x200, VRAM left zero

            uint[]? fb = card.GetDisplayBuffer();
            Assert.That(fb, Is.Not.Null);
            Assert.That(fb![0], Is.EqualTo(0xFF000000u), "an all-zero CGA bitmap renders black");
        }
    }
}
