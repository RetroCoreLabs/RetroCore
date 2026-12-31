//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Ibm.Video;
using RetroCore.Chips.Ibm.Video.Vga;

namespace RetroCore.Chips.Ibm.Tests
{
    /// <summary>
    /// The registers behind the index registers of the PC display adapters, as the chip tools show them.
    /// </summary>
    [TestFixture]
    [Category("ChipDecoration")]
    public class VideoRegisterLookTests
    {
        private static void LookAtAll(object chip)
        {
            ChipRegisterDescriptor[] registers = ChipRegisterInspection.DescribeRegisters(chip);
            for (int i = 0; i < registers.Length; i++)
            {
                ChipRegisterInspection.TryReadRegister(chip, registers[i], 0, live: false, out _, out _);
            }
        }

        /// <summary>
        /// The 6845 on the card shows all its registers, and the one selected stays selected.
        /// </summary>
        [Test]
        public void CrtcRegisters_ShowWithoutBeingSelected()
        {
            IbmPcVideoCard card = new IbmPcVideoCard(PcVideoAdapter.Cga);
            for (byte r = 0; r < 16; r++)
            {
                card.WritePort(0x3D4, r);
                card.WritePort(0x3D5, (byte)(r + 1));
            }
            card.WritePort(0x3D4, 1);
            LookAtAll(card);
            for (int r = 0; r < 16; r++)
            {
                Assert.That(card.PeekIndirectRegister(0, r), Is.EqualTo(r + 1), $"R{r}");
            }
            Assert.That(card.ReadPort(0x3D4), Is.EqualTo(1));
        }

        /// <summary>
        /// A look at R16 and R17 does not clear the light pen flag, and a read of the CPU does.
        /// </summary>
        [Test]
        public void LightPenRegisters_ALookKeepsTheFlag()
        {
            RetroCore.Chips.Motorola.Video.MC6845.MC6845CRTC crtc =
                new RetroCore.Chips.Motorola.Video.MC6845.MC6845CRTC(0, 2, RetroCore.Chips.Motorola.Video.MC6845.CrtcVariant.R6545_1, "CRTC");
            crtc.StrobeLightPen(0x1234);
            Assert.That(crtc.PeekRegister(16), Is.EqualTo(0x12));
            Assert.That(crtc.PeekRegister(17), Is.EqualTo(0x34));
            Assert.That(crtc.ReadStatus() & 0x40, Is.EqualTo(0x40), "a look keeps the flag");
            crtc.SelectRegister(16);
            crtc.ReadRegister();
            Assert.That(crtc.ReadStatus() & 0x40, Is.EqualTo(0), "a read clears it");
        }

        /// <summary>
        /// The VGA list shows the registers and not the display memory.
        /// </summary>
        [Test]
        public void Vga_ShowsItsRegisters_AndNotTheDisplayMemory()
        {
            IbmVgaCard card = new IbmVgaCard();
            for (uint address = 0xA0000; address < 0xA0100; address++) card.WriteByte(address, 0xFF);
            card.WritePort(0x3D4, 1);
            card.WritePort(0x3D5, 0x4F);
            ChipRegisterDescriptor[] registers = ChipRegisterInspection.DescribeRegisters(card);
            Assert.That(registers.Length, Is.EqualTo(74));
            for (int i = 0; i < registers.Length; i++) Assert.That(registers[i].IsIndirect, registers[i].Name);
            Assert.That(card.PeekIndirectRegister(0, (int)VgaCardRegister.CrtcHorizontalDisplayEnd), Is.EqualTo(0x4F));
        }

        /// <summary>
        /// A look at the whole list between the index and the data at port 3C0 leaves the port waiting for data.
        /// </summary>
        [Test]
        public void Vga_ALookKeepsPort3C0WaitingForData()
        {
            IbmVgaCard card = new IbmVgaCard();
            card.ReadPort(0x3DA);
            card.WritePort(0x3C0, 0x05);
            LookAtAll(card);
            Assert.That(card.PeekIndirectRegister(0, (int)VgaCardRegister.AttributeWriteState), Is.EqualTo(1));
            card.WritePort(0x3C0, 0x2A);
            Assert.That(card.PeekIndirectRegister(0, (int)VgaCardRegister.AttributePalette5), Is.EqualTo(0x2A));
        }
    }
}
