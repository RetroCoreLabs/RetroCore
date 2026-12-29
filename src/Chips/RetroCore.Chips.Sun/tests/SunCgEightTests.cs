//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Chips.Sun.Tests
{
    /// <summary>
    /// The CG8: its place in the P4 connector, its three RAMDACs in both ways of writing them (Brooktree
    /// Product Databook 1989, pages 5-21 and 5-28), and what the screen shows.
    /// </summary>
    [TestFixture]
    public class SunCgEightTests
    {
        private const uint Dac = 0xFF20_0000;
        private const uint P4 = 0xFF30_0000;
        private const uint Colour = 0xFF80_0000;
        private const uint Address = 0;
        private const uint Palette = 4;
        private const uint Control = 8;
        private const uint Overlay = 12;

        private static SunCgEight Make()
        {
            SunCgEight card = new SunCgEight();
            card.SetRegisterBaseAddress(Dac);
            card.SetOverlayBaseAddress(0xFF40_0000);
            card.SetEnableBaseAddress(0xFF60_0000);
            card.SetColorBaseAddress(Colour);
            return card;
        }

        private static void Write(SunCgEight card, uint port, uint word)
        {
            for (uint i = 0; i < 4; i++) card.WriteByte(Dac + port + i, (byte)(word >> (int)(24 - 8 * i)));
        }

        private static uint Read(SunCgEight card, uint port)
        {
            uint word = 0;
            for (uint i = 0; i < 4; i++) word = word << 8 | card.ReadByte(Dac + port + i);
            return word;
        }

        private static void SetControl(SunCgEight card, uint register, uint value)
        {
            Write(card, Address, register * 0x010101);
            Write(card, Control, value * 0x010101);
        }

        // Palettes that change each value in a different way, and the palette on with both overlay inputs.
        private static SunCgEight MakeWithPalettes()
        {
            SunCgEight card = Make();
            SetControl(card, 7, 0);
            SetControl(card, 6, 0x43);
            SetControl(card, 4, 0xFF);
            Write(card, Address, 0);
            for (uint i = 0; i < 256; i++) Write(card, Palette, (255 - i) << 16 | (i ^ 0x55) << 8 | i);
            Write(card, Address, 0);
            Write(card, Overlay, 0x000000);
            Write(card, Overlay, 0xFFFFFF);
            Write(card, Overlay, 0x00FF00);
            Write(card, Overlay, 0x123456);
            return card;
        }

        [Test]
        public void TheP4Register_SaysTwentyFourBits()
        {
            SunCgEight card = Make();
            Assert.That(card.ReadByte(P4), Is.EqualTo(0x45));
            Assert.That(card.Color.EndAddress, Is.EqualTo(Colour + 1152 * 900 * 4 - 1));
            Assert.That(card.IsMappedAddress(Dac), Is.True);
            Assert.That(card.IsMappedAddress(Dac - 1), Is.False);
        }

        // A pixel is an unused byte, blue, green and red (pixrect.h, union fbunit).
        [Test]
        public void APixel_GoesThroughThreePalettes()
        {
            SunCgEight card = MakeWithPalettes();
            uint at = Colour + (1152 * 5 + 7) * 4;
            card.Color.WriteByte(at, 0xEE);
            card.Color.WriteByte(at + 1, 0x10);
            card.Color.WriteByte(at + 2, 0x20);
            card.Color.WriteByte(at + 3, 0x30);

            uint[] picture = card.GetDisplayBuffer()!;
            Assert.That(picture[1152 * 5 + 7], Is.EqualTo(0xFF30_75EFu));
            Assert.That(picture[1152 * 5 + 8], Is.EqualTo(0xFF00_55FFu), "a pixel of zero");
        }

        [Test]
        public void TheReadMask_HoldsBitsBack()
        {
            SunCgEight card = MakeWithPalettes();
            SetControl(card, 4, 0x0F);
            card.Color.WriteByte(Colour + 3, 0x37);
            Assert.That(card.GetDisplayBuffer()![0] >> 16 & 0xFF, Is.EqualTo(0x07));
        }

        // Enable is the low overlay input and overlay the high one, so 1 to 3 are the overlay colours.
        [Test]
        public void TheOverlay_CoversThePicture()
        {
            SunCgEight card = MakeWithPalettes();
            card.Enable.WriteByte(card.Enable.StartAddress, 0b0110_0000);
            card.Overlay.WriteByte(card.Overlay.StartAddress, 0b0011_0000);

            uint[] picture = card.GetDisplayBuffer()!;
            Assert.That(picture[0], Is.EqualTo(0xFF00_55FFu));
            Assert.That(picture[1], Is.EqualTo(0xFFFF_FFFFu));
            Assert.That(picture[2], Is.EqualTo(0xFF56_3412u));
            Assert.That(picture[3], Is.EqualTo(0xFF00_FF00u));

            SetControl(card, 6, 0x40);
            Assert.That(card.GetDisplayBuffer()![1], Is.EqualTo(0xFF00_55FFu), "overlay inputs off");
            SetControl(card, 6, 0x00);
            Assert.That(card.GetDisplayBuffer()![1], Is.EqualTo(0xFF00_0000u), "palette off: overlay colour 0");
        }

        [Test]
        public void NormalMode_OneAccessIsOneEntry()
        {
            SunCgEight card = MakeWithPalettes();
            Write(card, Address, 0x101010);
            Assert.That(Read(card, Palette), Is.EqualTo(0x00EF4510u));
            Assert.That(Read(card, Palette), Is.EqualTo(0x00EE4411u));
            Assert.That(Read(card, Address), Is.EqualTo(0x00121212u));
        }

        // The test register's D0, D1 and D2: an entry is three accesses and the chip takes its own one.
        [TestCase(1u, 0x11u)]
        [TestCase(2u, 0x22u)]
        [TestCase(4u, 0x33u)]
        public void RgbMode_TheChipTakesItsOwnAccess(uint channel, uint expected)
        {
            SunCgEight card = MakeWithPalettes();
            SetControl(card, 7, channel);
            Write(card, Address, 0x202020);
            Write(card, Palette, 0x111111);
            Write(card, Palette, 0x222222);
            Assert.That(Read(card, Address), Is.EqualTo(0x00202020u), "the entry is not full yet");
            Write(card, Address, 0x202020);
            Write(card, Palette, 0x111111);
            Write(card, Palette, 0x222222);
            Write(card, Palette, 0x333333);
            SetControl(card, 7, 0);
            Write(card, Address, 0x202020);
            Assert.That(Read(card, Palette), Is.EqualTo(expected * 0x010101));
            Assert.That(Read(card, Palette), Is.EqualTo(0x00DE7421u), "the next entry is as it was");
        }

        [Test]
        public void ADebuggersLook_StepsNothing()
        {
            SunCgEight card = MakeWithPalettes();
            Write(card, Address, 0x101010);
            card.PeekByte(Dac + Palette + 3);
            Assert.That(Read(card, Palette), Is.EqualTo(0x00EF4510u));
        }

        [Test]
        public void AResetClearsThePlanes_AndKeepsThePalettes()
        {
            SunCgEight card = MakeWithPalettes();
            card.Color.WriteByte(Colour + 3, 0x30);
            card.Reset();
            Assert.That(card.GetDisplayBuffer()![0], Is.EqualTo(0xFF00_55FFu));
        }

        [Test]
        public void VideoOff_IsBlack()
        {
            SunCgEight card = MakeWithPalettes();
            card.WriteByte(P4 + 3, 0);
            Assert.That(card.GetDisplayBuffer()![0], Is.EqualTo(0xFF00_0000u));
        }
    }
}
