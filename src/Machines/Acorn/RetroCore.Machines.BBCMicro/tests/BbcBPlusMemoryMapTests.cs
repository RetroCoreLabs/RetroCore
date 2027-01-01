//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Machines.BBCMicro.Tests
{
    /// <summary>
    /// The memory map of the Model B+ in <see cref="BbcBPlusMemory"/>, checked at both edges of every range.
    /// </summary>
    /// <remarks>
    /// Documents: Acorn "BBC Microcomputer Service Manual", October 1985, section 5.4 (called "Service Manual"
    /// below), and Acorn Application Note 030, "BBC B+ 128K - Additional User Information", 10 July 1992.
    /// </remarks>
    [TestFixture]
    public class BbcBPlusMemoryMapTests
    {
        private const byte InMain = 0x11;
        private const byte InShadow = 0x22;
        private const byte InRom = 0x33;
        private const byte InPaged = 0x44;
        private const byte Written = 0x55;

        // An opcode address in the screen part of the operating system, and one in a user program.
        private const ushort ScreenCode = 0xC000;
        private const ushort UserCode = 0x1900;

        /// <summary>
        /// Makes the memory over one full 16 KB ROM in slot 5, which is the chosen one.
        /// </summary>
        private static BbcBPlusMemory NewMemory(out SidewaysRomBank sideways)
        {
            byte[] rom = new byte[SidewaysRomBank.BankSize];
            System.Array.Fill(rom, InRom);
            sideways = new SidewaysRomBank();
            sideways.LoadBank(5, rom);
            sideways.SetActiveBank(5);
            return new BbcBPlusMemory(sideways);
        }

        /// <summary>
        /// Puts a different value at the same address of main RAM and shadow RAM.
        /// </summary>
        private static void MarkMainAndShadow(BbcBPlusMemory mem, uint address)
        {
            mem.MemSel = false;
            mem.ShadowDisplay = false;
            mem.CurrentInstructionAddress = UserCode;
            mem.WriteByte(address, InMain);
            mem.ShadowDisplay = true;
            mem.CurrentInstructionAddress = ScreenCode;
            mem.WriteByte(address, InShadow);
        }

        /// <summary>
        /// Reads main RAM or shadow RAM the way the picture does, so no program address matters.
        /// </summary>
        private static byte Look(BbcBPlusMemory mem, bool shadow, uint address)
        {
            bool before = mem.ShadowDisplay;
            mem.ShadowDisplay = shadow;
            byte value = mem.ReadDisplayByte(address);
            mem.ShadowDisplay = before;
            return value;
        }

        // Service Manual, section 5.4.3: which program code reaches the shadow RAM while shadow mode is on.
        // Both edges of every region, with the paged RAM switched out (false) and in (true).
        [TestCase(0x0000, false, false)]
        [TestCase(0x2FFF, false, false)]
        [TestCase(0x3000, false, false)]
        [TestCase(0x7FFF, false, false)]
        [TestCase(0x8000, false, false)]
        [TestCase(0x9FFF, false, false)]
        [TestCase(0xA000, false, false)]
        [TestCase(0xAFFF, false, false)]
        [TestCase(0xB000, false, false)]
        [TestCase(0xBFFF, false, false)]
        [TestCase(0xC000, false, true)]
        [TestCase(0xDFFF, false, true)]
        [TestCase(0xE000, false, false)]
        [TestCase(0xFFFF, false, false)]
        [TestCase(0x0000, true, false)]
        [TestCase(0x2FFF, true, false)]
        [TestCase(0x3000, true, false)]
        [TestCase(0x7FFF, true, false)]
        [TestCase(0x8000, true, false)]
        [TestCase(0x9FFF, true, false)]
        [TestCase(0xA000, true, true)]
        [TestCase(0xAFFF, true, true)]
        [TestCase(0xB000, true, false)]
        [TestCase(0xBFFF, true, false)]
        [TestCase(0xC000, true, true)]
        [TestCase(0xDFFF, true, true)]
        [TestCase(0xE000, true, false)]
        [TestCase(0xFFFF, true, false)]
        public void ShadowMode_OpcodeAddressDecides_ForReadsAndWrites(int opcode, bool pagedRam, bool shadow)
        {
            uint[] addresses = [0x3000, 0x5800, 0x7FFF];
            for (int i = 0; i < addresses.Length; i++)
            {
                uint address = addresses[i];
                BbcBPlusMemory mem = NewMemory(out _);
                MarkMainAndShadow(mem, address);
                mem.MemSel = pagedRam;
                mem.CurrentInstructionAddress = (ushort)opcode;

                Assert.That(mem.ReadByte(address), Is.EqualTo(shadow ? InShadow : InMain),
                    $"Service Manual 5.4.3: read of ${address:X4} by code at ${opcode:X4}");

                mem.WriteByte(address, Written);
                Assert.That(Look(mem, false, address), Is.EqualTo(shadow ? InMain : Written),
                    $"Service Manual 5.4.3: main RAM ${address:X4} after a write by code at ${opcode:X4}");
                Assert.That(Look(mem, true, address), Is.EqualTo(shadow ? Written : InShadow),
                    $"Service Manual 5.4.3: shadow RAM ${address:X4} after a write by code at ${opcode:X4}");
            }
        }

        // Service Manual, section 5.4.3: every opcode address there is, not only the edges.
        [TestCase(false)]
        [TestCase(true)]
        public void ShadowMode_EveryOpcodeAddress(bool pagedRam)
        {
            BbcBPlusMemory mem = NewMemory(out _);
            MarkMainAndShadow(mem, 0x3000);
            mem.MemSel = pagedRam;

            int firstWrong = -1;
            for (int opcode = 0; opcode <= 0xFFFF && firstWrong < 0; opcode++)
            {
                bool shadow = (opcode >= 0xC000 && opcode <= 0xDFFF)
                    || (pagedRam && opcode >= 0xA000 && opcode <= 0xAFFF);
                mem.CurrentInstructionAddress = (ushort)opcode;
                if (mem.ReadByte(0x3000) != (shadow ? InShadow : InMain)) firstWrong = opcode;
            }

            Assert.That(firstWrong, Is.EqualTo(-1), "Service Manual 5.4.3: first opcode address with the wrong memory");
        }

        // Service Manual, section 5.4.3: with $FE34 bit 7 = 0 the shadow RAM is out of reach for all code.
        [TestCase(0x1900, false)]
        [TestCase(0xA000, true)]
        [TestCase(0xAFFF, true)]
        [TestCase(0xC000, false)]
        [TestCase(0xDFFF, true)]
        public void ShadowModeOff_AllCodeUsesMainRam(int opcode, bool pagedRam)
        {
            BbcBPlusMemory mem = NewMemory(out _);
            MarkMainAndShadow(mem, 0x3000);
            MarkMainAndShadow(mem, 0x7FFF);
            mem.ShadowDisplay = false;
            mem.MemSel = pagedRam;
            mem.CurrentInstructionAddress = (ushort)opcode;

            Assert.That(mem.ReadByte(0x3000), Is.EqualTo(InMain), "Service Manual 5.4.3: shadow mode off, $3000");
            Assert.That(mem.ReadByte(0x7FFF), Is.EqualTo(InMain), "Service Manual 5.4.3: shadow mode off, $7FFF");

            mem.WriteByte(0x3000, Written);
            Assert.That(Look(mem, false, 0x3000), Is.EqualTo(Written), "Service Manual 5.4.3: the write goes to main RAM");
            Assert.That(Look(mem, true, 0x3000), Is.EqualTo(InShadow), "Service Manual 5.4.3: the shadow RAM keeps its byte");
        }

        // Service Manual, section 5.4.3: $0000-$2FFF is main RAM whatever the two bits and the program address are.
        [TestCase(0x0000u)]
        [TestCase(0x2FFFu)]
        public void LowMemory_IsNeverMoved(uint address)
        {
            BbcBPlusMemory mem = NewMemory(out _);
            mem.ShadowDisplay = true;
            mem.MemSel = true;
            mem.CurrentInstructionAddress = ScreenCode;
            mem.WriteByte(address, Written);
            Assert.That(mem.ReadByte(address), Is.EqualTo(Written), "Service Manual 5.4.3: read by screen code");

            mem.CurrentInstructionAddress = 0xA000;
            Assert.That(mem.ReadByte(address), Is.EqualTo(Written), "Service Manual 5.4.3: read by paged RAM code");

            mem.CurrentInstructionAddress = UserCode;
            Assert.That(mem.ReadByte(address), Is.EqualTo(Written), "Service Manual 5.4.3: read by a user program");
            Assert.That(Look(mem, false, address), Is.EqualTo(Written), "Service Manual 5.4.3: the byte is in main RAM");
        }

        // Service Manual, sections 3.1 and 5.4.3: the picture follows $FE34 bit 7 alone.
        [TestCase(0x3000u)]
        [TestCase(0x7FFFu)]
        public void Picture_FollowsTheShadowBit_NotTheProgram(uint address)
        {
            BbcBPlusMemory mem = NewMemory(out _);
            MarkMainAndShadow(mem, address);

            mem.CurrentInstructionAddress = UserCode;
            Assert.That(mem.ReadDisplayByte(address), Is.EqualTo(InShadow), "Service Manual 3.1: shadow mode, user code");
            mem.CurrentInstructionAddress = ScreenCode;
            Assert.That(mem.ReadDisplayByte(address), Is.EqualTo(InShadow), "Service Manual 3.1: shadow mode, screen code");

            mem.ShadowDisplay = false;
            Assert.That(mem.ReadDisplayByte(address), Is.EqualTo(InMain), "Service Manual 5.4.3: shadow mode off");
        }

        // Service Manual, section 5.4.2: $FE30 bit 7 puts the paged RAM at $8000-$AFFF and never at $B000-$BFFF.
        [TestCase(0x8000u, true)]
        [TestCase(0x9FFFu, true)]
        [TestCase(0xA000u, true)]
        [TestCase(0xAFFFu, true)]
        [TestCase(0xB000u, false)]
        [TestCase(0xBFFFu, false)]
        public void PagedRam_CoversTheLower12KOfTheRom(uint address, bool covered)
        {
            BbcBPlusMemory mem = NewMemory(out _);
            Assert.That(mem.ReadByte(address), Is.EqualTo(InRom), "Service Manual 5.4.2: bit 7 = 0 gives the chosen ROM");

            mem.MemSel = true;
            mem.WriteByte(address, InPaged);
            Assert.That(mem.ReadByte(address), Is.EqualTo(covered ? InPaged : InRom),
                "Service Manual 5.4.2: bit 7 = 1 gives paged RAM, read and write, below $B000 only");

            mem.MemSel = false;
            Assert.That(mem.ReadByte(address), Is.EqualTo(InRom), "Service Manual 5.4.2: the ROM is unchanged");

            mem.MemSel = true;
            Assert.That(mem.ReadByte(address), Is.EqualTo(covered ? InPaged : InRom),
                "Service Manual 5.4.2: the paged RAM keeps its byte while switched out");
        }

        // Service Manual, section 5.4.2: 12 KB of paged RAM, each address its own byte.
        // Section 5.4.3: it is a part of its own, apart from main RAM and shadow RAM.
        [Test]
        public void PagedRam_EveryAddressHasItsOwnByte()
        {
            BbcBPlusMemory mem = NewMemory(out _);
            mem.MemSel = true;
            for (uint address = 0x8000; address <= 0xAFFF; address++)
                mem.WriteByte(address, (byte)(address ^ (address >> 8)));

            int wrong = 0;
            for (uint address = 0x8000; address <= 0xAFFF; address++)
                if (mem.ReadByte(address) != (byte)(address ^ (address >> 8))) wrong++;
            Assert.That(wrong, Is.EqualTo(0), "Service Manual 5.4.2: bytes of the paged RAM that did not come back");

            int touched = 0;
            for (uint address = 0x3000; address <= 0x7FFF; address++)
                if (Look(mem, false, address) != 0 || Look(mem, true, address) != 0) touched++;
            Assert.That(touched, Is.EqualTo(0), "Service Manual 5.4.3: bytes of main or shadow RAM changed by it");
        }

        // Service Manual, section 5.4.2: the paged RAM needs $FE30 bit 7 only; the shadow bit and the program do not count.
        [TestCase(false, 0x1900)]
        [TestCase(true, 0x1900)]
        [TestCase(true, 0xA000)]
        [TestCase(true, 0xC000)]
        public void PagedRam_DoesNotDependOnShadowModeOrProgram(bool shadowMode, int opcode)
        {
            BbcBPlusMemory mem = NewMemory(out _);
            mem.MemSel = true;
            mem.WriteByte(0x8000, InPaged);
            mem.ShadowDisplay = shadowMode;
            mem.CurrentInstructionAddress = (ushort)opcode;

            Assert.That(mem.ReadByte(0x8000), Is.EqualTo(InPaged), "Service Manual 5.4.2: paged RAM");
            Assert.That(mem.ReadByte(0xB000), Is.EqualTo(InRom), "Service Manual 5.4.2: chosen ROM");
        }

        // Service Manual, description of IC40: the ROMs are off in write cycles, so a write does nothing.
        [TestCase(0x8000u)]
        [TestCase(0xAFFFu)]
        [TestCase(0xB000u)]
        [TestCase(0xBFFFu)]
        public void WriteToRom_DoesNothing(uint address)
        {
            BbcBPlusMemory mem = NewMemory(out _);
            mem.WriteByte(address, Written);
            Assert.That(mem.ReadByte(address), Is.EqualTo(InRom), "Service Manual, IC40: the ROM keeps its byte");

            mem.MemSel = true;
            Assert.That(mem.ReadByte(address), Is.Not.EqualTo(Written), "Service Manual 5.4.2: nor does the paged RAM get it");
        }

        // Service Manual, section 5.4.2: $B000-$BFFF follows the chosen ROM number while the paged RAM is in.
        [Test]
        public void UpperRomPart_FollowsTheRomNumber_WithPagedRamIn()
        {
            BbcBPlusMemory mem = NewMemory(out SidewaysRomBank sideways);
            byte[] other = new byte[SidewaysRomBank.BankSize];
            System.Array.Fill(other, (byte)0x66);
            sideways.LoadBank(6, other);
            mem.MemSel = true;
            mem.WriteByte(0xAFFF, InPaged);

            sideways.SetActiveBank(6);

            Assert.That(mem.ReadByte(0xB000), Is.EqualTo(0x66), "Service Manual 5.4.2: upper 4 KB of the new ROM");
            Assert.That(mem.ReadByte(0xBFFF), Is.EqualTo(0x66), "Service Manual 5.4.2: upper 4 KB of the new ROM");
            Assert.That(mem.ReadByte(0xAFFF), Is.EqualTo(InPaged), "Service Manual 5.4.2: the paged RAM stays");
        }

        // Application Note 030: pages W, X, Y and Z are 16 KB of RAM at $8000-$BFFF, chosen like a ROM.
        // Service Manual, section 5.4.2: the paged RAM covers $8000-$AFFF of the chosen page.
        [TestCase(12)]
        [TestCase(13)]
        [TestCase(0)]
        [TestCase(1)]
        public void SidewaysRamPage_BeneathThePagedRam(int page)
        {
            BbcBPlusMemory mem = NewMemory(out SidewaysRomBank sideways);
            sideways.MarkBankAsRam(page);
            sideways.SetActiveBank(page);
            mem.WriteByte(0x8000, 0x71);
            mem.WriteByte(0xAFFF, 0x72);
            mem.WriteByte(0xB000, 0x73);
            mem.WriteByte(0xBFFF, 0x74);

            mem.MemSel = true;
            mem.WriteByte(0x8000, 0x81);
            mem.WriteByte(0xAFFF, 0x82);
            mem.WriteByte(0xB000, 0x83);
            Assert.That(mem.ReadByte(0x8000), Is.EqualTo(0x81), "Service Manual 5.4.2: paged RAM on top");
            Assert.That(mem.ReadByte(0xAFFF), Is.EqualTo(0x82), "Service Manual 5.4.2: paged RAM on top");
            Assert.That(mem.ReadByte(0xB000), Is.EqualTo(0x83), "Service Manual 5.4.2: upper 4 KB of the page can be written");
            Assert.That(mem.ReadByte(0xBFFF), Is.EqualTo(0x74), "Service Manual 5.4.2: upper 4 KB of the page can be seen");

            mem.MemSel = false;
            Assert.That(mem.ReadByte(0x8000), Is.EqualTo(0x71), "Application Note 030: the page kept its byte beneath");
            Assert.That(mem.ReadByte(0xAFFF), Is.EqualTo(0x72), "Application Note 030: the page kept its byte beneath");
            Assert.That(mem.ReadByte(0xB000), Is.EqualTo(0x83), "Application Note 030: written through while the paged RAM was in");
        }

        // Service Manual, section 5.4.3: the shadow RAM is "not available to any other sideways memory, ROM or RAM".
        [TestCase(0xA000)]
        [TestCase(0xAFFF)]
        public void CodeInASidewaysRamPage_DoesNotReachTheShadowRam(int opcode)
        {
            BbcBPlusMemory mem = NewMemory(out SidewaysRomBank sideways);
            MarkMainAndShadow(mem, 0x3000);
            sideways.MarkBankAsRam(12);
            sideways.SetActiveBank(12);
            mem.CurrentInstructionAddress = (ushort)opcode;

            Assert.That(mem.ReadByte(0x3000), Is.EqualTo(InMain), "Service Manual 5.4.3: code in page W, a RAM page");
        }
    }
}
