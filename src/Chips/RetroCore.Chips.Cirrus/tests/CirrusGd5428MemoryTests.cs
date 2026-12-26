//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Expected values from the CL-GD542X Technical Reference Manual, January 1994: GR9/GRA/GRB
// pages 9-29 to 9-33, CR1B page 9-68, SR7 page 9-7, appendix D1 sections 8 and 9.
//

using RetroCore.Chips.Ibm.Video.Vga;
using NUnit.Framework;
using static RetroCore.Chips.Cirrus.Tests.CirrusGd5428RegisterTests;

namespace RetroCore.Chips.Cirrus.Tests
{
    /// <summary>
    /// The CL-GD5428's display memory: 1 MB, the two bank (offset) registers with 4 KB and 16 KB
    /// steps, dual banking at A8000h, the extended address wrap and packed-pixel addressing.
    /// </summary>
    [TestFixture]
    public class CirrusGd5428MemoryTests
    {
        [Test]
        public void TheChipHasOneMegabyte()
        {
            Assert.That(new CirrusGd5428().DisplayMemoryBytes, Is.EqualTo(1024 * 1024));
        }

        /// <summary>
        /// A card with the second bank: with SRF bit 7 set (OE* becomes RAS1*, TRM 9-12) a
        /// byte written 1 MB up through a 16 KB-step bank is its own byte, not the one at 0.
        /// </summary>
        [Test]
        public void TwoMegabytes_WithBankSelect_TheSecondMegabyteIsItsOwnMemory()
        {
            CirrusGd5428 chip = PackedWithWrap();
            chip.SetInstalledMemory(CirrusGd5428.MaxMemoryBytes);
            Assert.That(chip.DisplayMemoryBytes, Is.EqualTo(2 * 1024 * 1024));
            WriteSeq(chip, 0x0F, 0x98);
            Assert.That(chip.AddressedMemoryBytes, Is.EqualTo(2 * 1024 * 1024));
            WriteGfx(chip, 0x0B, 0x20);
            WriteGfx(chip, 0x09, 0x00);
            chip.WriteByte(0xA0010, 0x11);
            WriteGfx(chip, 0x09, 0x40);   // 0x40 x 16 KB = 1 MB
            chip.WriteByte(0xA0010, 0x22);
            Assert.That(chip.ReadByte(0xA0010), Is.EqualTo(0x22));
            Assert.That(PeekLinear(chip, 0x100010), Is.EqualTo(0x22));
            Assert.That(PeekLinear(chip, 0x000010), Is.EqualTo(0x11), "the first megabyte keeps its byte");
        }

        /// <summary>
        /// A card with one bank and SRF bit 7 set: the second megabyte has no DRAM, so a write
        /// there keeps nothing and a read gives the data pins' pull-ups, all ones (data book
        /// v7.0, table 1-5).
        /// </summary>
        [Test]
        public void OneMegabyte_WithBankSelect_TheSecondMegabyteReadsAllOnes()
        {
            CirrusGd5428 chip = PackedWithWrap();
            WriteSeq(chip, 0x0F, 0x98);
            WriteGfx(chip, 0x0B, 0x20);
            WriteGfx(chip, 0x09, 0x00);
            chip.WriteByte(0xA0010, 0x11);
            WriteGfx(chip, 0x09, 0x40);
            chip.WriteByte(0xA0010, 0x55);
            Assert.That(chip.ReadByte(0xA0010), Is.EqualTo(0xFF), "no DRAM on RAS1*");
            Assert.That(PeekLinear(chip, 0x000010), Is.EqualTo(0x11), "the write did not land in the first megabyte");
        }

        /// <summary>
        /// Without SRF bit 7 address bit 20 goes to no DRAM pin, so on a 2 MB card the upper
        /// megabyte is the lower one again.
        /// </summary>
        [Test]
        public void TwoMegabytes_WithoutBankSelect_TheAddressWrapsAtOneMegabyte()
        {
            CirrusGd5428 chip = PackedWithWrap();
            chip.SetInstalledMemory(CirrusGd5428.MaxMemoryBytes);
            WriteSeq(chip, 0x0F, 0x18);
            Assert.That(chip.AddressedMemoryBytes, Is.EqualTo(1024 * 1024));
            WriteGfx(chip, 0x0B, 0x20);
            WriteGfx(chip, 0x09, 0x40);
            chip.WriteByte(0xA0010, 0x33);
            Assert.That(PeekLinear(chip, 0x000010), Is.EqualTo(0x33));
        }

        /// <summary>
        /// The chip takes only the two sizes a CL-GD5428 card is built with.
        /// </summary>
        [Test]
        public void SetInstalledMemory_RefusesOtherSizes()
        {
            Assert.Throws<System.ArgumentOutOfRangeException>(() => new CirrusGd5428().SetInstalledMemory(512 * 1024));
        }

        [TestCase(0x01, 0x01000u)]
        [TestCase(0x10, 0x10000u)]
        [TestCase(0x80, 0x80000u)]
        [TestCase(0xFF, 0xFF000u)]
        public void Gr9_AddsItsValueAtAddressBit12_In4KSteps(int offset, uint expectedBase)
        {
            CirrusGd5428 chip = PackedWithWrap();
            WriteGfx(chip, 0x09, (byte)offset);
            chip.WriteByte(0xA0000 + 0x123, 0x5A);
            Assert.That(PeekLinear(chip, expectedBase + 0x123), Is.EqualTo(0x5A));
            Assert.That(chip.ReadByte(0xA0123), Is.EqualTo(0x5A), "the read goes through the same bank");
        }

        [Test]
        public void Grb5_Makes16KSteps_WithOffsetBits6To0()
        {
            CirrusGd5428 chip = PackedWithWrap();
            WriteGfx(chip, 0x0B, 0x20);
            WriteGfx(chip, 0x09, 0x10);
            chip.WriteByte(0xA0004, 0x77);
            Assert.That(PeekLinear(chip, 0x40004), Is.EqualTo(0x77), "0x10 at address bit 14 = 256 KB");

            WriteGfx(chip, 0x09, 0x90);   // bit 7 is not used with 16 KB steps
            chip.WriteByte(0xA0008, 0x66);
            Assert.That(PeekLinear(chip, 0x40008), Is.EqualTo(0x66));
        }

        [Test]
        public void DualBank_A0000ToA7FFF_UseGr9_A8000ToAFFFF_UseGra()
        {
            CirrusGd5428 chip = PackedWithWrap();
            WriteGfx(chip, 0x0B, 0x01);
            WriteGfx(chip, 0x09, 0x10);
            WriteGfx(chip, 0x0A, 0x20);
            chip.WriteByte(0xA0005, 0x11);
            chip.WriteByte(0xA8005, 0x22);
            Assert.That(PeekLinear(chip, 0x10005), Is.EqualTo(0x11), "lower 32 KB: GR9");
            Assert.That(PeekLinear(chip, 0x20005), Is.EqualTo(0x22), "upper 32 KB: GRA, CPU bit 15 not added");
        }

        [Test]
        public void DualBank_ReadsOneBankAndWritesTheOther_ForACopy()
        {
            // TRM D1-13: the two pages "can be accessed by the CPU for read and write operations.
            // This allows block transfer of data via repeat move string" instructions.
            CirrusGd5428 chip = PackedWithWrap();
            WriteGfx(chip, 0x0B, 0x01);
            WriteGfx(chip, 0x09, 0x30);
            chip.WriteByte(0xA0000, 0xAB);
            chip.WriteByte(0xA0001, 0xCD);
            WriteGfx(chip, 0x0A, 0x50);
            for (uint i = 0; i < 2; i++)
            {
                chip.WriteByte(0xA8000 + i, chip.ReadByte(0xA0000 + i));
            }
            Assert.That(PeekLinear(chip, 0x50000), Is.EqualTo(0xAB));
            Assert.That(PeekLinear(chip, 0x50001), Is.EqualTo(0xCD));
        }

        [Test]
        public void SingleBank_Gra_IsUnused()
        {
            CirrusGd5428 chip = PackedWithWrap();
            WriteGfx(chip, 0x09, 0x10);
            WriteGfx(chip, 0x0A, 0x40);
            chip.WriteByte(0xA8005, 0x33);
            Assert.That(PeekLinear(chip, 0x10000 + 0x8005), Is.EqualTo(0x33), "GRB bit 0 clear: GR9 for the whole window");
        }

        [Test]
        public void WithoutTheExtendedWrap_TheAddressWrapsAt256K()
        {
            CirrusGd5428 chip = Unlocked();
            Packed(chip);
            WriteGfx(chip, 0x09, 0x40);   // 256 KB up
            chip.WriteByte(0xA0010, 0x99);
            Assert.That(PeekLinear(chip, 0x40010), Is.EqualTo(0x00), "CR1B bit 1 clear: VGA wrap at 64K per plane");
            Assert.That(PeekLinear(chip, 0x00010), Is.EqualTo(0x99));
        }

        [Test]
        public void Sr7Bit0_TurnsOnPackedAddressing_WithoutChain4()
        {
            CirrusGd5428 chip = Unlocked();
            WriteSeq(chip, (byte)VgaSequencerRegister.MapMask, 0x0F);
            WriteSeq(chip, (byte)VgaSequencerRegister.MemoryMode, 0x06);   // chain-4 off
            WriteGfx(chip, (byte)VgaGraphicsRegister.Miscellaneous, 0x05);
            WriteGfx(chip, (byte)VgaGraphicsRegister.BitMask, 0xFF);
            Assert.That(chip.IsChain4, Is.False);
            WriteSeq(chip, 0x07, 0x01);
            Assert.That(chip.IsChain4, Is.True, "TRM 9-7: true packed-pixel memory addressing");
            chip.WriteByte(0xA0001, 0x42);
            Assert.That(PeekLinear(chip, 0x00001), Is.EqualTo(0x42), "consecutive pixels at consecutive addresses");
        }

        [Test]
        public void The128KWindow_KeepsCpuAddressBit16()
        {
            CirrusGd5428 chip = PackedWithWrap();
            WriteGfx(chip, (byte)VgaGraphicsRegister.Miscellaneous, 0x01);   // A0000h-BFFFFh
            WriteGfx(chip, 0x09, 0x01);
            chip.WriteByte(0xB0002, 0x5C);
            Assert.That(PeekLinear(chip, 0x10000 + 0x1000 + 0x0002), Is.EqualTo(0x5C));
        }

        [Test]
        public void The64KWindow_DropsCpuAddressBit16()
        {
            CirrusGd5428 chip = PackedWithWrap();
            WriteGfx(chip, 0x09, 0x00);
            Assert.That(chip.ReadByte(0xB0000), Is.EqualTo(0xFF), "outside the 64 KB window nothing answers");
        }

        // ── Helpers ──

        // Unlocked, packed 256-colour addressing, the A0000h 64 KB window, all planes, wrap at 1 MB.
        internal static CirrusGd5428 PackedWithWrap()
        {
            CirrusGd5428 chip = Unlocked();
            Packed(chip);
            WriteCrtc(chip, 0x1B, 0x02);
            return chip;
        }

        internal static void Packed(CirrusGd5428 chip)
        {
            WriteSeq(chip, (byte)VgaSequencerRegister.MapMask, 0x0F);
            WriteSeq(chip, (byte)VgaSequencerRegister.MemoryMode, 0x0E);
            WriteSeq(chip, 0x07, 0x01);
            WriteGfx(chip, (byte)VgaGraphicsRegister.Mode, 0x40);
            WriteGfx(chip, (byte)VgaGraphicsRegister.Miscellaneous, 0x05);
            WriteGfx(chip, (byte)VgaGraphicsRegister.BitMask, 0xFF);
        }

        // Reads display memory by its linear (packed-pixel) address, past the bank registers.
        internal static byte PeekLinear(CirrusGd5428 chip, uint address)
        {
            return chip.PeekDisplayMemory(address);
        }
    }
}
