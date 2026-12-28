//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Abstractions;
using RetroCore.Abstractions.Chips;
using RetroCore.SystemBus;

namespace RetroCore.Chips.Sun.Tests
{
    /// <summary>
    /// The cgthree against Sun's S4-Video data sheet (960-1043-03) and the timing its own FCode
    /// programs ("cg3.fth 1.2 89/02/24", store-defaults).
    /// </summary>
    [TestFixture]
    public class SunCgThreeTests
    {
        private const uint RegisterBase = 0x1040_0000u;
        private const uint VideoBase = 0x1080_0000u;
        private const uint DacAddress = RegisterBase + 0x00;
        private const uint DacPalette = RegisterBase + 0x04;
        private const uint DacControl = RegisterBase + 0x08;
        private const uint MasterControl = RegisterBase + 0x10;
        private const uint Status = RegisterBase + 0x11;
        private const byte VideoOn = 0x60;
        private const byte VideoAndInterruptOn = 0xE0;

        [Test]
        public void Parts_HaveTheSizesOfTheDataSheet()
        {
            SunCgThree chip = Make();

            Assert.That(chip.StartAddress, Is.EqualTo(RegisterBase));
            Assert.That(chip.EndAddress, Is.EqualTo(RegisterBase + 0x1F), "16 bytes of RAMDAC and 16 registers");
            Assert.That(chip.Vram.StartAddress, Is.EqualTo(VideoBase));
            Assert.That(chip.Vram.Size, Is.EqualTo(0x10_0000u), "a megabyte of RAM");
        }

        [Test]
        public void IsMappedAddress_EndsWithEachPart()
        {
            SunCgThree chip = Make();

            Assert.That(chip.IsMappedAddress(RegisterBase - 1), Is.False);
            Assert.That(chip.IsMappedAddress(RegisterBase), Is.True);
            Assert.That(chip.IsMappedAddress(RegisterBase + 0x1F), Is.True);
            Assert.That(chip.IsMappedAddress(RegisterBase + 0x20), Is.False);
            Assert.That(chip.Vram.IsMappedAddress(VideoBase - 1), Is.False);
            Assert.That(chip.Vram.IsMappedAddress(VideoBase + 0xF_FFFF), Is.True);
            Assert.That(chip.Vram.IsMappedAddress(VideoBase + 0x10_0000), Is.False);
        }

        [Test]
        public void Vram_KeepsItsFirstAndLastByte()
        {
            SunCgThree chip = Make();

            chip.Vram.WriteByte(VideoBase, 0x42);
            chip.Vram.WriteByte(VideoBase + 0xF_FFFF, 0xA5);

            Assert.That(chip.Vram.ReadByte(VideoBase), Is.EqualTo(0x42));
            Assert.That(chip.Vram.ReadByte(VideoBase + 0xF_FFFF), Is.EqualTo(0xA5));
        }

        [Test]
        public void Palette_CyclesThroughRedGreenBlue_AndStepsTheAddress()
        {
            SunCgThree chip = Make();

            WritePalette(chip, 5, 0x11, 0x22, 0x33);

            Assert.That(chip.ReadByte(DacAddress), Is.EqualTo(6), "the blue value steps the address");
            chip.WriteByte(DacAddress, 5);
            Assert.That(chip.ReadByte(DacPalette), Is.EqualTo(0x11));
            Assert.That(chip.ReadByte(DacPalette), Is.EqualTo(0x22));
            Assert.That(chip.ReadByte(DacPalette), Is.EqualTo(0x33));
        }

        [Test]
        public void PaletteEntry_IsStoredOnlyWithItsBlueValue()
        {
            SunCgThree chip = Make();
            WritePalette(chip, 5, 0x11, 0x22, 0x33);

            chip.WriteByte(DacAddress, 5);
            chip.WriteByte(DacPalette, 0xAA);
            chip.WriteByte(DacPalette, 0xBB);
            chip.WriteByte(DacAddress, 5);

            Assert.That(chip.ReadByte(DacPalette), Is.EqualTo(0x11));
            Assert.That(chip.ReadByte(DacPalette), Is.EqualTo(0x22));
        }

        [Test]
        public void FourPaletteEntries_FitInThreeFullwords()
        {
            // "The data must be packed into bytes in the order RGBRGBRGBRGB; 3 fullwords will hold 4
            // palette entries": the four bytes of the palette word all reach the palette.
            SunCgThree chip = Make();
            chip.WriteByte(DacAddress, 0x10);

            for (uint i = 0; i < 12; i++)
            {
                chip.WriteByte(DacPalette + (i & 3), (byte)(i + 1));
            }

            chip.WriteByte(DacAddress, 0x13);
            Assert.That(chip.ReadByte(DacPalette), Is.EqualTo(10));
            Assert.That(chip.ReadByte(DacPalette), Is.EqualTo(11));
            Assert.That(chip.ReadByte(DacPalette), Is.EqualTo(12));
        }

        [Test]
        public void PeekOfThePalette_DoesNotStep()
        {
            SunCgThree chip = Make();
            WritePalette(chip, 7, 0x11, 0x22, 0x33);
            chip.WriteByte(DacAddress, 7);

            Assert.That(chip.PeekByte(DacPalette), Is.EqualTo(0x11));
            Assert.That(chip.PeekByte(DacPalette), Is.EqualTo(0x11));
            Assert.That(chip.ReadByte(DacPalette), Is.EqualTo(0x11));
            Assert.That(chip.PeekByte(DacPalette), Is.EqualTo(0x22), "a read does step");
        }

        [Test]
        public void DacControlRegisters_AreNamedByTheAddressRegister()
        {
            // init-dac in the FCode writes 0xFF, 0, 0x70 and 0 to control registers 4 to 7.
            SunCgThree chip = Make();
            byte[] values = { 0xFF, 0x00, 0x70, 0x00 };

            for (int i = 0; i < values.Length; i++)
            {
                chip.WriteByte(DacAddress, (byte)(4 + i));
                chip.WriteByte(DacControl, values[i]);
            }

            chip.WriteByte(DacAddress, 6);
            Assert.That(chip.ReadByte(DacControl), Is.EqualTo(0x70));
            Assert.That(chip.ReadByte(DacAddress), Is.EqualTo(6), "the control port does not step the address");
        }

        [Test]
        public void TimingRegisters_ReadBack_AndVbshHasFourBits()
        {
            SunCgThree chip = Make();

            chip.WriteByte(RegisterBase + 0x14, 0xBB);
            chip.WriteByte(RegisterBase + 0x19, 0xF3);
            chip.WriteByte(RegisterBase + 0x1F, 0x01);

            Assert.That(chip.ReadByte(RegisterBase + 0x14), Is.EqualTo(0xBB));
            Assert.That(chip.ReadByte(RegisterBase + 0x19), Is.EqualTo(0x03), "the four high order bits are read as zero");
            Assert.That(chip.ReadByte(RegisterBase + 0x1F), Is.EqualTo(0x01));
        }

        [Test]
        public void TheScreen_IsBlackUntilVideoEnable_AndAgainAfterReset()
        {
            SunCgThree chip = Make();
            WritePalette(chip, 0x42, 0x10, 0x20, 0x30);
            chip.Vram.WriteByte(VideoBase, 0x42);
            Assert.That(chip.ReadByte(MasterControl), Is.Zero, "cleared on power-on reset");
            Assert.That(((IDisplayChip)chip).GetDisplayBuffer()![0], Is.EqualTo(0xFF00_0000u));

            chip.WriteByte(MasterControl, VideoOn);
            Assert.That(((IDisplayChip)chip).GetDisplayBuffer()![0], Is.EqualTo(0xFF10_2030u));

            chip.Reset();
            Assert.That(chip.VideoEnabled, Is.False);
            Assert.That(chip.Vram.ReadByte(VideoBase), Is.Zero);
        }

        [Test]
        public void ThePicture_Is1152By900_OneBytePerPixel()
        {
            SunCgThree chip = Make();
            chip.WriteByte(MasterControl, VideoOn);
            WritePalette(chip, 1, 0xFF, 0xFF, 0xFF);
            chip.Vram.WriteByte(VideoBase + (1152 * 899) + 1151, 1);

            uint[] picture = ((IDisplayChip)chip).GetDisplayBuffer()!;

            Assert.That(((IDisplayChip)chip).Capabilities.Width, Is.EqualTo(1152));
            Assert.That(((IDisplayChip)chip).Capabilities.Height, Is.EqualTo(900));
            Assert.That(picture, Has.Length.EqualTo(1152 * 900));
            Assert.That(picture[^1], Is.EqualTo(0xFFFF_FFFFu), "the last pixel");
            Assert.That(picture[^2], Is.EqualTo(0xFF00_0000u));
        }

        [Test]
        public void Interrupt_ComesWithTheVerticalBlank_AndAWriteToStatusClearsIt()
        {
            SunCgThree chip = Make();
            bool line = false;
            int changes = 0;
            chip.OnIRQ += state =>
            {
                line = state;
                changes++;
            };

            chip.WriteByte(MasterControl, VideoAndInterruptOn);
            Assert.That(line, Is.False, "not before the frame ends");
            chip.Tick();
            chip.Tick();
            Assert.That(line, Is.True);
            Assert.That(changes, Is.EqualTo(1), "the line stays up until it is cleared");
            Assert.That(chip.ReadByte(Status) & 0x80, Is.EqualTo(0x80));
            Assert.That(line, Is.True, "a read does not clear it");

            chip.WriteByte(Status, 0);
            Assert.That(line, Is.False);
            Assert.That(chip.ReadByte(Status) & 0x80, Is.Zero);
        }

        [TestCase(0x60, Description = "interrupt enable off")]
        [TestCase(0xC0, Description = "timing enable off")]
        public void Interrupt_NeedsItsEnableAndTheTiming(byte control)
        {
            SunCgThree chip = Make();
            bool line = false;
            chip.OnIRQ += state => line = state;

            chip.WriteByte(MasterControl, control);
            chip.Tick();

            Assert.That(line, Is.False);
            Assert.That(chip.ReadByte(Status) & 0x80, Is.Zero);
        }

        [Test]
        public void Tick_GivesOneNewFrame()
        {
            SunCgThree chip = Make();
            int vsyncs = 0;
            chip.OnVsync += _ => vsyncs++;

            chip.Tick();

            Assert.That(((IDisplayChip)chip).HasNewFrame, Is.True);
            Assert.That(((IDisplayChip)chip).HasNewFrame, Is.False, "reading it clears it");
            Assert.That(vsyncs, Is.EqualTo(1));
        }

        [Test]
        public void Tick_OfADisabledChip_DoesNothing()
        {
            SunCgThree chip = Make();
            chip.IsEnabled = false;
            int vsyncs = 0;
            chip.OnVsync += _ => vsyncs++;

            chip.Tick();

            Assert.That(((IDisplayChip)chip).HasNewFrame, Is.False);
            Assert.That(vsyncs, Is.Zero);
        }

        [Test]
        public void OnABus_RegistersAndVideoMemoryAnswer()
        {
            SunCgThree chip = Make();
            ISystemBus bus = new MachineBuilder()
                .Memory()
                    .Ram(0x0000_0000u, 0x0FFF_FFFFu, "Main RAM", useFastPath: false)
                    .Chip(chip, "CGTHREE")
                .Build();
            bus.AttachMemoryDevice(chip.Vram);

            bus.WriteMemory(MasterControl, VideoOn);
            bus.WriteMemory(DacAddress, 0x01);
            bus.WriteMemory(DacPalette, 0x40);
            bus.WriteMemory(DacPalette, 0x50);
            bus.WriteMemory(DacPalette, 0x60);
            bus.WriteMemory(VideoBase, 0x01);

            Assert.That(((IDisplayChip)chip).GetDisplayBuffer()![0], Is.EqualTo(0xFF40_5060u));
        }

        private static SunCgThree Make()
        {
            SunCgThree chip = new SunCgThree();
            chip.SetRegisterBaseAddress(RegisterBase);
            chip.SetVramBaseAddress(VideoBase);
            return chip;
        }

        private static void WritePalette(SunCgThree chip, byte entry, byte red, byte green, byte blue)
        {
            chip.WriteByte(DacAddress, entry);
            chip.WriteByte(DacPalette, red);
            chip.WriteByte(DacPalette, green);
            chip.WriteByte(DacPalette, blue);
        }
    }
}
